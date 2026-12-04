using System;
using System.Collections.Generic;
using System.Linq;

namespace CaseFileOmission.Rooms
{
    /// <summary>
    /// 무작위 방 배치(사용자 지정 2026-12-01: 계단 제거, 방 무작위 배치, 방 사이 공간은 복도로 연결).
    /// 방을 격자 칸에 하나씩 놓되, 연결된 두 방(<see cref="HouseLayoutFactory.Connections"/>)은 반드시 옆 칸에 놓고
    /// 두 방 벽 사이를 폭 <see cref="PassageWidth"/>의 통로로 잇는다. 연결 그래프가 나무 모양이라 통로끼리 엇갈리지 않는다.
    /// 통로는 어느 방에도 속하지 않는 이동 공간이다. 격자 간격은 가장 큰 방 크기에 맞춰 자동 계산한다.
    /// 같은 시드는 같은 배치를 만든다(의뢰 ID로 시드를 정하면 저장·불러오기 후에도 같은 집).
    /// </summary>
    public static class RandomHouseLayout
    {
        /// <summary>랜덤 배치 통로 폭: 1.0 m 플레이어가 여유 있게 통과할 수 있는 2.0 m.</summary>
        public const float PassageWidth = 2.0f;
        /// <summary>격자 칸 크기: 가장 큰 방 + 통로 폭 + 벽 두께. 방 크기가 바뀌면 무작위 배치 간격도 자동으로 바뀐다.</summary>
        public static float CellSize => _cellSize ??= TempLayoutV1.CreateV1().Rooms.Max(r => Math.Max(r.Width, r.Depth)) + PassageWidth + TempLayoutV1.WallThickness;
        // V1 방 크기는 상수 표에서 만들어져 바뀌지 않으므로 한 번만 계산한다(배치 생성 루프에서 매번 V1을 만들지 않게).
        private static float? _cellSize;
        private const int GridSize = 4;

        /// <summary>중앙 복도 노드는 세 방과 연결되는 4.5 m 정사각형 공간이다.</summary>
        private const float CorridorHallSize = 4.5f;

        public static HouseLayout Generate(int seed)
        {
            var random = new Random(seed);
            var adjacency = HouseLayoutFactory.AllRoomIds.ToDictionary(id => id, _ => new List<string>());
            foreach (var (a, b) in HouseLayoutFactory.Connections)
            {
                adjacency[a].Add(b);
                adjacency[b].Add(a);
            }

            Dictionary<string, (int x, int z)> cells = null;
            for (int attempt = 0; attempt < 200 && cells == null; attempt++)
                cells = TryPlace(random, adjacency);
            if (cells == null) return TempLayoutV1.CreateV1(); // 이론상 오지 않는다(나무 그래프, 4×4 격자)

            var layout = new HouseLayout { Name = $"RANDOM_{seed}" };
            var v1 = TempLayoutV1.CreateV1();
            foreach (var id in HouseLayoutFactory.AllRoomIds)
            {
                var size = v1.Rooms.First(r => r.RoomId == id);
                float w = size.Width, d = size.Depth;
                if (id == HouseLayoutFactory.CorridorStairs) w = d = CorridorHallSize;
                var (cx, cz) = cells[id];
                layout.Rooms.Add(new RoomRect { RoomId = id, CenterX = cx * CellSize, CenterZ = cz * CellSize, Width = w, Depth = d });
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

        private static Dictionary<string, (int x, int z)> TryPlace(Random random, Dictionary<string, List<string>> adjacency)
        {
            var cells = new Dictionary<string, (int x, int z)>();
            var used = new HashSet<(int, int)>();
            var root = HouseLayoutFactory.CorridorStairs;
            var start = (random.Next(GridSize), random.Next(GridSize));
            cells[root] = start;
            used.Add(start);
            var queue = new Queue<string>();
            queue.Enqueue(root);
            var dirs = new[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
            while (queue.Count > 0)
            {
                var id = queue.Dequeue();
                foreach (var next in adjacency[id].Where(x => !cells.ContainsKey(x)).OrderBy(_ => random.Next()))
                {
                    var (x, z) = cells[id];
                    var free = dirs.Select(dd => (x + dd.Item1, z + dd.Item2))
                        .Where(c => c.Item1 >= 0 && c.Item1 < GridSize && c.Item2 >= 0 && c.Item2 < GridSize && !used.Contains(c))
                        .OrderBy(_ => random.Next()).ToList();
                    if (free.Count == 0) return null;
                    cells[next] = free[0];
                    used.Add(free[0]);
                    queue.Enqueue(next);
                }
            }
            return cells.Count == HouseLayoutFactory.AllRoomIds.Length ? cells : null;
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
