using System;
using System.Collections.Generic;
using System.Linq;

namespace CaseFileOmission.Rooms
{
    /// <summary>
    /// 참고 이미지의 집 평면처럼 현관 홀을 중심으로 응접실·식당·주방·창고를 한쪽 날개에,
    /// 복도 홀 양쪽에 침실·서재를 배치한다. 기존 게임 규칙의 연결 그래프와 방 종류는 유지한다.
    /// 의뢰 시드마다 좌우·앞뒤 반전과 작은 위치 차이를 줘 배치가 달라지며, 연결된 방 사이에는 폭 3.4 m 통로를 만든다.
    /// 통로는 어느 방에도 속하지 않고, 같은 시드는 항상 같은 배치를 만든다.
    /// </summary>
    public static class RandomHouseLayout
    {
        /// <summary>랜덤 배치 통로 폭: 1.2 m 플레이어가 여유 있게 통과하도록 확장한 3.4 m.</summary>
        public const float PassageWidth = 3.4f;
        /// <summary>참고 배치의 방 간격 기준값: 가장 큰 방 + 통로 폭 + 벽 두께. 방 크기 변경 시 테스트와 배치 도구의 기준으로 함께 갱신된다.</summary>
        public static float CellSize => TempLayoutV1.CreateV1().Rooms.Max(r => Math.Max(r.Width, r.Depth)) + PassageWidth + TempLayoutV1.WallThickness;
        /// <summary>복도 노드는 세 방과 이어지므로 랜덤 배치에서는 6.3 m 정사각형 연결 홀로 쓴다.</summary>
        private const float CorridorHallSize = 6.3f;

        public static HouseLayout Generate(int seed)
        {
            var random = new Random(seed);
            var authored = TempLayoutV1.CreateV1();
            var sizes = authored.Rooms.ToDictionary(r => r.RoomId);
            const float separation = PassageWidth + TempLayoutV1.WallThickness;

            float Jitter(float extent) => ((float)random.NextDouble() * 2f - 1f) * extent;
            RoomRect Make(string id, float x, float z, float width, float depth) =>
                new RoomRect { RoomId = id, CenterX = x, CenterZ = z, Width = width, Depth = depth };
            RoomRect Sized(string id, float x, float z)
            {
                var s = sizes[id];
                float width = id == HouseLayoutFactory.CorridorStairs ? CorridorHallSize : s.Width;
                float depth = id == HouseLayoutFactory.CorridorStairs ? CorridorHallSize : s.Depth;
                return Make(id, x, z, width, depth);
            }

            // 중심 현관 홀과 그 위의 연결용 복도. 가구가 있는 방들의 가로·세로 방향은 유지한다.
            var hall = Sized(HouseLayoutFactory.EntranceHall, 0f, 0f);
            var reception = Sized(
                HouseLayoutFactory.Reception,
                hall.MinX - separation - sizes[HouseLayoutFactory.Reception].Width * 0.5f,
                Jitter(0.45f));
            var corridor = Sized(
                HouseLayoutFactory.CorridorStairs,
                Jitter(0.65f),
                hall.MaxZ + separation + CorridorHallSize * 0.5f);

            // 응접실에서 식당, 주방, 식료품 창고로 이어지는 생활 공간의 한쪽 날개.
            var dining = Sized(
                HouseLayoutFactory.Dining,
                reception.CenterX + Jitter(0.6f),
                reception.MinZ - separation - sizes[HouseLayoutFactory.Dining].Depth * 0.5f);
            var kitchen = Sized(
                HouseLayoutFactory.Kitchen,
                dining.MaxX + separation + sizes[HouseLayoutFactory.Kitchen].Width * 0.5f,
                dining.CenterZ + Jitter(0.3f));
            var pantry = Sized(
                HouseLayoutFactory.PantryUtility,
                kitchen.MaxX + separation + sizes[HouseLayoutFactory.PantryUtility].Width * 0.5f,
                kitchen.CenterZ + Jitter(0.45f));

            // 복도 홀 양옆에 침실과 서재를 둔다. 욕실·지하실은 현재 게임의 방 연결 규칙에 없으므로 추가하지 않는다.
            var bedroom = Sized(
                HouseLayoutFactory.Bedroom,
                corridor.MinX - separation - sizes[HouseLayoutFactory.Bedroom].Width * 0.5f,
                corridor.CenterZ + Jitter(0.45f));
            var study = Sized(
                HouseLayoutFactory.Study,
                corridor.MaxX + separation + sizes[HouseLayoutFactory.Study].Width * 0.5f,
                corridor.CenterZ + Jitter(0.45f));

            // 시드마다 반전 방향을 고른다. 방 프리팹의 자체 방향은 바꾸지 않아 창문·가구 방향이 유지된다.
            int orientation = ((seed % 4) + 4) % 4;
            float signX = (orientation & 1) == 0 ? 1f : -1f;
            float signZ = (orientation & 2) == 0 ? 1f : -1f;
            var byId = new Dictionary<string, RoomRect>
            {
                [HouseLayoutFactory.EntranceHall] = hall,
                [HouseLayoutFactory.Reception] = reception,
                [HouseLayoutFactory.Dining] = dining,
                [HouseLayoutFactory.Kitchen] = kitchen,
                [HouseLayoutFactory.PantryUtility] = pantry,
                [HouseLayoutFactory.CorridorStairs] = corridor,
                [HouseLayoutFactory.Bedroom] = bedroom,
                [HouseLayoutFactory.Study] = study
            };

            var layout = new HouseLayout { Name = $"REFERENCE_{seed}" };
            foreach (var id in HouseLayoutFactory.AllRoomIds)
            {
                var room = byId[id];
                room.CenterX *= signX;
                room.CenterZ *= signZ;
                layout.Rooms.Add(room);
            }

            int n = 1;
            foreach (var (a, b) in HouseLayoutFactory.Connections)
            {
                var ra = layout.Rooms.First(r => r.RoomId == a);
                var rb = layout.Rooms.First(r => r.RoomId == b);
                AddPassage(layout, random, ra, rb, $"PASSAGE_{n++:00}");
            }
            return layout;
        }

