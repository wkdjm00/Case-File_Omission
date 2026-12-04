using System;
using System.Linq;
using CaseFileOmission.Rooms;
using NUnit.Framework;

namespace CaseFileOmission.Tests
{
    public class RandomHouseLayoutTests
    {
        [TearDown]
        public void Reset() => TempLayoutV1.ResetToV1();

        [Test]
        public void Generate_ManySeeds_PassAllChecks()
        {
            for (int seed = 0; seed < 200; seed++)
            {
                var layout = RandomHouseLayout.Generate(seed);
                var issues = RandomHouseLayout.Validate(layout);
                Assert.IsEmpty(issues, $"시드 {seed}:\n" + string.Join("\n", issues));
                Assert.AreEqual(6, layout.Passages.Count, $"시드 {seed}: 현관 홀 없이 연결마다 통로 하나");
            }
        }

        [Test]
        public void Generate_KeepsAuthoredRoomDimensionsAndPrefabOrientation()
        {
            var authored = TempLayoutV1.CreateV1();

            for (int seed = 0; seed < 30; seed++)
            {
                var layout = RandomHouseLayout.Generate(seed);
                foreach (var id in HouseLayoutFactory.AllRoomIds)
                {
                    var expected = authored.Rooms.Single(r => r.RoomId == id);
                    var actual = layout.Rooms.Single(r => r.RoomId == id);
                    Assert.AreEqual(expected.Width, actual.Width, 0.001f, $"시드 {seed}, {id}: 프리팹 방향을 바꾸지 않아야 함");
                    Assert.AreEqual(expected.Depth, actual.Depth, 0.001f, $"시드 {seed}, {id}: 프리팹 방향을 바꾸지 않아야 함");
                }
            }
        }

        [Test]
        public void AuthoredRooms_MatchPrefabFloorDimensions_AndRandomGridAdaptsToLargestSpace()
        {
            var authored = TempLayoutV1.CreateV1();
            // 프리팹 Shell/Floor의 실제 월드 크기(메시 × Shell 배율)에서 벽 두께 0.25 m를 뺀 내부 치수(사용자 지정 2026-12-04).
            Assert.AreEqual(8.1875f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.Reception).Width, 0.001f);
            Assert.AreEqual(5.3056f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.Reception).Depth, 0.001f);
            Assert.AreEqual(7.25f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.Dining).Width, 0.001f);
            Assert.AreEqual(4.801f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.Dining).Depth, 0.001f);
            Assert.AreEqual(7.35f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.Kitchen).Width, 0.001f);
            Assert.AreEqual(6.35f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.Kitchen).Depth, 0.001f);
            Assert.AreEqual(8.75f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.PantryUtility).Width, 0.001f);
            Assert.AreEqual(8.55f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.PantryUtility).Depth, 0.001f);
            Assert.AreEqual(5.3056f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.Bedroom).Width, 0.001f);
            Assert.AreEqual(4.3418f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.Bedroom).Depth, 0.001f);
            Assert.AreEqual(10.75f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.Study).Width, 0.001f);
            Assert.AreEqual(9.25f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.Study).Depth, 0.001f);
            Assert.AreEqual(4.5f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.CorridorStairs).Width, 0.001f);
            Assert.AreEqual(4.5f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.CorridorStairs).Depth, 0.001f);
            Assert.IsFalse(HouseLayoutFactory.AllRoomIds.Contains(HouseLayoutFactory.EntranceHall));

            float largest = authored.Rooms.Max(r => Math.Max(r.Width, r.Depth));
            Assert.AreEqual(largest + RandomHouseLayout.PassageWidth + TempLayoutV1.WallThickness,
                RandomHouseLayout.CellSize, 0.001f);

            var randomLayout = RandomHouseLayout.Generate(71);
            foreach (var room in authored.Rooms)
            {
                var randomRoom = randomLayout.Rooms.Single(r => r.RoomId == room.RoomId);
                Assert.AreEqual(room.Width, randomRoom.Width, 0.001f, room.RoomId + " 너비");
                Assert.AreEqual(room.Depth, randomRoom.Depth, 0.001f, room.RoomId + " 깊이");
            }
        }

        [Test]
        public void Generate_SameSeed_SameLayout_DifferentSeeds_Differ()
        {
            var a = RandomHouseLayout.Generate(42);
            var b = RandomHouseLayout.Generate(42);
            CollectionAssert.AreEqual(a.Rooms.Select(r => (r.RoomId, r.CenterX, r.CenterZ, r.Width, r.Depth)).ToList(),
                b.Rooms.Select(r => (r.RoomId, r.CenterX, r.CenterZ, r.Width, r.Depth)).ToList());

            bool anyDifferent = Enumerable.Range(1, 20).Any(seed =>
                RandomHouseLayout.Generate(seed).Rooms.Zip(a.Rooms, (x, y) => x.CenterX != y.CenterX || x.CenterZ != y.CenterZ).Any(d => d));
            Assert.IsTrue(anyDifferent, "시드가 다르면 방 위치가 달라져야 한다.");
        }

        [Test]
        public void RoomGraph_DoesNotDependOnLayout()
        {
            var before = HouseLayoutFactory.CreateStandardHouse();
            TempLayoutV1.Use(RandomHouseLayout.Generate(7));
            var after = HouseLayoutFactory.CreateStandardHouse();
            foreach (var x in HouseLayoutFactory.AllRoomIds)
            foreach (var y in HouseLayoutFactory.AllRoomIds)
                Assert.AreEqual(before.AreConnected(x, y), after.AreConnected(x, y), $"{x}–{y}");
        }

        [Test]
        public void Passages_AreNotRooms_SoRoomLookupStaysOnRooms()
        {
            var layout = RandomHouseLayout.Generate(3);
            foreach (var p in layout.Passages)
                Assert.IsFalse(HouseLayoutFactory.AllRoomIds.Contains(p.RoomId), "통로는 방 ID를 쓰지 않는다(방 판정에 끼지 않음).");
        }
    }
}
