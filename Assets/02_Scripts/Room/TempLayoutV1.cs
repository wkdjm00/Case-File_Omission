using System;
using System.Collections.Generic;
using System.Linq;

namespace CaseFileOmission.Rooms
{
    /// <summary>방 하나의 임시 바닥 사각형. X/Z 평면 미터, 중심은 바닥 중심, 가로(X)·세로(Z)는 벽 안쪽 유효 치수.</summary>
    public sealed class RoomRect
    {
        public string RoomId;
        public float CenterX, CenterZ, Width, Depth;

        public float MinX => CenterX - Width * 0.5f;
        public float MaxX => CenterX + Width * 0.5f;
        public float MinZ => CenterZ - Depth * 0.5f;
        public float MaxZ => CenterZ + Depth * 0.5f;

        public bool Contains(float x, float z, float margin = 0f) =>
            x >= MinX + margin && x <= MaxX - margin && z >= MinZ + margin && z <= MaxZ - margin;
    }

    /// <summary>
    /// 두 방 사이 문(벽 개구부). 이번 임시 구현에서는 열림/잠김 상태가 없다.
    /// 고정 배치(V1)는 두 방이 벽을 공유해 문 하나(Center)로 이어진다. 무작위 배치는 두 방 사이를 통로(복도)로 잇고,
    /// A/B는 통로가 각 방 벽과 만나는 개구부 가운데, Width는 개구부 폭이다(V1은 A=B=Center, Width=DoorWidth).
    /// </summary>
    public sealed class DoorLayout
    {
        public string DoorId, RoomA, RoomB;
        public float CenterX, CenterZ;
        public float AX, AZ, BX, BZ;
        public float Width = TempLayoutV1.DoorWidth;
    }

    /// <summary>방 배치 한 벌: 방 사각형 + 문(연결) + 방 사이 통로 사각형(어느 방에도 속하지 않는 이동 공간).</summary>
    public sealed class HouseLayout
    {
        public string Name;
        public List<RoomRect> Rooms = new List<RoomRect>();
        public List<DoorLayout> Doors = new List<DoorLayout>();
        public List<RoomRect> Passages = new List<RoomRect>();
    }

    /// <summary>
    /// 09 2026-11-13 TEMP_LAYOUT_V1의 좌표·크기·거리 값. 공간 ID·연결 그래프(<see cref="HouseLayoutFactory"/>)와 분리한 교체 가능한 임시 기술값이다.
    ///
    /// 2026-12-04: 각 RoomRect의 내부 치수를 프리팹 바닥의 실제 월드 크기(메시 × Shell 배율, 벽 두께 제외)에 맞춘다.
    /// (12-03에는 메시 원본 수치만 써서 방이 프리팹보다 1.1~2.5배 작게 만들어져 가구가 벽에 끼었다.)
    /// 바닥·가구·조명은 프리팹 크기와 배치를 그대로 유지하고, 1.0 m 플레이어 기준으로 통로 폭을 조정한다.
    /// </summary>
    public static class TempLayoutV1
    {
        public const string LayoutName = "TEMP_LAYOUT_V1";

        public const float RoomHeight = 3.0f;
        public const float WallThickness = 0.25f;
        public const float DoorWidth = 1.5f;
        public const float DoorHeight = 2.1f;

        // 게임보드 플레이어 말: 외형 1.0 m, 이동 판정 캡슐은 외형보다 약간 여유 있게 둔다.
        public const float PlayerHeight = 1.0f;
        public const float PlayerCollisionRadius = 0.35f;
        public const float PlayerCollisionHeight = 1.1f;

        // 거리·속도(임시). 세계 시간이나 조사 예산을 진행시키지 않는다.
        public const float PlayerMoveAnimationSpeed = 3.0f;
        public const float NpcMoveAnimationSpeed = 2.0f;
        public const float InteractionRange = 1.5f;
        public const float ConversationRange = 2.0f;
        public const float NpcObservationRange = 8.0f;
        public const float NpcOverhearRange = 4.0f;

        /// <summary>
        /// 지금 쓰는 배치. 기본은 원문 고정 배치(V1). 현장 화면은 의뢰마다 <see cref="RandomHouseLayout"/>로 만든 배치로 바꾼다
        /// (사용자 지정 2026-12-01: 계단 제거, 방 무작위 배치, 방 사이는 복도로 연결). 방 연결 그래프(게임 규칙)는 배치와 관계없이 같다.
        /// </summary>
        // 정적 필드 초기화 순서(아래 V1Rooms·V1Doors)에 기대지 않게 처음 쓸 때 만든다.
        private static HouseLayout _current;
        public static HouseLayout Current => _current ??= CreateV1();