        /// <summary>옆 칸의 두 방을 잇는 통로와, 통로가 두 방 벽과 만나는 개구부(문)를 더한다.</summary>
        private static void AddPassage(HouseLayout layout, Random random, RoomRect a, RoomRect b, string id)
        {
            float t = TempLayoutV1.WallThickness;
            bool alongX = Math.Abs(a.CenterX - b.CenterX) > Math.Abs(a.CenterZ - b.CenterZ);
            var (lo, hi) = alongX ? (a.CenterX < b.CenterX ? (a, b) : (b, a)) : (a.CenterZ < b.CenterZ ? (a, b) : (b, a));
            // 통로가 붙을 수 있는 공통 구간(두 방 모두의 벽 범위 안, 모서리에서 0.5 m 띄움) 안에서 무작위 위치.
            float half = PassageWidth * 0.5f;
            float min = alongX ? Math.Max(lo.MinZ, hi.MinZ) : Math.Max(lo.MinX, hi.MinX);
            float max = alongX ? Math.Min(lo.MaxZ, hi.MaxZ) : Math.Min(lo.MaxX, hi.MaxX);
            float from = min + half + 0.5f, to = max - half - 0.5f;
            float across = from <= to ? from + (float)random.NextDouble() * (to - from) : (min + max) * 0.5f;

            RoomRect passage;
            DoorLayout door;
            if (alongX)
            {
                float x0 = lo.MaxX + t, x1 = hi.MinX - t;
                passage = new RoomRect { RoomId = id, CenterX = (x0 + x1) * 0.5f, CenterZ = across, Width = x1 - x0, Depth = PassageWidth };
                door = new DoorLayout { DoorId = id, RoomA = a.RoomId, RoomB = b.RoomId, CenterX = passage.CenterX, CenterZ = across, Width = PassageWidth };
                SetEnds(door, a == lo, (lo.MaxX + t * 0.5f, across), (hi.MinX - t * 0.5f, across));
            }
            else
            {
                float z0 = lo.MaxZ + t, z1 = hi.MinZ - t;
                passage = new RoomRect { RoomId = id, CenterX = across, CenterZ = (z0 + z1) * 0.5f, Width = PassageWidth, Depth = z1 - z0 };
                door = new DoorLayout { DoorId = id, RoomA = a.RoomId, RoomB = b.RoomId, CenterX = across, CenterZ = passage.CenterZ, Width = PassageWidth };
                SetEnds(door, a == lo, (across, lo.MaxZ + t * 0.5f), (across, hi.MinZ - t * 0.5f));
            }
            layout.Passages.Add(passage);
            layout.Doors.Add(door);
        }

