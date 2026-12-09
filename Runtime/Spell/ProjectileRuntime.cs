using System;
using System.Collections.Generic;
using FixedMathSharp;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>预览或外部系统读到的一颗弹道。</summary>
    public struct ProjectileView
    {
        /// <summary>这一颗的运行时编号。</summary>
        public ulong Id;

        /// <summary>0 创建，1 移动，2 命中，3 销毁。</summary>
        public int Phase;

        /// <summary>当前阶段已经播放的秒数。</summary>
        public float PhaseTime;

        /// <summary>世界坐标。</summary>
        public float X;

        /// <summary>世界坐标。</summary>
        public float Y;

        /// <summary>世界坐标。</summary>
        public float Z;

        /// <summary>飞行朝向。</summary>
        public float ForwardX;

        /// <summary>飞行朝向。</summary>
        public float ForwardY;

        /// <summary>飞行朝向。</summary>
        public float ForwardZ;

        /// <summary>弹道定义。</summary>
        public ulong ProjectileId;
    }

    /// <summary>向弹道运行时问到的一颗弹道姿态。</summary>
    public struct ProjectilePose
    {
        public ulong Id;
        public int Phase;
        public float X;
        public float Y;
        public float Z;
        public float ForwardX;
        public float ForwardY;
        public float ForwardZ;

        /// <summary>每个逻辑拍前进的距离。</summary>
        public float SpeedPerTick;

        /// <summary>一个逻辑拍的秒数。</summary>
        public float StepSeconds;
    }

    /// <summary>
    ///     弹道运行时。技能事件负责创建，这里负责移动、命中和阶段。
    ///     命中时不缓存来源属性。来源还在，就把 Buff 交给现有流水线，由它按当前来源和目标计算公式。
    ///     来源已经阵亡，这一击不再授予 Buff。
    /// </summary>
    public static class ProjectileRuntime
    {
        const int Start = 0;
        const int Move = 1;
        const int Hit = 2;
        const int Destroy = 3;

        static readonly List<SpellProjectileLaunch> Launches = new();
        static readonly List<Shot> Shots = new();
        static readonly List<ProjectileView> Views = new();
        static readonly List<ulong> Query = new();
        static readonly List<ulong> Extra = new();
        static float _seconds = 1f / 30f;
        static ulong _nextId = 1;

        /// <summary>装入本场战斗的发射表。重复调用会清掉仍在飞的弹道。</summary>
        public static void Install(IReadOnlyList<SpellProjectileLaunch> launches, float secondsPerFrame)
        {
            Clear();
            if (secondsPerFrame > 0f)
                _seconds = secondsPerFrame;
            if (launches == null)
                return;
            for (var index = 0; index < launches.Count; index++)
            {
                if (launches[index] != null)
                    Launches.Add(launches[index]);
            }
        }

        /// <summary>清掉发射表和仍在飞的弹道。</summary>
        public static void Clear()
        {
            Launches.Clear();
            Shots.Clear();
            Views.Clear();
            _nextId = 1;
            _seconds = 1f / 30f;
        }

        /// <summary>
        ///     这个事件如果配了弹道，就创建一颗并带走事件上的标签、Buff 和条件。
        ///     调用方不要再按事件直接授予 Buff。
        /// </summary>
        internal static bool TrySpawn(
            EntityManager entityManager,
            BlobAssetReference<SpellCatalogBlob> catalog,
            in SpellInstanceElement instance,
            in SpellEventDefinition evt,
            int eventIndex)
        {
            SpellProjectileLaunch launch = null;
            for (var index = 0; index < Launches.Count; index++)
            {
                var row = Launches[index];
                if (row.Spell.Value != instance.SpellId.Value || row.EventIndex != eventIndex)
                    continue;
                launch = row;
                break;
            }

            if (launch == null)
                return false;

            Shots.Add(CreateShot(
                entityManager,
                catalog,
                instance.OwnerStableId,
                instance.CastMark,
                evt,
                launch));
            return true;
        }

        /// <summary>
        ///     按一条发射和来源单位创建预览弹道。不带标签和 Buff，条件直接通过。
        ///     来源不在场时从原点沿前方飞出。
        /// </summary>
        public static void SpawnPreview(
            EntityManager entityManager,
            SpellProjectileLaunch launch,
            ulong sourceStableId)
        {
            if (launch == null)
                return;
            var evt = new SpellEventDefinition { TargetCondition = -1 };
            Shots.Clear();
            Shots.Add(CreateShot(entityManager, default, sourceStableId, 0, evt, launch));
            Publish();
        }

        static Shot CreateShot(
            EntityManager entityManager,
            BlobAssetReference<SpellCatalogBlob> catalog,
            ulong source,
            long castMark,
            in SpellEventDefinition evt,
            SpellProjectileLaunch launch)
        {
            var shot = new Shot
            {
                Id = _nextId++,
                ProjectileId = launch.ProjectileId,
                Source = source,
                CastMark = castMark,
                IgnoreCast = evt.IgnoreCastMask,
                Match = evt.Match,
                Condition = evt.TargetCondition,
                Motion = launch.Motion == SpellProjectileLaunch.Homing
                    ? SpellProjectileLaunch.Homing
                    : SpellProjectileLaunch.Linear,
                Speed = launch.Speed < 0f ? 0f : launch.Speed,
                Distance = launch.Distance < 0f ? 0f : launch.Distance,
                RadiusStart = launch.RadiusStart < 0f ? 0f : launch.RadiusStart,
                RadiusEnd = launch.RadiusEnd < 0f ? 0f : launch.RadiusEnd,
                DestroyOnHit = launch.DestroyOnHit,
                Dodgeable = launch.Dodgeable,
                StartFrames = Frames(launch.StartSeconds),
                HitFrames = Frames(launch.HitSeconds),
                DestroyFrames = Frames(launch.DestroySeconds),
                Phase = Start
            };
            CopySlice(catalog, evt.TagStart, evt.TagCount, true, shot);
            CopySlice(catalog, evt.BuffStart, evt.BuffCount, false, shot);
            var hasPose = SpellSpaceAccess.TryGetPose(
                entityManager,
                shot.Source,
                out var position,
                out var facing,
                out _);
            PlaceOrigin(shot, launch, hasPose, position, facing);

            if (shot.Motion == SpellProjectileLaunch.Homing)
                shot.Target = PickTarget(entityManager, shot);
            return shot;
        }

        /// <summary>
        ///     推进全部弹道。创建阶段不判定，移动阶段每帧判定。
        ///     命中后播放命中表现，播完回到移动，或进入销毁。
        /// </summary>
        public static void Tick(EntityManager entityManager, BlobAssetReference<TagCatalogBlob> tags)
        {
            for (var index = 0; index < Shots.Count; index++)
                Step(entityManager, tags, Shots[index]);

            Publish();

            for (var index = Shots.Count - 1; index >= 0; index--)
            {
                if (Shots[index].Dead)
                    Shots.RemoveAt(index);
            }
        }

        static void Publish()
        {
            Views.Clear();
            for (var index = 0; index < Shots.Count; index++)
            {
                var shot = Shots[index];
                Views.Add(new ProjectileView
                {
                    Id = shot.Id,
                    ProjectileId = shot.ProjectileId,
                    Phase = shot.Dead ? Destroy : shot.Phase,
                    PhaseTime = shot.Elapsed * _seconds,
                    X = (float)shot.Position.X,
                    Y = (float)shot.Position.Y,
                    Z = (float)shot.Position.Z,
                    ForwardX = (float)shot.Forward.X,
                    ForwardY = (float)shot.Forward.Y,
                    ForwardZ = (float)shot.Forward.Z
                });
            }
        }

        /// <summary>按运行时编号读取这一颗弹道现在的位置和朝向。</summary>
        public static bool TryGetPose(ulong shotId, out ProjectilePose pose)
        {
            pose = default;
            if (shotId == 0)
                return false;
            for (var index = 0; index < Shots.Count; index++)
            {
                var shot = Shots[index];
                if (shot.Id != shotId || shot.Dead)
                    continue;
                pose.Id = shot.Id;
                pose.Phase = shot.Phase;
                pose.X = (float)shot.Position.X;
                pose.Y = (float)shot.Position.Y;
                pose.Z = (float)shot.Position.Z;
                pose.ForwardX = (float)shot.Forward.X;
                pose.ForwardY = (float)shot.Forward.Y;
                pose.ForwardZ = (float)shot.Forward.Z;
                pose.SpeedPerTick = shot.Speed;
                pose.StepSeconds = _seconds;
                return true;
            }

            return false;
        }

        /// <summary>
        ///     放进一批已经处于移动阶段的直线弹道，给负载测试用。
        ///     会清掉场上原有的弹道。rejectHits 为真时带一个无法层级匹配的标签，查询照常做，但不会进入命中阶段。
        /// </summary>
        internal static void SeedLoad(
            int count,
            float speed,
            float distance,
            float radius,
            float spacing,
            bool rejectHits)
        {
            Shots.Clear();
            Views.Clear();
            _nextId = 1;
            _seconds = 1f / 30f;
            const int columns = 100;
            for (var index = 0; index < count; index++)
            {
                var x = (index % columns) * spacing - columns * spacing * 0.5f;
                var z = index / columns * 0.25f;
                var shot = new Shot
                {
                    Id = _nextId++,
                    Motion = SpellProjectileLaunch.Linear,
                    Speed = speed,
                    Distance = distance,
                    RadiusStart = radius,
                    RadiusEnd = radius,
                    Phase = Move,
                    Position = new Vector3d((Fixed64)x, Fixed64.Zero, (Fixed64)z),
                    Forward = new Vector3d(Fixed64.Zero, Fixed64.Zero, Fixed64.One),
                    Condition = -1,
                    Match = TagMatch.None
                };
                if (rejectHits)
                    shot.Tags.Add(1);
                Shots.Add(shot);
            }

            Publish();
        }

        /// <summary>把当前仍在飞的弹道复制出去。</summary>
        public static void CopyViews(List<ProjectileView> into)
        {
            if (into == null)
                return;
            into.Clear();
            for (var index = 0; index < Views.Count; index++)
                into.Add(Views[index]);
        }

        /// <summary>躲避正在追这个目标、并且标记为可躲避的弹道。已经命中的不再撤回。</summary>
        public static void TryDodge(ulong targetStableId)
        {
            if (targetStableId == 0)
                return;
            for (var index = 0; index < Shots.Count; index++)
            {
                var shot = Shots[index];
                if (!shot.Dodgeable
                    || shot.Motion != SpellProjectileLaunch.Homing
                    || shot.Target != targetStableId
                    || shot.Phase == Hit
                    || shot.Phase == Destroy)
                    continue;
                shot.Dodged = true;
            }
        }

        static void Step(EntityManager entityManager, BlobAssetReference<TagCatalogBlob> tags, Shot shot)
        {
            for (var guard = 0; guard < 4 && !shot.Dead; guard++)
            {
                if (shot.Dodged && shot.Phase != Destroy)
                {
                    shot.Dodged = false;
                    Enter(shot, Destroy);
                    continue;
                }

                if (shot.Phase == Start)
                {
                    if (shot.Elapsed < shot.StartFrames)
                    {
                        shot.Elapsed++;
                        return;
                    }

                    Enter(shot, Move);
                    continue;
                }

                if (shot.Phase == Hit)
                {
                    if (shot.Elapsed < shot.HitFrames)
                    {
                        shot.Elapsed++;
                        return;
                    }

                    Enter(shot, shot.EndAfter ? Destroy : Move);
                    continue;
                }

                if (shot.Phase == Destroy)
                {
                    if (shot.Elapsed < shot.DestroyFrames)
                    {
                        shot.Elapsed++;
                        return;
                    }

                    shot.Dead = true;
                    return;
                }

                var changed = MoveAndHit(entityManager, tags, shot);
                if (!changed)
                    return;
            }
        }

        static bool MoveAndHit(EntityManager entityManager, BlobAssetReference<TagCatalogBlob> tags, Shot shot)
        {
            shot.Elapsed++;
            if (shot.Motion == SpellProjectileLaunch.Homing && shot.Target != 0)
                return Home(entityManager, tags, shot);

            var limit = (Fixed64)shot.Distance;
            var remain = limit - shot.Traveled;
            if (remain < Fixed64.Zero)
                remain = Fixed64.Zero;
            var step = (Fixed64)shot.Speed;
            if (step < Fixed64.Zero)
                step = Fixed64.Zero;
            if (step > remain)
                step = remain;
            var previous = shot.Position;
            if (step > Fixed64.Zero)
                shot.Position = AddScaled(shot.Position, shot.Forward, step);
            shot.Traveled += step;
            var radius = Radius(shot);
            if (shot.Motion == SpellProjectileLaunch.Linear)
            {
                var hit = FirstHit(entityManager, tags, shot, previous, shot.Position, radius);
                if (hit != 0)
                {
                    Accept(entityManager, shot, hit, shot.DestroyOnHit || shot.Traveled >= limit);
                    return true;
                }
            }

            if (shot.Traveled >= limit)
            {
                Enter(shot, Destroy);
                return true;
            }

            return false;
        }

        static bool Home(EntityManager entityManager, BlobAssetReference<TagCatalogBlob> tags, Shot shot)
        {
            if (!SpellSpaceAccess.TryGetPose(entityManager, shot.Target, out var target, out _, out _))
            {
                Enter(shot, Destroy);
                return true;
            }

            var offset = new Vector3d(
                target.X - shot.Position.X,
                target.Y - shot.Position.Y,
                target.Z - shot.Position.Z);
            var distance = Length(offset);
            var speed = (Fixed64)shot.Speed;
            if (speed < Fixed64.Zero)
                speed = Fixed64.Zero;
            var radius = (Fixed64)shot.RadiusStart;
            if (radius < Fixed64.Zero)
                radius = Fixed64.Zero;
            if (distance <= radius || (speed > Fixed64.Zero && distance <= speed))
            {
                shot.Position = target;
                if (Accepts(entityManager, tags, shot, shot.Target))
                    Accept(entityManager, shot, shot.Target, shot.DestroyOnHit);
                else
                {
                    Enter(shot, Destroy);
                    return true;
                }

                return true;
            }

            shot.Forward = Unit(offset);
            shot.Position = AddScaled(shot.Position, shot.Forward, speed);
            return false;
        }

        static ulong FirstHit(
            EntityManager entityManager,
            BlobAssetReference<TagCatalogBlob> tags,
            Shot shot,
            Vector3d previous,
            Vector3d current,
            Fixed64 radius)
        {
            if (radius <= Fixed64.Zero)
                return 0;

            Query.Clear();
            var moved = previous.X != current.X || previous.Y != current.Y || previous.Z != current.Z;
            if (moved)
                SpellSpaceAccess.QueryLine(entityManager, previous, current, radius, Query);
            SpellSpaceAccess.QuerySphere(entityManager, current, radius, Extra);
            for (var index = 0; index < Query.Count; index++)
            {
                if (Accepts(entityManager, tags, shot, Query[index]))
                    return Query[index];
            }

            for (var index = 0; index < Extra.Count; index++)
            {
                if (Accepts(entityManager, tags, shot, Extra[index]))
                    return Extra[index];
            }

            return 0;
        }

        static bool Accepts(
            EntityManager entityManager,
            BlobAssetReference<TagCatalogBlob> tags,
            Shot shot,
            ulong id)
        {
            if (id == 0 || id == shot.Source || shot.Seen.Contains(id))
                return false;
            if (!BuffEffectSystems.TryFindStableId(entityManager, id, out var entity))
                return false;
            if (shot.Tags.Count == 0)
                return Passes(entityManager, shot, id);
            if (!TagCatalog.IsHierarchy(shot.Match))
                return false;

            var matched = false;
            for (var index = 0; index < shot.Tags.Count; index++)
            {
                var query = new TagId(shot.Tags[index]);
                matched = shot.IgnoreCast == 0
                    ? BuffAccess.MatchesCastTag(entityManager, entity, query, shot.Match, shot.CastMark, tags)
                    : BuffAccess.MatchesTag(entityManager, entity, query, shot.Match, tags);
                if (matched)
                    break;
            }

            return matched && Passes(entityManager, shot, id);
        }

        /// <summary>
        ///     条件按当前来源和目标算。来源已经不在时，条件不再拦截命中，授予会在后面被跳过。
        /// </summary>
        static bool Passes(EntityManager entityManager, Shot shot, ulong target)
        {
            if (!BuffEffectSystems.TryFindStableId(entityManager, shot.Source, out _))
                return true;
            return FormulaProgram.Passes(Programs(entityManager), shot.Condition, entityManager, target, shot.Source);
        }

        static void Accept(EntityManager entityManager, Shot shot, ulong target, bool endAfter)
        {
            shot.Seen.Add(target);
            shot.EndAfter = endAfter;
            Grant(entityManager, shot, target);
            Enter(shot, Hit);
        }

        /// <summary>来源还在才入队。公式在 Buff 流水线里按当时的来源和目标计算，这里不抄属性。</summary>
        static void Grant(EntityManager entityManager, Shot shot, ulong target)
        {
            if (!BuffEffectSystems.TryFindStableId(entityManager, shot.Source, out _))
                return;
            for (var index = 0; index < shot.Buffs.Count; index++)
            {
                var id = shot.Buffs[index];
                if (id == 0)
                    continue;
                BuffAccess.TryCreate(entityManager, new BuffId(id), target, shot.Source);
            }
        }

        static ulong PickTarget(EntityManager entityManager, Shot shot)
        {
            Query.Clear();
            SpellSpaceAccess.QuerySphere(entityManager, shot.Position, (Fixed64)16000f, Query);
            var best = 0UL;
            var bestDistance = 0f;
            for (var index = 0; index < Query.Count; index++)
            {
                var id = Query[index];
                if (id == 0 || id == shot.Source)
                    continue;
                if (!SpellSpaceAccess.TryGetPose(entityManager, id, out var position, out _, out _))
                    continue;
                var offset = new Vector3d(
                    position.X - shot.Position.X,
                    position.Y - shot.Position.Y,
                    position.Z - shot.Position.Z);
                var distance = (float)Length(offset);
                if (best != 0 && distance >= bestDistance)
                    continue;
                best = id;
                bestDistance = distance;
            }

            return best;
        }

        static FormulaProgram[] Programs(EntityManager entityManager)
        {
            using var query = entityManager.CreateEntityQuery(ComponentType.ReadOnly<SpellConditionPrograms>());
            if (query.CalculateEntityCount() != 1)
                return Array.Empty<FormulaProgram>();
            var items = entityManager.GetComponentData<SpellConditionPrograms>(query.GetSingletonEntity()).Items;
            return items ?? Array.Empty<FormulaProgram>();
        }

        static void CopySlice(
            BlobAssetReference<SpellCatalogBlob> catalog,
            int start,
            int count,
            bool tags,
            Shot shot)
        {
            if (count <= 0 || !catalog.IsCreated)
                return;
            ref var root = ref catalog.Value;
            var length = tags ? root.Tags.Length : root.Buffs.Length;
            for (var index = 0; index < count; index++)
            {
                var cursor = start + index;
                if ((uint)cursor >= (uint)length)
                    break;
                if (tags)
                    shot.Tags.Add(root.Tags[cursor].Value);
                else
                    shot.Buffs.Add(root.Buffs[cursor].Value);
            }
        }

        static void Enter(Shot shot, int phase)
        {
            shot.Phase = phase;
            shot.Elapsed = 0;
        }

        static Fixed64 Radius(Shot shot)
        {
            var limit = (Fixed64)shot.Distance;
            var t = limit <= Fixed64.Zero ? Fixed64.One : shot.Traveled / limit;
            if (t < Fixed64.Zero)
                t = Fixed64.Zero;
            if (t > Fixed64.One)
                t = Fixed64.One;
            var start = (Fixed64)shot.RadiusStart;
            var end = (Fixed64)shot.RadiusEnd;
            return start + (end - start) * t;
        }

        static int Frames(float seconds)
        {
            if (seconds <= 0f)
                return 0;
            var step = _seconds <= 0f ? 1f / 30f : _seconds;
            var count = (int)Math.Ceiling(seconds / step - 0.0001f);
            return count < 1 ? 1 : count;
        }

        static void PlaceOrigin(
            Shot shot,
            SpellProjectileLaunch launch,
            bool hasPose,
            Vector3d position,
            Vector3d facing)
        {
            if (launch.WorldOffset || !hasPose)
            {
                shot.Position = new Vector3d((Fixed64)launch.OffsetX, (Fixed64)launch.OffsetY, (Fixed64)launch.OffsetZ);
                shot.Forward = new Vector3d(Fixed64.Zero, Fixed64.Zero, Fixed64.One);
                return;
            }

            var offset = InFacing(facing, launch.OffsetX, launch.OffsetY, launch.OffsetZ);
            shot.Position = new Vector3d(position.X + offset.X, position.Y + offset.Y, position.Z + offset.Z);
            shot.Forward = Unit(facing);
        }

        static Vector3d InFacing(Vector3d facing, float x, float y, float z)
        {
            var fx = (float)facing.X;
            var fy = (float)facing.Y;
            var fz = (float)facing.Z;
            var length = (float)Math.Sqrt(fx * fx + fy * fy + fz * fz);
            if (length <= 0.0001f)
            {
                fx = 0f;
                fy = 0f;
                fz = 1f;
                length = 1f;
            }

            fx /= length;
            fy /= length;
            fz /= length;
            var rx = fz;
            var ry = 0f;
            var rz = -fx;
            var rightLength = (float)Math.Sqrt(rx * rx + rz * rz);
            if (rightLength <= 0.0001f)
            {
                rx = 1f;
                ry = 0f;
                rz = 0f;
            }
            else
            {
                rx /= rightLength;
                rz /= rightLength;
            }

            var ux = ry * fz - rz * fy;
            var uy = rz * fx - rx * fz;
            var uz = rx * fy - ry * fx;
            return new Vector3d(
                (Fixed64)(rx * x + ux * y + fx * z),
                (Fixed64)(ry * x + uy * y + fy * z),
                (Fixed64)(rz * x + uz * y + fz * z));
        }

        static Vector3d Unit(Vector3d value)
        {
            var length = Length(value);
            if (length <= Fixed64.Zero)
                return new Vector3d(Fixed64.Zero, Fixed64.Zero, Fixed64.One);
            return new Vector3d(value.X / length, value.Y / length, value.Z / length);
        }

        static Fixed64 Length(Vector3d value)
        {
            var x = (float)value.X;
            var y = (float)value.Y;
            var z = (float)value.Z;
            return (Fixed64)Math.Sqrt(x * x + y * y + z * z);
        }

        static Vector3d AddScaled(Vector3d origin, Vector3d direction, Fixed64 scale)
        {
            return new Vector3d(
                origin.X + direction.X * scale,
                origin.Y + direction.Y * scale,
                origin.Z + direction.Z * scale);
        }

        sealed class Shot
        {
            public readonly List<ulong> Buffs = new();
            public readonly List<ulong> Seen = new();
            public readonly List<ulong> Tags = new();
            public long CastMark;
            public int Condition;
            public bool Dead;
            public int DestroyFrames;
            public bool DestroyOnHit;
            public bool Dodged;
            public bool Dodgeable;
            public int Elapsed;
            public bool EndAfter;
            public Vector3d Forward;
            public int HitFrames;
            public ulong Id;
            public byte IgnoreCast;
            public TagMatch Match;
            public byte Motion;
            public int Phase;
            public Vector3d Position;
            public ulong ProjectileId;
            public float RadiusEnd;
            public float RadiusStart;
            public ulong Source;
            public float Speed;
            public float Distance;
            public int StartFrames;
            public ulong Target;
            public Fixed64 Traveled;
        }
    }
}
