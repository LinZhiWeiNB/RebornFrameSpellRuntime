using System;
using System.Collections.Generic;
using FixedMathSharp;
using NUnit.Framework;
using Unity.Entities;

namespace RebornFrame.Spell.Tests
{
    /// <summary>空间划分、Tag 匹配和直线移动。</summary>
    public sealed class SpellSpaceTests
    {
        static readonly TagId Root = TagId.Combine(1, 1);
        static readonly TagId Child = TagId.Combine(1, 2);
        static readonly TagId Other = TagId.Combine(1, 3);

        /// <summary>球体、盒子、点、射线和线段都按几何收紧，结果按稳定编号排序。</summary>
        [Test]
        public void Queries_FilterByShape_AndSortByStableId()
        {
            using var session = new Session();
            var facing = new Vector3d(0, 1, 0);
            session.Place(2, new Vector3d(0, 0, 0), facing, 2);
            session.Place(5, new Vector3d(30, 0, 0), facing, 1);
            session.Place(1, new Vector3d(0, 3, 0), facing, 1);

            var results = new List<ulong>();
            SpellSpaceAccess.QuerySphere(session.EntityManager, new Vector3d(0, 0, 0), new Fixed64(10), results);
            CollectionAssert.AreEqual(new ulong[] { 1, 2 }, results);

            SpellSpaceAccess.QueryBox(
                session.EntityManager,
                new Vector3d(-1, -1, -1),
                new Vector3d(1, 1, 1),
                results);
            CollectionAssert.AreEqual(new ulong[] { 2 }, results);

            SpellSpaceAccess.QueryPoint(session.EntityManager, new Vector3d(2, 0, 0), results);
            CollectionAssert.AreEqual(new ulong[] { 2 }, results);
            SpellSpaceAccess.QueryPoint(session.EntityManager, new Vector3d(3, 0, 0), results);
            CollectionAssert.IsEmpty(results);

            SpellSpaceAccess.QueryRay(
                session.EntityManager,
                new Vector3d(-10, 0, 0),
                new Vector3d(40, 0, 0),
                results);
            CollectionAssert.AreEqual(new ulong[] { 2, 5 }, results);
            SpellSpaceAccess.QueryRay(
                session.EntityManager,
                new Vector3d(-10, 8, 0),
                new Vector3d(10, 8, 0),
                results);
            CollectionAssert.IsEmpty(results);

            SpellSpaceAccess.QueryLine(
                session.EntityManager,
                new Vector3d(-10, 0, 0),
                new Vector3d(10, 0, 0),
                new Fixed64(3),
                results);
            CollectionAssert.AreEqual(new ulong[] { 1, 2 }, results);
            SpellSpaceAccess.QueryLine(
                session.EntityManager,
                new Vector3d(-10, 0, 0),
                new Vector3d(10, 0, 0),
                new Fixed64(2),
                results);
            CollectionAssert.AreEqual(new ulong[] { 2 }, results);

            Assert.IsTrue(SpellSpaceAccess.AnySphere(session.EntityManager, new Vector3d(30, 0, 0), new Fixed64(1)));
            Assert.IsFalse(SpellSpaceAccess.AnyPoint(session.EntityManager, new Vector3d(100, 0, 0)));
            Assert.Throws<ArgumentNullException>(() =>
                SpellSpaceAccess.QuerySphere(session.EntityManager, Vector3d.Zero, Fixed64.One, null));
        }

        /// <summary>不传 Tag 时不筛选。传入时按精确、向上、向下匹配。</summary>
        [Test]
        public void Queries_MatchTagsByMode()
        {
            using var session = new Session();
            var facing = Vector3d.Zero;
            session.Place(1, new Vector3d(0, 0, 0), facing, 1);
            session.Place(2, new Vector3d(2, 0, 0), facing, 1);
            session.Place(3, new Vector3d(4, 0, 0), facing, 1);
            BuffAccess.TryAddIntrinsicTag(session.EntityManager, session.Entity(1), Child);
            BuffAccess.TryAddIntrinsicTag(session.EntityManager, session.Entity(2), Root);
            BuffAccess.TryAddIntrinsicTag(session.EntityManager, session.Entity(3), Other);

            var results = new List<ulong>();
            var origin = new Vector3d(0, 0, 0);
            SpellSpaceAccess.QuerySphere(session.EntityManager, origin, new Fixed64(10), results);
            CollectionAssert.AreEqual(new ulong[] { 1, 2, 3 }, results);

            SpellSpaceAccess.QuerySphere(
                session.EntityManager,
                origin,
                new Fixed64(10),
                Child,
                TagMatch.Exact,
                results);
            CollectionAssert.AreEqual(new ulong[] { 1 }, results);

            SpellSpaceAccess.QuerySphere(
                session.EntityManager,
                origin,
                new Fixed64(10),
                Child,
                TagMatch.Upward,
                results);
            CollectionAssert.AreEqual(new ulong[] { 1, 2 }, results);

            SpellSpaceAccess.QuerySphere(
                session.EntityManager,
                origin,
                new Fixed64(10),
                Root,
                TagMatch.Downward,
                results);
            CollectionAssert.AreEqual(new ulong[] { 1, 2 }, results);

            Assert.IsTrue(SpellSpaceAccess.AnySphere(
                session.EntityManager,
                origin,
                new Fixed64(10),
                Other,
                TagMatch.Exact));
            SpellSpaceAccess.QuerySphere(
                session.EntityManager,
                origin,
                new Fixed64(10),
                Other,
                TagMatch.Exact,
                results);
            CollectionAssert.AreEqual(new ulong[] { 3 }, results);
        }