        public static IReadOnlyList<RoomRect> Rooms => Current.Rooms;
        public static IReadOnlyList<DoorLayout> Doors => Current.Doors;
        public static IReadOnlyList<RoomRect> Passages => Current.Passages;

        public static void Use(HouseLayout layout) => _current = layout ?? CreateV1();
        public static void ResetToV1() => _current = CreateV1();

        public static HouseLayout CreateV1()
        {
            var layout = new HouseLayout { Name = LayoutName };
            layout.Rooms.AddRange(V1Rooms.Select(r => Room(
                r.RoomId, r.CenterX, r.CenterZ, r.Width, r.Depth)));
            layout.Doors.AddRange(V1Doors.Select(d => Door(
                d.DoorId, d.RoomA, d.RoomB, d.CenterX, d.CenterZ)));
            return layout;
        }

        private static readonly RoomRect[] V1Rooms =
        {
            // 사용자 지정 2026-12-04: 방 프리팹과 똑같이 보이도록, 프리팹 바닥의 실제 월드 크기(메시 × Shell 배율)에서
            // 벽 두께(0.25 m)를 뺀 내부 치수를 쓴다. FitRoomFloorToLayout의 +WallThickness가 프리팹 바닥 크기와 정확히 같아
            // 바닥·가구·장식이 프리팹 그대로 놓인다. 응접실 8.4375×5.5556, 식당 7.5×5.051, 주방 7.6×6.6, 창고 9.0×8.8,
            // 침실 5.5556×4.5918, 서재 11.0×9.5(프리팹 Shell/Floor 기준).
            // 고정 배치(V1)는 복도에서 왼쪽으로 응접실·식당·주방·창고가 벽 두께만큼 떨어져 이어지고, 침실(아래)·서재(위)는
            // 왼쪽 끝을 복도 왼쪽 벽에 맞춰 응접실과 벽 두께 이상 떨어지게 둔다.
            Room(HouseLayoutFactory.Reception, -6.59375f, 0f, 8.1875f, 5.3056f),
            Room(HouseLayoutFactory.Dining, -14.5625f, 0f, 7.25f, 4.801f),
            Room(HouseLayoutFactory.Kitchen, -22.1125f, 0f, 7.35f, 6.35f),
            Room(HouseLayoutFactory.PantryUtility, -30.4125f, 0f, 8.75f, 8.55f),
            Room(HouseLayoutFactory.CorridorStairs, 0f, 0f, 4.5f, 4.5f),
            Room(HouseLayoutFactory.Bedroom, 0.4028f, -4.6709f, 5.3056f, 4.3418f),
            Room(HouseLayoutFactory.Study, 3.125f, 7.125f, 10.75f, 9.25f),
        };

        private static readonly DoorLayout[] V1Doors =
        {
            Door("DOOR_01", HouseLayoutFactory.CorridorStairs, HouseLayoutFactory.Reception, -2.375f, 0f),
            Door("DOOR_02", HouseLayoutFactory.Reception, HouseLayoutFactory.Dining, -10.8125f, 0f),
            Door("DOOR_03", HouseLayoutFactory.Dining, HouseLayoutFactory.Kitchen, -18.3125f, 0f),
            Door("DOOR_04", HouseLayoutFactory.Kitchen, HouseLayoutFactory.PantryUtility, -25.9125f, 0f),
            Door("DOOR_05", HouseLayoutFactory.CorridorStairs, HouseLayoutFactory.Bedroom, 0.25f, -2.375f),
            Door("DOOR_06", HouseLayoutFactory.CorridorStairs, HouseLayoutFactory.Study, 0.25f, 2.375f),
        };

        public static RoomRect GetRoom(string roomId)
        {
            string normalizedId = HouseLayoutFactory.NormalizeRoomId(roomId);
            return Rooms.FirstOrDefault(r => r.RoomId == normalizedId);
        }

        public static DoorLayout FindDoor(string roomA, string roomB) =>
            Doors.FirstOrDefault(d => (d.RoomA == roomA && d.RoomB == roomB) || (d.RoomA == roomB && d.RoomB == roomA));

