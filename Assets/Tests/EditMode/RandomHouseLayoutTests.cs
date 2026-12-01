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
