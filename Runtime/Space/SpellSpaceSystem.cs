using FixedMathSharp;
using FixedMathSharp.Geometry;
using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     四层格子哈希。格子边长 256、1024、4096、16384，世界宽 32768。
    ///     单位挂在格子刚好比自己包围盒大的那一层，所占格子没变时不改哈希。
    /// </summary>
    [DisableAutoCreation]
    internal partial struct SpellSpaceSystem : ISystem
    {
        const int LevelCount = 4;
        const int HugeSpan = 4096;

        static readonly int[] Shifts = { 8, 10, 12, 14 };
        static readonly int[] Counts = { 128, 32, 8, 2 };
        static readonly int[] Sizes = { 256, 1024, 4096, 16384 };

        NativeList<SpellSpaceNode> _nodes;
        NativeList<int> _free;
        NativeHashMap<int, int> _heads;
        NativeHashMap<ulong, SpellSpacePlacement> _placed;

        /// <summary>分配格子哈希。</summary>
        /// <param name="state">系统状态。</param>
        public void OnCreate(ref SystemState state)
        {
            _nodes = new NativeList<SpellSpaceNode>(64, Allocator.Persistent);
            _free = new NativeList<int>(16, Allocator.Persistent);
            _heads = new NativeHashMap<int, int>(64, Allocator.Persistent);
            _placed = new NativeHashMap<ulong, SpellSpacePlacement>(32, Allocator.Persistent);
        }

        /// <summary>释放格子哈希。</summary>
        /// <param name="state">系统状态。</param>
        public void OnDestroy(ref SystemState state)
        {
            if (_nodes.IsCreated) _nodes.Dispose();
            if (_free.IsCreated) _free.Dispose();
            if (_heads.IsCreated) _heads.Dispose();
            if (_placed.IsCreated) _placed.Dispose();
        }

        /// <summary>这个单位当前挂在格子上。</summary>
        /// <param name="stableId">单位稳定 ID。</param>
        /// <returns>挂着时为 true。</returns>
        internal bool Contains(ulong stableId)
        {
            return _placed.IsCreated && _placed.ContainsKey(stableId);
        }

        /// <summary>按姿态挂进格子。所占格子没变时哈希保持原样。</summary>
        /// <param name="stableId">单位稳定 ID。</param>
        /// <param name="pose">已经夹好的姿态。</param>
        internal void Sync(ulong stableId, in SpellSpacePose pose)
        {
            var placement = Locate(pose);
            if (_placed.TryGetValue(stableId, out var previous) && Same(previous, placement)) return;

            if (_placed.ContainsKey(stableId)) Unlink(stableId, previous);

            Link(stableId, placement);
            _placed[stableId] = placement;
        }

        /// <summary>从格子摘掉。没挂过也安全。</summary>
        /// <param name="stableId">单位稳定 ID。</param>
        internal void Forget(ulong stableId)
        {
            if (!_placed.IsCreated || !_placed.TryGetValue(stableId, out var placement)) return;

            Unlink(stableId, placement);
            _placed.Remove(stableId);
        }

        /// <summary>让带着目标的单位沿直线走一帧，再按新位置更新格子。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        internal void Advance(EntityManager entityManager)
        {
            using var query = entityManager.CreateEntityQuery(
                ComponentType.ReadOnly<SpellSpaceMove>(),
                ComponentType.ReadOnly<SpellSpacePose>(),
                ComponentType.ReadOnly<SpellStableId>());
            using var entities = query.ToEntityArray(Allocator.Temp);
            using var movers = new NativeList<SpellSpaceMover>(entities.Length, Allocator.Temp);
            for (var index = 0; index < entities.Length; index++)
            {
                var entity = entities[index];
                if (entityManager.GetComponentData<SpellSpaceMove>(entity).Active == 0) continue;

                movers.Add(new SpellSpaceMover
                {
                    StableId = entityManager.GetComponentData<SpellStableId>(entity).Value,
                    Entity = entity
                });
            }

            Sort(movers);
            for (var index = 0; index < movers.Length; index++)
            {
                var mover = movers[index];
                if (!Contains(mover.StableId)) continue;

                var pose = entityManager.GetComponentData<SpellSpacePose>(mover.Entity);
                var move = entityManager.GetComponentData<SpellSpaceMove>(mover.Entity);
                pose.Position = Step(pose.Position, move.Target, move.Speed, out var arrived);
                entityManager.SetComponentData(mover.Entity, pose);
                Sync(mover.StableId, pose);
                if (!arrived) continue;

                move.Active = 0;
                entityManager.SetComponentData(mover.Entity, move);
            }
        }

        /// <summary>收集查询立方体盖住的格子里的单位。</summary>
        /// <param name="min">立方体最小点。</param>
        /// <param name="max">立方体最大点。</param>
        /// <param name="ids">去重后的稳定 ID。</param>
        internal void CollectBox(Vector3d min, Vector3d max, NativeList<ulong> ids)
        {
            using var seen = new NativeHashSet<ulong>(16, Allocator.Temp);
            for (var level = 0; level < LevelCount; level++)
            {
                Range(min.X, max.X, Shifts[level], Counts[level], out var x0, out var x1);
                Range(min.Y, max.Y, Shifts[level], Counts[level], out var y0, out var y1);
                Range(min.Z, max.Z, Shifts[level], Counts[level], out var z0, out var z1);
                Collect(level, x0, y0, z0, x1, y1, z1, seen, ids);
            }
        }

        /// <summary>
        ///     把线段夹进世界后，沿格子迈步。不把整条线段收成一个大盒子。
        /// </summary>
        /// <param name="start">线段起点。</param>
        /// <param name="end">线段终点。</param>
        /// <param name="ids">去重后的稳定 ID。</param>
        internal void CollectRay(Vector3d start, Vector3d end, NativeList<ulong> ids)
        {
            if (!Clip(start, end, out var clippedStart, out var clippedEnd)) return;

            using var seen = new NativeHashSet<ulong>(16, Allocator.Temp);
            for (var level = 0; level < LevelCount; level++)
                March(level, clippedStart, clippedEnd, seen, ids);
        }

        void Collect(
            int level,
            int x0,
            int y0,
            int z0,
            int x1,
            int y1,
            int z1,
            NativeHashSet<ulong> seen,
            NativeList<ulong> ids)
        {
            var span = (long)(x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1);
            if (span > HugeSpan)
            {
                foreach (var pair in _placed)
                {
                    if (pair.Value.Level != level || !Overlaps(pair.Value, x0, y0, z0, x1, y1, z1))
                        continue;

                    if (seen.Add(pair.Key)) ids.Add(pair.Key);
                }

                return;
            }

            for (var x = x0; x <= x1; x++)
            for (var y = y0; y <= y1; y++)
            for (var z = z0; z <= z1; z++)
                CollectCell(Key(level, x, y, z), seen, ids);
        }

        void CollectCell(int key, NativeHashSet<ulong> seen, NativeList<ulong> ids)
        {
            if (!_heads.TryGetValue(key, out var node)) return;

            while (node != -1)
            {
                var entry = _nodes[node];
                if (seen.Add(entry.StableId)) ids.Add(entry.StableId);

                node = entry.Next;
            }
        }

        void March(int level, Vector3d start, Vector3d end, NativeHashSet<ulong> seen, NativeList<ulong> ids)
        {
            var shift = Shifts[level];
            var count = Counts[level];
            var x = Index(start.X, shift, count);
            var y = Index(start.Y, shift, count);
            var z = Index(start.Z, shift, count);
            var x1 = Index(end.X, shift, count);
            var y1 = Index(end.Y, shift, count);
            var z1 = Index(end.Z, shift, count);
            CollectCell(Key(level, x, y, z), seen, ids);
            var stepX = Sign(x1 - x);
            var stepY = Sign(y1 - y);
            var stepZ = Sign(z1 - z);
            if (stepX == 0 && stepY == 0 && stepZ == 0) return;

            var travelX = end.X - start.X;
            var travelY = end.Y - start.Y;
            var travelZ = end.Z - start.Z;
            var tMaxX = NextT(level, start.X, travelX, x, stepX);
            var tMaxY = NextT(level, start.Y, travelY, y, stepY);
            var tMaxZ = NextT(level, start.Z, travelZ, z, stepZ);
            var tDeltaX = DeltaT(level, travelX, stepX);
            var tDeltaY = DeltaT(level, travelY, stepY);
            var tDeltaZ = DeltaT(level, travelZ, stepZ);
            var guard = count * 3 + 2;
            while (guard-- > 0 && (x != x1 || y != y1 || z != z1))
            {
                if (tMaxX <= tMaxY && tMaxX <= tMaxZ)
                {
                    if (tMaxX > Fixed64.One || stepX == 0) break;

                    x += stepX;
                    tMaxX += tDeltaX;
                }
                else if (tMaxY <= tMaxZ)
                {
                    if (tMaxY > Fixed64.One || stepY == 0) break;

                    y += stepY;
                    tMaxY += tDeltaY;
                }
                else
                {
                    if (tMaxZ > Fixed64.One || stepZ == 0) break;

                    z += stepZ;
                    tMaxZ += tDeltaZ;
                }

                if (x < 0 || y < 0 || z < 0 || x >= count || y >= count || z >= count) break;

                CollectCell(Key(level, x, y, z), seen, ids);
            }
        }

        SpellSpacePlacement Locate(in SpellSpacePose pose)
        {
            var ulp = Fixed64.FromRaw(1);
            var radius = pose.Radius;
            var min = new Vector3d(pose.Position.X - radius - ulp, pose.Position.Y - radius - ulp,
                pose.Position.Z - radius - ulp);
            var max = new Vector3d(pose.Position.X + radius + ulp, pose.Position.Y + radius + ulp,
                pose.Position.Z + radius + ulp);
            var sizeX = max.X - min.X;
            var sizeY = max.Y - min.Y;
            var sizeZ = max.Z - min.Z;
            var level = LevelCount - 1;
            for (var index = 0; index < LevelCount - 1; index++)
            {
                var cell = new Fixed64(Sizes[index]);
                if (cell > sizeX && cell > sizeY && cell > sizeZ)
                {
                    level = index;
                    break;
                }
            }

            Range(min.X, max.X, Shifts[level], Counts[level], out var x0, out var x1);
            Range(min.Y, max.Y, Shifts[level], Counts[level], out var y0, out var y1);
            Range(min.Z, max.Z, Shifts[level], Counts[level], out var z0, out var z1);
            return new SpellSpacePlacement
            {
                Level = (byte)level,
                X0 = (byte)x0,
                Y0 = (byte)y0,
                Z0 = (byte)z0,
                X1 = (byte)x1,
                Y1 = (byte)y1,
                Z1 = (byte)z1
            };
        }

        void Link(ulong stableId, SpellSpacePlacement placement)
        {
            for (var x = placement.X0; x <= placement.X1; x++)
            for (var y = placement.Y0; y <= placement.Y1; y++)
            for (var z = placement.Z0; z <= placement.Z1; z++)
            {
                var key = Key(placement.Level, x, y, z);
                var head = _heads.TryGetValue(key, out var existing) ? existing : -1;
                _heads[key] = Allocate(stableId, head);
            }
        }

        void Unlink(ulong stableId, SpellSpacePlacement placement)
        {
            for (var x = placement.X0; x <= placement.X1; x++)
            for (var y = placement.Y0; y <= placement.Y1; y++)
            for (var z = placement.Z0; z <= placement.Z1; z++)
                UnlinkCell(Key(placement.Level, x, y, z), stableId);
        }

        void UnlinkCell(int key, ulong stableId)
        {
            if (!_heads.TryGetValue(key, out var node)) return;

            var previous = -1;
            while (node != -1)
            {
                var entry = _nodes[node];
                if (entry.StableId != stableId)
                {
                    previous = node;
                    node = entry.Next;
                    continue;
                }

                if (previous < 0)
                {
                    if (entry.Next < 0) _heads.Remove(key);
                    else _heads[key] = entry.Next;
                }
                else
                {
                    var prior = _nodes[previous];
                    prior.Next = entry.Next;
                    _nodes[previous] = prior;
                }

                _nodes[node] = default;
                _free.Add(node);
                return;
            }
        }

        int Allocate(ulong stableId, int next)
        {
            int node;
            if (_free.Length > 0)
            {
                node = _free[_free.Length - 1];
                _free.RemoveAt(_free.Length - 1);
            }
            else
            {
                node = _nodes.Length;
                _nodes.Add(default);
            }

            _nodes[node] = new SpellSpaceNode { StableId = stableId, Next = next };
            return node;
        }

        static int Key(int level, int x, int y, int z)
        {
            return (level << 24) | x | (y << 8) | (z << 16);
        }

        static int Index(Fixed64 coordinate, int shift, int count)
        {
            var floored = (int)(coordinate.m_rawValue >> 32);
            var delta = floored - SpellSpaceAccess.WorldMin;
            if (delta < 0) return 0;

            var index = delta >> shift;
            return index >= count ? count - 1 : index;
        }

        static void Range(Fixed64 min, Fixed64 max, int shift, int count, out int low, out int high)
        {
            low = Index(min, shift, count);
            high = Index(max, shift, count);
            if (low <= high) return;

            var swap = low;
            low = high;
            high = swap;
        }

        static Fixed64 NextT(int level, Fixed64 start, Fixed64 travel, int index, int step)
        {
            if (step == 0 || travel == Fixed64.Zero) return Fixed64.MaxValue;

            var edge = step > 0 ? index + 1 : index;
            var boundary = new Fixed64(SpellSpaceAccess.WorldMin + edge * Sizes[level]);
            var t = (boundary - start) / travel;
            return t < Fixed64.Zero ? Fixed64.Zero : t;
        }

        static Fixed64 DeltaT(int level, Fixed64 travel, int step)
        {
            if (step == 0 || travel == Fixed64.Zero) return Fixed64.MaxValue;

            return new Fixed64(Sizes[level] * step) / travel;
        }

        static int Sign(int value)
        {
            if (value > 0) return 1;

            return value < 0 ? -1 : 0;
        }

        static bool Same(SpellSpacePlacement left, SpellSpacePlacement right)
        {
            return left.Level == right.Level
                   && left.X0 == right.X0
                   && left.Y0 == right.Y0
                   && left.Z0 == right.Z0
                   && left.X1 == right.X1
                   && left.Y1 == right.Y1
                   && left.Z1 == right.Z1;
        }

        static bool Overlaps(SpellSpacePlacement placement, int x0, int y0, int z0, int x1, int y1, int z1)
        {
            return placement.X0 <= x1
                   && placement.X1 >= x0
                   && placement.Y0 <= y1
                   && placement.Y1 >= y0
                   && placement.Z0 <= z1
                   && placement.Z1 >= z0;
        }

        static Vector3d Step(Vector3d position, Vector3d target, Fixed64 speed, out bool arrived)
        {
            arrived = false;
            if (!Vector3d.TryGetDistance(position, target, out var distance)) return position;

            if (distance <= speed)
            {
                arrived = true;
                return Clamp(target);
            }

            if (speed <= Fixed64.Zero) return position;

            var scale = speed / distance;
            var offset = target - position;
            return Clamp(new Vector3d(
                position.X + offset.X * scale,
                position.Y + offset.Y * scale,
                position.Z + offset.Z * scale));
        }

        internal static Vector3d Clamp(Vector3d position)
        {
            return new Vector3d(ClampAxis(position.X), ClampAxis(position.Y), ClampAxis(position.Z));
        }

        static Fixed64 ClampAxis(Fixed64 value)
        {
            var min = new Fixed64(SpellSpaceAccess.WorldMin);
            var max = new Fixed64(SpellSpaceAccess.WorldMax);
            if (value < min) return min;

            return value > max ? max : value;
        }

        static bool Clip(Vector3d start, Vector3d end, out Vector3d clippedStart, out Vector3d clippedEnd)
        {
            var min = new Vector3d(
                new Fixed64(SpellSpaceAccess.WorldMin),
                new Fixed64(SpellSpaceAccess.WorldMin),
                new Fixed64(SpellSpaceAccess.WorldMin));
            var max = new Vector3d(
                new Fixed64(SpellSpaceAccess.WorldMax),
                new Fixed64(SpellSpaceAccess.WorldMax),
                new Fixed64(SpellSpaceAccess.WorldMax));
            if (!SpellSpaceHits.Segment(start, end, min, max, out var enter, out var exit))
            {
                clippedStart = default;
                clippedEnd = default;
                return false;
            }

            var offset = end - start;
            clippedStart = new Vector3d(
                start.X + offset.X * enter,
                start.Y + offset.Y * enter,
                start.Z + offset.Z * enter);
            clippedEnd = new Vector3d(
                start.X + offset.X * exit,
                start.Y + offset.Y * exit,
                start.Z + offset.Z * exit);
            return true;
        }

        static void Sort(NativeList<SpellSpaceMover> movers)
        {
            for (var index = 1; index < movers.Length; index++)
            {
                var item = movers[index];
                var hole = index - 1;
                while (hole >= 0 && movers[hole].StableId > item.StableId)
                {
                    movers[hole + 1] = movers[hole];
                    hole--;
                }

                movers[hole + 1] = item;
            }
        }
    }

    struct SpellSpaceNode
    {
        public ulong StableId;
        public int Next;
    }

    struct SpellSpacePlacement
    {
        public byte Level;
        public byte X0;
        public byte Y0;
        public byte Z0;
        public byte X1;
        public byte Y1;
        public byte Z1;
    }

    struct SpellSpaceMover
    {
        public ulong StableId;
        public Entity Entity;
    }

    /// <summary>线段和单位立方体的相交。距离比较走宽乘法，平方和不必放进一个定点数。</summary>
    static class SpellSpaceHits
    {
        internal static bool Segment(Vector3d start, Vector3d end, Vector3d min, Vector3d max, out Fixed64 enter, out Fixed64 exit)
        {
            enter = Fixed64.Zero;
            exit = Fixed64.One;
            var offset = end - start;
            return Axis(start.X, offset.X, min.X, max.X, ref enter, ref exit)
                   && Axis(start.Y, offset.Y, min.Y, max.Y, ref enter, ref exit)
                   && Axis(start.Z, offset.Z, min.Z, max.Z, ref enter, ref exit);
        }

        internal static bool Cube(in SpellSpacePose pose, Vector3d min, Vector3d max)
        {
            Bounds(pose, out var low, out var high);
            return low.X <= max.X && high.X >= min.X
                   && low.Y <= max.Y && high.Y >= min.Y
                   && low.Z <= max.Z && high.Z >= min.Z;
        }

        internal static bool Point(in SpellSpacePose pose, Vector3d point)
        {
            Bounds(pose, out var low, out var high);
            return point.X >= low.X && point.X <= high.X
                   && point.Y >= low.Y && point.Y <= high.Y
                   && point.Z >= low.Z && point.Z <= high.Z;
        }

        internal static bool Sphere(in SpellSpacePose pose, Vector3d origin, Fixed64 radius)
        {
            if (radius < Fixed64.Zero) return false;

            var probe = new Vector3d(radius, Fixed64.Zero, Fixed64.Zero);
            return Vector3d.CompareDistanceSquared(pose.Position, origin, Vector3d.Zero, probe) <= 0;
        }

        internal static bool Ray(in SpellSpacePose pose, Vector3d start, Vector3d end)
        {
            Bounds(pose, out var low, out var high);
            return Segment(start, end, low, high, out _, out _);
        }

        internal static bool Line(in SpellSpacePose pose, Vector3d start, Vector3d end, Fixed64 width)
        {
            if (width < Fixed64.Zero) return false;

            var closest = new FixedSegment(start, end).ClosestPoint(pose.Position);
            var probe = new Vector3d(width, Fixed64.Zero, Fixed64.Zero);
            return Vector3d.CompareDistanceSquared(pose.Position, closest, Vector3d.Zero, probe) <= 0;
        }

        static void Bounds(in SpellSpacePose pose, out Vector3d min, out Vector3d max)
        {
            var radius = pose.Radius;
            min = new Vector3d(pose.Position.X - radius, pose.Position.Y - radius, pose.Position.Z - radius);
            max = new Vector3d(pose.Position.X + radius, pose.Position.Y + radius, pose.Position.Z + radius);
        }

        static bool Axis(Fixed64 origin, Fixed64 direction, Fixed64 min, Fixed64 max, ref Fixed64 enter, ref Fixed64 exit)
        {
            if (direction == Fixed64.Zero) return origin >= min && origin <= max;

            var inverse = Fixed64.One / direction;
            var near = (min - origin) * inverse;
            var far = (max - origin) * inverse;
            if (near > far)
            {
                var swap = near;
                near = far;
                far = swap;
            }

            if (near > enter) enter = near;

            if (far < exit) exit = far;

            return exit >= enter;
        }
    }
}