        /// <summary>移动在技能帧之前完成，朝向不变，走到目标后停住。越界坐标夹回世界。</summary>
        [Test]
        public void Move_StepsBeforeSkills_AndClampsToWorld()
        {
            using var session = new Session();
            var facing = new Vector3d(0, 1, 0);
            session.Place(1, new Vector3d(0, 0, 0), facing, 1);
            Assert.IsFalse(SpellSpaceAccess.TryMoveTo(
                session.EntityManager,
                1,
                new Vector3d(100, 0, 0),
                new Fixed64(-1)));
            Assert.IsTrue(SpellSpaceAccess.TryMoveTo(
                session.EntityManager,
                1,
                new Vector3d(100, 0, 0),
                new Fixed64(50)));

            session.Startup.Tick(0);
            Assert.IsTrue(SpellSpaceAccess.TryGetPose(
                session.EntityManager,
                1,
                out var position,
                out var readFacing,
                out _));
            Assert.AreEqual(new Fixed64(50), position.X);
            Assert.AreEqual(Fixed64.Zero, position.Y);
            Assert.AreEqual(facing.Y, readFacing.Y);

            session.Startup.Tick(1);
            Assert.IsTrue(SpellSpaceAccess.TryGetPose(session.EntityManager, 1, out position, out readFacing, out _));
            Assert.AreEqual(new Fixed64(100), position.X);
            Assert.AreEqual(facing.Y, readFacing.Y);

            session.Startup.Tick(2);
            Assert.IsTrue(SpellSpaceAccess.TryGetPose(session.EntityManager, 1, out position, out _, out _));
            Assert.AreEqual(new Fixed64(100), position.X);

            session.Place(2, new Vector3d(200, 0, 0), facing, 1);
            Assert.IsTrue(SpellSpaceAccess.TryMoveTo(
                session.EntityManager,
                2,
                new Vector3d(400, 0, 0),
                new Fixed64(250)));
            session.Startup.Tick(3);
            var found = new List<ulong>();
            SpellSpaceAccess.QuerySphere(session.EntityManager, new Vector3d(400, 0, 0), Fixed64.One, found);
            CollectionAssert.AreEqual(new ulong[] { 2 }, found);
            SpellSpaceAccess.QuerySphere(session.EntityManager, new Vector3d(200, 0, 0), Fixed64.One, found);
            CollectionAssert.IsEmpty(found);

            session.Place(3, new Vector3d(20000, -20000, 0), facing, 1);
            Assert.IsTrue(SpellSpaceAccess.TryGetPose(session.EntityManager, 3, out position, out _, out _));
            Assert.AreEqual(new Fixed64(SpellSpaceAccess.WorldMax), position.X);
            Assert.AreEqual(new Fixed64(SpellSpaceAccess.WorldMin), position.Y);
            Assert.IsFalse(SpellSpaceAccess.TrySetPose(
                session.EntityManager,
                3,
                position,
                facing,
                new Fixed64(-1)));
            Assert.IsTrue(SpellSpaceAccess.TryGetPose(session.EntityManager, 3, out _, out _, out var radius));
            Assert.AreEqual(Fixed64.One, radius);
        }

        /// <summary>世界对角线上的距离仍按宽乘法比较，不会因为平方放不进定点数而误判。</summary>
        [Test]
        public void Sphere_AcrossWorldDiagonal_UsesWideDistance()
        {
            using var session = new Session();
            var facing = Vector3d.Zero;
            session.Place(1, new Vector3d(SpellSpaceAccess.WorldMin, SpellSpaceAccess.WorldMin, 0), facing, 1);
            session.Place(2, new Vector3d(SpellSpaceAccess.WorldMax, SpellSpaceAccess.WorldMax, 0), facing, 1);
            var origin = new Vector3d(SpellSpaceAccess.WorldMin, SpellSpaceAccess.WorldMin, 0);
            var results = new List<ulong>();
            SpellSpaceAccess.QuerySphere(session.EntityManager, origin, new Fixed64(50000), results);
            CollectionAssert.AreEqual(new ulong[] { 1, 2 }, results);
            SpellSpaceAccess.QuerySphere(session.EntityManager, origin, new Fixed64(40000), results);
            CollectionAssert.AreEqual(new ulong[] { 1 }, results);
        }

