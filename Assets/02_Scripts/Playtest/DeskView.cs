using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CaseFileOmission.Playtest
{
    public enum DeskObjectKind
    {
        Telephone,
        Computer,
        Report,
        CaseBoard,
        Typewriter,
        ToScene
    }

    /// <summary>책상 위 오브젝트 클릭 판정용 표식. 고정 ID(Kind)만 들고 있다.</summary>
    public sealed class DeskObjectMarker : MonoBehaviour
    {
        public DeskObjectKind Kind;
    }

    /// <summary>
    /// UI-003 메인 책상(09). 전화기·컴퓨터·보고서·사건보드와 최종 보고서용 타자기를 놓는다. 조사 현장·UI-404와는 다른 공간이다.
    /// 전화기는 보유 모델(Telephone 프리팹)을 그대로 쓰고, 나머지는 임시 도형이다. 외형을 바꿔도 표식(Kind)만 유지하면 된다.
    /// </summary>
    public sealed class DeskView : MonoBehaviour
    {
        public static readonly Vector3 DeskOrigin = new Vector3(60f, 0f, 0f);
        public static readonly Vector3 TelephoneLocalPosition = new Vector3(-1.05f, 0.79f, 0.05f);
        public static readonly Quaternion TelephoneLocalRotation = Quaternion.Euler(0, 180f, 0);
        public const float TelephoneScale = 0.38f;

        public Font LabelFont;
        [Tooltip("씬에 미리 놓은 전화기 프리팹 인스턴스(씬 빌더가 테스트 키를 끈 오버라이드로 배치). 비우면 TelephonePrefab으로 만든다.")]
        public GameObject Telephone;
        public GameObject TelephonePrefab;
        public GameObject CandlePrefab;
        [Tooltip("메인화면 배치 프리팹(Room_MainMenu). 있으면 임시 책상 대신 이 배치를 쓰고, 카메라는 프리팹의 MainMenuCamera 자리·화각을 쓴다.")]
        public GameObject RoomPrefab;
        [Tooltip("접혀 있다가 펼쳐지는 게임보드 FBX 모델.")]
        public GameObject FoldingGameBoardPrefab;
        [Tooltip("기존 GameBoard에 사용하던 머티리얼.")]
        public Material GameBoardMaterial;
        [Tooltip("FBX 안의 GameBoard_Unfold 애니메이션 클립.")]
        public AnimationClip GameBoardUnfoldClip;
        [Tooltip("접히는 판의 본을 구동할 FBX Avatar.")]
        public Avatar GameBoardAvatar;
        [Tooltip("실제 사건보드에 꽂을 3D 압정 프리팹(재질 포함, Assets/00_Art/00_Prefabs/MainMenu/Pushpin.prefab).")]
        public GameObject CaseBoardPinPrefab;
        public const string CaseBoardPinPrefabPath = "Assets/00_Art/00_Prefabs/MainMenu/Pushpin.prefab";
        [Tooltip("사건보드 버튼을 눌렀을 때 사용할 카메라. 비워 두면 '카메라', 'Camera', 'CaseBoardCamera' 이름으로 자동 탐색한다.")]
        public Camera CaseBoardCameraOverride;
        /// <summary>책상 위 타자기 모델. 최종 보고서 종이를 실제 확대 장면 안에 붙이는 기준점이다.</summary>
        public Transform Typewriter { get; private set; }
        /// <summary>메인 책상 위 실제 사건보드 모델.</summary>
        public Transform CaseBoard { get; private set; }
        public Transform CameraPose { get; private set; }
        /// <summary>책상 화면 카메라 세로 화각(프리팹 카메라 값). 프리팹이 없으면 null(기본 화각 유지).</summary>
        public float? CameraFov { get; private set; }
        private GameObject _ringIndicator;
        private readonly System.Collections.Generic.List<GameObject> _labels = new System.Collections.Generic.List<GameObject>();
        private GameObject _scaleOccluder, _scaleChainsOccluder;
        private bool _scaleWasActive, _scaleChainsWereActive, _boardOcclusionApplied;

        /// <summary>통화 중에는 책상 라벨을 숨긴다(통화 화면에 겹치지 않게).</summary>
        public void SetLabelsVisible(bool visible)
        {
            foreach (var label in _labels)
                if (label != null && label.activeSelf != visible) label.SetActive(visible);
        }

        public void Build(BoardView labels)
        {
            transform.position = DeskOrigin;
            if (RoomPrefab != null && BuildFromPrefab(labels)) return;

            // 프리팹이 없거나 로드에 실패한 경우에는 임시 책상 루트 자체를 종이 배치 기준으로 쓴다.
            _roomRoot = transform;
            var floor = VisualOnlyMeshFactory.Create(PrimitiveType.Cube);
            floor.name = "OfficeFloor";
            floor.transform.SetParent(transform, false);
            floor.transform.localScale = new Vector3(8, 0.1f, 6);
            floor.transform.localPosition = new Vector3(0, -0.05f, 0);
            floor.GetComponent<Renderer>().material = BoardView.MakeMaterial(new Color(0.22f, 0.18f, 0.15f));

            var desk = Box("Desk", new Vector3(0, 0.75f, 0), new Vector3(3.2f, 0.08f, 1.6f), new Color(0.36f, 0.22f, 0.13f));
            for (int i = 0; i < 4; i++)
            {
                float x = i % 2 == 0 ? -1.5f : 1.5f, z = i < 2 ? -0.7f : 0.7f;
                Box("Leg" + i, new Vector3(x, 0.37f, z), new Vector3(0.08f, 0.74f, 0.08f), new Color(0.3f, 0.18f, 0.1f));
            }

            if (Telephone == null && TelephonePrefab != null)
            {
                Telephone = Instantiate(TelephonePrefab, transform);
                Telephone.name = "Telephone";
                Telephone.transform.localPosition = TelephoneLocalPosition;
                Telephone.transform.localRotation = TelephoneLocalRotation;
                Telephone.transform.localScale = Vector3.one * TelephoneScale;
            }
            if (Telephone != null) AddMarker(Telephone, DeskObjectKind.Telephone);

            var monitor = Box("Computer", new Vector3(0.1f, 1.08f, 0.45f), new Vector3(0.9f, 0.6f, 0.08f), new Color(0.12f, 0.13f, 0.14f));
            Box("ComputerScreen", new Vector3(0.1f, 1.08f, 0.40f), new Vector3(0.8f, 0.5f, 0.01f), new Color(0.15f, 0.35f, 0.25f)).transform.SetParent(monitor.transform, true);
            Box("ComputerBase", new Vector3(0.1f, 0.83f, 0.45f), new Vector3(0.4f, 0.08f, 0.3f), new Color(0.12f, 0.13f, 0.14f));
            AddMarker(monitor, DeskObjectKind.Computer);

            var report = Box("ReportFolder", new Vector3(0.95f, 0.81f, -0.25f), new Vector3(0.45f, 0.04f, 0.6f), new Color(0.75f, 0.62f, 0.38f));
            AddMarker(report, DeskObjectKind.Report);

            var typewriter = Box("Typewriter", new Vector3(-0.2f, 0.88f, -0.35f), new Vector3(0.6f, 0.2f, 0.4f), new Color(0.1f, 0.1f, 0.1f));
            Typewriter = typewriter.transform;
            AddMarker(typewriter, DeskObjectKind.Typewriter);

            var board = Box("CaseBoard", new Vector3(0, 1.9f, 1.6f), new Vector3(2.6f, 1.4f, 0.06f), new Color(0.62f, 0.45f, 0.28f));
            CaseBoard = board.transform;
            AddMarker(board, DeskObjectKind.CaseBoard);

            var door = Box("OfficeDoor_ToScene", new Vector3(3.2f, 1.0f, 0.8f), new Vector3(0.1f, 2.0f, 1.0f), new Color(0.3f, 0.2f, 0.15f));
            AddMarker(door, DeskObjectKind.ToScene);

            if (CandlePrefab != null)
            {
                var candle = Instantiate(CandlePrefab, transform);
                candle.transform.localPosition = new Vector3(1.3f, 0.79f, 0.5f);
                candle.transform.localScale = Vector3.one * 1.5f;
            }

            Label(labels, "전화기", new Vector3(-1.05f, 1.35f, 0.05f));
            Label(labels, "컴퓨터", new Vector3(0.1f, 1.48f, 0.45f));
            Label(labels, "의뢰 보고서", new Vector3(0.95f, 0.95f, -0.25f));
            Label(labels, "타자기(최종 보고서)", new Vector3(-0.2f, 1.1f, -0.35f));
            Label(labels, "사건보드", new Vector3(0, 2.75f, 1.55f));
            Label(labels, "현장으로", new Vector3(3.1f, 2.2f, 0.8f));

            MakeRingIndicator(transform.TransformPoint(new Vector3(-1.05f, 1.6f, 0.05f)), 0.14f);

            var light = new GameObject("DeskLight").AddComponent<Light>();
            light.transform.SetParent(transform, false);
            light.type = LightType.Point;
            light.range = 8f;
            light.intensity = 3f;
            light.color = new Color(1f, 0.88f, 0.7f);
            light.transform.localPosition = new Vector3(0, 2.6f, -0.5f);

            CameraPose = new GameObject("DeskCameraPose").transform;
            CameraPose.SetParent(transform, false);
            CameraPose.localPosition = new Vector3(0, 2.45f, -2.6f);
            CameraPose.localRotation = Quaternion.Euler(24f, 0, 0);
        }

        /// <summary>
        /// 메인화면 배치 프리팹(Blender 카메라 구도대로 만든 Room_MainMenu)으로 책상을 꾸민다. 클릭 대상은 프리팹 안 물건에 표식을 붙인다:
        /// 컴퓨터(MainScreen_Computer)·타자기(Typewriter)·보고서 뭉치(DocumentStack)·사건보드(CaseBoard).
        /// 전화기는 씬에 놓인 전화기(테스트 키를 끈 인스턴스)를 프리팹 전화기 자리로 옮기고 프리팹 쪽은 숨긴다.
        /// 「현장으로」 문은 프리팹에 없어 화면 왼쪽 버튼(현장으로 이동)을 쓴다. 필요한 물건이 없으면 false(임시 책상으로 되돌림).
        /// </summary>
        private bool BuildFromPrefab(BoardView labels)
        {
            // 씬에 미리 놓아 둔 배치(편집 화면에서 조명·배치를 보고 고칠 수 있게)가 있으면 그것을 쓰고, 없으면 만든다.
            var placed = transform.Find("MainMenu_" + RoomPrefab.name);
            var room = placed != null ? placed.gameObject : Instantiate(RoomPrefab, transform);
            room.name = "MainMenu_" + RoomPrefab.name;
            room.transform.localPosition = Vector3.zero;
            room.transform.localRotation = Quaternion.identity;
            _roomRoot = room.transform;

            Transform Find(string n) => room.transform.Find(n);
            Transform FindInChildren(string n) => room.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(t => t != null && string.Equals(t.name, n, StringComparison.OrdinalIgnoreCase));
            var cam = Find("MainMenuCamera");
            if (cam == null) { Destroy(room); return false; }

            CameraPose = new GameObject("DeskCameraPose").transform;
            CameraPose.SetParent(transform, false);
            CameraPose.SetPositionAndRotation(cam.position, cam.rotation);
            var camComp = cam.GetComponent<Camera>();
            if (camComp != null) { CameraFov = camComp.fieldOfView; camComp.enabled = false; }
            var listener = cam.GetComponent<AudioListener>();
            if (listener != null) listener.enabled = false;

            // 기존 GameBoard를 접이식 FBX로 교체한다. 프리팹에서 빠졌다면 책상 위 기본 위치에 복구한다.
            EnsureFoldingBoardAssets();
            var gameBoard = EnsureDeskGameBoard(room.transform);
            ReplaceGameBoardModel(gameBoard);

            // 전화기: 씬 인스턴스를 프리팹 전화기 자리로.
            var prefabPhone = Find("Telephone");
            if (prefabPhone != null)
            {
                if (Telephone != null)
                {
                    Telephone.transform.SetPositionAndRotation(prefabPhone.position, prefabPhone.rotation);
                    Telephone.transform.localScale = prefabPhone.lossyScale;
                    prefabPhone.gameObject.SetActive(false);
                }
                else Telephone = prefabPhone.gameObject;
            }
            if (Telephone != null) { AddMarker(Telephone, DeskObjectKind.Telephone); LabelAbove(labels, "전화기", Telephone); }

            void Mark(string child, DeskObjectKind kind, string label)
            {
                var t = Find(child);
                if (t == null) return;
                AddMarker(t.gameObject, kind);
                _markerObjects[kind] = t.gameObject;
                if (kind == DeskObjectKind.Typewriter) Typewriter = t;
                if (kind == DeskObjectKind.CaseBoard) CaseBoard = t;
                LabelAbove(labels, label, t.gameObject);
            }
            Mark("MainScreen_Computer", DeskObjectKind.Computer, "컴퓨터");
            Mark("Typewriter", DeskObjectKind.Typewriter, "타자기(최종 보고서)");
            Mark("DocumentStack", DeskObjectKind.Report, "의뢰 보고서");
            Mark("CaseBoard", DeskObjectKind.CaseBoard, "사건보드");
            // 보드 확대 시 시야를 가리는 저울과 체인을 잠시 숨겼다가 돌아올 때 복구한다.
            // Scale와 ScaleChains는 프리팹 안의 중간 GameObject 아래에 있으므로 전체 하위 계층에서 각각 찾는다.
            // 부모 묶음을 비활성화하지 않아 주변 장식과 다른 모델에는 영향을 주지 않는다.
            _scaleOccluder = FindInChildren("Scale") != null ? FindInChildren("Scale").gameObject : null;
            _scaleChainsOccluder = FindInChildren("ScaleChains") != null ? FindInChildren("ScaleChains").gameObject : null;
            // 임시 버튼 목록을 없애며(사용자 지정 2026-12-01) 현장 이동은 게임보드를 눌러서 한다.
            Mark("GameBoard", DeskObjectKind.ToScene, "현장으로");
            RefreshBoardTop();

            if (Telephone != null)
            {
                MakeRingIndicator(Top(Telephone) + Vector3.up * 0.3f, 0.22f);
            }
            return true;
        }

        /// <summary>메인 책상 프리팹에서 게임보드가 누락되었거나 비활성화된 경우 복구한다.</summary>
        private Transform EnsureDeskGameBoard(Transform roomRoot)
        {
            if (roomRoot == null) return null;

            var existing = roomRoot.Find("GameBoard");
            if (existing != null)
            {
                if (!existing.gameObject.activeSelf) existing.gameObject.SetActive(true);
                return existing;
            }

            if (FoldingGameBoardPrefab == null)
            {
                Debug.LogWarning("[P0] 책상 위 GameBoard가 없고 접이식 보드 프리팹도 찾지 못했습니다.");
                return null;
            }

            var restored = Instantiate(FoldingGameBoardPrefab, roomRoot, false);
            restored.name = "GameBoard";
            // Room_MainMenu의 책상 상판에 놓이던 기존 GameBoard 좌표를 복원한다.
            restored.transform.localPosition = new Vector3(10.3169f, 1.722f, -2.88f);
            restored.transform.localRotation = Quaternion.Euler(0f, 5.49f, 0f);
            restored.transform.localScale = new Vector3(1.147f, 1f, 1.001f);
            Debug.Log("[P0] 책상 프리팹에서 빠진 GameBoard를 책상 위 기본 위치에 복구했습니다.");
            return restored.transform;
        }

        private GameObject _foldingBoardRoot;
        // 보드 전체를 움직이는 루트 Transform은 펼침 애니메이션 중 고정한다.
        // 판·힌지·본 등 자식 Transform의 애니메이션만 재생되게 한다.
        private Vector3 _foldingBoardLocalPosition;
        private Quaternion _foldingBoardLocalRotation;
        private Vector3 _foldingBoardLocalScale;
        private bool _foldingBoardRootPoseCaptured;

        // 새 FBX 펼침 클립은 기존 프리팹의 GameBoard_Rig 기준값과 다른 TRS를 기록하고 있다.
        // 루트 GameObject만 고정하면 리그 전체가 클립의 잘못된 기준 위치로 이동하므로 리그도 따로 고정한다.
        private Transform _foldingBoardRigRoot;
        private Vector3 _foldingBoardRigLocalPosition;
        private Quaternion _foldingBoardRigLocalRotation;
        private Vector3 _foldingBoardRigLocalScale;
        private bool _foldingBoardRigPoseCaptured;

        private Animator _foldingBoardAnimator;
        private bool _foldingBoardAnimationReady;
        private bool _foldingBoardIsUnfolded;
        private bool _foldingBoardIsUnfolding;

        public bool HasGameBoardUnfoldAnimation => _foldingBoardAnimationReady && GameBoardUnfoldClip != null;
        public bool IsGameBoardUnfolding => _foldingBoardIsUnfolding;
        public bool IsGameBoardUnfolded => _foldingBoardIsUnfolded;
        public float GameBoardUnfoldDuration => HasGameBoardUnfoldAnimation ? GameBoardUnfoldClip.length : 0f;

        private void EnsureFoldingBoardAssets()
        {
#if UNITY_EDITOR
            const string modelPath = "Assets/00_Art/03_Models/MainMenu/모델링_로우폴리제작중_전화기완료.fbx";
            if (FoldingGameBoardPrefab == null)
                FoldingGameBoardPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (GameBoardMaterial == null)
                GameBoardMaterial = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/00_Art/01_Materials/MainMenu/M_GameBoard.mat");
            var assets = UnityEditor.AssetDatabase.LoadAllAssetsAtPath(modelPath);
            if (GameBoardUnfoldClip == null)
                GameBoardUnfoldClip = assets.OfType<AnimationClip>().FirstOrDefault(a => a != null && a.name.IndexOf("Unfold", StringComparison.OrdinalIgnoreCase) >= 0);
            if (GameBoardAvatar == null)
                GameBoardAvatar = assets.OfType<Avatar>().FirstOrDefault(a => a != null);
#endif
        }

        private GameObject ReplaceGameBoardModel(Transform existing)
        {
            if (existing == null) return null;

            // 프리팹에 이미 교체된 리그가 있으면 그대로 사용한다. 기존 정적 GameBoard에는 보통 Animator·SkinnedMeshRenderer가 없다.
            bool alreadyRigged = existing.GetComponentInChildren<Animator>(true) != null
                || existing.GetComponentInChildren<SkinnedMeshRenderer>(true) != null;
            if (alreadyRigged)
            {
                ApplyGameBoardMaterial(existing.gameObject);
                InitializeGameBoardAnimation(existing.gameObject);
                _foldingBoardRoot = existing.gameObject;
                return existing.gameObject;
            }

            if (FoldingGameBoardPrefab == null)
            {
                Debug.LogWarning("[P0] 접이식 게임보드 FBX를 찾지 못해 기존 GameBoard를 유지합니다.");
                return existing.gameObject;
            }

            // 애니메이션 클립이 누락되었더라도 새 리그를 교체해 두고, 재생 여부는 HasGameBoardUnfoldAnimation으로 판단한다.
            // FBX 계층을 그대로 보존해야 클립 안의 본 경로가 유지된다.
            var parent = existing.parent;
            var position = existing.localPosition;
            var rotation = existing.localRotation;
            var scale = existing.localScale;
            // Destroy는 프레임 끝에 처리되므로 이름을 먼저 바꿔 새 GameBoard를 클릭 대상으로 찾게 한다.
            existing.name = "GameBoard_Legacy";
            existing.gameObject.SetActive(false);
            var replacement = Instantiate(FoldingGameBoardPrefab, parent, false);
            replacement.name = "GameBoard";
            replacement.transform.localPosition = position;
            replacement.transform.localRotation = rotation;
            replacement.transform.localScale = scale;

            ApplyGameBoardMaterial(replacement);
            InitializeGameBoardAnimation(replacement);
            _foldingBoardRoot = replacement;
            Destroy(existing.gameObject);
            return replacement;
        }

        private void ApplyGameBoardMaterial(GameObject model)
        {
            if (model == null || GameBoardMaterial == null) return;
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++) materials[i] = GameBoardMaterial;
                renderer.sharedMaterials = materials;
            }
        }

        private void InitializeGameBoardAnimation(GameObject model)
        {
            if (model == null) return;

            _foldingBoardRoot = model;
            CaptureFoldingBoardRootPose();
            _foldingBoardAnimator = model.GetComponent<Animator>();
            if (_foldingBoardAnimator == null) _foldingBoardAnimator = model.AddComponent<Animator>();
            _foldingBoardAnimator.avatar = GameBoardAvatar;
            _foldingBoardAnimator.applyRootMotion = false;
            _foldingBoardAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            // 씬 시작 시 FBX 애니메이션의 첫 프레임을 미리 평가하지 않는다.
            // 이 클립에는 보드의 가시 상태까지 들어 있으므로, 시작 프레임 평가가
            // 프리팹에서는 보이던 보드를 플레이 진입과 동시에 숨길 수 있다.
            // 실제 펼치기 입력을 받았을 때만 클립을 샘플링한다.
            _foldingBoardAnimationReady = GameBoardUnfoldClip != null && GameBoardUnfoldClip.length > 0f;
            _foldingBoardIsUnfolded = false;
            _foldingBoardIsUnfolding = false;

            RestoreGameBoardHierarchyVisibility();
        }

        /// <summary>책상 위에 놓인 사건보드 루트의 초기 위치·회전·크기를 저장한다.</summary>
        private void CaptureFoldingBoardRootPose()
        {
            if (_foldingBoardRoot == null) return;

            var root = _foldingBoardRoot.transform;
            _foldingBoardLocalPosition = root.localPosition;
            _foldingBoardLocalRotation = root.localRotation;
            _foldingBoardLocalScale = root.localScale;
            _foldingBoardRootPoseCaptured = true;

            // Animator는 GameBoard_Rig 아래의 접이판 본들을 움직여야 한다.
            // 단, 이 리그의 위치·회전·크기는 현재 책상에 배치된 기존 보드의 값으로 유지한다.
            _foldingBoardRigRoot = root.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(t => t != root
                    && string.Equals(t.name, "GameBoard_Rig", StringComparison.Ordinal));
            _foldingBoardRigPoseCaptured = _foldingBoardRigRoot != null;
            if (_foldingBoardRigPoseCaptured)
            {
                _foldingBoardRigLocalPosition = _foldingBoardRigRoot.localPosition;
                _foldingBoardRigLocalRotation = _foldingBoardRigRoot.localRotation;
                _foldingBoardRigLocalScale = _foldingBoardRigRoot.localScale;
            }
            else
            {
                Debug.LogError("[GameBoard] GameBoard_Rig를 찾지 못해 리그 위치 고정을 적용할 수 없습니다.", _foldingBoardRoot);
            }
        }

        /// <summary>
        /// 애니메이션 클립에 루트 이동 키가 있더라도 보드 전체와 리그 기준점은 책상 위 제자리에 유지한다.
        /// Fold_Top / Fold_Left_Top / Fold_Left_Bottom 본의 회전 애니메이션은 계속 재생된다.
        /// </summary>
        private void RestoreFoldingBoardRootPose()
        {
            if (!_foldingBoardRootPoseCaptured || _foldingBoardRoot == null) return;

            var root = _foldingBoardRoot.transform;
            if ((root.localPosition - _foldingBoardLocalPosition).sqrMagnitude > 0.0000001f)
                root.localPosition = _foldingBoardLocalPosition;
            if (Quaternion.Angle(root.localRotation, _foldingBoardLocalRotation) > 0.001f)
                root.localRotation = _foldingBoardLocalRotation;
            if ((root.localScale - _foldingBoardLocalScale).sqrMagnitude > 0.0000001f)
                root.localScale = _foldingBoardLocalScale;

            // 펼침 클립에 들어 있는 GameBoard_Rig의 다른 오프셋·스케일을 프레임마다 되돌린다.
            // 리그 자식의 접이판 본은 건드리지 않으므로 실제 펼침 동작은 유지된다.
            if (_foldingBoardRigPoseCaptured && _foldingBoardRigRoot != null)
            {
                if ((_foldingBoardRigRoot.localPosition - _foldingBoardRigLocalPosition).sqrMagnitude > 0.0000001f)
                    _foldingBoardRigRoot.localPosition = _foldingBoardRigLocalPosition;
                if (Quaternion.Angle(_foldingBoardRigRoot.localRotation, _foldingBoardRigLocalRotation) > 0.001f)
                    _foldingBoardRigRoot.localRotation = _foldingBoardRigLocalRotation;
                if ((_foldingBoardRigRoot.localScale - _foldingBoardRigLocalScale).sqrMagnitude > 0.0000001f)
                    _foldingBoardRigRoot.localScale = _foldingBoardRigLocalScale;
            }
        }

        /// <summary>
        /// 펼침 클립의 time 지점 자세를 보드에 바로 적용한다.
        /// PlayableGraph로 재생하면 마지막 Evaluate가 반영되지 않아 접이판이 중간 각도에서 멈췄으므로,
        /// 매 프레임 직접 샘플링해 끝 자세까지 확실히 맞춘다.
        /// </summary>
        private void SampleGameBoardPose(float time)
        {
            if (!_foldingBoardAnimationReady || GameBoardUnfoldClip == null || _foldingBoardRoot == null) return;
            GameBoardUnfoldClip.SampleAnimation(_foldingBoardRoot, Mathf.Clamp(time, 0f, GameBoardUnfoldClip.length));
            RestoreFoldingBoardRootPose();
            RestoreGameBoardHierarchyVisibility();
        }

        /// <summary>게임보드를 접힌 시작 포즈로 되돌린다. 메인화면으로 복귀할 때 호출한다.</summary>
        public void ResetGameBoardFoldedPose()
        {
            if (!_foldingBoardAnimationReady) return;

            // 한 번도 펼치지 않은 보드는 프리팹 자세 그대로 둔다(시작 프레임 평가가 보드를 숨기는 문제 방지).
            if (_foldingBoardIsUnfolded || _foldingBoardIsUnfolding)
                SampleGameBoardPose(0f);
            RestoreFoldingBoardRootPose();
            RestoreGameBoardHierarchyVisibility();

            _foldingBoardIsUnfolded = false;
            _foldingBoardIsUnfolding = false;
            RefreshBoardTop();
        }

        /// <summary>
        /// FBX 클립에 하위 오브젝트의 m_IsActive/Renderer.enabled 키가 있어도
        /// 게임보드의 모든 시각 파트를 표시 상태로 유지한다.
        /// </summary>
        private void RestoreGameBoardHierarchyVisibility()
        {
            if (_foldingBoardRoot == null) return;
            if (!_foldingBoardRoot.activeSelf)
                _foldingBoardRoot.SetActive(true);

            // GetComponentsInChildren(true)는 비활성 자식도 반환한다. 부모부터 활성화해 보드 파츠가 계층째 사라지지 않게 한다.
            foreach (var child in _foldingBoardRoot.GetComponentsInChildren<Transform>(true))
                if (child != null && !child.gameObject.activeSelf)
                    child.gameObject.SetActive(true);

            foreach (var renderer in _foldingBoardRoot.GetComponentsInChildren<Renderer>(true))
                if (renderer != null && !renderer.enabled)
                    renderer.enabled = true;
        }

        /// <summary>가져온 FBX의 GameBoard_Unfold 클립을 처음부터 재생한다.</summary>
        public System.Collections.IEnumerator PlayGameBoardUnfold()
        {
            if (!HasGameBoardUnfoldAnimation || _foldingBoardRoot == null) yield break;
            _foldingBoardIsUnfolded = false;
            _foldingBoardIsUnfolding = true;

            float duration = Mathf.Max(0.05f, GameBoardUnfoldClip.length);
            for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
            {
                // 샘플링 뒤 보드 루트·리그 기준점과 전 계층 표시 상태를 함께 복구한다.
                SampleGameBoardPose(elapsed);
                yield return null;
            }

            // 마지막 프레임은 클립 끝 자세로 정확히 맞춘다.
            SampleGameBoardPose(duration);
            _foldingBoardIsUnfolding = false;
            _foldingBoardIsUnfolded = true;
            RefreshBoardTop();
        }

        /// <summary>현재 접이식 보드 자세에 맞춰 윗면 가운데와 크기를 다시 계산한다.</summary>
        public void RefreshBoardTop()
        {
            if (!_markerObjects.TryGetValue(DeskObjectKind.ToScene, out var board) || board == null) return;
            RestoreGameBoardHierarchyVisibility();
            var renderers = board.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;
            var bounds = PosedBounds(renderers[0]);
            foreach (var renderer in renderers) bounds.Encapsulate(PosedBounds(renderer));
            _boardTopLocal = transform.InverseTransformPoint(new Vector3(bounds.center.x, bounds.max.y, bounds.center.z));
            // bounds는 월드 크기이므로, 보드가 맵 생성 중 확대되어 있어도 원래 책상 크기를 유지한다.
            float scaleX = Mathf.Max(0.0001f, Mathf.Abs(transform.lossyScale.x));
            float scaleZ = Mathf.Max(0.0001f, Mathf.Abs(transform.lossyScale.z));
            _boardSize = Mathf.Min(bounds.size.x / scaleX, bounds.size.z / scaleZ);
        }

        private UnityEngine.Mesh _bakedBoardMesh;

        /// <summary>
        /// 렌더러의 현재 자세 경계. SkinnedMeshRenderer.bounds는 접힌 기본 자세 크기에 머물러
        /// 펼친 보드 크기(약 2배)를 반영하지 못하므로, 스키닝 결과를 구워 실제 꼭짓점으로 계산한다.
        /// </summary>
        private Bounds PosedBounds(Renderer renderer)
        {
            if (!(renderer is SkinnedMeshRenderer skinned) || skinned.sharedMesh == null) return renderer.bounds;
            if (_bakedBoardMesh == null) _bakedBoardMesh = new UnityEngine.Mesh();
            skinned.BakeMesh(_bakedBoardMesh, true);
            var vertices = _bakedBoardMesh.vertices;
            if (vertices.Length == 0) return renderer.bounds;
            var t = skinned.transform;
            var result = new Bounds(t.TransformPoint(vertices[0]), Vector3.zero);
            foreach (var v in vertices) result.Encapsulate(t.TransformPoint(v));
            return result;
        }

        // 펼침 클립 샘플링 뒤에도 애니메이션 시스템이 프레임 후반에 루트를 옮길 수 있으므로,
        // LateUpdate에서 루트 자세와 렌더러 표시를 한 번 더 복구한다.
        private void LateUpdate()
        {
            if (!_foldingBoardIsUnfolding) return;
            // 애니메이션 시스템이 프레임 후반에 루트를 옮겨도 카메라 이동 없이 보드 제자리 유지.
            RestoreFoldingBoardRootPose();
            RestoreGameBoardHierarchyVisibility();
        }

        private Transform _roomRoot;
        private Transform _typewriterCameraPose;
        private float? _typewriterCameraFov;
        private Camera _caseBoardFocusCamera;
        private bool _caseBoardCameraActive;
        private MainCameraSnapshot _mainCameraBeforeCaseBoard;
        private string _mainUrpCameraDataBeforeCaseBoard;
        private bool _mainHadUrpCameraDataBeforeCaseBoard;
        private readonly System.Collections.Generic.Dictionary<DeskObjectKind, GameObject> _markerObjects = new System.Collections.Generic.Dictionary<DeskObjectKind, GameObject>();

        /// <summary>메인 카메라의 원래 렌더링 설정과 위치를 사건보드 화면에서 복귀할 때 복구한다.</summary>
        private sealed class MainCameraSnapshot
        {
            private readonly Vector3 _position;
            private readonly Quaternion _rotation;
            private readonly bool _enabled;
            private readonly CameraClearFlags _clearFlags;
            private readonly Color _backgroundColor;
            private readonly int _cullingMask;
            private readonly int _eventMask;
            private readonly bool _orthographic;
            private readonly float _orthographicSize;
            private readonly float _fieldOfView;
            private readonly float _nearClipPlane;
            private readonly float _farClipPlane;
            private readonly Rect _rect;
            private readonly float _depth;
            private readonly RenderingPath _renderingPath;
            private readonly bool _useOcclusionCulling;
            private readonly bool _allowHDR;
            private readonly bool _allowMSAA;
            private readonly bool _allowDynamicResolution;
            private readonly bool _forceIntoRenderTexture;
            private readonly int _targetDisplay;
            private readonly RenderTexture _targetTexture;
            private readonly StereoTargetEyeMask _stereoTargetEye;
            private readonly bool _layerCullSpherical;
            private readonly float[] _layerCullDistances;
            private readonly UnityEngine.Rendering.OpaqueSortMode _opaqueSortMode;
            private readonly TransparencySortMode _transparencySortMode;
            private readonly Vector3 _transparencySortAxis;
            private readonly bool _usePhysicalProperties;
            private readonly Vector2 _sensorSize;
            private readonly Vector2 _lensShift;
            private readonly float _focalLength;
            private readonly float _focusDistance;
            private readonly float _aperture;
            private readonly int _iso;
            private readonly float _shutterSpeed;
            private readonly int _bladeCount;
            private readonly Vector2 _curvature;
            private readonly float _barrelClipping;
            private readonly float _anamorphism;

            public MainCameraSnapshot(Camera camera)
            {
                _position = camera.transform.position;
                _rotation = camera.transform.rotation;
                _enabled = camera.enabled;
                _clearFlags = camera.clearFlags;
                _backgroundColor = camera.backgroundColor;
                _cullingMask = camera.cullingMask;
                _eventMask = camera.eventMask;
                _orthographic = camera.orthographic;
                _orthographicSize = camera.orthographicSize;
                _fieldOfView = camera.fieldOfView;
                _nearClipPlane = camera.nearClipPlane;
                _farClipPlane = camera.farClipPlane;
                _rect = camera.rect;
                _depth = camera.depth;
                _renderingPath = camera.renderingPath;
                _useOcclusionCulling = camera.useOcclusionCulling;
                _allowHDR = camera.allowHDR;
                _allowMSAA = camera.allowMSAA;
                _allowDynamicResolution = camera.allowDynamicResolution;
                _forceIntoRenderTexture = camera.forceIntoRenderTexture;
                _targetDisplay = camera.targetDisplay;
                _targetTexture = camera.targetTexture;
                _stereoTargetEye = camera.stereoTargetEye;
                _layerCullSpherical = camera.layerCullSpherical;
                _layerCullDistances = camera.layerCullDistances;
                _opaqueSortMode = camera.opaqueSortMode;
                _transparencySortMode = camera.transparencySortMode;
                _transparencySortAxis = camera.transparencySortAxis;
                _usePhysicalProperties = camera.usePhysicalProperties;
                _sensorSize = camera.sensorSize;
                _lensShift = camera.lensShift;
                _focalLength = camera.focalLength;
                _focusDistance = camera.focusDistance;
                _aperture = camera.aperture;
                _iso = camera.iso;
                _shutterSpeed = camera.shutterSpeed;
                _bladeCount = camera.bladeCount;
                _curvature = camera.curvature;
                _barrelClipping = camera.barrelClipping;
                _anamorphism = camera.anamorphism;
            }

            public void Restore(Camera camera)
            {
                if (camera == null) return;
                camera.clearFlags = _clearFlags;
                camera.backgroundColor = _backgroundColor;
                camera.cullingMask = _cullingMask;
                camera.eventMask = _eventMask;
                camera.orthographic = _orthographic;
                camera.orthographicSize = _orthographicSize;
                camera.fieldOfView = _fieldOfView;
                camera.nearClipPlane = _nearClipPlane;
                camera.farClipPlane = _farClipPlane;
                camera.rect = _rect;
                camera.depth = _depth;
                camera.renderingPath = _renderingPath;
                camera.useOcclusionCulling = _useOcclusionCulling;
                camera.allowHDR = _allowHDR;
                camera.allowMSAA = _allowMSAA;
                camera.allowDynamicResolution = _allowDynamicResolution;
                camera.forceIntoRenderTexture = _forceIntoRenderTexture;
                camera.targetDisplay = _targetDisplay;
                camera.targetTexture = _targetTexture;
                camera.stereoTargetEye = _stereoTargetEye;
                camera.layerCullSpherical = _layerCullSpherical;
                camera.layerCullDistances = _layerCullDistances;
                camera.opaqueSortMode = _opaqueSortMode;
                camera.transparencySortMode = _transparencySortMode;
                camera.transparencySortAxis = _transparencySortAxis;
                camera.usePhysicalProperties = _usePhysicalProperties;
                camera.sensorSize = _sensorSize;
                camera.lensShift = _lensShift;
                camera.focalLength = _focalLength;
                camera.focusDistance = _focusDistance;
                camera.aperture = _aperture;
                camera.iso = _iso;
                camera.shutterSpeed = _shutterSpeed;
                camera.bladeCount = _bladeCount;
                camera.curvature = _curvature;
                camera.barrelClipping = _barrelClipping;
                camera.anamorphism = _anamorphism;
                camera.transform.SetPositionAndRotation(_position, _rotation);
                camera.enabled = _enabled;
            }
        }

        /// <summary>사건보드 확대에 실제로 사용할 씬 카메라(게임 시작 시 이름이 '카메라'인 카메라).</summary>
        public Camera CaseBoardFocusCamera => _caseBoardFocusCamera;
        public bool IsCaseBoardFocusCameraActive => _caseBoardCameraActive;

        /// <summary>
        /// 물건을 눌렀을 때 화면이 돌아갈 구도(Room_MainMenu 기준 좌표). Blender 확인용 카메라 Check_Computer·Check_Telephone·Check_Typewriter를
        /// Unity 좌표(-x, z, -y)로 옮긴 값이다(메인 카메라 Camera도 같은 변환으로 MainMenuCamera와 일치함을 확인). 화각은 세로 화각(16:9).
        /// </summary>
        private static readonly (DeskObjectKind kind, Vector3 pos, Vector3 fwd, Vector3 up, float fov)[] FocusCameras =
        {
            (DeskObjectKind.Computer, new Vector3(10.1166f, 2.8726f, -1.6849f), new Vector3(-0.7505f, -0.2203f, -0.6231f), new Vector3(-0.1695f, 0.9754f, -0.1407f), 45.75f),
            (DeskObjectKind.Telephone, new Vector3(10.7551f, 2.5587f, -1.0294f), new Vector3(0.2967f, -0.1001f, -0.9497f), new Vector3(0.0298f, 0.9950f, -0.0955f), 37.30f),
            (DeskObjectKind.Typewriter, new Vector3(10.1502f, 2.6611f, -0.8437f), new Vector3(0.6777f, -0.0683f, -0.7322f), new Vector3(0.0464f, 0.9977f, -0.0502f), 22.90f),
        };

        /// <summary>
        /// 이름이 '카메라'인 카메라는 사건보드 화면에서 실제 렌더링 카메라로 사용한다.
        /// 최종 보고서용 보조 카메라는 기존처럼 위치·회전·화각만 구도 기준으로 저장한다.
        /// 두 카메라 모두 평상시에는 비활성화해 메인 화면을 덮어 그리지 않게 한다.
        /// </summary>
        /// <summary>카메라 정면과 대상 방향 사이 각도(도). 대상이 없으면 180.</summary>
        private static float AimAngle(Camera camera, Transform target)
        {
            if (camera == null || target == null) return 180f;
            Vector3 center = target.position;
            var renderers = target.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length > 0)
            {
                var bounds = renderers[0].bounds;
                foreach (var r in renderers) bounds.Encapsulate(r.bounds);
                center = bounds.center;
            }
            return Vector3.Angle(camera.transform.forward, center - camera.transform.position);
        }

        public void CaptureTypewriterFocusCamera(Camera mainCamera)
        {
            _typewriterCameraPose = null;
            _typewriterCameraFov = null;
            _caseBoardFocusCamera = null;
            _caseBoardCameraActive = false;

            var cameras = UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Include)
                .Where(c => c != null
                    && c != mainCamera
                    && c.gameObject.scene.IsValid()
                    && c.gameObject.scene.isLoaded
                    && !string.Equals(c.name, "MainMenuCamera", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            // 인스펙터에 지정한 카메라를 우선 사용한다.
            // 자동 탐색은 Blender/Unity에서 흔히 쓰는 '카메라', 'Camera', 'Camera.001'과
            // 사건보드 전용 이름을 인식한다. Main Camera와 MainMenuCamera는 후보에서 이미 제외했다.
            // 같은 이름 순위의 카메라가 여럿이면(예: Camera, Camera (1)) 실제로 사건보드를 바라보는 카메라를 고른다.
            // 그래야 최종 보고서용으로 맞춰 둔 카메라를 사건보드가 가져가지 않는다(사용자 지정 2026-12-07).
            _caseBoardFocusCamera = CaseBoardCameraOverride != null && CaseBoardCameraOverride != mainCamera
                ? CaseBoardCameraOverride
                : cameras
                    .Where(c => c != null && c != mainCamera && GetCaseBoardCameraNamePriority(c) > 0
                        && !IsReportCameraName(c.name))
                    .OrderByDescending(GetCaseBoardCameraNamePriority)
                    .ThenBy(c => AimAngle(c, CaseBoard))
                    .ThenByDescending(c => c.gameObject.activeInHierarchy && c.enabled)
                    .FirstOrDefault();

            bool IsReportCameraName(string name)
            {
                if (string.IsNullOrWhiteSpace(name)) return false;
                string normalized = name.Replace(" ", "").Replace("_", "").Replace("-", "").ToLowerInvariant();
                return normalized.Contains("finalreport")
                    || normalized.Contains("typewriter")
                    || normalized.Contains("reportcamera")
                    || normalized.Contains("papercamera")
                    || normalized.Contains("checktypewriter");
            }

            // 사건보드 전용 카메라는 최종 보고서 카메라 후보에서 제외한다.
            var reportCameras = cameras.Where(c => c != _caseBoardFocusCamera).ToArray();
            var focusCamera = reportCameras
                .Where(c => IsReportCameraName(c.name))
                .OrderByDescending(c => c.enabled && c.gameObject.activeInHierarchy)
                .FirstOrDefault();

            if (focusCamera == null)
            {
                // 이름으로 못 찾으면, 남은 보조 카메라 중 타자기를 바라보는(60도 안) 카메라를 최종 보고서 구도로 쓴다.
                // 아무것도 타자기를 보지 않으면 카메라 없이 타자기 모델 기준으로 구도를 계산한다.
                focusCamera = reportCameras
                    .Where(c => AimAngle(c, Typewriter) <= 60f)
                    .OrderBy(c => AimAngle(c, Typewriter))
                    .FirstOrDefault();
            }

            if (focusCamera != null)
            {
                _typewriterCameraPose = focusCamera.transform;
                _typewriterCameraFov = focusCamera.fieldOfView;
                Debug.Log($"[FinalReport] '{focusCamera.name}' 카메라 구도를 최종 보고서 포커스로 사용합니다.");
            }

            if (_caseBoardFocusCamera != null)
                Debug.Log($"[CaseBoard] 사건보드 전용 카메라 '{_caseBoardFocusCamera.gameObject.name}' 등록: " +
                    $"위치={_caseBoardFocusCamera.transform.position}, " +
                    $"회전={_caseBoardFocusCamera.transform.eulerAngles}, " +
                    $"FOV={_caseBoardFocusCamera.fieldOfView:0.##}, " +
                    $"정투영={_caseBoardFocusCamera.orthographic}. 이 카메라 구도를 그대로 사용합니다.", _caseBoardFocusCamera);
            else
                Debug.LogWarning("[CaseBoard] 사건보드용 카메라를 찾지 못했습니다. DeskView의 CaseBoardCameraOverride에 카메라를 지정하거나 이름을 '카메라' 또는 'Camera'로 설정하세요.");

            // 시작 화면은 MainCamera가 렌더링한다. 화면을 덮어 그리는 보조 카메라는 필요할 때만 켠다.
            // 렌더 텍스처로 그리는 카메라(모니터 화면 등)는 메인 화면을 덮지 않으므로 그대로 둔다.
            foreach (var extra in cameras)
            {
                if (extra.targetTexture != null) continue;
                extra.enabled = false;
                var listener = extra.GetComponent<AudioListener>();
                if (listener != null) listener.enabled = false;
            }
        }

        private static int GetCaseBoardCameraNamePriority(Camera camera)
        {
            if (camera == null) return 0;
            string normalized = new string(camera.gameObject.name
                .Where(char.IsLetterOrDigit)
                .ToArray()).ToLowerInvariant();

            if (normalized.Contains("caseboardfocuscamera")
                || normalized.Contains("caseboardcamera")
                || normalized.Contains("사건보드카메라"))
                return 3;
            if (normalized.StartsWith("카메라"))
                return 2;
            if (normalized == "camera" || normalized.StartsWith("camera"))
                return 1;
            return 0;
        }

        /// <summary>
        /// 보조 Camera는 구도·렌더링 설정을 읽는 기준으로만 사용한다.
        /// 실제 화면은 계속 MainCamera 하나가 렌더링하며, 모델의 Transform은 변경하지 않는다.
        /// </summary>
        public bool ApplyCaseBoardCameraToMain(Camera mainCamera)
        {
            if (mainCamera == null || _caseBoardFocusCamera == null
                || !_caseBoardFocusCamera.gameObject.activeInHierarchy)
                return false;

            if (!_caseBoardCameraActive)
            {
                _mainCameraBeforeCaseBoard = new MainCameraSnapshot(mainCamera);
                var mainUrpData = mainCamera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                _mainHadUrpCameraDataBeforeCaseBoard = mainUrpData != null;
                _mainUrpCameraDataBeforeCaseBoard = mainUrpData != null
                    ? JsonUtility.ToJson(mainUrpData)
                    : null;
            }

            // Camera.CopyFrom은 투영 방식, FOV/Orthographic Size, 클리핑,
            // Culling Mask, Clear Flags, HDR/MSAA 및 나머지 Camera 렌더링 설정을 복사한다.
            // 위치·회전은 Transform에서 별도로 복사한다.
            mainCamera.CopyFrom(_caseBoardFocusCamera);
            mainCamera.transform.SetPositionAndRotation(
                _caseBoardFocusCamera.transform.position,
                _caseBoardFocusCamera.transform.rotation);

            // 복사 원본 Camera는 렌더링에 쓰지 않는다. MainCamera만 계속 활성화한다.
            _caseBoardFocusCamera.enabled = false;
            mainCamera.enabled = true;

            var sourceUrpData = _caseBoardFocusCamera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            var targetUrpData = mainCamera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (sourceUrpData != null)
            {
                if (targetUrpData == null)
                    targetUrpData = mainCamera.gameObject.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(sourceUrpData), targetUrpData);
            }

            _caseBoardCameraActive = true;
            Debug.Log($"[CaseBoard] 메인 카메라에 '{_caseBoardFocusCamera.gameObject.name}' 구도 복사 완료. " +
                $"Position={mainCamera.transform.position}, Rotation={mainCamera.transform.eulerAngles}, " +
                $"FOV={mainCamera.fieldOfView:0.##}, Orthographic={mainCamera.orthographic}. " +
                $"렌더러={mainCamera.name} 하나만 사용합니다.", mainCamera);
            return true;
        }

        /// <summary>사건보드 화면을 닫을 때 메인 카메라의 원래 렌더링 설정·위치를 복구한다.</summary>
        public void RestoreMainCameraAfterCaseBoard(Camera mainCamera)
        {
            if (!_caseBoardCameraActive || mainCamera == null)
                return;

            _mainCameraBeforeCaseBoard?.Restore(mainCamera);

            var mainUrpData = mainCamera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (_mainHadUrpCameraDataBeforeCaseBoard)
            {
                if (mainUrpData == null)
                    mainUrpData = mainCamera.gameObject.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                if (!string.IsNullOrEmpty(_mainUrpCameraDataBeforeCaseBoard))
                    JsonUtility.FromJsonOverwrite(_mainUrpCameraDataBeforeCaseBoard, mainUrpData);
            }
            else if (mainUrpData != null)
            {
                UnityEngine.Object.Destroy(mainUrpData);
            }

            _mainCameraBeforeCaseBoard = null;
            _mainUrpCameraDataBeforeCaseBoard = null;
            _mainHadUrpCameraDataBeforeCaseBoard = false;
            _caseBoardCameraActive = false;
        }

        /// <summary>
        /// 그 물건을 보는 구도(월드 좌표). 확인용 카메라가 있는 물건은 그 구도, 사건보드는 판 정면에서 판이 화면을 거의 채우게 계산한다.
        /// 메인화면 프리팹을 쓰지 않거나 구도가 없는 물건은 false.
        /// </summary>
        public bool TryGetFocus(DeskObjectKind kind, out Vector3 position, out Quaternion rotation, out float fov)
        {
            position = default;
            rotation = default;
            fov = 0f;
            if (_roomRoot == null) return false;

            // 추가 카메라의 렌더링은 껐지만 Transform은 유지하므로 사용자가 잡은 구도를 그대로 재사용한다.
            if (kind == DeskObjectKind.Typewriter && _typewriterCameraPose != null)
            {
                position = _typewriterCameraPose.position;
                rotation = _typewriterCameraPose.rotation;
                fov = _typewriterCameraFov ?? 27f;
                return true;
            }

            // 타자기는 고정된 Blender 카메라 좌표에만 의존하지 않는다.
            // 실제 모델과 그 위에 놓일 종이를 하나의 피사체로 보고 화면 중앙에 맞춘다.
            if (kind == DeskObjectKind.Typewriter && Typewriter != null)
            {
                var renderers = Typewriter.GetComponentsInChildren<Renderer>(true)
                    .Where(r => r != null && r.enabled && r.gameObject.activeInHierarchy)
                    .ToArray();

                if (renderers.Length > 0)
                {
                    Bounds bounds = renderers[0].bounds;
                    for (int i = 1; i < renderers.Length; i++)
                        bounds.Encapsulate(renderers[i].bounds);

                    Vector3 referencePosition = CameraPose != null ? CameraPose.position : _roomRoot.position;
                    foreach (var preset in FocusCameras)
                    {
                        if (preset.kind != DeskObjectKind.Typewriter) continue;
                        referencePosition = _roomRoot.TransformPoint(preset.pos);
                        break;
                    }

                    // 타자기 FBX의 로컬 위쪽 축은 모델 축 변환 때문에 월드 수직과 다르다.
                    // 종이와 카메라 구도는 화면의 실제 위쪽(월드 Y)을 기준으로 계산한다.
                    Vector3 up = Vector3.up;
                    Vector3 toCamera = referencePosition - bounds.center;
                    if (toCamera.sqrMagnitude < 0.001f)
                        toCamera = -Typewriter.forward;
                    Vector3 cameraDirection = toCamera.normalized;
                    Vector3 cameraForward = -cameraDirection;
                    Vector3 cameraRight = Vector3.Cross(up, cameraForward).normalized;
                    if (cameraRight.sqrMagnitude < 0.001f)
                        cameraRight = Typewriter.right.normalized;
                    Vector3 cameraUp = Vector3.Cross(cameraForward, cameraRight).normalized;
                    if (cameraUp.sqrMagnitude < 0.001f)
                        cameraUp = up;

                    float ProjectedHalfExtent(Vector3 axis)
                    {
                        Vector3 e = bounds.extents;
                        return Mathf.Abs(axis.x) * e.x
                            + Mathf.Abs(axis.y) * e.y
                            + Mathf.Abs(axis.z) * e.z;
                    }

                    float modelWidth = ProjectedHalfExtent(cameraRight) * 2f;
                    float modelHeight = ProjectedHalfExtent(cameraUp) * 2f;
                    float paperWidth = Mathf.Clamp(modelWidth * 1.45f, 0.78f, 1.05f);
                    float paperHeight = paperWidth * (1240f / 920f);

                    // 화면에 종이만 꽉 차던 구도를 수정한다.
                    // 프레임 위쪽은 종이 윗끝, 아래쪽은 타자기 본체 아랫끝을 기준으로 잡는다.
                    // 종이 아래쪽은 타자기 롤러 근처(maxUp - 22% 높이)에 놓인다.
                    float paperTop = bounds.max.y - bounds.size.y * 0.22f + paperHeight;
                    float frameBottom = bounds.min.y - 0.03f;
                    float frameHeight = Mathf.Max(0.1f, paperTop - frameBottom);
                    float frameWidth = Mathf.Max(modelWidth * 1.06f, paperWidth * 1.08f);
                    float paperFrontOffset = ProjectedHalfExtent(cameraDirection) + 0.012f;
                    Vector3 frameCenter = bounds.center
                        + up * ((paperTop + frameBottom) * 0.5f - bounds.center.y)
                        + cameraDirection * paperFrontOffset;

                    fov = 27f;
                    float halfFov = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
                    float aspect = Camera.main != null ? Camera.main.aspect : 16f / 9f;
                    const float screenFill = 0.92f;
                    float distance = Mathf.Max(
                        frameHeight / (2f * halfFov * screenFill),
                        frameWidth / (2f * halfFov * aspect * screenFill));

                    position = frameCenter + cameraDirection * distance;
                    rotation = Quaternion.LookRotation(frameCenter - position, up);
                    return true;
                }
            }

            foreach (var preset in FocusCameras)
            {
                if (preset.kind != kind) continue;
                position = _roomRoot.TransformPoint(preset.pos);
                rotation = Quaternion.LookRotation(
                    _roomRoot.TransformDirection(preset.fwd),
                    _roomRoot.TransformDirection(preset.up));
                fov = preset.fov;
                return true;
            }

            if (kind == DeskObjectKind.CaseBoard && CameraPose != null)
            {
                // 최우선: 사용자가 만든 CaseBoardFocusArea 콜라이더가 지정한 네모칸만 확대한다.
                if (TryGetCaseBoardFocusArea(out var focusCenter, out _, out var focusUp, out var focusNormal,
                    out var focusWidth, out var focusHeight, out _))
                {
                    fov = 26f;
                    float aspect = Camera.main != null ? Camera.main.aspect : 16f / 9f;
                    float halfFov = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
                    const float screenFill = 0.96f;
                    float distance = Mathf.Max(
                        focusHeight / (2f * halfFov * screenFill),
                        focusWidth / (2f * halfFov * aspect * screenFill));

                    position = focusCenter + focusNormal * distance;
                    rotation = Quaternion.LookRotation(focusCenter - position, focusUp);
                    return true;
                }

                // 콜라이더를 찾지 못해도 확대 동작 자체를 생략하지 않는다.
                // 임시 대체 구도는 실제 사건보드 표면을 대상으로 하며, 콜라이더를 찾으면 위 설정이 우선한다.
                if (TryGetCaseBoardSurface(out var surfaceCenter, out _, out var surfaceUp, out var surfaceNormal,
                    out var surfaceWidth, out var surfaceHeight, out _))
                {
                    fov = 26f;
                    float aspect = Camera.main != null ? Camera.main.aspect : 16f / 9f;
                    float halfFov = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
                    const float screenFill = 0.90f;
                    float distance = Mathf.Max(
                        surfaceHeight / (2f * halfFov * screenFill),
                        surfaceWidth / (2f * halfFov * aspect * screenFill));

                    position = surfaceCenter + surfaceNormal * distance;
                    rotation = Quaternion.LookRotation(surfaceCenter - position, surfaceUp);
                    return true;
                }
            }

            return false;
        }

        private static float ProjectedBoundsHalfExtent(Bounds bounds, Vector3 axis)
        {
            Vector3 e = bounds.extents;
            axis.Normalize();
            return Mathf.Abs(axis.x) * e.x + Mathf.Abs(axis.y) * e.y + Mathf.Abs(axis.z) * e.z;
        }

        /// <summary>
        /// 사건보드 표면의 앞면은 기본 책상 카메라가 아니라 실제 사건보드 구도로 향하게 한다.
        /// 이렇게 해야 월드 캔버스가 보드 뒤에 놓이거나 글씨가 뒷면에서 거울처럼 보이지 않는다.
        /// </summary>
        private Vector3 GetCaseBoardViewingPosition()
        {
            if (_caseBoardFocusCamera != null)
                return _caseBoardFocusCamera.transform.position;

            var activeCamera = Camera.main;
            if (activeCamera != null)
                return activeCamera.transform.position;

            if (CameraPose != null)
                return CameraPose.position;

            return transform.position;
        }

        /// <summary>
        /// CaseBoardFocusArea BoxCollider가 지정한 네모 영역의 월드 자세와 크기를 계산한다.
        /// 콜라이더는 화면 확대 기준이자 사건보드 UI의 기준 면이다.
        /// </summary>
        private bool TryGetCaseBoardFocusArea(out Vector3 center, out Vector3 right, out Vector3 up,
            out Vector3 normal, out float width, out float height, out float thickness)
        {
            center = default;
            right = default;
            up = default;
            normal = default;
            width = height = thickness = 0f;
            if (CaseBoard == null) return false;

            // 콜라이더가 CaseBoard 오브젝트의 자식이 아니라 Room_MainMenu의 다른 하위 오브젝트에 놓였어도 찾는다.
            // 이름은 앞뒤 접미사에 영향을 받지 않도록 포함 여부로 검사한다.
            Transform searchRoot = _roomRoot != null ? _roomRoot : CaseBoard.root;
            var focusCollider = searchRoot.GetComponentsInChildren<BoxCollider>(true)
                .FirstOrDefault(c => c != null
                    && c.gameObject.name.IndexOf("CaseBoardFocusArea", StringComparison.OrdinalIgnoreCase) >= 0);

            // 카메라 프레임 계산에는 물리 충돌 활성화 여부가 필요 없다. 비활성 콜라이더도 지정 영역으로 읽는다.
            if (focusCollider == null)
                return false;

            var t = focusCollider.transform;
            Vector3[] halfEdges =
            {
                t.TransformVector(Vector3.right * (focusCollider.size.x * 0.5f)),
                t.TransformVector(Vector3.up * (focusCollider.size.y * 0.5f)),
                t.TransformVector(Vector3.forward * (focusCollider.size.z * 0.5f))
            };
            float[] halfLengths = { halfEdges[0].magnitude, halfEdges[1].magnitude, halfEdges[2].magnitude };
            if (halfLengths[0] < 0.0001f || halfLengths[1] < 0.0001f || halfLengths[2] < 0.0001f)
                return false;

            int normalAxis = 0;
            if (halfLengths[1] < halfLengths[normalAxis]) normalAxis = 1;
            if (halfLengths[2] < halfLengths[normalAxis]) normalAxis = 2;

            Vector3 axisX = halfEdges[0].normalized;
            Vector3 axisY = halfEdges[1].normalized;
            Vector3 axisZ = halfEdges[2].normalized;
            Vector3[] axes = { axisX, axisY, axisZ };
            int inPlaneA = (normalAxis + 1) % 3;
            int inPlaneB = (normalAxis + 2) % 3;
            normal = Vector3.Cross(axes[inPlaneA], axes[inPlaneB]).normalized;
            if (normal.sqrMagnitude < 0.5f) normal = axes[normalAxis];

            Vector3 boxCenter = t.TransformPoint(focusCollider.center);
            Vector3 towardCamera = GetCaseBoardViewingPosition() - boxCenter;
            if (Vector3.Dot(normal, towardCamera) < 0f) normal = -normal;

            up = Vector3.ProjectOnPlane(Vector3.up, normal).normalized;
            if (up.sqrMagnitude < 0.001f)
            {
                up = Vector3.ProjectOnPlane(axes[inPlaneA], normal).normalized;
                if (Mathf.Abs(Vector3.Dot(axes[inPlaneB], Vector3.up)) >
                    Mathf.Abs(Vector3.Dot(axes[inPlaneA], Vector3.up)))
                    up = Vector3.ProjectOnPlane(axes[inPlaneB], normal).normalized;
            }
            if (up.sqrMagnitude < 0.001f) return false;
            if (Vector3.Dot(up, Vector3.up) < 0f) up = -up;

            right = Vector3.Cross(normal, up).normalized;
            if (right.sqrMagnitude < 0.5f) return false;

            float halfWidth = Mathf.Abs(Vector3.Dot(axisX, right)) * halfLengths[0]
                + Mathf.Abs(Vector3.Dot(axisY, right)) * halfLengths[1]
                + Mathf.Abs(Vector3.Dot(axisZ, right)) * halfLengths[2];
            float halfHeight = Mathf.Abs(Vector3.Dot(axisX, up)) * halfLengths[0]
                + Mathf.Abs(Vector3.Dot(axisY, up)) * halfLengths[1]
                + Mathf.Abs(Vector3.Dot(axisZ, up)) * halfLengths[2];
            float halfThickness = Mathf.Abs(Vector3.Dot(axisX, normal)) * halfLengths[0]
                + Mathf.Abs(Vector3.Dot(axisY, normal)) * halfLengths[1]
                + Mathf.Abs(Vector3.Dot(axisZ, normal)) * halfLengths[2];

            width = halfWidth * 2f;
            height = halfHeight * 2f;
            thickness = halfThickness * 2f;
            // 표면 앞쪽으로 살짝 띄워 캔버스가 모델 표면과 겹치지 않도록 한다.
            center = boxCenter + normal * (halfThickness + 0.018f);
            return width > 0.05f && height > 0.05f;
        }

        /// <summary>실제 사건보드의 표면 프레임(월드 좌표). 카드 캔버스와 압정·실이 같은 면을 사용한다.</summary>
        public bool TryGetCaseBoardSurface(out Vector3 center, out Vector3 right, out Vector3 up, out Vector3 normal, out float width, out float height, out float thickness)
        {
            center = default;
            right = default;
            up = default;
            normal = default;
            width = height = thickness = 0f;
            if (CaseBoard == null) return false;

            // 지정한 확대 영역 콜라이더가 있으면 보드 UI도 그 네모 안에 배치한다.
            // 콜라이더를 추가하지 않은 기존 프리팹은 아래 렌더러 기반 계산을 그대로 사용한다.
            if (TryGetCaseBoardFocusArea(out center, out right, out up, out normal, out width, out height, out thickness))
            {
                width *= 0.94f;
                height *= 0.94f;
                return width > 0.05f && height > 0.05f;
            }

            var renderers = CaseBoard.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return false;
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);

            // FBX의 월드 AABB X/Z만으로 판 크기를 잡으면, 기울어진 보드에서 높이·너비가 잘못 계산된다.
            // 보드의 얇은 로컬 축을 표면 법선으로 정하고, 표면 안쪽 두 축으로 실제 투영 크기를 계산한다.
            Vector3[] localAxes = { CaseBoard.right.normalized, CaseBoard.up.normalized, CaseBoard.forward.normalized };
            int normalAxisIndex = 0;
            float smallestExtent = ProjectedBoundsHalfExtent(bounds, localAxes[0]);
            for (int i = 1; i < localAxes.Length; i++)
            {
                float extent = ProjectedBoundsHalfExtent(bounds, localAxes[i]);
                if (extent < smallestExtent)
                {
                    smallestExtent = extent;
                    normalAxisIndex = i;
                }
            }

            normal = localAxes[normalAxisIndex];
            var towardCamera = GetCaseBoardViewingPosition() - bounds.center;
            if (Vector3.Dot(normal, towardCamera) < 0f) normal = -normal;

            up = Vector3.ProjectOnPlane(Vector3.up, normal).normalized;
            if (up.sqrMagnitude < 0.001f)
            {
                Vector3 viewForward = CameraPose != null ? CameraPose.forward : transform.forward;
                up = Vector3.ProjectOnPlane(viewForward, normal).normalized;
            }
            if (Vector3.Dot(up, Vector3.up) < 0f && Mathf.Abs(Vector3.Dot(normal, Vector3.up)) < 0.95f)
                up = -up;

            right = Vector3.Cross(normal, up).normalized;
            if (right.sqrMagnitude < 0.5f) right = CaseBoard.right.normalized;

            float widthExtent = ProjectedBoundsHalfExtent(bounds, right) * 2f;
            float heightExtent = ProjectedBoundsHalfExtent(bounds, up) * 2f;
            thickness = ProjectedBoundsHalfExtent(bounds, normal) * 2f;

            // 이 값은 화면 확대가 아니라 핀·카드 캔버스가 놓일 안쪽 판 영역이다.
            // 나무 프레임 위로 UI가 올라가지 않도록 좌우·상하에 각각 약 7~8% 여백을 유지한다.
            width = widthExtent * 0.86f;
            height = heightExtent * 0.84f;
            center = bounds.center + normal * (thickness * 0.5f + 0.018f);
            return width > 0.05f && height > 0.05f;
        }

        /// <summary>사건보드를 확대해 보는 동안 전경의 저울과 체인을 감춘다.</summary>
        public void SetCaseBoardFocusOcclusion(bool hide)
        {
            if (hide)
            {
                if (_boardOcclusionApplied) return;
                _scaleWasActive = _scaleOccluder != null && _scaleOccluder.activeSelf;
                _scaleChainsWereActive = _scaleChainsOccluder != null && _scaleChainsOccluder.activeSelf;
                if (_scaleOccluder != null) _scaleOccluder.SetActive(false);
                if (_scaleChainsOccluder != null) _scaleChainsOccluder.SetActive(false);
                _boardOcclusionApplied = true;
            }
            else
            {
                if (!_boardOcclusionApplied) return;
                if (_scaleOccluder != null) _scaleOccluder.SetActive(_scaleWasActive);
                if (_scaleChainsOccluder != null) _scaleChainsOccluder.SetActive(_scaleChainsWereActive);
                _boardOcclusionApplied = false;
            }
        }

        [Tooltip("전화가 울릴 때 전화기 위에 띄우는 화살표(타이틀 화면 선택 화살표 그림). 비우면 빨간 공.")]
        public Texture2D RingArrow;
        private Vector3 _ringBase;

        /// <summary>
        /// 전화 신호 표시(사용자 지정 2026-12-01): 타이틀 화면의 붉은 선택 화살표를 아래로 돌려 전화기를 가리킨다.
        /// 늘 카메라를 보고(FaceCamera), 울리는 동안 위아래로 움직인다. 화살표 그림이 없으면 예전처럼 빨간 공.
        /// </summary>
        private void MakeRingIndicator(Vector3 worldPos, float size)
        {
            _ringBase = worldPos;
            if (RingArrow != null)
            {
                _ringIndicator = new GameObject("RingIndicator");
                // 책상 루트가 현장 진입 때 거대화되므로, 화살표는 책상 스케일을 상속하지 않게 씬 루트에 둔다.
                _ringIndicator.transform.SetParent(transform.root, false);
                _ringIndicator.transform.position = worldPos;
                _ringIndicator.AddComponent<FaceCamera>();
                var arrow = new GameObject("Arrow").AddComponent<SpriteRenderer>();
                arrow.transform.SetParent(_ringIndicator.transform, false);
                arrow.transform.localRotation = Quaternion.Euler(0, 0, -90f); // 오른쪽을 가리키는 그림 → 아래(전화기)를 가리키게
                arrow.sprite = Sprite.Create(RingArrow, new Rect(0, 0, RingArrow.width, RingArrow.height), new Vector2(0.5f, 0.5f), Mathf.Max(RingArrow.width, RingArrow.height) / size);
            }
            else
            {
                _ringIndicator = VisualOnlyMeshFactory.Create(PrimitiveType.Sphere);
                _ringIndicator.name = "RingIndicator";
                _ringIndicator.transform.SetParent(transform, false);
                _ringIndicator.transform.position = worldPos;
                _ringIndicator.transform.localScale = Vector3.one * size * 0.6f;
                _ringIndicator.GetComponent<Renderer>().material = BoardView.MakeMaterial(new Color(1f, 0.25f, 0.2f));
            }
            _ringIndicator.SetActive(false);
        }

        private static Vector3 Top(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return go.transform.position;
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return new Vector3(b.center.x, b.max.y, b.center.z);
        }

        // ───────── 게임보드 위 현장(사용자 지정 2026-12-01) ─────────
        // 집(현장)은 실제 좌표(1 = 1 m) 그대로 두고, 현장에 들어갈 때 메인화면 방을 통째로 키워 게임보드 윗면이 집을 덮게 집 둘레에 놓는다.
        // 그래서 현장에서는 거대한 사무실 책상 위 게임보드에서 노는 것처럼 보이고, 이동·방 판정·카메라 규칙은 바뀌지 않는다.

        private Vector3 _boardTopLocal;
        private float _boardSize;
        private readonly Dictionary<Renderer, UnityEngine.Rendering.ShadowCastingMode> _shadowModes = new Dictionary<Renderer, UnityEngine.Rendering.ShadowCastingMode>();

        /// <summary>게임보드 윗면 가운데(지금 크기 기준 월드 좌표). 보드가 없으면 false.</summary>
        public bool TryGetBoardTop(out Vector3 top)
        {
            top = transform.TransformPoint(_boardTopLocal);
            return _boardSize > 0.01f;
        }

        public bool IsGiant => transform.localScale.x > 1.01f;

        /// <summary>메인화면 배치 프리팹 인스턴스(없으면 null). 분위기 조명 자리 찾기용.</summary>
        public Transform RoomRoot => _roomRoot;

        /// <summary>
        /// 게임보드 윗면 가운데가 boardCenter에, 보드 짧은 변이 boardSpan(m)이 되게 방을 키워 놓는다. 반환값은 배율.
        /// 키운 방이 집에 그림자를 드리워 현장이 어두워지지 않게 그림자는 끈다.
        /// </summary>
        public float SetGiant(Vector3 boardCenter, float boardSpan)
        {
            if (_boardSize <= 0.01f) return 1f;
            float k = boardSpan / _boardSize;
            transform.localScale = Vector3.one * k;
            transform.position = boardCenter - transform.rotation * (_boardTopLocal * k);
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (!_shadowModes.ContainsKey(r)) _shadowModes[r] = r.shadowCastingMode;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            return k;
        }

        /// <summary>책상 화면으로 돌아올 때 원래 크기·자리로.</summary>
        public void SetNormal()
        {
            transform.localScale = Vector3.one;
            transform.position = DeskOrigin;
            foreach (var pair in _shadowModes)
                if (pair.Key != null) pair.Key.shadowCastingMode = pair.Value;
            _shadowModes.Clear();
        }

        /// <summary>책상 물건 위 이름 글씨는 사용자 지정(2026-12-01)으로 띄우지 않는다.</summary>
        private void LabelAbove(BoardView labels, string text, GameObject target) { }

        public void SetRinging(bool ringing)
        {
            if (_ringIndicator == null) return;
            if (_ringIndicator.activeSelf != ringing) _ringIndicator.SetActive(ringing);

            // 전화기는 Room_MainMenu 인스턴스와 별도 루트일 수 있다. 캐시 좌표만 쓰면
            // 책상을 확대/복구한 뒤 화살표가 예전 위치에 남을 수 있으므로 실제 전화기 위치를 매번 다시 계산한다.
            if (Telephone != null) _ringBase = Top(Telephone) + Vector3.up * 0.3f;

            // 울리는 동안 전화기 바로 위에서 조금씩 움직인다.
            if (ringing)
                _ringIndicator.transform.position = _ringBase + Vector3.up * (Mathf.Abs(Mathf.Sin(Time.time * 5f)) * 0.06f);
        }

        private GameObject Box(string name, Vector3 local, Vector3 size, Color color)
        {
            var go = VisualOnlyMeshFactory.Create(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(transform, false);
            go.transform.localPosition = local;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().material = BoardView.MakeMaterial(color);
            return go;
        }

        /// <summary>
        /// 책상 클릭 대상을 렌더러 경계로 판정한다.
        /// 메인화면 FBX 모델에는 Collider가 없으므로 Physics.Raycast만 사용하면 물건 클릭이 전혀 되지 않는다.
        /// 실제 모델에 Collider를 추가하지 않고, 각 표식이 붙은 오브젝트와 자식 Renderer의 Bounds를 검사한다.
        /// </summary>
        public bool TryPickMarker(Ray ray, out DeskObjectKind kind)
        {
            kind = default;
            float nearestDistance = float.MaxValue;
            bool found = false;

            foreach (var marker in GetComponentsInChildren<DeskObjectMarker>(true))
            {
                if (marker == null || !marker.gameObject.activeInHierarchy) continue;

                bool hasBounds = false;
                Bounds bounds = default;
                foreach (var renderer in marker.GetComponentsInChildren<Renderer>(true))
                {
                    if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                    // 전화기는 본체와 수화기만 선택한다. 전화선과 통화 표시 오브젝트는 선택 범위에서 제외한다.
                    if (marker.Kind == DeskObjectKind.Telephone
                        && !IsTelephoneBodyOrHandsetRenderer(marker.transform, renderer.transform))
                        continue;
                    if (!hasBounds)
                    {
                        bounds = renderer.bounds;
                        hasBounds = true;
                    }
                    else
                    {
                        bounds.Encapsulate(renderer.bounds);
                    }
                }

                if (!hasBounds || !bounds.IntersectRay(ray, out float distance)) continue;
                if (distance < 0f || distance >= nearestDistance) continue;

                nearestDistance = distance;
                kind = marker.Kind;
                found = true;
            }

            return found;
        }

        private static bool IsTelephoneBodyOrHandsetRenderer(Transform telephoneRoot, Transform candidate)
        {
            for (var current = candidate; current != null && current != telephoneRoot; current = current.parent)
            {
                string part = current.name;
                if (part.IndexOf("Cord", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.Equals("PhoneCall", StringComparison.OrdinalIgnoreCase)
                    || part.IndexOf("CallerText", StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;
            }

            return candidate == telephoneRoot || candidate.IsChildOf(telephoneRoot);
        }

        private static void AddMarker(GameObject go, DeskObjectKind kind)
        {
            if (go == null) return;

            // 클릭 대상은 별도 Collider 없이 DeskObjectMarker와 자식 Renderer의 Bounds로 선택한다.
            var marker = go.GetComponent<DeskObjectMarker>();
            if (marker == null) marker = go.AddComponent<DeskObjectMarker>();
            marker.Kind = kind;
        }

        /// <summary>책상 물건 이름 글씨는 사용자 지정(2026-12-01)으로 띄우지 않는다.</summary>
        private void Label(BoardView labels, string text, Vector3 local) { }
    }
}
