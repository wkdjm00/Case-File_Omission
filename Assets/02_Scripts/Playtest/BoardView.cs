using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using CaseFileOmission.Game;
using CaseFileOmission.NPC;
using CaseFileOmission.Police;
using CaseFileOmission.Rooms;
using UnityEngine;

namespace CaseFileOmission.Playtest
{
    /// <summary>방 바닥 클릭 판정용. 방 ID만 들고 있고 판정 로직은 없다.</summary>
    public sealed class RoomFloorMarker : MonoBehaviour
    {
        public string RoomId;
    }

    /// <summary>말(인물) 클릭 판정·이동 연출. 위치 계산 결과를 보여 주기만 하며 게임 상태를 바꾸지 않는다.</summary>
    public sealed class PieceView : MonoBehaviour
    {
        public string OccupantId;
        public string BodyKey;
        public TextMesh Label;
        public float Speed = TempLayoutV1.NpcMoveAnimationSpeed;
        /// <summary>참이면 이동을 마치거나 방을 벗어날 때 숨긴다(관찰 범위 밖으로 나간 인물).</summary>
        public bool HideOnArrive;
        /// <summary>참이면 걷던 경로를 그대로 두고 제자리에 멈춘다(대화창이 열려 있는 동안).</summary>
        public bool Paused;

        private readonly Queue<Vector3> _path = new Queue<Vector3>();

        public bool IsMoving => _path.Count > 0;

        /// <summary>걷던 경로를 버린다(키보드로 직접 움직일 때).</summary>
        public void Stop()
        {
            _path.Clear();
            HideOnArrive = false;
        }

        public void MoveAlong(IEnumerable<Vector3> waypoints)
        {
            _path.Clear();
            HideOnArrive = false;
            foreach (var p in waypoints) _path.Enqueue(p);
        }

        public void Snap(Vector3 position)
        {
            _path.Clear();
            HideOnArrive = false;
            transform.position = position;
        }