        /// <summary>半径大于一层格子的单位仍能被小范围查询命中，边界点算在包围盒内。</summary>
        [Test]
        public void LargeRadius_IsFoundBySmallQuery()
        {
            using var session = new Session();
            session.Place(1, Vector3d.Zero, Vector3d.Zero, 300);
            var results = new List<ulong>();
            SpellSpaceAccess.QuerySphere(session.EntityManager, Vector3d.Zero, Fixed64.One, results);
            CollectionAssert.AreEqual(new ulong[] { 1 }, results);
            SpellSpaceAccess.QueryPoint(session.EntityManager, new Vector3d(300, 0, 0), results);
            CollectionAssert.AreEqual(new ulong[] { 1 }, results);
            SpellSpaceAccess.QueryPoint(session.EntityManager, new Vector3d(301, 0, 0), results);
            CollectionAssert.IsEmpty(results);
        }

        /// <summary>速度为 0 时目标保留，位置不动。</summary>
        [Test]
        public void Move_ZeroSpeed_KeepsTargetAndPosition()
        {
            using var session = new Session();
            session.Place(1, Vector3d.Zero, Vector3d.Zero, 1);
            Assert.IsTrue(SpellSpaceAccess.TryMoveTo(
                session.EntityManager,
                1,
                new Vector3d(10, 0, 0),
                Fixed64.Zero));
            session.Startup.Tick(0);
            Assert.IsTrue(SpellSpaceAccess.TryGetPose(session.EntityManager, 1, out var position, out _, out _));
            Assert.AreEqual(Fixed64.Zero, position.X);
        }

        /// <summary>摘掉和阵亡回收之后，查询不再返回这个单位。</summary>
        [Test]
        public void RemoveAndDeath_DropUnitFromQueries()
        {
            using var session = new Session();
            session.Place(1, Vector3d.Zero, Vector3d.Zero, 1);
            session.Place(2, new Vector3d(2, 0, 0), Vector3d.Zero, 1);
            Assert.IsTrue(SpellSpaceAccess.TryRemove(session.EntityManager, 1));
            var results = new List<ulong>();
            SpellSpaceAccess.QuerySphere(session.EntityManager, Vector3d.Zero, new Fixed64(10), results);
            CollectionAssert.AreEqual(new ulong[] { 2 }, results);

            Assert.IsTrue(session.Startup.TryDeclareDead(2));
            session.Startup.Tick(0);
            SpellSpaceAccess.QuerySphere(session.EntityManager, Vector3d.Zero, new Fixed64(10), results);
            CollectionAssert.IsEmpty(results);
            Assert.IsFalse(SpellSpaceAccess.TryGetPose(session.EntityManager, 2, out _, out _, out _));
        }

        /// <summary>创建请求在下一拍移动之后、施法之前落地，落地前查询不到。</summary>
        [Test]
        public void RequestCreate_PlacesOnTick()
        {
            using var session = new Session();
            var entity = session.EntityManager.CreateEntity();
            Assert.IsFalse(session.Startup.TryRequestCreate(new UnitCreateData
            {
                Entity = entity,
                StableId = 1,
                Position = Vector3d.Zero,
                Facing = Vector3d.Zero,
                Radius = new Fixed64(-1)
            }));
            Assert.IsTrue(session.Startup.TryRequestCreate(new UnitCreateData
            {
                Entity = entity,
                StableId = 1,
                Position = new Vector3d(20000, 0, 0),
                Facing = new Vector3d(0, 1, 0),
                Radius = Fixed64.One
            }));
            Assert.IsFalse(SpellSpaceAccess.TryGetPose(session.EntityManager, 1, out _, out _, out _));

            session.Startup.Tick(0);

            Assert.IsTrue(SpellSpaceAccess.TryGetPose(
                session.EntityManager,
                1,
                out var position,
                out var facing,
                out var radius));
            Assert.AreEqual(new Fixed64(SpellSpaceAccess.WorldMax), position.X);
            Assert.AreEqual(Fixed64.One, facing.Y);
            Assert.AreEqual(Fixed64.One, radius);
        }

        sealed class Session : IDisposable
        {
            public readonly World World;
            public readonly SpellStartup Startup;

            public Session()
            {
                World = new World(nameof(SpellSpaceTests));
                Startup = new SpellStartup();
                Startup.AddTags(new[]
                {
                    new TagDefinition { Id = Root, ParentId = LibraryTags.None },
                    new TagDefinition { Id = Child, ParentId = Root },
                    new TagDefinition { Id = Other, ParentId = LibraryTags.None }
                });
                Startup.Start(World);
            }

            public EntityManager EntityManager => World.EntityManager;

            public void Place(ulong stableId, Vector3d position, Vector3d facing, int radius)
            {
                var entity = EntityManager.CreateEntity();
                Startup.InitializeUnit(entity, stableId);
                Assert.IsTrue(SpellSpaceAccess.TryPlace(
                    EntityManager,
                    stableId,
                    position,
                    facing,
                    new Fixed64(radius)));
            }

            public Entity Entity(ulong stableId)
            {
                Assert.IsTrue(SpellStableIdIndex.TryGet(EntityManager, stableId, out var entity));
                return entity;
            }

            public void Dispose()
            {
                Startup.Dispose();
                World.Dispose();
            }
        }
    }
}
