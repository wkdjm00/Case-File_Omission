namespace CaseFileOmission.Rooms
{
    /// <summary>
    /// 실제 공간 6개와 연결용 중앙 복도 1개.
    /// 현관 홀은 배치·연결 그래프에서 제외한다. 기존 저장 데이터 호환을 위해 ID 상수만 남긴다.
    /// 복도는 경로 계산을 위한 연결 공간이며 별도 조사실로 취급하지 않는다.
    /// </summary>
    public static class HouseLayoutFactory
    {
        public const string EntranceHall = "ROOM_ENTRANCE_HALL";
        public const string Reception = "ROOM_RECEPTION";
        public const string Dining = "ROOM_DINING";
        public const string Kitchen = "ROOM_KITCHEN";
        public const string PantryUtility = "ROOM_PANTRY_UTILITY";
        public const string CorridorStairs = "ROOM_CORRIDOR_STAIRS";
        public const string Bedroom = "ROOM_BEDROOM";
        public const string Study = "ROOM_STUDY";

        public static readonly string[] AllRoomIds =
        {
            Reception, Dining, Kitchen, PantryUtility, CorridorStairs, Bedroom, Study
        };

        /// <summary>집을 드나드는 곳. 현관 홀을 없앤 뒤로는 중앙 복도가 출입·이탈 장소를 대신한다.</summary>
        public const string DepartureRoom = CorridorStairs;

        /// <summary>이전 현관 홀 ID는 중앙 복도로 변환해 기존 데이터가 빈 공간을 가리키지 않게 한다.</summary>
        public static string NormalizeRoomId(string roomId) =>
            roomId == EntranceHall ? CorridorStairs : roomId;

        /// <summary>표시 이름(임시).</summary>
        public static string GetDisplayName(string roomId) => NormalizeRoomId(roomId) switch
        {
            Reception => "응접실",
            Dining => "식당",
            Kitchen => "주방",
            PantryUtility => "창고",
            CorridorStairs => "복도",
            Bedroom => "침실",
            Study => "서재",
            _ => roomId
        };

        /// <summary>09 확정: 컴퓨터가 있는 방(대상자 번호 파일 비밀번호 입력). 임시로 서재만 둔다.</summary>
        public static bool RoomHasComputer(string roomId) => roomId == Study;

        /// <summary>
        /// 방 연결(게임 규칙). 09 TEMP_LAYOUT_V1의 문 7개와 같다. 현장 화면의 방 위치는 의뢰마다 무작위로 바뀌지만
        /// (<see cref="RandomHouseLayout"/>) 이 연결은 그대로이고, 연결된 두 방 사이를 통로(복도)로 잇는다.
        /// </summary>
        public static readonly (string a, string b)[] Connections =
        {
            (CorridorStairs, Reception), (Reception, Dining), (Dining, Kitchen),
            (Kitchen, PantryUtility), (CorridorStairs, Bedroom), (CorridorStairs, Study)
        };

        public static RoomGraph CreateStandardHouse()
        {
            var graph = new RoomGraph();
            foreach (var id in AllRoomIds)
                graph.AddRoom(new RoomDefinition(id, GetDisplayName(id)));

            foreach (var (a, b) in Connections)
                graph.Connect(a, b);

            return graph;
        }
    }
}
