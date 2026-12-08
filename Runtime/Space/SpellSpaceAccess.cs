using System;
using System.Collections.Generic;
using FixedMathSharp;
using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     技能坐标系的对外入口。世界宽 32768，坐标范围 [-16384, 16384]。
    ///     查询先走四层格子，再用包围盒或宽乘法距离收紧。不传 Tag 时不筛选；传入时按精确、向上或向下匹配。
    /// </summary>
    public static class SpellSpaceAccess
    {
        /// <summary>世界最小坐标。</summary>
        public const int WorldMin = -16384;

        /// <summary>世界最大坐标。</summary>
        public const int WorldMax = 16384;

        /// <summary>世界宽度。</summary>
        public const int WorldExtent = WorldMax - WorldMin;

        /// <summary>
        ///     写入姿态并挂进空间划分。已经挂过时改成新姿态。
        /// </summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="stableId">单位稳定 ID。</param>
        /// <param name="position">位置。超出世界的坐标会夹到边界上。</param>
        /// <param name="facing">朝向。</param>
        /// <param name="radius">半径，不能为负。</param>
        /// <returns>单位已初始化且半径有效时为 true。</returns>
        public static bool TryPlace(
            EntityManager entityManager,
            ulong stableId,
            Vector3d position,
            Vector3d facing,
            Fixed64 radius)
        {
            return Write(entityManager, stableId, position, facing, radius);
        }

        /// <summary>
        ///     修改姿态并更新格子。单位还没挂进划分时一并挂上。
        /// </summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="stableId">单位稳定 ID。</param>
        /// <param name="position">位置。超出世界的坐标会夹到边界上。</param>
        /// <param name="facing">朝向。</param>
        /// <param name="radius">半径，不能为负。</param>
        /// <returns>单位已初始化且半径有效时为 true。</returns>
        public static bool TrySetPose(
            EntityManager entityManager,
            ulong stableId,
            Vector3d position,
            Vector3d facing,
            Fixed64 radius)
        {
            return Write(entityManager, stableId, position, facing, radius);
        }

        /// <summary>从空间划分摘掉。单位实体还在。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="stableId">单位稳定 ID。</param>
        /// <returns>这个单位当时挂在格子上时为 true。</returns>
        public static bool TryRemove(EntityManager entityManager, ulong stableId)
        {
            if (!TrySpace(entityManager, out var space)) return false;

            if (!space.Contains(stableId)) return false;

            space.Forget(stableId);
            if (SpellStableIdIndex.TryGet(entityManager, stableId, out var entity)
                && entityManager.HasComponent<SpellSpaceMove>(entity))
            {
                var move = entityManager.GetComponentData<SpellSpaceMove>(entity);
                move.Active = 0;
                entityManager.SetComponentData(entity, move);
            }

            return true;
        }

        /// <summary>读取挂在划分里的姿态。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="stableId">单位稳定 ID。</param>
        /// <param name="position">位置。</param>
        /// <param name="facing">朝向。</param>
        /// <param name="radius">半径。</param>
        /// <returns>单位挂在划分里时为 true。</returns>
        public static bool TryGetPose(
            EntityManager entityManager,
            ulong stableId,
            out Vector3d position,
            out Vector3d facing,
            out Fixed64 radius)
        {
            position = default;
            facing = default;
            radius = default;
            if (!TrySpace(entityManager, out var space) || !space.Contains(stableId)) return false;

            if (!SpellStableIdIndex.TryGet(entityManager, stableId, out var entity)
                || !entityManager.HasComponent<SpellSpacePose>(entity))
                return false;

            var pose = entityManager.GetComponentData<SpellSpacePose>(entity);
            position = pose.Position;
            facing = pose.Facing;
            radius = pose.Radius;
            return true;
        }

        /// <summary>
        ///     给单位一个直线目标。每个逻辑帧在技能时间轴之前走 <paramref name="speed" />。
        ///     剩余距离不超过这一帧的位移时落到目标上并清掉目标。不改朝向。
        /// </summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="stableId">单位稳定 ID。</param>
        /// <param name="target">目标位置。超出世界的坐标会夹到边界上。</param>
        /// <param name="speed">每逻辑帧的位移距离，不能为负。</param>
        /// <returns>单位挂在划分里且速度有效时为 true。</returns>
        public static bool TryMoveTo(EntityManager entityManager, ulong stableId, Vector3d target, Fixed64 speed)
        {
            if (speed < Fixed64.Zero || !SpellStableIdIndex.TryGet(entityManager, stableId, out var entity))
                return false;

            if (!TrySpace(entityManager, out var space)) return false;

            if (!space.Contains(stableId) || !entityManager.HasComponent<SpellSpaceMove>(entity)) return false;

            entityManager.SetComponentData(entity, new SpellSpaceMove
            {
                Active = 1,
                Target = SpellSpaceSystem.Clamp(target),
                Speed = speed
            });
            return true;
        }

        /// <summary>推进一帧直线移动。由 <see cref="SpellStartup.Tick" /> 在技能时间轴之前调用。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        public static void Advance(EntityManager entityManager)
        {
            if (!TrySpace(entityManager, out var space)) return;

            space.Advance(entityManager);
        }

        /// <summary>盒子里的单位，按稳定编号排序。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="min">最小点。</param>
        /// <param name="max">最大点。</param>
        /// <param name="results">结果。先清空再写入。</param>
        public static void QueryBox(EntityManager entityManager, Vector3d min, Vector3d max, List<ulong> results)
        {
            Finish(entityManager, results, false, default, default, list => FillBox(entityManager, min, max, list),
                pose => SpellSpaceHits.Cube(pose, min, max));
        }

        /// <summary>盒子里、Tag 按指定方式命中的单位。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="min">最小点。</param>
        /// <param name="max">最大点。</param>
        /// <param name="tag">查询 Tag。</param>
        /// <param name="match">精确、向上、向下或任意。</param>
        /// <param name="results">结果。先清空再写入。</param>
        public static void QueryBox(
            EntityManager entityManager,
            Vector3d min,
            Vector3d max,
            TagId tag,
            TagMatch match,
            List<ulong> results)
        {
            Finish(entityManager, results, true, tag, match, list => FillBox(entityManager, min, max, list),
                pose => SpellSpaceHits.Cube(pose, min, max));
        }

        /// <summary>盒子里是否有单位。找到一个就停。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="min">最小点。</param>
        /// <param name="max">最大点。</param>
        /// <returns>至少有一个单位时为 true。</returns>
        public static bool AnyBox(EntityManager entityManager, Vector3d min, Vector3d max)
        {
            return Exists(entityManager, false, default, default, list => FillBox(entityManager, min, max, list),
                pose => SpellSpaceHits.Cube(pose, min, max));
        }

        /// <summary>盒子里是否有 Tag 命中的单位。找到一个就停。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="min">最小点。</param>
        /// <param name="max">最大点。</param>
        /// <param name="tag">查询 Tag。</param>
        /// <param name="match">精确、向上、向下或任意。</param>
        /// <returns>至少有一个单位时为 true。</returns>
        public static bool AnyBox(EntityManager entityManager, Vector3d min, Vector3d max, TagId tag, TagMatch match)
        {
            return Exists(entityManager, true, tag, match, list => FillBox(entityManager, min, max, list),
                pose => SpellSpaceHits.Cube(pose, min, max));
        }

        /// <summary>圆心到单位中心的距离不超过半径的单位。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="origin">圆心。</param>
        /// <param name="radius">半径。</param>
        /// <param name="results">结果。先清空再写入。</param>
        public static void QuerySphere(EntityManager entityManager, Vector3d origin, Fixed64 radius, List<ulong> results)
        {
            Around(origin, radius, out var min, out var max);
            Finish(entityManager, results, false, default, default, list => FillBox(entityManager, min, max, list),
                pose => SpellSpaceHits.Sphere(pose, origin, radius));
        }

        /// <summary>球体里、Tag 按指定方式命中的单位。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="origin">圆心。</param>
        /// <param name="radius">半径。</param>
        /// <param name="tag">查询 Tag。</param>
        /// <param name="match">精确、向上、向下或任意。</param>
        /// <param name="results">结果。先清空再写入。</param>
        public static void QuerySphere(
            EntityManager entityManager,
            Vector3d origin,
            Fixed64 radius,
            TagId tag,
            TagMatch match,
            List<ulong> results)
        {
            Around(origin, radius, out var min, out var max);
            Finish(entityManager, results, true, tag, match, list => FillBox(entityManager, min, max, list),
                pose => SpellSpaceHits.Sphere(pose, origin, radius));
        }

        /// <summary>球体里是否有单位。找到一个就停。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="origin">圆心。</param>
        /// <param name="radius">半径。</param>
        /// <returns>至少有一个单位时为 true。</returns>
        public static bool AnySphere(EntityManager entityManager, Vector3d origin, Fixed64 radius)
        {
            Around(origin, radius, out var min, out var max);
            return Exists(entityManager, false, default, default, list => FillBox(entityManager, min, max, list),
                pose => SpellSpaceHits.Sphere(pose, origin, radius));
        }

        /// <summary>球体里是否有 Tag 命中的单位。找到一个就停。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="origin">圆心。</param>
        /// <param name="radius">半径。</param>
        /// <param name="tag">查询 Tag。</param>
        /// <param name="match">精确、向上、向下或任意。</param>
        /// <returns>至少有一个单位时为 true。</returns>
        public static bool AnySphere(
            EntityManager entityManager,
            Vector3d origin,
            Fixed64 radius,
            TagId tag,
            TagMatch match)
        {
            Around(origin, radius, out var min, out var max);
            return Exists(entityManager, true, tag, match, list => FillBox(entityManager, min, max, list),
                pose => SpellSpaceHits.Sphere(pose, origin, radius));
        }

        /// <summary>线段穿过单位立方体的单位。线段沿格子迈步。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="start">起点。</param>
        /// <param name="end">终点。</param>
        /// <param name="results">结果。先清空再写入。</param>
        public static void QueryRay(EntityManager entityManager, Vector3d start, Vector3d end, List<ulong> results)
        {
            Finish(entityManager, results, false, default, default, list => FillRay(entityManager, start, end, list),
                pose => SpellSpaceHits.Ray(pose, start, end));
        }

        /// <summary>射线上、Tag 按指定方式命中的单位。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="start">起点。</param>
        /// <param name="end">终点。</param>
        /// <param name="tag">查询 Tag。</param>
        /// <param name="match">精确、向上、向下或任意。</param>
        /// <param name="results">结果。先清空再写入。</param>
        public static void QueryRay(
            EntityManager entityManager,
            Vector3d start,
            Vector3d end,
            TagId tag,
            TagMatch match,
            List<ulong> results)
        {
            Finish(entityManager, results, true, tag, match, list => FillRay(entityManager, start, end, list),
                pose => SpellSpaceHits.Ray(pose, start, end));
        }

        /// <summary>线段是否穿过某个单位立方体。找到一个就停。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="start">起点。</param>
        /// <param name="end">终点。</param>
        /// <returns>至少有一个单位时为 true。</returns>
        public static bool AnyRay(EntityManager entityManager, Vector3d start, Vector3d end)
        {
            return Exists(entityManager, false, default, default, list => FillRay(entityManager, start, end, list),
                pose => SpellSpaceHits.Ray(pose, start, end));
        }

        /// <summary>线段是否穿过 Tag 命中的单位立方体。找到一个就停。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="start">起点。</param>
        /// <param name="end">终点。</param>
        /// <param name="tag">查询 Tag。</param>
        /// <param name="match">精确、向上、向下或任意。</param>
        /// <returns>至少有一个单位时为 true。</returns>
        public static bool AnyRay(EntityManager entityManager, Vector3d start, Vector3d end, TagId tag, TagMatch match)
        {
            return Exists(entityManager, true, tag, match, list => FillRay(entityManager, start, end, list),
                pose => SpellSpaceHits.Ray(pose, start, end));
        }

        /// <summary>单位中心到线段的距离不超过宽度的单位。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="start">起点。</param>
        /// <param name="end">终点。</param>
        /// <param name="width">宽度。</param>
        /// <param name="results">结果。先清空再写入。</param>
        public static void QueryLine(
            EntityManager entityManager,
            Vector3d start,
            Vector3d end,
            Fixed64 width,
            List<ulong> results)
        {
            Band(start, end, width, out var min, out var max);
            Finish(entityManager, results, false, default, default, list => FillBox(entityManager, min, max, list),
                pose => SpellSpaceHits.Line(pose, start, end, width));
        }

        /// <summary>线段宽度内、Tag 按指定方式命中的单位。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="start">起点。</param>
        /// <param name="end">终点。</param>
        /// <param name="width">宽度。</param>
        /// <param name="tag">查询 Tag。</param>
        /// <param name="match">精确、向上、向下或任意。</param>
        /// <param name="results">结果。先清空再写入。</param>
        public static void QueryLine(
            EntityManager entityManager,
            Vector3d start,
            Vector3d end,
            Fixed64 width,
            TagId tag,
            TagMatch match,
            List<ulong> results)
        {
            Band(start, end, width, out var min, out var max);
            Finish(entityManager, results, true, tag, match, list => FillBox(entityManager, min, max, list),
                pose => SpellSpaceHits.Line(pose, start, end, width));
        }

        /// <summary>线段宽度内是否有单位。找到一个就停。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="start">起点。</param>
        /// <param name="end">终点。</param>
        /// <param name="width">宽度。</param>
        /// <returns>至少有一个单位时为 true。</returns>
        public static bool AnyLine(EntityManager entityManager, Vector3d start, Vector3d end, Fixed64 width)
        {
            Band(start, end, width, out var min, out var max);
            return Exists(entityManager, false, default, default, list => FillBox(entityManager, min, max, list),
                pose => SpellSpaceHits.Line(pose, start, end, width));
        }

        /// <summary>线段宽度内是否有 Tag 命中的单位。找到一个就停。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="start">起点。</param>
        /// <param name="end">终点。</param>
        /// <param name="width">宽度。</param>
        /// <param name="tag">查询 Tag。</param>
        /// <param name="match">精确、向上、向下或任意。</param>
        /// <returns>至少有一个单位时为 true。</returns>
        public static bool AnyLine(
            EntityManager entityManager,
            Vector3d start,
            Vector3d end,
            Fixed64 width,
            TagId tag,
            TagMatch match)
        {
            Band(start, end, width, out var min, out var max);
            return Exists(entityManager, true, tag, match, list => FillBox(entityManager, min, max, list),
                pose => SpellSpaceHits.Line(pose, start, end, width));
        }

        /// <summary>包围盒盖住这个点的单位。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="point">点。</param>
        /// <param name="results">结果。先清空再写入。</param>
        public static void QueryPoint(EntityManager entityManager, Vector3d point, List<ulong> results)
        {
            Finish(entityManager, results, false, default, default, list => FillBox(entityManager, point, point, list),
                pose => SpellSpaceHits.Point(pose, point));
        }

        /// <summary>点上、Tag 按指定方式命中的单位。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="point">点。</param>
        /// <param name="tag">查询 Tag。</param>
        /// <param name="match">精确、向上、向下或任意。</param>
        /// <param name="results">结果。先清空再写入。</param>
        public static void QueryPoint(
            EntityManager entityManager,
            Vector3d point,
            TagId tag,
            TagMatch match,
            List<ulong> results)
        {
            Finish(entityManager, results, true, tag, match, list => FillBox(entityManager, point, point, list),
                pose => SpellSpaceHits.Point(pose, point));
        }

        /// <summary>这个点是否落在某个单位包围盒里。找到一个就停。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="point">点。</param>
        /// <returns>至少有一个单位时为 true。</returns>
        public static bool AnyPoint(EntityManager entityManager, Vector3d point)
        {
            return Exists(entityManager, false, default, default, list => FillBox(entityManager, point, point, list),
                pose => SpellSpaceHits.Point(pose, point));
        }

        /// <summary>这个点是否落在 Tag 命中的单位包围盒里。找到一个就停。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="point">点。</param>
        /// <param name="tag">查询 Tag。</param>
        /// <param name="match">精确、向上、向下或任意。</param>
        /// <returns>至少有一个单位时为 true。</returns>
        public static bool AnyPoint(EntityManager entityManager, Vector3d point, TagId tag, TagMatch match)
        {
            return Exists(entityManager, true, tag, match, list => FillBox(entityManager, point, point, list),
                pose => SpellSpaceHits.Point(pose, point));
        }

        /// <summary>回收前从格子摘掉。单位已经不在时不做任何事。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="stableId">单位稳定 ID。</param>
        internal static void Forget(EntityManager entityManager, ulong stableId)
        {
            if (!TrySpace(entityManager, out var space)) return;

            space.Forget(stableId);
        }

        static bool Write(
            EntityManager entityManager,
            ulong stableId,
            Vector3d position,
            Vector3d facing,
            Fixed64 radius)
        {
            if (radius < Fixed64.Zero || !SpellStableIdIndex.TryGet(entityManager, stableId, out var entity))
                return false;

            if (!entityManager.HasComponent<SpellSpacePose>(entity) || !TrySpace(entityManager, out var space))
                return false;

            var pose = new SpellSpacePose
            {
                Position = SpellSpaceSystem.Clamp(position),
                Facing = facing,
                Radius = radius
            };
            entityManager.SetComponentData(entity, pose);
            space.Sync(stableId, pose);
            return true;
        }

        static void Finish(
            EntityManager entityManager,
            List<ulong> results,
            bool filter,
            TagId tag,
            TagMatch match,
            Action<NativeList<ulong>> collect,
            Func<SpellSpacePose, bool> hit)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));

            results.Clear();
            Gather(entityManager, filter, tag, match, collect, hit, results);
            results.Sort();
        }

        static bool Exists(
            EntityManager entityManager,
            bool filter,
            TagId tag,
            TagMatch match,
            Action<NativeList<ulong>> collect,
            Func<SpellSpacePose, bool> hit)
        {
            return Gather(entityManager, filter, tag, match, collect, hit, null);
        }

        static bool Gather(
            EntityManager entityManager,
            bool filter,
            TagId tag,
            TagMatch match,
            Action<NativeList<ulong>> collect,
            Func<SpellSpacePose, bool> hit,
            List<ulong> results)
        {
            if (!TrySpace(entityManager, out _)) return false;

            AttributeAccess.TryGetTagCatalog(entityManager, out var catalog);
            using var ids = new NativeList<ulong>(16, Allocator.Temp);
            collect(ids);
            SpellStableIdIndex.BeginLookup(entityManager);
            try
            {
                for (var index = 0; index < ids.Length; index++)
                {
                    var stableId = ids[index];
                    if (!SpellStableIdIndex.TryGet(entityManager, stableId, out var entity)
                        || !entityManager.HasComponent<SpellSpacePose>(entity))
                        continue;

                    var pose = entityManager.GetComponentData<SpellSpacePose>(entity);
                    if (!hit(pose)) continue;

                    if (filter && !BuffAccess.MatchesTag(entityManager, entity, tag, match, catalog)) continue;

                    if (results == null) return true;

                    results.Add(stableId);
                }
            }
            finally
            {
                SpellStableIdIndex.EndLookup();
            }

            return false;
        }

        static void FillBox(EntityManager entityManager, Vector3d min, Vector3d max, NativeList<ulong> ids)
        {
            if (!TrySpace(entityManager, out var space)) return;

            space.CollectBox(min, max, ids);
        }

        static void FillRay(EntityManager entityManager, Vector3d start, Vector3d end, NativeList<ulong> ids)
        {
            if (!TrySpace(entityManager, out var space)) return;

            space.CollectRay(start, end, ids);
        }

        static bool TrySpace(EntityManager entityManager, out SpellSpaceSystem space)
        {
            space = default;
            var world = entityManager.World;
            if (!world.IsCreated) return false;

            var handle = world.Unmanaged.GetExistingUnmanagedSystem<SpellSpaceSystem>();
            if (handle == SystemHandle.Null) return false;

            space = world.Unmanaged.GetUnsafeSystemRef<SpellSpaceSystem>(handle);
            return true;
        }

        static void Around(Vector3d origin, Fixed64 radius, out Vector3d min, out Vector3d max)
        {
            var reach = radius < Fixed64.Zero ? Fixed64.Zero : radius;
            min = new Vector3d(origin.X - reach, origin.Y - reach, origin.Z - reach);
            max = new Vector3d(origin.X + reach, origin.Y + reach, origin.Z + reach);
        }

        static void Band(Vector3d start, Vector3d end, Fixed64 width, out Vector3d min, out Vector3d max)
        {
            var reach = width < Fixed64.Zero ? Fixed64.Zero : width;
            min = new Vector3d(
                FixedMath.Min(start.X, end.X) - reach,
                FixedMath.Min(start.Y, end.Y) - reach,
                FixedMath.Min(start.Z, end.Z) - reach);
            max = new Vector3d(
                FixedMath.Max(start.X, end.X) + reach,
                FixedMath.Max(start.Y, end.Y) + reach,
                FixedMath.Max(start.Z, end.Z) + reach);
        }
    }
}
