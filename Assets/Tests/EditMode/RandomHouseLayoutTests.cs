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
                Assert.AreEqual(HouseLayoutFactory.Connections.Length, layout.Passages.Count, $"시드 {seed}: 연결마다 통로 하나");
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
                    if (id == HouseLayoutFactory.CorridorStairs)
                    {
                        Assert.AreEqual(6.3f, actual.Width, 0.001f, $"시드 {seed}: 복도 홀 너비");
                        Assert.AreEqual(6.3f, actual.Depth, 0.001f, $"시드 {seed}: 복도 홀 깊이");
                    }
                    else
                    {
                        Assert.AreEqual(expected.Width, actual.Width, 0.001f, $"시드 {seed}, {id}: 프리팹 방향을 바꾸지 않아야 함");
                        Assert.AreEqual(expected.Depth, actual.Depth, 0.001f, $"시드 {seed}, {id}: 프리팹 방향을 바꾸지 않아야 함");
                    }
                }
            }
        }

        [Test]
        public void AuthoredRooms_UseFullFurnitureDimensions_AndSpacingMetricAdaptsToLargestRoom()
        {
            var authored = TempLayoutV1.CreateV1();
            Assert.AreEqual(12.5f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.EntranceHall).Width, 0.001f);
            Assert.AreEqual(11.25f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.Reception).Width, 0.001f);
            Assert.AreEqual(10f, authored.Rooms.Single(r => r.RoomId == HouseLayoutFactory.Dining).Width, 0.001f);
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
        public void Generate_UsesReferenceInspiredRoomWings()
        {
            for (int seed = 0; seed < 8; seed++)
            {
                var layout = RandomHouseLayout.Generate(seed);
                RoomRect Get(string id) => layout.Rooms.Single(r => r.RoomId == id);

                var hall = Get(HouseLayoutFactory.EntranceHall);
                var reception = Get(HouseLayoutFactory.Reception);
                var dining = Get(HouseLayoutFactory.Dining);
                var kitchen = Get(HouseLayoutFactory.Kitchen);
                var pantry = Get(HouseLayoutFactory.PantryUtility);
                var corridor = Get(HouseLayoutFactory.CorridorStairs);
                var bedroom = Get(HouseLayoutFactory.Bedroom);
                var study = Get(HouseLayoutFactory.Study);

                Assert.AreEqual(0f, hall.CenterX, 0.001f, "현관 홀은 중심 기준점");
                Assert.AreEqual(0f, hall.CenterZ, 0.001f, "현관 홀은 중심 기준점");
                Assert.Less(Math.Abs(reception.CenterZ - hall.CenterZ), 1f, "응접실은 현관 홀의 옆 날개");
                Assert.Less(Math.Abs(dining.CenterX - reception.CenterX), 1f, "식당은 응접실의 아래/위 날개");
                Assert.Less(Math.Abs(kitchen.CenterZ - dining.CenterZ), 1f, "주방은 식당 옆");
                Assert.Less(Math.Abs(pantry.CenterZ - kitchen.CenterZ), 1f, "식료품 창고는 주방 옆");
                Assert.Less(Math.Abs(corridor.CenterX), 1f, "복도 홀은 현관 홀의 위/아래");
                Assert.Less(Math.Abs(bedroom.CenterZ - corridor.CenterZ), 1f, "침실은 복도 홀의 옆");
                Assert.Less(Math.Abs(study.CenterZ - corridor.CenterZ), 1f, "서재는 복도 홀의 옆");
                Assert.AreEqual(6.3f, corridor.Width, 0.001f);
                Assert.AreEqual(6.3f, corridor.Depth, 0.001f);
            }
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