        private static void SetEnds(DoorLayout door, bool aIsLow, (float x, float z) low, (float x, float z) high)
        {
            var (pa, pb) = aIsLow ? (low, high) : (high, low);
            door.AX = pa.x; door.AZ = pa.z;
            door.BX = pb.x; door.BZ = pb.z;
        }

        /// <summary>
        /// 무작위 배치 검사(문제가 없으면 빈 목록): 모든 방이 한 번씩, 방·통로끼리 겹치지 않음,
        /// 모든 연결마다 통로가 있고 그 양 끝이 두 방 벽에 붙어 있음.
        /// </summary>
        public static List<string> Validate(HouseLayout layout)
        {
            var issues = new List<string>();
            float t = TempLayoutV1.WallThickness;
            foreach (var id in HouseLayoutFactory.AllRoomIds)
            {
                int count = layout.Rooms.Count(r => r.RoomId == id);
                if (count != 1) issues.Add($"{id}: 배치가 {count}개입니다.");
            }

            var all = layout.Rooms.Concat(layout.Passages).ToList();
            for (int i = 0; i < all.Count; i++)
            for (int j = i + 1; j < all.Count; j++)
            {
                var r1 = all[i];
                var r2 = all[j];
                float gapX = Math.Max(r1.MinX - r2.MaxX, r2.MinX - r1.MaxX);
                float gapZ = Math.Max(r1.MinZ - r2.MaxZ, r2.MinZ - r1.MaxZ);
                if (Math.Max(gapX, gapZ) < t - 0.001f) issues.Add($"{r1.RoomId}와 {r2.RoomId}가 겹치거나 벽 두께보다 가깝습니다.");
            }

            foreach (var (a, b) in HouseLayoutFactory.Connections)
            {
                var door = layout.Doors.FirstOrDefault(d => (d.RoomA == a && d.RoomB == b) || (d.RoomA == b && d.RoomB == a));
                if (door == null) { issues.Add($"{a}–{b}: 통로가 없습니다."); continue; }
                var ra = layout.Rooms.First(r => r.RoomId == door.RoomA);
                var rb = layout.Rooms.First(r => r.RoomId == door.RoomB);
                if (!OnWall(ra, door.AX, door.AZ, door.Width)) issues.Add($"{door.DoorId}: {door.RoomA} 쪽 끝이 방 벽에 붙어 있지 않습니다.");
                if (!OnWall(rb, door.BX, door.BZ, door.Width)) issues.Add($"{door.DoorId}: {door.RoomB} 쪽 끝이 방 벽에 붙어 있지 않습니다.");
            }
            return issues;
        }

        /// <summary>점이 방 바깥 벽(두께 가운데) 위에 있고, 개구부 폭이 벽 길이 안에 들어가는지.</summary>
        private static bool OnWall(RoomRect r, float x, float z, float width)
        {
            const float eps = 0.02f;
            float t = TempLayoutV1.WallThickness * 0.5f, half = width * 0.5f;
            bool onVertical = (Math.Abs(x - (r.MaxX + t)) < eps || Math.Abs(x - (r.MinX - t)) < eps) && z - half >= r.MinZ - eps && z + half <= r.MaxZ + eps;
            bool onHorizontal = (Math.Abs(z - (r.MaxZ + t)) < eps || Math.Abs(z - (r.MinZ - t)) < eps) && x - half >= r.MinX - eps && x + half <= r.MaxX + eps;
            return onVertical || onHorizontal;
        }
    }
}
