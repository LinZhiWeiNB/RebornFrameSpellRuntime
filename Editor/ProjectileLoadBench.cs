using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using FixedMathSharp;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace RebornFrame.Spell.Editor
{
    /// <summary>
    ///     一万颗直线弹道的负载。比较现在的列表、主线程结构体，以及 Burst 写组件这三条位移路径，
    ///     再量命中查询、逐个取姿态，和跟随加群组下标。
    /// </summary>
    public static class ProjectileLoadBench
    {
        public const int ShotCount = 10000;
        public const int UnitCount = 400;
        const float Speed = 2f;
        const float Distance = 400f;
        const float Spacing = 1.5f;
        const float HitRadius = 1.25f;

        /// <summary>跑完全部对照，返回可以贴出来的报告。</summary>
        [MenuItem("Reborn/弹道负载 10000")]
        public static void Menu()
        {
            var text = Run();
            var path = ReportPath();
            File.WriteAllText(path, text);
            UnityEngine.Debug.Log(text + "\n写到 " + path);
        }

        /// <summary>跑完全部对照。</summary>
        public static string Run()
        {
            var report = new StringBuilder();
            report.AppendLine("弹道负载 " + ShotCount.ToString(CultureInfo.InvariantCulture)
                               + " 颗，单位 " + UnitCount.ToString(CultureInfo.InvariantCulture) + " 个");
            World world = null;
            SpellStartup startup = null;
            EntityQuery motionQuery = default;
            var hasMotion = false;
            try
            {
                world = new World("ProjectileLoadBench");
                startup = new SpellStartup();
                startup.AddTags(new[]
                {
                    new TagDefinition
                    {
                        Id = TagId.Combine(1, 1),
                        ParentId = LibraryTags.None
                    }
                });
                startup.Start(world);
                PlaceUnits(startup, world.EntityManager);

                ProjectileRuntime.SeedLoad(ShotCount, Speed, Distance, 0f, Spacing, false);
                var motionTicks = TimeTicks(world.EntityManager, out var motionMs);
                var poseMs = TimePoseLookups();
                var copy = new List<ProjectileView>(ShotCount);
                ProjectileRuntime.CopyViews(copy);
                var managedFollowMs = TimeManagedFollow(copy);
                var burstFollowMs = TimeBurstFollow(copy);

                ProjectileRuntime.SeedLoad(ShotCount, Speed, Distance, HitRadius, Spacing, true);
                var hitTicks = TimeTicks(world.EntityManager, out var hitMs);

                var structMs = TimeStructMotion();
                motionQuery = CreateMotionEntities(world.EntityManager, out var createMs);
                hasMotion = true;
                var entityTicks = TimeEntityMotion(world.EntityManager, motionQuery, out var entityMs);

                report.AppendLine("当前运行时只移动  " + Line(motionMs, motionTicks));
                report.AppendLine("结构体数组只移动  " + Line(structMs, entityTicks));
                report.AppendLine("ECS 组件只移动    " + Line(entityMs, entityTicks)
                                   + "  创建实体 " + createMs.ToString("0.00", CultureInfo.InvariantCulture) + " ms");
                report.AppendLine("当前运行时移动+查询 " + Line(hitMs, hitTicks));
                report.AppendLine("逐个 TryGetPose   " + Once(poseMs));
                report.AppendLine("数组跟随+群组     " + Once(managedFollowMs));
                report.AppendLine("Burst 跟随+群组   " + Once(burstFollowMs));
                report.AppendLine();
                report.AppendLine(Conclude(motionMs, motionTicks, structMs, entityMs, entityTicks, hitMs, hitTicks, poseMs, managedFollowMs, burstFollowMs));
            }
            finally
            {
                if (hasMotion && world != null && world.IsCreated)
                    motionQuery.Dispose();
                ProjectileRuntime.Clear();
                startup?.Dispose();
                if (world != null && world.IsCreated)
                    world.Dispose();
            }

            return report.ToString();
        }

        static void PlaceUnits(SpellStartup startup, EntityManager entityManager)
        {
            const int columns = 20;
            for (var index = 0; index < UnitCount; index++)
            {
                var entity = entityManager.CreateEntity();
                startup.InitializeUnit(entity, (ulong)(index + 1));
                var x = (index % columns) * Spacing * 2f - columns * Spacing;
                var z = 4f + index / columns * 1.5f;
                SpellSpaceAccess.TryPlace(
                    entityManager,
                    (ulong)(index + 1),
                    new Vector3d((Fixed64)x, Fixed64.Zero, (Fixed64)z),
                    new Vector3d(Fixed64.Zero, Fixed64.Zero, Fixed64.One),
                    Fixed64.One);
            }
        }

        static int TimeTicks(EntityManager entityManager, out double milliseconds)
        {
            var tags = default(BlobAssetReference<TagCatalogBlob>);
            ProjectileRuntime.Tick(entityManager, tags);
            var watch = Stopwatch.StartNew();
            ProjectileRuntime.Tick(entityManager, tags);
            watch.Stop();
            var repeats = watch.Elapsed.TotalMilliseconds > 1000d ? 1 : 8;
            watch.Restart();
            for (var index = 0; index < repeats; index++)
                ProjectileRuntime.Tick(entityManager, tags);
            watch.Stop();
            milliseconds = watch.Elapsed.TotalMilliseconds;
            return repeats;
        }

        static double TimePoseLookups()
        {
            var sum = 0f;
            var watch = Stopwatch.StartNew();
            for (var id = 1UL; id <= (ulong)ShotCount; id++)
            {
                if (ProjectileRuntime.TryGetPose(id, out var pose))
                    sum += pose.Z + pose.ForwardZ;
            }

            watch.Stop();
            if (sum == float.MinValue)
                UnityEngine.Debug.Log(sum);
            return watch.Elapsed.TotalMilliseconds;
        }

        static double TimeManagedFollow(List<ProjectileView> views)
        {
            var camera = new Vector3(0f, 0f, -1f);
            var sum = 0f;
            var groups = 0;
            var watch = Stopwatch.StartNew();
            for (var index = 0; index < views.Count; index++)
            {
                var view = views[index];
                var position = new Vector3(view.X, view.Y, view.Z);
                var forward = new Vector3(view.ForwardX, view.ForwardY, view.ForwardZ);
                var extra = 0.008f;
                var step = 1f / 30f;
                var velocity = forward.sqrMagnitude <= 0.0001f
                    ? Vector3.zero
                    : forward.normalized * (Speed / step);
                position += velocity * extra;
                groups += GroupOf(forward, camera, 0f, 8);
                sum += position.z;
            }

            watch.Stop();
            if (sum == float.MinValue)
                UnityEngine.Debug.Log(groups);
            return watch.Elapsed.TotalMilliseconds;
        }

        static double TimeBurstFollow(List<ProjectileView> views)
        {
            var count = views.Count;
            using var position = new NativeArray<float3>(count, Allocator.TempJob);
            using var forward = new NativeArray<float3>(count, Allocator.TempJob);
            using var outPosition = new NativeArray<float3>(count, Allocator.TempJob);
            using var outGroup = new NativeArray<int>(count, Allocator.TempJob);
            for (var index = 0; index < count; index++)
            {
                var view = views[index];
                position[index] = new float3(view.X, view.Y, view.Z);
                forward[index] = new float3(view.ForwardX, view.ForwardY, view.ForwardZ);
            }

            var job = new FollowGroupJob
            {
                Position = position,
                Forward = forward,
                Extra = 0.008f,
                Speed = Speed,
                Step = 1f / 30f,
                CameraForward = new float3(0f, 0f, -1f),
                OffsetDegrees = 0f,
                GroupCount = 8,
                OutPosition = outPosition,
                OutGroup = outGroup
            };
            job.Schedule(count, 64).Complete();
            var watch = Stopwatch.StartNew();
            job.Schedule(count, 64).Complete();
            watch.Stop();
            if (outPosition[0].z == float.MinValue)
                UnityEngine.Debug.Log(outGroup[0]);
            return watch.Elapsed.TotalMilliseconds;
        }

        static double TimeStructMotion()
        {
            var shots = new MotionShot[ShotCount];
            const int columns = 100;
            for (var index = 0; index < shots.Length; index++)
            {
                var x = (index % columns) * Spacing - columns * Spacing * 0.5f;
                var z = index / columns * 0.25f;
                shots[index] = new MotionShot
                {
                    Position = new Vector3d((Fixed64)x, Fixed64.Zero, (Fixed64)z),
                    Forward = new Vector3d(Fixed64.Zero, Fixed64.Zero, Fixed64.One),
                    Speed = (Fixed64)Speed,
                    Distance = (Fixed64)Distance
                };
            }

            Step(shots);
            const int repeats = 8;
            var watch = Stopwatch.StartNew();
            for (var tick = 0; tick < repeats; tick++)
                Step(shots);
            watch.Stop();
            if (shots[0].Traveled < Fixed64.Zero)
                UnityEngine.Debug.Log(shots[0].Traveled);
            return watch.Elapsed.TotalMilliseconds;
        }

        static void Step(MotionShot[] shots)
        {
            for (var index = 0; index < shots.Length; index++)
            {
                var shot = shots[index];
                var remain = shot.Distance - shot.Traveled;
                if (remain < Fixed64.Zero)
                    remain = Fixed64.Zero;
                var step = shot.Speed;
                if (step > remain)
                    step = remain;
                if (step > Fixed64.Zero)
                {
                    shot.Position = new Vector3d(
                        shot.Position.X + shot.Forward.X * step,
                        shot.Position.Y + shot.Forward.Y * step,
                        shot.Position.Z + shot.Forward.Z * step);
                    shot.Traveled += step;
                }

                shots[index] = shot;
            }
        }

        static EntityQuery CreateMotionEntities(EntityManager entityManager, out double milliseconds)
        {
            var watch = Stopwatch.StartNew();
            var archetype = entityManager.CreateArchetype(typeof(ShotMotion));
            using var entities = new NativeArray<Entity>(ShotCount, Allocator.Temp);
            entityManager.CreateEntity(archetype, entities);
            const int columns = 100;
            for (var index = 0; index < entities.Length; index++)
            {
                var x = (index % columns) * Spacing - columns * Spacing * 0.5f;
                var z = index / columns * 0.25f;
                entityManager.SetComponentData(entities[index], new ShotMotion
                {
                    Position = new float3(x, 0f, z),
                    Forward = new float3(0f, 0f, 1f),
                    Speed = Speed,
                    Distance = Distance
                });
            }

            watch.Stop();
            milliseconds = watch.Elapsed.TotalMilliseconds;
            return entityManager.CreateEntityQuery(typeof(ShotMotion));
        }

        static int TimeEntityMotion(EntityManager entityManager, EntityQuery query, out double milliseconds)
        {
            var warmup = new StepShotJob
            {
                Motion = entityManager.GetComponentTypeHandle<ShotMotion>(false)
            };
            warmup.Schedule(query, default).Complete();
            const int repeats = 8;
            var watch = Stopwatch.StartNew();
            for (var tick = 0; tick < repeats; tick++)
            {
                var job = new StepShotJob
                {
                    Motion = entityManager.GetComponentTypeHandle<ShotMotion>(false)
                };
                job.Schedule(query, default).Complete();
            }

            watch.Stop();
            milliseconds = watch.Elapsed.TotalMilliseconds;
            return repeats;
        }

        static int GroupOf(Vector3 forward, Vector3 cameraForward, float offsetDegrees, int count)
        {
            var flatForward = new Vector3(forward.x, 0f, forward.z);
            var flatCamera = new Vector3(cameraForward.x, 0f, cameraForward.z);
            if (flatForward.sqrMagnitude <= 0.0001f || flatCamera.sqrMagnitude <= 0.0001f || count <= 0)
                return 0;
            var angle = Vector3.SignedAngle(-flatCamera.normalized, flatForward.normalized, Vector3.up);
            if (angle < 0f)
                angle += 360f;
            angle -= offsetDegrees;
            angle %= 360f;
            if (angle < 0f)
                angle += 360f;
            var sector = 360f / count;
            var index = Mathf.FloorToInt((angle + sector * 0.5f) / sector) % count;
            if (index < 0)
                index += count;
            return index;
        }

        static string Line(double milliseconds, int ticks)
        {
            var per = ticks <= 0 ? 0d : milliseconds / ticks;
            return per.ToString("0.000", CultureInfo.InvariantCulture) + " ms/拍  共 "
                   + ticks.ToString(CultureInfo.InvariantCulture) + " 拍";
        }

        static string Once(double milliseconds)
        {
            return milliseconds.ToString("0.000", CultureInfo.InvariantCulture) + " ms/帧";
        }

        static string Conclude(
            double motionMs,
            int motionTicks,
            double structMs,
            double entityMs,
            int entityTicks,
            double hitMs,
            int hitTicks,
            double poseMs,
            double managedFollowMs,
            double burstFollowMs)
        {
            var motion = motionTicks <= 0 ? 0d : motionMs / motionTicks;
            var packed = entityTicks <= 0 ? 0d : structMs / entityTicks;
            var entity = entityTicks <= 0 ? 0d : entityMs / entityTicks;
            var hit = hitTicks <= 0 ? 0d : hitMs / hitTicks;
            var lines = new StringBuilder();
            lines.Append("位移：当前列表 ").Append(motion.ToString("0.000", CultureInfo.InvariantCulture))
                .Append(" ms，结构体 ").Append(packed.ToString("0.000", CultureInfo.InvariantCulture))
                .Append(" ms，ECS ").Append(entity.ToString("0.000", CultureInfo.InvariantCulture))
                .AppendLine(" ms。");
            lines.Append("查询把这一拍拉到 ").Append(hit.ToString("0.000", CultureInfo.InvariantCulture))
                .AppendLine(" ms。命中仍走空间格子，实体上的位移改不了这段查询。");
            lines.Append("跟随：逐个查找 ").Append(poseMs.ToString("0.000", CultureInfo.InvariantCulture))
                .Append(" ms，读一次数组再算跟随和群组 ").Append(managedFollowMs.ToString("0.000", CultureInfo.InvariantCulture))
                .Append(" ms，Burst ").Append(burstFollowMs.ToString("0.000", CultureInfo.InvariantCulture))
                .AppendLine(" ms。");
            if (poseMs > managedFollowMs * 3d && poseMs > 1d)
                lines.AppendLine("跟随慢在按编号线性查找。密排数组或组件都能去掉这段查找，计算本身不是大头。");
            else if (burstFollowMs + 0.05d < managedFollowMs && managedFollowMs > 0.5d)
                lines.AppendLine("群组和插值在一万颗上值得放进 Job。写到骨骼仍回到主线程。");
            else
                lines.AppendLine("一万颗的跟随和群组下标都还很短。Job 省下的时间盖不过把结果写回骨骼。");
            if (hit > motion * 4d && hit > 1d)
                lines.AppendLine("弹道要不要放进 ECS，不由移动决定。查询仍是这一拍里更长的那一段。");
            else if (entity + 0.05d < motion && motion > 0.5d)
                lines.AppendLine("位移本身已经长到值得用组件并行写。");
            else
                lines.AppendLine("这一万颗的位移还没有长到需要换存储。");
            return lines.ToString();
        }

        static string ReportPath()
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/projectile-bench.txt"));
        }

        struct MotionShot
        {
            public Vector3d Position;
            public Vector3d Forward;
            public Fixed64 Speed;
            public Fixed64 Distance;
            public Fixed64 Traveled;
        }

        struct ShotMotion : IComponentData
        {
            public float3 Position;
            public float3 Forward;
            public float Speed;
            public float Traveled;
            public float Distance;
        }

        [BurstCompile(CompileSynchronously = true)]
        struct StepShotJob : IJobChunk
        {
            public ComponentTypeHandle<ShotMotion> Motion;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in Unity.Burst.Intrinsics.v128 chunkEnabledMask)
            {
                var shots = chunk.GetNativeArray(ref Motion);
                var enumerator = new ChunkEntityEnumerator(useEnabledMask, chunkEnabledMask, chunk.Count);
                while (enumerator.NextEntityIndex(out var index))
                {
                    var shot = shots[index];
                    var remain = shot.Distance - shot.Traveled;
                    if (remain < 0f)
                        remain = 0f;
                    var step = shot.Speed;
                    if (step > remain)
                        step = remain;
                    if (step > 0f)
                    {
                        shot.Position += shot.Forward * step;
                        shot.Traveled += step;
                    }

                    shots[index] = shot;
                }
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        struct FollowGroupJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> Position;
            [ReadOnly] public NativeArray<float3> Forward;
            public float Extra;
            public float Speed;
            public float Step;
            public float3 CameraForward;
            public float OffsetDegrees;
            public int GroupCount;
            public NativeArray<float3> OutPosition;
            public NativeArray<int> OutGroup;

            public void Execute(int index)
            {
                var forward = Forward[index];
                var flatForward = new float3(forward.x, 0f, forward.z);
                var length = math.lengthsq(flatForward);
                var direction = length <= 0.0001f ? float3.zero : flatForward * math.rsqrt(length);
                OutPosition[index] = Position[index] + direction * (Speed / Step) * Extra;
                OutGroup[index] = Group(forward, CameraForward, OffsetDegrees, GroupCount);
            }

            static int Group(float3 forward, float3 cameraForward, float offsetDegrees, int count)
            {
                var flatForward = new float3(forward.x, 0f, forward.z);
                var flatCamera = new float3(cameraForward.x, 0f, cameraForward.z);
                if (math.lengthsq(flatForward) <= 0.0001f || math.lengthsq(flatCamera) <= 0.0001f || count <= 0)
                    return 0;
                flatForward = math.normalizesafe(flatForward);
                flatCamera = math.normalizesafe(flatCamera);
                var from = -flatCamera;
                var dot = math.dot(from, flatForward);
                var crossY = from.z * flatForward.x - from.x * flatForward.z;
                var angle = math.degrees(math.atan2(crossY, dot));
                if (angle < 0f)
                    angle += 360f;
                angle -= offsetDegrees;
                angle %= 360f;
                if (angle < 0f)
                    angle += 360f;
                var sector = 360f / count;
                var group = (int)math.floor((angle + sector * 0.5f) / sector) % count;
                if (group < 0)
                    group += count;
                return group;
            }
        }
    }

    [InitializeOnLoad]
    static class ProjectileLoadBenchHook
    {
        static ProjectileLoadBenchHook()
        {
            var request = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/projectile-bench.request"));
            if (!File.Exists(request))
                return;
            File.Delete(request);
            EditorApplication.delayCall += () =>
            {
                try
                {
                    var text = ProjectileLoadBench.Run();
                    File.WriteAllText(
                        Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/projectile-bench.txt")),
                        text);
                    UnityEngine.Debug.Log(text);
                }
                catch (Exception error)
                {
                    File.WriteAllText(
                        Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/projectile-bench.error.txt")),
                        error.ToString());
                    UnityEngine.Debug.LogException(error);
                }
            };
        }
    }
}