        /// <summary>
        /// 09 「생성 및 Unity 자동 검증」 중 좌표만으로 확인할 수 있는 항목. 문제가 없으면 빈 목록.
        /// - 모든 공간 ID가 정확히 한 번 정의되고 그래프에 포함되며, 그래프가 하나로 이어져 있다.
        /// - 방끼리 겹치지 않는다(공유 벽 두께만큼 떨어져 있다).
        /// - 각 문이 두 방 사이 벽 안에 있고, 문 폭만큼 양쪽 방과 맞닿아 있다(고정 배치). 통로 배치는 <see cref="RandomHouseLayout.Validate"/>가 따로 본다.
        /// (계단 오브젝트는 사용자 지정 2026-12-01로 없앴다.)
        /// </summary>
        public static List<string> Validate()
        {
            var issues = new List<string>();
            var graph = HouseLayoutFactory.CreateStandardHouse();

            foreach (var id in HouseLayoutFactory.AllRoomIds)
            {
                int count = Rooms.Count(r => r.RoomId == id);
                if (count != 1) issues.Add($"{id}: 배치가 {count}개입니다.");
            }
            foreach (var r in Rooms)
                if (!graph.RoomExists(r.RoomId)) issues.Add($"{r.RoomId}: 그래프에 없는 방입니다.");

            var first = HouseLayoutFactory.AllRoomIds[0];
            foreach (var id in HouseLayoutFactory.AllRoomIds)
                if (!graph.CanReach(first, id)) issues.Add($"{id}: {first}에서 도달할 수 없습니다.");

            for (int i = 0; i < Rooms.Count; i++)
            for (int j = i + 1; j < Rooms.Count; j++)
            {
                var a = Rooms[i];
                var b = Rooms[j];
                float gapX = Math.Max(a.MinX - b.MaxX, b.MinX - a.MaxX);
                float gapZ = Math.Max(a.MinZ - b.MaxZ, b.MinZ - a.MaxZ);
                if (Math.Max(gapX, gapZ) < WallThickness - 0.001f)
                    issues.Add($"{a.RoomId}와 {b.RoomId}가 겹치거나 벽 두께보다 가깝습니다.");
            }

            foreach (var d in Doors)
            {
                var a = GetRoom(d.RoomA);
                var b = GetRoom(d.RoomB);
                if (a == null || b == null) { issues.Add($"{d.DoorId}: 방 배치가 없습니다."); continue; }
                if (!graph.AreConnected(d.RoomA, d.RoomB)) issues.Add($"{d.DoorId}: 그래프에 연결이 없습니다.");
                if (!DoorFitsWall(d, a, b)) issues.Add($"{d.DoorId}: 두 방 사이 벽 위에 있지 않거나 문 폭만큼 맞닿지 않습니다.");
            }
            return issues;
        }

        /// <summary>문이 두 방 사이 벽(두께 0.25 m) 안에 있고, 벽을 따라 문 폭 전체가 두 방 모두와 맞닿는지.</summary>
        public static bool DoorFitsWall(DoorLayout d, RoomRect a, RoomRect b)
        {
            const float eps = 0.01f;
            float half = DoorWidth * 0.5f;

            // 벽이 X축에 수직(두 방이 좌우로 붙음)
            bool betweenX = (Near(a.MaxX + WallThickness, b.MinX) && d.CenterX > a.MaxX - eps && d.CenterX < b.MinX + eps)
                         || (Near(b.MaxX + WallThickness, a.MinX) && d.CenterX > b.MaxX - eps && d.CenterX < a.MinX + eps);
            if (betweenX)
                return d.CenterZ - half >= Math.Max(a.MinZ, b.MinZ) - eps && d.CenterZ + half <= Math.Min(a.MaxZ, b.MaxZ) + eps;

            bool betweenZ = (Near(a.MaxZ + WallThickness, b.MinZ) && d.CenterZ > a.MaxZ - eps && d.CenterZ < b.MinZ + eps)
                         || (Near(b.MaxZ + WallThickness, a.MinZ) && d.CenterZ > b.MaxZ - eps && d.CenterZ < a.MinZ + eps);
            if (betweenZ)
                return d.CenterX - half >= Math.Max(a.MinX, b.MinX) - eps && d.CenterX + half <= Math.Min(a.MaxX, b.MaxX) + eps;

            return false;
        }

        private static bool Near(float a, float b) => Math.Abs(a - b) < 0.01f;

        private static RoomRect Room(string id, float x, float z, float w, float d) =>
            new RoomRect { RoomId = id, CenterX = x, CenterZ = z, Width = w, Depth = d };

        private static DoorLayout Door(string id, string a, string b, float x, float z) =>
            new DoorLayout { DoorId = id, RoomA = a, RoomB = b, CenterX = x, CenterZ = z, AX = x, AZ = z, BX = x, BZ = z, Width = DoorWidth };
    }
}