        private void Update()
        {
            if (Paused || _path.Count == 0) return;
            var target = _path.Peek();
            // 걷는 방향을 바라본다(추적 카메라가 캐릭터 뒤쪽에 선다).
            var dir = target - transform.position;
            dir.y = 0;
            if (dir.sqrMagnitude > 0.0004f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), 12f * Time.deltaTime);
            transform.position = Vector3.MoveTowards(transform.position, target, Speed * Time.deltaTime);
            if ((transform.position - target).sqrMagnitude < 0.0004f) _path.Dequeue();
            if (HideOnArrive && _path.Count <= 2)
            {
                // 문을 지나면(남은 경로가 문 바깥 지점·목적지뿐이면) 숨긴다.
                HideOnArrive = false;
                var end = _path.Count > 0 ? _path.Last() : transform.position;
                _path.Clear();
                transform.position = end;
                gameObject.SetActive(false);
            }
        }
    }

    /// <summary>방 하나에 놓을 소품(보유 모델) 배치 데이터. 좌표는 방 중심 기준 m.</summary>
    [Serializable]
    public sealed class PropPlacement
    {
        public GameObject Prefab;
        public string RoomId;
        public Vector3 LocalPosition;
        public float RotationY;
        public float Scale = 1f;
    }

    /// <summary>
    /// 3D 사건 현장 게임판. 방 구조는 의뢰 시드로 무작위 배치하고,
    /// 방 안의 가구·소품 위치와 크기는 Rooms 폴더 프리팹에 저장된 배치를 사용한다.
    /// 게임 상태의 인물 위치는 말로 표시한다.
    /// </summary>
    public sealed class BoardView : MonoBehaviour
    {
        /// <summary>벽 높이(시각). 말 1 m가 사람 1.7 m에 해당하므로 2.2 m ≈ 사람 기준 3.7 m 벽. 방 내부가 더 분명히 구분되도록 높였다.</summary>
        // 방 프리팹 벽 높이(약 3 m)에 맞춘다. 메인화면 책상 프리팹에는 적용되지 않는다.
        public const float WallVisualHeight = 3.0f;
        private const float PieceTargetHeight = 1.0f;
        private const float PlayerTargetHeight = TempLayoutV1.PlayerHeight;

        public Font LabelFont;
        public GameObject PlayerPrefab, PolicePrefab, CriminalPrefab;
        public GameObject[] NpcBodyPrefabs = new GameObject[5];
        [Tooltip("사망한 NPC(시신) 모델. 누운 자세로 만든 모델이라 따로 눕히지 않는다. 비우면 NPC_Body_03을 눕혀 대신한다.")]
        public GameObject VictimPrefab;
        [Tooltip("방 프리팹에 있는 촛대 위에 빠진 촛불을 채울 프리팹(SM_candle_13).")]
        public GameObject CandleOnStandPrefab;
        public List<PropPlacement> Props = new List<PropPlacement>();

        /// <summary>얼굴 오브젝트 스프라이트 시트(가로로 프레임이 늘어선 한 장). 얼굴 이름은 PlaytestTexts.FaceObject/PoliceFaceObject와 같다.</summary>
        [Serializable]
        public sealed class FaceSheet
        {
            public string Face;
            public Texture2D Sheet;
            public int Frames = 8;
        }

        [Tooltip("NPC·경찰 머리 자리에 띄우는 얼굴 오브젝트 스프라이트(8프레임). 없는 얼굴은 임시 도형으로 대신한다.")]
        public List<FaceSheet> FaceSheets = new List<FaceSheet>();
        [Tooltip("얼굴 스프라이트 한 칸의 가로 크기(월드 단위)")]
        public float FaceSpriteSize = 0.4f;
        [Tooltip("얼굴 스프라이트를 몸 위로 띄우는 간격(월드 단위)")]
        public float FaceSpriteGap = 0.02f; // 사용자 지정 2026-12-01: 올린 높이의 절반만큼 다시 내림
        /// <summary>얼굴을 머리 자리에서 더 올리는 높이(사용자 지정 2026-12-04). 이름 띠·상태 아이콘 높이는 FieldHud가 이 위에 둔다.</summary>
        public const float FaceRaise = 0.08f;
        [Tooltip("얼굴 스프라이트 초당 프레임")]
        public float FaceSpriteFps = 8f;

        [Tooltip("조사 오브젝트 그림(UI/Clue). 오브젝트 이름이 그림 이름에 들어 있으면 그 그림을 띄운다.")]
        public Texture2D[] ClueObjectImages = Array.Empty<Texture2D>();
        [Tooltip("조사 오브젝트 그림 가로 크기(월드 단위)")]
        public float ClueImageSize = 0.5f;
        [Tooltip("조사 오브젝트 그림이 떠 있는 높이(바닥에서, 월드 단위)")]
        public float ClueFloatHeight = 0.6f;

        /// <summary>방 배치 프리팹(가구·소품·조명·바닥 재질). 방 가운데에 놓고, 벽·천장은 끄고 판의 낮은 벽을 쓴다.</summary>
        [Serializable]
        public sealed class RoomPrefab
        {
            public string RoomId;
            public GameObject Prefab;
        }


        [Tooltip("벽 액자 가운데 높이(바닥에서, m)")]
        public float WallFrameHeight = 1.8f;
        [Tooltip("벽 촛대 가운데 높이(바닥에서, m)")]
        public float WallSconceHeight = 1.7f;

        [Header("게임보드 실내 조명")]
        [Tooltip("집 전체를 위에서 고르게 비추는 실내 조명 색")]
        public Color IndoorLightColor = new Color(1f, 0.92f, 0.8f);
        [Tooltip("집 전체를 비추는 실내 조명 세기")]
        [Range(0f, 3f)] public float IndoorLightIntensity = 0.9f;

        [Tooltip("방마다 배치 프리팹. 같은 RoomId를 여러 번 등록하면 의뢰별로 하나를 무작위 선택한다.")]
        public List<RoomPrefab> RoomPrefabs = new List<RoomPrefab>();

        private readonly Dictionary<string, PieceView> _pieces = new Dictionary<string, PieceView>();
        /// <summary>피해자로 공개된 인물에게 한 번 고른 몸체. 다른 인물의 역할 공개로 몸체가 바뀌지 않게 의뢰 동안 유지한다.</summary>
        private readonly Dictionary<string, string> _victimBodies = new Dictionary<string, string>();
        private string _victimBodiesContractId;
        private readonly Dictionary<string, Renderer> _floors = new Dictionary<string, Renderer>();
        private readonly Dictionary<string, Transform> _roomPrefabInstances = new Dictionary<string, Transform>();
        private readonly Dictionary<string, Transform> _interactionPoints = new Dictionary<string, Transform>();
        private readonly Dictionary<string, Color> _floorColors = new Dictionary<string, Color>();
        private Transform _piecesRoot;
        private bool _built;

        public IReadOnlyDictionary<string, Transform> InteractionPoints => _interactionPoints;

        /// <summary>게임보드를 펼칠 때 솟아오르는 연출용: 집(바닥·벽·가구)과 말 묶음.</summary>
        public IEnumerable<Transform> RiseRoots()
        {
            if (_house != null) yield return _house;
            if (_piecesRoot != null) yield return _piecesRoot;
        }

        /// <summary>지금 배치의 방·통로 전체를 감싸는 사각형 가운데와 긴 변(m).</summary>
        public static void HouseBounds(out Vector3 center, out float span)
        {
            var all = TempLayoutV1.Rooms.Concat(TempLayoutV1.Passages).ToList();
            float x0 = all.Min(r => r.MinX), x1 = all.Max(r => r.MaxX), z0 = all.Min(r => r.MinZ), z1 = all.Max(r => r.MaxZ);
            center = new Vector3((x0 + x1) * 0.5f, 0, (z0 + z1) * 0.5f);
            span = Mathf.Max(x1 - x0, z1 - z0);
        }

        public static Vector3 RoomCenter(string roomId)
        {
            var r = TempLayoutV1.GetRoom(roomId);
            return r == null ? Vector3.zero : new Vector3(r.CenterX, 0f, r.CenterZ);
        }

        private Transform _house;
        private string _layoutContractId;

        public void Build()
        {
            if (_built) return;
            _built = true;
            BuildHouse();
            _piecesRoot = new GameObject("Pieces").transform;
            _piecesRoot.SetParent(transform, false);
        }

        private void BuildHouse(HouseLayout layout = null)
        {
            _roomPrefabInstances.Clear();
            // 계약 수락 전에는 기본 배치, 실제 계약에는 EnsureLayoutFor가 전달한 랜덤 배치를 사용한다.
            // 가구·조명·프리팹은 그대로 두고 방 크기와 벽·바닥을 선택된 레이아웃에 맞춘다.
            TempLayoutV1.Use(layout ?? TempLayoutV1.CreateV1());
            _house = new GameObject("House_" + TempLayoutV1.Current.Name).transform;
            _house.SetParent(transform, false);

            foreach (var room in TempLayoutV1.Rooms)
                BuildRoom(_house, room);
            foreach (var passage in TempLayoutV1.Passages)
                BuildPassageFloor(_house, passage);
            BuildWalls(_house);
            BuildIndoorLight(_house);
            foreach (var prop in Props)
                if (prop.RoomId != HouseLayoutFactory.EntranceHall && !HasRoomPrefab(prop.RoomId))
                    PlaceProp(_house, prop);

            // 방 프리팹의 가구·장식·기존 가구 콜라이더가 문 앞을 막지 않도록 실제 입구 폭만큼 비운다.
            Physics.SyncTransforms();
            ClearDoorwayObstructions();
            ClearCodePropsFromDoorways();
            Physics.SyncTransforms();
        }

        /// <summary>
        /// 참고 이미지형 방 배치를 의뢰 ID 시드로 한 번 생성한다. 같은 의뢰에서는 저장·불러오기 후에도 위치가 유지되고,
        /// 방 내부 가구 배치는 Rooms 폴더 프리팹에 저장된 배치를 그대로 사용한다.
        /// </summary>
        private void EnsureLayoutFor(GameSession s)
        {
            string cid = s.CurrentContract?.ContractId ?? s.LastContract?.ContractId;
            if (cid == null || cid == _layoutContractId) return;
            _layoutContractId = cid;
            var layout = RandomHouseLayout.Generate(GameSession.StableSeed("house-layout:" + cid));
            if (_house != null) Destroy(_house.gameObject);
            _floors.Clear();
            _floorColors.Clear();
            _interactionPoints.Clear();
            BuildHouse(layout);
            foreach (var p in _pieces.Values) if (p != null) Destroy(p.gameObject);
            _pieces.Clear();
            foreach (var t in _objectMarkers.Values) if (t != null) Destroy(t.gameObject);
            _objectMarkers.Clear();
            _objectsContractId = null;
        }

        /// <summary>방 사이 통로 바닥(응접실 프리팹 재질 사용). 어느 방에도 속하지 않는 이동 공간이다.</summary>
        private void BuildPassageFloor(Transform parent, RoomRect passage)
        {
            var floor = VisualOnlyMeshFactory.Create(PrimitiveType.Cube);
            floor.name = "Passage_" + passage.RoomId;
            floor.transform.SetParent(parent, false);
            floor.transform.position = new Vector3(passage.CenterX, -0.05f, passage.CenterZ);

            // 방 바닥은 네 변을 벽 중심선까지 연장한다. 통로도 같은 기준을 사용해
            // 출입구와 벽 아래에 얇은 틈이 남지 않도록 정확히 맞춘다.
            float wallThickness = TempLayoutV1.WallThickness;
            float visualWidth = passage.Width + wallThickness;
            float visualDepth = passage.Depth + wallThickness;
            floor.transform.localScale = new Vector3(visualWidth, 0.1f, visualDepth);
            var renderer = floor.GetComponent<Renderer>();
            renderer.material = MakeMaterial(FloorColor(HouseLayoutFactory.CorridorStairs));
            var material = CorridorFloorMaterial(visualWidth, visualDepth);
            if (material != null) renderer.material = material;
        }

        /// <summary>
        /// 복도·통로 바닥 재질: 응접실 프리팹 바닥 재질을 복제해, 응접실 프리팹에서 보이는 것과 같은 1 m당 무늬 밀도로 깐다.
        /// 큐브 윗면 UV는 0~1이므로 (1 m당 반복 수 × 크기)를 타일링으로 쓴다.
        /// </summary>
        private Material CorridorFloorMaterial(float width, float depth)
        {
            var materialSource = FindRoomPrefabForVisuals(HouseLayoutFactory.Reception);
            var src = materialSource?.Prefab.transform.Find("Shell/Floor");
            var source = src != null ? src.GetComponent<Renderer>() : null;
            var mesh = src != null ? src.GetComponent<MeshFilter>()?.sharedMesh : null;
            if (source == null || source.sharedMaterial == null) return null;
            var mat = new Material(source.sharedMaterial);
            var worldSize = MeshSize(src);
            if (mesh != null && worldSize.x > 0.0001f && worldSize.z > 0.0001f)
            {
                var span = UvSpan(mesh);
                var tiling = mat.mainTextureScale;
                float perMeterX = tiling.x * span.x / worldSize.x;
                float perMeterZ = tiling.y * span.y / worldSize.z;
                mat.mainTextureScale = new Vector2(perMeterX * width, perMeterZ * depth);
            }
            return mat;
        }

        /// <summary>메시 UV가 덮는 범위(가로, 세로). 방 프리팹 바닥은 1 m당 UV 1이라 원본 크기와 같다(읽을 수 없는 메시는 그 크기로 대신).</summary>
        private static Vector2 UvSpan(UnityEngine.Mesh mesh)
        {
            if (mesh == null) return Vector2.one;
            var fallback = new Vector2(Mathf.Max(0.0001f, mesh.bounds.size.x), Mathf.Max(0.0001f, mesh.bounds.size.z));
            if (!mesh.isReadable) return fallback;
            var uv = mesh.uv;
            if (uv == null || uv.Length == 0) return fallback;
            float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
            foreach (var p in uv)
            {
                u0 = Mathf.Min(u0, p.x); u1 = Mathf.Max(u1, p.x);
                v0 = Mathf.Min(v0, p.y); v1 = Mathf.Max(v1, p.y);
            }
            return new Vector2(Mathf.Max(0.0001f, u1 - u0), Mathf.Max(0.0001f, v1 - v0));
        }

        private void BuildRoom(Transform parent, RoomRect room)
        {
            var root = new GameObject(room.RoomId).transform;
            root.SetParent(parent, false);
            root.position = new Vector3(room.CenterX, 0, room.CenterZ);

            // 방 바닥 표식은 방 ID용 빈 오브젝트다. 보이지 않는 바닥 큐브/콜라이더를 만들지 않는다.
            var floorMarker = new GameObject("Floor");
            floorMarker.transform.SetParent(root, false);
            floorMarker.transform.localPosition = Vector3.zero;
            floorMarker.AddComponent<RoomFloorMarker>().RoomId = room.RoomId;

            // 방 프리팹에 바닥이 있으면 해당 메쉬·재질·UV·크기를 그대로 표시한다.
            var prefabFloor = PlaceRoomPrefab(root, room);
            Renderer floorRenderer = prefabFloor != null ? prefabFloor.GetComponent<Renderer>() : null;

            // 프리팹이 없는 중앙 복도는 응접실 프리팹의 바닥 재질을 이어받는다.
            if (floorRenderer == null && room.RoomId == HouseLayoutFactory.CorridorStairs)
            {
                var material = CorridorFloorMaterial(room.Width + TempLayoutV1.WallThickness, room.Depth + TempLayoutV1.WallThickness);
                if (material != null) floorRenderer = CreateFallbackFloor(root, room, material);
            }

            // 다른 프리팹이 없는 방에만 단색 시각 바닥을 쓴다. 이 바닥도 충돌 판정은 갖지 않는다.
            // 방 프리팹 등록이 빠져(씬의 참조 끊김 등) 단색 바닥이 깔리면 바로 알 수 있게 남긴다.
            if (floorRenderer == null)
            {
                if (room.RoomId != HouseLayoutFactory.CorridorStairs)
                    Debug.LogWarning($"[BoardView] {room.RoomId}: 방 프리팹(Shell/Floor)을 찾지 못해 단색 FallbackFloor를 깝니다. RoomPrefabs 등록을 확인하세요.");
                floorRenderer = CreateFallbackFloor(root, room, MakeMaterial(FloorColor(room.RoomId)));
            }

            _floors[room.RoomId] = floorRenderer;
            _floorColors[room.RoomId] = floorRenderer.sharedMaterial != null
                ? floorRenderer.sharedMaterial.color
                : FloorColor(room.RoomId);

            // 조사 지점: 방 안 상호작용 기준점(고정 ID). 외형을 바꿔도 이 지점과 ID는 유지한다.
            var point = new GameObject("INTERACT_" + room.RoomId).transform;
            point.SetParent(root, false);
            point.localPosition = new Vector3(-room.Width * 0.25f, 0, -room.Depth * 0.2f);
            // 사용자 지정 2026-12-01: 모델링하지 않은 표시(노란 원판)와 바닥의 방 이름 글씨는 두지 않는다.
            _interactionPoints[room.RoomId] = point;
        }

        private static Renderer CreateFallbackFloor(Transform root, RoomRect room, Material material)
        {
            var floor = VisualOnlyMeshFactory.Create(PrimitiveType.Cube);
            floor.name = "FallbackFloor";
            floor.transform.SetParent(root, false);
            floor.transform.localScale = new Vector3(
                room.Width + TempLayoutV1.WallThickness,
                0.1f,
                room.Depth + TempLayoutV1.WallThickness);
            floor.transform.localPosition = new Vector3(0f, -0.05f, 0f);

            var renderer = floor.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }

        private bool HasRoomPrefab(string roomId) => RoomPrefabs.Exists(r => r != null && r.RoomId == roomId && r.Prefab != null);

        /// <summary>복도 바닥·벽 재질용 프리팹. 제거된 현관 홀은 제외하고, 우선 응접실을 사용한다.</summary>
        private RoomPrefab FindRoomPrefabForVisuals(string preferredRoomId)
        {
            if (RoomPrefabs == null) return null;
            return RoomPrefabs
                .Where(r => r != null && r.Prefab != null && r.RoomId != HouseLayoutFactory.EntranceHall)
                .OrderBy(r => r.RoomId == preferredRoomId ? 0 : 1)
                .ThenBy(r => r.RoomId, StringComparer.Ordinal)
                .ThenBy(r => r.Prefab.name, StringComparer.Ordinal)
                .FirstOrDefault(r =>
                {
                    var floor = r.Prefab.transform.Find("Shell/Floor");
                    return floor != null && floor.GetComponent<Renderer>() != null;
                });
        }

        /// <summary>
        /// Rooms 폴더의 방 프리팹을 방 가운데에 둔다.
        /// 프리팹 자체에 보드 크기·가구 위치·가구 크기를 저장하므로 실행 중에는 가구를 재배치하거나 축소하지 않는다.
        /// 카메라를 가리는 Shell 외형은 보드의 낮은 벽·연속 바닥으로 대체하지만 프리팹 재질은 그대로 참조한다.
        /// </summary>
        private Transform PlaceRoomPrefab(Transform roomRoot, RoomRect room)
        {
            // 같은 RoomId에 등록된 프리팹은 같은 방 종류의 외형 변형이다.
            // 의뢰 ID와 방 ID로 선택하므로 저장·불러오기 후에도 같은 변형이 유지된다.
            var entries = RoomPrefabs
                .Where(r => r != null && r.RoomId == room.RoomId && r.Prefab != null)
                .OrderBy(r => r.Prefab.name, StringComparer.Ordinal)
                .ToList();
            if (entries.Count == 0) return null;

            string variantSeed = string.IsNullOrEmpty(_layoutContractId)
                ? TempLayoutV1.Current.Name
                : _layoutContractId;
            int seed = GameSession.StableSeed("room-prefab-variant:" + variantSeed + ":" + room.RoomId);
            int variantIndex = (int)(unchecked((uint)seed) % (uint)entries.Count);
            var entry = entries[variantIndex];
            var inst = Instantiate(entry.Prefab, roomRoot);
            inst.name = "RoomPrefab_" + entry.Prefab.name;
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            // 원본 방 프리팹의 구조 벽·바닥·천장 충돌체는 고정 배치용이다.
            // 랜덤 배치에서는 이 충돌체가 새 통로 위치를 무시하고 출입구를 막으므로,
            // 구조 충돌체만 비활성화하고 가구(Col_*) 충돌체는 그대로 유지한다.
            ConfigureRoomPrefabColliders(inst.transform);
            PlaceCandlesOnStands(inst.transform);
            SnapWallDecorToWalls(inst.transform, room);
            _roomPrefabInstances[room.RoomId] = inst.transform;

            Transform floor = null;
            var shell = inst.transform.Find("Shell");
            if (shell != null)
                foreach (Transform t in shell)
                {
                    if (t.name == "Floor")
                    {
                        floor = t;
                        t.gameObject.SetActive(true);
                    }
                    else
                    {
                        // 게임보드에서는 프리팹의 바닥 그대로 보이고, 벽은 개구부가 반영된 보드 벽이 맡는다.
                        t.gameObject.SetActive(false);
                    }
                }
            // 원본 구조 충돌체는 끄고 가구 Col_* 충돌체는 유지한다.
            // 벽 충돌은 아래 BuildWalls에서 개구부를 반영해 생성한 벽 세그먼트가 담당한다.
            if (floor != null && floor.GetComponent<Renderer>() != null)
                FitRoomFloorToLayout(floor, room);
            return floor != null && floor.GetComponent<Renderer>() != null ? floor : null;
        }

        /// <summary>
        /// 방 프리팹이 없는 중앙 복도 등 _house 바로 아래에 배치한 PROP_* 소품도
        /// 모든 방의 문 개구부를 기준으로 검사해 입구를 막으면 제거한다.
        /// </summary>
        /// <summary>
        /// 방의 문마다 비워야 할 통행 영역. 문 폭에 여유를 더해, 방 안쪽 깊이뿐 아니라 벽 두께와 통로 쪽까지 덮는다.
        /// 방 프리팹 가구는 원래 더 큰 방 기준으로 놓여 있어 벽을 뚫고 통로 쪽으로 튀어나온 것도 있으므로,
        /// 통로 사각형 전체도 비울 영역에 넣는다.
        /// </summary>
        private static List<Bounds> DoorwayClearZones(RoomRect room)
        {
            const float clearDepth = 1.35f;
            const float outsideDepth = 1.0f;
            const float sideMargin = 0.2f;
            float t = TempLayoutV1.WallThickness;
            float clearHeight = Mathf.Max(TempLayoutV1.DoorHeight, 2.0f);
            var zones = new List<Bounds>();

            foreach (var door in TempLayoutV1.Doors)
            {
                var points = new List<Vector3>();
                if (door.RoomA == room.RoomId) points.Add(new Vector3(door.AX, 0f, door.AZ));
                if (door.RoomB == room.RoomId) points.Add(new Vector3(door.BX, 0f, door.BZ));
                foreach (var point in points)
                {
                    // 개구부가 놓인 벽: 세로벽(X 고정)이면 방 안쪽은 ±X, 가로벽이면 ±Z.
                    float dMinX = Mathf.Abs(point.x - (room.MinX - t * 0.5f)), dMaxX = Mathf.Abs(point.x - (room.MaxX + t * 0.5f));
                    float dMinZ = Mathf.Abs(point.z - (room.MinZ - t * 0.5f)), dMaxZ = Mathf.Abs(point.z - (room.MaxZ + t * 0.5f));
                    float best = Mathf.Min(Mathf.Min(dMinX, dMaxX), Mathf.Min(dMinZ, dMaxZ));
                    bool onXWall = best == dMinX || best == dMaxX;
                    Vector3 inward = onXWall
                        ? new Vector3(best == dMinX ? 1f : -1f, 0f, 0f)
                        : new Vector3(0f, 0f, best == dMinZ ? 1f : -1f);

                    float width = Mathf.Max(door.Width + sideMargin * 2f, TempLayoutV1.PlayerCollisionRadius * 2f + sideMargin);
                    float depth = clearDepth + outsideDepth;
                    Vector3 size = onXWall ? new Vector3(depth, clearHeight, width) : new Vector3(width, clearHeight, depth);
                    Vector3 center = point + inward * ((clearDepth - outsideDepth) * 0.5f) + Vector3.up * (clearHeight * 0.5f);
                    zones.Add(new Bounds(center, size));
                }
            }

            foreach (var passage in TempLayoutV1.Passages)
                zones.Add(new Bounds(
                    new Vector3(passage.CenterX, clearHeight * 0.5f, passage.CenterZ),
                    new Vector3(passage.Width + t * 2f, clearHeight, passage.Depth + t * 2f)));
            return zones;
        }

        private void ClearCodePropsFromDoorways()
        {
            if (_house == null) return;

            foreach (var room in TempLayoutV1.Rooms)
            {
                var clearZones = DoorwayClearZones(room);
                if (!TempLayoutV1.Doors.Any(d => d.RoomA == room.RoomId || d.RoomB == room.RoomId)) continue;
                string prefix = "PROP_" + room.RoomId + "_";

                foreach (Transform prop in _house)
                {
                    if (prop == null || !prop.gameObject.activeSelf
                        || !prop.name.StartsWith(prefix, StringComparison.Ordinal))
                        continue;

                    bool blocks = prop.GetComponentsInChildren<Renderer>(true)
                        .Any(r => r != null && clearZones.Any(zone => zone.Intersects(r.bounds)));
                    if (blocks)
                        prop.gameObject.SetActive(false);
                }
            }
        }

        /// <summary>
        /// 고정 방 배치의 구조 충돌체를 끈다. 통로에 대응하는 벽과 바닥은
        /// 현재 랜덤 레이아웃에서 다시 생성하므로, 원본의 전체 벽 콜라이더가 문을 막으면 안 된다.
        /// 가구용 Col_* 충돌체는 건드리지 않는다.
        /// </summary>
        private static void ConfigureRoomPrefabColliders(Transform roomRoot)
        {
            if (roomRoot == null) return;
            var colliderRoot = roomRoot.Find("Colliders");
            if (colliderRoot == null) return;

            foreach (var collider in colliderRoot.GetComponentsInChildren<Collider>(true))
            {
                if (collider == null) continue;
                string name = collider.gameObject.name;
                bool structural = name == "Floor"
                    || name == "Ceiling"
                    || name.StartsWith("Wall_", StringComparison.Ordinal);
                if (structural) collider.enabled = false;
            }
        }

        /// <summary>
        /// 방 프리팹의 문 앞을 플레이어 말 너비만큼 비운다.
        /// 시각 오브젝트와 기존 Col_* 가구 충돌체를 함께 제거해 보이는 것/막히는 판정이 다르지 않게 한다.
        /// </summary>
        private void ClearDoorwayObstructions()
        {
            foreach (var pair in _roomPrefabInstances)
            {
                string roomId = pair.Key;
                Transform roomRoot = pair.Value;
                RoomRect room = TempLayoutV1.GetRoom(roomId);
                if (roomRoot == null || room == null) continue;

                if (!TempLayoutV1.Doors.Any(d => d.RoomA == roomId || d.RoomB == roomId)) continue;

                // 실제 문 폭에 여유를 더하고 방 안쪽·벽·통로 쪽까지 덮어, 입구를 가리는 가구·소품을 통째로 치운다.
                var clearZones = DoorwayClearZones(room);
                if (clearZones.Count == 0) continue;

                var colliderRoot = roomRoot.Find("Colliders");
                var shellRoot = roomRoot.Find("Shell");
                var visualSections = new[] {
                    roomRoot.Find("Furniture"),
                    roomRoot.Find("Decor"),
                    roomRoot.Find("Props")
                }.Where(t => t != null).ToArray();

                Transform VisualObjectRoot(Transform item)
                {
                    if (item == null) return null;

                    // 그룹(Furniture/Decor/Props)이 있는 프리팹은 해당 그룹 바로 아래의 가구 단위로 찾는다.
                    foreach (var section in visualSections)
                    {
                        if (item != section && !item.IsChildOf(section)) continue;
                        Transform top = item;
                        while (top.parent != null && top.parent != section)
                            top = top.parent;
                        return top.parent == section ? top : item;
                    }

                    // 일부 방 프리팹은 가구가 그룹 없이 roomRoot 바로 아래에 저장되어 있다.
                    // 이 구조도 문 앞 영역과 겹치면 실제 가구 오브젝트 전체를 숨긴다.
                    Transform rootItem = item;
                    while (rootItem.parent != null && rootItem.parent != roomRoot)
                        rootItem = rootItem.parent;
                    if (rootItem.parent != roomRoot || IsStructuralRoomGroup(rootItem.name))
                        return null;
                    return rootItem;
                }

                // 벽 장식은 SnapWallDecorToWalls가 벽에 붙이고 문을 피해 두었으므로 통행을 막지 않는다.
                var renderers = roomRoot.GetComponentsInChildren<Renderer>(true)
                    .Where(r => r != null
                        && (colliderRoot == null || (r.transform != colliderRoot && !r.transform.IsChildOf(colliderRoot)))
                        && (shellRoot == null || (r.transform != shellRoot && !r.transform.IsChildOf(shellRoot)))
                        && !AncestorIsWallDecor(r.transform, roomRoot))
                    .ToArray();
                var toHide = new HashSet<GameObject>();

                foreach (var renderer in renderers)
                {
                    if (!renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                    if (!clearZones.Any(zone => zone.Intersects(renderer.bounds))) continue;
                    var visualRoot = VisualObjectRoot(renderer.transform);
                    if (visualRoot != null)
                        toHide.Add(visualRoot.gameObject);
                }

                if (colliderRoot != null)
                {
                    foreach (var collider in colliderRoot.GetComponentsInChildren<Collider>(true))
                    {
                        if (collider == null) continue;

                        string colliderObjectName = collider.gameObject.name;
                        bool structuralCollider = colliderObjectName == "Floor"
                            || colliderObjectName == "Ceiling"
                            || colliderObjectName.StartsWith("Wall_", StringComparison.Ordinal);
                        if (structuralCollider) continue;
                        if (!clearZones.Any(zone => zone.Intersects(collider.bounds))) continue;

                        // Collider 설정값은 수정하지 않는다. 입구를 가로막는 충돌체 오브젝트만 비활성화한다.
                        Bounds proxyBounds = collider.bounds;
                        collider.gameObject.SetActive(false);

                        // 충돌 박스가 보이는 모델보다 조금 더 커도 실제 모델도 함께 제거한다.
                        Renderer nearest = null;
                        float nearestDistance = float.PositiveInfinity;
                        foreach (var candidate in renderers)
                        {
                            if (candidate == null) continue;
                            Vector3 closest = candidate.bounds.ClosestPoint(proxyBounds.center);
                            float distance = (closest - proxyBounds.center).sqrMagnitude;
                            if (distance < nearestDistance)
                            {
                                nearestDistance = distance;
                                nearest = candidate;
                            }
                        }

                        if (nearest != null && nearestDistance <= 1.0f)
                        {
                            var visualRoot = VisualObjectRoot(nearest.transform);
                            if (visualRoot != null)
                                toHide.Add(visualRoot.gameObject);
                        }
                    }
                }

                // 치운 가구 위에 따로 저장된 소품(책·꽃병 등)이 공중에 뜨지 않게 함께 치운다.
                var hiddenBounds = toHide
                    .Select(go => TryGetVisualBounds(go.transform, out var hb) ? hb : (Bounds?)null)
                    .Where(hb => hb.HasValue && hb.Value.max.y >= 0.25f) // 깔개처럼 낮은 것 위의 가구는 치우지 않는다
                    .Select(hb => hb.Value).ToList();
                if (hiddenBounds.Count > 0)
                {
                    var restingCandidates = renderers
                        .Where(r => r.enabled && r.gameObject.activeInHierarchy)
                        .Select(r => VisualObjectRoot(r.transform))
                        .Where(root => root != null && !toHide.Contains(root.gameObject))
                        .Distinct().ToList();
                    foreach (var candidate in restingCandidates)
                    {
                        if (!TryGetVisualBounds(candidate, out var cb)) continue;
                        bool resting = hiddenBounds.Any(hb =>
                            cb.min.y >= hb.max.y - 0.08f && cb.min.y <= hb.max.y + 0.08f
                            && cb.center.x >= hb.min.x && cb.center.x <= hb.max.x
                            && cb.center.z >= hb.min.z && cb.center.z <= hb.max.z);
                        if (resting) toHide.Add(candidate.gameObject);
                    }
                }

                foreach (var item in toHide)
                    if (item != null) item.SetActive(false);
            }
        }

        /// <summary>
        /// 방 프리팹 안의 촛대 중 촛불이 없는 것에만 SM_candle_13을 올린다.
        /// 현관 홀처럼 촛불이 가까이 배치된 촛대는 중복 생성하지 않는다.
        /// </summary>
        private void PlaceCandlesOnStands(Transform roomPrefab)
        {
            if (roomPrefab == null) return;
#if UNITY_EDITOR
            if (CandleOnStandPrefab == null)
                CandleOnStandPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/00_Art/09_export/Candles_Pack/Prefabs/SM_candle_13.prefab");
#endif
            if (CandleOnStandPrefab == null) return;

            var all = roomPrefab.GetComponentsInChildren<Transform>(true);
            // 'CandlestickLight_*' 같은 촛대 불빛(조명만 단 빈 오브젝트)은 촛대가 아니다. 거기에 촛불을 올리면
            // 받침 없이 공중에 촛불이 떠 보였다(사용자 지정 2026-12-07). 실제 촛대 모델(메시가 있는 것)만 고른다.
            var stands = all.Where(t => t != null
                && t.name.StartsWith("Candlestick", StringComparison.OrdinalIgnoreCase)
                && t.GetComponent<Light>() == null
                && t.GetComponentInChildren<MeshFilter>(true) != null).ToList();
            var existingCandles = all.Where(t => t != null
                && (t.name.StartsWith("SM_candle", StringComparison.OrdinalIgnoreCase)
                    || t.name.StartsWith("Candle_", StringComparison.OrdinalIgnoreCase))).ToList();

            foreach (var stand in stands)
            {
                // 기존 촛불은 촛대의 자식이 아닐 수도 있으므로 월드 거리도 확인한다.
                float duplicateRadius = Mathf.Max(0.12f, stand.lossyScale.magnitude * 0.08f);
                bool alreadyHasCandle = existingCandles.Any(c =>
                    (c.position - stand.position).sqrMagnitude <= duplicateRadius * duplicateRadius);
                if (alreadyHasCandle) continue;

                var candle = Instantiate(CandleOnStandPrefab, stand, false);
                candle.name = "SM_candle_13_OnCandlestick";
                // Room_Hall의 기존 쌍(촛대 scale 0.6, 촛불 scale 0.26/0.331)과 같은 비율.
                candle.transform.localPosition = new Vector3(0f, 0.0367f, 0.0317f);
                candle.transform.localRotation = Quaternion.identity;
                candle.transform.localScale = new Vector3(0.4336f, 0.5511f, 0.4336f);
                // 촛불 프리팹의 콜라이더 설정은 그대로 유지한다.
            }
        }

        /// <summary>벽에 거는 장식(액자·벽 촛대). 벽에 붙여 옮기고, 문 앞 가구 정리 대상에서는 뺀다.</summary>
        private static bool IsWallDecor(string name) =>
            name.StartsWith("FramePainting", StringComparison.OrdinalIgnoreCase)
            || name.IndexOf("wall_candlestick", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>방 프리팹 안의 벽 장식 묶음(가장 바깥 오브젝트만). 구조(Shell·Colliders) 아래는 제외한다.</summary>
        private static List<Transform> WallDecorRoots(Transform roomPrefab)
        {
            var shell = roomPrefab.Find("Shell");
            var colliders = roomPrefab.Find("Colliders");
            return roomPrefab.GetComponentsInChildren<Transform>(true)
                .Where(t => t != roomPrefab && IsWallDecor(t.name)
                    && (shell == null || !t.IsChildOf(shell))
                    && (colliders == null || !t.IsChildOf(colliders))
                    && (t.parent == null || !AncestorIsWallDecor(t.parent, roomPrefab)))
                .ToList();
        }

        private static bool AncestorIsWallDecor(Transform t, Transform stop)
        {
            for (; t != null && t != stop; t = t.parent)
                if (IsWallDecor(t.name)) return true;
            return false;
        }

        /// <summary>보이는 모델 경계. LOD가 있으면 가장 자세한 LOD만 쓴다(LOD 메시마다 원점이 달라 합치면 경계가 틀어진다).</summary>
        private static bool TryGetVisualBounds(Transform item, out Bounds bounds)
        {
            bounds = default;
            var lod = item.GetComponentInChildren<LODGroup>(true);
            IEnumerable<Renderer> renderers = lod != null && lod.lodCount > 0
                ? lod.GetLODs()[0].renderers.Where(r => r != null)
                : item.GetComponentsInChildren<Renderer>(true);
            bool found = false;
            foreach (var r in renderers)
            {
                if (r is ParticleSystemRenderer || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (!found) { bounds = r.bounds; found = true; }
                else bounds.Encapsulate(r.bounds);
            }
            return found;
        }

        /// <summary>
        /// 방 프리팹의 액자·벽 촛대를 지금 방 사각형의 가장 가까운 벽 안쪽 면에 딱 붙이고, 정해진 높이로 올린다.
        /// 프리팹은 원래 더 큰 방 기준으로 저장돼 있어 그대로 두면 벽에서 떠 있거나 벽 속에 묻히고, 높이도 너무 낮았다.
        /// 문 개구부와 겹치면 벽을 따라 옆으로 비켜 두고, 놓을 자리가 없으면 숨긴다.
        /// </summary>
        private void SnapWallDecorToWalls(Transform roomPrefab, RoomRect room)
        {
            if (roomPrefab == null || room == null) return;
            foreach (var item in WallDecorRoots(roomPrefab))
                SnapWallDecorItem(item, room);
        }

        /// <summary>
        /// 장식 하나(액자·벽 촛대)를 방 사각형의 가장 가까운 벽 안쪽 면에 붙이고 정해진 높이로 올린다.
        /// 방 프리팹 장식뿐 아니라 복도처럼 코드로 놓는 소품에도 쓴다. 놓을 자리가 없으면 숨긴다.
        /// </summary>
        private void SnapWallDecorItem(Transform item, RoomRect room)
        {
            float t = TempLayoutV1.WallThickness;
            const float flushGap = 0.005f;
            const float edgeMargin = 0.15f;
            const float doorMargin = 0.25f;

            {
                if (!TryGetVisualBounds(item, out var b)) return;

                // 어느 벽에 걸린 장식인지: 방 크기에 대한 상대 위치가 더 바깥쪽인 축의 벽.
                float lx = b.center.x - room.CenterX, lz = b.center.z - room.CenterZ;
                bool onXWall = Mathf.Abs(lx) / Mathf.Max(0.01f, room.Width * 0.5f) >= Mathf.Abs(lz) / Mathf.Max(0.01f, room.Depth * 0.5f);
                float sign = onXWall ? Mathf.Sign(lx) : Mathf.Sign(lz);
                if (sign == 0f) sign = 1f;

                var delta = Vector3.zero;
                // 뒷면을 벽 안쪽 면에 붙인다.
                if (onXWall)
                    delta.x = sign > 0 ? (room.MaxX - flushGap) - b.max.x : (room.MinX + flushGap) - b.min.x;
                else
                    delta.z = sign > 0 ? (room.MaxZ - flushGap) - b.max.z : (room.MinZ + flushGap) - b.min.z;

                float targetY = item.name.StartsWith("FramePainting", StringComparison.OrdinalIgnoreCase) ? WallFrameHeight : WallSconceHeight;
                delta.y = targetY - b.center.y;

                // 벽을 따라가는 방향: 방 모서리 안쪽에 들어오게 하고 문 개구부는 피한다.
                float halfAlong = (onXWall ? b.size.z : b.size.x) * 0.5f;
                float along = onXWall ? b.center.z : b.center.x;
                float wallMin = (onXWall ? room.MinZ : room.MinX) + halfAlong + edgeMargin;
                float wallMax = (onXWall ? room.MaxZ : room.MaxX) - halfAlong - edgeMargin;
                if (wallMin > wallMax) { item.gameObject.SetActive(false); return; }
                along = Mathf.Clamp(along, wallMin, wallMax);

                float wallLine = onXWall
                    ? (sign > 0 ? room.MaxX + t * 0.5f : room.MinX - t * 0.5f)
                    : (sign > 0 ? room.MaxZ + t * 0.5f : room.MinZ - t * 0.5f);
                var blocked = new List<(float from, float to)>();
                foreach (var door in TempLayoutV1.Doors)
                    foreach (var (ox, oz) in new[] { (door.AX, door.AZ), (door.BX, door.BZ) })
                    {
                        bool onLine = onXWall ? Mathf.Abs(ox - wallLine) <= t * 0.5f + 0.01f : Mathf.Abs(oz - wallLine) <= t * 0.5f + 0.01f;
                        if (!onLine) continue;
                        float o = onXWall ? oz : ox;
                        blocked.Add((o - door.Width * 0.5f - doorMargin - halfAlong, o + door.Width * 0.5f + doorMargin + halfAlong));
                    }

                bool placed = true;
                for (int guard = 0; guard < 4 && placed; guard++)
                {
                    int hit = blocked.FindIndex(s => along > s.from && along < s.to);
                    if (hit < 0) break;
                    float left = blocked[hit].from, right = blocked[hit].to;
                    bool leftOk = left >= wallMin, rightOk = right <= wallMax;
                    if (!leftOk && !rightOk) placed = false;
                    else along = leftOk && (!rightOk || along - left <= right - along) ? left : right;
                }
                if (!placed || blocked.Any(s => along > s.from + 0.001f && along < s.to - 0.001f))
                {
                    item.gameObject.SetActive(false);
                    return;
                }

                if (onXWall) delta.z = along - b.center.z;
                else delta.x = along - b.center.x;
                item.position += delta;
            }
        }

        /// <summary>
        /// 방 프리팹 바닥 메쉬를 현재 방 사각형에 맞춘다.
        /// 벽은 RoomRect 기준으로 생성되므로, 예전 크기의 바닥 메쉬를 그대로 두면 벽과 바닥 사이에 틈이 생긴다.
        /// 기존 재질과 텍스처 밀도는 유지하고 메쉬의 X/Z 크기만 맞춘다.
        /// </summary>
        private void FitRoomFloorToLayout(Transform floor, RoomRect room)
        {
            if (floor == null || room == null) return;

            var meshFilter = floor.GetComponent<MeshFilter>();
            var renderer = floor.GetComponent<Renderer>();
            if (meshFilter == null || meshFilter.sharedMesh == null || renderer == null)
            {
                Debug.LogWarning($"[BoardView] {room.RoomId}: 바닥 메쉬 또는 렌더러를 찾지 못했습니다.");
                return;
            }

            Vector3 currentSize = MeshSize(floor);
            float targetWidth = room.Width + TempLayoutV1.WallThickness;
            float targetDepth = room.Depth + TempLayoutV1.WallThickness;
            if (currentSize.x <= 0.0001f || currentSize.z <= 0.0001f)
            {
                Debug.LogWarning($"[BoardView] {room.RoomId}: 바닥 메쉬 크기가 0에 가깝습니다. ({currentSize.x:F3}, {currentSize.z:F3})");
                return;
            }

            float scaleX = targetWidth / currentSize.x;
            float scaleZ = targetDepth / currentSize.z;
            var localScale = floor.localScale;
            localScale.x *= scaleX;
            localScale.z *= scaleZ;
            floor.localScale = localScale;

            // 방 크기가 프리팹 바닥과 같으면(사용자 지정 2026-12-04) 재질을 그대로 두어 프리팹과 똑같은 무늬가 나온다.
            // 크기가 달라질 때만 런타임 머티리얼을 복제해 프리팹의 무늬 밀도를 유지한다.
            bool resized = Mathf.Abs(scaleX - 1f) > 0.005f || Mathf.Abs(scaleZ - 1f) > 0.005f;
            if (resized && renderer.sharedMaterial != null)
            {
                var fittedMaterial = new Material(renderer.sharedMaterial);
                Vector2 textureScale = fittedMaterial.mainTextureScale;
                fittedMaterial.mainTextureScale = new Vector2(textureScale.x * scaleX, textureScale.y * scaleZ);
                renderer.sharedMaterial = fittedMaterial;
            }
        }

        /// <summary>메시 크기 × 크기 배율(꺼진 오브젝트·프리팹 원본에서도 쓸 수 있게 렌더러 경계 대신).</summary>
        private static Vector3 MeshSize(Transform t)
        {
            var mf = t.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return Vector3.zero;
            return Vector3.Scale(mf.sharedMesh.bounds.size, t.lossyScale);
        }

        /// <summary>방마다 네 변의 벽을 모아 같은 선 위의 벽은 합치고(공유 벽 1회 생성), 문 폭만큼 비운다.</summary>
        private void BuildWalls(Transform parent)
        {
            float t = TempLayoutV1.WallThickness;
            // key: (세로벽이면 'X', 가로벽이면 'Z') + 좌표 + 벽지를 가져올 방(통로는 중앙 복도)
            var lines = new Dictionary<(char axis, float coord), List<(float from, float to, string owner)>>();
            void Add(char axis, float coord, float from, float to, string owner)
            {
                var key = (axis, Mathf.Round(coord * 100f) / 100f);
                if (!lines.TryGetValue(key, out var list)) lines[key] = list = new List<(float, float, string)>();
                list.Add((from, to, owner));
            }

            foreach (var r in TempLayoutV1.Rooms)
            {
                // 벽 끝은 방 모서리에서 정확히 멈춘다. 이웃한 수직 벽 안으로 길이를 연장하면
                // 큐브 벽이 겹쳐 같은 깊이의 텍스처가 번쩍거리므로, 각 변을 방 경계까지만 만든다.
                Add('Z', r.MaxZ + t * 0.5f, r.MinX, r.MaxX, r.RoomId);
                Add('Z', r.MinZ - t * 0.5f, r.MinX, r.MaxX, r.RoomId);
                Add('X', r.MaxX + t * 0.5f, r.MinZ, r.MaxZ, r.RoomId);
                Add('X', r.MinX - t * 0.5f, r.MinZ, r.MaxZ, r.RoomId);
            }
            // 통로(무작위 배치): 긴 두 변에만 벽, 양 끝은 두 방 벽의 개구부로 열린다.
            // 통로 벽은 방 벽 바깥면에서 딱 끝낸다(방 벽 두께 안으로 들어가면 두 벽이 겹쳐 무늬가 깨져 보인다).
            foreach (var p in TempLayoutV1.Passages)
            {
                string corridor = HouseLayoutFactory.CorridorStairs;
                if (p.Width > p.Depth)
                {
                    Add('Z', p.MaxZ + t * 0.5f, p.MinX, p.MaxX, corridor);
                    Add('Z', p.MinZ - t * 0.5f, p.MinX, p.MaxX, corridor);
                }
                else
                {
                    Add('X', p.MaxX + t * 0.5f, p.MinZ, p.MaxZ, corridor);
                    Add('X', p.MinX - t * 0.5f, p.MinZ, p.MaxZ, corridor);
                }
            }

            // 개구부: 문마다 A·B 두 끝(고정 배치는 두 끝이 같은 자리라 하나로 합쳐진다).
            var openings = TempLayoutV1.Doors
                .SelectMany(d => new[] { (x: d.AX, z: d.AZ, w: d.Width, id: d.DoorId), (x: d.BX, z: d.BZ, w: d.Width, id: d.DoorId) })
                .GroupBy(o => (Mathf.Round(o.x * 100f), Mathf.Round(o.z * 100f))).Select(g => g.First()).ToList();

            var wallMat = MakeMaterial(new Color(0.78f, 0.74f, 0.66f));
            var wallsRoot = new GameObject("Walls").transform;
            wallsRoot.SetParent(parent, false);

            foreach (var pair in lines)
            {
                var (axis, coord) = pair.Key;
                string owner = pair.Value[0].owner;
                var merged = Merge(pair.Value.Select(s => (from: s.from, to: s.to)).ToList());
                foreach (var o in openings)
                {
                    bool onLine = axis == 'X' ? Mathf.Abs(o.x - coord) <= t * 0.5f + 0.01f
                                              : Mathf.Abs(o.z - coord) <= t * 0.5f + 0.01f;
                    if (!onLine) continue;
                    float along = axis == 'X' ? o.z : o.x;
                    merged = Subtract(merged, along - o.w * 0.5f, along + o.w * 0.5f);
                }

                // 방 프리팹 벽의 재질(아래 징두리판 1 : 위 벽지 2)을 판의 낮은 벽에 입힌다. 프리팹이 없으면 단색.
                var (wainscot, wallpaper) = WallMaterials(owner);
                float lower = WallVisualHeight / 3f;
                const float floorOverlap = 0.002f;
                foreach (var (from, to) in merged)
                {
                    if (to - from < 0.01f) continue;
                    float mid = (from + to) * 0.5f, len = to - from;
                    if (wainscot == null || wallpaper == null)
                    {
                        WallPiece(wallsRoot, $"Wall_{axis}{coord:0.00}", axis, coord, mid, len, -floorOverlap, WallVisualHeight + floorOverlap, wallMat, 1f);
                        continue;
                    }
                    // 벽 하단은 바닥 안으로 2 mm 넣어 빛샘을 방지한다.
                    WallPiece(wallsRoot, $"Wall_{axis}{coord:0.00}_Wainscot", axis, coord, mid, len, -floorOverlap, lower + floorOverlap, wainscot, len / lower);
                    WallPiece(wallsRoot, $"Wall_{axis}{coord:0.00}_Wallpaper", axis, coord, mid, len, lower, WallVisualHeight - lower, wallpaper, len / lower);
                }
            }

            // 문턱 표시(갈색 판)는 사용자 지정 2026-12-01로 없앴다. 개구부는 벽을 비운 것만으로 표시한다.
        }

        /// <summary>
        /// 사용자 지정 2026-12-04: 게임보드 집 전체를 은은하게 비추는 실내 조명. 위에서 거의 수직으로 내려와 벽 그림자가 방을 가리지 않게 한다.
        /// 책상(DeskOnly 레이어)은 비추지 않아 메인화면 조명에는 영향이 없다.
        /// </summary>
        private void BuildIndoorLight(Transform parent)
        {
            var go = new GameObject("BoardIndoorLight");
            go.transform.SetParent(parent, false);
            go.transform.rotation = Quaternion.Euler(72f, 30f, 0f);
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = IndoorLightColor;
            light.intensity = IndoorLightIntensity;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.45f;
            int deskLayer = LayerMask.NameToLayer("DeskOnly");
            light.cullingMask = deskLayer >= 0 ? ~(1 << deskLayer) : ~0;
        }

        private void WallPiece(Transform root, string name, char axis, float coord, float mid, float len, float bottom, float height, Material mat, float tilesX)
        {
            float t = TempLayoutV1.WallThickness;
            var wall = VisualOnlyMeshFactory.Create(PrimitiveType.Cube);
            wall.name = name;
            wall.transform.SetParent(root, false);
            float y = bottom + height * 0.5f;
            wall.transform.position = axis == 'X' ? new Vector3(coord, y, mid) : new Vector3(mid, y, coord);
            wall.transform.localScale = axis == 'X' ? new Vector3(t, height, len) : new Vector3(len, height, t);
            // 벽은 렌더링용 메쉬만 사용한다. 이동 판정은 Renderer.bounds로 계산하며 콜라이더를 추가하지 않는다.
            var r = wall.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            if (!Mathf.Approximately(tilesX, 1f))
            {
                var block = new MaterialPropertyBlock();
                var st = new Vector4(tilesX, 1f, 0f, 0f);
                block.SetVector("_BaseMap_ST", st);
                block.SetVector("_MainTex_ST", st);
                r.SetPropertyBlock(block);
            }
        }

        private readonly Dictionary<string, (Material, Material)> _wallMats = new Dictionary<string, (Material, Material)>();

        /// <summary>방 프리팹 Shell/Wall_*의 징두리판·벽지 재질. 중앙 복도는 응접실 프리팹 재질을 쓴다.</summary>
        private (Material wainscot, Material wallpaper) WallMaterials(string roomId)
        {
            if (_wallMats.TryGetValue(roomId, out var cached)) return cached;
            var entry = RoomPrefabs.Find(r => r != null && r.RoomId == roomId && r.Prefab != null
                                              && r.RoomId != HouseLayoutFactory.EntranceHall)
                        ?? FindRoomPrefabForVisuals(HouseLayoutFactory.Reception);
            Material wainscot = null, wallpaper = null;
            var shell = entry?.Prefab.transform.Find("Shell");
            if (shell != null)
                foreach (var r in shell.GetComponentsInChildren<Renderer>(true))
                {
                    if (wainscot == null && r.name == "Wainscot") wainscot = r.sharedMaterial;
                    if (wallpaper == null && r.name == "Wallpaper") wallpaper = r.sharedMaterial;
                }
            return _wallMats[roomId] = (wainscot, wallpaper);
        }

        private static List<(float, float)> Merge(List<(float from, float to)> spans)
        {
            var sorted = spans.OrderBy(s => s.from).ToList();
            var result = new List<(float, float)>();
            foreach (var s in sorted)
            {
                if (result.Count > 0 && s.from <= result[result.Count - 1].Item2 + 0.001f)
                    result[result.Count - 1] = (result[result.Count - 1].Item1, Mathf.Max(result[result.Count - 1].Item2, s.to));
                else
                    result.Add((s.from, s.to));
            }
            return result;
        }

        private static List<(float, float)> Subtract(List<(float, float)> spans, float cutFrom, float cutTo)
        {
            var result = new List<(float, float)>();
            foreach (var (from, to) in spans)
            {
                if (cutTo <= from || cutFrom >= to) { result.Add((from, to)); continue; }
                if (cutFrom > from) result.Add((from, cutFrom));
                if (cutTo < to) result.Add((cutTo, to));
            }
            return result;
        }

        private void PlaceProp(Transform parent, PropPlacement p)
        {
            if (p.Prefab == null || TempLayoutV1.GetRoom(p.RoomId) == null) return;

            // 씬에 이전 좌표가 저장돼 있어도, 문 중앙에 놓인 복도 소품은 런타임 배치 전에 제외한다.
            // 씬 빌더를 다시 실행해야만 입구가 비워지는 문제를 막는다.
            if (IsPropPlacementBlockingDoorway(p))
                return;

            var go = Instantiate(p.Prefab, parent);
            go.name = $"PROP_{p.RoomId}_{p.Prefab.name}";
            go.transform.position = RoomCenter(p.RoomId) + p.LocalPosition;
            go.transform.rotation = Quaternion.Euler(0, p.RotationY, 0);
            go.transform.localScale = Vector3.one * p.Scale;
            // 배치한 프리팹의 콜라이더 설정값은 수정하지 않는다.

            // 복도 소품 중 액자·벽 촛대는 저장된 좌표가 예전 방 크기 기준이라 바닥이나 방 한가운데 서 있었다.
            // 방 프리팹 장식과 같은 규칙으로 가장 가까운 벽에 걸어 둔다(사용자 지정 2026-12-07: 공중·바닥에 뜬 장식).
            if (IsWallDecor(p.Prefab.name))
                SnapWallDecorItem(go.transform, TempLayoutV1.GetRoom(p.RoomId));
        }

        /// <summary>문 개구부 중앙과 안쪽 통행 구역에 겹치는 코드 배치 소품은 생성하지 않는다.</summary>
        private static bool IsPropPlacementBlockingDoorway(PropPlacement prop)
        {
            if (prop == null || prop.Prefab == null) return false;
            var room = TempLayoutV1.GetRoom(prop.RoomId);
            if (room == null) return false;

            Vector3 worldPosition = RoomCenter(prop.RoomId) + prop.LocalPosition;
            const float depthClearance = 1.35f;
            const float sideMargin = 0.2f;

            foreach (var door in TempLayoutV1.Doors)
            {
                Vector3 opening;
                if (door.RoomA == prop.RoomId)
                    opening = new Vector3(door.AX, 0f, door.AZ);
                else if (door.RoomB == prop.RoomId)
                    opening = new Vector3(door.BX, 0f, door.BZ);
                else
                    continue;

                Vector3 inward = new Vector3(room.CenterX - opening.x, 0f, room.CenterZ - opening.z);
                if (inward.sqrMagnitude < 0.0001f) continue;
                inward.Normalize();

                Vector3 offset = worldPosition - opening;
                float depth = Vector3.Dot(offset, inward);
                if (depth < -0.15f || depth > depthClearance) continue;

                Vector3 lateralAxis = new Vector3(-inward.z, 0f, inward.x);
                float lateral = Mathf.Abs(Vector3.Dot(offset, lateralAxis));
                if (lateral > door.Width * 0.5f + sideMargin) continue;

                // 문 높이 아래에 놓인 소품은 문턱과 통행 공간을 막는 것으로 본다.
                if (prop.LocalPosition.y <= TempLayoutV1.DoorHeight + 0.2f)
                    return true;
            }

            return false;
        }

        // ───────────────────────── 인물 말 ─────────────────────────

        /// <summary>게임 상태와 말을 맞춘다. animate가 참이면 문을 거쳐 걸어가고, 아니면 바로 놓는다.</summary>
        public void SyncPieces(GameSession s, bool animate)
        {
            if (!_built) Build();
            EnsureLayoutFor(s);
            var wanted = new Dictionary<string, (string room, string body, string label, float speed, bool lying, string face)>();

            if (s.CurrentContract != null)
            {
                if (s.PlayerRoom != null)
                    wanted[s.PlayerId] = (s.PlayerRoom, "player", "나", TempLayoutV1.PlayerMoveAnimationSpeed, false, null);

                var bodies = BodyKeys(s, s.Npcs.GetByContract(s.CurrentContract.ContractId).Where(n => s.Occupancy.HasPosition(n.NpcId)).ToList());
                foreach (var npc in s.Npcs.GetByContract(s.CurrentContract.ContractId))
                {
                    if (!s.Occupancy.HasPosition(npc.NpcId)) continue;
                    // 시신은 전용 모델(VictimPrefab)로 보인다. 모델이 없을 때만 서 있던 몸체를 눕혀 대신한다.
                    bool corpseModel = !npc.IsAlive && VictimPrefab != null;
                    wanted[npc.NpcId] = (s.Occupancy.GetRoom(npc.NpcId), corpseModel ? "victim" : bodies[npc.NpcId],
                        $"{PlaytestTexts.TempName(s, npc.NpcId)}\n{PlaytestTexts.PublicRole(s, npc)}", TempLayoutV1.NpcMoveAnimationSpeed,
                        !npc.IsAlive && !corpseModel, corpseModel ? null : PlaytestTexts.FaceObject(npc.Personality));
                }

                foreach (var police in PoliceRoster.AllPoliceIds)
                {
                    if (!s.Occupancy.HasPosition(police)) continue;
                    wanted[police] = (s.Occupancy.GetRoom(police), "police", PlaytestTexts.PoliceName(police),
                        TempLayoutV1.NpcMoveAnimationSpeed, !s.PoliceLife.IsAlive(police), PlaytestTexts.PoliceFaceObject(police));
                }
            }

            foreach (var id in _pieces.Keys.Where(k => !wanted.ContainsKey(k)).ToList())
            {
                Destroy(_pieces[id].gameObject);
                _pieces.Remove(id);
            }

            var byRoom = wanted.GroupBy(w => w.Value.room).ToDictionary(g => g.Key, g => g.Select(x => x.Key).OrderBy(x => x).ToList());
            foreach (var pair in wanted)
            {
                var (room, body, label, speed, lying, face) = pair.Value;
                bool createdAtOrigin = false;
                if (!_pieces.TryGetValue(pair.Key, out var piece) || piece.BodyKey != body)
                {
                    Vector3? old = piece != null ? piece.transform.position : (Vector3?)null;
                    if (piece != null) Destroy(piece.gameObject);
                    piece = CreatePiece(pair.Key, body);
                    AttachFace(piece, face);
                    _pieces[pair.Key] = piece;
                    if (old.HasValue) piece.transform.position = old.Value;
                    else createdAtOrigin = true;
                }

                var movingCollider = piece.GetComponentInChildren<Collider>(true);
                Vector3 movingFromPosition = piece.transform.position;
                var target = SlotPosition(
                    room,
                    byRoom[room].IndexOf(pair.Key),
                    pair.Key,
                    movingCollider,
                    movingFromPosition);
                if (createdAtOrigin)
                    piece.Snap(target);

                piece.Label.text = label;
                piece.Speed = speed;
                piece.transform.GetChild(0).localRotation = lying ? Quaternion.Euler(0, 0, 90) : Quaternion.identity;

                // 플레이어 말은 WASD로 자유롭게 걷는다 — 그 방 안(문턱 포함)에 있거나 걷는 중이면 자리 배치로 옮기지 않는다.
                if (pair.Key == s.PlayerId && (piece.IsMoving || IsInsideRoom(piece.transform.position, room, 0.4f))) continue;
                // 인물 말은 플레이어가 어느 방에 있든 사건보드 전체에서 계속 보이게 한다.
                bool visible = true;
                bool wasVisible = piece.gameObject.activeSelf;
                string fromRoom = RoomAt(piece.transform.position);

                // 이미 가구·벽 안에 들어가 버린 NPC/경찰은 안전한 빈 자리로 즉시 빼낸다.
                if (pair.Key != s.PlayerId && !IsSafePiecePosition(piece.transform.position, piece))
                {
                    piece.Snap(target);
                    piece.gameObject.SetActive(visible);
                    continue;
                }
                if (visible && !wasVisible)
                {
                    // 시야에 새로 들어온 인물은 보이지 않던 동안의 이동을 걸어서 보여 주지 않고, 지금 자리에서 나타난다.
                    piece.Snap(target);
                    piece.gameObject.SetActive(true);
                }
                else if (!visible && wasVisible && animate && fromRoom != null && fromRoom != room)
                {
                    // 보고 있던 인물이 방을 나가면 문까지 걸어간 뒤 사라진다.
                    if (MovePieceAlongSafePath(piece, target))
                        piece.HideOnArrive = true;
                    else
                        piece.gameObject.SetActive(false);
                }
                else if (!visible)
                {
                    piece.Snap(target);
                    if (wasVisible && !piece.IsMoving) piece.gameObject.SetActive(false);
                }
                else if (!animate || fromRoom == null)
                    piece.Snap(target);
                else if ((piece.transform.position - target).sqrMagnitude > 0.01f)
                    MovePieceAlongSafePath(piece, target);
            }
        }

        // ───────────────────────── 자유 이동·상호작용(탐사 조작) ─────────────────────────

        /// <summary>플레이어를 뺀 인물 말의 걷기를 멈추거나 다시 걷게 한다.</summary>
        public void SetNpcPiecesPaused(GameSession s, bool paused)
        {
            foreach (var pair in _pieces)
                if (pair.Value != null && (s == null || pair.Key != s.PlayerId))
                    pair.Value.Paused = paused;
        }

        public Transform PlayerPiece(GameSession s) => s != null && _pieces.TryGetValue(s.PlayerId, out var p) ? p.transform : null;

        /// <summary>플레이어 이동·경로탐색은 현재 사건보드의 주택 충돌체만 사용한다.</summary>
        /// <summary>충돌체를 만들지 않고, 시각용 벽의 렌더 경계와 플레이어 영역이 겹치는 깊이를 계산한다.</summary>
        private bool IsGeneratedWallBlocking(Bounds currentPlayerBounds, Bounds candidatePlayerBounds)
        {
            var walls = _house != null ? _house.Find("Walls") : null;
            if (walls == null) return false;

            foreach (Transform wall in walls)
            {
                if (wall == null || !wall.gameObject.activeInHierarchy) continue;
                var renderer = wall.GetComponent<Renderer>();
                if (renderer == null || !renderer.enabled) continue;

                Bounds wallBounds = renderer.bounds;
                float candidateDepth = BoundsPenetrationDepth(wallBounds, candidatePlayerBounds);
                const float collisionTolerance = 0.002f; // 경계 계산의 2 mm 미만 오차는 충돌로 보지 않는다.
                if (candidateDepth <= collisionTolerance) continue;

                float currentDepth = BoundsPenetrationDepth(wallBounds, currentPlayerBounds);
                // 벽 경계의 미세한 겹침 오차와 벽을 따라가는 이동은 허용하고, 안쪽으로 더 파고드는 이동만 막는다.
                if (currentDepth <= collisionTolerance || candidateDepth > currentDepth + collisionTolerance)
                    return true;
            }

            return false;
        }

        private static float BoundsPenetrationDepth(Bounds a, Bounds b)
        {
            if (!a.Intersects(b)) return 0f;

            float overlapX = Mathf.Min(a.max.x, b.max.x) - Mathf.Max(a.min.x, b.min.x);
            float overlapY = Mathf.Min(a.max.y, b.max.y) - Mathf.Max(a.min.y, b.min.y);
            float overlapZ = Mathf.Min(a.max.z, b.max.z) - Mathf.Max(a.min.z, b.min.z);
            if (overlapX <= 0f || overlapY <= 0f || overlapZ <= 0f) return 0f;

            return Mathf.Min(overlapX, Mathf.Min(overlapY, overlapZ));
        }

        public float GeneratedWallPenetrationDepth(Vector3 feetPosition, float radius, float height)
        {
            var walls = _house != null ? _house.Find("Walls") : null;
            if (walls == null) return 0f;

            var playerBounds = new Bounds(
                feetPosition + Vector3.up * (height * 0.5f),
                new Vector3(radius * 2f, height, radius * 2f));
            float deepest = 0f;

            foreach (Transform wall in walls)
            {
                if (wall == null || !wall.gameObject.activeInHierarchy) continue;
                var renderer = wall.GetComponent<Renderer>();
                if (renderer == null || !renderer.enabled) continue;

                Bounds bounds = renderer.bounds;
                if (!bounds.Intersects(playerBounds)) continue;

                float depth = BoundsPenetrationDepth(bounds, playerBounds);
                deepest = Mathf.Max(deepest, depth);
            }

            return deepest;
        }

        public bool IsHouseCollision(Collider collider) =>
            collider != null && _house != null
            && (collider.transform == _house || collider.transform.IsChildOf(_house));

        /// <summary>
        /// 이동 가능 여부는 플레이어 프리팹에 실제로 설정된 Collider로 판단한다.
        /// OverlapBox는 후보를 모으는 용도이며, 최종 충돌 판정은 ComputePenetration 결과로 결정한다.
        /// </summary>
        public bool IsPositionBlockedByHouse(Collider movingCollider, Vector3 fromPosition, Vector3 candidatePosition)
        {
            if (_house == null || movingCollider == null || !movingCollider.enabled)
                return true;

            Vector3 delta = candidatePosition - fromPosition;
            Bounds currentBounds = movingCollider.bounds;
            Bounds candidateBounds = new Bounds(currentBounds.center + delta, currentBounds.size);
            Vector3 candidateColliderPosition = movingCollider.transform.position + delta;

            var candidates = Physics.OverlapBox(
                candidateBounds.center,
                candidateBounds.extents + Vector3.one * 0.001f,
                Quaternion.identity,
                ~0,
                QueryTriggerInteraction.Ignore);

            foreach (var obstacle in candidates)
            {
                if (obstacle == null || !IsHouseCollision(obstacle))
                    continue;

                string obstacleName = obstacle.gameObject.name;
                if (obstacleName == "Floor" || obstacleName == "Ceiling"
                    || obstacle.GetComponent<RoomFloorMarker>() != null
                    || obstacle.GetComponentInParent<PieceView>() != null
                    || obstacle.GetComponentInParent<DeskObjectMarker>() != null)
                    continue;

                bool candidateOverlaps = Physics.ComputePenetration(
                    movingCollider,
                    candidateColliderPosition,
                    movingCollider.transform.rotation,
                    obstacle,
                    obstacle.transform.position,
                    obstacle.transform.rotation,
                    out _,
                    out float candidateDepth);

                const float collisionTolerance = 0.002f; // 경계 계산의 2 mm 미만 오차는 충돌로 보지 않는다.
                if (!candidateOverlaps || candidateDepth <= collisionTolerance)
                    continue;

                bool currentlyOverlaps = Physics.ComputePenetration(
                    movingCollider,
                    movingCollider.transform.position,
                    movingCollider.transform.rotation,
                    obstacle,
                    obstacle.transform.position,
                    obstacle.transform.rotation,
                    out _,
                    out float currentDepth);

                // 시작 위치에서 이미 겹친 가구 옆으로는 빠져나오거나 나란히 이동할 수 있다.
                // 새 충돌 또는 겹침 깊이가 2 mm 이상 커지는 이동만 막는다.
                if (!currentlyOverlaps || candidateDepth > currentDepth + collisionTolerance)
                    return true;
            }

            return IsGeneratedWallBlocking(currentBounds, candidateBounds);
        }

        /// <summary>바닥 클릭 지점으로 플레이어를 걷게 한다. 다른 방이면 문을 거쳐 간다(방 이동 판정은 호출자가 먼저 한다).</summary>
        public void WalkPlayerTo(GameSession s, Vector3 point, string fromRoom)
        {
            if (!_pieces.TryGetValue(s.PlayerId, out var piece)) return;
            string toRoom = RoomAt(point) ?? s.PlayerRoom;
            point.y = 0;
            var r = TempLayoutV1.GetRoom(toRoom);
            if (r != null)
                point = new Vector3(Mathf.Clamp(point.x, r.MinX + 0.35f, r.MaxX - 0.35f), 0, Mathf.Clamp(point.z, r.MinZ + 0.35f, r.MaxZ - 0.35f));
            if (!IsSafePiecePosition(point)) point = SlotPosition(toRoom, 0, s.PlayerId);
            if (!MovePieceAlongSafePath(piece, point))
            {
                // 우회 경로가 없으면 목표 지점으로 관통 이동하지 말고, 현재 방의 안전한 자리를 시도한다.
                var fallback = SlotPosition(s.PlayerRoom ?? toRoom, 0, s.PlayerId);
                if (IsSafePiecePosition(fallback))
                    MovePieceAlongSafePath(piece, fallback);
            }
        }

        public static string RoomAtPoint(Vector3 p) => RoomAt(p);

        private readonly Dictionary<string, Transform> _objectMarkers = new Dictionary<string, Transform>();
        private string _objectsContractId;

        /// <summary>
        /// 이 의뢰의 조사 오브젝트를 방 안에 표시한다(임시 도형+이름, TEST_TEMP). 방 벽을 따라 고정 순서로 늘어놓으며
        /// 플레이어가 상호작용 거리(1.5 m) 안으로 다가가 E로 조사한다.
        /// </summary>
        public void SyncObjects(GameSession s)
        {
            string cid = s.CurrentContract?.ContractId;
            if (cid != _objectsContractId)
            {
                foreach (var t in _objectMarkers.Values) if (t != null) Destroy(t.gameObject);
                _objectMarkers.Clear();
                _objectsContractId = cid;
                if (cid != null)
                {
                    foreach (var group in s.GetInvestigationObjects().GroupBy(o => o.RoomId))
                    {
                        var list = group.ToList();
                        for (int i = 0; i < list.Count; i++)
                            _objectMarkers[list[i].ObjectId] = MakeObjectMarker(list[i].ObjectId, list[i].Name, ResolveObjectMarkerPosition(group.Key, list[i].Name, i, list.Count));
                    }
                }
            }
            if (cid == null) return;
            // 조사한 오브젝트의 그림은 흐리고 어둡게.
            foreach (var pair in _objectMarkers)
            {
                bool done = s.InvestigatedObjectIds.Contains(pair.Key);
                foreach (var sr in pair.Value.GetComponentsInChildren<SpriteRenderer>())
                    sr.color = done ? new Color(0.55f, 0.55f, 0.55f, 0.6f) : Color.white;
            }
        }

        /// <summary>오브젝트 이름이 들어 있는 그림 중 이름이 가장 짧은 것(「사진」→「사진 액자」, 「찻잔」→「찻잔·받침」). 없으면 null.</summary>
        private Texture2D ClueImageForObject(string objectName)
        {
            if (string.IsNullOrEmpty(objectName) || ClueObjectImages == null) return null;
            return ClueObjectImages.Where(t => t != null && t.name.Replace('_', ' ').Contains(objectName))
                .OrderBy(t => t.name.Length).FirstOrDefault();
        }

        private static Vector3 ObjectPosition(string roomId, int index, int count)
        {
            var r = TempLayoutV1.GetRoom(roomId);
            if (r == null) return Vector3.zero;
            // 방 둘레(벽 안쪽 0.5 m)를 일정 간격으로 나눠 놓는다. 문 앞을 피하려고 반 칸 어긋나게 시작한다.
            float w = r.Width - 1f, d = r.Depth - 1f;
            float perimeter = 2 * (w + d);
            float s = perimeter * (index + 0.5f) / Mathf.Max(1, count);
            float x0 = r.MinX + 0.5f, z0 = r.MinZ + 0.5f;
            if (s < w) return new Vector3(x0 + s, 0, z0 + d);
            s -= w;
            if (s < d) return new Vector3(x0 + w, 0, z0 + d - s);
            s -= d;
            if (s < w) return new Vector3(x0 + w - s, 0, z0);
            s -= w;
            return new Vector3(x0, 0, z0 + s);
        }

        /// <summary>형태상 바닥에 있어야 하는 단서는 가구 표면 후보를 거치지 않고 바닥에 배치한다.</summary>
        private static bool IsFloorClue(string objectName)
        {
            string clue = objectName ?? string.Empty;
            return clue.Contains("신발") || clue.Contains("출입 흔적")
                || clue.Contains("이동 흔적") || clue.Contains("떨어진 물건")
                || clue.Contains("사건별 흔적") || clue.Contains("깨진 장식품");
        }

        /// <summary>조사 오브젝트를 방 프리팹의 적합한 표면에 배치한다.</summary>
        private Vector3 ResolveObjectMarkerPosition(string roomId, string objectName, int index, int count)
        {
            var roomRect = TempLayoutV1.GetRoom(roomId);
            if (roomRect == null) return Vector3.zero;

            if (IsFloorClue(objectName))
            {
                // 신발은 현관 출입구 가까이에, 떨어진 물건·흔적은 방 둘레의 바닥에 둔다.
                if (roomId == HouseLayoutFactory.EntranceHall && (objectName ?? string.Empty).Contains("신발"))
                    return new Vector3(roomRect.MinX + 0.75f, 0.025f, roomRect.CenterZ + 0.15f);
                var floorPosition = ObjectPosition(roomId, index, count);
                floorPosition.y = 0.025f;
                return floorPosition;
            }

            if (roomId == HouseLayoutFactory.PantryUtility || roomId == HouseLayoutFactory.CorridorStairs)
                return ObjectPosition(roomId, index, count);

            if (!_roomPrefabInstances.TryGetValue(roomId, out var roomRoot) || roomRoot == null)
                return ObjectPosition(roomId, index, count);

            var preferences = SurfacePreferences(roomId, objectName);
            var candidates = new List<(Transform item, Bounds bounds, int priority)>();
            foreach (var item in RoomFurnitureCandidates(roomRoot))
            {
                if (item == null || !item.gameObject.activeInHierarchy || !IsUsableSurface(item.name))
                    continue;

                int priority = SurfacePriority(item.name, preferences);
                if (priority < 0 || !TryGetSurfaceBounds(item, out var bounds))
                    continue;

                if (bounds.size.x < 0.15f || bounds.size.z < 0.15f || bounds.max.y < 0.25f)
                    continue;
                candidates.Add((item, bounds, priority));
            }

            if (candidates.Count == 0)
                return ObjectPosition(roomId, index, count);

            candidates = candidates
                .OrderBy(c => c.priority)
                .ThenBy(c => c.item.name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.bounds.center.x)
                .ThenBy(c => c.bounds.center.z)
                .ToList();

            // 적합한 책상·선반·탁자를 순환해 조사 대상 표시가 바닥과 한 위치에 몰리지 않게 한다.
            var chosen = candidates[index % candidates.Count];
            int repeat = index / candidates.Count;
            float offsetX = repeat == 0 ? 0f : ((repeat % 3) - 1) * 0.12f;
            float offsetZ = repeat == 0 ? 0f : (((repeat + 1) % 3) - 1) * 0.12f;
            return new Vector3(
                chosen.bounds.center.x + offsetX,
                chosen.bounds.max.y + 0.015f,
                chosen.bounds.center.z + offsetZ);
        }

        private static string[] SurfacePreferences(string roomId, string objectName)
        {
            string clue = objectName ?? string.Empty;

            if (roomId == HouseLayoutFactory.EntranceHall)
            {
                if (clue.Contains("우산")) return new[] { "UmbrellaStand", "HallSideTable", "Sideboard" };
                if (clue.Contains("외투") || clue.Contains("모자")) return new[] { "CoatRack", "HallSideTable", "Sideboard" };
                return new[] { "HallSideTable", "Sideboard", "Bookcase" };
            }

            if (roomId == HouseLayoutFactory.Reception)
                return new[] { "CoffeeTable", "RoundTable", "Sideboard", "HallSideTable", "Bookcase" };

            if (roomId == HouseLayoutFactory.Dining)
                return new[] { "Table_04", "DiningTable", "Sideboard", "HallSideTable", "Bookcase" };

            if (roomId == HouseLayoutFactory.Bedroom)
            {
                if (clue.Contains("옷")) return new[] { "Sideboard", "HallSideTable", "SingleBed", "DoubleBed" };
                return new[] { "HallSideTable", "Sideboard", "RoundTable", "SingleBed", "DoubleBed", "Bookcase" };
            }

            if (roomId == HouseLayoutFactory.Study)
            {
                if (clue.Contains("타자기")) return new[] { "SecretaryDesk", "Sideboard", "RoundTable" };
                return new[] { "SecretaryDesk", "Sideboard", "CoffeeTable", "RoundTable", "DocumentLocker", "Bookcase" };
            }

            if (roomId == HouseLayoutFactory.Kitchen)
            {
                if (clue.Contains("병") || clue.Contains("용기") || clue.Contains("포장재"))
                    return new[] { "PantryShelf_02_Set", "PantryShelf", "KitchenCabinets", "DiningTable", "KitchenDrawerBase" };
                return new[] { "KitchenCabinets", "KitchenDrawerBase", "DiningTable", "PantryShelf_02_Set", "PantryShelf", "KitchenWallCabinet" };
            }

            return new[] { "Sideboard", "HallSideTable", "DiningTable", "Table_04", "SecretaryDesk", "Bookcase" };
        }

        private static IEnumerable<Transform> RoomFurnitureCandidates(Transform roomRoot)
        {
            var result = new List<Transform>();
            foreach (Transform child in roomRoot)
            {
                if (child == null)
                    continue;

                if (child.name == "Furniture")
                {
                    foreach (Transform item in child)
                        if (item != null && !IsStructuralRoomGroup(item.name))
                            result.Add(item);
                    continue;
                }

                if (IsStructuralRoomGroup(child.name))
                    continue;

                // Kitchen/Reception과 일부 변형은 가구가 방 루트 바로 아래에 저장되어 있다.
                result.Add(child);
            }

            return result.Distinct().ToList();
        }

        private static bool IsStructuralRoomGroup(string name)
        {
            return name == "Shell" || name == "Colliders" || name == "Lights"
                || name == "Furniture" || name == "Props" || name == "Decor"
                || name.StartsWith("Wall_", StringComparison.Ordinal);
        }

        private static bool IsUsableSurface(string name)
        {
            string[] tokens =
            {
                "SecretaryDesk", "DiningTable", "Table_04", "CoffeeTable", "RoundTable",
                "Sideboard", "HallSideTable", "PantryShelf", "KitchenCabinets",
                "KitchenDrawerBase", "KitchenWallCabinet", "Bookcase", "DocumentLocker",
                "SingleBed", "DoubleBed", "UmbrellaStand", "CoatRack"
            };
            return tokens.Any(token => name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static int SurfacePriority(string name, IReadOnlyList<string> preferences)
        {
            for (int i = 0; i < preferences.Count; i++)
                if (name.IndexOf(preferences[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return i;
            return -1;
        }

        private static bool TryGetSurfaceBounds(Transform item, out Bounds bounds)
        {
            bounds = default;
            bool found = false;
            foreach (var renderer in item.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy)
                    continue;
                if (renderer.transform.name.StartsWith("Col_", StringComparison.Ordinal))
                    continue;
                if (!found) { bounds = renderer.bounds; found = true; }
                else bounds.Encapsulate(renderer.bounds);
            }

            if (found) return true;

            foreach (var collider in item.GetComponentsInChildren<Collider>(true))
            {
                if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy)
                    continue;
                if (!found) { bounds = collider.bounds; found = true; }
                else bounds.Encapsulate(collider.bounds);
            }
            return found;
        }

        /// <summary>
        /// 조사 오브젝트 표시: 받침 위에 그림 붙인 종이를 세운다. 그림이 없는 오브젝트는 종이에 이름만 적는다.
        /// </summary>
        private Transform MakeObjectMarker(string objectId, string name, Vector3 position)
        {
            var root = new GameObject("OBJ_" + objectId).transform;
            root.SetParent(_piecesRoot, false);
            root.position = position;

            // 사용자 지정 2026-12-01: 떠 있는 그림 대신 다시 팝업북처럼 받침 위에 그림 붙인 종이를 세운다(뒤로 살짝 기울임).
            // 사용자 지정 2026-12-04: 그림 앞면은 방 입구(중앙 복도 쪽에서 들어오는 문)를 향해, 들어오자마자 그림이 보이게 한다.
            // 입구가 없는 중앙 복도나 문이 바로 앞이라 방향이 정해지지 않으면 방 가운데를 본다.
            string roomId = CaseFileOmission.ContractContent.CaseCatalog.ObjectRoom(objectId);
            var facing = (EntrancePoint(roomId) ?? RoomCenter(roomId)) - position;
            facing.y = 0;
            if (facing.sqrMagnitude < 0.04f) { facing = RoomCenter(roomId) - position; facing.y = 0; }
            if (facing.sqrMagnitude > 0.01f) root.rotation = Quaternion.LookRotation(-facing.normalized); // 앞면(+Z 반대)이 입구를 본다

            var paperColor = new Color(0.93f, 0.89f, 0.80f);
            var basePaper = VisualOnlyMeshFactory.Create(PrimitiveType.Cube);
            basePaper.name = "PaperBase";
            basePaper.transform.SetParent(root, false);
            basePaper.transform.localPosition = new Vector3(0, 0.005f, 0.04f);
            basePaper.transform.localScale = new Vector3(0.46f, 0.01f, 0.22f);
            basePaper.GetComponent<Renderer>().material = MakeMaterial(paperColor * 0.92f);

            var stand = new GameObject("PaperStand").transform;
            stand.SetParent(root, false);
            stand.localPosition = new Vector3(0, 0.01f, 0.08f);
            stand.localRotation = Quaternion.Euler(-12f, 0, 0);
            var sheet = VisualOnlyMeshFactory.Create(PrimitiveType.Cube);
            sheet.name = "Paper";
            sheet.transform.SetParent(stand, false);
            sheet.transform.localPosition = new Vector3(0, 0.25f, 0);
            sheet.transform.localScale = new Vector3(0.46f, 0.5f, 0.008f);
            sheet.GetComponent<Renderer>().material = MakeMaterial(paperColor);

            var tex = ClueImageForObject(name);
            if (tex != null)
            {
                var pic = VisualOnlyMeshFactory.Create(PrimitiveType.Quad);
                pic.name = "Picture";
                pic.transform.SetParent(stand, false);
                pic.transform.localPosition = new Vector3(0, 0.25f, -0.006f);
                pic.transform.localScale = new Vector3(0.42f, 0.42f, 1f); // Quad 앞면은 -Z(방 가운데 쪽)
                pic.GetComponent<Renderer>().material = PictureMaterial(tex);
            }
            else
            {
                var written = MakeLabel(stand, name, 0.05f, new Color(0.2f, 0.15f, 0.1f));
                written.transform.localPosition = new Vector3(0, 0.27f, -0.006f);
            }

            var label = MakeLabel(root, name, 0.08f, new Color(1f, 0.95f, 0.75f));
            label.transform.localPosition = new Vector3(0, 0.7f, 0);
            label.gameObject.AddComponent<FaceCamera>();
            // 09 §4: 이름은 가까이 갔을 때만 FieldHud가 이름 띠로 보인다. 판 위 상시 이름표는 끈다.
            label.gameObject.SetActive(false);
            return root;
        }

        /// <summary>
        /// 방의 입구 개구부 가운데(월드). 중앙 복도에서 출발해 문을 따라갔을 때 그 방에 처음 들어오는 문이다.
        /// 중앙 복도 자신이나 연결되지 않은 방은 null.
        /// </summary>
        private static Vector3? EntrancePoint(string roomId)
        {
            if (string.IsNullOrEmpty(roomId) || roomId == HouseLayoutFactory.CorridorStairs) return null;
            var visited = new HashSet<string> { HouseLayoutFactory.CorridorStairs };
            var queue = new Queue<string>();
            queue.Enqueue(HouseLayoutFactory.CorridorStairs);
            while (queue.Count > 0)
            {
                string from = queue.Dequeue();
                foreach (var door in TempLayoutV1.Doors)
                {
                    string to = door.RoomA == from ? door.RoomB : door.RoomB == from ? door.RoomA : null;
                    if (to == null || !visited.Add(to)) continue;
                    if (to == roomId)
                        return door.RoomA == roomId ? new Vector3(door.AX, 0f, door.AZ) : new Vector3(door.BX, 0f, door.BZ);
                    queue.Enqueue(to);
                }
            }
            return null;
        }

        public enum InteractableKind { None, Object, Npc, Police }

        /// <summary>같은 방에서 보이는 대상 하나(조사 오브젝트·살아 있는 NPC·살아 있는 경찰)와 플레이어까지의 수평 거리.</summary>
        public readonly struct Nearby
        {
            public readonly InteractableKind Kind;
            public readonly string Id;
            public readonly Vector3 Position;
            public readonly float Distance;

            public Nearby(InteractableKind kind, string id, Vector3 position, float distance)
            {
                Kind = kind; Id = id; Position = position; Distance = distance;
            }

            /// <summary>상호작용 거리(09 TEMP_LAYOUT_V1): 물체 1.5 m, 대화 2.0 m.</summary>
            public float InteractRange => Kind == InteractableKind.Object ? TempLayoutV1.InteractionRange : TempLayoutV1.ConversationRange;
        }

        /// <summary>플레이어와 같은 방에 있고 range 안에 있는 대상들. 벽 너머·관찰 범위 밖 인물·사망자는 넣지 않는다.</summary>
        public List<Nearby> NearbyTargets(GameSession s, float range, bool includeDead = false)
        {
            var list = new List<Nearby>();
            if (s?.CurrentContract == null || !_pieces.TryGetValue(s.PlayerId, out var me)) return list;
            var here = RoomAt(me.transform.position);
            if (here == null) return list;
            var mine = me.transform.position;
            foreach (var pair in _objectMarkers)
            {
                if (pair.Value == null || ContractContent.CaseCatalog.ObjectRoom(pair.Key) != here) continue;
                float dist = Flat(pair.Value.position - mine);
                if (dist <= range) list.Add(new Nearby(InteractableKind.Object, pair.Key, pair.Value.position, dist));
            }
            foreach (var pair in _pieces)
            {
                if (pair.Key == s.PlayerId || !pair.Value.gameObject.activeSelf) continue;
                InteractableKind kind;
                if (s.Npcs.Exists(pair.Key)) { if (!includeDead && !s.Npcs.Get(pair.Key).IsAlive) continue; kind = InteractableKind.Npc; }
                else if (PoliceRoster.AllPoliceIds.Contains(pair.Key)) { if (!includeDead && !s.PoliceLife.IsAlive(pair.Key)) continue; kind = InteractableKind.Police; }
                else continue;
                if (RoomAt(pair.Value.transform.position) != here) continue;
                float dist = Flat(pair.Value.transform.position - mine);
                if (dist <= range) list.Add(new Nearby(kind, pair.Key, pair.Value.transform.position, dist));
            }
            return list;
        }

        /// <summary>
        /// 플레이어가 상호작용 거리 안에 있는 가장 가까운 대상(09 TEMP_LAYOUT_V1: 조사 1.5 m, 대화 2.0 m).
        /// 같은 방의 조사 오브젝트, 보이는 살아 있는 NPC·경찰만 고른다.
        /// </summary>
        public InteractableKind FindInteractable(GameSession s, out string id)
        {
            id = null;
            var best = NearbyTargets(s, TempLayoutV1.ConversationRange)
                .Where(n => n.Distance <= n.InteractRange)
                .Where(n => n.Kind != InteractableKind.Police || n.Id == s.HandlerPoliceId)
                .OrderBy(n => n.Distance)
                .FirstOrDefault();
            if (best.Kind == InteractableKind.None) return InteractableKind.None;
            id = best.Id;
            return best.Kind;
        }

        /// <summary>그 인물 말이 지금 걷는 중인지(사격 '빠른 표적' 임시 판정).</summary>
        public bool IsPieceMoving(string occupantId) => _pieces.TryGetValue(occupantId, out var p) && p.IsMoving;

        /// <summary>두 인물 사이 직선에 다른 인물 말이 끼어 있는지(사격 '부분 가림' 임시 판정, 반경 0.35 m).</summary>
        public bool IsLineBlocked(string fromId, string toId)
        {
            if (!_pieces.TryGetValue(fromId, out var a) || !_pieces.TryGetValue(toId, out var b)) return false;
            Vector3 p0 = a.transform.position, p1 = b.transform.position;
            p0.y = p1.y = 0;
            var seg = p1 - p0;
            float len2 = seg.sqrMagnitude;
            if (len2 < 1e-4f) return false;
            foreach (var pair in _pieces)
            {
                if (pair.Key == fromId || pair.Key == toId || !pair.Value.gameObject.activeSelf) continue;
                var q = pair.Value.transform.position; q.y = 0;
                float t = Mathf.Clamp01(Vector3.Dot(q - p0, seg) / len2);
                if (t <= 0f || t >= 1f) continue;
                if ((p0 + seg * t - q).sqrMagnitude <= 0.35f * 0.35f) return true;
            }
            return false;
        }

        public Vector3? PiecePosition(string occupantId) => _pieces.TryGetValue(occupantId, out var p) ? p.transform.position : (Vector3?)null;
        public Vector3? PieceForward(string occupantId) => _pieces.TryGetValue(occupantId, out var p) ? p.transform.forward : (Vector3?)null;
        public Vector3? ObjectPosition(string objectId) => _objectMarkers.TryGetValue(objectId, out var t) && t != null ? t.position : (Vector3?)null;

        public static bool IsInsideRoom(Vector3 p, string roomId, float margin)
        {
            var r = TempLayoutV1.GetRoom(roomId);
            return r != null && r.Contains(p.x, p.z, -margin);
        }

        /// <summary>문턱(공유 벽 두께)에서 방이 엇갈려 판정되지 않게, 방 안쪽으로 확실히 들어왔을 때만 그 방을 돌려준다.</summary>
        public static string RoomStrictlyAt(Vector3 p) =>
            TempLayoutV1.Rooms.FirstOrDefault(r => r.Contains(p.x, p.z, 0.05f))?.RoomId;

        private static float Flat(Vector3 v) { v.y = 0; return v.magnitude; }

        private readonly List<GameObject> _exchangeMarks = new List<GameObject>();
        private readonly HashSet<string> _talking = new HashSet<string>();

        /// <summary>지금 다른 NPC와 대화 중인(보이는) 인물. 09 §2 대화 상태 아이콘을 띄울 대상.</summary>
        public IReadOnlyCollection<string> TalkingIds => _talking;

        /// <summary>
        /// 08·09: 지금 같은 방에서 NPC끼리 대화 중이면 두 인물을 대화 상태로 표시하고(아이콘은 FieldHud가 그린다), 방 벽 쪽에 귀(엿듣기 가능) 표시를 띄운다.
        /// 보이지 않는 인물의 대화는 표시하지 않는다. 대화 내용은 엿듣기 전에는 보여 주지 않는다.
        /// </summary>
        public void ShowExchanges(GameSession s)
        {
            foreach (var go in _exchangeMarks) if (go != null) Destroy(go);
            _exchangeMarks.Clear();
            _talking.Clear();
            if (s.CurrentContract == null || s.PlayerRoom == null) return;

            bool any = false;
            foreach (var e in s.CurrentOverhearableExchanges())
            {
                if (!IsPieceVisible(e.SpeakerId) || !IsPieceVisible(e.ListenerId)) continue;
                any = true;
                _talking.Add(e.SpeakerId);
                _talking.Add(e.ListenerId);
            }
            if (!any) return;
            var r = TempLayoutV1.GetRoom(s.PlayerRoom);
            var ear = MakeLabel(transform, "[귀] 엿듣기 가능", 0.13f, new Color(0.6f, 0.9f, 1f));
            ear.transform.position = new Vector3(r.CenterX - r.Width * 0.5f + 0.4f, 1.4f, r.CenterZ + r.Depth * 0.5f - 0.3f);
            ear.gameObject.AddComponent<FaceCamera>();
            _exchangeMarks.Add(ear.gameObject);
        }

        /// <summary>지금 화면에 보이는 인물인지(관찰 범위 안). 클릭·말풍선 표시에 쓴다.</summary>
        public bool IsPieceVisible(string occupantId) => _pieces.TryGetValue(occupantId, out var p) && p.gameObject.activeSelf;

        /// <summary>플레이어 말을 지금 방의 조사 지점(접근 거리 안)으로 걸어가게 한다(연출).</summary>
        public void WalkPlayerToInteractionPoint(string playerId, string roomId)
        {
            if (!_pieces.TryGetValue(playerId, out var piece) || !_interactionPoints.TryGetValue(roomId, out var point)) return;
            var movingCollider = piece.GetComponentInChildren<Collider>(true);
            var fromPosition = piece.transform.position;
            var target = point.position + new Vector3(TempLayoutV1.InteractionRange * 0.5f, 0, 0);
            if (!IsSafePiecePosition(target, piece))
                target = SlotPosition(roomId, 0, playerId, movingCollider, fromPosition);
            if (!MovePieceAlongSafePath(piece, target))
            {
                var fallback = SlotPosition(roomId, 0, playerId, movingCollider, piece.transform.position);
                if (IsSafePiecePosition(fallback, piece))
                    MovePieceAlongSafePath(piece, fallback);
            }
        }

        public bool IsAnyPieceMoving => _pieces.Values.Any(p => p.IsMoving);

        private static string RoomAt(Vector3 p) =>
            TempLayoutV1.Rooms.FirstOrDefault(r => r.Contains(p.x, p.z, -0.15f))?.RoomId;

        private Vector3 SlotPosition(
            string roomId,
            int index,
            string ignoreOccupantId = null,
            Collider movingCollider = null,
            Vector3? movingFromPosition = null)
        {
            var r = TempLayoutV1.GetRoom(roomId);
            if (r == null) return Vector3.zero;

            // 기존의 중심 원형 배치를 우선 목표로 쓰되, 가구와 겹치면 방 안의 빈 지점으로 이동한다.
            Vector3 desired;
            if (r.Width < 3f)
                desired = new Vector3(r.CenterX, 0, r.CenterZ - r.Depth * 0.3f + index * 1.1f);
            else
            {
                float radius = Mathf.Min(r.Width, r.Depth) * 0.22f;
                float angle = index * 55f * Mathf.Deg2Rad;
                desired = new Vector3(r.CenterX + 0.6f + Mathf.Cos(angle) * radius, 0, r.CenterZ + Mathf.Sin(angle) * radius);
            }
            desired.x = Mathf.Clamp(desired.x, r.MinX + 0.55f, r.MaxX - 0.55f);
            desired.z = Mathf.Clamp(desired.z, r.MinZ + 0.55f, r.MaxZ - 0.55f);

            const float edgeMargin = 0.55f;
            const float spacing = 0.35f;
            const float personSpacing = 0.95f;
            var candidates = new List<(Vector3 position, float distance)>();
            for (float x = r.MinX + edgeMargin; x <= r.MaxX - edgeMargin + 0.001f; x += spacing)
                for (float z = r.MinZ + edgeMargin; z <= r.MaxZ - edgeMargin + 0.001f; z += spacing)
                {
                    var point = new Vector3(x, 0, z);
                    candidates.Add((point, (point - desired).sqrMagnitude));
                }
            candidates.Sort((a, b) => a.distance.CompareTo(b.distance));

            Vector3 firstClear = desired;
            bool foundClear = false;
            foreach (var candidate in candidates)
            {
                bool isClear = movingCollider != null && movingFromPosition.HasValue
                    ? IsSafeColliderPosition(candidate.position, movingCollider, movingFromPosition.Value)
                    : IsPhysicsPositionClear(candidate.position);
                if (!isClear) continue;
                if (!foundClear) { firstClear = candidate.position; foundClear = true; }

                bool spaceForOthers = true;
                foreach (var other in _pieces)
                {
                    if (other.Key == ignoreOccupantId || other.Value == null) continue;
                    if (RoomAt(other.Value.transform.position) != roomId) continue;
                    Vector3 delta = other.Value.transform.position - candidate.position;
                    delta.y = 0;
                    if (delta.sqrMagnitude < personSpacing * personSpacing) { spaceForOthers = false; break; }
                }
                if (spaceForOthers) return candidate.position;
            }

            // 방이 꽉 찼어도 가구와 겹치지 않는 자리를 우선한다.
            return foundClear ? firstClear : desired;
        }

        private static bool IsInsideWalkableArea(Vector3 p, float expansion = 0.45f)
        {
            foreach (var room in TempLayoutV1.Rooms)
                if (room.Contains(p.x, p.z, -expansion)) return true;
            foreach (var passage in TempLayoutV1.Passages)
                if (passage.Contains(p.x, p.z, -expansion)) return true;
            return false;
        }

        private bool IsPhysicsPositionClear(Vector3 p)
        {
            const float pieceRadius = TempLayoutV1.PlayerCollisionRadius;
            const float pieceHeight = TempLayoutV1.PlayerCollisionHeight;
            const float pieceCenter = pieceHeight * 0.5f;
            float segmentHalf = Mathf.Max(0f, pieceHeight * 0.5f - pieceRadius);
            Vector3 center = p + Vector3.up * pieceCenter;
            Vector3 bottom = center - Vector3.up * segmentHalf;
            Vector3 top = center + Vector3.up * segmentHalf;
            foreach (var c in Physics.OverlapCapsule(bottom, top, pieceRadius, ~0, QueryTriggerInteraction.Ignore))
            {
                if (c == null || !IsHouseCollision(c)) continue;
                if (c.GetComponent<RoomFloorMarker>() != null || c.GetComponentInParent<PieceView>() != null) continue;
                if (c.GetComponentInParent<DeskObjectMarker>() != null) continue;
                return false;
            }

            // 코드로 만든 벽에는 Collider가 없으므로, 이동 공간만 렌더 경계로 검사한다.
            return GeneratedWallPenetrationDepth(p, pieceRadius, pieceHeight) <= 0.0001f;
        }

        private bool IsSafeColliderPosition(Vector3 position, Collider movingCollider, Vector3 fromPosition) =>
            IsInsideWalkableArea(position)
            && !IsPositionBlockedByHouse(movingCollider, fromPosition, position);

        private bool IsSafePiecePosition(Vector3 p, PieceView piece = null)
        {
            var movingCollider = piece != null ? piece.GetComponentInChildren<Collider>(true) : null;
            if (movingCollider != null)
                return IsSafeColliderPosition(p, movingCollider, piece.transform.position);
            return IsInsideWalkableArea(p) && IsPhysicsPositionClear(p);
        }

        private bool MovePieceAlongSafePath(PieceView piece, Vector3 target)
        {
            if (piece == null) return false;
            var movingCollider = piece.GetComponentInChildren<Collider>(true);
            var route = FindAvoidancePath(piece.transform.position, target, movingCollider);
            // 경로가 없을 때 막힌 목표점으로 순간이동시키지 않는다.
            if (route == null) return false;
            piece.MoveAlong(route);
            return true;
        }

        /// <summary>벽·가구를 통과하지 않도록 바닥을 격자로 탐색해 우회 경로를 만든다.</summary>
        private List<Vector3> FindAvoidancePath(Vector3 start, Vector3 target, Collider movingCollider)
        {
            const float cellSize = 0.25f;
            var areas = TempLayoutV1.Rooms.Concat(TempLayoutV1.Passages).ToList();
            if (areas.Count == 0) return null;
            float minX = areas.Min(a => a.MinX) - 0.6f;
            float maxX = areas.Max(a => a.MaxX) + 0.6f;
            float minZ = areas.Min(a => a.MinZ) - 0.6f;
            float maxZ = areas.Max(a => a.MaxZ) + 0.6f;
            int countX = Mathf.CeilToInt((maxX - minX) / cellSize) + 1;
            int countZ = Mathf.CeilToInt((maxZ - minZ) / cellSize) + 1;
            var walkableCache = new Dictionary<int, bool>();

            bool InBounds(int x, int z) => x >= 0 && x < countX && z >= 0 && z < countZ;
            int Id(int x, int z) => z * countX + x;
            Vector3 World(int x, int z) => new Vector3(minX + x * cellSize, 0, minZ + z * cellSize);
            bool CanStand(int x, int z)
            {
                if (!InBounds(x, z)) return false;
                int id = Id(x, z);
                if (walkableCache.TryGetValue(id, out var cached)) return cached;
                Vector3 point = World(x, z);
                bool clear = movingCollider != null
                    ? IsSafeColliderPosition(point, movingCollider, start)
                    : IsInsideWalkableArea(point) && IsPhysicsPositionClear(point);
                walkableCache[id] = clear;
                return clear;
            }

            bool FindNearest(Vector3 p, out Vector2Int result)
            {
                int ox = Mathf.Clamp(Mathf.RoundToInt((p.x - minX) / cellSize), 0, countX - 1);
                int oz = Mathf.Clamp(Mathf.RoundToInt((p.z - minZ) / cellSize), 0, countZ - 1);
                for (int radius = 0; radius <= 6; radius++)
                {
                    float nearestDistance = float.MaxValue;
                    bool found = false;
                    Vector2Int best = default;
                    for (int dx = -radius; dx <= radius; dx++)
                        for (int dz = -radius; dz <= radius; dz++)
                        {
                            if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != radius) continue;
                            int x = ox + dx, z = oz + dz;
                            if (!CanStand(x, z)) continue;
                            float distance = (World(x, z) - p).sqrMagnitude;
                            if (distance < nearestDistance) { nearestDistance = distance; best = new Vector2Int(x, z); found = true; }
                        }
                    if (found) { result = best; return true; }
                }
                result = default;
                return false;
            }

            if (!FindNearest(start, out var startCell) || !FindNearest(target, out var targetCell)) return null;
            int startId = Id(startCell.x, startCell.y);
            int targetId = Id(targetCell.x, targetCell.y);
            var previous = new Dictionary<int, int>();
            var visited = new HashSet<int> { startId };
            var queue = new Queue<int>();
            queue.Enqueue(startId);
            var directions = new[]
            {
                new Vector2Int(1, 0), new Vector2Int(-1, 0),
                new Vector2Int(0, 1), new Vector2Int(0, -1),
                new Vector2Int(1, 1), new Vector2Int(1, -1),
                new Vector2Int(-1, 1), new Vector2Int(-1, -1)
            };
            while (queue.Count > 0 && !visited.Contains(targetId))
            {
                int current = queue.Dequeue();
                if (current == targetId) break;
                int cx = current % countX, cz = current / countX;
                foreach (var d in directions)
                {
                    int nx = cx + d.x, nz = cz + d.y;
                    if (!CanStand(nx, nz)) continue;
                    if (d.x != 0 && d.y != 0 && (!CanStand(cx + d.x, cz) || !CanStand(cx, cz + d.y))) continue;
                    int next = Id(nx, nz);
                    if (!visited.Add(next)) continue;
                    previous[next] = current;
                    queue.Enqueue(next);
                }
            }
            if (!visited.Contains(targetId)) return null;

            var cells = new List<int>();
            for (int at = targetId; at != startId; at = previous[at]) cells.Add(at);
            cells.Add(startId);
            cells.Reverse();
            var path = new List<Vector3>();
            for (int i = 1; i < cells.Count; i++)
            {
                int id = cells[i];
                path.Add(World(id % countX, id / countX));
            }
            if (path.Count == 0 || (path[path.Count - 1] - target).sqrMagnitude > 0.0004f) path.Add(target);
            return path;
        }

        /// <summary>
        /// 공개 역할 기준 몸체(08: 사건 관련 인물 2종·목격자·가해자). 피해자 몸체는 BodyKeys가 고른다. 실제 가해자라도 공식 지목 전에는 가해자 몸체를 쓰지 않는다.
        /// </summary>
        private static string BodyKey(GameSession s, NpcState npc)
        {
            // 07 2026-11-12: 몸체는 실제 역할이 아닌 공개 역할(public_role)만 따른다. '사건 관련 인물'은 인물 코드 해시로
            // NPC_Body_00/01 중 하나를 고르며 실제 가해자도 같은 규칙을 쓴다(몸체만 보고 가해자를 알 수 없게).
            return s.GetPublicRole(npc.NpcId) switch
            {
                PublicRole.Perpetrator => "criminal",
                PublicRole.Witness => "npc2",
                _ => GameSession.StableSeed("body:" + npc.NpcId) % 2 == 0 ? "npc0" : "npc1"
            };
        }

        /// <summary>한 몸체를 함께 쓸 수 있는 최대 인원(사용자 지정 2026-11-20 — 얼굴 오브젝트로 구분하므로 몸체는 겹쳐도 된다).</summary>
        private const int MaxSameBody = 2;

        /// <summary>
        /// 서 있는 인물들의 몸체. 피해자로 공개된 살아 있는 인물은 고정 몸체 대신 NPC_Body_00~04 중에서 고른다(사용자 지정 2026-11-20).
        /// 이미 2명이 쓰는 몸체는 피하고, 고른 몸체는 의뢰 동안 유지한다. 다른 인물의 몸체 규칙은 그대로 둔다.
        /// </summary>
        private Dictionary<string, string> BodyKeys(GameSession s, IReadOnlyList<NpcState> npcs)
        {
            if (_victimBodiesContractId != s.CurrentContract.ContractId)
            {
                _victimBodies.Clear();
                _victimBodiesContractId = s.CurrentContract.ContractId;
            }

            var keys = new Dictionary<string, string>();
            var victims = new List<NpcState>();
            foreach (var npc in npcs)
            {
                if (s.GetPublicRole(npc.NpcId) == PublicRole.Victim) victims.Add(npc);
                else keys[npc.NpcId] = BodyKey(s, npc);
            }

            foreach (var victim in victims.OrderBy(n => _victimBodies.ContainsKey(n.NpcId) ? 0 : 1).ThenBy(n => n.NpcId, System.StringComparer.Ordinal))
            {
                if (!_victimBodies.TryGetValue(victim.NpcId, out var body))
                {
                    var all = Enumerable.Range(0, NpcBodyPrefabs.Length).Select(i => "npc" + i).ToList();
                    // 시신(전용 모델)은 서 있는 몸체를 쓰지 않으므로 세지 않는다.
                    var standing = keys.Where(k => npcs.First(n => n.NpcId == k.Key).IsAlive || VictimPrefab == null).Select(k => k.Value).ToList();
                    var open = all.Where(b => standing.Count(x => x == b) < MaxSameBody).ToList();
                    if (open.Count == 0) open = all;
                    body = open[GameSession.StableSeed("victim-body:" + victim.NpcId) % open.Count];
                    _victimBodies[victim.NpcId] = body;
                }
                keys[victim.NpcId] = body;
            }
            return keys;
        }

        /// <summary>상호작용 범위와 별개로 인물 말은 사건보드 전체에 표시한다.</summary>
        public const float ObservationRange = 8f;

        /// <summary>
        /// 회의 무대용 말(현장 말과 같은 몸체·얼굴 오브젝트). 현장 말 목록에는 넣지 않고 parent 아래에 둔다.
        /// </summary>
        public PieceView CreateMeetingPiece(GameSession s, string id, Transform parent)
        {
            if (!_built) Build();
            string body, face = null;
            if (id == s.PlayerId) body = "player";
            else if (PoliceRoster.AllPoliceIds.Contains(id)) { body = "police"; face = PlaytestTexts.PoliceFaceObject(id); }
            else
            {
                var npcs = s.Npcs.GetByContract(s.CurrentContract.ContractId).Where(n => n.IsAlive).ToList();
                var bodies = BodyKeys(s, npcs);
                body = bodies.TryGetValue(id, out var b) ? b : "npc0";
                var npc = s.Npcs.Get(id);
                if (npc != null) face = PlaytestTexts.FaceObject(npc.Personality);
            }
            var piece = CreatePiece(id, body);
            AttachFace(piece, face);
            piece.transform.SetParent(parent, false);
            piece.Label.gameObject.SetActive(false);
            return piece;
        }

        private PieceView CreatePiece(string id, string body)
        {
            var root = new GameObject("PIECE_" + id).transform;
            root.SetParent(_piecesRoot, false);
            var piece = root.gameObject.AddComponent<PieceView>();
            piece.OccupantId = id;
            piece.BodyKey = body;

            var prefab = body switch
            {
                "player" => PlayerPrefab,
                "police" => PolicePrefab,
                "criminal" => CriminalPrefab,
                "victim" => VictimPrefab,
                _ => NpcBodyPrefabs.ElementAtOrDefault(body[3] - '0')
            };

            var holder = new GameObject("Model").transform;
            holder.SetParent(root, false);
            GameObject model;
            if (prefab != null && body == "victim")
            {
                // 누운 모델: 가장 긴 수평 길이를 눕힌 말(서 있는 NPC 높이)과 맞추고, 말 위치가 몸 가운데가 되게 옮긴다.
                model = Instantiate(prefab, holder);
                var bounds = RenderBounds(model);
                float length = Mathf.Max(bounds.size.x, bounds.size.z);
                float scale = length > 1e-5f ? PieceTargetHeight / length : 1f;
                model.transform.localScale *= scale;
                bounds = RenderBounds(model);
                model.transform.position += new Vector3(holder.position.x - bounds.center.x, holder.position.y - bounds.min.y, holder.position.z - bounds.center.z);
                // 시신마다 누운 방향을 다르게(인물 ID로 고정 — 다시 그려도 같은 방향).
                model.transform.RotateAround(holder.position, Vector3.up, GameSession.StableSeed("corpse-yaw:" + id) % 360);
            }
            else if (prefab != null)
            {
                model = Instantiate(prefab, holder);
                var bounds = RenderBounds(model);
                float baseHeight = body == "player" ? PlayerTargetHeight
                    : body == "criminal" ? PieceTargetHeight : PieceTargetHeight * 0.8f;
                float scale = bounds.size.y > 1e-5f ? baseHeight / bounds.size.y : 1f;
                model.transform.localScale *= scale;
            }
            else
            {
                model = VisualOnlyMeshFactory.Create(PrimitiveType.Capsule);
                model.transform.SetParent(holder, false);
                model.transform.localScale = new Vector3(0.5f, 0.5f, 0.5f);
                model.transform.localPosition = new Vector3(0, 0.5f, 0);
            }
            // 플레이어/NPC/경찰 프리팹에 직접 배치한 충돌체를 그대로 유지한다.
            // 코드에서 기존 충돌체를 지우거나 새 충돌체를 추가하지 않는다.
            bool isPlayer = body == "player";
            if (prefab == null)
                model.GetComponent<Renderer>().sharedMaterial = MakeMaterial(new Color(0.68f, 0.68f, 0.68f));

            // 캐릭터 뒤 45도 추적 카메라(가까운 거리)에 맞춘 이름표 크기.
            piece.Label = MakeLabel(root, id, 0.1f, Color.white);
            piece.Label.transform.localPosition = new Vector3(0, isPlayer ? PlayerTargetHeight + 0.35f : 1.35f, 0);
            piece.Label.gameObject.AddComponent<FaceCamera>();
            // 09 §4: 인물 이름은 접근했을 때만 FieldHud가 이름 띠로 보인다. 판 위 상시 이름표는 끈다.
            piece.Label.gameObject.SetActive(false);
            return piece;
        }

        /// <summary>
        /// 08 얼굴 오브젝트: 말의 머리 자리에 성격(경찰은 유형)을 나타내는 물건을 둔다. 정식 모델이 없어 임시 도형(색은 오브젝트별 고정)으로 대신한다(TEST_TEMP).
        /// </summary>
        private void AttachFace(PieceView piece, string face)
        {
            if (string.IsNullOrEmpty(face)) return;
            var sheet = FaceSheets.Find(f => f != null && f.Face == face && f.Sheet != null);
            if (sheet != null)
            {
                // 사용자 제공 스프라이트(2026-12-01): 머리 자리에 카메라를 보는 그림을 띄우고 8프레임을 돌린다.
                var go = new GameObject("FaceObject_" + face);
                go.transform.SetParent(piece.transform.GetChild(0), false);
                // NPC·경찰 몸체 높이(약 0.8 m)에 맞춰 얼굴을 머리 위치로 올린다.
                // 사용자 지정 2026-12-04: 얼굴을 조금 더 위로(FaceRaise). 그 위에 이름 띠, 맨 위에 상태 아이콘이 온다(FieldHud).
                go.transform.localPosition = new Vector3(
                    0,
                    PieceTargetHeight * 0.65f + FaceSpriteSize * 0.25f + FaceSpriteGap * 0.5f + FaceRaise,
                    FaceSpriteSize * 0.3f);
                var sr = go.AddComponent<SpriteRenderer>();
                var frames = FaceFrames(sheet);
                sr.sprite = frames[0];
                go.AddComponent<FaceCamera>();
                var flip = go.AddComponent<FaceFlipbook>();
                flip.Frames = frames;
                flip.Fps = FaceSpriteFps;
                flip.Offset = GameSession.StableSeed("face-frame:" + piece.OccupantId) % Mathf.Max(1, frames.Length);
                return;
            }
            var head = VisualOnlyMeshFactory.Create(FaceShape(face));
            head.name = "FaceObject_" + face;
            head.transform.SetParent(piece.transform.GetChild(0), false);
            // 임시 도형 머리도 스프라이트와 같은 높이로 올려 몸체의 머리 위치에 맞춘다.
            head.transform.localPosition = new Vector3(0, PieceTargetHeight * 0.65f + 0.06f + FaceRaise, 0.12f);
            head.transform.localScale = Vector3.one * 0.22f;
            head.GetComponent<Renderer>().material = MakeMaterial(FaceColor(face));
            // 오브젝트 이름은 판 위에 띄우지 않는다(좁은 방에서 인물 이름표와 겹침). 말을 클릭한 행동 아이콘 창에 표시한다.
        }

        private readonly Dictionary<Texture2D, Sprite[]> _faceFrames = new Dictionary<Texture2D, Sprite[]>();

        /// <summary>가로 시트를 같은 폭 프레임으로 자른다(시트마다 한 번). 한 칸 폭이 FaceSpriteSize가 되게 픽셀당 단위를 정한다.</summary>
        private Sprite[] FaceFrames(FaceSheet sheet)
        {
            if (_faceFrames.TryGetValue(sheet.Sheet, out var cached)) return cached;
            var tex = sheet.Sheet;
            int n = Mathf.Max(1, sheet.Frames);
            float w = tex.width / (float)n;
            var frames = new Sprite[n];
            for (int i = 0; i < n; i++)
                frames[i] = Sprite.Create(tex, new Rect(i * w, 0, w, tex.height), new Vector2(0.5f, 0.5f), w / FaceSpriteSize);
            _faceFrames[tex] = frames;
            return frames;
        }

        private static PrimitiveType FaceShape(string face) => face switch
        {
            "눈알" or "조개껍데기" or "입" or "생선" => PrimitiveType.Sphere,
            "자물쇠" or "수첩" or "깨진 거울" or "철제 덫" => PrimitiveType.Cube,
            "한쪽만 촛농이 흘러내린 양초" or "자석" or "왕관" or "나침반" or "돋보기" => PrimitiveType.Cylinder,
            _ => PrimitiveType.Capsule
        };

        private static Color FaceColor(string face) =>
            Color.HSVToRGB((GameSession.StableSeed("face:" + face) % 360) / 360f, 0.55f, 0.9f);

        private static Bounds RenderBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        // ───────────────────────── 표시 ─────────────────────────

        /// <summary>플레이어 방·이동 가능한 방·사건 현장을 바닥 색으로 표시한다.</summary>
        /// <summary>코드로 생성한 벽은 충돌체를 추가하지 않으며, 이동·경로 판정은 렌더러 경계로 계산한다.</summary>
        /// <summary>
        /// 카메라가 벽 면 앞에서 멈출 여유(m). 메인 카메라의 근평면(0.3 m)보다 길게 두어,
        /// 벽에 붙은 카메라가 벽면을 잘라 화면이 깜빡이거나 벽 너머가 비치지 않게 한다(사용자 지정 2026-12-07: 카메라 끼임).
        /// </summary>
        public const float CameraWallPadding = 0.35f;

        public Vector3 ResolveCameraPosition(Vector3 focus, Vector3 desiredPosition, float padding = CameraWallPadding)
        {
            var walls = _house != null ? _house.Find("Walls") : null;
            if (walls == null) return desiredPosition;

            Vector3 delta = desiredPosition - focus;
            float length = delta.magnitude;
            if (length < 0.001f) return desiredPosition;

            float nearest = 1f;
            // 벽 FBX의 루트가 아닌 자식 메시 렌더러까지 검사해 카메라가 벽을 통과하지 않게 한다.
            foreach (var renderer in walls.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                // 벽 자체의 경계로 판정한다. 예전에는 여유만큼 키운 경계 안에 초점이 들어오면(벽에 바짝 붙어 걸으면)
                // 그 벽을 통째로 무시해, 카메라가 벽을 넘나들며 흔들리거나 벽 뒤에 박혔다.
                // 초점이 정말 벽 두께 안에 있을 때만 건너뛰고, 여유는 아래 safeT에서 벽 앞쪽으로 뺀다.
                Bounds bounds = renderer.bounds;
                if (bounds.Contains(focus)) continue;
                if (SegmentIntersectsBounds(focus, delta, bounds, out float hit) && hit > 0.001f && hit < nearest)
                    nearest = hit;
            }

            if (nearest >= 1f) return desiredPosition;
            float safeT = Mathf.Clamp01(nearest - padding / length);
            return focus + delta * safeT;
        }

        private static bool SegmentIntersectsBounds(Vector3 origin, Vector3 delta, Bounds bounds, out float enter)
        {
            float minT = 0f, maxT = 1f;
            Vector3 min = bounds.min, max = bounds.max;
            for (int axis = 0; axis < 3; axis++)
            {
                float o = axis == 0 ? origin.x : axis == 1 ? origin.y : origin.z;
                float d = axis == 0 ? delta.x : axis == 1 ? delta.y : delta.z;
                float lo = axis == 0 ? min.x : axis == 1 ? min.y : min.z;
                float hi = axis == 0 ? max.x : axis == 1 ? max.y : max.z;
                if (Mathf.Abs(d) < 0.00001f)
                {
                    if (o < lo || o > hi) { enter = 0f; return false; }
                    continue;
                }
                float a = (lo - o) / d, b = (hi - o) / d;
                if (a > b) { float swap = a; a = b; b = swap; }
                minT = Mathf.Max(minT, a);
                maxT = Mathf.Min(maxT, b);
                if (minT > maxT) { enter = 0f; return false; }
            }
            enter = minT;
            return maxT >= 0f && minT <= 1f;
        }

        public void HighlightRooms(GameSession s)
        {
            // 바닥에는 현재 방·이동 가능 구역을 구분하는 색을 덧씌우지 않는다.
            // 방 프리팹의 원본 재질과 텍스처, 임시 바닥의 기본 색만 유지한다.
            foreach (var pair in _floors)
            {
                if (pair.Value == null || HasRoomPrefab(pair.Key)) continue;
                pair.Value.material.color = _floorColors[pair.Key];
            }
            // 사건 현장 붉은 원판과 이동 가능 구역 색상 표시는 사용하지 않는다.
        }

        private static Font _worldTextFont;
        private static Material _worldTextMaterial;

        private Material WorldTextMaterial()
        {
            if (LabelFont == null) return null;
            if (_worldTextMaterial != null && _worldTextFont == LabelFont) return _worldTextMaterial;

            var shader = Shader.Find("CaseFileOmission/WorldTextDepth");
            if (shader == null) return LabelFont.material;

            _worldTextFont = LabelFont;
            _worldTextMaterial = new Material(LabelFont.material);
            _worldTextMaterial.shader = shader;
            _worldTextMaterial.mainTexture = LabelFont.material.mainTexture;
            if (_worldTextMaterial.HasProperty("_MainTex"))
                _worldTextMaterial.SetTexture("_MainTex", LabelFont.material.mainTexture);
            if (_worldTextMaterial.HasProperty("_Color"))
                _worldTextMaterial.SetColor("_Color", Color.white);
            _worldTextMaterial.renderQueue = 3000;
            return _worldTextMaterial;
        }

        public TextMesh MakeLabel(Transform parent, string text, float size, Color color)
        {
            var go = new GameObject("Label");
            go.transform.SetParent(parent, false);
            var tm = go.AddComponent<TextMesh>();
            tm.text = text;
            tm.font = LabelFont;
            tm.fontSize = 48;
            tm.characterSize = size * 0.2f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = color;

            // 기본 GUI/Text 셰이더는 UI처럼 깊이 검사를 무시할 수 있어 벽 뒤의 단서 글자도 보일 수 있다.
            // 월드용 셰이더는 ZTest LEqual을 사용해 벽·가구가 앞에 있으면 글자가 가려진다.
            var renderer = go.GetComponent<MeshRenderer>();
            var material = WorldTextMaterial();
            if (renderer != null && material != null) renderer.sharedMaterial = material;
            return tm;
        }

        private static Color FloorColor(string roomId) => roomId switch
        {
            HouseLayoutFactory.EntranceHall => new Color(0.55f, 0.50f, 0.45f),
            HouseLayoutFactory.Reception => new Color(0.50f, 0.36f, 0.30f),
            HouseLayoutFactory.Dining => new Color(0.46f, 0.40f, 0.30f),
            HouseLayoutFactory.Kitchen => new Color(0.62f, 0.62f, 0.58f),
            HouseLayoutFactory.PantryUtility => new Color(0.52f, 0.50f, 0.44f),
            HouseLayoutFactory.CorridorStairs => new Color(0.40f, 0.33f, 0.28f),
            HouseLayoutFactory.Bedroom => new Color(0.38f, 0.42f, 0.50f),
            HouseLayoutFactory.Study => new Color(0.30f, 0.38f, 0.32f),
            _ => Color.gray
        };

        private static Material _baseMaterial;

        private static Material _pictureBase;

        /// <summary>투명 배경 그림용 재질(알파 잘라내기). 종이 위에 그림만 찍힌 것처럼 보인다.</summary>
        private static Material PictureMaterial(Texture2D tex)
        {
            if (_pictureBase == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Transparent Cutout");
                _pictureBase = new Material(shader);
                if (_pictureBase.HasProperty("_AlphaClip"))
                {
                    _pictureBase.SetFloat("_AlphaClip", 1f);
                    _pictureBase.SetFloat("_Cutoff", 0.4f);
                    _pictureBase.EnableKeyword("_ALPHATEST_ON");
                    _pictureBase.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
                }
            }
            var m = new Material(_pictureBase) { mainTexture = tex };
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            return m;
        }

        public static Material MakeMaterial(Color color)
        {
            if (_baseMaterial == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                _baseMaterial = new Material(shader);
            }
            var m = new Material(_baseMaterial) { color = color };
            return m;
        }
    }

    /// <summary>떠 있는 그림을 천천히 위아래로 흔든다.</summary>
    public sealed class FloatBob : MonoBehaviour
    {
        public float Amplitude = 0.05f, Speed = 1.6f, Phase;
        private Vector3 _base;

        private void Start() => _base = transform.localPosition;

        private void Update() => transform.localPosition = _base + Vector3.up * (Mathf.Sin(Time.time * Speed + Phase) * Amplitude);
    }

    /// <summary>얼굴 오브젝트 스프라이트의 프레임을 일정 속도로 돌린다(인물마다 시작 프레임이 다르다).</summary>
    public sealed class FaceFlipbook : MonoBehaviour
    {
        public Sprite[] Frames;
        public float Fps = 8f;
        public int Offset;
        private SpriteRenderer _renderer;

        private void Awake() => _renderer = GetComponent<SpriteRenderer>();

        private void Update()
        {
            if (Frames == null || Frames.Length == 0 || _renderer == null) return;
            int i = ((int)(Time.time * Fps) + Offset) % Frames.Length;
            _renderer.sprite = Frames[i];
        }
    }

    /// <summary>라벨이 항상 카메라를 보게 한다.</summary>
    public sealed class FaceCamera : MonoBehaviour
    {
        /// <summary>메인 카메라 대신 바라볼 카메라(회의 무대 카메라가 켜져 있는 동안).</summary>
        public static Camera Override;

        private void LateUpdate()
        {
            var cam = Override != null && Override.isActiveAndEnabled ? Override : Camera.main;
            if (cam != null) transform.rotation = Quaternion.LookRotation(transform.position - cam.transform.position, cam.transform.up);
        }
    }
}
