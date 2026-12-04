using System.Collections.Generic;
using System.Linq;
using CaseFileOmission.Props;
using CaseFileOmission.Rooms;
using CaseFileOmission.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CaseFileOmission.Playtest.Editor
{
    /// <summary>
    /// P0 테스트 씬(Assets/01_Scenes/P0_Playtest.unity)을 만든다. 보유 모델(말 8종·전화기·가구·소품)을 연결하고
    /// 방별 소품 배치(TEST_TEMP)를 데이터로 넣는다. 다시 실행하면 씬을 새로 만든다.
    /// </summary>
    [InitializeOnLoad]
    public static class PlaytestSceneBuilder
    {
        static PlaytestSceneBuilder()
        {
            // 방 프리팹 편집 화면을 열면 바닥·벽·충돌체를 자동으로 선택 잠금한다.
            PrefabStage.prefabStageOpened += stage =>
            {
                if (stage == null || !stage.assetPath.StartsWith(RoomsDir)) return;
                EditorApplication.delayCall += () =>
                {
                    if (PrefabStageUtility.GetCurrentPrefabStage() == stage)
                        SetRoomStructurePicking(true);
                };
            };

            // 프로젝트를 불러온 뒤 메인화면 프리팹 자체도 새 접이식 GameBoard로 한 번 정리한다.
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
                    return;
                var stage = PrefabStageUtility.GetCurrentPrefabStage();
                if (stage != null && stage.assetPath == RoomsDir + "Room_MainMenu.prefab")
                    return;
                EnsureMainMenuFoldingBoardPrefab();
            };
        }

        public const string ScenePath = "Assets/01_Scenes/P0_Playtest.unity";
        public const string ReleaseScenePath = "Assets/01_Scenes/Game_Main.unity";

        private const string Pieces = "Assets/00_Art/00_Prefabs/Game_Piece/";
        private const string Common = "Assets/00_Art/09_export/Prefabs/MapDesigne/공용/";
        private const string Sweet = "Assets/00_Art/09_export/Prefabs/MapDesigne/Maze_2/SweetRoom/";
        private const string Candles = "Assets/00_Art/09_export/Candles_Pack/Prefabs/";

        [MenuItem("Case File/P0 테스트 씬 만들기")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildAndSave();
        }

        [MenuItem("Case File/정식 빌드 씬 만들기")]
        public static void BuildReleaseScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildAndSave(false, ReleaseScenePath);
        }

        /// <summary>additive면 지금 열린 씬을 건드리지 않고 새 씬을 옆에 만들어 저장한 뒤 닫는다.</summary>
        public static void BuildAndSave(bool additive = false, string outputPath = null)
        {
            outputPath = string.IsNullOrEmpty(outputPath) ? ScenePath : outputPath;
            bool isReleaseScene = outputPath == ReleaseScenePath;
            EnsureMainMenuFoldingBoardPrefab();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, additive ? NewSceneMode.Additive : NewSceneMode.Single);

            var camera = scene.GetRootGameObjects().Select(g => g.GetComponent<Camera>()).First(c => c != null);
            camera.transform.SetPositionAndRotation(new Vector3(-3f, 26f, -14f), Quaternion.Euler(58f, 0, 0));
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.08f, 0.1f);
            camera.farClipPlane = 300f;

            var light = scene.GetRootGameObjects().Select(g => g.GetComponent<Light>()).FirstOrDefault(l => l != null);
            if (light != null) light.intensity = 1.1f;

            var root = new GameObject(isReleaseScene ? "Game_Main" : "P0_Playtest");
            SceneManager.MoveGameObjectToScene(root, scene);
            var game = root.AddComponent<PlaytestGame>();
            // P0 테스트 씬에서는 개발 단축키를 켜고, 정식 Game_Main 씬에서는 끈다.
            game.EnableDeveloperHotkeys = !isReleaseScene;
            game.MainCamera = camera;
            game.UiFont = AssetDatabase.LoadAssetAtPath<Font>("Assets/00_Art/04_Fonts/DXTypeB/DXTypeB-KSCpc-EUC-H.ttf");
            game.ComputerFont = AssetDatabase.LoadAssetAtPath<Font>("Assets/00_Art/04_Fonts/Galmuri/Galmuri11.ttf");
            game.Art = LoadFieldArt();
            LoadGameSounds(game);

            var board = new GameObject("Board").AddComponent<BoardView>();
            board.transform.SetParent(root.transform, false);
            board.PlayerPrefab = Load(Pieces + "Player.prefab");
            board.PolicePrefab = Load(Pieces + "Police_Body.prefab");
            board.CriminalPrefab = Load(Pieces + "Criminal_Body.prefab");
            board.NpcBodyPrefabs = Enumerable.Range(0, 5).Select(i => Load($"{Pieces}NPC_Body_0{i}.prefab")).ToArray();
            board.VictimPrefab = Load(Pieces + "Victim.prefab");
            board.CandleOnStandPrefab = Load(Candles + "SM_candle_13.prefab");
            board.Props = BuildProps();
            board.FaceSheets = LoadFaceSheets();
            board.ClueObjectImages = LoadClueImages();
            board.RoomPrefabs = LoadRoomPrefabs();
            game.Board = board;

            var desk = new GameObject("Desk_UI-003").AddComponent<DeskView>();
            desk.transform.SetParent(root.transform, false);
            desk.transform.position = DeskView.DeskOrigin;
            desk.CandlePrefab = Load(Candles + "SM_candle_14.prefab");
            desk.Telephone = PlaceTelephone(desk.transform);
            desk.CaseBoardPinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DeskView.CaseBoardPinPrefabPath);
            desk.RoomPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RoomsDir + "Room_MainMenu.prefab");

            // 접이식 게임보드 FBX와 기존 보드 머티리얼·펼치기 클립을 연결한다.
            const string foldingBoardPath = "Assets/00_Art/03_Models/MainMenu/모델링_로우폴리제작중_전화기완료.fbx";
            AssetDatabase.ImportAsset(foldingBoardPath, ImportAssetOptions.ForceSynchronousImport);
            desk.FoldingGameBoardPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(foldingBoardPath);
            desk.GameBoardMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/00_Art/01_Materials/MainMenu/M_GameBoard.mat");
            var foldingBoardAssets = AssetDatabase.LoadAllAssetsAtPath(foldingBoardPath);
            desk.GameBoardUnfoldClip = foldingBoardAssets.OfType<AnimationClip>()
                .FirstOrDefault(clip => clip != null && clip.name.IndexOf("Unfold", System.StringComparison.OrdinalIgnoreCase) >= 0);
            desk.GameBoardAvatar = foldingBoardAssets.OfType<Avatar>().FirstOrDefault(avatar => avatar != null);
            if (desk.FoldingGameBoardPrefab == null || desk.GameBoardUnfoldClip == null)
                Debug.LogWarning("[P0] 접이식 게임보드 FBX 또는 GameBoard_Unfold 애니메이션 클립을 불러오지 못했습니다. FBX Import Settings를 확인하세요.");

            game.Desk = desk;

            EditorSceneManager.SaveScene(scene, outputPath);
            AddToBuildSettings();
            if (additive) EditorSceneManager.CloseScene(scene, true);
            Debug.Log(isReleaseScene
                ? $"[정식 빌드] 게임 씬을 만들었습니다: {outputPath}"
                : $"[P0] 테스트 씬을 만들었습니다: {outputPath}");
        }

        [MenuItem("Case File/메인화면 접이식 게임보드 교체")]
        public static void ReplaceMainMenuFoldingBoard()
        {
            if (EnsureMainMenuFoldingBoardPrefab())
                Debug.Log("[P0] Room_MainMenu의 기존 정적 GameBoard를 접이식 GameBoard로 교체했습니다.");
        }

        /// <summary>
        /// Room_MainMenu 프리팹 자체의 GameBoard 인스턴스를 새 리그 FBX로 바꾼다.
        /// 기존 위치·회전·크기와 M_GameBoard 머티리얼을 유지하며 오브젝트 이름은 GameBoard로 통일한다.
        /// </summary>
        private static bool EnsureMainMenuFoldingBoardPrefab()
        {
            const string roomPrefabPath = "Assets/00_Art/00_Prefabs/Rooms/Room_MainMenu.prefab";
            const string boardModelPath = "Assets/00_Art/03_Models/MainMenu/모델링_로우폴리제작중_전화기완료.fbx";
            const string boardMaterialPath = "Assets/00_Art/01_Materials/MainMenu/M_GameBoard.mat";

            AssetDatabase.ImportAsset(boardModelPath, ImportAssetOptions.ForceSynchronousImport);
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(boardModelPath);
            var material = AssetDatabase.LoadAssetAtPath<Material>(boardMaterialPath);
            var embeddedAssets = AssetDatabase.LoadAllAssetsAtPath(boardModelPath);
            var avatar = embeddedAssets.OfType<Avatar>().FirstOrDefault(a => a != null);
            var unfoldClip = embeddedAssets.OfType<AnimationClip>()
                .FirstOrDefault(a => a != null && a.name.IndexOf("Unfold", System.StringComparison.OrdinalIgnoreCase) >= 0);

            if (model == null)
            {
                Debug.LogWarning("[P0] 접이식 게임보드 FBX를 찾지 못했습니다: " + boardModelPath);
                return false;
            }

            GameObject contents = null;
            try
            {
                contents = PrefabUtility.LoadPrefabContents(roomPrefabPath);
                var existing = contents.transform.Find("GameBoard");
                if (existing == null)
                {
                    // GameBoard가 프리팹에서 삭제된 경우 원래 책상 상판 위치를 가진 기준 오브젝트를 만든다.
                    var placeholder = new GameObject("GameBoard");
                    existing = placeholder.transform;
                    existing.SetParent(contents.transform, false);
                    existing.localPosition = new Vector3(10.3169f, 1.722f, -2.88f);
                    existing.localRotation = Quaternion.Euler(0f, 5.49f, 0f);
                    existing.localScale = new Vector3(1.147f, 1f, 1.001f);
                    Debug.LogWarning("[P0] Room_MainMenu의 GameBoard가 없어 책상 상판 위치에 복구합니다.");
                }

                Transform parent = existing.parent;
                Vector3 localPosition = existing.localPosition;
                Quaternion localRotation = existing.localRotation;
                Vector3 localScale = existing.localScale;
                GameObject boardObject = existing.gameObject;

                // 이미 새 리그가 배치돼 있다면 재생성하지 않고 위치·재질·Animator 설정만 보정한다.
                bool alreadyRigged = boardObject.GetComponentInChildren<SkinnedMeshRenderer>(true) != null
                    || boardObject.GetComponentInChildren<Animator>(true) != null;
                bool changed = !alreadyRigged || boardObject.name != "GameBoard";
                if (!alreadyRigged)
                {
                    Object.DestroyImmediate(boardObject, true);
                    boardObject = PrefabUtility.InstantiatePrefab(model, parent) as GameObject;
                    if (boardObject == null)
                    {
                        Debug.LogWarning("[P0] 새 게임보드 FBX를 프리팹에 배치하지 못했습니다.");
                        return false;
                    }
                    boardObject.name = "GameBoard";
                    boardObject.transform.localPosition = localPosition;
                    boardObject.transform.localRotation = localRotation;
                    boardObject.transform.localScale = localScale;
                }
                else
                {
                    boardObject.name = "GameBoard";
                }

                if (material != null)
                {
                    foreach (var renderer in boardObject.GetComponentsInChildren<Renderer>(true))
                    {
                        var materials = renderer.sharedMaterials;
                        for (int i = 0; i < materials.Length; i++)
                        {
                            if (materials[i] != material) changed = true;
                            materials[i] = material;
                        }
                        renderer.sharedMaterials = materials;
                    }
                }

                var animator = boardObject.GetComponent<Animator>();
                if (animator == null)
                {
                    animator = boardObject.AddComponent<Animator>();
                    changed = true;
                }
                if (animator.avatar != avatar) { animator.avatar = avatar; changed = true; }
                if (animator.applyRootMotion) { animator.applyRootMotion = false; changed = true; }
                if (animator.cullingMode != AnimatorCullingMode.AlwaysAnimate) { animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; changed = true; }

                // 이미 올바른 GameBoard 프리팹이면 저장·재임포트해 사용자 작업을 건드리지 않는다.
                if (!changed) return true;

                bool success;
                PrefabUtility.SaveAsPrefabAsset(contents, roomPrefabPath, out success);
                if (!success)
                {
                    Debug.LogWarning("[P0] Room_MainMenu 프리팹 저장에 실패했습니다.");
                    return false;
                }

                if (unfoldClip == null)
                    Debug.LogWarning("[P0] 새 보드는 적용했지만 GameBoard_Unfold 클립을 찾지 못했습니다. FBX Animation Import Settings를 확인하세요.");
                if (avatar == null)
                    Debug.LogWarning("[P0] 새 보드는 적용했지만 FBX Avatar를 찾지 못했습니다. FBX Rig Import Settings를 확인하세요.");

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                return true;
            }
            catch (System.Exception ex)
            {
                Debug.LogException(ex);
                return false;
            }
            finally
            {
                if (contents != null) PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        private const string InteractionUi = "Assets/00_Art/02_Textures/UI/Interaction/";
        private const string ComputerUi = "Assets/00_Art/02_Textures/UI/Computer/";
        private const string ReportUi = "Assets/00_Art/02_Textures/UI/Report/";
        private const string TitleUi = "Assets/00_Art/02_Textures/UI/Title/";

        /// <summary>현장 HUD·상태 아이콘·접근 안내에 쓰는 임시 UI 이미지(09 시안). 메뉴 Case File > 현장 UI 이미지 연결로 열린 씬에도 다시 연결할 수 있다.</summary>
        private const string SoundDirectory = "Assets/03_Sound/";

        private static void LoadGameSounds(PlaytestGame game)
        {
            if (game == null) return;
            AudioClip Clip(string fileName) => AssetDatabase.LoadAssetAtPath<AudioClip>(SoundDirectory + fileName);
            game.NpcDialogueStartSound = Clip("npc_start_1.wav");
            game.ComputerSearchCompleteSound = Clip("computer_beep_1.wav");
            game.ComputerKeyboardInputSound = Clip("Keyboard_typing_1.wav");
            game.ComputerAmbienceSound = Clip("Machine_hum_3.wav");
            game.GunshotSound = Clip("handgun_shot_1.wav");
            game.ReportPageTurnSound = Clip("Page_flip_2.wav");
            game.BoardClueMoveSound = Clip("사건보드_단서이동.wav");
            game.PoliceSuspicionAlertSound = Clip("police_alert_1.wav");
            game.TypewriterLineBreakSound = Clip("typewriter_ding_1.wav");
            game.TypewriterLineBreakSounds = new[] { Clip("타자기_줄바꿈_01.wav"), Clip("타자기_줄바꿈_02.wav"), Clip("타자기_줄바꿈_03.wav") };
            game.TypewriterParagraphBreakSound = Clip("타자기_문단바꿈.wav");
            game.CardHandlingSound = Clip("card_thump_1.wav");
            game.PhoneChoiceSelectSound = Clip("전화_선택지선택.wav");
            game.PhoneLineBaseSound = Clip("전화_상대방소리_베이스.wav");
            game.PhoneCallerVoiceSound = Clip("전화_상대방소리_음파에맞춰사ㅓ.wav");
            game.InvestigationEndSound = Clip("조사 종료 소리.wav");
            game.MeetingResultTransitionSound = Clip("회의결과.wav");
            game.InvestigationMusicSound = Clip("Mystery in elegance_1.mp3");
            game.TitleMusicSound = Clip("타이틀배경소리.mp3");
            game.MainScreenMusicSound = Clip("메인화면배경소리.mp3");
            game.CardGameMusicSound = Clip("카드게임배경소리.mp3");
            game.CardFlipSound = Clip("카드게임_카드뒤집을때소리.wav");
            game.CardPresentSound = Clip("카드게임_카드내는소리.wav");
            game.CardTouchSoundA = Clip("카드게임_카드건들때소리_01.wav");
            game.CardTouchSoundB = Clip("카드게임_카드건들때소리_02.wav");
            game.TypewriterKeySound = Clip("타자기치는소리(플레이어가최종보고서글쓸때).wav");
            game.TypewriterPrintingSound = Clip("타자기글써지는소리.wav");
            game.PhoneRingSound = Clip("전화오는소리.wav");
            game.HandsetPickUpSound = Clip("수화기드는소리.wav");
            game.HandsetHangUpSound = Clip("수화기내리는소리.wav");
            game.ReportOpenSound = Clip("의뢰보고서 여는소리.wav");
            game.ReportBundleSound = Clip("보고서 뭉치소리.wav");
            game.ReportClueSelectSound = Clip("의뢰보고서_단서선택소리.wav");
            game.ReportClueListSound = Clip("의뢰보고서_단소목록소리.wav");
            game.TitleButtonHoverSound = Clip("타이틀버튼소리.wav");
            game.TitleButtonClickSound = Clip("타이틀 버튼.wav");
            game.BoardObjectInteractSound = Clip("게임보드_단서_상호작용소리.wav");
            game.MouseClickSound = Clip("Mouse_click_1.wav");
        }

        public static FieldArt LoadFieldArt()
        {
            Texture2D T(string path) => AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            return new FieldArt
            {
                StatusExclaim = T(InteractionUi + "NPC_상태아이콘_00.png"),
                StatusQuestion = T(InteractionUi + "NPC_상태아이콘_01.png"),
                StatusTalk = T(InteractionUi + "NPC_상태아이콘_02.png"),
                StatusSweat = T(InteractionUi + "NPC_상태아이콘_03.png"),
                StatusEye = T(InteractionUi + "NPC_상태아이콘_04.png"),
                StatusSound = T(InteractionUi + "NPC_상태아이콘_05.png"),
                PromptTalk = T(InteractionUi + "상호작용_대화.png"),
                PromptInvestigate = T(InteractionUi + "상호작용_조사.png"),
                PersonNamePlate = T(InteractionUi + "인물_이름.png"),
                ItemNamePlate = T(InteractionUi + "아이템_이름.png"),
                Portraits = Enumerable.Range(0, 10).Select(i => T($"{ComputerUi}컴퓨터_인물이미지_{i:00}.png")).Where(t => t != null).ToArray(),
                ReportCover = T(ReportUi + "보고서_커버.png"),
                ReportListPaper = T(ReportUi + "보고서_단서목록.png"),
                ReportItem = T(ReportUi + "보고서_단서목록_선택X.png"),
                ReportItemSelected = T(ReportUi + "보고서_단서목록_선택.png"),
                ReportDetail = T(ReportUi + "보고서_단서설명.png"),
                ReportPhoto = T(ReportUi + "보고서_단서이미지.png"),
                ReportWriting = T(ReportUi + "보고서_보고서작성하는곳.png"),
                ReportFolder = T(ReportUi + "보고서_목록.png"),
                BoardHud = T("Assets/00_Art/02_Textures/UI/Game_Board/게임보드_UI.png"),
                BoardHourglass = T("Assets/00_Art/02_Textures/UI/Game_Board/게임보드_모래시계.png"),
                StatusBubble = T(InteractionUi + "NPC_상태아이콘_말풍선.png"),
                CardSheet = T("Assets/00_Art/02_Textures/UI/Card/카드.png"),
                MeetingBackground = T("Assets/00_Art/02_Textures/UI/Meeting/회의_배경.png"),
                CaseBoardPin = T("Assets/00_Art/02_Textures/UI/Case_Board/사건보드_압정.png"),
                CaseBoardCork = AssetDatabase.FindAssets("M_CaseBoard t:Material").Select(g => AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(g)))
                    .Where(m => m != null && m.name == "M_CaseBoard").Select(m => m.mainTexture as Texture2D).FirstOrDefault(t => t != null),
                TitleBackground = T(TitleUi + "타이틀_배경.png"),
                TitleArrow = T(TitleUi + "타이틀_화살표.png"),
                TitleButtons = Enumerable.Range(1, 4).Select(i => T($"{TitleUi}타이틀_버튼_{i:00}_선택.png")).ToArray(),
                TitleButtonsOff = Enumerable.Range(1, 4).Select(i => T($"{TitleUi}타이틀_버튼_{i:00}_선택X.png")).ToArray(),
                ClueImages = LoadClueImages(),
                ComputerBackground = T(ComputerUi + "컴퓨터_화면.png"),
                ComputerOverlay = T(ComputerUi + "컴퓨터_레이어.png"),
                ComputerWindow = AssetDatabase.LoadAssetAtPath<Sprite>(ComputerUi + "컴퓨터_창_UI.png"),
                ComputerSearch = AssetDatabase.LoadAssetAtPath<Sprite>(ComputerUi + "컴퓨터_검색_UI.png"),
                ComputerIconFolder = T(ComputerUi + "컴퓨터_아이콘_폴더.png"),
                ComputerIconDocument = T(ComputerUi + "컴퓨터_아이콘_문서.png"),
                ComputerIconPerson = T(ComputerUi + "컴퓨터_아이콘_인물정보.png"),
                ComputerIconMainCase = T(ComputerUi + "컴퓨터_아이콘_메인사건폴더.png")
            };
        }

        /// <summary>단서 이미지(사용자 제공, 2026-12-01부터 UI/Clue — 예전 Clue 폴더 그림 + 조사 오브젝트 그림 9장).</summary>
        private const string ClueUi = "Assets/00_Art/02_Textures/UI/Clue";

        public static Texture2D[] LoadClueImages() =>
            AssetDatabase.FindAssets("t:Texture2D", new[] { ClueUi })
                .Select(g => AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(g))).Where(t => t != null).ToArray();

        private const string RoomsDir = "Assets/00_Art/00_Prefabs/Rooms/";

        /// <summary>실제 방 배치 프리팹. 중앙 복도는 프리팹 없이 기존 임시 바닥으로 만든다.</summary>
        public static List<BoardView.RoomPrefab> LoadRoomPrefabs()
        {
            var map = new (string room, string file)[]
            {
                (HouseLayoutFactory.Reception, "Room_Reception"),
                (HouseLayoutFactory.Dining, "Room_Dining"),
                (HouseLayoutFactory.Kitchen, "Room_Kitchen"),
                // 창고 2종, 침실 3종. BoardView가 같은 방 종류 중 하나를 의뢰별로 선택한다.
                (HouseLayoutFactory.PantryUtility, "Room_Pantry_01"),
                (HouseLayoutFactory.PantryUtility, "Room_Pantry_02"),
                (HouseLayoutFactory.Bedroom, "Room_Bedroom_01"),
                (HouseLayoutFactory.Bedroom, "Room_Bedroom_02"),
                (HouseLayoutFactory.Bedroom, "Room_Bedroom_03"),
                (HouseLayoutFactory.Study, "Room_Study")
            };
            return map.Select(m => new BoardView.RoomPrefab { RoomId = m.room, Prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RoomsDir + m.file + ".prefab") })
                .Where(r => r.Prefab != null).ToList();
        }

        private const string FaceHeads = "Assets/00_Art/02_Textures/Game_Piece/Heads/";

        /// <summary>
        /// 얼굴 오브젝트 스프라이트 시트(사용자 제공, 250×250 8프레임). 얼굴 이름은 PlaytestTexts.FaceObject/PoliceFaceObject와 같다.
        /// </summary>
        public static List<BoardView.FaceSheet> LoadFaceSheets()
        {
            var map = new (string face, string file)[]
            {
                ("눈알", "머리_01_눈"), ("자물쇠", "머리_02_자물쇠"), ("자석", "머리_03_자석"), ("깨진 거울", "머리_04_깨진거울"),
                ("생선", "머리_05_생선뼈"), ("꼭두각시 조종 손잡이와 줄", "머리_06_꼭두각시"), ("돋보기", "머리_07_돋보기"),
                ("수첩", "머리_08_수첩"), ("철제 덫", "머리_09_덫"), ("왕관", "머리_10_왕관"), ("나침반", "머리_11_나침반"),
                ("입", "머리_12_입"), ("조개껍데기", "머리_13_조개눈"), ("파리지옥", "머리_14_파리지옥"),
                ("한쪽만 촛농이 흘러내린 양초", "머리_15_양초")
            };
            return map.Select(m => new BoardView.FaceSheet { Face = m.face, Sheet = AssetDatabase.LoadAssetAtPath<Texture2D>(FaceHeads + m.file + ".png"), Frames = 8 })
                .Where(f => f.Sheet != null).ToList();
        }

        /// <summary>
        /// 메인화면 분위기를 편집 화면에서 보고 고칠 수 있게 씬에 놓는다(사용자 지정 2026-12-01):
        /// 책상 아래에 메인화면 배치 프리팹, 분위기 조명(DeskMoodLights), 볼륨(프로필은 에셋으로 저장)과 DeskMood 컴포넌트.
        /// 다시 실행하면 조명·볼륨을 기본값으로 새로 만든다(프로필 에셋은 있으면 그대로 쓴다).
        /// </summary>
        [MenuItem("Case File/메인화면 분위기 씬에 배치 (열린 P0 씬)")]
        public static void PlaceDeskMood()
        {
            var game = UnityEngine.Object.FindAnyObjectByType<PlaytestGame>();
            if (game == null || game.Desk == null || game.Desk.RoomPrefab == null) { Debug.LogWarning("[P0] PlaytestGame·Desk·RoomPrefab이 필요합니다."); return; }
            var desk = game.Desk.transform;
            desk.position = DeskView.DeskOrigin;
            desk.localScale = Vector3.one;

            string roomName = "MainMenu_" + game.Desk.RoomPrefab.name;
            var room = desk.Find(roomName);
            if (room == null)
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(game.Desk.RoomPrefab, desk);
                inst.name = roomName;
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;
                room = inst.transform;
            }

            var mood = game.Mood;
            if (mood == null)
            {
                var go = new GameObject("DeskMood");
                go.transform.SetParent(game.transform, false);
                mood = go.AddComponent<DeskMood>();
            }
            if (mood.Volume != null) UnityEngine.Object.DestroyImmediate(mood.Volume.gameObject);
            if (mood.Lights != null) UnityEngine.Object.DestroyImmediate(mood.Lights.gameObject);

            const string profilePath = "Assets/00_Art/01_Materials/MainMenu/DeskMood_Volume.asset";
            var profile = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.VolumeProfile>(profilePath);
            if (profile == null)
            {
                profile = DeskMood.CreateProfile();
                AssetDatabase.CreateAsset(profile, profilePath);
                foreach (var c in profile.components) AssetDatabase.AddObjectToAsset(c, profile);
                AssetDatabase.SaveAssets();
            }
            mood.Volume = DeskMood.CreateVolume(mood.transform, profile);
            var cam = room.Find("MainMenuCamera");
            mood.Lights = DeskMood.CreateLights(desk, room, cam != null ? cam.position : (Vector3?)null);
            game.Mood = mood;
            EditorUtility.SetDirty(mood);
            EditorUtility.SetDirty(game);
            EditorSceneManager.MarkSceneDirty(game.gameObject.scene);
            EditorSceneManager.SaveScene(game.gameObject.scene);
            Selection.activeGameObject = mood.gameObject;
            Debug.Log("[P0] 메인화면 분위기를 씬에 놓았습니다: DeskMood(해·환경광 값), " + desk.name + "/DeskMoodLights(조명), DeskMoodVolume(후처리 " + profilePath + ")");
        }

        [MenuItem("Case File/효과음 연결 (열린 씬)")]
        public static void RelinkGameSounds()
        {
            var game = UnityEngine.Object.FindAnyObjectByType<PlaytestGame>();
            if (game == null) { Debug.LogWarning("[P0] 열린 씬에 PlaytestGame이 없습니다."); return; }
            Undo.RecordObject(game, "효과음 연결");
            LoadGameSounds(game);
            EditorUtility.SetDirty(game);
            EditorSceneManager.MarkSceneDirty(game.gameObject.scene);
            Debug.Log("[P0] 효과음 참조를 연결했습니다. 씬을 저장하세요.");
        }

        [MenuItem("Case File/현장 UI 이미지 연결 (열린 P0 씬)")]
        public static void RelinkFieldArt()
        {
            var game = UnityEngine.Object.FindAnyObjectByType<PlaytestGame>();
            if (game == null) { Debug.LogWarning("[P0] 열린 씬에 PlaytestGame이 없습니다."); return; }
            Undo.RecordObject(game, "현장 UI 이미지 연결");
            game.Art = LoadFieldArt();
            LoadGameSounds(game);
            EditorUtility.SetDirty(game);
            if (game.Board != null)
            {
                Undo.RecordObject(game.Board, "얼굴 오브젝트·단서·방 프리팹 연결");
                game.Board.FaceSheets = LoadFaceSheets();
                game.Board.ClueObjectImages = LoadClueImages();
                game.Board.CandleOnStandPrefab = Load(Candles + "SM_candle_13.prefab");
                game.Board.RoomPrefabs = LoadRoomPrefabs();
                EditorUtility.SetDirty(game.Board);
            }
            if (game.Desk != null)
            {
                Undo.RecordObject(game.Desk, "메인화면 배치 프리팹 연결");
                game.Desk.RoomPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RoomsDir + "Room_MainMenu.prefab");
                game.Desk.CaseBoardPinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DeskView.CaseBoardPinPrefabPath);
                EditorUtility.SetDirty(game.Desk);
            }
            game.MeetingLecternPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/00_Art/00_Prefabs/Reception_RepeatedFurniture/Lectern.prefab");
            EditorUtility.SetDirty(game);
            EditorSceneManager.MarkSceneDirty(game.gameObject.scene);
        }

        /// <summary>
        /// 전화기 프리팹 인스턴스를 책상에 놓는다. 프리팹 원본은 건드리지 않고, 씬 오버라이드로
        /// 테스트 키(E)와 프리팹 안의 테스트용 진행기·클릭 처리만 끈다(게임 흐름이 대신 맡는다).
        /// </summary>
        private static GameObject PlaceTelephone(Transform desk)
        {
            var prefab = Load("Assets/00_Art/00_Prefabs/MainMenu/Telephone.prefab");
            if (prefab == null) return null;
            var phone = (GameObject)PrefabUtility.InstantiatePrefab(prefab, desk);
            phone.transform.localPosition = DeskView.TelephoneLocalPosition;
            phone.transform.localRotation = DeskView.TelephoneLocalRotation;
            phone.transform.localScale = Vector3.one * DeskView.TelephoneScale;

            foreach (var anim in phone.GetComponentsInChildren<TelephoneHandsetAnimator>())
            {
                var so = new SerializedObject(anim);
                var p = so.FindProperty("testKey");
                if (p != null) { p.boolValue = false; so.ApplyModifiedPropertiesWithoutUndo(); }
            }
            foreach (var demo in phone.GetComponentsInChildren<PhoneCallDemo>()) demo.enabled = false;
            foreach (var interaction in phone.GetComponentsInChildren<TelephoneInteraction>()) interaction.enabled = false;
            return phone;
        }

        /// <summary>TEST_TEMP 소품 배치. 방 중심 기준 m. 조사 지점(남서쪽)과 인물 자리(가운데)를 피해 북쪽·동쪽 벽가에 둔다.</summary>
        private static List<PropPlacement> BuildProps()
        {
            var table = Load(Common + "Table/Table_04.prefab");
            var lady = Load(Common + "FramePainting/FramePainting_Lady.prefab");
            var oval = Load(Common + "FramePainting/FramePainting_Oval.prefab");
            var portrait = Load(Common + "FramePainting/FramePainting_Portrait.prefab");
            var sconce = Load(Common + "corridor/wall_candlestick_lit.prefab");
            var candle13 = Load(Candles + "SM_candle_13.prefab");
            var candle15 = Load(Candles + "SM_candle_15.prefab");

            PropPlacement P(GameObject prefab, string room, float x, float y, float z, float rot = 0, float scale = 1) =>
                new PropPlacement { Prefab = prefab, RoomId = room, LocalPosition = new Vector3(x, y, z), RotationY = rot, Scale = scale };

            return new List<PropPlacement>
            {
                P(table, HouseLayoutFactory.Reception, 2.2f, 0, 1.6f, 0, 1.2f),
                P(candle13, HouseLayoutFactory.Reception, 2.2f, 0.7f, 1.6f, 0, 2f),
                P(lady, HouseLayoutFactory.Reception, -2.5f, 0.05f, 2.3f, 180f, 1f),

                P(table, HouseLayoutFactory.Dining, 0.5f, 0, 1.5f, 0, 2f),
                P(Load(Sweet + "ChocolateRoseCake/ChocolateRoseCake.prefab"), HouseLayoutFactory.Dining, 0.5f, 1.16f, 1.5f, 0, 0.3f),
                P(candle15, HouseLayoutFactory.Dining, -0.3f, 1.16f, 1.5f, 0, 2f),
                P(candle13, HouseLayoutFactory.Dining, 1.3f, 1.16f, 1.5f, 0, 2f),

                P(table, HouseLayoutFactory.Kitchen, 1.5f, 0, 2.0f, 0, 1.5f),
                P(Load(Sweet + "Pot1/Pot1.prefab"), HouseLayoutFactory.Kitchen, 1.1f, 0.87f, 2.0f, 0, 0.3f),
                P(Load(Sweet + "CopperKettle/CopperKettle.prefab"), HouseLayoutFactory.Kitchen, 1.9f, 0.87f, 2.0f, 0, 0.28f),
                P(Load(Sweet + "Saucepan/Saucepan.prefab"), HouseLayoutFactory.Kitchen, 1.9f, 0, 1.6f, 0, 0.35f),
                P(Load(Sweet + "Pan1/Pan1.prefab"), HouseLayoutFactory.Kitchen, -1.8f, 0, 1.6f, 0, 0.35f),
                P(Load(Sweet + "Pan2/Pan2.prefab"), HouseLayoutFactory.Kitchen, -1.0f, 0, 1.6f, 0, 0.35f),

                P(Load(Sweet + "Pot2/Pot2.prefab"), HouseLayoutFactory.PantryUtility, 1.3f, 0, 1.6f, 0, 0.4f),
                P(Load(Sweet + "Pan3/Pan3.prefab"), HouseLayoutFactory.PantryUtility, 0.3f, 0, 1.3f, 0, 0.35f),
                P(Load(Sweet + "Hook/Hook.prefab"), HouseLayoutFactory.PantryUtility, -1.2f, 0.4f, 1.3f, 0, 0.4f),

                // 복도 장식은 문 개구부를 피해서 벽 모서리에 둔다.
                // 복도 문 위치는 의뢰별로 달라지므로 문 폭의 끝 범위(±1.75 m) 안에는 소품을 배치하지 않는다.
                P(sconce, HouseLayoutFactory.CorridorStairs, -2.19f, 1.35f, -2.05f, 90f, 0.6f),
                P(sconce, HouseLayoutFactory.CorridorStairs, 2.19f, 1.35f, 2.05f, -90f, 0.6f),

                P(table, HouseLayoutFactory.Bedroom, -2.2f, 0, 1.8f, 0, 0.8f),
                P(candle15, HouseLayoutFactory.Bedroom, -2.2f, 0.47f, 1.8f, 0, 2f),
                P(oval, HouseLayoutFactory.Bedroom, 0.5f, 0.05f, 2.15f, 180f, 1f),

                P(table, HouseLayoutFactory.Study, 1.8f, 0, 1.6f, 0, 1.3f),
                P(candle13, HouseLayoutFactory.Study, 2.3f, 0.75f, 1.6f, 0, 2f),
                P(portrait, HouseLayoutFactory.Study, -1.5f, 0.05f, 2.4f, 180f, 0.9f),
            };
        }

        [MenuItem("Case File/방 구조물 선택 잠금")]
        public static void LockRoomStructurePicking()
        {
            SetRoomStructurePicking(true);
        }

        [MenuItem("Case File/방 구조물 선택 잠금 해제")]
        public static void UnlockRoomStructurePicking()
        {
            SetRoomStructurePicking(false);
        }

        /// <summary>
        /// Scene 뷰에서 방 루트·바닥·벽을 실수로 집어 움직이지 않도록 선택(picking)만 잠근다.
        /// 가구·소품은 계속 선택할 수 있고, 잠금 해제 메뉴로 다시 편집할 수 있다.
        /// </summary>
        private static void SetRoomStructurePicking(bool locked)
        {
            var roots = new List<GameObject>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.IsValid() && scene.isLoaded)
                    roots.AddRange(scene.GetRootGameObjects());
            }

            var prefabStage = PrefabStageUtility.GetCurrentPrefabStage();
            if (prefabStage != null && prefabStage.prefabContentsRoot != null)
                roots.Add(prefabStage.prefabContentsRoot);

            var manager = SceneVisibilityManager.instance;
            var visited = new HashSet<EntityId>();
            int changed = 0;
            foreach (var root in roots.Distinct())
            {
                foreach (var item in root.GetComponentsInChildren<Transform>(true))
                {
                    var go = item.gameObject;
                    if (!visited.Add(go.GetEntityId())) continue;
                    if (!TryGetRoomStructureLockTarget(item, out bool includeDescendants)) continue;

                    if (locked) manager.DisablePicking(go, includeDescendants);
                    else manager.EnablePicking(go, includeDescendants);
                    changed++;
                }
            }

            Debug.Log($"[Case File] 방 구조물 선택 {(locked ? "잠금" : "해제")}: {changed}개");
        }

        private static bool TryGetRoomStructureLockTarget(Transform item, out bool includeDescendants)
        {
            includeDescendants = false;
            string name = item.name;

            // 방 루트 자체만 잠근다. 하위 Furniture·Props는 계속 개별 편집할 수 있다.
            if (name.StartsWith("ROOM_") || name.StartsWith("RoomPrefab_Room_") || (name.StartsWith("Room_") && name != "Room_MainMenu"))
                return true;

            // Shell은 방 프리팹의 바닥·벽 묶음, Walls는 게임보드에서 생성한 벽 묶음이다.
            // Colliders는 가구 충돌체의 편집용 묶음이므로 가구 본체를 고칠 때 함께 움직이지 않게 잠근다.
            if (name == "Shell" || name == "Walls" || name == "Colliders")
            {
                includeDescendants = true;
                return true;
            }

            // 게임보드에서 방별로 생성되는 바닥. 프리팹 Shell 안의 Floor는 Shell 잠금에 포함된다.
            if (name == "Floor" && !HasAncestor(item, "Shell") && HasRoomAncestor(item))
                return true;

            // Colliders 안의 벽 판정 오브젝트 등 Shell/Walls 묶음 밖에 있는 방 벽만 개별 잠근다.
            if (name.StartsWith("Wall_") && !HasAncestor(item, "Shell") && !HasAncestor(item, "Walls") && HasRoomAncestor(item))
                return true;

            return false;
        }

        private static bool HasRoomAncestor(Transform item)
        {
            for (var parent = item.parent; parent != null; parent = parent.parent)
                if (parent.name.StartsWith("ROOM_") || (parent.name.StartsWith("Room_") && parent.name != "Room_MainMenu"))
                    return true;
            return false;
        }

        private static bool HasAncestor(Transform item, string ancestorName)
        {
            for (var parent = item.parent; parent != null; parent = parent.parent)
                if (parent.name == ancestorName) return true;
            return false;
        }

        private static GameObject Load(string path)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null) Debug.LogWarning($"[P0] 프리팹을 찾지 못했습니다: {path}");
            return go;
        }

        private static void AddToBuildSettings()
        {
            // 빌드 시작 씬은 정식 Game_Main 하나만 활성화한다.
            // P0_Playtest는 프로젝트 안에 남기되 빌드 목록에서는 비활성화해 테스트 씬으로 분리한다.
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ReleaseScenePath, true),
                new EditorBuildSettingsScene(ScenePath, false)
            };
        }
    }
}
