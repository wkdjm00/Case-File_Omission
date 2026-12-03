using System.Linq;
using CaseFileOmission.Rooms;
using NUnit.Framework;

namespace CaseFileOmission.Tests
{
    public class TempLayoutV1Tests
    {
        [Test]
        public void StandardHouse_HasSevenSpaces_AndSixFixedConnections_WithoutEntryHall()
        {
            var graph = HouseLayoutFactory.CreateStandardHouse();

            Assert.AreEqual(7, graph.AllRoomIds.Count);
            CollectionAssert.AreEquivalent(HouseLayoutFactory.AllRoomIds, graph.AllRoomIds);
            Assert.AreEqual(6, HouseLayoutFactory.Connections.Length);
            Assert.AreEqual(6, TempLayoutV1.CreateV1().Doors.Count);
            Assert.IsFalse(HouseLayoutFactory.AllRoomIds.Contains(HouseLayoutFactory.EntranceHall));
            Assert.IsNull(TempLayoutV1.CreateV1().Rooms.FirstOrDefault(r => r.RoomId == HouseLayoutFactory.EntranceHall));
            Assert.AreEqual(HouseLayoutFactory.CorridorStairs, TempLayoutV1.GetRoom(HouseLayoutFactory.EntranceHall).RoomId);
            Assert.IsTrue(graph.AreConnected(HouseLayoutFactory.CorridorStairs, HouseLayoutFactory.Reception));
            Assert.IsTrue(graph.AreConnected(HouseLayoutFactory.Kitchen, HouseLayoutFactory.PantryUtility));
            Assert.IsFalse(graph.AreConnected(HouseLayoutFactory.CorridorStairs, HouseLayoutFactory.Kitchen),
                "복도에서 주방까지는 응접실·식당을 거쳐 연결된다.");
        }

        [Test]
        public void StandardHouse_HasNoForbiddenRooms()
        {
            foreach (var id in HouseLayoutFactory.AllRoomIds)
            {
                StringAssert.DoesNotContain("BATH", id);
                StringAssert.DoesNotContain("GUEST", id);
                StringAssert.DoesNotContain("BASEMENT", id);
                StringAssert.DoesNotContain("OUTDOOR", id);
            }
        }

        [Test]
        public void PlayerAndDoorDimensions_MatchTheExpandedBoardScale()
        {
            Assert.AreEqual(1.0f, TempLayoutV1.PlayerHeight, 0.001f);
            Assert.AreEqual(0.35f, TempLayoutV1.PlayerCollisionRadius, 0.001f);
            Assert.AreEqual(1.1f, TempLayoutV1.PlayerCollisionHeight, 0.001f);
            Assert.AreEqual(1.5f, TempLayoutV1.DoorWidth, 0.001f);
            Assert.AreEqual(2.0f, RandomHouseLayout.PassageWidth, 0.001f);
        }

        [Test]
        public void Layout_PassesAllCoordinateChecks()
        {
            var issues = TempLayoutV1.Validate();
            Assert.IsEmpty(issues, string.Join("\n", issues));
        }

        [Test]
        public void EveryRoom_IsReachableFromEveryOtherRoom()
        {
            var graph = HouseLayoutFactory.CreateStandardHouse();
            foreach (var a in HouseLayoutFactory.AllRoomIds)
            foreach (var b in HouseLayoutFactory.AllRoomIds)
                Assert.IsNotNull(graph.FindPath(a, b), $"{a} → {b}");
        }

        [Test]
        public void DoorFitsWall_RejectsDoorOutsideSharedWall()
        {
            var corridor = TempLayoutV1.GetRoom(HouseLayoutFactory.CorridorStairs);
            var reception = TempLayoutV1.GetRoom(HouseLayoutFactory.Reception);
            var off = new DoorLayout { DoorId = "X", RoomA = corridor.RoomId, RoomB = reception.RoomId, CenterX = -2.375f, CenterZ = 3.0f };

            Assert.IsFalse(TempLayoutV1.DoorFitsWall(off, corridor, reception), "응접실과 복도의 공유 벽 범위 밖인 문은 맞닿지 않는다.");
        }

        [Test]
        public void FindDoor_IsSymmetric()
        {
            Assert.AreSame(TempLayoutV1.FindDoor(HouseLayoutFactory.Study, HouseLayoutFactory.CorridorStairs),
                TempLayoutV1.FindDoor(HouseLayoutFactory.CorridorStairs, HouseLayoutFactory.Study));
            Assert.IsNull(TempLayoutV1.FindDoor(HouseLayoutFactory.Study, HouseLayoutFactory.Bedroom));
            Assert.IsTrue(TempLayoutV1.Doors.Select(d => d.DoorId).Distinct().Count() == TempLayoutV1.Doors.Count);
        }
    }
}
