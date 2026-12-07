using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using CaseFileOmission.Contracts;
using CaseFileOmission.Core;
using CaseFileOmission.Endings;
using CaseFileOmission.Game;
using CaseFileOmission.MainCase;
using CaseFileOmission.Police;
using CaseFileOmission.SaveLoad;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// P0 테스트 플레이 진행기. 게임 규칙은 전부 <see cref="GameSession"/>이 판정하고, 이 클래스는 화면 전환·입력·표시만 맡는다.
    /// 흐름: 타이틀 → UI-003 책상(전화로 의뢰 수락·컴퓨터·보고서·사건보드·타자기) → 3D 현장 조사 → 회의(손패 5장 선택·카드게임)
    /// → 결과 화면 → 다음 의뢰, 또는 게임 오버·엔딩.
    /// </summary>
    public sealed class PlaytestGame : MonoBehaviour
    {
        public enum View { Title, Desk, Board, Meeting, Ending }

        [Header("보유 자산(씬 빌더가 연결)")]
        public Font UiFont;
        [Tooltip("컴퓨터 화면 전용 도트 폰트")]
        public Font ComputerFont;
        public BoardView Board;
        public DeskView Desk;
        public Camera MainCamera;
        [Tooltip("현장 HUD·상태 아이콘·접근 안내 임시 이미지")]
        public FieldArt Art = new FieldArt();
        [Tooltip("회의 공간 개인 연설대 모델(Reception_RepeatedFurniture/Lectern)")]
        public GameObject MeetingLecternPrefab;
        [Tooltip("메인화면 전용 분위기(씬의 DeskMood). 비우면 실행 중 기본값으로 만든다.")]
        public DeskMood Mood;

        [Header("효과음")]
        public AudioClip NpcDialogueStartSound;
        public AudioClip ComputerSearchCompleteSound;
        public AudioClip ComputerKeyboardInputSound;
        public AudioClip ComputerAmbienceSound;
        public AudioClip GunshotSound;
        public AudioClip ReportPageTurnSound;
        public AudioClip BoardClueMoveSound;
        public AudioClip PoliceSuspicionAlertSound;
        public AudioClip TypewriterLineBreakSound;
        [Tooltip("타자기 줄바꿈 소리 후보(무작위로 하나). 나레이션·최종 보고서 공통")]
        public AudioClip[] TypewriterLineBreakSounds;
        [Tooltip("타자기로 문단을 크게 바꿀 때 소리. 나레이션·최종 보고서 공통")]
        public AudioClip TypewriterParagraphBreakSound;
        public AudioClip CardHandlingSound;
        [Tooltip("카드를 뒤집을 때(F8 영상의 카드 뒤집기 연출)")]
        public AudioClip CardFlipSound;
        [Tooltip("카드를 테이블에 낼 때(F8 영상의 카드 내기 연출)")]
        public AudioClip CardPresentSound;
        [Tooltip("타자기 타건음(최종 보고서에 플레이어가 입력할 때·F8 영상 마지막 타자기 장면)")]
        public AudioClip TypewriterKeySound;
        [Tooltip("타자기가 최종 보고서 본문을 쳐 내려가는 동안 반복")]
        public AudioClip TypewriterPrintingSound;
        public AudioClip CardTouchSoundA;
        public AudioClip CardTouchSoundB;
        public AudioClip PhoneRingSound;
        public AudioClip HandsetPickUpSound;
        public AudioClip HandsetHangUpSound;
        public AudioClip ReportOpenSound;
        public AudioClip ReportBundleSound;
        public AudioClip ReportClueSelectSound;
        public AudioClip ReportClueListSound;
        public AudioClip TitleButtonHoverSound;
        public AudioClip TitleButtonClickSound;
        public AudioClip BoardObjectInteractSound;
        public AudioClip MouseClickSound;
        public AudioClip PhoneChoiceSelectSound;
        public AudioClip PhoneLineBaseSound;
        public AudioClip PhoneCallerVoiceSound;
        public AudioClip InvestigationEndSound;
        public AudioClip MeetingResultTransitionSound;

        [Header("배경음")]
        public AudioClip InvestigationMusicSound;
        public AudioClip TitleMusicSound;
        public AudioClip MainScreenMusicSound;
        public AudioClip CardGameMusicSound;

        private AudioSource _soundEffects;
        private AudioSource _computerTypingSource;
        private AudioSource _computerAmbienceSource;
        private AudioSource _phoneLineSource;
        private AudioSource _phoneVoiceSource;
        private AudioClip _activeBackgroundMusic;
        private GameSession _policeAlertTrackedSession;
        private GameSession _investigationEndTrackedSession;
        private string _investigationEndPlayedKey;
        private readonly HashSet<string> _policeHighAlertIds = new HashSet<string>();

        [Header("테스트")]
        [Tooltip("P0 테스트 씬에서만 F1·F8·F10 개발용 단축키를 사용한다. 정식 Game_Main 씬에서는 끈다.")]
        public bool EnableDeveloperHotkeys = true;
        [Tooltip("TEST_TEMP: 같은 시드면 같은 의뢰(고정 테스트 사건)가 생성된다.")]
        public int DefaultSeed = 7;

        public GameSession Session { get; private set; }
        public View Current { get; private set; } = View.Title;
        public RectTransform WindowLayer { get; private set; }
        public CaseBoardScreen CaseBoard => _caseBoard;
        /// <summary>모든 화면은 메인 카메라 하나로 렌더링한다. 사건보드 구도도 메인 카메라에 복사한다.</summary>
        public Camera ActiveViewCamera => MainCamera;

        public void RestoreCaseBoardCamera()
        {
            Desk?.RestoreMainCameraAfterCaseBoard(MainCamera);
        }
        public ReportScreen Report => _report;

        private RectTransform _hudLayer, _modalLayer, _toastLayer, _debugLayer, _worldLayer, _dialogueLayer;
        private Image _transitionFade;
        private FieldHud _field;
        private readonly List<GameObject> _hiddenDuringDialogue = new List<GameObject>();
        private PhoneController _phone;
        private readonly List<string> _log = new List<string>();
        // 현장 말 이동 화면에서 실제로 새로 획득한 단서만 보여 주는 기록.
        private readonly List<string> _clueGainLog = new List<string>();
        private TMPro.TMP_Text _toastText;
        private float _toastUntil;
        private int _seed;
        private bool _debugVisible;
        private Vector3 _boardCamPos = new Vector3(-3f, 26f, -14f);
        private Quaternion _boardCamRot = Quaternion.Euler(58f, 0f, 0f);

        // 결과 화면용: 의뢰 시작 시점 값
        private float _trustAtStart, _handlerSuspicionAtStart;
        private string _resultShownFor;
        private bool _meetingResultOpen;
        private int _meetingResultOpenedFrame = -1;
        private bool _contractResultOpen;
        private int _contractResultOpenedFrame = -1;

        private ComputerScreen _computer;
        private ReportScreen _report;
        private CaseBoardScreen _caseBoard;
        private MeetingScreen _meeting;
        /// <summary>회의 공간(3D 원형 연설대 무대). 회의 테이블 화면에서만 켜진다.</summary>
        public MeetingStage Stage { get; private set; }
        private FinalReportScreen _finalReport;
        private TitleScreen _title;
        private float _defaultFov = 60f;
        private SettingsScreen _settings;
        private DeskMood _mood;

        // 임시 테스트 세션 전용 자동 플레이. 이 세션은 저장 슬롯을 읽거나 덮어쓰지 않는다.
        private Coroutine _autoPlayRoutine;
        private bool _autoPlaySession;
        private const int AutoPlayMaxBlocks = 3;
        private const int AutoPlayMaxContractCycles = 4;
        private const int AutoPlayMaxMeetingSteps = 48;
        private const int FinalReportTestSeed = 20261202;

        // F8 게임플레이 트레일러 녹화 모드. 임시 세션만 사용하며 저장 슬롯은 읽거나 덮어쓰지 않는다.
        private bool _trailerRecordingMode;
        private bool _trailerCollectingEvidence;
        private bool _trailerCameraPoseCaptured;
        private const float TrailerCameraDistance = 4.4f;
        private const float TrailerCameraPitch = 25f;
        /// <summary>F8 촬영 카메라가 걷는 방향으로 돌아가는 데 걸리는 시간(초). 클수록 천천히 돈다.</summary>
        private const float TrailerCameraTurnSmoothing = 0.6f;
        private float _trailerCamYawVelocity;
        private ContractGenerationConfig _trailerContractGenerationConfig;
        private float _trailerPreviousAudioListenerVolume = 1f;
        private bool _trailerAudioMuted;
        private bool _trailerContractReportShown;
        private bool _trailerLieShown;

        // 자동 플레이 진단 로그. 테스트 실행 중에만 Unity 오류와 경고를 수집한다.
        private StreamWriter _autoPlayLogWriter;
        private string _autoPlayLogPath;
        private bool _autoPlayDiagnosticsActive;
        private bool _autoPlayStallReported;
        private bool _autoPlayMeetingStartFailed;
        private string _autoPlayFinalResultLoggedContractId;
        private readonly HashSet<string> _autoPlayConcealUnavailabilityLogged = new HashSet<string>();
        private float _autoPlayLastProgressRealtime;
        private int _autoPlayActionCount, _autoPlayFailureCount, _autoPlayUnityErrorCount, _autoPlayWarningCount, _autoPlayStallCount;
        private const float AutoPlayStallWarningSeconds = 15f;

        private void Awake()
        {
            _soundEffects = GetComponent<AudioSource>();
            if (_soundEffects == null) _soundEffects = gameObject.AddComponent<AudioSource>();
            _soundEffects.playOnAwake = false;
            _soundEffects.loop = false;
            _soundEffects.spatialBlend = 0f;
            _soundEffects.volume = 0.75f;
#if UNITY_EDITOR
            LoadMissingSoundAssetsInEditor();
#endif
            Ui.Font = UiFont != null ? UiFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Ui.ComputerFont = ComputerFont;
            if (MainCamera == null) MainCamera = Camera.main;
            _defaultFov = MainCamera != null ? MainCamera.fieldOfView : 60f;
            BuildCanvas();

            Board.LabelFont = Ui.Font;
            Desk.LabelFont = Ui.Font;
#if UNITY_EDITOR
            // 기존 테스트 씬을 다시 만들지 않아도 메인화면 압정 프리팹(재질 M_Pushpin 포함)을 보드에서 사용한다.
            if (Desk.CaseBoardPinPrefab == null)
                Desk.CaseBoardPinPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(DeskView.CaseBoardPinPrefabPath);
#endif
            Board.Build();
            if (Desk.RingArrow == null) Desk.RingArrow = Art.TitleArrow; // 전화 신호 = 타이틀 선택 화살표
            Desk.Build(Board);
            // 최종 보고서용으로 씬에 추가한 카메라가 있다면 그 구도만 저장하고 렌더링은 비활성화한다.
            // 보조 카메라가 켜진 채 남아 사무실 복귀 화면을 덮어 그리는 문제를 막는다.
            Desk.CaptureTypewriterFocusCamera(MainCamera);
            _mood = Mood != null ? Mood : gameObject.AddComponent<DeskMood>();
            _mood.Init(Desk, MainCamera);
            _phone = gameObject.AddComponent<PhoneController>();
            if (Desk.Telephone != null) _phone.Bind(Desk.Telephone, MainCamera, this);
            if (Desk.TryGetFocus(DeskObjectKind.Telephone, out var phonePos, out var phoneRot, out var phoneFov)) _phone.SetFocus(phonePos, phoneRot, phoneFov);

            _computer = new ComputerScreen(this);
            _report = new ReportScreen(this);
            _caseBoard = new CaseBoardScreen(this);
            _meeting = new MeetingScreen(this);
            Stage = gameObject.AddComponent<MeetingStage>();
            Stage.Background = Art.MeetingBackground;
            Stage.CardSheet = Art.CardSheet;
            Stage.CardFrontUv = MeetingScreen.CardFrontUv;
            Stage.LecternPrefab = MeetingLecternPrefab;
            _finalReport = new FinalReportScreen(this);
            _title = new TitleScreen(Art)
            {
                OnSelectSound = () => PlaySound(TitleButtonHoverSound),
                OnConfirmSound = () => PlaySound(TitleButtonClickSound)
            };
            _settings = new SettingsScreen(Art);
            _settings.ApplySaved();
        }

        private void Start() => ShowTitle();

        // ───────────────────────── 캔버스 ─────────────────────────

        private void BuildCanvas()
        {
            var canvasGo = new GameObject("PlaytestCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            var root = (RectTransform)canvasGo.transform;
            _worldLayer = Ui.Stretch(Ui.Rect(root, "WorldMarks"));
            _hudLayer = Ui.Stretch(Ui.Rect(root, "HUD"));
            WindowLayer = Ui.Stretch(Ui.Rect(root, "Windows"));
            _modalLayer = Ui.Stretch(Ui.Rect(root, "Modal"));
            _dialogueLayer = Ui.Stretch(Ui.Rect(root, "Dialogue"));
            _field = new FieldHud(Art, _worldLayer, _dialogueLayer);
            _debugLayer = Ui.Stretch(Ui.Rect(root, "Debug"));
            _toastLayer = Ui.Stretch(Ui.Rect(root, "Toast"));

            // 현장 HUD 중앙 위 의심도 목록(09)을 가리지 않게 그 아래에 띄운다.
            var toast = Ui.Anchor(Ui.Panel(_toastLayer, "Toast", new Color(0, 0, 0, 0.8f)), 0.3f, 0.67f, 0.7f, 0.76f);
            _toastText = Ui.Label(toast, "", 22, Ui.TextColor, TextAnchor.MiddleCenter);
            Ui.Stretch(_toastText.rectTransform, 12, 4, 12, 4);
            _toastLayer.gameObject.SetActive(false);

            // 화면 전환 순간에만 사용하는 최상단 검정 페이드 레이어.
            var transitionFadeRect = Ui.Stretch(Ui.Rect(root, "TransitionFade"));
            _transitionFade = transitionFadeRect.gameObject.AddComponent<Image>();
            _transitionFade.color = new Color(0f, 0f, 0f, 0f);
            _transitionFade.raycastTarget = false;
            transitionFadeRect.gameObject.SetActive(false);

            // F8 소개 영상 자막: 게임 UI와 따로, 암전 위에도 보이도록 가장 위에 둔다. 영상 재생 중에만 쓴다.
            var captionLayer = Ui.Stretch(Ui.Rect(root, "VideoCaption"));
            _videoCaptionGroup = captionLayer.gameObject.AddComponent<CanvasGroup>();
            _videoCaptionGroup.blocksRaycasts = false;
            _videoCaptionGroup.interactable = false;
            // 화면 아래는 대화창·손패가 쓰므로, 자막은 위쪽 HUD 바로 아래(녹화 중에는 뜨지 않는 알림 자리)에 둔다.
            var captionBand = Ui.Anchor(Ui.Panel(captionLayer, "Band", new Color(0f, 0f, 0f, 0.62f)), 0.16f, 0.68f, 0.84f, 0.765f);
            var bandImage = captionBand.GetComponent<Image>();
            if (bandImage != null) bandImage.raycastTarget = false;
            _videoCaptionText = Ui.Label(captionBand, "", 30, new Color(0.96f, 0.94f, 0.88f), TextAnchor.MiddleCenter);
            _videoCaptionText.raycastTarget = false;
            Ui.Stretch(_videoCaptionText.rectTransform, 24, 6, 24, 6);
            _videoCaptionGroup.alpha = 0f;
            captionLayer.gameObject.SetActive(false);

            if (FindAnyObjectByType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem", typeof(EventSystem));
                es.AddComponent<InputSystemUIInputModule>();
            }
        }

        private void SetTransitionFadeAlpha(float alpha)
        {
            if (_transitionFade == null) return;
            _transitionFade.color = new Color(0f, 0f, 0f, Mathf.Clamp01(alpha));
        }

        /// <summary>화면 전체를 같은 밝기로 검게 덮거나 천천히 밝힌다.</summary>
        private System.Collections.IEnumerator FadeTransitionCover(bool cover, float duration)
        {
            if (_transitionFade == null) yield break;

            _transitionFade.gameObject.SetActive(true);
            float startAlpha = _transitionFade.color.a;
            float targetAlpha = cover ? 1f : 0f;

            if (duration <= 0f)
            {
                SetTransitionFadeAlpha(targetAlpha);
            }
            else
            {
                for (float elapsed = 0f; elapsed < duration; elapsed += Time.unscaledDeltaTime)
                {
                    float progress = Mathf.Clamp01(elapsed / duration);
                    float eased = Mathf.SmoothStep(0f, 1f, progress);
                    SetTransitionFadeAlpha(Mathf.Lerp(startAlpha, targetAlpha, eased));
                    yield return null;
                }

                SetTransitionFadeAlpha(targetAlpha);
            }

            if (!cover)
                _transitionFade.gameObject.SetActive(false);
        }

        private CanvasGroup _videoCaptionGroup;
        private TMPro.TextMeshProUGUI _videoCaptionText;
        private Coroutine _videoCaptionRoutine;

        /// <summary>F8 소개 영상 자막을 서서히 띄웠다가 seconds 뒤 사라지게 한다. 영상 진행을 기다리게 하지 않는다.</summary>
        private void ShowVideoCaption(string text, float seconds)
        {
            if (_videoCaptionGroup == null) return;
            if (_videoCaptionRoutine != null) StopCoroutine(_videoCaptionRoutine);
            _videoCaptionRoutine = StartCoroutine(VideoCaptionRoutine(text, seconds));
        }

        private void HideVideoCaption()
        {
            if (_videoCaptionRoutine != null) StopCoroutine(_videoCaptionRoutine);
            _videoCaptionRoutine = null;
            if (_videoCaptionGroup == null) return;
            _videoCaptionGroup.alpha = 0f;
            _videoCaptionGroup.gameObject.SetActive(false);
        }

        private System.Collections.IEnumerator VideoCaptionRoutine(string text, float seconds)
        {
            const float fade = 0.35f;
            _videoCaptionText.text = text;
            _videoCaptionGroup.gameObject.SetActive(true);
            for (float t = _videoCaptionGroup.alpha * fade; t < fade; t += Time.unscaledDeltaTime)
            {
                _videoCaptionGroup.alpha = t / fade;
                yield return null;
            }
            _videoCaptionGroup.alpha = 1f;
            yield return new WaitForSecondsRealtime(Mathf.Max(0.1f, seconds));
            for (float t = fade; t > 0f; t -= Time.unscaledDeltaTime)
            {
                _videoCaptionGroup.alpha = t / fade;
                yield return null;
            }
            _videoCaptionGroup.alpha = 0f;
            _videoCaptionGroup.gameObject.SetActive(false);
            _videoCaptionRoutine = null;
        }

        public void PlaySound(AudioClip clip) => PlaySound(clip, 1f);

        public void PlaySound(AudioClip clip, float volumeScale)
        {
            if (clip == null) return;
            if (_soundEffects == null)
            {
                _soundEffects = GetComponent<AudioSource>();
                if (_soundEffects == null) _soundEffects = gameObject.AddComponent<AudioSource>();
                _soundEffects.playOnAwake = false;
                _soundEffects.spatialBlend = 0f;
            }
            // 사용자 지정 2026-12-04: 최대 크기에서도 작게 들려 효과음 기본 크기를 1로 올리고, 설정의 효과음 크기를 곱한다.
            _soundEffects.volume = SettingsScreen.EffectsVolume;
            _soundEffects.PlayOneShot(clip, Mathf.Clamp01(volumeScale));
        }

        /// <summary>재생 중인 효과음을 모두 끊는다(F8 영상에서 화면이 꺼지는 순간 소리도 함께 끊을 때).</summary>
        public void StopSoundEffects()
        {
            if (_soundEffects != null) _soundEffects.Stop();
        }

        /// <summary>컴퓨터 검색창의 타이핑 구간음을 중첩 재생하지 않는다.</summary>
        public void PlayComputerTypingSound()
        {
            if (ComputerKeyboardInputSound == null) return;
            if (_computerTypingSource == null)
            {
                _computerTypingSource = gameObject.AddComponent<AudioSource>();
                _computerTypingSource.playOnAwake = false;
                _computerTypingSource.loop = false;
                _computerTypingSource.spatialBlend = 0f;
            }
            if (_computerTypingSource.isPlaying) return;
            _computerTypingSource.volume = 0.7f * SettingsScreen.EffectsVolume;
            _computerTypingSource.clip = ComputerKeyboardInputSound;
            _computerTypingSource.Play();
        }

        /// <summary>컴퓨터 화면이 열려 있는 동안만 작동 환경음을 반복 재생한다.</summary>
        public void StartComputerAmbience()
        {
            if (ComputerAmbienceSound == null) return;
            if (_computerAmbienceSource == null)
            {
                _computerAmbienceSource = gameObject.AddComponent<AudioSource>();
                _computerAmbienceSource.playOnAwake = false;
                _computerAmbienceSource.loop = true;
                _computerAmbienceSource.spatialBlend = 0f;
            }
            _computerAmbienceSource.volume = 0.4f * SettingsScreen.EffectsVolume;
            if (_computerAmbienceSource.clip != ComputerAmbienceSound)
            {
                _computerAmbienceSource.Stop();
                _computerAmbienceSource.clip = ComputerAmbienceSound;
            }
            if (!_computerAmbienceSource.isPlaying) _computerAmbienceSource.Play();
        }

        public void StopComputerAmbience()
        {
            if (_computerAmbienceSource != null && _computerAmbienceSource.isPlaying)
                _computerAmbienceSource.Stop();
        }

        /// <summary>전화 통화 중에는 저음의 수화기 라인음을 반복하고, 통화가 끝나면 중단한다.</summary>
        public void StartPhoneLineAmbience()
        {
            if (PhoneLineBaseSound == null) return;
            if (_phoneLineSource == null)
            {
                _phoneLineSource = gameObject.AddComponent<AudioSource>();
                _phoneLineSource.playOnAwake = false;
                _phoneLineSource.loop = true;
                _phoneLineSource.spatialBlend = 0f;
            }
            _phoneLineSource.volume = 0.15f * SettingsScreen.EffectsVolume;
            if (_phoneLineSource.clip != PhoneLineBaseSound)
            {
                _phoneLineSource.Stop();
                _phoneLineSource.clip = PhoneLineBaseSound;
            }
            if (!_phoneLineSource.isPlaying) _phoneLineSource.Play();
        }

        public void StopPhoneLineAmbience()
        {
            if (_phoneLineSource != null && _phoneLineSource.isPlaying)
                _phoneLineSource.Stop();
        }

        /// <summary>상대방 음성 효과의 최대 크기. 실제 크기는 음파 세기(SetPhoneCallerVoiceLevel)에 따라 오르내린다.</summary>
        private const float PhoneCallerVoiceMaxVolume = 1f;

        /// <summary>
        /// 전화 상대방 대사가 표시될 때 음성 효과를 반복 재생한다(사용자 지정 2026-12-04: 음파에 맞춰).
        /// 소리 크기는 처음에 0이고, 화면 음파가 출렁이는 만큼 SetPhoneCallerVoiceLevel이 키운다.
        /// </summary>
        public void PlayPhoneCallerVoice()
        {
            if (PhoneCallerVoiceSound == null) return;
            if (_phoneVoiceSource == null)
            {
                _phoneVoiceSource = gameObject.AddComponent<AudioSource>();
                _phoneVoiceSource.playOnAwake = false;
                _phoneVoiceSource.spatialBlend = 0f;
                _phoneVoiceSource.priority = 32;
            }
            _phoneVoiceSource.loop = true;
            _phoneVoiceSource.volume = 0f;
            if (_phoneVoiceSource.clip != PhoneCallerVoiceSound)
            {
                _phoneVoiceSource.Stop();
                _phoneVoiceSource.clip = PhoneCallerVoiceSound;
            }
            if (!_phoneVoiceSource.isPlaying) _phoneVoiceSource.Play();
        }

        /// <summary>음파 세기(0~1)에 맞춰 상대방 음성 크기를 부드럽게 따라가게 한다. 매 프레임 호출한다.</summary>
        public void SetPhoneCallerVoiceLevel(float level)
        {
            if (_phoneVoiceSource == null || !_phoneVoiceSource.isPlaying) return;
            float target = PhoneCallerVoiceMaxVolume * SettingsScreen.EffectsVolume * Mathf.Clamp01(level);
            _phoneVoiceSource.volume = Mathf.MoveTowards(_phoneVoiceSource.volume, target, Time.unscaledDeltaTime * 6f);
        }

        public void StopPhoneCallerVoice()
        {
            if (_phoneVoiceSource != null && _phoneVoiceSource.isPlaying)
                _phoneVoiceSource.Stop();
        }

        /// <summary>F8 영상 마지막 장면에서 배경음을 끈다(화면이 꺼지는 순간부터 녹화가 끝날 때까지).</summary>
        private bool _trailerEndingSilence;
        /// <summary>F8 영상: 카드게임 → 사무실 전환 중(검은 화면) 사무실 배경음·전화벨을 잠시 멈춘다.</summary>
        private bool _trailerOfficeAudioHeld;
        /// <summary>F8 도입 나레이션의 검은 화면이 사무실을 가리고 있다(전화벨을 미룬다).</summary>
        private bool _trailerNarrationCovering;
        private AudioSource _phoneRingSource;
        private AudioSource _typewriterKeySource;

        /// <summary>이번 울림에서 벨소리를 이미 한 번 다 틀었다(F8 영상에서 반복하지 않을 때).</summary>
        private bool _phoneRingEpisodePlayed;

        /// <summary>
        /// 책상의 전화가 울리는 동안 벨소리를 반복하고, 울림이 멈추면 끊는다.
        /// F8 영상에서는 벨소리 파일을 한 번만 튼다(파일 하나에 벨이 두 번 울린다, 사용자 지정 2026-12-07).
        /// </summary>
        private void UpdatePhoneRingAudio(bool ringing)
        {
            if (PhoneRingSound == null) return;
            if (_phoneRingSource == null)
            {
                if (!ringing) return;
                _phoneRingSource = gameObject.AddComponent<AudioSource>();
                _phoneRingSource.playOnAwake = false;
                _phoneRingSource.spatialBlend = 0f;
                _phoneRingSource.clip = PhoneRingSound;
            }
            _phoneRingSource.volume = 0.7f * SettingsScreen.EffectsVolume;
            if (!ringing)
            {
                if (_phoneRingSource.isPlaying) _phoneRingSource.Stop();
                _phoneRingEpisodePlayed = false;
                return;
            }
            _phoneRingSource.loop = !_trailerRecordingMode;
            if (_phoneRingSource.isPlaying) return;
            if (_trailerRecordingMode && _phoneRingEpisodePlayed) return;
            _phoneRingSource.Play();
            _phoneRingEpisodePlayed = true;
        }

        /// <summary>
        /// 수화기 내리는 소리 파일은 앞쪽이 거의 비어 있고 '탁' 소리가 1.65초쯤에 난다.
        /// 수화기 내려놓는 동작(0.8초)이 끝나는 순간에 맞도록 앞부분을 건너뛰고 튼다(사용자 지정 2026-12-07: 한 박자 느림).
        /// </summary>
        private const float HandsetHangUpSkipSeconds = 0.85f;
        private AudioSource _handsetSource;

        public void PlayHandsetHangUpSound()
        {
            if (HandsetHangUpSound == null) return;
            if (_handsetSource == null)
            {
                _handsetSource = gameObject.AddComponent<AudioSource>();
                _handsetSource.playOnAwake = false;
                _handsetSource.loop = false;
                _handsetSource.spatialBlend = 0f;
            }
            _handsetSource.Stop();
            _handsetSource.clip = HandsetHangUpSound;
            _handsetSource.volume = SettingsScreen.EffectsVolume;
            _handsetSource.time = Mathf.Min(HandsetHangUpSkipSeconds, Mathf.Max(0f, HandsetHangUpSound.length - 0.05f));
            _handsetSource.Play();
        }

        /// <summary>최종 보고서에 단서 이름을 칠 때 타자기 타건음(겹쳐 재생하지 않는다).</summary>
        public void PlayTypewriterKeySound()
        {
            if (TypewriterKeySound == null) return;
            if (_typewriterKeySource == null)
            {
                _typewriterKeySource = gameObject.AddComponent<AudioSource>();
                _typewriterKeySource.playOnAwake = false;
                _typewriterKeySource.loop = false;
                _typewriterKeySource.spatialBlend = 0f;
            }
            if (_typewriterKeySource.isPlaying) return;
            _typewriterKeySource.volume = 0.9f * SettingsScreen.EffectsVolume;
            _typewriterKeySource.clip = TypewriterKeySound;
            _typewriterKeySource.Play();
        }

        public void StopTypewriterKeySound()
        {
            if (_typewriterKeySource != null && _typewriterKeySource.isPlaying) _typewriterKeySource.Stop();
        }

        /// <summary>타자기 글자 연출에 줄바꿈(3종 중 무작위)·문단바꿈 소리를 붙인다. 나레이션·최종 보고서 공통.</summary>
        public void ApplyTypewriterBreakSounds(TypewriterText typewriter)
        {
            if (typewriter == null) return;
            typewriter.LineBreakSound = TypewriterLineBreakSound;
            typewriter.LineBreakSounds = TypewriterLineBreakSounds;
            typewriter.ParagraphBreakSound = TypewriterParagraphBreakSound;
        }

        /// <summary>카드를 고르거나 건드릴 때 두 가지 소리 중 하나를 무작위로 낸다.</summary>
        public void PlayCardTouchSound()
        {
            var clip = UnityEngine.Random.value < 0.5f ? CardTouchSoundA : CardTouchSoundB;
            PlaySound(clip != null ? clip : CardHandlingSound);
        }

        /// <summary>배경음 기본 크기(설정의 배경음 크기를 곱한다).</summary>
        private const float BackgroundMusicVolume = 0.6f;

        private AudioSource NewMusicSource()
        {
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            source.spatialBlend = 0f;
            // 효과음이 많이 겹쳐도 배경음이 먼저 끊기지 않게 가장 높은 우선순위를 준다.
            source.priority = 0;
            source.volume = 0f;
            return source;
        }

        private void SyncBackgroundMusic()
        {
            // 화면마다 배경음: 타이틀·메인화면(책상)·현장 조사(Mystery in elegance)·회의 카드게임. 엔딩에서는 끈다.
            // 다른 효과음이 나도 배경음은 그 화면에 있는 동안 계속 이어진다.
            // F8 영상: 도입 나레이션 동안과 마지막 장면(화면이 꺼진 뒤)은 화면 배경음 대신 타이틀 음악만 들린다.
            AudioClip desired = _trailerEndingSilence || _trailerNarrationCovering || _trailerOfficeAudioHeld ? null : Current switch
            {
                View.Title => TitleMusicSound,
                View.Desk => MainScreenMusicSound,
                View.Board => InvestigationMusicSound,
                // 회의 전 카드 고르기(아직 조사 단계)는 현장 배경음을 이어 틀고, 회의(카드게임)가 시작되면 카드게임 배경음으로 바꾼다.
                View.Meeting => Session != null && Session.State.CurrentPhase == GamePhase.Meeting ? CardGameMusicSound : InvestigationMusicSound,
                _ => null
            };
            // F8 영상의 타이틀 음악이 따로 계속 흐르므로, 영상 중 타이틀 화면에서는 화면 배경음을 겹쳐 틀지 않는다.
            if (_trailerRecordingMode && desired == TitleMusicSound) desired = null;

            // 사용자 지정 2026-12-07: 화면이 바뀌면 곡을 뚝 끊지 않고 겹쳐서 바꾼다(이전 곡은 서서히 줄고 새 곡은 서서히 커진다).
            // 곡마다 소리원을 따로 두고, 줄어든 곡은 멈춤이 아니라 일시정지해 두었다가 그 화면에 돌아오면 듣던 곳부터 이어 튼다.
            if (desired != null && !_musicSources.ContainsKey(desired))
            {
                var source = NewMusicSource();
                source.clip = desired;
                _musicSources[desired] = source;
            }

            float full = BackgroundMusicVolume * SettingsScreen.MusicVolume;
            float step = MusicFadeStep(full);
            foreach (var pair in _musicSources)
            {
                var source = pair.Value;
                if (source == null) continue;
                if (pair.Key == desired)
                {
                    if (!source.isPlaying && desired.loadState != AudioDataLoadState.Loading)
                    {
                        if (source.time > 0f) source.UnPause();
                        else source.Play();
                    }
                    source.volume = Mathf.MoveTowards(source.volume, full, step);
                }
                else if (source.isPlaying)
                {
                    source.volume = Mathf.MoveTowards(source.volume, 0f, step);
                    if (source.volume <= 0.0001f) source.Pause();
                }
            }
            _activeBackgroundMusic = desired;
        }

        /// <summary>배경음을 겹쳐 바꾸는 시간(초). 이 시간 동안 이전 곡은 0까지 줄고 새 곡은 최대 크기까지 커진다.</summary>
        private const float MusicCrossfadeSeconds = 1.5f;
        private readonly Dictionary<AudioClip, AudioSource> _musicSources = new Dictionary<AudioClip, AudioSource>();

        private static float MusicFadeStep(float fullVolume) =>
            Time.unscaledDeltaTime / MusicCrossfadeSeconds * Mathf.Max(fullVolume, 0.01f);

        // ── 첫 의뢰 안내 자막(사용자 지정 2026-12-04) ──
        // 첫 의뢰를 마칠 때까지만, 화면에 처음 들어갈 때 단축키·할 일 안내를 위쪽 자막 칸에 한 줄씩 3초 넘게 보인다.
        // 키 이름은 설정에서 바꾼 키를 그대로 쓴다. F8 영상에는 나오지 않는다.
        private const float FirstContractTipSeconds = 3.5f;
        private readonly HashSet<string> _firstContractTipsQueued = new HashSet<string>();
        private readonly Queue<string> _firstContractTips = new Queue<string>();
        private GameSession _firstContractTipSession;
        private float _nextFirstContractTipAt;

        private static string KeyName(GameKeyAction action) => GameKeyBindings.GetDisplayName(action);

        private void QueueFirstContractTips(string id, params string[] tips)
        {
            if (!_firstContractTipsQueued.Add(id)) return;
            foreach (var tip in tips) _firstContractTips.Enqueue(tip);
        }

        private void UpdateFirstContractTips()
        {
            var s = Session;
            if (s == null || _trailerRecordingMode || _autoPlaySession) return;
            if (_firstContractTipSession != s)
            {
                _firstContractTipSession = s;
                _firstContractTipsQueued.Clear();
                _firstContractTips.Clear();
            }
            // 첫 의뢰를 마치면(지난 의뢰가 생기면) 더 이상 안내하지 않는다.
            if (s.LastContract != null || s.IsGameOver)
            {
                _firstContractTips.Clear();
                return;
            }
            if (_phone.InCall || _cameraMoving || _unfoldTransition) return;

            if (Current == View.Desk)
            {
                if (s.State.CurrentPhase == GamePhase.Idle)
                    QueueFirstContractTips("desk-idle",
                        "전화가 울리면 전화기를 눌러 조직의 의뢰를 받으세요.",
                        $"{KeyName(GameKeyAction.ToggleContractReport)}: 의뢰 보고서 · {KeyName(GameKeyAction.Back)}: 뒤로 · "
                        + $"{KeyName(GameKeyAction.SaveGame)}: 저장 · {KeyName(GameKeyAction.LoadGame)}: 불러오기");
                else if (s.State.CurrentPhase == GamePhase.Investigation && !s.State.IsTimeBlockEnded)
                    QueueFirstContractTips("desk-investigation", "책상 위 게임보드를 눌러 사건 현장으로 가세요.");
            }
            else if (Current == View.Board)
            {
                QueueFirstContractTips("board",
                    "단서를 모으세요. 방의 물건을 조사하고, 인물에게 말을 걸어 증언을 들으세요.",
                    $"{KeyName(GameKeyAction.MoveForward)}{KeyName(GameKeyAction.MoveLeft)}{KeyName(GameKeyAction.MoveBackward)}{KeyName(GameKeyAction.MoveRight)}: 이동 · "
                    + $"{KeyName(GameKeyAction.Interact)}: 조사·대화 · 마우스: 시점 · {KeyName(GameKeyAction.ShowCursor)}: 커서 보이기",
                    $"{KeyName(GameKeyAction.ToggleContractReport)}: 의뢰 보고서 — 모은 단서로 사건의 진실을 문단마다 적으세요.",
                    "조사를 마치면 담당 경찰에게 말을 걸어 회의를 열 수 있습니다.");
            }
            else if (Current == View.Meeting && s.State.CurrentPhase == GamePhase.Meeting)
            {
                QueueFirstContractTips("meeting",
                    "카드를 위로 끌면 제시합니다. 옆으로 밀어 뒤집으면 왜곡해서 낼 수 있습니다.",
                    "의뢰인의 조건은 보고서가 아니라 이 카드게임에서 맞춥니다. 거짓이 들키면 의심도가 오릅니다.",
                    "카드를 아래로 끌면 은폐합니다. 다 냈으면 「차례 넘기기」 도장을 누르세요.");
            }

            if (_firstContractTips.Count == 0 || Time.unscaledTime < _nextFirstContractTipAt) return;
            ShowVideoCaption(_firstContractTips.Dequeue(), FirstContractTipSeconds);
            _nextFirstContractTipAt = Time.unscaledTime + FirstContractTipSeconds + 0.4f;
        }

        // ── F8 영상 타이틀 음악(사용자 지정 2026-12-04) ──
        // 도입 나레이션부터 끝까지 한 곡을 계속 틀어 두고, 다른 배경음이 들리는 동안만 크기를 0으로 줄인다.
        // 마지막 장면(최종 보고서 뒤 대사)에서 다시 들리고 타이틀 화면까지 이어진 뒤, 타이틀 화면 3초부터 5초까지 서서히 0이 된다.
        private AudioSource _trailerTitleMusicSource;
        /// <summary>0 이상이면 F8 타이틀 음악 크기를 이 비율(0~1)로 고정한다(타이틀 화면의 페이드아웃).</summary>
        private float _trailerTitleMusicOverride = -1f;

        private void UpdateTrailerTitleMusic()
        {
            if (!_trailerRecordingMode || TitleMusicSound == null)
            {
                if (_trailerTitleMusicSource != null && _trailerTitleMusicSource.isPlaying) _trailerTitleMusicSource.Stop();
                return;
            }
            if (_trailerTitleMusicSource == null) _trailerTitleMusicSource = NewMusicSource();
            if (_trailerTitleMusicSource.clip != TitleMusicSound) _trailerTitleMusicSource.clip = TitleMusicSound;
            if (!_trailerTitleMusicSource.isPlaying && TitleMusicSound.loadState != AudioDataLoadState.Loading)
                _trailerTitleMusicSource.Play();

            // 다른 배경음이 들리는 화면이면 0, 아니면 최대 크기. 화면 배경음과 같은 속도로 겹쳐 바꾼다.
            bool otherMusicAudible = _activeBackgroundMusic != null || _trailerOfficeAudioHeld;
            float level = _trailerTitleMusicOverride >= 0f ? _trailerTitleMusicOverride : otherMusicAudible ? 0f : 1f;
            float full = BackgroundMusicVolume * SettingsScreen.MusicVolume;
            _trailerTitleMusicSource.volume = Mathf.MoveTowards(_trailerTitleMusicSource.volume, full * level, MusicFadeStep(full));
        }

        private void UpdateInvestigationEndAudio()
        {
            if (Session == null || Session.State.CurrentPhase != GamePhase.Investigation || !Session.State.IsTimeBlockEnded)
                return;

            if (_investigationEndTrackedSession != Session)
            {
                _investigationEndTrackedSession = Session;
                _investigationEndPlayedKey = null;
            }

            string key = $"{Session.State.CurrentDay}:{Session.State.CurrentTimeBlock}";
            if (key == _investigationEndPlayedKey) return;
            _investigationEndPlayedKey = key;
            PlaySound(InvestigationEndSound);
        }

#if UNITY_EDITOR
        private void LoadMissingSoundAssetsInEditor()
        {
            AudioClip Load(string fileName) => UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/03_Sound/" + fileName);
            if (NpcDialogueStartSound == null) NpcDialogueStartSound = Load("npc_start_1.wav");
            if (ComputerSearchCompleteSound == null) ComputerSearchCompleteSound = Load("computer_beep_1.wav");
            if (ComputerKeyboardInputSound == null) ComputerKeyboardInputSound = Load("Keyboard_typing_1.wav");
            if (ComputerAmbienceSound == null) ComputerAmbienceSound = Load("Machine_hum_3.wav");
            if (GunshotSound == null) GunshotSound = Load("handgun_shot_1.wav");
            if (ReportPageTurnSound == null) ReportPageTurnSound = Load("Page_flip_2.wav");
            if (BoardClueMoveSound == null) BoardClueMoveSound = Load("사건보드_단서이동.wav");
            if (PoliceSuspicionAlertSound == null) PoliceSuspicionAlertSound = Load("police_alert_1.wav");
            if (TypewriterLineBreakSound == null) TypewriterLineBreakSound = Load("typewriter_ding_1.wav");
            if (TypewriterLineBreakSounds == null || TypewriterLineBreakSounds.Length == 0 || Array.TrueForAll(TypewriterLineBreakSounds, c => c == null))
                TypewriterLineBreakSounds = new[] { Load("타자기_줄바꿈_01.wav"), Load("타자기_줄바꿈_02.wav"), Load("타자기_줄바꿈_03.wav") };
            if (TypewriterParagraphBreakSound == null) TypewriterParagraphBreakSound = Load("타자기_문단바꿈.wav");
            if (CardHandlingSound == null) CardHandlingSound = Load("card_thump_1.wav");
            if (CardFlipSound == null) CardFlipSound = Load("카드게임_카드뒤집을때소리.wav");
            if (CardPresentSound == null) CardPresentSound = Load("카드게임_카드내는소리.wav");
            if (TypewriterKeySound == null) TypewriterKeySound = Load("타자기치는소리(플레이어가최종보고서글쓸때).wav");
            if (TypewriterPrintingSound == null) TypewriterPrintingSound = Load("타자기글써지는소리.wav");
            if (CardTouchSoundA == null) CardTouchSoundA = Load("카드게임_카드건들때소리_01.wav");
            if (CardTouchSoundB == null) CardTouchSoundB = Load("카드게임_카드건들때소리_02.wav");
            if (PhoneRingSound == null) PhoneRingSound = Load("전화오는소리.wav");
            if (HandsetPickUpSound == null) HandsetPickUpSound = Load("수화기드는소리.wav");
            if (HandsetHangUpSound == null) HandsetHangUpSound = Load("수화기내리는소리.wav");
            if (ReportOpenSound == null) ReportOpenSound = Load("의뢰보고서 여는소리.wav");
            if (ReportBundleSound == null) ReportBundleSound = Load("보고서 뭉치소리.wav");
            if (ReportClueSelectSound == null) ReportClueSelectSound = Load("의뢰보고서_단서선택소리.wav");
            if (ReportClueListSound == null) ReportClueListSound = Load("의뢰보고서_단소목록소리.wav");
            if (TitleButtonHoverSound == null) TitleButtonHoverSound = Load("타이틀버튼소리.wav");
            if (TitleButtonClickSound == null) TitleButtonClickSound = Load("타이틀 버튼.wav");
            if (BoardObjectInteractSound == null) BoardObjectInteractSound = Load("게임보드_단서_상호작용소리.wav");
            if (MouseClickSound == null) MouseClickSound = Load("Mouse_click_1.wav");
            if (TitleMusicSound == null) TitleMusicSound = Load("타이틀배경소리.mp3");
            if (MainScreenMusicSound == null) MainScreenMusicSound = Load("메인화면배경소리.mp3");
            if (CardGameMusicSound == null) CardGameMusicSound = Load("카드게임배경소리.mp3");
            if (PhoneChoiceSelectSound == null) PhoneChoiceSelectSound = Load("전화_선택지선택.wav");
            if (PhoneLineBaseSound == null) PhoneLineBaseSound = Load("전화_상대방소리_베이스.wav");
            if (PhoneCallerVoiceSound == null) PhoneCallerVoiceSound = Load("전화_상대방소리_음파에맞춰사ㅓ.wav");
            if (InvestigationEndSound == null) InvestigationEndSound = Load("조사 종료 소리.wav");
            if (MeetingResultTransitionSound == null) MeetingResultTransitionSound = Load("회의결과.wav");
            if (InvestigationMusicSound == null) InvestigationMusicSound = Load("Mystery in elegance_1.mp3");
        }
#endif

        public void Toast(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            // 사용자 지정 2026-12-04: F8 영상 녹화 중에는 알림을 화면에 띄우지 않는다(기록에만 남긴다).
            if (_trailerRecordingMode)
            {
                Log(message);
                return;
            }
            _toastText.text = message;
            _toastLayer.gameObject.SetActive(true);
            _toastUntil = Time.time + 3.5f;
            Log(message);
        }

        public void Log(string message)
        {
            _log.Add(message);
            if (_log.Count > 9) _log.RemoveAt(0);
        }

        // ───────────────────────── 화면 전환 ─────────────────────────

        private void ShowTitle()
        {
            Current = View.Title;
            ClearLayers();
            LeaveGiantBoard();
            MainCamera.transform.SetPositionAndRotation(_boardCamPos, _boardCamRot);
            // 사용자 시안(2026-12-01) 타이틀: 새 게임 · 이어하기(가장 최근 저장) · 설정 · 게임 종료.
            _title.Show(_hudLayer, new[]
            {
                new TitleScreen.Item { Label = "새 게임", Run = () => StartNewSession(Environment.TickCount & int.MaxValue) },
                new TitleScreen.Item { Label = "이어하기", Run = LoadGame, Enabled = AnySave },
                new TitleScreen.Item { Label = "설정", Run = () => _settings.Open(_modalLayer) },
                new TitleScreen.Item { Label = "게임 종료", Run = QuitGame }
            });
        }

        private void StartNewSession(int seed)
        {
            ResetTrailerState();
            _clueGainLog.Clear();
            _seed = seed;
            Session = new GameSession(new GameSessionConfig { RandomSeed = _seed, AiProvider = OpenAiCompatibleAiContentProvider.CreateFromEnvironmentOrNull() });
            Session.StartNewGame();
            Session.CompletePrologue();
            _resultShownFor = null;
            Log($"새 세션 시작(시드 {_seed}). 조카의 일기·사망 관련 보고서 확보.");
            GoDesk();
            AutoSave(); // 06: 새 게임 시작 직후 자동 저장
        }

        private static void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        public void GoDesk()
        {
            _caseBoard?.CloseVisuals();
            Desk?.RestoreMainCameraAfterCaseBoard(MainCamera);
            Desk?.SetCaseBoardFocusOcclusion(false);
            _deskFocused = false;
            CloseWindow();
            _field.CloseDialogue();
            _field.HideWorldUi();
            Current = View.Desk;
            LeaveGiantBoard();
            Desk?.ResetGameBoardFoldedPose();
            MainCamera.transform.SetPositionAndRotation(Desk.CameraPose.position, Desk.CameraPose.rotation);
            RefreshHud();
        }

        public void GoBoard()
        {
            if (Session.State.CurrentPhase != GamePhase.Investigation) { Toast("진행 중인 조사가 없습니다. 전화로 의뢰를 받으세요."); return; }
            if (Current != View.Board) _clueGainLog.Clear();
            // 책상에서 사건보드 탭이 열린 채 현장으로 전환되면 입력 차단 상태가 남는다.
            _caseBoard?.CloseVisuals();
            Desk?.RestoreMainCameraAfterCaseBoard(MainCamera);
            Desk?.SetCaseBoardFocusOcclusion(false);
            CloseWindow();
            Current = View.Board;
            Board.SyncPieces(Session, animate: false);
            Board.SyncObjects(Session);
            EnterGiantBoard();
            // 탐사 카메라는 캐릭터 뒤쪽 45도에서 시작해, 마우스(오른쪽 드래그)로 돌린다. 들어올 때는 그 자리로 바로 놓는다.
            var me = Board.PlayerPiece(Session);
            if (me != null)
            {
                var fwd = me.forward; fwd.y = 0;
                float playerForwardYaw = fwd.sqrMagnitude < 0.01f
                    ? 0f
                    : Quaternion.LookRotation(fwd).eulerAngles.y;

                if (_trailerRecordingMode)
                {
                    // F8에서는 처음 현장에 들어온 방향으로 카메라를 잠그고, 마우스 조작 없이 플레이어만 따라간다.
                    // 카메라 거리는 고정하고, 체스말이 이동 방향을 바꾸면 항상 그 뒤쪽을 유지한다.
                    _trailerCameraPoseCaptured = true;
                    _camYaw = playerForwardYaw;
                    _camPitch = TrailerCameraPitch;
                    _camDistance = TrailerCameraDistance;
                    _boardCameraInputAllowed = false;
                }
                else
                {
                    _camYaw = playerForwardYaw;
                }

                CameraPose(me, out _boardCamPos, out _boardCamRot);
            }
            // 펼치기 코루틴 중에는 현재 보드 위 카메라를 유지한다.
            if (!_unfoldTransition)
                MainCamera.transform.SetPositionAndRotation(_boardCamPos, _boardCamRot);
            Board.HighlightRooms(Session);
            Board.ShowExchanges(Session);
            RefreshHud();
        }

        public void GoMeeting()
        {
            CloseWindow();
            Current = View.Meeting;
            RefreshHud();
            _meeting.Open();
        }

        /// <summary>화면 아래 대화창(09 §3)에 여러 화자의 대사를 한 장씩 보인다. 회의 반응·발언에도 쓴다.</summary>
        public void ShowDialogue(IList<(string speaker, string line)> pages, IList<(string label, Action act)> choices = null)
        {
            if (pages == null || pages.Count == 0) return;
            _dialogueOpenedFrame = Time.frameCount;
            _field.ShowPages(pages, choices);
        }

        public void CloseWindow(bool keepComputerAmbience = false)
        {
            if (!keepComputerAmbience) StopComputerAmbience();
            _finalReport?.DestroyVisual();
            _report?.DestroyVisual();
            Ui.Clear(WindowLayer);
            if (Stage != null) Stage.Hide();
        }

        public void OpenWindow(Action open)
        {
            CloseWindow();
            open();
        }

        /// <summary>
        /// 최종 보고서에서 나갈 때 보고서 완료 후 전화 질문 대기 상태라면,
        /// 책상으로 돌아가지 않고 전화기로 곧장 이동해 수화기를 들고 통화를 시작한다.
        /// </summary>
        public void ExitFinalReport()
        {
            bool shouldStartPostReportCall =
                Session != null
                && Session.FinalReport != null
                && Session.FinalReport.Report.IsComplete
                && Session.PostReport.PhoneStage == PhoneCallStage.AwaitingAnswer
                && _phone != null
                && !_phone.InCall;

            if (shouldStartPostReportCall)
            {
                _deskFocused = false;
                if (Desk != null && Desk.CameraPose != null)
                {
                    _phone.SetReturnPose(
                        Desk.CameraPose.position,
                        Desk.CameraPose.rotation,
                        Desk.CameraFov ?? _defaultFov);
                }

                // StartPhoneCall 내부에서 종이를 제거하고 전화기 줌인·수화기 들기·대사 표시를 시작한다.
                StartPhoneCall();
                return;
            }

            CloseWindow();
            RefreshHud();
        }

        private void ClearLayers()
        {
            _meetingResultOpen = false;
            _contractResultOpen = false;
            _caseBoard?.CloseVisuals();
            Desk?.RestoreMainCameraAfterCaseBoard(MainCamera);
            Desk?.SetCaseBoardFocusOcclusion(false);
            _deskFocused = false;
            _finalReport?.DestroyVisual();
            _report?.DestroyVisual();
            Ui.Clear(_hudLayer);
            Ui.Clear(WindowLayer);
            Ui.Clear(_modalLayer);
            _field.CloseDialogue();
            _field.HideWorldUi();
        }

        /// <summary>모든 상태 변경 뒤 호출. 엔딩·의뢰 종료를 먼저 확인하고 HUD를 다시 그린다.</summary>
        public void AfterStateChange(bool animatePieces = true)
        {
            if (Session == null) return;
            UpdatePoliceSuspicionAudio();
            // 행동·시간·NPC 갱신, 회의 반응·의문 처리, 의뢰 결과, 메인 서사 선택·엔딩이 확정된 직후 자동 저장(06).
            AutoSave();
            if (Session.Endings.ExecutedEnding.HasValue && Current != View.Ending && ShouldShowEnding())
            {
                ShowEnding();
                return;
            }

            if (Session.LastContract != null && Session.CurrentContract == null && _resultShownFor != Session.LastContract.ContractId)
            {
                _resultShownFor = Session.LastContract.ContractId;
                Current = View.Desk;
                // F8 영상: 카드게임에서 사무실로 넘어가는 순간 카드게임 음악·사무실 음악·전화벨이 한꺼번에 겹치지 않게,
                // 영상이 검은 화면을 걷을 때까지 사무실 쪽 소리를 잠시 멈춰 둔다(사용자 지정 2026-12-07).
                if (_trailerRecordingMode) _trailerOfficeAudioHeld = true;
                // 현장 플레이 동안 키운 책상 프리팹을 결과 화면을 보여 주기 전에 반드시 원래 크기·위치로 복구한다.
                // 복구하지 않으면 Desk.CameraPose와 전화기 포커스가 확대된 책상 좌표에 남는다.
                LeaveGiantBoard();
                Desk?.SetCaseBoardFocusOcclusion(false);
                if (Desk != null && Desk.CameraPose != null)
                    MainCamera.transform.SetPositionAndRotation(Desk.CameraPose.position, Desk.CameraPose.rotation);
                ShowResult();
                RefreshHud();
                return;
            }

            if (Current == View.Board)
            {
                // 대화 중에는 말을 걷게 하지 않는다 — 말하던 NPC가 대사 도중 떠나 버리지 않게, 대화창이 닫힌 뒤에 옮긴다.
                if (_holdPiecesForDialogue || _field.DialogueOpen) _pieceSyncPending = true;
                else Board.SyncPieces(Session, animatePieces);
                Board.SyncObjects(Session);
                Board.HighlightRooms(Session);
                Board.ShowExchanges(Session);
            }
            if (Current == View.Meeting && Session.State.CurrentPhase == GamePhase.Investigation)
                GoBoard();
            RefreshHud();
        }

        private void UpdatePoliceSuspicionAudio()
        {
            if (Session == null) return;
            if (_policeAlertTrackedSession != Session)
            {
                _policeAlertTrackedSession = Session;
                _policeHighAlertIds.Clear();
                foreach (var id in PoliceRoster.AllPoliceIds)
                {
                    if (!Session.PoliceLife.IsAlive(id)) continue;
                    if (Session.PoliceSuspicion.GetSuspicion(id, Session.PlayerId) >= PolicePursuitController.HighSuspicionThreshold)
                        _policeHighAlertIds.Add(id);
                }
                return;
            }
            foreach (var id in PoliceRoster.AllPoliceIds)
            {
                if (!Session.PoliceLife.IsAlive(id)) { _policeHighAlertIds.Remove(id); continue; }
                bool isHigh = Session.PoliceSuspicion.GetSuspicion(id, Session.PlayerId) >= PolicePursuitController.HighSuspicionThreshold;
                if (!isHigh) { _policeHighAlertIds.Remove(id); continue; }
                if (_policeHighAlertIds.Add(id)) PlaySound(PoliceSuspicionAlertSound);
            }
        }

        private GameEndingType? _endingShown;

        private bool ShouldShowEnding() => Session.Endings.ExecutedEnding != _endingShown;

        // ───────────────────────── HUD ─────────────────────────

        public void RefreshHud()
        {
            // 책상 화면은 메인화면 배치 프리팹 카메라의 화각을 쓴다(현장·타이틀은 기본 화각).
            if (MainCamera != null && !_deskFocused && !_cameraMoving && !_unfoldTransition && !_phone.InCall)
                MainCamera.fieldOfView = Current == View.Desk && Desk != null && Desk.CameraFov.HasValue ? Desk.CameraFov.Value : _defaultFov;
            Ui.Clear(_hudLayer);
            Ui.Clear(_modalLayer);
            _hiddenDuringDialogue.Clear();
            if (Session == null) return;

            // 임시 위쪽 상태 막대·책상 버튼 목록은 없앴다(사용자 지정 2026-12-01). 책상은 물건 클릭, 현장은 09 HUD.
            if (Current == View.Board) BuildBoardHud();
            BuildLogPanel();
            if (_debugVisible) BuildDebugPanel(); else Ui.Clear(_debugLayer);
        }

        public static string StageName(MainCaseTruthStage stage) => stage switch
        {
            MainCaseTruthStage.PersonalTruth => "1. 개인적 진실",
            MainCaseTruthStage.SystemicTruth => "2. 체계의 진실",
            MainCaseTruthStage.PowerTruth => "3. 권력의 진실",
            MainCaseTruthStage.ExperimentTruth => "4. 실험의 진실",
            MainCaseTruthStage.DesignerTruth => "5. 설계자의 진실",
            _ => stage.ToString()
        };

        private void BuildBoardHud()
        {
            var s = Session;
            _field.BuildHud(_hudLayer, s, OpenTimeChoices);
            // F8 영상은 조사 메모의 선택지를 직접 진행하므로, 메모 창이 시간 경과·보고서 장면을 가리지 않게 띄우지 않는다.
            if (s.State.IsTimeBlockEnded && !_trailerRecordingMode)
            {
                // 조사 메모가 뜨면 보고서는 만질 수 없다(사용자 확정 2026-12-04). 열려 있던 보고서는 닫고 메모의 선택지로만 진행한다.
                if (_report != null && _report.IsOpen) CloseWindow();
                BuildBlockEndedModal();
            }
        }

        /// <summary>현장에서 조사 시간대가 끝나 조사 메모가 떠 있는 상태 — 이때는 의뢰 보고서를 열 수 없다.</summary>
        private bool InvestigationMemoShown =>
            Current == View.Board && Session != null && !_trailerRecordingMode
            && Session.State.CurrentPhase == GamePhase.Investigation && Session.State.IsTimeBlockEnded;

        /// <summary>
        /// 사용자 지정 2026-11-20: 모래시계(시계 패널)를 누르면 시간 보내기·조사 일찍 끝내기를 고른다. 이민 자격이 있으면 이민도 여기서 고른다.
        /// </summary>
        private void OpenTimeChoices()
        {
            var s = Session;
            if (s.State.CurrentPhase != GamePhase.Investigation || s.State.IsTimeBlockEnded) return;
            var choices = new List<(string, Action)>();
            foreach (int slots in new[] { 1, 2, 4 })
            {
                int n = slots;
                if (s.State.RemainingTimeSlots >= n)
                    choices.Add(($"{n * GameStateController.SlotMinutes}분 머무른다", () => Act(s.PassTime(n))));
            }
            choices.Add(("조사를 일찍 끝낸다 (이번 시간대 끝까지)", () => Act(s.EndInvestigationEarly())));
            if (s.CanEmigrate)
                choices.Add(("해외로 도주한다 (이민 — 게임이 끝난다)", () => _field.ShowDialogue("이민", new[] { "\"모든 것을 두고 이 나라를 떠난다. 돌아올 수 없다.\"" },
                    new List<(string, Action)> { ("떠난다", () => Act(s.Emigrate())), ("그만둔다", null) })));
            choices.Add(("그만둔다", null));
            _field.ShowDialogue("시간", new[] { $"남은 시간 {s.State.RemainingTimeSlots * GameStateController.SlotMinutes / 60}시간 {s.State.RemainingTimeSlots * GameStateController.SlotMinutes % 60}분" }, choices);
        }

        private void BuildBlockEndedModal()
        {
            // 조사 시간을 다 써서 '회의를 열까' 조사 메모가 뜨는 순간에 조사 종료 소리를 낸다(시간대마다 한 번, 사용자 지정 2026-12-07).
            UpdateInvestigationEndAudio();
            var overlay = Ui.Stretch(Ui.Rect(_modalLayer, "BlockEndedMemoOverlay"));
            var shade = overlay.gameObject.AddComponent<Image>();
            shade.color = new Color(0, 0, 0, 0.24f);

            var paper = Ui.Anchor(Ui.Rect(overlay, "InvestigationMemo"), 0.22f, 0.17f, 0.78f, 0.83f);
            ReportScreen.Sheet(paper, Art != null ? Art.ReportWriting : null, ReportScreen.WritingUv,
                new Color(0.94f, 0.91f, 0.83f, 1f));

            var heading = Ui.Label(paper, "조사 메모", 30, ReportScreen.Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(heading.rectTransform, 0.10f, 0.83f, 0.90f, 0.96f);
            var date = Ui.Label(paper, $"{Session.State.CurrentDay}일차 · {(Session.State.CurrentTimeBlock == TimeBlock.Morning ? "오전" : "오후")} 조사 기록", 18,
                ReportScreen.InkDim, TextAnchor.MiddleCenter);
            Ui.Anchor(date.rectTransform, 0.10f, 0.75f, 0.90f, 0.84f);
            var note = Ui.Label(paper, "이번 조사 시간대의 행동을 마쳤다. 다음 기록을 선택한다.", 19,
                ReportScreen.Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(note.rectTransform, 0.08f, 0.62f, 0.92f, 0.73f);

            var rule = Ui.Panel(paper, "MemoRule", new Color(ReportScreen.InkDim.r, ReportScreen.InkDim.g, ReportScreen.InkDim.b, 0.55f));
            Ui.Anchor(rule, 0.10f, 0.60f, 0.90f, 0.605f);

            var choices = Ui.Anchor(Ui.Rect(paper, "MemoEntries"), 0.12f, 0.12f, 0.88f, 0.55f);
            Ui.Vertical(choices, 14, 12);
            MemoChoice(choices, "회의를 연다 — 손패 5장을 고른다", GoMeeting);
            MemoChoice(choices, "회의 없이 다음 조사 시간대로 넘어간다", () => Act(Session.AdvanceToNextTimeBlock()));
            MemoChoice(choices, "책상으로 돌아가 보고서를 정리한다", GoDesk);
        }

        /// <summary>메모 종이 위의 선택 가능한 문장. 버튼 상자나 붉은 선택 배경 없이 잉크 문장으로 표시한다.</summary>
        private static void MemoChoice(RectTransform parent, string label, Action onClick)
        {
            var row = Ui.Rect(parent, "MemoEntry:" + label);
            var layout = row.gameObject.AddComponent<LayoutElement>();
            layout.minHeight = 42f;
            layout.preferredHeight = 42f;

            var hit = row.gameObject.AddComponent<Image>();
            hit.color = new Color(0, 0, 0, 0);
            var text = Ui.Label(row, "— " + label, 21, ReportScreen.Ink, TextAnchor.MiddleLeft);
            Ui.Stretch(text.rectTransform, 10, 2, 8, 2);

            var underline = Ui.Panel(row, "Underline",
                new Color(ReportScreen.InkDim.r, ReportScreen.InkDim.g, ReportScreen.InkDim.b, 0.28f));
            underline.anchorMin = new Vector2(0, 0);
            underline.anchorMax = new Vector2(1, 0);
            underline.offsetMin = new Vector2(8, 1);
            underline.offsetMax = new Vector2(-8, 2);
            underline.GetComponent<Image>().raycastTarget = false;

            var button = row.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = hit;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.92f, 0.89f, 0.81f, 1f);
            colors.pressedColor = new Color(0.84f, 0.80f, 0.71f, 1f);
            colors.selectedColor = colors.normalColor;
            button.colors = colors;
            button.onClick.AddListener(() => onClick?.Invoke());
        }

        private void BuildLogPanel()
        {
            // 일반 행동·알림 기록은 표시하지 않는다. 현장에서 새 단서를 얻었을 때만 패널을 만든다.
            if (Current != View.Board || _clueGainLog.Count == 0) return;

            var panel = Ui.Anchor(
                Ui.Panel(_hudLayer, "Log", new Color(0.015f, 0.018f, 0.022f, 0.46f)),
                0.53f, 0.006f, 0.98f, 0.142f);
            // 기록은 아래쪽의 보조 정보로만 보이고, 3D 책상 오브젝트 클릭을 막지 않는다.
            var panelImage = panel.GetComponent<Image>();
            if (panelImage != null) panelImage.raycastTarget = false;
            _hiddenDuringDialogue.Add(panel.gameObject);

            var heading = Ui.Label(panel, "기록", 13,
                new Color(0.72f, 0.73f, 0.70f, 0.58f), TextAnchor.MiddleLeft);
            Ui.Anchor(heading.rectTransform, 0.04f, 0.83f, 0.96f, 0.98f);

            var visibleLines = _clueGainLog.AsEnumerable().Reverse().Take(4).ToList();
            while (visibleLines.Count < 4) visibleLines.Add("");
            var t = Ui.Label(panel, string.Join("\n", visibleLines), 13,
                new Color(0.84f, 0.83f, 0.79f, 0.76f), TextAnchor.UpperLeft);
            if (Ui.ComputerFont != null)
            {
                var computerFont = Ui.TmpFont(Ui.ComputerFont);
                if (computerFont != null) t.font = computerFont;
            }
            Ui.Anchor(t.rectTransform, 0.04f, 0.05f, 0.96f, 0.80f);
            t.lineSpacing = 0f;
            t.margin = new Vector4(2, 1, 2, 1);
            t.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            t.overflowMode = TMPro.TextOverflowModes.Ellipsis;
        }

        // ───────────────────────── 조사 행동 ─────────────────────────

        public void Act(GameActionResult result, string successNote = null)
        {
            if (!result.Success) { Toast(PlaytestTexts.Failure(result.Failure)); AfterStateChange(); return; }
            ReportResult(result, successNote);
            AfterStateChange();
        }

        private void ReportResult(GameActionResult result, string successNote)
        {
            // 현장 화면에서 실제로 새로 확보된 자료만 전용 기록 패널에 남긴다.
            if (Current == View.Board)
            {
                foreach (string clueId in result.NewClueIds)
                    AddClueGainLog("단서 확보: " + PlaytestTexts.MaterialTitle(Session, clueId));
                foreach (string clueName in result.NewMainCaseClues)
                    AddClueGainLog("메인 사건 단서 확보: " + clueName);
            }

            var parts = new List<string>();
            if (!string.IsNullOrEmpty(successNote)) parts.Add(successNote);
            if (result.NewClueIds.Count > 0)
                parts.Add("새 자료: " + string.Join(", ", result.NewClueIds.Select(id => PlaytestTexts.MaterialTitle(Session, id))));
            if (result.ConfirmedByPoliceClueIds.Count > 0)
                parts.Add($"담당 경찰이 자료 {result.ConfirmedByPoliceClueIds.Count}건을 확인했다(소유는 그대로).");
            if (result.NewMainCaseClues.Count > 0)
                parts.Add("메인 사건 단서: " + string.Join(", ", result.NewMainCaseClues));
            if (result.TimeSpent > 0 && parts.Count == 0) parts.Add($"{result.TimeSpent}칸 사용. 새로 얻은 것은 없다.");
            if (parts.Count > 0) Toast(string.Join("  /  ", parts));
        }

        private void AddClueGainLog(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            _clueGainLog.Add(message);
            if (_clueGainLog.Count > 4) _clueGainLog.RemoveAt(0);
        }

        private void InvestigateObject(string objectId)
        {
            var result = Session.InvestigateObject(objectId);
            Act(result, result.Success && result.NewClueIds.Count == 0 && result.NewMainCaseClues.Count == 0
                ? $"{ContractContent.CaseCatalog.ObjectName(objectId)}: 특별한 것은 없다." : null);
        }

        private void ObserveNpc(string npcId)
        {
            var result = Session.Observe(npcId);
            if (!result.Success) { Act(result); return; }
            var o = Session.LastObservation;
            string held = o.HeldClueIds.Count == 0 ? "들고 있는 물건은 없다" : "들고 있는 것: " + string.Join(", ", o.HeldClueIds.Select(id => PlaytestTexts.MaterialTitle(Session, id)));
            string next = o.ScheduledRoom != null && o.ScheduledRoom != Session.Occupancy.GetRoom(npcId) ? $" 곧 {PlaytestTexts.Room(o.ScheduledRoom)} 쪽으로 갈 것 같다." : "";
            Act(result, $"{PlaytestTexts.TempName(Session, npcId)}을(를) 지켜봤다. {held}.{next}");
        }

        /// <summary>회유(07): 의뢰 보고서의 '인물 정보' 문단을 내용·증거 모두 통과해 실제 가해자를 식별한 뒤, 그 인물에게 의뢰당 1회.</summary>
        private void Persuade(string npcId)
        {
            var s = Session;
            var result = s.Persuade(npcId);
            if (!result.Success && result.Failure == GameActionFailure.InvalidInput)
            {
                Toast(s.Campaign.CulpritIdentified
                    ? "이 인물은 회유할 대상이 아니다(회유는 실제 가해자에게만, 의뢰당 1회)."
                    : "회유하려면 먼저 의뢰 보고서의 '인물 정보' 문단을 근거와 함께 완성해 가해자를 특정해야 합니다.");
                return;
            }
            Act(result, result.Success ? (s.LastPersuasion != null && s.LastPersuasion.Success ? "회유 성공 — 아는 정보를 털어놓는다." : "회유 실패.") : null);
        }

        private void ConfirmAbandon()
        {
            Ui.Clear(_modalLayer);
            var overlay = Ui.Stretch(Ui.Rect(_modalLayer, "AbandonPaperOverlay"));
            var shade = overlay.gameObject.AddComponent<Image>();
            shade.color = new Color(0, 0, 0, 0.38f);

            var paper = Ui.Anchor(Ui.Rect(overlay, "AbandonPaper"), 0.29f, 0.32f, 0.71f, 0.68f);
            ReportScreen.Sheet(paper, Art != null ? Art.ReportWriting : null, ReportScreen.WritingUv,
                new Color(0.93f, 0.90f, 0.82f, 0.98f));
            var heading = Ui.Label(paper, "의뢰를 포기할까요?", 24, ReportScreen.Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(heading.rectTransform, 0.07f, 0.65f, 0.93f, 0.88f);
            var note = Ui.Label(paper, "조직 신뢰도가 2 내려갑니다.", 18, ReportScreen.InkRed, TextAnchor.MiddleCenter);
            Ui.Anchor(note.rectTransform, 0.07f, 0.47f, 0.93f, 0.65f);

            var yes = Ui.Button(paper, "포기한다", () => Act(Session.AbandonContract()), true, 40, ReportScreen.InkRed, 16);
            Ui.Anchor((RectTransform)yes.transform, 0.10f, 0.16f, 0.47f, 0.34f);
            var no = Ui.Button(paper, "취소", RefreshHud, true, 40, ReportScreen.InkRed, 16);
            Ui.Anchor((RectTransform)no.transform, 0.53f, 0.16f, 0.90f, 0.34f);
        }

        // ───────────────────────── 책상 상호작용 ─────────────────────────

        private bool _deskFocused, _cameraMoving;
        // 보드 펼치기 연출 중에는 책상 복귀 카메라와 현장 카메라가 끼어들지 않는다.
        private bool _unfoldTransition;

        /// <summary>
        /// 책상 물건을 누르면 그 물건을 보는 구도(Blender 확인용 카메라·사건보드 정면)로 카메라가 돌아간 뒤 창을 연다.
        /// 창을 모두 닫으면 Update가 책상 기본 구도로 되돌린다. 구도가 없으면 바로 연다.
        /// </summary>
        private void FocusDesk(DeskObjectKind kind, Action open)
        {
            if (_cameraMoving) return;
            if (kind == DeskObjectKind.CaseBoard && _caseBoard != null && _caseBoard.IsOpen)
            {
                open();
                return;
            }
            if (Current != View.Desk || Desk == null) { open(); return; }

            // 씬에서 구도를 잡은 'Camera'는 기준값으로만 읽는다.
            // 메인 카메라가 그 위치·회전으로 이동한 뒤 Camera 컴포넌트 설정을 복사하며,
            // 기준 카메라 자체는 끝까지 렌더링하지 않는다.
            if (kind == DeskObjectKind.CaseBoard
                && Desk.CaseBoardFocusCamera != null
                && Desk.CaseBoardFocusCamera.gameObject.activeInHierarchy)
            {
                var boardCamera = Desk.CaseBoardFocusCamera;
                _deskFocused = true;
                StartCoroutine(MoveCameraTo(
                    boardCamera.transform.position,
                    boardCamera.transform.rotation,
                    boardCamera.fieldOfView,
                    () =>
                    {
                        if (!Desk.ApplyCaseBoardCameraToMain(MainCamera))
                        {
                            Desk.SetCaseBoardFocusOcclusion(false);
                            _deskFocused = false;
                            Debug.LogWarning("[CaseBoard] 메인 카메라에 사건보드 Camera 설정을 복사하지 못했습니다.");
                            return;
                        }
                        open();
                    },
                    progress =>
                    {
                        // 카메라 이동 시간의 88% 지점이면 SmoothStep 이동량은 약 97%라서,
                        // 사건보드 화면에 거의 도착한 뒤 전경의 저울과 체인을 숨긴다.
                        if (progress >= 0.88f)
                            Desk.SetCaseBoardFocusOcclusion(true);
                    }));
                return;
            }

            if (!Desk.TryGetFocus(kind, out var pos, out var rot, out var fov))
            {
                if (kind == DeskObjectKind.CaseBoard) Desk.SetCaseBoardFocusOcclusion(false);
                open();
                return;
            }

            _deskFocused = true;
            Action<float> onCameraProgress = null;
            if (kind == DeskObjectKind.CaseBoard)
            {
                onCameraProgress = progress =>
                {
                    if (progress >= 0.88f)
                        Desk.SetCaseBoardFocusOcclusion(true);
                };
            }
            StartCoroutine(MoveCameraTo(pos, rot, fov, open, onCameraProgress));
        }

        // ───────── 게임보드 위 현장(사용자 지정 2026-12-01) ─────────

        private float _defaultFar = 300f;
        private const float GiantFar = 5000f;
        /// <summary>집 둘레 여유(m): 보드 가장자리가 바깥 벽에 바로 붙지 않게.</summary>
        private const float BoardMargin = 22f;

        /// <summary>현장 화면: 메인화면 방을 키워 게임보드 윗면이 집을 덮게 놓는다(집 바닥보다 살짝 아래).</summary>
        private void EnterGiantBoard()
        {
            if (Desk == null) return;
            BoardView.HouseBounds(out var center, out var span);
            if (!Desk.IsGiant) _defaultFar = MainCamera.farClipPlane;
            Desk.SetGiant(center + Vector3.down * 0.02f, span + BoardMargin);
            MainCamera.farClipPlane = GiantFar;
        }

        private void LeaveGiantBoard()
        {
            if (Desk == null || !Desk.IsGiant) return;
            Desk.SetNormal();
            MainCamera.farClipPlane = _defaultFar;
        }

        /// <summary>
        /// 접이식 보드를 먼저 끝까지 보여 준 다음 보드 쪽으로 급히 당겨 들어간다.
        /// 화면을 검게 덮은 상태에서 현장 크기·카메라를 체스말 시점으로 바꾸고 다시 밝힌다.
        /// </summary>
        private System.Collections.IEnumerator UnfoldBoard()
        {
            if (Desk == null || MainCamera == null)
            {
                GoBoard();
                yield break;
            }
            if (_unfoldTransition) yield break;

            _unfoldTransition = true;
            _cameraMoving = true;

            var cam = MainCamera.transform;
            Vector3 deskPosition = cam.position;
            Quaternion deskRotation = cam.rotation;
            float deskFov = MainCamera.fieldOfView;

            // 1) 보드를 먼저 끝까지 펼친다. 이 구간에는 카메라를 전혀 움직이지 않는다.
            Desk.RefreshBoardTop();
            if (Desk.HasGameBoardUnfoldAnimation)
                yield return Desk.PlayGameBoardUnfold();
            else
                Debug.LogWarning("[P0] 접이식 게임보드 애니메이션을 찾지 못해 카메라 전환만 진행합니다.");

            // 2) 실제 보드 윗면 중심을 향해 카메라를 짧고 강하게 당긴다.
            Desk.RefreshBoardTop();
            Vector3 boardTop;
            if (!Desk.TryGetBoardTop(out boardTop))
                boardTop = deskPosition + cam.forward * 2.5f;

            Board.SyncPieces(Session, animate: false);
            Board.SyncObjects(Session);

            var riseRoots = Board.RiseRoots().Where(r => r != null).ToList();
            var originalScales = riseRoots.Select(r => r.localScale).ToList();
            const float hiddenYScale = 0.001f;
            for (int i = 0; i < riseRoots.Count; i++)
            {
                var scale = originalScales[i];
                riseRoots[i].localScale = new Vector3(scale.x, scale.y * hiddenYScale, scale.z);
            }

            Vector3 toBoard = boardTop - deskPosition;
            if (toBoard.sqrMagnitude < 0.0001f)
                toBoard = cam.forward;
            Vector3 pullDirection = toBoard.normalized;
            float boardPullDistance = Mathf.Clamp(Vector3.Distance(deskPosition, boardTop) * 0.12f, 0.65f, 1.1f);
            Vector3 pulledPosition = boardTop - pullDirection * boardPullDistance;
            Quaternion pulledRotation = Quaternion.LookRotation(boardTop - pulledPosition, Vector3.up);
            float pulledFov = Mathf.Clamp(deskFov * 0.48f, 18f, 27f);

            // 카메라가 후반에 급격히 당겨지는 동안 화면 전체가 균일하게 어두워진다.
            const float pullDuration = 1.0f;
            const float fadeStartProgress = 0.44f;
            if (_transitionFade != null)
            {
                SetTransitionFadeAlpha(0f);
                _transitionFade.gameObject.SetActive(true);
            }

            for (float elapsed = 0f; elapsed < pullDuration; elapsed += Time.deltaTime)
            {
                float progress = Mathf.Clamp01(elapsed / pullDuration);
                float cameraBlend = progress * progress * progress;
                float mapBlend = Mathf.SmoothStep(0f, 1f, progress);

                // 카메라 위치·방향·화각은 초반에 천천히, 마지막에 급격하게 보드로 접근한다.
                cam.SetPositionAndRotation(
                    Vector3.Lerp(deskPosition, pulledPosition, cameraBlend),
                    Quaternion.Slerp(deskRotation, pulledRotation, cameraBlend));
                MainCamera.fieldOfView = Mathf.Lerp(deskFov, pulledFov, cameraBlend);

                // 가장자리 효과 없이 화면 전체의 검정 투명도만 동일하게 증가시킨다.
                if (_transitionFade != null)
                {
                    float darkProgress = Mathf.Clamp01(
                        (progress - fadeStartProgress) / (1f - fadeStartProgress));
                    darkProgress = Mathf.SmoothStep(0f, 1f, darkProgress);
                    SetTransitionFadeAlpha(darkProgress);
                }

                for (int i = 0; i < riseRoots.Count; i++)
                {
                    var scale = originalScales[i];
                    float y = Mathf.Lerp(scale.y * hiddenYScale, scale.y, mapBlend);
                    riseRoots[i].localScale = new Vector3(scale.x, y, scale.z);
                }
                yield return null;
            }

            cam.SetPositionAndRotation(pulledPosition, pulledRotation);
            MainCamera.fieldOfView = pulledFov;
            for (int i = 0; i < riseRoots.Count; i++)
                if (riseRoots[i] != null) riseRoots[i].localScale = originalScales[i];

            // 확대가 끝난 시점에는 화면 전체가 완전히 검은색이어야 한다.
            if (_transitionFade != null)
            {
                SetTransitionFadeAlpha(1f);
                _transitionFade.gameObject.SetActive(true);
            }

            // 체스말 시점을 검은 화면 아래에서 먼저 적용한다.
            Desk.RefreshBoardTop();
            GoBoard();
            if (Current == View.Board)
            {
                cam.SetPositionAndRotation(_boardCamPos, _boardCamRot);
                MainCamera.fieldOfView = _defaultFov;
            }

            // 체스말 시점을 적용한 채 완전 암전을 약 3초 유지한 다음 천천히 밝힌다.
            yield return new WaitForSecondsRealtime(3.0f);
            yield return FadeTransitionCover(false, 1.2f);

            _cameraMoving = false;
            _unfoldTransition = false;
        }

        private System.Collections.IEnumerator MoveCameraTo(
            Vector3 pos, Quaternion rot, float fov, Action then, Action<float> onProgress = null)
        {
            _cameraMoving = true;
            var t0 = MainCamera.transform;
            Vector3 fromPos = t0.position;
            Quaternion fromRot = t0.rotation;
            float fromFov = MainCamera.fieldOfView;
            const float duration = 0.6f;
            for (float t = 0; t < duration; t += Time.deltaTime)
            {
                float progress = Mathf.Clamp01(t / duration);
                float k = Mathf.SmoothStep(0, 1, progress);
                t0.SetPositionAndRotation(Vector3.Lerp(fromPos, pos, k), Quaternion.Slerp(fromRot, rot, k));
                MainCamera.fieldOfView = Mathf.Lerp(fromFov, fov, k);
                onProgress?.Invoke(progress);
                yield return null;
            }
            t0.SetPositionAndRotation(pos, rot);
            MainCamera.fieldOfView = fov;
            _cameraMoving = false;
            then?.Invoke();
        }

        /// <summary>책상 화면에서 창이 모두 닫히면 기본 구도로 돌아간다.</summary>
        private void UpdateDeskFocusReturn()
        {
            if (!_deskFocused || _cameraMoving || _unfoldTransition) return;
            if (Current != View.Desk) { _deskFocused = false; return; }
            // 실제 모델 위 사건보드·타자기 종이는 WindowLayer 바깥에 있으므로 별도로 포커스를 유지한다.
            if ((_caseBoard != null && _caseBoard.IsOpen) || (_finalReport != null && _finalReport.IsOpen)) return;
            if (WindowLayer.childCount > 0 || _modalLayer.childCount > 0 || _phone.InCall) return;
            _deskFocused = false;
            Desk.RestoreMainCameraAfterCaseBoard(MainCamera);
            StartCoroutine(MoveCameraTo(Desk.CameraPose.position, Desk.CameraPose.rotation, Desk.CameraFov ?? _defaultFov, null));
        }

        public void Interact(DeskObjectKind kind)
        {
            if (_phone.InCall || Session == null || _unfoldTransition) return;
            switch (kind)
            {
                case DeskObjectKind.Telephone: StartPhoneCall(); break;
                case DeskObjectKind.Computer: FocusDesk(kind, () => OpenWindow(_computer.Open)); break;
                case DeskObjectKind.Report:
                    // 의뢰 보고서의 열기·닫기는 마우스 버튼이 아닌 키보드 Tab으로 처리한다.
                    if (Session.CurrentContract == null && Session.LastContract == null)
                        Toast("보고서가 없습니다.");
                    else
                        Toast("Tab 키로 의뢰 보고서를 열거나 닫습니다.");
                    break;
                case DeskObjectKind.CaseBoard:
                    if (_caseBoard == null || !_caseBoard.IsOpen)
                        FocusDesk(kind, () => _caseBoard.Open());
                    break;
                case DeskObjectKind.Typewriter:
                    // 최종 보고서는 메인 사건이 '설계자의 진실' 단계에 도달해야 작성할 수 있다.
                    // 잠금 상태에서는 카메라를 확대하지 않고 현재 책상 화면에서 안내만 표시한다.
                    if (Session.FinalReport == null || !Session.FinalReport.CanWriteFinalReport)
                    {
                        Toast("아직 진실에 닿지 못했다.");
                        break;
                    }
                    // 조건 충족 시 F10 테스트와 동일한 FocusDesk → FinalReportScreen 경로로 연다.
                    FocusDesk(kind, () => OpenWindow(_finalReport.Open));
                    break;
                case DeskObjectKind.ToScene:
                    if (RebelVisitDue) ShowRebelVisit();
                    else if (Session.State.CurrentPhase != GamePhase.Investigation) GoBoard(); // 조사 없음 안내
                    else if (!_cameraMoving) StartCoroutine(UnfoldBoard());
                    break;
            }
        }

        private void StartPhoneCall(bool autoAdvance = false)
        {
            var s = Session;

            // 의뢰 종료 후 책상으로 돌아온 경우에도 책상 확대 상태가 남지 않게 하고,
            // 전화기 카메라 구도를 현재 프리팹 위치 기준으로 다시 계산한다.
            if (Current == View.Desk)
            {
                LeaveGiantBoard();
                Desk?.SetCaseBoardFocusOcclusion(false);
                if (Desk != null
                    && Desk.TryGetFocus(DeskObjectKind.Telephone, out var phonePos, out var phoneRot, out var phoneFov))
                {
                    _phone.SetFocus(phonePos, phoneRot, phoneFov);
                }
            }

            CloseWindow();
            Ui.Clear(_hudLayer);
            var steps = new List<CallStep>();

            if (s.PostReport.PhoneStage == PhoneCallStage.AwaitingAnswer)
            {
                // 04 2026-11-13 완성본: 얼굴·신원 표시 없이 질문과 선택지 두 개만 보인다.
                foreach (var para in Paragraphs(EndingScripts.PhoneQuestion, 3))
                    steps.Add(CallStep.Say(PhoneVoice, para));
                steps.Add(CallStep.Choose("", new[] { $"[{EndingScripts.ListenChoice}]", $"[{EndingScripts.RefuseChoice}]" }, i =>
                {
                    var ending = s.AnswerPhoneQuestion(i == 0);
                    if (ending == null)
                    {
                        foreach (var para in Paragraphs(EndingScripts.DesignerInfo, 2))
                            _phone.Append(CallStep.Say(PhoneVoice, para));
                    }
                    else
                    {
                        foreach (var para in Paragraphs(EndingScripts.RefusalLine, 3))
                            _phone.Append(CallStep.Say(PhoneVoice, para));
                    }
                }));
            }
            else if (s.State.CurrentPhase == GamePhase.Idle)
            {
                // 06: 조직 보조 자료가 전달된 경계마다 전화 1회로 알린다.
                if (s.ConsumeOrgDeliveryCall())
                    steps.Add(CallStep.Say("조직", GameSession.OrgDeliveryPhoneLine));
                var offer = s.OfferContract();
                if (offer == null)
                {
                    steps.Add(CallStep.Say("조직", "지금은 맡길 의뢰가 없다. (의뢰 생성 실패: 검증을 통과한 후보 없음)"));
                }
                else
                {
                    var c = offer.Contract;
                    steps.Add(CallStep.Say("조직", $"새 의뢰다. {PlaytestTexts.Crime(c.PoliceCrimeType)} 사건, 장소는 한 주택이다."));
                    steps.Add(CallStep.Say("조직",
                        $"의뢰인의 요구는 경찰이 분류한 {PlaytestTexts.Crime(c.PoliceCrimeType)} 사건의 정황을 조사하고 관련 자료를 확인하는 것이다. 이 요구는 조직 추가 조건과 별개다."));
                    if (c.OrgCondition != null && c.OrgCondition.HasCondition)
                        steps.Add(CallStep.Say("조직", "내가 따로 요구하는 추가 조건은 하나다. " + PlaytestTexts.Condition(s, c.OrgCondition) + ". 의뢰인의 요구와 혼동하지 마라."));
                    else
                        steps.Add(CallStep.Say("조직", "이번 의뢰에는 조직이 별도로 지정한 추가 조건은 없다. 의뢰인의 요구는 그대로 유지된다."));
                    steps.Add(CallStep.Choose("의뢰를 받을까?", new[] { "수락한다.", "다시 생각해 보겠다." }, i =>
                    {
                        if (i != 0) return;
                        float trust = s.Organization.Trust;
                        var result = s.AcceptContract();
                        if (!result.Success) { _phone.Append(CallStep.Say("조직", PlaytestTexts.Failure(result.Failure))); return; }
                        _trustAtStart = trust;
                        _handlerSuspicionAtStart = s.PoliceSuspicion.GetSuspicion(s.HandlerPoliceId, s.PlayerId);
                        _phone.Append(CallStep.Say("조직", $"담당 경찰은 {PlaytestTexts.PoliceName(s.HandlerPoliceId)}다. 현장에서 상황을 설명해 줄 거다."),
                            CallStep.Say("조직", "경찰이 넘긴 사건 개요는 컴퓨터에 올려 두었다."));
                        Log("의뢰 수락: " + PlaytestTexts.Crime(c.PoliceCrimeType));
                    }));
                }
            }
            else
            {
                var c = s.CurrentContract;
                steps.Add(CallStep.Say("조직", c != null ? "조건을 잊지 마라. " + PlaytestTexts.Condition(s, c.OrgCondition) : "용건이 뭐지?"));
                steps.Add(CallStep.Me("알고 있다."));
            }

            _phone.StartCall(
                steps,
                () => AfterStateChange(),
                autoAdvance ? 1.15f : 0f,
                autoAdvance ? 0 : -1);
        }

        private const string PhoneVoice = "수화기 너머의 목소리";

        /// <summary>설계자 정보를 들은 뒤 사무실을 나가려는 순간 반란 세력이 찾아온다(04 완성본 2·3절).</summary>
        private bool RebelVisitDue => Session.PostReport.RebelStage == RebelRecruitmentStage.Offered;

        /// <summary>원문 문단을 n개씩 묶어 화면 한 장에 보인다(문장은 바꾸지 않는다).</summary>
        private static IEnumerable<string> Paragraphs(string text, int perPage)
        {
            var paras = text.Replace("\r", "").Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < paras.Length; i += perPage)
                yield return string.Join("\n\n", paras.Skip(i).Take(perPage));
        }

        /// <summary>
        /// 반란 세력 방문(04 완성본 3절): 노크 → 연락책 대화 → [반란 세력에 합류한다]/[영입을 거절한다]. 선택지는 한 번만 표시한다.
        /// </summary>
        private void ShowRebelVisit()
        {
            CloseWindow();
            var pages = new List<(string, string)> { ("", "(사무실을 나서려는 순간, 문을 두드리는 소리가 난다.)") };
            foreach (var (speaker, line) in EndingScripts.ContactDialogue)
                pages.Add((speaker == "나" ? "플레이어" : "반란 세력 연락책", line));
            PlayStory(pages, () =>
            {
                Ui.Clear(_modalLayer);
                var overlay = Ui.Stretch(Ui.Rect(_modalLayer, "RebelChoicePaperOverlay"));
                var shade = overlay.gameObject.AddComponent<Image>();
                shade.color = new Color(0, 0, 0, 0.42f);
                var paper = Ui.Anchor(Ui.Rect(overlay, "RebelChoicePaper"), 0.27f, 0.27f, 0.73f, 0.73f);
                ReportScreen.Sheet(paper, Art != null ? Art.ReportWriting : null, ReportScreen.WritingUv,
                    new Color(0.93f, 0.90f, 0.82f, 0.98f));

                var heading = Ui.Label(paper, "선택", 25, ReportScreen.Ink, TextAnchor.MiddleCenter);
                Ui.Anchor(heading.rectTransform, 0.08f, 0.78f, 0.92f, 0.93f);
                var choices = Ui.Anchor(Ui.Rect(paper, "RebelChoices"), 0.08f, 0.13f, 0.92f, 0.74f);
                Ui.Vertical(choices, 10, 8);
                Ui.Button(choices, $"[{EndingScripts.JoinChoice}]", () =>
                {
                    Ui.Clear(_modalLayer);
                    Session.DecideRebelRecruitment(true);
                    AfterStateChange();
                }, true, 46, ReportScreen.InkRed, 15);
                Ui.Button(choices, $"[{EndingScripts.DeclineChoice}]", () =>
                {
                    Ui.Clear(_modalLayer);
                    PlayStory(new List<(string, string)> { ("반란 세력 연락책", EndingScripts.ContactDeclineLine), ("", "(연락책이 자리를 떠난다.)") },
                        () => { Session.DecideRebelRecruitment(false); AfterStateChange(); });
                }, true, 46, ReportScreen.InkRed, 15);
            });
        }

        /// <summary>대사·연출 문장을 한 장씩 넘겨 보여 준다. 마지막 장에서 onDone을 부른다.</summary>
        private void PlayStory(List<(string speaker, string text)> pages, Action onDone, int index = 0)
        {
            Ui.Clear(_modalLayer);
            if (index >= pages.Count) { onDone?.Invoke(); return; }
            var (speaker, text) = pages[index];
            var modal = Ui.Anchor(Ui.Panel(_modalLayer, "Story", new Color(0.03f, 0.03f, 0.04f, 0.96f)), 0.15f, 0.12f, 0.85f, 0.88f);
            Ui.Vertical(modal, 12, 26);
            if (!string.IsNullOrEmpty(speaker)) Ui.Line(modal, speaker, 22, Ui.AccentColor);
            var area = Ui.Rect(modal, "Text");
            area.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1;
            var content = Ui.Scroll(area, new Color(0, 0, 0, 0));
            Ui.Line(content, text, 23);
            Ui.Button(modal, index + 1 < pages.Count ? "다음" : "계속", () => PlayStory(pages, onDone, index + 1), true, 50);
        }

        private static List<(string, string)> Monologue(string speaker, string text, int perPage) =>
            Paragraphs(text, perPage).Select(p => (speaker, p)).ToList();

        // ───────────────────────── 결과·엔딩 ─────────────────────────

        private void ShowResult()
        {
            var s = Session;
            var c = s.LastContract;

            // 의뢰 결과는 팝업 버튼 없이 종이 기록으로만 보여 준다.
            _contractResultOpen = true;
            _contractResultOpenedFrame = Time.frameCount;
            var paper = Ui.Anchor(Ui.Rect(WindowLayer, "ContractResultPaper"), 0.17f, 0.09f, 0.83f, 0.91f);
            ReportScreen.Sheet(paper, Art != null ? Art.ReportWriting : null, ReportScreen.WritingUv,
                new Color(0.93f, 0.90f, 0.82f, 0.98f));

            var heading = Ui.Label(paper, "의뢰 결과", 30, ReportScreen.Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(heading.rectTransform, 0.08f, 0.885f, 0.92f, 0.96f);
            var rule = Ui.Panel(paper, "ResultRule", ReportScreen.Ink);
            Ui.Anchor(rule, 0.29f, 0.875f, 0.71f, 0.879f);

            var scrollArea = Ui.Anchor(Ui.Rect(paper, "ResultTextArea"), 0.08f, 0.17f, 0.92f, 0.84f);
            var content = Ui.Scroll(scrollArea, new Color(0, 0, 0, 0));
            string outcome = c.OfficialConclusion.Outcome switch
            {
                ContractOutcome.Resolved => "정상 해결 — 공식 결론 확정",
                ContractOutcome.ResolvedAsSuicide => "정상 해결 — 공식 결론 '자살'",
                ContractOutcome.Unsolved => "미제 (실패가 아님)",
                ContractOutcome.HandlerPoliceDeceased => "담당 경찰 사망으로 종료(미제 처리)",
                _ => c.OfficialConclusion.Outcome.ToString()
            };
            Ui.Line(content, $"사건: {PlaytestTexts.Crime(c.PoliceCrimeType)}", 21, ReportScreen.Ink);
            Ui.Line(content, $"결과: {outcome}", 21, ReportScreen.InkRed);
            string accused = c.OfficialConclusion.OfficiallyAccusedNpcId;
            Ui.Line(content, $"공식 지목: {(accused == null ? "없음" : PlaytestTexts.TempName(s, accused))}", 20, ReportScreen.Ink);
            Ui.Line(content, c.OrgCondition.HasCondition
                ? $"조직 추가 조건: {PlaytestTexts.Condition(s, c.OrgCondition)} → {(c.OrgCondition.Achieved == true ? "달성 (+5)" : "미달성 (-5)")}"
                : "조직 추가 조건: 없음 (신뢰도 변화 없음)", 19, ReportScreen.Ink);
            Ui.Line(content, $"조직 신뢰도: {_trustAtStart:0} → {s.Organization.Trust:0}", 20, ReportScreen.Ink);
            if (c.HandlerPoliceId != null)
                Ui.Line(content, $"담당 경찰({PlaytestTexts.PoliceName(c.HandlerPoliceId)}) 의심도: {_handlerSuspicionAtStart:0} → {s.PoliceSuspicion.GetSuspicion(c.HandlerPoliceId, s.PlayerId):0}", 19, ReportScreen.Ink);
            Ui.Line(content, "※ 실제 진실과 공식 결론은 별개입니다. 실제 진실은 개발용 패널(F1)에서만 확인합니다.", 16, ReportScreen.InkDim);

            var footer = Ui.Label(paper, "의뢰 기록", 17, ReportScreen.InkRed, TextAnchor.MiddleCenter);
            Ui.Anchor(footer.rectTransform, 0.36f, 0.045f, 0.64f, 0.105f);
        }

        private void CloseContractResult()
        {
            if (!_contractResultOpen) return;
            _contractResultOpen = false;
            CloseWindow();
            RefreshHud();
        }

        /// <summary>회의 결론 판정을 회의장 위에 놓인 기록지처럼 표시한다.</summary>
        public void ShowMeetingResult(string title, string details)
        {
            PlaySound(MeetingResultTransitionSound);
            Ui.Clear(_modalLayer);
            _meetingResultOpen = true;
            _meetingResultOpenedFrame = Time.frameCount;

            // 별도 팝업 패널·어두운 오버레이·확인 버튼 없이 보고서 종이 한 장만 보여 준다.
            var paper = Ui.Anchor(Ui.Rect(_modalLayer, "MeetingResultPaper"), 0.17f, 0.09f, 0.83f, 0.91f);
            ReportScreen.Sheet(
                paper,
                Art != null ? Art.ReportWriting : null,
                ReportScreen.WritingUv,
                new Color(0.97f, 0.945f, 0.875f, 1f));

            var heading = Ui.Label(paper, title, 34, new Color(0.055f, 0.032f, 0.018f, 1f), TextAnchor.MiddleCenter);
            heading.fontStyle = TMPro.FontStyles.Bold;
            heading.enableAutoSizing = false;
            Ui.Anchor(heading.rectTransform, 0.09f, 0.84f, 0.91f, 0.95f);

            var rule = Ui.Panel(paper, "ResultRule", new Color(0.20f, 0.12f, 0.075f, 1f));
            Ui.Anchor(rule, 0.22f, 0.825f, 0.78f, 0.829f);

            var result = Ui.Label(
                paper,
                "",
                27,
                new Color(0.045f, 0.025f, 0.012f, 1f),
                TextAnchor.MiddleCenter);
            var typewriter = result.gameObject.AddComponent<TypewriterText>();
            typewriter.Target = result;
            typewriter.FullText = details;
            typewriter.StartLength = 0;
            Ui.Anchor(result.rectTransform, 0.12f, 0.28f, 0.88f, 0.79f);
            result.enableAutoSizing = false;
            result.fontSize = 27;
            result.textWrappingMode = TMPro.TextWrappingModes.Normal;
            result.overflowMode = TMPro.TextOverflowModes.Overflow;
            result.lineSpacing = 10f;
            result.margin = new Vector4(8f, 8f, 8f, 8f);

            var footer = Ui.Label(
                paper,
                "회의 기록",
                17,
                new Color(0.42f, 0.10f, 0.075f, 1f),
                TextAnchor.MiddleCenter);
            Ui.Anchor(footer.rectTransform, 0.36f, 0.11f, 0.64f, 0.19f);
        }

        private void CloseMeetingResult()
        {
            if (!_meetingResultOpen) return;
            _meetingResultOpen = false;
            Ui.Clear(_modalLayer);
            if (Current == View.Meeting && Session != null && Session.State.CurrentPhase == GamePhase.Meeting)
                _meeting.Open();
            else
                RefreshHud();
        }

        private void ShowEnding()
        {
            var ending = Session.Endings.ExecutedEnding.Value;
            _endingShown = ending;
            var sequence = EndingSequence(ending);
            if (sequence != null)
            {
                if (Session.IsGameOver) { Current = View.Ending; ClearLayers(); }
                PlayStory(sequence, ShowEndingCard);
                return;
            }
            ShowEndingCard();
        }

        /// <summary>엔딩 연출(04 완성본 4~6절). 독백은 원문 전체를 재생하고, 장면 지시는 괄호 안 연출 문장으로 대신한다(임시 연출).</summary>
        private static List<(string, string)> EndingSequence(GameEndingType ending)
        {
            switch (ending)
            {
                case GameEndingType.RebelRecruitAccepted:
                {
                    var pages = new List<(string, string)>
                    {
                        ("", "(연락책이 플레이어의 선택을 확인하고 사무실을 떠난다.)"),
                        ("", "(플레이어가 남겨 둔 기록과 보고서를 잠시 비춘다.)")
                    };
                    pages.AddRange(Monologue("플레이어", EndingScripts.RebelMonologue, 4));
                    pages.Add(("", "(사무실과 조사 환경으로 돌아온다.)"));
                    return pages;
                }
                case GameEndingType.BossHiddenEnding:
                {
                    var pages = new List<(string, string)>
                    {
                        ("", "(화면이 어두워진다. 플레이어는 최종 설계자와 마주한다.)"),
                        ("", "(설계자는 플레이어가 자신에게 도달했다는 사실을 알아차린다. 두 사람이 서로를 마주하고, 플레이어가 행동을 결심한다.)"),
                        ("", "(암전.)"),
                        ("", "(짧은 정적 뒤, 설계자는 더는 움직이지 않고 플레이어는 그 자리에 남아 있다.)")
                    };
                    pages.AddRange(Monologue("보스", EndingScripts.BossMonologue, 5));
                    pages.Add(("", "(플레이어의 사무실로 돌아온다.)"));
                    return pages;
                }
                case GameEndingType.Immigration:
                    // 10: 준비 없이 해외로 도주 → 조직에 추적당해 살해. 장면·대사 원문이 없어 괄호 연출 문장만(TEST_TEMP).
                    return new List<(string, string)>
                    {
                        ("", "(아무것도 챙기지 못한 채 국경을 넘는다.)"),
                        ("", "(낯선 도시의 싸구려 방. 문밖에서 발소리가 멈춘다.)"),
                        ("", "(조직은 끝내 플레이어를 찾아냈다. 암전.)")
                    };
                case GameEndingType.PhoneCallRejected:
                    return new List<(string, string)>
                    {
                        ("", "(통화가 끊기고 연결 종료음이 들린다. 전화기를 내려놓으려는 순간 문밖에서 접근하는 소리가 난다.)"),
                        ("", "(문 쪽으로 돌아보는 순간 화면이 암전된다.)"),
                        ("", "(짧은 충돌음. 전화기가 책상 아래로 떨어진다.)"),
                        ("", "(바닥에 놓인 수화기에서 통화 연결음만 반복된다.)")
                    };
                default:
                    return null;
            }
        }

        private void ShowEndingCard()
        {
            var ending = Session.Endings.ExecutedEnding.Value;
            bool gameOver = Session.IsGameOver;
            Current = gameOver ? View.Ending : Current;
            if (gameOver) ClearLayers();

            var overlay = Ui.Stretch(Ui.Rect(_modalLayer, gameOver ? "GameOverPaperOverlay" : "EndingPaperOverlay"));
            var shade = overlay.gameObject.AddComponent<Image>();
            shade.color = new Color(0, 0, 0, 0.48f);
            var paper = Ui.Anchor(Ui.Rect(overlay, "EndingPaper"), 0.25f, 0.22f, 0.75f, 0.78f);
            ReportScreen.Sheet(paper, Art != null ? Art.ReportWriting : null, ReportScreen.WritingUv,
                new Color(0.93f, 0.90f, 0.82f, 0.98f));

            var heading = Ui.Label(paper, gameOver ? "게임 오버" : "엔딩", 28, ReportScreen.Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(heading.rectTransform, 0.08f, 0.79f, 0.92f, 0.92f);
            var rule = Ui.Panel(paper, "EndingRule", ReportScreen.Ink);
            Ui.Anchor(rule, 0.30f, 0.77f, 0.70f, 0.775f);

            var name = Ui.Label(paper, EndingName(ending), 24, ReportScreen.InkRed, TextAnchor.MiddleCenter);
            Ui.Anchor(name.rectTransform, 0.08f, 0.45f, 0.92f, 0.73f);
            name.enableAutoSizing = true;
            name.fontSizeMin = 18;
            name.fontSizeMax = 24;

            var note = Ui.Label(paper, gameOver ? "모든 행동이 막혔습니다. (게임 종료)" : "이 엔딩 뒤에도 의뢰 플레이는 계속됩니다.", 16, ReportScreen.InkDim, TextAnchor.MiddleCenter);
            Ui.Anchor(note.rectTransform, 0.08f, 0.32f, 0.92f, 0.45f);

            var button = gameOver
                ? Ui.Button(paper, "타이틀로", ShowTitle, true, 42, ReportScreen.InkRed, 17)
                : Ui.Button(paper, "계속", () => { Ui.Clear(_modalLayer); AfterStateChange(); }, true, 42, ReportScreen.InkRed, 17);
            Ui.Anchor((RectTransform)button.transform, 0.35f, 0.10f, 0.65f, 0.22f);
        }

        public static string EndingName(GameEndingType e) => e switch
        {
            GameEndingType.Arrest => "체포 엔딩 — 담당 경찰 의심도 100",
            GameEndingType.OrganizationTrustZero => "조직 신뢰도 0 — 조직이 정보를 넘기고 플레이어는 살해된다",
            GameEndingType.PoliceAllEliminated => "경찰 전원 제거 엔딩",
            GameEndingType.Immigration => "이민 엔딩",
            GameEndingType.RebelRecruitAccepted => $"「{EndingScripts.RebelRecruitEndingName}」",
            GameEndingType.BossHiddenEnding => $"「{EndingScripts.PartOfTheWaterName}」",
            GameEndingType.PhoneCallRejected => $"「{EndingScripts.PriceOfSilenceName}」",
            _ => e.ToString()
        };

        // ───────────────────────── 저장 ─────────────────────────

        // 06 2026-11-13: 수동 3슬롯 + 자동 1슬롯. F5 = 수동 1번, F9 = 가장 최근 슬롯 불러오기. 슬롯 고르기는 책상·타이틀의 저장/불러오기 버튼.
        // persistentDataPath는 MonoBehaviour 생성 중에 부를 수 없어 처음 쓸 때 만든다.
        private static SaveSlotStore _slots;
        public static SaveSlotStore Slots => _slots ??= new SaveSlotStore(System.IO.Path.Combine(Application.persistentDataPath, "saves"));
        private int _manualSlot = 1;

        private void SaveGame() => SaveGame(_manualSlot);

        private void SaveGame(int slot)
        {
            if (_autoPlaySession) { Toast("임시 자동 플레이에서는 저장 슬롯을 변경하지 않습니다."); return; }
            if (Session == null || !Session.CanSave) { Toast("지금은 저장할 수 없습니다(상태 처리 중)."); return; }
            try
            {
                Session.SaveToSlot(Slots, slot);
                Toast($"슬롯 {slot}에 저장했습니다.");
            }
            catch (Exception e)
            {
                Toast("저장 실패: " + e.Message);
            }
            RefreshHud();
        }

        /// <summary>
        /// 자동 저장(06): 새 게임, 플레이어 행동과 시간/NPC 갱신, 회의 반응·의문 처리,
        /// 의뢰 정산, 메인 서사 선택·엔딩 전환이 안정 상태로 확정된 직후 호출한다.
        /// </summary>
        /// <summary>화면 외부에서 동기 행동이 완료된 안정 경계에 자동 저장한다(문서 열람·회의 등).</summary>
        public void SaveCheckpoint() => AutoSave();

        private void AutoSave()
        {
            if (_autoPlaySession || Session == null || !Session.CanSave) return;
            try { Session.SaveToSlot(Slots, SaveSlotStore.AutoSlot); }
            catch (Exception e) { Log("자동 저장 실패: " + e.Message); }
        }

        private static string SlotLabel(int slot)
        {
            var d = Slots.Peek(slot);
            string name = slot == SaveSlotStore.AutoSlot ? "자동" : $"슬롯 {slot}";
            return d == null ? $"{name} (비어 있음)"
                : $"{name} — {(DateTime.TryParse(d.SavedAtUtc, out var t) ? t.ToLocalTime().ToString("MM-dd HH:mm") : "?")} · {d.CurrentDay}일차";
        }

        /// <summary>저장·불러오기 슬롯 고르기 — 보고서 종이와 잉크 스타일.</summary>
        private void OpenSlots(bool saving)
        {
            Ui.Clear(_modalLayer);
            var overlay = Ui.Stretch(Ui.Rect(_modalLayer, saving ? "SaveSlotsPaperOverlay" : "LoadSlotsPaperOverlay"));
            var shade = overlay.gameObject.AddComponent<Image>();
            shade.color = new Color(0, 0, 0, 0.42f);

            var paper = Ui.Anchor(Ui.Rect(overlay, "SlotsPaper"), 0.29f, 0.16f, 0.71f, 0.84f);
            ReportScreen.Sheet(paper, Art != null ? Art.ReportWriting : null, ReportScreen.WritingUv,
                new Color(0.93f, 0.90f, 0.82f, 0.98f));
            var heading = Ui.Label(paper, saving ? "기록을 남긴다" : "기록을 펼친다", 25, ReportScreen.Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(heading.rectTransform, 0.08f, 0.84f, 0.92f, 0.94f);
            var rule = Ui.Panel(paper, "SlotsRule", ReportScreen.Ink);
            Ui.Anchor(rule, 0.30f, 0.82f, 0.70f, 0.825f);

            var slotsArea = Ui.Anchor(Ui.Rect(paper, "SlotsArea"), 0.08f, 0.12f, 0.92f, 0.79f);
            var content = Ui.Scroll(slotsArea, new Color(0, 0, 0, 0));
            if (!saving)
                Ui.Button(content, SlotLabel(SaveSlotStore.AutoSlot), () =>
                {
                    Ui.Clear(_modalLayer);
                    LoadGame(SaveSlotStore.AutoSlot);
                }, Slots.Exists(SaveSlotStore.AutoSlot), 42, ReportScreen.InkRed, 15);

            for (int i = 1; i <= SaveSlotStore.ManualSlotCount; i++)
            {
                int slot = i;
                Ui.Button(content, SlotLabel(slot), () =>
                {
                    Ui.Clear(_modalLayer);
                    if (saving) { _manualSlot = slot; SaveGame(slot); } else LoadGame(slot);
                }, saving || Slots.Exists(slot), 42, ReportScreen.InkRed, 15);
            }

            var close = Ui.Button(paper, "닫기", () => Ui.Clear(_modalLayer), true, 32, ReportScreen.InkRed, 15);
            Ui.Anchor((RectTransform)close.transform, 0.78f, 0.91f, 0.95f, 0.975f);
        }

        private static bool AnySave => Enumerable.Range(0, SaveSlotStore.ManualSlotCount + 1).Any(Slots.Exists);

        /// <summary>가장 최근에 저장된 슬롯(같은 플레이면 저장 순번, 아니면 저장 시각).</summary>
        private static int LatestSlot() =>
            Enumerable.Range(0, SaveSlotStore.ManualSlotCount + 1).Select(i => (i, d: Slots.Peek(i))).Where(x => x.d != null)
                .OrderByDescending(x => x.d.SavedAtUtc).ThenByDescending(x => x.d.SaveSequence).Select(x => x.i).DefaultIfEmpty(-1).First();

        private void LoadGame() { int slot = LatestSlot(); if (slot >= 0) LoadGame(slot); }

        private void LoadGame(int slot)
        {
            ResetTrailerState();
            try
            {
                if (!Slots.TryRead(slot, out var data)) { Toast("불러오기 실패: 저장 파일이 없거나 손상되었습니다(백업도 실패)."); return; }
                Session = GameSession.Load(data, new GameSessionConfig { Random = new System.Random(_seed + Environment.TickCount), AiProvider = OpenAiCompatibleAiContentProvider.CreateFromEnvironmentOrNull() });
                _resultShownFor = Session.LastContract?.ContractId;
                _endingShown = Session.Endings.ExecutedEnding;
                Toast(Session.Logger.Entries.Count > 0 ? $"불러왔습니다(복구 기록 {Session.Logger.Entries.Count}건 — F1에서 확인)." : "불러왔습니다.");
                if (Session.State.CurrentPhase == GamePhase.Investigation) GoBoard(); else GoDesk();
            }
            catch (Exception e)
            {
                Toast("불러오기 실패(손상된 파일일 수 있음): " + e.Message);
            }
        }

        // ───────────────────────── 개발용 패널 ─────────────────────────

        private void BuildDebugPanel()
        {
            Ui.Clear(_debugLayer);
            var s = Session;
            var panel = Ui.Anchor(Ui.Panel(_debugLayer, "Debug", new Color(0.15f, 0.02f, 0.02f, 0.92f)), 0.62f, 0.22f, 0.995f, 0.95f);
            var content = Ui.Scroll(Ui.Stretch(Ui.Rect(panel, "Scroll"), 4, 4, 4, 4), new Color(0, 0, 0, 0));
            Ui.Line(content, "개발용 패널 (플레이어 비노출 정보) — F1", 22);
            var c = s.CurrentContract ?? s.LastContract;
            if (c != null)
            {
                Ui.Line(content, $"[실제 진실] 유형 {PlaytestTexts.Crime(c.PrimaryCrimeType)}(경찰 분류 {PlaytestTexts.Crime(c.PoliceCrimeType)}) · 세부 {c.Truth.ActualSubtypeId} · 가해자 {PlaytestTexts.TempName(s, c.Truth.PerpetratorId)} / 피해자 {PlaytestTexts.TempName(s, c.Truth.VictimId)} / 방법 {c.Truth.Method} / 도구 {c.Truth.Tool} / 동기 {c.Truth.PrimaryMotive} / 은폐 {c.Truth.CoverUp}", 17);
                Ui.Line(content, $"[공식 결론] 지목 {c.OfficialConclusion.OfficiallyAccusedNpcId ?? "-"} · {c.OfficialConclusion.Outcome} · 확정 {c.OfficialConclusion.IsFinalized}", 17);
                if (c.PlannedMainCaseClue != null)
                    Ui.Line(content, $"[메인 단서 배치] {c.PlannedMainCaseClue} · 위치 {(c.PlannedClueObjectId != null ? PlaytestTexts.Room(ContractContent.CaseCatalog.ObjectRoom(c.PlannedClueObjectId)) + " " + ContractContent.CaseCatalog.ObjectName(c.PlannedClueObjectId) : "사건 현장")}" +
                                     (c.DocumentHolderNpcId != null ? $" · 보유자 {PlaytestTexts.TempName(s, c.DocumentHolderNpcId)}({c.DocumentHolderTag})" : "") +
                                     $" · 사건일 {c.IncidentDate} · 추가 피해자 {c.Truth.AdditionalVictimIds.Count}명", 17);
                foreach (var npc in s.Npcs.All.Where(n => n.ContractId == c.ContractId))
                    Ui.Line(content, $"  {PlaytestTexts.TempName(s, npc.NpcId)}: 실제 {npc.ActualRole} · 지식 {npc.KnownInfoIds.Count} · 믿음 {npc.Beliefs.Count} · 플레이어 의심 {s.Relationships.GetSuspicion(npc.NpcId, s.PlayerId):0} · 위치 {(s.Occupancy.HasPosition(npc.NpcId) ? PlaytestTexts.Room(s.Occupancy.GetRoom(npc.NpcId)) : "-")}", 16);
            }
            Ui.Line(content, "[경찰 의심도] " + string.Join(", ", PoliceRoster.AllPoliceIds.Select(p => $"{p[^1]}:{s.PoliceSuspicion.GetSuspicion(p, s.PlayerId):0}{(s.PoliceLife.IsAlive(p) ? "" : "†")}")) + $" · 추적 {s.Pursuit.Stage}", 17);
            if (c != null && s.CurrentContract != null)
                Ui.Line(content, "[개인 의견 → 실제 가해자] " + string.Join(", ", s.Opinions.All.Where(o => o.Key.Suspect == c.Truth.PerpetratorId)
                    .Select(o => $"{PlaytestTexts.TempName(s, o.Key.Observer)} {o.Value:0}")) + $" · 가해자 식별 {(s.Campaign.CulpritIdentified ? "완료" : "미완")}", 16);
            Ui.Line(content, $"[조직] 신뢰도 {s.Organization.Trust:0} · 메인 단서 {s.MainCase.AcquiredClueNames.Count}개 · 완료 의뢰 {s.MainCase.CompletedContractCount}", 17);
            Ui.Line(content, "[이벤트 로그 최근] " + string.Join(" | ", s.State.EventLog.GetOrdered().Reverse().Take(6).Select(e => e.EventId)), 15, Ui.DimTextColor);
            foreach (var e in s.Logger.Entries.Reverse().Take(5))
                Ui.Line(content, $"[GameLogger] {e.ErrorCode}: {e.Cause}", 15, new Color(1f, 0.6f, 0.5f));

            Ui.Line(content, "TEST_TEMP 진입점 (확정 해금 조건 아님)", 18, new Color(1f, 0.7f, 0.4f));
            Ui.Button(content, "조직 신뢰도 0으로 → 게임 오버 경로", () => { s.Organization.SetTrust(0); s.CheckEndings(); AfterStateChange(); });
            Ui.Button(content, "담당 경찰 의심도 100 → 체포 경로", () =>
            {
                if (s.HandlerPoliceId == null) { Toast("담당 경찰이 없습니다(의뢰 중에만)."); return; }
                s.PoliceSuspicion.SetSuspicion(s.HandlerPoliceId, s.PlayerId, 100f);
                s.CheckEndings();
                AfterStateChange();
            });
            Ui.Button(content, "플레이어가 가해자로 지목된 상태 기록 → 이민 경로", () =>
            {
                Toast(s.RecordPlayerAccused("TEST_TEMP:debug") ? (s.CanEmigrate ? "지목 상태 기록 — 조사 메뉴에서 이민을 고를 수 있다." : "지목 상태 기록(이민 조건 불충족: 실제 살인 사건·추적 전·체포 조건 없음)") : "기록할 수 없다(의뢰 없음 또는 이미 기록).");
                AfterStateChange();
            });
            Ui.Button(content, "메인 사건 단서 전부 지급 → 최종 보고서(UI-404) 진입", () =>
            {
                foreach (var f in typeof(MainCaseClueNames).GetFields().Where(f => f.IsLiteral && f.FieldType == typeof(string)))
                    s.MainCase.AcquireClue((string)f.GetRawConstantValue());
                while (s.MainCase.TryAdvanceStage()) { }
                Toast("메인 사건 단서를 모두 지급했습니다: " + StageName(s.MainCase.CurrentStage));
                AfterStateChange();
            });
            Ui.Button(content, "최종 보고서 UI 테스트 세션 시작 (저장 슬롯 미사용)", () => StartFinalReportTestSession(false));
            Ui.Button(content, "최종 보고서 자동 완성 → 수화기·엔딩 테스트 (저장 슬롯 미사용)", () => StartFinalReportTestSession(true));
        }

        /// <summary>
        /// 최종 보고서·후속 엔딩 전용 격리 테스트 세션. 자동/수동 저장 슬롯을 읽거나 덮어쓰지 않는다.
        /// F10은 보고서 UI 직접 입력, Shift+F10은 보고서 빈칸 자동 완성 후 수화기 선택 테스트용.
        /// </summary>
        private void StartFinalReportTestSession(bool autoCompleteReport)
        {
            if (_autoPlayRoutine != null)
            {
                StopCoroutine(_autoPlayRoutine);
                _autoPlayRoutine = null;
            }
            if (_autoPlayDiagnosticsActive)
                EndAutoPlayDiagnostics("최종 보고서 테스트 세션으로 전환");

            _autoPlaySession = true; // AutoSave/SaveGame 슬롯 변경 방지
            _seed = FinalReportTestSeed;
            _resultShownFor = null;
            _endingShown = null;
            _debugVisible = false;
            _deskFocused = false;

            try
            {
                Session = new GameSession(new GameSessionConfig { RandomSeed = _seed, AiProvider = null });
                Session.StartNewGame();
                Session.CompletePrologue();

                // 최종 보고서 UI에 필요한 모든 메인 사건 단서를 TEST_TEMP 세션에만 지급한다.
                foreach (var field in typeof(MainCaseClueNames).GetFields()
                    .Where(f => f.IsLiteral && f.FieldType == typeof(string)))
                {
                    Session.MainCase.AcquireClue((string)field.GetRawConstantValue());
                }

                while (Session.MainCase.TryAdvanceStage()) { }
                // 테스트 모드에서만 최종 보고서 진입 조건을 확실히 맞춘다. 정식 게임 진행 규칙은 변경하지 않는다.
                if (Session.MainCase.CurrentStage != MainCaseTruthStage.DesignerTruth)
                    Session.MainCase.RestoreStage(MainCaseTruthStage.DesignerTruth);
                Session.PostReport.RestoreStages(PhoneCallStage.NotReached, RebelRecruitmentStage.NotOffered);

                GoDesk();

                string autoCompleteFailure = null;
                if (autoCompleteReport)
                {
                    if (!AutoCompleteFinalReportForTest(out autoCompleteFailure))
                        Log("개발 테스트 보고서 자동 완성 실패: " + autoCompleteFailure);
                    else
                        Log("개발 테스트: 최종 보고서 자동 완성 및 수화기 질문 대기 상태 진입.");
                }
                else
                {
                    Log("개발 테스트: 최종 보고서 직접 입력 모드.");
                }

                FocusDesk(DeskObjectKind.Typewriter, () => OpenWindow(_finalReport.Open));
                Toast(autoCompleteReport
                    ? (autoCompleteFailure == null
                        ? "테스트 보고서를 자동 완성했습니다. 보고서 화면을 닫고 책상 수화기를 눌러 엔딩을 확인하세요."
                        : "자동 완성은 실패했지만 보고서 화면을 열었습니다. 직접 입력을 확인하세요: " + autoCompleteFailure)
                    : "최종 보고서 UI 테스트입니다. 표시된 단서 이름을 입력해 빈칸·타자기 연출을 확인하세요.");
            }
            catch (Exception ex)
            {
                // 실패해도 격리 세션 상태를 유지해 이후 자동 저장이 실제 슬롯에 쓰이지 않게 한다.
                _autoPlaySession = true;
                Debug.LogException(ex);
                Toast("최종 보고서 테스트 준비 실패: " + ex.Message);
            }
        }

        /// <summary>정식 WriteFinalReport 판정 API를 사용해 빈칸을 자동 입력한다. UI·저장·엔딩 규칙은 우회하지 않는다.</summary>
        private bool AutoCompleteFinalReportForTest(out string failureReason)
        {
            failureReason = null;
            var report = Session?.FinalReport?.Report;
            if (report == null)
            {
                failureReason = "최종 보고서 상태가 없습니다.";
                return false;
            }

            const int maxAttempts = 64;
            int attempts = 0;
            while (!report.IsComplete && attempts++ < maxAttempts)
            {
                var currentGroup = report.CurrentGroupBlankIndices;
                if (currentGroup == null || currentGroup.Count == 0)
                    break;

                string clueName = null;
                foreach (int index in currentGroup)
                {
                    var blank = report.Blanks[index];
                    clueName = blank.AcceptedClueNames.FirstOrDefault(name => !blank.CollectedClueNames.Contains(name));
                    if (!string.IsNullOrEmpty(clueName)) break;
                }

                if (string.IsNullOrEmpty(clueName))
                {
                    failureReason = "현재 빈칸 묶음에서 아직 입력하지 않은 정답 단서를 찾지 못했습니다.";
                    return false;
                }

                var outcome = Session.WriteFinalReport(clueName);
                if (outcome != FillBlankOutcome.Filled && outcome != FillBlankOutcome.PartiallyFilled)
                {
                    failureReason = $"단서 '{clueName}' 입력이 {outcome}으로 판정됐습니다.";
                    return false;
                }
            }

            if (!report.IsComplete)
            {
                failureReason = $"최대 시도 {maxAttempts}회 안에 모든 빈칸이 완성되지 않았습니다. 완료={report.Blanks.Count(b => b.IsFilled)}/{report.Blanks.Count}.";
                return false;
            }

            if (Session.PostReport.PhoneStage != PhoneCallStage.AwaitingAnswer)
            {
                failureReason = $"보고서는 완성됐지만 수화기 단계가 예상 상태가 아닙니다: {Session.PostReport.PhoneStage}.";
                return false;
            }

            return true;
        }

        // ───────────────────────── 입력 ─────────────────────────

        private void Update()
        {
            _boardCameraInputAllowed = false;
            if (_toastLayer.gameObject.activeSelf && Time.time > _toastUntil) _toastLayer.gameObject.SetActive(false);
            var kb = Keyboard.current;
            // 설정에서 키를 바꾸거나 컴퓨터 검색창에 입력 중인 키가 게임 조작으로 전달되지 않게 한다.
            if (_settings != null && _settings.HandleKeyCapture(kb)) return;
            if (_computer != null && _computer.HandleKeyInput(kb)) return;
            MonitorAutoPlayWatchdog();
            if (Current == View.Title && _modalLayer.childCount == 0) _title.HandleKeys(kb);
            _mood.Set(Current == View.Desk); // 메인화면(책상 화면)에서만 분위기 조명·후처리
            SyncBackgroundMusic();
            UpdateTrailerTitleMusic();
            UpdateFirstContractTips();
            // 전화가 울리는 조건: 책상 화면에서 의뢰를 기다리거나 보고 후 전화 답을 기다릴 때. 평소에는 계속 울린다.
            // F8 도입 나레이션이 사무실을 가리는 동안은 울리지 않고, 사무실이 보이기 시작할 때부터 울린다.
            UpdatePhoneRingAudio(Session != null && Current == View.Desk && _phone != null && !_phone.InCall && !_trailerEndingSilence
                && !_trailerNarrationCovering && !_trailerOfficeAudioHeld
                && (Session.State.CurrentPhase == GamePhase.Idle && !Session.IsGameOver
                    || Session.PostReport.PhoneStage == PhoneCallStage.AwaitingAnswer));

            // F8/F10은 Unity Editor 또는 Development Build에서만 활성화한다.
            // 일반 배포 빌드에서는 테스트 세션을 시작하는 입력 경로 자체가 컴파일되지 않는다.
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (EnableDeveloperHotkeys && kb != null && kb.f8Key.wasPressedThisFrame)
            {
                HandleTemporaryAutoPlayHotkey();
                return;
            }
            if (EnableDeveloperHotkeys && kb != null && kb.f10Key.wasPressedThisFrame)
            {
                if (Current == View.Title)
                {
                    bool autoComplete = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                    StartFinalReportTestSession(autoComplete);
                }
                else
                {
                    Toast("최종 보고서 테스트는 타이틀 화면에서 F10 또는 Shift+F10으로 시작하세요.");
                }
                return;
            }
#endif
            if (Session == null) return;

            // 보고서 형태의 결과지는 버튼 없이 Enter/Esc/Space 또는 종이 클릭으로 닫는다.
            if (_contractResultOpen)
            {
                if (Time.frameCount == _contractResultOpenedFrame)
                    return;

                bool dismissContract = GameKeyBindings.WasPressed(kb, GameKeyAction.MenuConfirm)
                    || GameKeyBindings.WasPressed(kb, GameKeyAction.Back)
                    || GameKeyBindings.WasPressed(kb, GameKeyAction.DismissResult)
                    || (kb != null && kb.numpadEnterKey.wasPressedThisFrame);
                var contractMouse = Mouse.current;
                if (!dismissContract && contractMouse != null && contractMouse.leftButton.wasPressedThisFrame)
                    dismissContract = true;
                if (dismissContract) CloseContractResult();
                return;
            }

            // 회의 결론 기록지는 버튼 없이 클릭 또는 Enter/Esc로 닫는다.
            if (_meetingResultOpen)
            {
                // 판정 버튼을 누른 같은 프레임의 마우스 클릭이 결과지를 즉시 닫지 않게 한다.
                if (Time.frameCount == _meetingResultOpenedFrame)
                    return;

                bool dismiss = GameKeyBindings.WasPressed(kb, GameKeyAction.MenuConfirm)
                    || GameKeyBindings.WasPressed(kb, GameKeyAction.Back)
                    || GameKeyBindings.WasPressed(kb, GameKeyAction.DismissResult)
                    || (kb != null && kb.numpadEnterKey.wasPressedThisFrame);
                var resultMouse = Mouse.current;
                if (!dismiss && resultMouse != null && resultMouse.leftButton.wasPressedThisFrame)
                    dismiss = true;
                if (dismiss) CloseMeetingResult();
                return;
            }

            if (kb != null)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (EnableDeveloperHotkeys && kb.f1Key.wasPressedThisFrame) { _debugVisible = !_debugVisible; RefreshHud(); }
#endif
                if (GameKeyBindings.WasPressed(kb, GameKeyAction.SaveGame)) SaveGame();
                if (GameKeyBindings.WasPressed(kb, GameKeyAction.LoadGame) && !_autoPlaySession && AnySave) LoadGame();

                if (GameKeyBindings.WasPressed(kb, GameKeyAction.ToggleContractReport))
                {
                    // 확대된 책상 사건보드에서는 보고서 탭만 열고 닫는다.
                    if (_caseBoard != null && _caseBoard.IsOpen)
                    {
                        if (_report.IsBoardTabOpen) _report.CloseBoardTab();
                        else _report.OpenBoardTab();
                        return;
                    }

                    // 일반 의뢰 보고서는 조사 현장과 책상 모두 Tab으로 토글한다.
                    if (_report != null && _report.IsOpen)
                    {
                        _report.CloseByTab();
                        return;
                    }

                    bool canOpenReport = !_phone.InCall
                        && !_cameraMoving
                        && !_unfoldTransition
                        && !_field.DialogueOpen
                        && !InvestigationMemoShown
                        && WindowLayer.childCount == 0
                        && _modalLayer.childCount == 0;

                    if (canOpenReport && Current == View.Board && Session.CurrentContract != null)
                    {
                        OpenWindow(_report.Open);
                        return;
                    }

                    if (canOpenReport && Current == View.Desk)
                    {
                        _report.OpenList();
                        return;
                    }
                }

                if (GameKeyBindings.WasPressed(kb, GameKeyAction.Back) && Current == View.Desk && !_phone.InCall && !_cameraMoving && !_unfoldTransition)
                {
                    if (_report != null && _report.IsBoardTabOpen)
                    {
                        _report.CloseBoardTab();
                        return;
                    }
                    if (_finalReport != null && _finalReport.IsOpen)
                    {
                        _finalReport.Close();
                        return;
                    }
                    if (_caseBoard != null && _caseBoard.IsOpen)
                    {
                        _caseBoard.CloseVisuals();
                        Desk.RestoreMainCameraAfterCaseBoard(MainCamera);
                        Desk.SetCaseBoardFocusOcclusion(false);
                        _deskFocused = false;
                        StartCoroutine(MoveCameraTo(Desk.CameraPose.position, Desk.CameraPose.rotation, Desk.CameraFov ?? _defaultFov, null));
                        return;
                    }
                    if (!_deskFocused && WindowLayer.childCount == 0 && _modalLayer.childCount == 0)
                    {
                        ShowTitle();
                        return;
                    }
                }
            }

            // 전화 울림은 벨소리로 알리므로 전화기 위 화살표는 띄우지 않는다(사용자 지정 2026-12-07). 벨소리는 UpdatePhoneRingAudio.
            Desk.SetRinging(false);
            Desk.SetLabelsVisible(!_phone.InCall && !_deskFocused);
            UpdateDeskFocusReturn();

            // 이동 입력은 카메라 보간 상태와 분리한다. 전환 플래그가 남아 있어도
            // 실제 대화·창·전화·모달이 닫혀 있고 현장 화면이면 WASD를 처리한다.
            bool movementUiBlocked = _phone.InCall || WindowLayer.childCount > 0
                || _modalLayer.childCount > 0 || _field.DialogueOpen
                || (_caseBoard != null && _caseBoard.IsOpen);
            if (Current == View.Board && !movementUiBlocked)
                UpdatePlayerMovement(kb);

            bool blocked = _phone.InCall || _cameraMoving || _unfoldTransition || WindowLayer.childCount > 0 || _modalLayer.childCount > 0 || _field.DialogueOpen
                || (_caseBoard != null && _caseBoard.IsOpen);

            // 마우스 시점(사용자 지정): 현장에서 창·대화·조사 메뉴가 없으면 커서를 잠그고 마우스 움직임으로 카메라를 돌린다.
            // 커서가 필요한 화면(창·대화창·모달·조사 메뉴)이나 Alt를 누르는 동안은 커서를 풀어 UI를 클릭할 수 있게 한다.
            bool mouseLook = Current == View.Board
                && !_trailerRecordingMode
                && !blocked
                && !GameKeyBindings.IsPressed(kb, GameKeyAction.ShowCursor);
            SetMouseLook(mouseLook);

            // 사건보드에서는 카드가 아닌 3D 압정과 붉은 실을 직접 클릭해 조작한다.
            // 보고서 탭·모달이 열려 있으면 그 UI 입력을 우선한다.
            bool boardPointerBlocked = _phone.InCall || _cameraMoving || _unfoldTransition
                || WindowLayer.childCount > 0 || _modalLayer.childCount > 0 || _field.DialogueOpen;
            if (_caseBoard != null && _caseBoard.IsOpen && !boardPointerBlocked)
                _caseBoard.HandlePointerInput();

            if (Current == View.Board)
            {
                UpdateFieldMarks(blocked);
                // 대화창이 덮는 화면 아래쪽 HUD(기록·조사 메뉴 버튼)는 대화 중에 숨긴다.
                foreach (var go in _hiddenDuringDialogue) if (go != null) go.SetActive(!_field.DialogueOpen);
                Board.SetNpcPiecesPaused(Session, _field.DialogueOpen);
                if (_pieceSyncPending && !_field.DialogueOpen && !_holdPiecesForDialogue)
                {
                    _pieceSyncPending = false;
                    Board.SyncPieces(Session, animate: true);
                }
                _boardCameraInputAllowed = mouseLook;
            }
            // 대화창의 대사는 클릭뿐 아니라 E로도 넘긴다(사용자 지정, 현장·회의 공통). 대화를 연 E와 같은 프레임에는 넘기지 않는다.
            if (_field.DialogueOpen && GameKeyBindings.WasPressed(kb, GameKeyAction.Interact)
                && Time.frameCount != _dialogueOpenedFrame)
                _field.TryAdvance();
            if (blocked) return;

            if (Current == View.Board)
            {
                if (GameKeyBindings.WasPressed(kb, GameKeyAction.Interact))
                {
                    bool shiftHeld = GameKeyBindings.IsPressed(kb, GameKeyAction.AssassinateModifier);
                    if (!shiftHeld || !TryOpenAssassinationPrompt())
                        InteractNearest();
                }
                return;
            }

            var mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame || MainCamera == null) return;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;

            if (Current == View.Desk)
            {
                var ray = MainCamera.ScreenPointToRay(mouse.position.ReadValue());
                if (Desk != null && Desk.TryPickMarker(ray, out var kind))
                    Interact(kind);
            }
        }


        /// <summary>
        /// 현장 카메라는 모든 PieceView.Update가 끝난 뒤 한 번만 갱신한다.
        /// Update와 F8 이동 대기 코루틴에서 중복 갱신하면 추적 위치가 프레임마다 달라져 흔들린다.
        /// </summary>
        private void LateUpdate()
        {
            if (Current != View.Board || Session == null || MainCamera == null
                || (_phone != null && _phone.InCall) || _cameraMoving || _unfoldTransition)
                return;

            UpdateBoardCamera(_boardCameraInputAllowed);
        }

        // ───────────────────────── 임시 자동 플레이(F8) ─────────────────────────

        /// <summary>
        /// 타이틀 화면에서 F8: 저장 데이터와 분리된 트레일러 녹화 세션을 만들고, 게임 장면을 순서대로 자동 재생한다.
        /// 오류·실패·진행 정체는 로그 파일에 기록한다.
        /// </summary>
        private void BeginAutoPlayDiagnostics(int seed)
        {
            if (_autoPlayDiagnosticsActive) EndAutoPlayDiagnostics("이전 테스트 종료");
            _autoPlayActionCount = 0;
            _autoPlayFailureCount = 0;
            _autoPlayUnityErrorCount = 0;
            _autoPlayWarningCount = 0;
            _autoPlayStallCount = 0;
            _autoPlayStallReported = false;
            _autoPlayMeetingStartFailed = false;
            _autoPlayFinalResultLoggedContractId = null;
            _autoPlayConcealUnavailabilityLogged.Clear();

            try
            {
                var directory = Path.Combine(Application.persistentDataPath, "CaseFileOmission", "Diagnostics");
                Directory.CreateDirectory(directory);
                _autoPlayLogPath = Path.Combine(directory, $"AutoPlay_{DateTime.Now:yyyyMMdd_HHmmss_fff}.log");
                _autoPlayLogWriter = new StreamWriter(_autoPlayLogPath, false, new UTF8Encoding(true)) { AutoFlush = true };
                _autoPlayDiagnosticsActive = true;
                _autoPlayLastProgressRealtime = Time.realtimeSinceStartup;
                Application.logMessageReceived += CaptureAutoPlayUnityLog;
                AutoPlayTrace("START", $"seed={seed}; {AutoPlaySnapshot()}", true);
            }
            catch (Exception ex)
            {
                _autoPlayDiagnosticsActive = false;
                Application.logMessageReceived -= CaptureAutoPlayUnityLog;
                try { _autoPlayLogWriter?.Dispose(); } catch { }
                _autoPlayLogWriter = null;
                Debug.LogError("[CaseFileOmission 자동 진단] 로그 파일을 열지 못했습니다: " + ex.Message);
            }
        }

        private void CaptureAutoPlayUnityLog(string condition, string stackTrace, LogType type)
        {
            if (!_autoPlayDiagnosticsActive) return;
            if (type == LogType.Warning)
            {
                _autoPlayWarningCount++;
                AutoPlayTrace("UNITY_WARNING", condition + " | " + stackTrace, false);
                return;
            }
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            _autoPlayUnityErrorCount++;
            AutoPlayTrace("UNITY_ERROR_" + type.ToString().ToUpperInvariant(),
                condition + " | " + stackTrace + " | " + AutoPlaySnapshot(), false);
        }

        private void AutoPlayTrace(string category, string message, bool progress = false)
        {
            if (!_autoPlayDiagnosticsActive) return;
            if (progress)
            {
                _autoPlayLastProgressRealtime = Time.realtimeSinceStartup;
                _autoPlayStallReported = false;
            }

            var safeMessage = (message ?? string.Empty).Replace("\r", string.Empty).Replace("\n", " | ");
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{category}] {safeMessage}";
            try
            {
                _autoPlayLogWriter?.WriteLine(line);
                _autoPlayLogWriter?.Flush();
            }
            catch { }
            Log($"[진단][{category}] {safeMessage}");
        }

        private void RecordAutoPlayAction(string action, bool success, string detail)
        {
            if (success) _autoPlayActionCount++;
            else _autoPlayFailureCount++;
            AutoPlayTrace(success ? "ACTION_OK" : "ACTION_FAIL",
                $"{action}: {detail} | {AutoPlaySnapshot()}", true);
        }

        private string AutoPlaySnapshot()
        {
            if (Session == null) return $"view={Current}; session=null";
            string contract = Session.CurrentContract?.ContractId ?? Session.LastContract?.ContractId ?? "-";
            int clues = 0;
            if (Session.CurrentContract != null)
            {
                try { clues = Session.Clues.GetHeldByPlayerClueIds(Session.CurrentContract.ContractId).Count; }
                catch { clues = -1; }
            }
            return $"view={Current}; phase={Session.State.CurrentPhase}; contract={contract}; room={Session.PlayerRoom ?? "-"}; remainingSlots={Session.State.RemainingTimeSlots}; blockEnded={Session.State.IsTimeBlockEnded}; heldClues={clues}; gameOver={Session.IsGameOver}";
        }

        private bool AutoPlayIsRecoveryCondition()
        {
            var condition = Session?.CurrentContract?.OrgCondition;
            return condition != null
                && (condition.Type == CaseFileOmission.Contracts.OrganizationConditionType.RecoverBody
                    || condition.Type == CaseFileOmission.Contracts.OrganizationConditionType.RecoverItem);
        }

        private bool AutoPlayRecoveryTargetHeld()
        {
            var condition = Session?.CurrentContract?.OrgCondition;
            if (condition == null || string.IsNullOrEmpty(condition.TargetId) || Session == null)
                return false;
            return Session.Clues.Exists(condition.TargetId)
                && Session.Clues.GetRecord(condition.TargetId).WorldState == CaseFileOmission.Evidence.ClueWorldState.HeldByPlayer;
        }

        private bool AutoPlayIsPendingRecoveryRoom(string roomId)
        {
            if (!AutoPlayIsRecoveryCondition() || AutoPlayRecoveryTargetHeld() || string.IsNullOrEmpty(roomId))
                return false;
            var material = Session.Materials.FirstOrDefault(m => m.MaterialId == Session.CurrentContract.OrgCondition.TargetId);
            return material != null && material.RoomId == roomId;
        }

        private bool AutoPlayConcealTargetsSatisfied()
        {
            var condition = Session?.CurrentContract?.OrgCondition;
            if (condition == null || condition.Type != CaseFileOmission.Contracts.OrganizationConditionType.ConcealCulpritClues
                || condition.TargetIds.Count != 2 || Session == null)
                return false;
            return condition.TargetIds.All(id => Session.Clues.Exists(id) && Session.Clues.GetRecord(id).IsConcealed);
        }

        private bool AutoPlayOrgActionStillNeedsInvestigation()
        {
            if (AutoPlayIsRecoveryCondition()) return !AutoPlayRecoveryTargetHeld();
            var condition = Session?.CurrentContract?.OrgCondition;
            return condition != null
                && condition.Type == CaseFileOmission.Contracts.OrganizationConditionType.ConcealCulpritClues
                && !AutoPlayConcealTargetsSatisfied();
        }

        /// <summary>
        /// 테스트 전용 봇은 기존 의뢰 보고서 판정기로 작성 가능한 문단을 제출한다.
        /// 근거가 부족한 문단은 미완료 상태로 남겨 조사 필요 여부를 진단한다.
        /// </summary>
        /// <summary>보고서 문단의 핵심 개념마다 대표 낱말 하나씩 모은 답(자동 진행용). 개념이 없으면 null.</summary>
        private static string AutoPlayReportAnswer(CaseFileOmission.Reports.ReportTarget target)
        {
            var words = target.Concepts
                .Select(c => c.Synonyms.FirstOrDefault(w => !string.IsNullOrWhiteSpace(w)))
                .Where(w => !string.IsNullOrWhiteSpace(w))
                .ToList();
            if (words.Count == 0) return null;
            string answer = string.Join(" ", words);
            // 판정기는 공백을 빼고 글자 수를 세므로, 짧은 답(예: 낱말 하나)은 의미 불명확으로 떨어지지 않게 앞말을 붙인다.
            if (answer.Replace(" ", "").Length < CaseFileOmission.Reports.NarrativeReportJudge.MinimumAnswerLength + 2)
                answer = "확인된 사실은 " + answer;
            return answer;
        }

        private void AutoPlayTryWriteContractReport()
        {
            if (_trailerCollectingEvidence) return;
            var session = Session;
            if (session?.CurrentContract == null || session.Report == null || session.IsGameOver)
                return;

            try
            {
                session.RefreshReportUnlocks();
                foreach (var target in session.GetReportTargets())
                {
                    var slot = session.Report.GetOrAddSlot(target.Index);
                    if (!slot.Unlocked || slot.Status == CaseFileOmission.Reports.ReportSlotStatus.Completed)
                        continue;

                    // 보고서는 실제 사건의 전말을 정리하는 곳이다. 조직 조건(미제·지정 범인 등)은 회의 카드게임에서 맞추므로
                    // 여기서는 조건과 상관없이 모든 문단을 진실대로 채운다(사용자 확정 2026-12-04).

                    string answer = AutoPlayReportAnswer(target);
                    if (answer == null) continue;
                    var before = slot.Status;
                    var outcome = session.SubmitReportAnswer(target.Index, answer);
                    var after = session.Report.GetOrAddSlot(target.Index).Status;

                    if (after == CaseFileOmission.Reports.ReportSlotStatus.Completed
                        && before != CaseFileOmission.Reports.ReportSlotStatus.Completed)
                    {
                        RecordAutoPlayAction("의뢰 보고서 문단 작성: " + target.Category, true,
                            "기존 판정기가 내용과 보유 근거를 통과시킴");
                    }
                    else if (after != before)
                    {
                        AutoPlayTrace("REPORT_SLOT_STATUS",
                            $"문단={target.Index + 1}; category={target.Category}; outcome={outcome}; status={after}; {AutoPlaySnapshot()}", true);
                    }
                }
            }
            catch (Exception ex)
            {
                AutoPlayTrace("REPORT_AUTOFILL_EXCEPTION", ex + " | " + AutoPlaySnapshot(), true);
            }
        }

        /// <summary>조직의 회수 대상이 있는 방에서, 목격 가능 인물이 없을 때만 실제 Steal 행동을 시도한다.</summary>
        private bool AutoPlayTryRecoverOrganizationTarget()
        {
            if (_trailerCollectingEvidence) return false;
            if (!AutoPlayIsRecoveryCondition() || AutoPlayRecoveryTargetHeld() || Session?.CurrentContract == null)
                return false;

            var session = Session;
            var condition = session.CurrentContract.OrgCondition;
            var material = session.Materials.FirstOrDefault(m => m.MaterialId == condition.TargetId);
            if (material == null || material.RoomId != session.PlayerRoom || !session.IsStealable(material))
                return false;

            var livingNpcs = session.Npcs.GetByContract(session.CurrentContract.ContractId)
                .Where(n => n.IsAlive && session.Occupancy.HasPosition(n.NpcId)
                    && session.Occupancy.GetRoom(n.NpcId) == session.PlayerRoom)
                .Select(n => n.NpcId).ToList();
            var livingPolice = CaseFileOmission.Police.PoliceRoster.AllPoliceIds
                .Where(id => session.PoliceLife.IsAlive(id) && session.Occupancy.HasPosition(id)
                    && session.Occupancy.GetRoom(id) == session.PlayerRoom)
                .ToList();

            if (livingNpcs.Count > 0 || livingPolice.Count > 0)
            {
                AutoPlayTrace("ORG_RECOVERY_DEFERRED",
                    $"대상={condition.TargetId}; 방={session.PlayerRoom}; 목격 가능 인물={livingNpcs.Count + livingPolice.Count}. 안전한 시점이 아니므로 회수를 미룸.");
                return false;
            }

            int cost = session.IsBodyMaterial(condition.TargetId) ? GameSession.BodyRemovalCost : GameSession.DefaultActionCost;
            if (session.State.RemainingTimeSlots < cost)
                return false;

            var result = session.Steal(condition.TargetId);
            if (result.Success)
            {
                AfterStateChange(false);
                var incident = session.Campaign.TheftIncidents.FirstOrDefault(i => i.MaterialId == condition.TargetId);
                string witnessNote = incident != null && incident.WitnessIds.Count > 0
                    ? $" 절도 목격 기록={incident.WitnessIds.Count}명."
                    : " 실행 직전 같은 방의 생존 NPC·경찰 없음.";
                RecordAutoPlayAction("조직 지정 대상 회수", true, condition.TargetId + witnessNote);
                AutoPlayTryWriteContractReport();
            }
            else
            {
                RecordAutoPlayAction("조직 지정 대상 회수", false, PlaytestTexts.Failure(result.Failure));
            }
            return result.Success;
        }

        /// <summary>조직이 지정한 범인 관련 단서를 기존 물리적 증거 조작 시스템으로 은폐한다.</summary>
        private void AutoPlayTryConcealOrganizationTargets()
        {
            if (_trailerCollectingEvidence) return;
            var session = Session;
            var condition = session?.CurrentContract?.OrgCondition;
            if (condition == null
                || condition.Type != CaseFileOmission.Contracts.OrganizationConditionType.ConcealCulpritClues
                || session.State.CurrentPhase != CaseFileOmission.Core.GamePhase.Investigation
                || session.State.IsTimeBlockEnded)
                return;

            // F8 트레일러는 마지막 시간 칸까지 조작 행동에 쓰지 않는다.
            // 담당 경찰에게 걸어가 회의를 요청할 수 있도록 최소 1칸을 남긴다.
            if (_trailerRecordingMode
                && session.State.RemainingTimeSlots <= GameSession.DefaultActionCost)
                return;

            foreach (var clueId in condition.TargetIds)
            {
                if (!session.Clues.Exists(clueId)
                    || session.Clues.GetRecord(clueId).WorldState != CaseFileOmission.Evidence.ClueWorldState.HeldByPlayer
                    || session.Clues.GetRecord(clueId).IsConcealed)
                    continue;

                if (!session.IsPhysicalManipulationUnlocked)
                {
                    if (_autoPlayConcealUnavailabilityLogged.Add(clueId))
                        AutoPlayTrace("ORG_CONCEAL_LOCKED",
                            $"대상={clueId}; 기존 게임 규칙상 물리 조작이 잠겨 있음. 규칙을 우회하지 않음.");
                    continue;
                }
                if (session.Clues.GetDefinition(clueId).Format != CaseFileOmission.Evidence.ClueFormat.PhysicalObject)
                {
                    if (_autoPlayConcealUnavailabilityLogged.Add(clueId))
                        AutoPlayTrace("ORG_CONCEAL_NOT_PHYSICAL",
                            $"대상={clueId}; 물리적 증거가 아니어서 기존 조작 API로 은폐할 수 없음.");
                    continue;
                }
                if (session.Clues.GetHeldByPlayerClueIds(session.CurrentContract.ContractId).Count < 2) continue;
                if (session.State.RemainingTimeSlots < GameSession.DefaultActionCost) return;

                var result = session.AttemptPhysicalManipulation(clueId,
                    CaseFileOmission.Evidence.ManipulationType.Conceal);
                if (result.Outcome == CaseFileOmission.Evidence.ManipulationOutcome.Succeeded)
                {
                    AfterStateChange(false);
                    _autoPlayConcealUnavailabilityLogged.Remove(clueId);
                    RecordAutoPlayAction("조직 지정 단서 은폐", true,
                        $"대상={clueId}; 적용 성공률={result.ProbabilityUsed:0.#}%");
                }
                else if (result.Outcome == CaseFileOmission.Evidence.ManipulationOutcome.Failed)
                {
                    RecordAutoPlayAction("조직 지정 단서 은폐", false,
                        $"대상={clueId}; 기존 물리 조작 판정 실패; 적용 성공률={result.ProbabilityUsed:0.#}%");
                }
                else
                {
                    AutoPlayTrace("ORG_CONCEAL_WAITING", $"대상={clueId}; outcome={result.Outcome}; {AutoPlaySnapshot()}");
                }

                if (session.State.IsTimeBlockEnded || session.IsGameOver) return;
            }
        }

        private string AutoPlayConclusionTarget()
        {
            var contract = Session?.CurrentContract;
            if (contract == null) return null;
            var condition = contract.OrgCondition;

            switch (condition.Type)
            {
                case CaseFileOmission.Contracts.OrganizationConditionType.KeepUnsolved:
                    return null;
                case CaseFileOmission.Contracts.OrganizationConditionType.DesignateOfficialCulprit:
                    return condition.TargetId ?? contract.Truth.PerpetratorId;
                case CaseFileOmission.Contracts.OrganizationConditionType.DisguiseAsSuicide:
                    return contract.Truth.VictimId;
                default:
                    return contract.Truth.PerpetratorId
                           ?? Session?.Report?.GetSection(CaseFileOmission.Reports.ReportSection.Perpetrator).ClaimedNpcId;
            }
        }

        private void AutoPlayTryConcludeMeeting(GameSession session, bool forceConclusion = false)
        {
            if (session == null || session.IsGameOver || session.CurrentContract == null
                || session.State.CurrentPhase != CaseFileOmission.Core.GamePhase.Meeting)
                return;

            if (AutoPlayOrgActionStillNeedsInvestigation() && !forceConclusion)
            {
                AutoPlayTrace("ORG_OBJECTIVE_NOT_MET_YET",
                    $"condition={session.CurrentContract.OrgCondition.Type}; 회수/은폐 조건이 미달성이라 이번 회의에서는 결론을 내리지 않고 다음 조사 시간대로 돌아감. {AutoPlaySnapshot()}", true);
                return;
            }

            if (AutoPlayOrgActionStillNeedsInvestigation() && forceConclusion)
            {
                AutoPlayTrace("ORG_OBJECTIVE_LIMIT_REACHED",
                    $"condition={session.CurrentContract.OrgCondition.Type}; 자동 조사 반복 한도에 도달해 실제 게임 규칙으로 결론을 시도함. 조건 달성 여부는 종료 후 판정됨. {AutoPlaySnapshot()}", true);
            }

            AutoPlayTryWriteContractReport();
            string accusedId = AutoPlayConclusionTarget();
            AutoPlayTrace("CONCLUSION_PLAN",
                $"condition={session.CurrentContract.OrgCondition.Type}; target={accusedId ?? "(미지목)"}; {AutoPlaySnapshot()}", true);

            if (session.CurrentContract.OrgCondition.Type == CaseFileOmission.Contracts.OrganizationConditionType.DisguiseAsSuicide
                && !session.IsSuicideClaim(accusedId))
            {
                AutoPlayTrace("SUICIDE_CONCLUSION_NOT_VALID",
                    $"지목={accusedId}; 기존 규칙상 자살 결론 유효 대상이 아님. 의뢰 데이터와 조건을 확인해야 함.");
            }

            for (int attempt = 1; attempt <= 3
                && Session == session && !session.IsGameOver && session.CurrentContract != null
                && session.State.CurrentPhase == CaseFileOmission.Core.GamePhase.Meeting; attempt++)
            {
                try
                {
                    var result = session.ProposeConclusion(accusedId);
                    RecordAutoPlayAction("회의 결론 제안", true,
                        $"시도={attempt}/3; 지목={accusedId ?? "(미지목)"}; 결과={result.Outcome}; 찬성={result.AcceptCount}; 반대={result.RejectCount}");
                    AfterStateChange(false);

                    if (session.CurrentContract == null || session.IsGameOver)
                    {
                        AutoPlayLogFinalContractResult();
                        return;
                    }
                    if (result.Outcome != CaseFileOmission.Meeting.ConclusionOutcome.NeedsVerification)
                        break;
                }
                catch (Exception ex)
                {
                    AutoPlayTrace("CONCLUSION_EXCEPTION", ex + " | " + AutoPlaySnapshot(), true);
                    break;
                }
            }
        }

        private void AutoPlayLogFinalContractResult()
        {
            var session = Session;
            var contract = session?.LastContract;
            if (session == null || contract == null || _autoPlayFinalResultLoggedContractId == contract.ContractId)
                return;
            _autoPlayFinalResultLoggedContractId = contract.ContractId;

            if (contract.OrgCondition.HasCondition)
            {
                bool achieved = contract.OrgCondition.Achieved == true;
                RecordAutoPlayAction("조직 조건 최종 판정", achieved,
                    $"{PlaytestTexts.Condition(session, contract.OrgCondition)}; outcome={contract.OfficialConclusion.Outcome}");
            }
            else
            {
                AutoPlayTrace("ORG_CONDITION_NONE", "이번 의뢰에는 조직 조건이 없으므로 달성 판정을 적용하지 않음.");
            }

            var suspicion = CaseFileOmission.Police.PoliceRoster.AllPoliceIds
                .Select(id => session.PoliceSuspicion.GetSuspicion(id, session.PlayerId)).ToList();
            int highSuspicionCount = suspicion.Count(value => value >= CaseFileOmission.Police.PolicePursuitController.HighSuspicionThreshold);
            float maxSuspicion = suspicion.Count == 0 ? 0f : suspicion.Max();
            bool arrested = session.Endings.ExecutedEnding == CaseFileOmission.Endings.GameEndingType.Arrest;
            AutoPlayTrace("CONTRACT_RESULT_CHECK",
                $"contract={contract.ContractId}; outcome={contract.OfficialConclusion.Outcome}; officialAccused={contract.OfficialConclusion.OfficiallyAccusedNpcId ?? "-"}; " +
                $"orgCondition={contract.OrgCondition.Type}; achieved={contract.OrgCondition.Achieved?.ToString() ?? "판정 안 됨"}; " +
                $"handler={contract.HandlerPoliceId}; maxPoliceSuspicion={maxSuspicion:0.#}; policeAtOrAbove70={highSuspicionCount}; " +
                $"pursuit={session.Pursuit.Stage}; arrested={arrested}; gameOver={session.IsGameOver}; resultView={Current}", true);
        }

        private void MonitorAutoPlayWatchdog()
        {
            if (!_autoPlayDiagnosticsActive || _autoPlayRoutine == null || _autoPlayStallReported) return;
            float idleSeconds = Time.realtimeSinceStartup - _autoPlayLastProgressRealtime;
            if (idleSeconds < AutoPlayStallWarningSeconds) return;

            _autoPlayStallReported = true;
            _autoPlayStallCount++;
            AutoPlayTrace("STALL_WARNING", $"자동 진행 기록이 {idleSeconds:F1}초 동안 없었습니다. 실행은 자동 중단하지 않습니다. {AutoPlaySnapshot()}");
            Toast("자동 테스트 진행 정체가 감지됐습니다. 진단 로그를 확인하세요.");
        }

        private void EndAutoPlayDiagnostics(string status)
        {
            if (!_autoPlayDiagnosticsActive && _autoPlayLogWriter == null) return;
            AutoPlayTrace("SUMMARY",
                $"status={status}; actions={_autoPlayActionCount}; actionFailures={_autoPlayFailureCount}; unityErrors={_autoPlayUnityErrorCount}; warnings={_autoPlayWarningCount}; stalls={_autoPlayStallCount}; final={AutoPlaySnapshot()}");
            _autoPlayDiagnosticsActive = false;
            Application.logMessageReceived -= CaptureAutoPlayUnityLog;
            try
            {
                _autoPlayLogWriter?.Flush();
                _autoPlayLogWriter?.Dispose();
            }
            catch { }
            _autoPlayLogWriter = null;
            if (!string.IsNullOrEmpty(_autoPlayLogPath))
            {
                Log("자동 테스트 진단 로그: " + _autoPlayLogPath);
                Debug.Log("[CaseFileOmission 자동 테스트] 진단 로그 저장 위치: " + _autoPlayLogPath);
            }
        }

        private void OnDestroy()
        {
            RestoreTrailerAudio();
            if (_trailerContractGenerationConfig != null)
            {
                Destroy(_trailerContractGenerationConfig);
                _trailerContractGenerationConfig = null;
            }
            if (_autoPlayDiagnosticsActive) EndAutoPlayDiagnostics("PlaytestGame 오브젝트 종료");
            else Application.logMessageReceived -= CaptureAutoPlayUnityLog;
        }

        /// <summary>
        /// F8 트레일러가 남긴 상태(자동 재생 코루틴·녹화 모드·고정 카메라·무음)를 지운다.
        /// 트레일러를 끝낸 뒤 새 게임·이어하기로 실제 플레이에 들어갈 때 호출한다.
        /// </summary>
        /// <summary>F8 영상의 암전 중 증거 수집을 빠르게 돌리는 게임 시간 배율.</summary>
        private const float TrailerHiddenTimeScale = 20f;
        /// <summary>F8 암전 중 증거 수집을 멈춰도 되는 최소 보유 단서 수(회의 카드로 쓸 만큼).</summary>
        private const int TrailerMinimumHandForMeeting = 3;

        /// <summary>
        /// F8 임시 세션 전용: 이 의뢰에서 방 조사·대화로 얻을 수 있는 자료를 아직 없는 것만 모두 확보하고, 조사 시간대를 끝낸다.
        /// 영상의 암전 구간을 짧게 하려는 연출이며 일반 플레이·저장 데이터에는 쓰지 않는다(F8 세션은 저장하지 않는다).
        /// </summary>
        private void TrailerGrantRemainingEvidence()
        {
            var s = Session;
            if (s?.CurrentContract == null || !_trailerRecordingMode) return;
            string contractId = s.CurrentContract.ContractId;
            foreach (var m in s.Materials.Where(m => m.ContractId == contractId
                         && (m.Acquisition == ContractContent.MaterialAcquisition.InvestigateRoom
                             || m.Acquisition == ContractContent.MaterialAcquisition.TalkToNpc)
                         && !s.Clues.Exists(m.MaterialId)).ToList())
                s.Clues.Discover(m.ToClueDefinition());
            s.RefreshReportUnlocks();
            if (s.State.CurrentPhase == GamePhase.Investigation && !s.State.IsTimeBlockEnded)
            {
                var end = s.EndInvestigationEarly();
                RecordAutoPlayAction("영상용 단서 일괄 확보 후 조사 시간대 종료", end.Success,
                    $"보유 단서={s.Clues.GetHeldByPlayerClueIds(contractId).Count}");
            }
        }

        private bool TrailerAllReportParagraphsCompleted()
        {
            var s = Session;
            if (s?.CurrentContract == null || s.Report == null) return false;
            var targets = s.GetReportTargets();
            return targets.Count > 0 && targets.All(t =>
                s.Report.GetOrAddSlot(t.Index).Status == CaseFileOmission.Reports.ReportSlotStatus.Completed);
        }

        /// <summary>보고서의 모든 문단에 근거 자료 묶음 하나 이상이 다 모였는가(보고서를 끝까지 맞출 수 있는가).</summary>
        private bool TrailerReportEvidenceReady()
        {
            var s = Session;
            if (s?.CurrentContract == null) return false;
            var held = new HashSet<string>(s.Clues.GetAllClueIds(s.CurrentContract.ContractId), StringComparer.Ordinal);
            return s.GetReportTargets().All(t =>
                t.EvidenceGroups.Count == 0 || t.EvidenceGroups.Any(group => group.All(held.Contains)));
        }

        /// <summary>
        /// F8 영상의 연출용 대기. 화면이 보일 때는 실제 시간만큼 기다리고, 암전 중 증거 수집 동안에는 한 프레임만 쉰다
        /// (아무도 보지 않는 대화 넘기기·걷기 뒤 대기가 검은 화면을 길게 늘리지 않게).
        /// </summary>
        private object TrailerHold(float seconds) =>
            _trailerCollectingEvidence ? null : new WaitForSecondsRealtime(seconds);

        private void ResetTrailerState()
        {
            VideoRecordingHooks.RequestStop();
            HideVideoCaption();
            Time.timeScale = 1f;
            if (_autoPlayRoutine != null)
            {
                StopCoroutine(_autoPlayRoutine);
                _autoPlayRoutine = null;
            }
            _autoPlaySession = false;
            _trailerRecordingMode = false;
            _trailerCollectingEvidence = false;
            _trailerCameraPoseCaptured = false;
            _camPitch = DefaultCamPitch;
            _camDistance = DefaultCamDistance;
            RestoreTrailerAudio();
            if (_autoPlayDiagnosticsActive)
                EndAutoPlayDiagnostics("실제 플레이 세션으로 전환");
        }

        private void MuteTrailerAudio()
        {
            if (_trailerAudioMuted) return;
            _trailerPreviousAudioListenerVolume = AudioListener.volume;
            AudioListener.volume = 0f;
            _trailerAudioMuted = true;
        }

        private void RestoreTrailerAudio()
        {
            _trailerEndingSilence = false;
            _trailerNarrationCovering = false;
            _trailerOfficeAudioHeld = false;
            _trailerTitleMusicOverride = -1f;
            if (!_trailerAudioMuted) return;
            AudioListener.volume = _trailerPreviousAudioListenerVolume;
            _trailerAudioMuted = false;
        }

        private void HandleTemporaryAutoPlayHotkey()
        {
            // F8을 다시 누르면 트레일러 재생을 중단한다.
            if (_autoPlayRoutine != null)
            {
                AutoPlayTrace("TRAILER_USER_STOP", AutoPlaySnapshot(), true);
                VideoRecordingHooks.RequestStop(); // StopCoroutine은 finally를 실행하지 않으므로 여기서 녹화를 멈춘다.
                HideVideoCaption();
                Time.timeScale = 1f;
                StopCoroutine(_autoPlayRoutine);
                _autoPlayRoutine = null;
                _phone?.CancelCall();
                _trailerRecordingMode = false;
                _trailerCollectingEvidence = false;
                _trailerCameraPoseCaptured = false;
                _autoPlaySession = false;
                RestoreTrailerAudio();
                // StopCoroutine은 코루틴의 finally를 실행하지 않으므로 열려 있던 보고서 창·대화창도 여기서 닫는다.
                CloseWindow();
                _field.CloseDialogue();
                Ui.Clear(_modalLayer);
                _transitionFade?.gameObject.SetActive(false);
                EndAutoPlayDiagnostics("트레일러 자동 재생 사용자 중단");
                return;
            }

            // 영상 재생을 마친 뒤 F8을 다시 누르면 녹화 모드를 끝내고 마지막 제목 화면을 지운다.
            if (_trailerRecordingMode && _autoPlayRoutine == null)
            {
                Ui.Clear(_modalLayer);
                _trailerRecordingMode = false;
                _trailerCameraPoseCaptured = false;
                _autoPlaySession = false;
                RestoreTrailerAudio();
                return;
            }

            // 실제 플레이 중인 세션은 교체하지 않는다. 기존 F8 임시 세션은 새 녹화 세션으로 바꿀 수 있다.
            if (Session != null && Current != View.Title && !_autoPlaySession)
            {
                Toast("실제 플레이 세션은 유지했습니다. 타이틀 화면에서 F8을 눌러 트레일러 녹화를 시작하세요.");
                return;
            }

            StartTrailerRecordingSession();
        }

        private void StartTrailerRecordingSession()
        {
            if (_autoPlayRoutine != null)
            {
                StopCoroutine(_autoPlayRoutine);
                _autoPlayRoutine = null;
            }
            if (_phone != null && _phone.InCall)
                _phone.CancelCall();
            if (_autoPlayDiagnosticsActive)
                EndAutoPlayDiagnostics("새 트레일러 녹화 세션 시작");

            // F8 세션도 일반 플레이와 같은 기본 의뢰 생성 확률·조건 목록을 사용한다.
            if (_trailerContractGenerationConfig != null)
                Destroy(_trailerContractGenerationConfig);
            _trailerContractGenerationConfig = ContractGenerationConfig.CreateDefault();

            _autoPlaySession = true; // 자동 저장과 수동 저장 슬롯 변경 차단
            _trailerRecordingMode = true;
            _trailerCollectingEvidence = false;
            _trailerCameraPoseCaptured = false;
            _trailerContractReportShown = false;
            _trailerLieShown = false;
            _trailerEndingSilence = false;
            _trailerNarrationCovering = false;
            _trailerOfficeAudioHeld = false;
            _trailerTitleMusicOverride = -1f;
            // 고정 시드가 아닌 일반 새 게임처럼 매번 새 의뢰를 생성한다.
            _seed = Mathf.Max(1, Environment.TickCount & int.MaxValue);
            _resultShownFor = null;
            _endingShown = null;
            _contractResultOpen = false;
            _meetingResultOpen = false;
            _debugVisible = false;
            _deskFocused = false;

            try
            {
                CloseWindow();
                _field.CloseDialogue();
                Ui.Clear(_modalLayer);
                SetTransitionFadeAlpha(0f);
                _transitionFade?.gameObject.SetActive(false);
                Session = new GameSession(new GameSessionConfig
                {
                    RandomSeed = _seed,
                    AiProvider = null,
                    ContractConfig = _trailerContractGenerationConfig
                });
                Session.StartNewGame();
                Session.CompletePrologue();
                GoDesk();

                BeginAutoPlayDiagnostics(_seed);
                AutoPlayTrace("TRAILER_SESSION_READY",
                    $"seed={_seed}; 임시 세션 생성, 사용자 저장 슬롯 미사용; {AutoPlaySnapshot()}", true);
                // 에디터에서는 Unity Recorder 녹화를 함께 시작한다(빌드에서는 아무 일도 하지 않음).
                VideoRecordingHooks.RequestStart("소개영상");
                _autoPlayRoutine = StartCoroutine(TrailerRecordingSequence());
            }
            catch (Exception ex)
            {
                _autoPlayRoutine = null;
                _trailerRecordingMode = false;
                RestoreTrailerAudio();
                AutoPlayTrace("TRAILER_START_EXCEPTION", ex + " | " + AutoPlaySnapshot(), true);
                EndAutoPlayDiagnostics("트레일러 시작 실패");
                Toast("트레일러 자동 재생 시작 실패: " + ex.Message);
            }
        }

        /// <summary>F8 게임플레이 트레일러 전체 장면을 실제 UI·모델·게임 판정으로 순서대로 재생한다.</summary>
        private System.Collections.IEnumerator TrailerRecordingSequence()
        {
            string completionStatus = "트레일러 자동 재생이 중단되거나 완료되지 않았습니다.";
            try
            {
                // 도입부: 검은 화면에 짧은 배경 문구가 나오고, 사무실이 서서히 드러난다.
                yield return ShowTrailerBlackText(
                    @"나는 경찰의 비밀 정보원이다.
형의 가족이 죽었고, 사건은 사고로 처리됐다.

하지만 내게 들어온 단서들은
그 기록이 거짓이라고 말하고 있었다.

그때 한 조직이 찾아왔다.
범죄를 감추고, 경찰을 진실에서 멀어지게 하는 일.

대가는 형의 가족 사건에 대한 단서였다.

그날부터 나는 사건이 어떻게 기록될지 결정하는 사람이 되었다.",
                    2.8f, 0f, 2.5f, false, revealBackgroundAfterText: true);

                // 조직 전화 장면: 실제 전화 UI와 수화기 연출을 보여 주고, 트레일러에서는 첫 번째 선택으로 의뢰를 수락한다.
                ShowVideoCaption("조직의 전화. 의뢰와 함께, 반드시 지켜야 할 조건이 내려진다.", 4.5f);
                yield return new WaitForSecondsRealtime(0.75f);
                StartPhoneCall(autoAdvance: true);
                float phoneDeadline = Time.realtimeSinceStartup + 120f;
                while (_phone != null && _phone.InCall && Time.realtimeSinceStartup < phoneDeadline)
                    yield return null;
                if (_phone != null && _phone.InCall)
                {
                    _phone.CancelCall();
                    AutoPlayTrace("TRAILER_PHONE_TIMEOUT", "전화 장면 제한 시간이 지나 다음 장면으로 이동합니다.", true);
                }

                // 실제 접이식 게임보드를 펼쳐 플레이어 체스말 뒤쪽 카메라로 진입한다.
                Interact(DeskObjectKind.ToScene);
                float boardDeadline = Time.realtimeSinceStartup + 35f;
                while ((Current != View.Board || _unfoldTransition) && Time.realtimeSinceStartup < boardDeadline)
                    yield return null;
                if (Current != View.Board) GoBoard();
                yield return FadeTransitionCover(false, 0.45f);
                ShowVideoCaption("사건 현장은 게임판 위의 집. 체스말이 되어 직접 걸어 다닌다.", 4f);
                yield return new WaitForSecondsRealtime(0.4f);

                // 컷 1: 플레이어가 실제 방 이동 규칙을 사용해 NPC가 있는 방까지 걸어간다.
                ShowVideoCaption("인물에게 말을 걸어 그날의 일을 묻는다. 모두가 진실을 말하지는 않는다.", 5f);
                yield return TrailerShowNpcDialogueShot();

                // 대화가 끝나면 끊지 않고 그대로 조사할 물건이 있는 방으로 걸어간다(카메라는 플레이할 때처럼 뒤를 따라간다).
                string clueObjectId;
                string clueRoomId = FindTrailerUninvestigatedObjectRoom(out clueObjectId);
                if (!string.IsNullOrEmpty(clueObjectId))
                {
                    ShowVideoCaption("단서를 찾아 집 안을 돌아다닌다.", 3.5f);
                    yield return TrailerMovePlayerToRoom(clueRoomId);
                    var objectPosition = Board.ObjectPosition(clueObjectId);
                    if (objectPosition.HasValue)
                    {
                        var playerPiece = Board.PlayerPiece(Session);
                        Vector3 away = playerPiece != null
                            ? playerPiece.position - objectPosition.Value
                            : Vector3.right;
                        away.y = 0f;
                        if (away.sqrMagnitude < 0.001f) away = Vector3.right;
                        Board.WalkPlayerTo(Session,
                            objectPosition.Value + away.normalized * 0.82f,
                            Session.PlayerRoom);
                        yield return WaitForTrailerPlayerMovement();
                        yield return new WaitForSecondsRealtime(0.45f);

                        // 물건 앞에 도착하면 그대로 실제 조사 상호작용과 새로 얻은 자료 화면으로 이어진다.
                        ShowVideoCaption("물건을 조사해 단서를 얻는다. 조사에는 시간이 든다.", 4.5f);
                        var beforeClues = new HashSet<string>(
                            Session.Clues.GetAllClueIds(Session.CurrentContract.ContractId), StringComparer.Ordinal);
                        ObjectInteraction(clueObjectId);
                        if (_field.DialogueOpen && _field.ActiveChoiceCount > 0)
                            yield return AdvanceTrailerDialogue(1.6f, 0);
                        else
                            yield return new WaitForSecondsRealtime(0.55f);

                        var newClues = Session.Clues.GetAllClueIds(Session.CurrentContract.ContractId)
                            .Where(id => !beforeClues.Contains(id)).ToList();
                        if (newClues.Count > 0)
                            yield return ShowTrailerReportForClue(newClues[newClues.Count - 1]);
                    }
                }

                // 의심도: 현장 HUD 가운데의 실제 의심도 표를 보여 준다(HUD는 현장 화면에서만 보인다).
                if (Current == View.Board)
                {
                    RefreshHud();
                    ShowVideoCaption("경찰과 인물들은 당신을 지켜본다. 의심도가 가득 차면 끝이다.", 4f);
                    yield return new WaitForSecondsRealtime(4.2f);
                }

                // 남은 증거: 사용자 지정 2026-12-04 — 화면이 가려진 순간 이 의뢰에서 조사·대화로 얻을 수 있는 자료를
                // 임시 영상 세션에 바로 모두 확보한 것으로 하고 조사 시간대를 끝낸다(검은 화면을 길게 두지 않는다).
                yield return FadeTransitionCover(true, 0.45f);
                TrailerGrantRemainingEvidence();
                yield return null;

                if (Session == null
                    || Session.State.CurrentPhase != GamePhase.Investigation
                    || !Session.State.IsTimeBlockEnded)
                {
                    AutoPlayTrace("TRAILER_MEETING_PREP_FAILED",
                        "암전 중 증거 수집을 마쳤지만 회의 준비 화면으로 전환하지 못했습니다. " + AutoPlaySnapshot(), true);
                    completionStatus = "트레일러 회의 준비 실패";
                    yield break;
                }

                // 조사·엿듣기 대화가 회의 준비 화면 위에 남지 않도록 화면 아래 대화창만 정리한다.
                if (_field.DialogueOpen) _field.CloseDialogue();

                // 시간 경과 장면: 처음 단서를 얻었던 방과 다른 방에서 다시 화면을 밝혀, 시간이 흘러 단서를 다 모았다는 느낌을 준다.
                // (임시 영상 세션에서 화면이 가려진 동안에만 플레이어 위치를 옮긴다.)
                if (!string.IsNullOrEmpty(clueRoomId) && Session.PlayerRoom == clueRoomId)
                {
                    string elsewhere = Session.Rooms.GetAdjacentRooms(clueRoomId)
                        .OrderBy(r => r == Rooms.HouseLayoutFactory.CorridorStairs ? 1 : 0)
                        .ThenBy(r => r, StringComparer.Ordinal)
                        .FirstOrDefault();
                    if (elsewhere != null) Session.Occupancy.PlaceAt(Session.PlayerId, elsewhere);
                }
                GoBoard();
                Board.SyncPieces(Session, animate: false);
                RefreshHud();
                yield return FadeTransitionCover(false, 0.5f);
                ShowVideoCaption("시간이 흐르고, 단서가 하나둘 모였다.", 3.5f);
                yield return new WaitForSecondsRealtime(3.8f);

                // 의뢰 보고서 작성: 실제 보고서 화면에서 열린 문단 하나에 핵심 문장을 한 글자씩 써서 제출한다.
                // 정답 여부는 기존 보고서 판정기가 내린다. 나머지 문단은 화면이 가려진 뒤 같은 규칙으로 채운다.
                CloseWindow();
                Ui.Clear(_modalLayer);
                OpenWindow(() => _report.OpenForTrailer());
                yield return FadeTransitionCover(false, 0.45f);
                ShowVideoCaption("알아낸 진실은 의뢰 보고서에 정리한다. 보고서에는 거짓을 쓰지 않는다.", 4.5f);
                yield return new WaitForSecondsRealtime(2.0f);
                yield return TrailerWriteReportParagraph();

                // 나머지 문단도 같은 판정기로 맞춘 뒤, 모든 문단이 완성되면 한 장으로 정리된 보고서 화면을 보여 준다.
                yield return FadeTransitionCover(true, 0.35f);
                // 앞 문단을 맞추면 다음 문단이 열리므로, 열린 문단이 더 없을 때까지 몇 번 반복한다.
                for (int pass = 0; pass < 4 && !TrailerAllReportParagraphsCompleted(); pass++)
                    AutoPlayTryWriteContractReport();
                CloseWindow();
                Ui.Clear(_modalLayer);
                OpenWindow(() => _report.OpenForTrailer());
                yield return FadeTransitionCover(false, 0.4f);
                ShowVideoCaption(TrailerAllReportParagraphsCompleted()
                    ? "모든 문단을 맞추면 보고서가 한 장으로 정리된다. 이것이 이 사건의 진실이다."
                    : "맞춘 문단만큼 사건의 진실이 정리된다.", 5f);
                yield return new WaitForSecondsRealtime(5.5f);

                yield return FadeTransitionCover(true, 0.4f);
                CloseWindow();
                GoMeeting();
                yield return null;

                // 실제 회의 준비 화면에 단서 카드를 하나씩 선택 표시한다.
                var selectedClues = _meeting.GetAutomatedHandPreviewIds();
                if (selectedClues.Count == 0)
                {
                    AutoPlayTrace("TRAILER_NO_HAND_CARDS",
                        "증거 수집 후 회의 준비 화면에 선택할 보유 자료가 없습니다. " + AutoPlaySnapshot(), true);
                    completionStatus = "트레일러 보유 단서 없음";
                    yield break;
                }

                yield return FadeTransitionCover(false, 0.45f);
                ShowVideoCaption("조사가 끝나면 회의. 진실이 담긴 단서 중 들고 갈 카드를 고른다.", 4.5f);
                foreach (var clueId in selectedClues)
                {
                    _meeting.PreviewAutomatedHandCard(clueId);
                    yield return new WaitForSecondsRealtime(0.55f);
                }
                yield return new WaitForSecondsRealtime(1.2f);

                // 선택 화면의 실제 GameSession.StartMeeting 판정으로 카드게임 화면에 진입한다.
                if (!_meeting.StartAutomatedMeeting(
                    out int selectedCount,
                    out int availableCount,
                    out string failureReason))
                {
                    AutoPlayTrace("TRAILER_MEETING_START_FAILED", failureReason ?? "회의 시작 실패", true);
                    completionStatus = "트레일러 카드게임 시작 실패";
                    yield break;
                }

                AutoPlayTrace("TRAILER_CARD_GAME_READY",
                    $"회의 준비 카드 {selectedCount}장 선택 완료 / 보유 자료 {availableCount}장. {AutoPlaySnapshot()}", true);
                ShowVideoCaption("카드게임. 경찰과 인물들 앞에 단서를 내놓아 결론을 이끈다.", 4f);
                yield return new WaitForSecondsRealtime(2.5f);

                // 카드를 뒤집어 왜곡해서 낸다(실제 회의 판정). 참가자 반응은 회의 화면 오른쪽 종이에 보인다.
                if (!_trailerLieShown)
                {
                    _trailerLieShown = true;
                    string lieCard = _meeting.PrepareTrailerLieCard();
                    if (!string.IsNullOrEmpty(lieCard))
                    {
                        ShowVideoCaption("진실이 담긴 카드를 뒤집어 왜곡한다. 의뢰인의 조건에 맞도록.", 4.5f);
                        // 고르기 → 뒤집기 → 테이블로 내기를 한 동작처럼 이어서 보여 준다.
                        yield return _meeting.AnimateTrailerSelect(lieCard);
                        yield return new WaitForSecondsRealtime(0.5f);
                        yield return _meeting.AnimateTrailerFlip(lieCard);
                        yield return new WaitForSecondsRealtime(0.9f);
                        yield return _meeting.AnimateTrailerPresent(lieCard);
                        var lieResult = _meeting.PresentTrailerLieCard(lieCard);
                        if (lieResult.Success) AfterStateChange(false);
                        yield return new WaitForSecondsRealtime(0.6f);
                        ShowVideoCaption("받아들일까, 눈치챌까. 들키면 의심도가 오른다.", 4f);
                        // 참가자 반응은 대화창 대사로 보인다. 의문 대응은 이어지는 자동 회의가 실제 규칙으로 처리한다.
                        if (lieResult.Success && _meeting.ShowCardReactionDialogue(lieCard, includeQuestion: false))
                            yield return AdvanceTrailerDialogue(2.2f);
                        else
                            yield return new WaitForSecondsRealtime(3.6f);
                    }
                }

                // 나머지 회의(의문 대응·참가자 차례·결론 제안)는 기존 회의 규칙으로 진행한다. 결과를 강제로 정하지 않는다.
                yield return TemporaryAutoPlayMeeting(true, forceConclusion: true);

                if (Session == null || Session.IsGameOver)
                {
                    completionStatus = "트레일러 회의 중 게임 오버";
                    yield break;
                }

                if (Session.CurrentContract == null && Session.LastContract != null)
                {
                    // 결과 종이 아래에 회의 화면이 남지 않게 암전 속에서 창을 정리하고 결과 종이만 다시 그린다.
                    yield return FadeTransitionCover(true, 0.4f);
                    _contractResultOpen = false;
                    CloseWindow();
                    ShowResult();
                    // 검은 화면에서 1.5초 쉬며 카드게임 음악이 잦아들게 한 뒤, 사무실 소리와 함께 화면을 밝힌다.
                    yield return new WaitForSecondsRealtime(1.5f);
                    _trailerOfficeAudioHeld = false;
                    yield return FadeTransitionCover(false, 0.45f);
                    ShowVideoCaption("경찰의 공식 결론이 기록된다. 실제 진실과는 별개로.", 5f);
                    yield return new WaitForSecondsRealtime(6.5f);
                    CloseContractResult();
                }
                else
                {
                    // 이번 회의에서 결론이 나지 않으면 다음 조사로 이어진다. 그 화면을 잠시 보여 주고 마무리한다.
                    ShowVideoCaption("결론이 나지 않으면 조사는 계속된다.", 3.5f);
                    yield return new WaitForSecondsRealtime(3.8f);
                }

                // 사건보드: 메인 사건 단서 사이에 붉은 실을 잇는다(사건보드 상태의 실제 연결 기능).
                yield return TrailerCaseBoardShot();

                // 마무리(영상 전용): 최종 보고서 화면에서 글이 써지기 직전 화면이 흔들리다 꺼지고, 조직의 말 뒤에 타이틀 배경으로 끝난다.
                yield return TrailerTypewriterEnding();
                completionStatus = "F8 소개 영상 완료";
            }
            // 반복자 코루틴에는 yield return이 있으므로 try/catch를 둘 수 없다.
            // 예외는 Unity Console에 기록되며 CaptureAutoPlayUnityLog가 자동 재생 진단 로그에도 남긴다.
            finally
            {
                // 영상이 끝나거나 실패하면 녹화도 멈춘다.
                VideoRecordingHooks.RequestStop();
                HideVideoCaption();
                Time.timeScale = 1f;
                _autoPlayRoutine = null;
                _trailerCollectingEvidence = false;
                _trailerOfficeAudioHeld = false;
                // 정상 완료 뒤에는 F8을 다시 누를 때까지 마지막 화면(제목)을 유지한다.
                // 실패·예외로 끝난 경우에는 녹화 모드와 오디오를 원래 상태로 복구한다.
                if (completionStatus != "F8 소개 영상 완료")
                {
                    _trailerRecordingMode = false;
                    _trailerCameraPoseCaptured = false;
                    RestoreTrailerAudio();
                }
                if (_autoPlayDiagnosticsActive)
                    EndAutoPlayDiagnostics(completionStatus);
            }
        }

        /// <summary>
        /// 보고서 문단 작성 장면: 열린(해금된) 미완성 문단의 실제 입력칸에 핵심 문장을 타자 치듯 써 넣고 「제출」 도장을 누른다.
        /// 판정은 GameSession.SubmitReportAnswer(기존 판정기)가 하고, 결과(✓ 완성)는 보고서 화면이 다시 그려 보여 준다.
        /// </summary>
        private System.Collections.IEnumerator TrailerWriteReportParagraph()
        {
            var s = Session;
            if (s?.CurrentContract == null || s.Report == null || _report == null || !_report.IsOpen) yield break;
            s.RefreshReportUnlocks();
            var target = s.GetReportTargets().FirstOrDefault(t =>
            {
                var slot = s.Report.GetOrAddSlot(t.Index);
                return slot.Unlocked && slot.Status != CaseFileOmission.Reports.ReportSlotStatus.Completed
                       && AutoPlayReportAnswer(t) != null;
            });
            if (target == null || !_report.TryGetParagraphInput(target.Index, out var input, out var submit))
            {
                AutoPlayTrace("TRAILER_REPORT_NO_PARAGRAPH", "보고서에 쓸 수 있는 열린 문단이 없어 작성 장면을 건너뜁니다.", true);
                yield return new WaitForSecondsRealtime(2.5f);
                yield break;
            }

            string answer = AutoPlayReportAnswer(target);
            ShowVideoCaption("질문에 맞는 핵심을 직접 써서 제출한다.", 4f);
            input.text = "";
            for (int i = 1; i <= answer.Length; i++)
            {
                input.text = answer.Substring(0, i);
                yield return new WaitForSecondsRealtime(0.09f);
            }
            yield return new WaitForSecondsRealtime(0.8f);
            submit?.Invoke();
            bool completed = s.Report.GetOrAddSlot(target.Index).Status == CaseFileOmission.Reports.ReportSlotStatus.Completed;
            if (completed) ShowVideoCaption("내용과 근거가 맞으면 문단이 완성된다.", 3.5f);
            yield return new WaitForSecondsRealtime(3.5f);
        }

        /// <summary>
        /// 사건보드 장면: 책상에서 실제 사건보드를 열고, 보드에 꽂힌 메인 사건 단서 두 장 사이에 붉은 실을 잇는다.
        /// 연결은 사건보드 상태의 실제 Connect를 쓰며, 이을 단서가 두 장 미만이면 보드만 보여 준다.
        /// </summary>
        private System.Collections.IEnumerator TrailerCaseBoardShot()
        {
            if (Session == null) yield break;
            if (Current != View.Desk)
            {
                yield return FadeTransitionCover(true, 0.4f);
                GoDesk();
                yield return FadeTransitionCover(false, 0.4f);
            }

            ShowVideoCaption("그리고 사건보드 위에서, 형의 가족에게 일어난 일을 쫓는다.", 5.5f);
            Interact(DeskObjectKind.CaseBoard);
            float deadline = Time.realtimeSinceStartup + 8f;
            while ((_caseBoard == null || !_caseBoard.IsOpen) && Time.realtimeSinceStartup < deadline)
                yield return null;
            if (_caseBoard == null || !_caseBoard.IsOpen)
            {
                AutoPlayTrace("TRAILER_CASEBOARD_NOT_OPENED", AutoPlaySnapshot(), true);
                yield break;
            }
            yield return new WaitForSecondsRealtime(2.0f);

            var board = Session.GetCaseBoard();
            var pins = board.Items.Where(i => i.OnBoard && !i.BoardDecorationOnly).Select(i => i.ItemId).ToList();
            (string a, string b) pair = default;
            for (int i = 0; i < pins.Count && pair.a == null; i++)
                for (int j = i + 1; j < pins.Count; j++)
                    if (!board.Links.Any(l => l.Connects(pins[i], pins[j]))) { pair = (pins[i], pins[j]); break; }

            if (pair.a != null && board.Connect(pair.a, pair.b))
            {
                PlaySound(BoardClueMoveSound);
                _caseBoard.RefreshForTrailer();
                yield return new WaitForSecondsRealtime(3.5f);
            }
            else
            {
                AutoPlayTrace("TRAILER_CASEBOARD_NO_PAIR", $"보드 단서 {pins.Count}장 — 붉은 실을 이을 두 장이 없어 보드만 보여 줍니다.", true);
                yield return new WaitForSecondsRealtime(2.5f);
            }
        }

        /// <summary>실제 MovePlayer 규칙과 체스말 이동 애니메이션으로 목표 방까지 이동한다.</summary>
        private System.Collections.IEnumerator TrailerMovePlayerToRoom(string targetRoom)
        {
            var session = Session;
            if (session == null || string.IsNullOrEmpty(targetRoom) || session.PlayerRoom == targetRoom)
                yield break;

            var path = session.Rooms.FindPath(session.PlayerRoom, targetRoom);
            if (path == null) yield break;

            foreach (var roomId in path)
            {
                if (Session != session || session.State.CurrentPhase != GamePhase.Investigation
                    || session.State.IsTimeBlockEnded || roomId == session.PlayerRoom)
                    break;

                var move = session.MovePlayer(roomId);
                if (!move.Success)
                {
                    AutoPlayTrace("TRAILER_MOVE_FAILED",
                        $"목표 방={roomId}; {PlaytestTexts.Failure(move.Failure)}", true);
                    break;
                }

                AfterStateChange(true);
                yield return WaitForTrailerPlayerMovement();
            }
        }

        /// <summary>실제 NPC 위치까지 걸어가 TalkTo 대화 UI를 보여 준다.</summary>
        private System.Collections.IEnumerator TrailerShowNpcDialogueShot()
        {
            var session = Session;
            if (session?.CurrentContract == null || Current != View.Board)
                yield break;

            var npcs = session.Npcs.GetByContract(session.CurrentContract.ContractId)
                .Where(n => n.IsAlive && session.Occupancy.HasPosition(n.NpcId))
                .ToList();
            var targetNpc = npcs.FirstOrDefault(n => session.Occupancy.GetRoom(n.NpcId) != session.PlayerRoom)
                ?? npcs.FirstOrDefault();
            if (targetNpc == null) yield break;

            string roomId = session.Occupancy.GetRoom(targetNpc.NpcId);
            yield return TrailerMovePlayerToRoom(roomId);
            if (Session != session || session.State.CurrentPhase != GamePhase.Investigation
                || session.State.IsTimeBlockEnded)
                yield break;

            var npcPosition = Board.PiecePosition(targetNpc.NpcId);
            var player = Board.PlayerPiece(session);
            if (!npcPosition.HasValue) yield break;

            Vector3 away = player != null ? player.position - npcPosition.Value : Vector3.right;
            away.y = 0f;
            if (away.sqrMagnitude < 0.001f) away = Vector3.right;
            Board.WalkPlayerTo(session, npcPosition.Value + away.normalized * 1.05f, roomId);
            yield return WaitForTrailerPlayerMovement();
            yield return TrailerHold(0.55f);

            // 다가간 그대로 실제 NPC 대화로 이어진다(암전으로 끊지 않는다).
            // NPC가 다른 사람과 대화 중일 때는 실제 선택지 중 「말을 건다」를 선택한다.
            int exchangeCount = session.CurrentOverhearableExchanges().Count;
            NpcInteraction(targetNpc.NpcId);
            if (exchangeCount > 0 && _field.DialogueOpen && _field.ActiveChoiceCount > 0)
            {
                int talkChoice = session.State.RemainingTimeSlots >= GameSession.OverhearCost ? 1 : 0;
                yield return AdvanceTrailerDialogue(1.6f, talkChoice);
            }

            if (_field.DialogueOpen)
                yield return AdvanceTrailerDialogue(2.4f);
        }

        /// <summary>아직 조사하지 않은 실제 현장 오브젝트의 ID와 방을 찾는다.</summary>
        private string FindTrailerUninvestigatedObjectRoom(out string objectId)
        {
            objectId = null;
            if (Session?.CurrentContract == null || Board == null) return null;

            var material = Session.Materials
                .Where(m => m.Acquisition == ContractContent.MaterialAcquisition.InvestigateRoom
                    && !string.IsNullOrEmpty(m.ObjectId)
                    && !Session.InvestigatedObjectIds.Contains(m.ObjectId)
                    && Board.ObjectPosition(m.ObjectId).HasValue)
                .OrderBy(m => m.RoomId == Session.PlayerRoom ? 1 : 0)
                .ThenBy(m => m.RoomId, StringComparer.Ordinal)
                .ThenBy(m => m.ObjectId, StringComparer.Ordinal)
                .FirstOrDefault();

            if (material == null) return null;
            objectId = material.ObjectId;
            return material.RoomId;
        }

        private const string TrailerEndingLine =
            "아직 단서를 다 모으지 못하지 않았나?\n\n그렇게 성급하게 굴지 않아도,\n우리의 의뢰를 성공하다 보면 끝에 닿을 수 있을 거야.";

        /// <summary>
        /// F8 영상 전용 마무리(사용자 지정 2026-12-04): 사건보드를 닫고 타자기를 눌러 최종 보고서 화면(빈 종이)으로 간 뒤,
        /// 글이 써지기 직전 화면이 흔들리다 검게 꺼지고, 검은 화면에 조직의 말이 뜬 뒤 타이틀 배경 이미지로 끝난다.
        /// 실제 게임의 타자기 잠금 규칙·최종 보고서 상태는 건드리지 않는다.
        /// </summary>
        private System.Collections.IEnumerator TrailerTypewriterEnding()
        {
            HideVideoCaption();
            SetTransitionFadeAlpha(0f);
            if (_transitionFade != null) _transitionFade.gameObject.SetActive(false);

            // 사건보드 확대 화면에서 책상 구도로 돌아온다(Esc와 같은 경로).
            if (_caseBoard != null && _caseBoard.IsOpen && Desk != null)
            {
                _caseBoard.CloseVisuals();
                Desk.RestoreMainCameraAfterCaseBoard(MainCamera);
                Desk.SetCaseBoardFocusOcclusion(false);
                _deskFocused = false;
                if (Desk.CameraPose != null)
                    yield return MoveCameraTo(Desk.CameraPose.position, Desk.CameraPose.rotation, Desk.CameraFov ?? _defaultFov, null);
            }
            yield return new WaitForSecondsRealtime(0.7f);

            // 타자기를 누르고 타자기 구도로 다가간다.
            if (Desk != null && Desk.Typewriter != null)
            {
                Vector3 clickPoint = Desk.Typewriter.position;
                var renderers = Desk.Typewriter.GetComponentsInChildren<Renderer>();
                if (renderers.Length > 0)
                {
                    var bounds = renderers[0].bounds;
                    foreach (var r in renderers) bounds.Encapsulate(r.bounds);
                    clickPoint = bounds.center + Vector3.up * bounds.extents.y;
                }
                yield return ShowTrailerClick(clickPoint);
            }
            if (Desk != null && Desk.TryGetFocus(DeskObjectKind.Typewriter, out var focusPos, out var focusRot, out var focusFov))
            {
                _deskFocused = true;
                yield return MoveCameraTo(focusPos, focusRot, focusFov, null);
            }
            // 최종 보고서 화면: 타자기에 빈 종이가 끼워지고, 글이 써지기 직전에 멈춘다.
            _finalReport.OpenBlankForTrailer();
            yield return new WaitForSecondsRealtime(1.1f);

            Ui.Clear(_modalLayer);
            var root = Ui.Stretch(Ui.Rect(_modalLayer, "TrailerEnding"));
            var black = root.gameObject.AddComponent<Image>();
            black.color = new Color(0f, 0f, 0f, 0f);
            black.raycastTarget = false;
            var rng = new System.Random();

            // 화면이 점점 세게 흔들리다가 검게 꺼진다.
            var cam = MainCamera.transform;
            Vector3 camBase = cam.position;
            Quaternion camBaseRot = cam.rotation;
            const float shakeDuration = 1.4f, blackoutFrom = 0.9f;
            for (float t = 0f; t < shakeDuration; t += Time.unscaledDeltaTime)
            {
                float k = t / shakeDuration;
                float amplitude = Mathf.Lerp(0.004f, 0.03f, k * k);
                cam.position = camBase + cam.right * (float)(rng.NextDouble() * 2 - 1) * amplitude
                                       + cam.up * (float)(rng.NextDouble() * 2 - 1) * amplitude;
                cam.rotation = camBaseRot * Quaternion.Euler((float)(rng.NextDouble() * 2 - 1) * amplitude * 20f,
                                                             (float)(rng.NextDouble() * 2 - 1) * amplitude * 20f, 0f);
                if (t > blackoutFrom)
                    black.color = new Color(0f, 0f, 0f, Mathf.Clamp01((t - blackoutFrom) / (shakeDuration - blackoutFrom)));
                yield return null;
            }
            cam.position = camBase;
            cam.rotation = camBaseRot;
            black.color = Color.black;
            // 화면이 꺼지면 효과음·배경음·벨소리도 함께 끊고, 뒤에 남은 최종 보고서 종이를 치운다.
            StopSoundEffects();
            StopTypewriterKeySound();
            _trailerEndingSilence = true;
            CloseWindow();
            yield return new WaitForSecondsRealtime(0.9f);

            // 4) 검은 화면에 조직의 말(사용자 지정 2026-12-04): 컴퓨터 화면과 같은 도트 글꼴로, 전화 너머 목소리처럼
            //    수화기 라인음·상대방 음성 효과와 함께 한 글자씩 뜬다. 가끔 글자가 흔들려 통신이 끊기는 느낌을 준다.
            var normalFont = Ui.Font;
            if (Ui.ComputerFont != null) Ui.Font = Ui.ComputerFont;
            TMPro.TMP_Text line;
            try { line = Ui.Label(root, TrailerEndingLine, 34, new Color(0.92f, 0.90f, 0.86f), TextAnchor.MiddleCenter); }
            finally { Ui.Font = normalFont; }
            Ui.Anchor(line.rectTransform, 0.10f, 0.20f, 0.90f, 0.80f);
            line.lineSpacing = 18f;
            line.textWrappingMode = TMPro.TextWrappingModes.Normal;
            line.raycastTarget = false;
            line.maxVisibleCharacters = 0;
            yield return null;

            StartPhoneLineAmbience();
            PlayPhoneCallerVoice();
            Vector2 lineMin = line.rectTransform.offsetMin, lineMax = line.rectTransform.offsetMax;
            for (int shown = 1; shown <= TrailerEndingLine.Length; shown++)
            {
                line.maxVisibleCharacters = shown;
                char c = TrailerEndingLine[shown - 1];
                float delay = c == '\n' ? 0.35f : c == ',' || c == '?' || c == '.' ? 0.22f : 0.07f;
                // 글자가 뜰 때마다 음성 효과가 커졌다가 잦아든다(통화 화면의 음파와 같은 방식).
                float voiceLevel = char.IsWhiteSpace(c) || char.IsPunctuation(c) ? 0.1f : 1f;
                for (float t = 0f; t < delay; t += Time.unscaledDeltaTime)
                {
                    SetPhoneCallerVoiceLevel(voiceLevel);
                    voiceLevel *= 0.92f;
                    bool glitch = rng.NextDouble() < 0.04;
                    var jitter = glitch ? new Vector2((float)(rng.NextDouble() * 10 - 5), (float)(rng.NextDouble() * 4 - 2)) : Vector2.zero;
                    line.rectTransform.offsetMin = lineMin + jitter;
                    line.rectTransform.offsetMax = lineMax + jitter;
                    yield return null;
                }
            }
            line.rectTransform.offsetMin = lineMin;
            line.rectTransform.offsetMax = lineMax;
            StopPhoneCallerVoice();
            yield return new WaitForSecondsRealtime(3.2f);
            StopPhoneLineAmbience();

            var lineGroup = line.gameObject.AddComponent<CanvasGroup>();
            for (float t = 0f; t < 0.9f; t += Time.unscaledDeltaTime)
            {
                lineGroup.alpha = 1f - Mathf.SmoothStep(0f, 1f, t / 0.9f);
                yield return null;
            }
            lineGroup.alpha = 0f;
            yield return new WaitForSecondsRealtime(0.5f);

            // 5) 타이틀 배경 이미지가 서서히 떠오르며 끝난다(F8을 다시 누를 때까지 유지).
            var art = Art;
            if (art != null && art.TitleBackground != null)
            {
                var bg = Ui.Stretch(Ui.Rect(root, "TitleBackground")).gameObject.AddComponent<RawImage>();
                bg.texture = art.TitleBackground;
                bg.raycastTarget = false;
                var fit = bg.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                fit.aspectRatio = (float)art.TitleBackground.width / art.TitleBackground.height;
                bg.color = new Color(1f, 1f, 1f, 0f);
                for (float t = 0f; t < 1.8f; t += Time.unscaledDeltaTime)
                {
                    bg.color = new Color(1f, 1f, 1f, Mathf.SmoothStep(0f, 1f, t / 1.8f));
                    yield return null;
                }
                bg.color = Color.white;
            }
            // 타이틀 화면이 다 보인 뒤 3초까지는 타이틀 음악을 그대로 두고, 3~4초에 줄여 0으로 만든 뒤 곧바로 녹화를 끝낸다
            // (사용자 지정 2026-12-07: 소리 없는 구간이 길지 않게. 타이틀 화면은 떠오르는 시간까지 6초 남짓 보인다).
            yield return new WaitForSecondsRealtime(3f);
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime)
            {
                _trailerTitleMusicOverride = 1f - Mathf.Clamp01(t);
                yield return null;
            }
            _trailerTitleMusicOverride = 0f;
            yield return new WaitForSecondsRealtime(0.3f);
        }

        /// <summary>검은 화면에 타자기 글자 연출을 띄운다. 도입부에서는 글자와 배경을 분리해 순차적으로 페이드한다.</summary>
        private System.Collections.IEnumerator ShowTrailerBlackText(
            string text,
            float holdAfter,
            float fadeIn,
            float fadeOut,
            bool keepOnScreen,
            bool revealBackgroundAfterText = false)
        {
            Ui.Clear(_modalLayer);
            if (revealBackgroundAfterText) _trailerNarrationCovering = true;
            var root = Ui.Stretch(Ui.Rect(_modalLayer, "TrailerBlackCard"));
            var background = root.gameObject.AddComponent<Image>();
            background.color = Color.black;
            background.raycastTarget = false;
            var group = root.gameObject.AddComponent<CanvasGroup>();
            group.alpha = fadeIn > 0f ? 0f : 1f;

            // 도입부는 긴 회고문이므로 화면 전체 높이를 사용해 작은 글자로도 잘리지 않게 한다.
            bool longOpening = revealBackgroundAfterText;
            var title = Ui.Label(root, text, longOpening ? 30 : 42, Color.white, TextAnchor.MiddleCenter);
            Ui.Anchor(title.rectTransform,
                longOpening ? 0.045f : 0.10f,
                longOpening ? 0.035f : 0.16f,
                longOpening ? 0.955f : 0.90f,
                longOpening ? 0.965f : 0.84f);
            title.enableAutoSizing = true;
            title.fontSizeMin = longOpening ? 20f : 36f;
            title.fontSizeMax = longOpening ? 30f : 42f;
            title.fontStyle = TMPro.FontStyles.Bold;
            title.lineSpacing = longOpening ? 24f : 14f; // 사용자 지정 2026-12-04: 도입 회고문 줄 간격을 넓힘(2 → 24)
            title.textWrappingMode = TMPro.TextWrappingModes.Normal;
            title.raycastTarget = false;

            var titleGroup = title.gameObject.AddComponent<CanvasGroup>();
            titleGroup.alpha = 1f;

            // 검은 화면 자막은 Ui.Label에서 지정한 순백색을 타자기 효과가 덮어쓰지 않는다.
            yield return null;
            if (fadeIn > 0f)
            {
                for (float elapsed = 0f; elapsed < fadeIn; elapsed += Time.unscaledDeltaTime)
                {
                    group.alpha = Mathf.SmoothStep(0f, 1f, elapsed / fadeIn);
                    yield return null;
                }
                group.alpha = 1f;
            }

            if (revealBackgroundAfterText)
            {
// 도입 회고문은 빈 줄(엔터 두 번)마다 한 단락씩 출력한다.
                // 한 단락이 끝나면 잠깐 읽을 시간을 주고, 이전 문장을 지운 다음 다음 단락을 타자기로 쓴다.
                string[] paragraphs = text
                    .Replace("\r\n", "\n")
                    .Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(part => part.Trim())
                    .Where(part => !string.IsNullOrEmpty(part))
                    .ToArray();

                TypewriterText typewriter = null;
                float typingDeadline = Time.realtimeSinceStartup + 120f;
                for (int i = 0; i < paragraphs.Length; i++)
                {
                    if (typewriter != null)
                    {
                        Destroy(typewriter);
                        yield return null;
                    }

                    title.text = paragraphs[i];
                    title.maxVisibleCharacters = 0;
                    titleGroup.alpha = 1f;

                    typewriter = title.gameObject.AddComponent<TypewriterText>();
                    typewriter.Target = title;
                    typewriter.PreserveTargetColor = true;
                    typewriter.FullText = paragraphs[i];
                    typewriter.StartLength = 0;
                    // 나레이션 단락이 찍히는 동안 타자기 소리를 반복하고, 단락 사이 쉬는 동안은 멈춘다.
                    typewriter.TypingLoopSound = TypewriterPrintingSound;
                    ApplyTypewriterBreakSounds(typewriter);
                    // 나레이션은 줄을 내릴 때도, 문단이 바뀔 때도 소리를 내지 않는다(사용자 지정 2026-12-07). 타이핑 소리만 난다.
                    typewriter.MuteLineBreaks = true;
                    typewriter.ParagraphBreakSound = null;

                    // 새 TypewriterText의 Start가 실행된 뒤, 실제 타자 출력이 끝날 때까지 기다린다.
                    yield return null;
                    while (typewriter != null
                        && (typewriter.IsTyping || title.maxVisibleCharacters < paragraphs[i].Length)
                        && Time.realtimeSinceStartup < typingDeadline)
                        yield return null;

                    // 짧은 문장은 짧게, 긴 문장은 조금 더 오래 보여 준다.
                    float paragraphHold = Mathf.Clamp(paragraphs[i].Length * 0.04f, 0.8f, 2.0f);
                    yield return TrailerHold(paragraphHold);

                    if (i < paragraphs.Length - 1)
                    {
                        const float clearDuration = 0.28f;
                        for (float elapsed = 0f; elapsed < clearDuration; elapsed += Time.unscaledDeltaTime)
                        {
                            titleGroup.alpha = 1f - Mathf.SmoothStep(0f, 1f, elapsed / clearDuration);
                            yield return null;
                        }
                        titleGroup.alpha = 0f;
                    }
                }

                // 마지막 단락도 완전히 읽을 수 있도록 기존 도입부 유지 시간을 추가한다.
                yield return TrailerHold(Mathf.Max(0f, holdAfter));

                // 마지막 글자도 사라진 뒤 검은 덮개만 서서히 투명해져 사무실을 드러낸다.
                const float textFadeDuration = 0.75f;
                for (float elapsed = 0f; elapsed < textFadeDuration; elapsed += Time.unscaledDeltaTime)
                {
                    titleGroup.alpha = 1f - Mathf.SmoothStep(0f, 1f, elapsed / textFadeDuration);
                    yield return null;
                }
                titleGroup.alpha = 0f;

                // 검은 덮개가 걷히며 사무실이 보이기 시작하는 순간부터 전화벨이 울린다.
                _trailerNarrationCovering = false;
                if (fadeOut > 0f)
                {
                    for (float elapsed = 0f; elapsed < fadeOut; elapsed += Time.unscaledDeltaTime)
                    {
                        group.alpha = 1f - Mathf.SmoothStep(0f, 1f, elapsed / fadeOut);
                        yield return null;
                    }
                }
                group.alpha = 0f;
            }
            else
            {
                // 엔딩 검정 화면 등 짧은 문구는 기존처럼 한 번에 타자 출력한다.
                var typewriter = title.gameObject.AddComponent<TypewriterText>();
                typewriter.Target = title;
                typewriter.PreserveTargetColor = true;
                typewriter.FullText = text;
                typewriter.StartLength = 0;
                typewriter.TypingLoopSound = TypewriterPrintingSound;
                ApplyTypewriterBreakSounds(typewriter);

                yield return null;
                float typingDeadline = Time.realtimeSinceStartup + 75f;
                while (typewriter != null && typewriter.IsTyping
                    && Time.realtimeSinceStartup < typingDeadline)
                    yield return null;
                yield return TrailerHold(Mathf.Max(0f, holdAfter));

                if (fadeOut > 0f)
                {
                    for (float elapsed = 0f; elapsed < fadeOut; elapsed += Time.unscaledDeltaTime)
                    {
                        group.alpha = 1f - Mathf.SmoothStep(0f, 1f, elapsed / fadeOut);
                        yield return null;
                    }
                    group.alpha = 0f;
                }
            }

            if (!keepOnScreen)
                UnityEngine.Object.Destroy(root.gameObject);
        }

        /// <summary>메인 사건 보드·최종 보고서 촬영에 필요한 자료만 F8 임시 세션에 준비한다.</summary>
        private void PrepareTrailerMainCase()
        {
            if (Session == null || Session.MainCase == null) return;

            foreach (var field in typeof(MainCaseClueNames).GetFields()
                .Where(f => f.IsLiteral && f.FieldType == typeof(string)))
            {
                Session.MainCase.AcquireClue((string)field.GetRawConstantValue());
            }

            while (Session.MainCase.TryAdvanceStage()) { }
            if (Session.MainCase.CurrentStage != MainCaseTruthStage.DesignerTruth)
                Session.MainCase.RestoreStage(MainCaseTruthStage.DesignerTruth);

            Session.PostReport.RestoreStages(PhoneCallStage.NotReached, RebelRecruitmentStage.NotOffered);
            AutoPlayTrace("TRAILER_MAIN_CASE_PREPARED",
                $"메인 사건 단서 {Session.MainCase.AcquiredClueNames.Count}개를 F8 임시 세션에 준비했습니다.", true);
        }

        private void StartTemporaryAutoPlaySession()
        {
            _autoPlaySession = true;
            _seed = Mathf.Max(1, DefaultSeed);
            BeginAutoPlayDiagnostics(_seed);
            _resultShownFor = null;
            _endingShown = null;

            try
            {
                // StartNewSession()은 자동 저장을 수행하므로 호출하지 않는다. 임시 세션은 사용자 저장 데이터를 건드리지 않는다.
                Session = new GameSession(new GameSessionConfig { RandomSeed = _seed, AiProvider = null });
                Session.StartNewGame();
                Session.CompletePrologue();
                Session.OfferContract();
                if (Session.PendingOffer == null)
                    throw new InvalidOperationException("테스트 의뢰를 생성하지 못했습니다.");

                var accepted = Session.AcceptContract();
                if (!accepted.Success)
                    throw new InvalidOperationException(PlaytestTexts.Failure(accepted.Failure));

                RecordAutoPlayAction("테스트 의뢰 수락", true, $"seed={_seed}; contract={Session.CurrentContract?.ContractId ?? "-"}");
                AutoPlayTrace("SESSION_READY", AutoPlaySnapshot(), true);
                Log($"임시 자동 플레이 시작(시드 {_seed}). 사용자 저장 슬롯은 사용하지 않습니다.");
                GoBoard();
                _autoPlayRoutine = StartCoroutine(TemporaryAutoPlayInvestigation());
            }
            catch (Exception ex)
            {
                AutoPlayTrace("START_EXCEPTION", ex + " | " + AutoPlaySnapshot(), true);
                _autoPlayRoutine = null;
                _autoPlaySession = false;
                EndAutoPlayDiagnostics("테스트 시작 실패");
                Toast("임시 자동 플레이 시작 실패: " + ex.Message);
            }
        }

        private bool HasUntalkedNpcInRoom(string roomId, HashSet<string> talkedNpcIds)
        {
            if (Session?.CurrentContract == null || roomId == null) return false;
            return Session.Npcs.GetByContract(Session.CurrentContract.ContractId).Any(n =>
                n.IsAlive && !talkedNpcIds.Contains(n.NpcId)
                && Session.Occupancy.HasPosition(n.NpcId)
                && Session.Occupancy.GetRoom(n.NpcId) == roomId);
        }

        public void CloseDialogueForAutoPlay()
        {
            _field?.CloseDialogue();
            foreach (var go in _hiddenDuringDialogue)
                if (go != null) go.SetActive(true);
        }

        private bool AutoPlayHasSupportingEvidence(string clueId)
        {
            if (Session?.CurrentContract == null || string.IsNullOrEmpty(clueId)) return false;
            var material = PlaytestTexts.FindMaterial(Session, clueId);
            if (material == null) return false;

            return Session.Clues.GetAllClueIds(Session.CurrentContract.ContractId).Any(otherId =>
            {
                if (otherId == clueId) return false;
                var other = PlaytestTexts.FindMaterial(Session, otherId);
                return other != null && !other.IsFalseOrFabricated
                    && other.AboutMinute == material.AboutMinute
                    && other.AboutRoomId == material.AboutRoomId;
            });
        }

        /// <summary>플레이어 말의 걷기 경로가 끝날 때까지 기다리며 메인 카메라가 벽을 피해서 따라오게 한다.</summary>
        private System.Collections.IEnumerator WaitForTrailerPlayerMovement(float timeoutSeconds = 18f)
        {
            var piece = Board != null ? Board.PlayerPiece(Session)?.GetComponent<PieceView>() : null;
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (piece != null && piece.IsMoving && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            if (piece != null && piece.IsMoving)
            {
                AutoPlayTrace("TRAILER_PLAYER_MOVE_TIMEOUT",
                    $"플레이어 걷기 경로 대기 시간이 지났습니다. position={piece.transform.position}; {AutoPlaySnapshot()}", true);
            }

            float settleUntil = Time.realtimeSinceStartup + (_trailerCollectingEvidence ? 0f : 0.22f);
            while (Time.realtimeSinceStartup < settleUntil)
            {
                yield return null;
            }
        }

        /// <summary>시간 경과 후 NPC·경찰 말의 실제 이동 애니메이션이 끝날 때까지 기다린다.</summary>
        private System.Collections.IEnumerator WaitForTrailerBoardMovement(float timeoutSeconds = 8f)
        {
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (Board != null && Board.IsAnyPieceMoving && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            if (Board != null && Board.IsAnyPieceMoving)
                AutoPlayTrace("TRAILER_WORLD_MOVEMENT_TIMEOUT", "NPC·경찰 이동 애니메이션 대기 시간 초과. " + AutoPlaySnapshot(), true);

            yield return TrailerHold(0.2f);
        }

        /// <summary>월드 상호작용 지점에 화면 클릭 표시를 짧게 띄워 실제 클릭 타이밍이 보이게 한다.</summary>
        private System.Collections.IEnumerator ShowTrailerClick(Vector3 worldPosition)
        {
            if (MainCamera == null || _worldLayer == null) yield break;

            var marker = Ui.Rect(_worldLayer, "TrailerClick");
            marker.anchorMin = marker.anchorMax = Vector2.zero;
            marker.pivot = new Vector2(0.5f, 0.5f);
            marker.sizeDelta = new Vector2(104f, 42f);

            var background = marker.gameObject.AddComponent<Image>();
            background.color = new Color(0.04f, 0.035f, 0.03f, 0.88f);
            background.raycastTarget = false;
            var label = Ui.Label(marker, "◉  CLICK", 18, Color.white, TextAnchor.MiddleCenter);
            Ui.Stretch(label.rectTransform, 3, 1, 3, 1);
            label.raycastTarget = false;
            var group = marker.gameObject.AddComponent<CanvasGroup>();

            const float duration = 0.58f;
            for (float elapsed = 0f; elapsed < duration; elapsed += Time.unscaledDeltaTime)
            {
                Vector3 screen = MainCamera.WorldToScreenPoint(worldPosition);
                if (screen.z <= 0f)
                {
                    marker.gameObject.SetActive(false);
                    break;
                }

                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _worldLayer, new Vector2(screen.x, screen.y), null, out var localPoint))
                {
                    marker.anchoredPosition = localPoint + new Vector2(0f, 42f);
                    marker.gameObject.SetActive(true);
                }

                float t = Mathf.Clamp01(elapsed / duration);
                group.alpha = 1f - t;
                marker.localScale = Vector3.one * Mathf.Lerp(0.82f, 1.12f, t);
                yield return null;
            }

            if (marker != null)
                Destroy(marker.gameObject);
        }

        /// <summary>실제 NPC·경찰 대화창의 문장을 차례로 넘기고 지정 선택지를 자동 클릭한다.</summary>
        private System.Collections.IEnumerator AdvanceTrailerDialogue(float pageHoldSeconds = 1.2f, int choiceIndex = -1)
        {
            int guard = 0;
            while (_field != null && _field.DialogueOpen && guard++ < 24)
            {
                yield return TrailerHold(pageHoldSeconds);
                if (!_field.DialogueOpen) yield break;

                if (_field.ActiveChoiceCount > 0)
                {
                    int selected = choiceIndex < 0
                        ? _field.ActiveChoiceCount - 1
                        : Mathf.Clamp(choiceIndex, 0, _field.ActiveChoiceCount - 1);
                    // 마우스를 위에서부터 내려 고르는 것처럼 선택지 강조를 한 줄씩 옮긴 뒤, 고른 줄에서 잠깐 머물고 누른다.
                    if (!_trailerCollectingEvidence)
                    {
                        for (int line = 0; line < selected && _field.DialogueOpen; line++)
                        {
                            _field.HighlightChoiceAt(line);
                            yield return TrailerHold(0.22f);
                        }
                        if (!_field.DialogueOpen) yield break;
                        _field.HighlightChoiceAt(selected);
                        yield return TrailerHold(0.5f);
                        if (!_field.DialogueOpen) yield break;
                    }
                    _field.SelectChoiceAt(selected);
                    yield return TrailerHold(0.25f);
                    yield break;
                }

                if (!_field.TryAdvance())
                    yield break;
            }
        }

        /// <summary>방금 얻은 자료를 기존 의뢰 보고서에서 선택해 사진과 설명을 보여 준다.</summary>
        private System.Collections.IEnumerator ShowTrailerReportForClue(string clueId)
        {
            if (_trailerCollectingEvidence
                || string.IsNullOrEmpty(clueId)
                || Session?.CurrentContract == null
                || !Session.Clues.Exists(clueId))
                yield break;

            OpenWindow(() => _report.OpenForTrailer(clueId));
            _trailerContractReportShown = true;
            yield return TrailerHold(4.5f);
            CloseWindow();
            yield return TrailerHold(0.25f);
        }

        /// <summary>한 방의 조사 오브젝트로 걸어가 실제 InvestigateObject 상호작용을 하고 새 단서를 보고서에서 확인한다.</summary>
        private System.Collections.IEnumerator TrailerInvestigateRoom(string roomId, bool collectAllObjects = false)
        {
            var session = Session;
            if (session == null || session.CurrentContract == null || session.State.IsTimeBlockEnded)
                yield break;

            var beforeRoomClues = new HashSet<string>(
                session.Clues.GetAllClueIds(session.CurrentContract.ContractId), StringComparer.Ordinal);

            var objectIds = session.Materials
                .Where(m => m.Acquisition == ContractContent.MaterialAcquisition.InvestigateRoom
                    && m.RoomId == roomId
                    && !string.IsNullOrEmpty(m.ObjectId)
                    && !session.InvestigatedObjectIds.Contains(m.ObjectId))
                .Select(m => m.ObjectId)
                .Distinct(StringComparer.Ordinal)
                .Where(id => Board.ObjectPosition(id).HasValue)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();

            if (objectIds.Count == 0)
            {
                // 이 방에 개별 오브젝트가 없거나 단서가 떨어져 있는 경우에는 기존 방 조사 행동을 사용한다.
                if (collectAllObjects
                    ? session.State.RemainingTimeSlots < GameSession.InvestigateCost
                    : session.State.RemainingTimeSlots <= GameSession.InvestigateCost)
                    yield break;

                Vector3 roomCenter = BoardView.RoomCenter(roomId);
                var player = Board.PlayerPiece(session);
                Vector3 direction = player != null ? player.position - roomCenter : Vector3.right;
                direction.y = 0f;
                if (direction.sqrMagnitude < 0.001f) direction = Vector3.right;
                Vector3 approach = roomCenter + direction.normalized * 0.85f;
                Board.WalkPlayerTo(session, approach, roomId);
                yield return WaitForTrailerPlayerMovement();
                yield return ShowTrailerClick(roomCenter + Vector3.up * 0.5f);

                var result = session.InvestigateRoom();
                if (result.Success)
                {
                    ReportResult(result, null);
                    AfterStateChange(true);
                    AutoPlayTryWriteContractReport();
                    var newClues = session.Clues.GetAllClueIds(session.CurrentContract.ContractId)
                        .Where(id => !beforeRoomClues.Contains(id)).ToList();
                    if (newClues.Count > 0 && !_trailerCollectingEvidence)
                        yield return ShowTrailerReportForClue(newClues[newClues.Count - 1]);
                    else if (newClues.Count == 0 && !_trailerCollectingEvidence)
                    {
                        _field.ShowDialogue("나", new[] { "이 방에서 더 확인할 흔적은 없다." }, null);
                        yield return AdvanceTrailerDialogue(0.8f);
                    }
                    RecordAutoPlayAction("방 조사 " + roomId, true, "방 조사 지점에 접근해 기존 GameSession.InvestigateRoom 실행");
                }
                else
                {
                    RecordAutoPlayAction("방 조사 " + roomId, false, PlaytestTexts.Failure(result.Failure));
                }
                yield break;
            }

            // 공개 컷에서는 최대 두 곳만 보여 주고, 암전 중 증거 준비에서는 남은 오브젝트를 모두 조사한다.
            var objectsToInvestigate = collectAllObjects ? objectIds : objectIds.Take(2);
            foreach (string objectId in objectsToInvestigate)
            {
                if (Session != session || session.IsGameOver
                    || session.State.CurrentPhase != GamePhase.Investigation
                    || session.State.IsTimeBlockEnded
                    || (collectAllObjects
                        ? session.State.RemainingTimeSlots < GameSession.InvestigateCost
                        : session.State.RemainingTimeSlots <= GameSession.InvestigateCost))
                    break;

                var objectPosition = Board.ObjectPosition(objectId);
                if (!objectPosition.HasValue) continue;

                var player = Board.PlayerPiece(session);
                Vector3 direction = player != null ? player.position - objectPosition.Value : Vector3.right;
                direction.y = 0f;
                if (direction.sqrMagnitude < 0.001f) direction = Vector3.right;
                Vector3 approach = objectPosition.Value + direction.normalized * 0.82f;
                Board.WalkPlayerTo(session, approach, roomId);
                yield return WaitForTrailerPlayerMovement();
                yield return ShowTrailerClick(objectPosition.Value + Vector3.up * 0.45f);

                var before = new HashSet<string>(
                    session.Clues.GetAllClueIds(session.CurrentContract.ContractId), StringComparer.Ordinal);
                ObjectInteraction(objectId);

                // 실제 조사 선택지 창을 화면에 먼저 보여 준 다음, 플레이어가 클릭한 것처럼 첫 선택지를 누른다.
                if (_field.DialogueOpen && _field.ActiveChoiceCount > 0)
                {
                    yield return TrailerHold(0.62f);
                    _field.SelectChoiceAt(0);
                    yield return TrailerHold(0.28f);
                }
                else
                {
                    yield return TrailerHold(0.35f);
                }
                var newClues = session.Clues.GetAllClueIds(session.CurrentContract.ContractId)
                    .Where(id => !before.Contains(id)).ToList();

                AutoPlayTryWriteContractReport();
                AutoPlayTryConcealOrganizationTargets();

                if (newClues.Count > 0)
                {
                    RecordAutoPlayAction("오브젝트 상호작용 " + ContractContent.CaseCatalog.ObjectName(objectId),
                        true, "플레이어가 오브젝트까지 걸어가 E 상호작용으로 실제 InvestigateObject를 실행");
                    if (!_trailerCollectingEvidence)
                        yield return ShowTrailerReportForClue(newClues[newClues.Count - 1]);
                }
                else
                {
                    RecordAutoPlayAction("오브젝트 상호작용 " + ContractContent.CaseCatalog.ObjectName(objectId),
                        true, "오브젝트에 접근해 실제 조사 행동을 실행했으며 새 단서는 없음");
                    if (!_trailerCollectingEvidence)
                    {
                        _field.ShowDialogue("나",
                            new[] { ContractContent.CaseCatalog.ObjectName(objectId) + "을(를) 살펴봤지만 특별한 흔적은 없다." },
                            null);
                        yield return AdvanceTrailerDialogue(0.8f);
                    }
                }

                yield return WaitForTrailerPlayerMovement();
            }
        }

        /// <summary>담당 경찰에게 실제 대화창으로 회의를 요청한다. 요청 선택지가 조사 종료와 회의 화면을 연다.</summary>
        private System.Collections.IEnumerator TrailerRequestMeetingFromPolice()
        {
            var session = Session;
            if (session == null || session.CurrentContract == null || Current != View.Board)
                yield break;

            string handlerId = session.HandlerPoliceId;
            if (!string.IsNullOrEmpty(handlerId)
                && session.Occupancy.HasPosition(handlerId)
                && !session.State.IsTimeBlockEnded)
            {
                string policeRoom = session.Occupancy.GetRoom(handlerId);
                if (!string.IsNullOrEmpty(policeRoom) && session.PlayerRoom != policeRoom)
                {
                    var path = session.Rooms.FindPath(session.PlayerRoom, policeRoom);
                    if (path != null)
                    {
                        foreach (var stepRoom in path)
                        {
                            if (session.State.IsTimeBlockEnded || session.State.CurrentPhase != GamePhase.Investigation)
                                break;
                            if (stepRoom == session.PlayerRoom) continue;
                            var move = session.MovePlayer(stepRoom);
                            if (!move.Success) break;
                            AfterStateChange(true);
                            yield return WaitForTrailerPlayerMovement();
                        }
                    }
                }

                if (session.PlayerRoom == policeRoom)
                {
                    var policePosition = Board.PiecePosition(handlerId);
                    var playerPiece = Board.PlayerPiece(session);
                    if (policePosition.HasValue)
                    {
                        Vector3 direction = playerPiece != null ? playerPiece.position - policePosition.Value : Vector3.right;
                        direction.y = 0f;
                        if (direction.sqrMagnitude < 0.001f) direction = Vector3.right;
                        Board.WalkPlayerTo(session, policePosition.Value + direction.normalized * 1.15f, policeRoom);
                        yield return WaitForTrailerPlayerMovement();
                        yield return ShowTrailerClick(policePosition.Value + Vector3.up * 1.25f);

                        PoliceDialogue(handlerId);
                        yield return AdvanceTrailerDialogue(1.25f, 0);
                        if (Current == View.Meeting)
                            yield break;
                    }
                }
            }

            // 담당 경찰 경로가 없는 테스트 데이터에서만 기존 조사 종료 규칙으로 안전하게 복구한다.
            if (!session.State.IsTimeBlockEnded)
            {
                var end = session.EndInvestigationEarly();
                RecordAutoPlayAction("조사 시간대 종료", end.Success,
                    end.Success ? "담당 경찰 경로를 찾지 못해 조사 종료 규칙을 실행" : PlaytestTexts.Failure(end.Failure));
                if (end.Success)
                    AfterStateChange(true);
            }

            if (!session.IsGameOver && session.State.CurrentPhase == GamePhase.Investigation
                && session.State.IsTimeBlockEnded && Current != View.Meeting)
                GoMeeting();
        }

        private System.Collections.IEnumerator TemporaryAutoPlayInvestigation(
            bool nested = false,
            int cycle = 1,
            bool prepareMeetingOnly = false)
        {
            // StartCoroutine가 반환해 코루틴 핸들을 저장할 수 있게 첫 프레임을 양보한다.
            yield return null;
            // F8 암전 중 수집은 길어야 3개 시간대까지만(보통 근거가 모이면 그 전에 멈춘다).
            int maxBlocks = prepareMeetingOnly ? 3 : AutoPlayMaxBlocks;
            var visitedRooms = new HashSet<string>();
            var talkedNpcIds = new HashSet<string>();
            bool trailerOverheard = false;
            int completedBlocks = 0;
            string completionStatus = "정상 종료 여부 미확정";

            try
            {
                AutoPlayTrace("INVESTIGATION_BEGIN", $"cycle={cycle}/{AutoPlayMaxContractCycles}; {AutoPlaySnapshot()}", true);
                while (Session != null && !Session.IsGameOver
                       && Session.State.CurrentPhase == GamePhase.Investigation
                       && completedBlocks < maxBlocks)
                {
                    visitedRooms.Clear();
                    var attemptedRecoveryRoomsThisBlock = new HashSet<string>();
                    AutoPlayTrace("BLOCK_BEGIN", $"block={completedBlocks + 1}/{AutoPlayMaxBlocks}; {AutoPlaySnapshot()}", true);
                    while (!Session.State.IsTimeBlockEnded && !Session.IsGameOver)
                    {
                        // 우선 새로운 방을 조사하고, 조사한 방에는 다시 방문해 남은 인물과 대화한다.
                        var targetRoom = Session.Rooms.AllRoomIds
                            .Where(roomId =>
                                (Session.State.RemainingTimeSlots >= GameSession.InvestigateCost && !visitedRooms.Contains(roomId))
                                || (HasUntalkedNpcInRoom(roomId, talkedNpcIds)
                                    && (!_trailerRecordingMode || Session.State.RemainingTimeSlots > GameSession.TalkCost))
                                || (AutoPlayIsPendingRecoveryRoom(roomId) && !attemptedRecoveryRoomsThisBlock.Contains(roomId)))
                            .OrderBy(roomId => AutoPlayIsPendingRecoveryRoom(roomId) && !attemptedRecoveryRoomsThisBlock.Contains(roomId)
                                ? -1 : visitedRooms.Contains(roomId) ? 1 : 0)
                            .ThenBy(roomId => roomId, StringComparer.Ordinal)
                            .FirstOrDefault();

                        if (targetRoom == null)
                        {
                            AutoPlayTrace("NO_TARGET", "더 조사하거나 대화할 수 있는 대상 방이 없습니다. " + AutoPlaySnapshot());
                            break;
                        }

                        if (Session.PlayerRoom != targetRoom)
                        {
                            var path = Session.Rooms.FindPath(Session.PlayerRoom, targetRoom);
                            if (path == null)
                            {
                                visitedRooms.Add(targetRoom);
                                AutoPlayTrace("PATH_MISSING", $"from={Session.PlayerRoom}; to={targetRoom}; 이동 경로가 없어 건너뜀. {AutoPlaySnapshot()}", true);
                                continue;
                            }

                            foreach (var stepRoom in path)
                            {
                                if (Session.State.CurrentPhase != GamePhase.Investigation || Session.State.IsTimeBlockEnded)
                                    break;
                                if (stepRoom == Session.PlayerRoom) continue;
                                var move = Session.MovePlayer(stepRoom);
                                if (move.Success) AfterStateChange(_trailerRecordingMode);
                                RecordAutoPlayAction("방 이동 " + stepRoom, move.Success,
                                    move.Success ? "이동 성공" : PlaytestTexts.Failure(move.Failure));
                                if (!move.Success) break;
                                if (_trailerRecordingMode)
                                    yield return WaitForTrailerPlayerMovement();
                                else
                                    yield return new WaitForSeconds(0.04f);
                            }
                            if (Session.State.CurrentPhase != GamePhase.Investigation || Session.IsGameOver)
                                break;
                            if (Session.PlayerRoom != targetRoom)
                            {
                                visitedRooms.Add(targetRoom);
                                continue;
                            }
                        }

                        if ((_trailerCollectingEvidence || !trailerOverheard)
                            && Session.State.RemainingTimeSlots >= GameSession.OverhearCost
                            && (!_trailerRecordingMode || Session.State.RemainingTimeSlots > GameSession.OverhearCost)
                            && Session.CurrentOverhearableExchanges().Count > 0)
                        {
                            var overhear = Session.Overhear();
                            if (overhear.Success)
                            {
                                if (!_trailerCollectingEvidence) trailerOverheard = true;
                                AfterStateChange(true);
                                RecordAutoPlayAction("NPC 대화 엿듣기", true, "현재 방의 실제 대화를 엿들어 증언 자료로 확보");
                                var overheardLines = overhear.NewClueIds
                                    .Select(id => PlaytestTexts.MaterialBody(Session, id))
                                    .Where(line => !string.IsNullOrWhiteSpace(line))
                                    .ToList();
                                if (overheardLines.Count == 0)
                                    overheardLines.Add("방 안에서 오가던 대화의 내용을 들었다.");
                                _field.ShowDialogue("엿들은 대화", overheardLines, null);
                                yield return AdvanceTrailerDialogue(1.4f);
                                if (overhear.NewClueIds.Count > 0)
                                    yield return ShowTrailerReportForClue(overhear.NewClueIds[overhear.NewClueIds.Count - 1]);
                            }
                        }

                        if (AutoPlayIsPendingRecoveryRoom(targetRoom)
                            && attemptedRecoveryRoomsThisBlock.Add(targetRoom))
                        {
                            AutoPlayTryRecoverOrganizationTarget();
                            if (Session.State.CurrentPhase != GamePhase.Investigation || Session.State.IsTimeBlockEnded || Session.IsGameOver)
                                break;
                        }

                        if (!visitedRooms.Contains(targetRoom)
                            && Session.State.RemainingTimeSlots >= GameSession.InvestigateCost)
                        {
                            if (_trailerRecordingMode)
                            {
                                visitedRooms.Add(targetRoom);
                                yield return TrailerInvestigateRoom(targetRoom, collectAllObjects: prepareMeetingOnly);
                            }
                            else
                            {
                                var result = Session.InvestigateRoom();
                                if (result.Success)
                                {
                                    visitedRooms.Add(targetRoom);
                                    AfterStateChange(false);
                                    RecordAutoPlayAction("방 조사 " + targetRoom, true, "조사 성공");
                                    AutoPlayTryWriteContractReport();
                                    AutoPlayTryRecoverOrganizationTarget();
                                    AutoPlayTryConcealOrganizationTargets();
                                }
                                else if (Session.State.IsTimeBlockEnded)
                                {
                                    AutoPlayTrace("ACTION_SKIPPED", $"방 조사 {targetRoom}: 조사 시간대가 끝남. {AutoPlaySnapshot()}");
                                    break;
                                }
                                else
                                {
                                    RecordAutoPlayAction("방 조사 " + targetRoom, false, PlaytestTexts.Failure(result.Failure));
                                    Log("자동 조사 건너뜀: " + PlaytestTexts.Failure(result.Failure));
                                    visitedRooms.Add(targetRoom);
                                }
                                yield return new WaitForSeconds(0.04f);
                            }
                        }

                        // 같은 방에 있는 인물과는 의뢰 중 한 번씩만 대화한다.
                        var presentNpcs = Session.Npcs.GetByContract(Session.CurrentContract.ContractId)
                            .Where(n => n.IsAlive && !talkedNpcIds.Contains(n.NpcId)
                                && Session.Occupancy.HasPosition(n.NpcId)
                                && Session.Occupancy.GetRoom(n.NpcId) == targetRoom)
                            .OrderBy(n => n.NpcId, StringComparer.Ordinal)
                            .ToList();

                        foreach (var npc in presentNpcs)
                        {
                            if (Session.State.RemainingTimeSlots < GameSession.TalkCost
                                || (_trailerRecordingMode && Session.State.RemainingTimeSlots <= GameSession.TalkCost))
                                break;

                            if (_trailerRecordingMode)
                            {
                                talkedNpcIds.Add(npc.NpcId);
                                var npcPosition = Board.PiecePosition(npc.NpcId);
                                var playerPiece = Board.PlayerPiece(Session);
                                if (npcPosition.HasValue)
                                {
                                    Vector3 direction = playerPiece != null
                                        ? playerPiece.position - npcPosition.Value
                                        : Vector3.right;
                                    direction.y = 0f;
                                    if (direction.sqrMagnitude < 0.001f) direction = Vector3.right;
                                    Board.WalkPlayerTo(Session, npcPosition.Value + direction.normalized * 1.15f, targetRoom);
                                    yield return WaitForTrailerPlayerMovement();
                                    yield return ShowTrailerClick(npcPosition.Value + Vector3.up * 1.15f);
                                }

                                var beforeTalkClues = new HashSet<string>(
                                    Session.Clues.GetAllClueIds(Session.CurrentContract.ContractId), StringComparer.Ordinal);
                                TalkDialogue(npc.NpcId);
                                yield return AdvanceTrailerDialogue(1.3f);
                                AutoPlayTryWriteContractReport();

                                var newTalkClues = Session.Clues.GetAllClueIds(Session.CurrentContract.ContractId)
                                    .Where(id => !beforeTalkClues.Contains(id)).ToList();
                                RecordAutoPlayAction("NPC 대화 " + npc.NpcId, true,
                                    "플레이어가 NPC 앞으로 걸어가 실제 대화창과 증언을 확인");
                                if (newTalkClues.Count > 0)
                                    yield return ShowTrailerReportForClue(newTalkClues[newTalkClues.Count - 1]);
                            }
                            else
                            {
                                var result = Session.TalkTo(npc.NpcId);
                                talkedNpcIds.Add(npc.NpcId);
                                if (result.Success)
                                {
                                    AfterStateChange(false);
                                    AutoPlayTryWriteContractReport();
                                }
                                RecordAutoPlayAction("NPC 대화 " + npc.NpcId, result.Success,
                                    result.Success ? "대화 성공" : PlaytestTexts.Failure(result.Failure));
                                yield return new WaitForSeconds(0.04f);
                            }

                            AutoPlayTryRecoverOrganizationTarget();
                            AutoPlayTryConcealOrganizationTargets();
                            if (Session.State.CurrentPhase != GamePhase.Investigation || Session.State.IsTimeBlockEnded)
                                break;
                        }

                        if (Session.State.CurrentPhase != GamePhase.Investigation || Session.State.IsTimeBlockEnded)
                            break;
                        if (Session.State.RemainingTimeSlots < GameSession.TalkCost
                            && Session.State.RemainingTimeSlots < GameSession.InvestigateCost)
                            break;
                    }

                    if (Session.State.CurrentPhase != GamePhase.Investigation || Session.IsGameOver)
                        break;

                    if (!Session.State.IsTimeBlockEnded)
                    {
                        // F8은 오전·오후 조사 구간을 실제 흐름대로 진행하고, 마지막 구간에서만 경찰에게 회의를 요청한다.
                        if (_trailerRecordingMode && !_trailerCollectingEvidence
                            && completedBlocks + 1 >= maxBlocks)
                        {
                            yield return TrailerRequestMeetingFromPolice();
                        }
                        else
                        {
                            var end = Session.EndInvestigationEarly();
                            RecordAutoPlayAction("조사 시간대 종료", end.Success,
                                end.Success ? "남은 시간 종료 성공" : PlaytestTexts.Failure(end.Failure));
                            if (!end.Success) break;
                            AfterStateChange(_trailerRecordingMode);
                            if (_trailerRecordingMode)
                                yield return WaitForTrailerBoardMovement();
                        }
                    }

                    completedBlocks++;
                    int heldCount = Session.Clues.GetHeldByPlayerClueIds(Session.CurrentContract.ContractId).Count;
                    AutoPlayTrace("BLOCK_END", $"completedBlocks={completedBlocks}; heldClues={heldCount}; {AutoPlaySnapshot()}", true);
                    AutoPlayTryWriteContractReport();
                    AutoPlayTryConcealOrganizationTargets();
                    AutoPlayTrace("ORG_OBJECTIVE_PROGRESS",
                        $"goal={Session.CurrentContract.OrgCondition.Type}; recoveryHeld={AutoPlayRecoveryTargetHeld()}; concealTargetsSatisfied={AutoPlayConcealTargetsSatisfied()}; heldClues={heldCount}", true);
                    if (completedBlocks >= maxBlocks)
                        break;
                    // F8 암전 중 증거 수집은 회의 카드가 충분하고(3장 이상) 보고서 모든 문단의 근거가 모이면 멈춘다.
                    // 다음 시간대로 계속 넘어가면 아무도 보지 않는 검은 화면이 1분 넘게 이어진다.
                    if (prepareMeetingOnly && heldCount >= TrailerMinimumHandForMeeting && TrailerReportEvidenceReady())
                        break;

                    var advance = Session.AdvanceToNextTimeBlock();
                    RecordAutoPlayAction("다음 조사 시간대 진입", advance.Success,
                        advance.Success ? "다음 시간대로 진행" : PlaytestTexts.Failure(advance.Failure));
                    if (!advance.Success) break;
                    AfterStateChange(_trailerRecordingMode);
                    if (_trailerRecordingMode)
                        yield return WaitForTrailerBoardMovement();
                    else
                        yield return new WaitForSeconds(0.08f);
                }

                if (Session != null && !Session.IsGameOver
                    && Session.State.CurrentPhase == GamePhase.Investigation
                    && Session.State.IsTimeBlockEnded)
                {
                    AutoPlayTryWriteContractReport();
                    AutoPlayTryConcealOrganizationTargets();

                    if (_trailerRecordingMode && !prepareMeetingOnly && !_trailerContractReportShown
                        && Session.CurrentContract != null && Current == View.Board)
                    {
                        _trailerContractReportShown = true;
                        OpenWindow(() => _report.OpenForTrailer());
                        yield return TrailerHold(7.5f);
                        CloseWindow();
                        yield return TrailerHold(0.8f);
                    }

                    if (_trailerRecordingMode && !_trailerCollectingEvidence
                        && Current != View.Meeting && !Session.State.IsTimeBlockEnded)
                        yield return TrailerRequestMeetingFromPolice();
                    if (Session != null && !Session.IsGameOver
                        && Session.State.CurrentPhase == GamePhase.Investigation
                        && Session.State.IsTimeBlockEnded && Current != View.Meeting)
                        GoMeeting();

                    if (prepareMeetingOnly)
                    {
                        completionStatus = "암전 중 증거 수집 완료 — 회의 준비 화면 진입";
                        AutoPlayTrace("TRAILER_EVIDENCE_READY_FOR_HAND_SELECTION",
                            $"보유 단서={Session.Clues.GetHeldByPlayerClueIds(Session.CurrentContract.ContractId).Count}; {AutoPlaySnapshot()}",
                            true);
                        yield break;
                    }

                    yield return TemporaryAutoPlayMeetingWithAutomaticHand(true, forceConclusion: cycle >= AutoPlayMaxContractCycles);
                    if (_autoPlayMeetingStartFailed)
                    {
                        completionStatus = "회의 시작 실패";
                        AutoPlayTrace("RUN_INCOMPLETE", AutoPlaySnapshot(), true);
                    }
                    else if (Session != null && Session.IsGameOver)
                    {
                        completionStatus = "조사/회의 중 게임 오버";
                        AutoPlayTrace("RUN_GAME_OVER", AutoPlaySnapshot(), true);
                        Toast("자동 테스트가 게임 오버 경로에 도달했습니다. 진단 로그를 확인하세요.");
                    }
                    else if (Session != null && Session.CurrentContract == null && Session.LastContract != null)
                    {
                        completionStatus = "의뢰 종료 및 결과 화면 표시";
                        AutoPlayLogFinalContractResult();
                        AutoPlayTrace("RUN_CONTRACT_RESULT_VISIBLE",
                            "의뢰가 종료되어 책상 결과 창을 표시했습니다. 사용자가 확인할 수 있도록 결과 창은 자동으로 닫지 않습니다. " + AutoPlaySnapshot(), true);
                        Toast("의뢰가 종료됐습니다. 책상 위 결과 창에서 조직 조건과 경찰 의심도를 확인하세요.");
                    }
                    else if (Session != null && Session.CurrentContract != null
                        && Session.State.CurrentPhase == GamePhase.Investigation
                        && AutoPlayOrgActionStillNeedsInvestigation() && cycle < AutoPlayMaxContractCycles)
                    {
                        AutoPlayTrace("ORG_OBJECTIVE_CYCLE_CONTINUE",
                            $"cycle={cycle}/{AutoPlayMaxContractCycles}; 조직 조건이 아직 달성되지 않아 추가 조사·회의를 진행함. {AutoPlaySnapshot()}", true);
                        yield return TemporaryAutoPlayInvestigation(true, cycle + 1);

                        if (Session != null && Session.CurrentContract == null && Session.LastContract != null)
                        {
                            completionStatus = "의뢰 종료 및 결과 화면 표시";
                            AutoPlayLogFinalContractResult();
                            AutoPlayTrace("RUN_CONTRACT_RESULT_VISIBLE",
                                "자동 진행 반복 후 의뢰 결과 창을 책상에 표시했습니다. " + AutoPlaySnapshot(), true);
                            Toast("의뢰 결과 창을 열었습니다. 조직 조건과 경찰 의심도를 확인하세요.");
                        }
                        else if (Session != null && Session.IsGameOver)
                        {
                            completionStatus = "추가 조사 중 게임 오버";
                            AutoPlayTrace("RUN_GAME_OVER", AutoPlaySnapshot(), true);
                            Toast("추가 조사 중 게임 오버 경로에 도달했습니다. 진단 로그를 확인하세요.");
                        }
                        else
                        {
                            completionStatus = "조직 조건 미달성 또는 종료 미확인";
                            AutoPlayTrace("RUN_INCOMPLETE", $"cycle={cycle + 1}; {AutoPlaySnapshot()}", true);
                            Toast("조직 조건을 달성하지 못했거나 의뢰 종료를 확인하지 못했습니다. 진단 로그를 확인하세요.");
                        }
                    }
                    else if (Session != null && Session.CurrentContract != null
                        && Session.State.CurrentPhase == GamePhase.Investigation
                        && AutoPlayOrgActionStillNeedsInvestigation())
                    {
                        completionStatus = "조직 조건 반복 한도 도달 후 종료 미확인";
                        AutoPlayTrace("ORG_OBJECTIVE_LIMIT_RESULT",
                            $"cycle={cycle}/{AutoPlayMaxContractCycles}; 조건이 여전히 미달성 상태입니다. {AutoPlaySnapshot()}", true);
                        Toast("자동 조사 반복 한도에 도달했지만 의뢰가 종료되지 않았습니다. 진단 로그를 확인하세요.");
                    }
                    else if (Session != null && Session.State.CurrentPhase == GamePhase.Investigation)
                    {
                        completionStatus = "조사와 회의 자동 진행 완료";
                        AutoPlayTrace("RUN_COMPLETE", $"조사 {completedBlocks}개 블록과 회의를 자동 진행했습니다. {AutoPlaySnapshot()}", true);
                        Toast($"자동 테스트 완료: 행동 실패 {_autoPlayFailureCount}건, Unity 오류 {_autoPlayUnityErrorCount}건, 경고 {_autoPlayWarningCount}건. 진단 로그를 확인하세요.");
                    }
                    else
                    {
                        completionStatus = "회의 뒤 단계 전환 미확인";
                        AutoPlayTrace("RUN_INCOMPLETE", AutoPlaySnapshot(), true);
                        Toast("자동 테스트가 예상한 단계로 이어지지 않았습니다. 진단 로그를 확인하세요.");
                    }
                }
                else if (Session != null && Session.IsGameOver)
                {
                    completionStatus = "조사 중 게임 오버";
                    AutoPlayTrace("RUN_GAME_OVER", AutoPlaySnapshot(), true);
                    Toast("임시 자동 플레이 중 게임 오버 경로에 도달했습니다.");
                }
                else
                {
                    completionStatus = "회의 전 조사 단계 종료";
                    AutoPlayTrace("RUN_STOP_BEFORE_MEETING", AutoPlaySnapshot(), true);
                    Toast("자동 테스트가 회의 전 조사 단계를 마치지 못했습니다. 진단 로그를 확인하세요.");
                }
            }
            finally
            {
                if (!nested)
                {
                    if (_autoPlayDiagnosticsActive) EndAutoPlayDiagnostics(completionStatus);
                    _autoPlayRoutine = null;
                }
            }
        }

        private System.Collections.IEnumerator TemporaryAutoPlayMeetingWithAutomaticHand(bool nested = false, bool forceConclusion = false)
        {
            yield return null;
            string completionStatus = "회의 손패 자동 선택 미완료";
            try
            {
                _autoPlayMeetingStartFailed = false;
                if (Session == null || Session.IsGameOver
                    || Session.State.CurrentPhase != GamePhase.Investigation
                    || !Session.State.IsTimeBlockEnded)
                {
                    _autoPlayMeetingStartFailed = true;
                    RecordAutoPlayAction("회의 준비 상태 확인", false, "조사 시간대가 종료되지 않았거나 세션이 없습니다.");
                    completionStatus = "회의 준비 상태 오류";
                    yield break;
                }

                if (Current != View.Meeting) GoMeeting();
                yield return null;

                // 회의 준비 종이에 실제 보유 카드가 한 장씩 선택되는 모습을 보여 준 뒤 자동 확정한다.
                if (_trailerRecordingMode)
                {
                    var handPreview = _meeting.GetAutomatedHandPreviewIds();
                    foreach (var clueId in handPreview)
                    {
                        _meeting.PreviewAutomatedHandCard(clueId);
                        yield return new WaitForSecondsRealtime(0.38f);
                    }
                    yield return new WaitForSecondsRealtime(0.55f);
                }

                if (!_meeting.StartAutomatedMeeting(out int selectedCount, out int availableCount, out string failureReason))
                {
                    _autoPlayMeetingStartFailed = true;
                    RecordAutoPlayAction("회의 손패 자동 선택 및 시작", false, failureReason);
                    completionStatus = "회의 시작 실패";
                    Toast("자동 회의 시작 실패: " + failureReason);
                    yield break;
                }

                RecordAutoPlayAction("회의 손패 자동 선택 및 시작", true, $"보유 자료={availableCount}; 선택한 카드={selectedCount}");
                AutoPlayTrace("MEETING_BEGIN", AutoPlaySnapshot(), true);

                if (_trailerRecordingMode && !_trailerLieShown)
                {
                    _trailerLieShown = true;
                    string lieCard = _meeting.PrepareTrailerLieCard();
                    if (!string.IsNullOrEmpty(lieCard))
                    {
                        yield return _meeting.AnimateTrailerSelect(lieCard);
                        yield return new WaitForSecondsRealtime(0.5f);
                        yield return _meeting.AnimateTrailerFlip(lieCard);
                        yield return new WaitForSecondsRealtime(0.9f);
                        yield return _meeting.AnimateTrailerPresent(lieCard);
                        var lieResult = _meeting.PresentTrailerLieCard(lieCard);
                        RecordAutoPlayAction("뒤집은 카드로 거짓말 제시", lieResult.Success,
                            lieResult.Success
                                ? PlaytestTexts.MaterialTitle(Session, lieCard) + " 카드를 왜곡·거짓으로 실제 제출"
                                : PlaytestTexts.Failure(lieResult.Failure));
                        if (lieResult.Success) AfterStateChange(false);
                        if (lieResult.Success && _meeting.ShowCardReactionDialogue(lieCard, includeQuestion: false))
                            yield return AdvanceTrailerDialogue(2.2f);
                        else
                            yield return new WaitForSecondsRealtime(2.6f);
                    }
                }

                yield return TemporaryAutoPlayMeeting(true, forceConclusion);

                if (Session != null && Session.IsGameOver)
                {
                    completionStatus = "회의 중 게임 오버";
                    AutoPlayTrace("MEETING_GAME_OVER", AutoPlaySnapshot(), true);
                }
                else if (Session != null && Session.CurrentContract == null && Session.LastContract != null)
                {
                    completionStatus = "의뢰 종료 및 결과 화면 표시";
                    AutoPlayLogFinalContractResult();
                    AutoPlayTrace("MEETING_RESULT_VISIBLE", "의뢰 결과 창을 책상에 표시했습니다. " + AutoPlaySnapshot(), true);
                    Toast("의뢰 결과 창을 열었습니다. 조직 조건 달성 여부를 확인하세요.");
                }
                else if (Session != null && Session.State.CurrentPhase == GamePhase.Investigation)
                {
                    completionStatus = "회의 자동 진행 완료";
                    AutoPlayTrace("MEETING_COMPLETE", AutoPlaySnapshot(), true);
                }
                else
                {
                    completionStatus = "회의 뒤 단계 전환 미확인";
                    AutoPlayTrace("MEETING_INCOMPLETE", AutoPlaySnapshot(), true);
                }
            }
            finally
            {
                if (!nested)
                {
                    _autoPlayRoutine = null;
                    EndAutoPlayDiagnostics(completionStatus);
                }
            }
        }

        private System.Collections.IEnumerator TemporaryAutoPlayMeeting(bool nested = false, bool forceConclusion = false)
        {
            // 중단 키(F8)가 코루틴을 안정적으로 멈출 수 있게 핸들을 저장한 다음 시작한다.
            yield return null;
            var session = Session;
            int steps = 0;
            bool participantRoundFinished = false;

            try
            {
                CloseDialogueForAutoPlay();
                while (Session == session && !session.IsGameOver
                       && session.State.CurrentPhase == GamePhase.Meeting
                       && steps++ < AutoPlayMaxMeetingSteps)
                {
                    var question = session.MeetingResolver?.PendingCarriedOverQuestions.FirstOrDefault()
                        ?? session.MeetingResolver?.Questions.FirstOrDefault(q =>
                            !q.IsClosed && q.State == CaseFileOmission.Meeting.CardQuestionState.Open);

                    if (question != null)
                    {
                        if (_trailerRecordingMode)
                        {
                            // 실제 회의 UI 질문·선택지를 열고, 근거가 있으면 대응, 없으면 포기를 자동으로 누른다.
                            bool hasSupport = AutoPlayHasSupportingEvidence(question.ClueId);
                            _meeting.ShowQuestionForAutomatedAction(question);
                            yield return AdvanceTrailerDialogue(1.15f, hasSupport ? 0 : 1);

                            // UI 선택 콜백이 정상 실행됐는지 실제 질문 상태로 확인한다.
                            if (!question.IsClosed && session.State.CurrentPhase == GamePhase.Meeting && !session.IsGameOver)
                            {
                                var fallback = hasSupport
                                    ? session.RespondToQuestion(question.QuestionId, true)
                                    : session.GiveUpQuestion(question.QuestionId);
                                if (!fallback.Success)
                                    fallback = session.GiveUpQuestion(question.QuestionId);
                                if (!fallback.Success)
                                {
                                    RecordAutoPlayAction("회의 의문 처리 " + question.QuestionId, false, PlaytestTexts.Failure(fallback.Failure));
                                    break;
                                }
                                AfterStateChange(false);
                                _meeting.RefreshAfterAutomatedAction();
                            }

                            RecordAutoPlayAction("회의 의문 처리 " + question.QuestionId, question.IsClosed,
                                question.IsClosed ? "실제 질문 UI의 선택지를 자동 클릭해 처리" : "질문 UI 처리 결과를 확인하지 못함");
                        }
                        else
                        {
                            var response = AutoPlayHasSupportingEvidence(question.ClueId)
                                ? session.RespondToQuestion(question.QuestionId, true)
                                : session.GiveUpQuestion(question.QuestionId);
                            if (!response.Success)
                            {
                                response = session.GiveUpQuestion(question.QuestionId);
                                if (!response.Success)
                                {
                                    RecordAutoPlayAction("회의 의문 처리 " + question.QuestionId, false, PlaytestTexts.Failure(response.Failure));
                                    Toast("자동 회의가 의문 처리에서 멈췄습니다: " + PlaytestTexts.Failure(response.Failure));
                                    break;
                                }
                            }
                            RecordAutoPlayAction("회의 의문 처리 " + question.QuestionId, true,
                                "질문에 응답하거나 포기 처리");
                            AfterStateChange(false);
                            _meeting.RefreshAfterAutomatedAction();
                        }

                        yield return new WaitForSecondsRealtime(_trailerRecordingMode ? 0.6f : 0.04f);
                        continue;
                    }

                    if (session.MeetingFlow == null || session.MeetingFlow.CurrentTurnId != session.PlayerId)
                    {
                        RecordAutoPlayAction("회의 차례 확인", false,
                            $"플레이어 차례가 아님. currentTurn={session.MeetingFlow?.CurrentTurnId ?? "-"}");
                        Toast("자동 회의가 플레이어 차례가 아닌 상태에서 멈췄습니다.");
                        break;
                    }

                    if (session.MeetingFlow.PlayerHand.Count == 0)
                    {
                        // 플레이어 손패를 모두 낸 뒤 NPC·경찰의 반응 차례를 한 번 진행한다.
                        if (!participantRoundFinished)
                        {
                            var turnResult = session.EndPlayerTurn();
                            if (turnResult.Success)
                            {
                                participantRoundFinished = true;
                                RecordAutoPlayAction("플레이어 차례 종료", true, "NPC와 경찰 반응 차례 진행");
                                AfterStateChange(false);
                                if (_trailerRecordingMode)
                                {
                                    // GameSession.EndPlayerTurn이 실제로 실행한 NPC·경찰의 카드를 한 장씩 테이블에 놓는다.
                                    foreach (var participantPlay in session.LastParticipantPlays
                                        .Where(play => !string.IsNullOrEmpty(play.MaterialId)))
                                    {
                                        _meeting.RecordAutomatedCard(participantPlay.MaterialId);
                                        yield return new WaitForSecondsRealtime(0.55f);
                                    }

                                    // 카드 제시자와 다른 참가자의 반응 문장을 실제 대화창으로 이어서 보여 준다.
                                    _meeting.ShowAutomatedParticipantTurn();
                                    if (_field.DialogueOpen)
                                        yield return AdvanceTrailerDialogue(1.25f);
                                }
                                else
                                {
                                    _meeting.RefreshAfterAutomatedAction();
                                    yield return new WaitForSeconds(0.04f);
                                }
                                continue;
                            }
                            RecordAutoPlayAction("플레이어 차례 종료", false, PlaytestTexts.Failure(turnResult.Failure));
                        }
                        break;
                    }

                    string cardId = session.MeetingFlow.PlayerHand[0];
                    if (_trailerRecordingMode)
                    {
                        // 카드를 올렸다가 테이블 쪽으로 밀어 내는 동작을 끊김 없이 이어 보여 준 뒤 실제로 제시한다.
                        yield return _meeting.AnimateTrailerSelect(cardId);
                        yield return new WaitForSecondsRealtime(0.35f);
                        yield return _meeting.AnimateTrailerPresent(cardId);
                    }

                    var cardResult = session.PresentCard(cardId, CaseFileOmission.Meeting.CardManipulation.None,
                        lying: false, hasSupportingEvidence: AutoPlayHasSupportingEvidence(cardId));
                    if (!cardResult.Success)
                    {
                        RecordAutoPlayAction("회의 카드 제시 " + cardId, false, PlaytestTexts.Failure(cardResult.Failure));
                        Toast("자동 회의가 카드 제시에서 멈췄습니다: " + PlaytestTexts.Failure(cardResult.Failure));
                        break;
                    }

                    _meeting.RecordAutomatedCard(cardId);
                    RecordAutoPlayAction("회의 카드 제시 " + cardId, true, "일반 제시로 사용");
                    AfterStateChange(false);
                    yield return new WaitForSeconds(_trailerRecordingMode ? 0.8f : 0.06f);
                }

                if (session != null && !session.IsGameOver
                    && session.State.CurrentPhase == GamePhase.Meeting && session.CurrentContract != null)
                {
                    AutoPlayTryConcludeMeeting(session, forceConclusion);

                    // 결론 판정에서 예외 등이 나면 테스트를 UI 상태에 두지 않고 기존 회의 종료 흐름으로 복구한다.
                    if (Session == session && !session.IsGameOver && session.CurrentContract != null
                        && session.State.CurrentPhase == GamePhase.Meeting)
                    {
                        var leave = session.LeaveMeeting();
                        if (leave.Success)
                        {
                            RecordAutoPlayAction("회의 종료 및 다음 조사 단계 진입", true, "결론이 확정되지 않아 기존 회의 종료 규칙 사용");
                            AfterStateChange(false);
                            Toast("회의 결론이 확정되지 않아 다음 조사 시간대로 돌아왔습니다.");
                        }
                        else
                        {
                            RecordAutoPlayAction("회의 종료", false, PlaytestTexts.Failure(leave.Failure));
                            Toast("자동 회의를 마치지 못했습니다: " + PlaytestTexts.Failure(leave.Failure));
                        }
                    }
                }

                if (session != null && session.CurrentContract == null && session.LastContract != null)
                    AutoPlayLogFinalContractResult();
                else if (session != null && session.IsGameOver)
                    Toast("임시 회의 자동 진행 중 게임 오버 경로에 도달했습니다.");
                else if (session != null && session.CurrentContract != null)
                    Toast("임시 회의 자동 진행이 종료되었습니다.");
            }
            finally
            {
                AutoPlayTrace("MEETING_AUTOPLAY_END", AutoPlaySnapshot(), true);
                if (!nested)
                {
                    _autoPlayRoutine = null;
                    EndAutoPlayDiagnostics("회의 자동 진행 종료");
                }
            }
        }

        // ───────────────────────── 현장 이동(WASD)·카메라(마우스) ─────────────────────────

        // 사용자 지정 2026-11-23: 캐릭터 뒤 가까운 낮은 시점(보내 준 장면 기준), 위아래도 다시 움직이고 회전은 조금 느리게.
        private const float DefaultCamDistance = 2.8f, DefaultCamPitch = 25f;
        private float _camDistance = DefaultCamDistance;
        private float _camYaw;
        private float _camPitch = DefaultCamPitch;
        private const float CamPitchMin = 18f, CamPitchMax = 32f;
        private const float MouseLookSensitivity = 0.12f; // 도/픽셀
        // CapsuleCollider 컴포넌트를 추가하지 않는다. 기존 이동 때 사용하던 OverlapCapsule 물리 질의의 크기다.
        private const float PlayerRadius = Rooms.TempLayoutV1.PlayerCollisionRadius;
        private const float PlayerCapsuleHeight = Rooms.TempLayoutV1.PlayerCollisionHeight;
        private const float PlayerCapsuleCenter = PlayerCapsuleHeight * 0.5f;
        private bool _missingPlayerBoxColliderWarningLogged;

        /// <summary>
        /// WASD 이동(사용자 지정): 카메라가 보는 방향 기준으로 걷고, 걷는 방향을 바라본다. 벽·계단은 막는다(인물 말은 통과).
        /// 다른 방 안쪽으로 들어서면 그 방으로 이동 판정을 한다(06: 이동 0시간). 판정이 거절되면 원래 자리로 되돌린다.
        /// </summary>
        private void UpdatePlayerMovement(Keyboard kb)
        {
            var s = Session;
            if (kb == null || s == null || Board == null
                || s.State.CurrentPhase != GamePhase.Investigation || s.State.IsTimeBlockEnded)
                return;

            var input = new Vector2(
                (GameKeyBindings.IsPressed(kb, GameKeyAction.MoveRight) ? 1 : 0)
                - (GameKeyBindings.IsPressed(kb, GameKeyAction.MoveLeft) ? 1 : 0),
                (GameKeyBindings.IsPressed(kb, GameKeyAction.MoveForward) ? 1 : 0)
                - (GameKeyBindings.IsPressed(kb, GameKeyAction.MoveBackward) ? 1 : 0));
            if (input == Vector2.zero) return;

            var me = Board.PlayerPiece(s);
            if (me == null) return;
            me.GetComponent<PieceView>()?.Stop();

            var yaw = Quaternion.Euler(0, _camYaw, 0);
            var dir = (yaw * Vector3.forward * input.y + yaw * Vector3.right * input.x).normalized;
            var from = me.position;
            var step = dir * Rooms.TempLayoutV1.PlayerMoveAnimationSpeed * Time.deltaTime;
            var to = from + step;

            // Player.prefab에 이미 있는 BoxCollider가 유효하면 그대로 사용한다.
            // 검색 실패·비활성 상태여도 Collider를 새로 만들거나 설정을 바꾸지 않고,
            // 기존 OverlapCapsule 물리 질의의 Bounds로 이동을 계속한다.
            // 에디터의 GetComponent는 없을 때 '가짜 null'을 돌려줘 ??로는 자식 검색으로 넘어가지 않는다. 명시적으로 비교한다.
            var moveCollider = me.GetComponent<BoxCollider>();
            if (moveCollider == null) moveCollider = me.GetComponentInChildren<BoxCollider>(true);
            bool usePrefabBoxCollider = moveCollider != null
                && moveCollider.enabled
                && moveCollider.gameObject.activeInHierarchy
                && moveCollider.bounds.size.sqrMagnitude > 0.000001f;

            Bounds currentPlayerBounds = usePrefabBoxCollider
                ? moveCollider.bounds
                : CapsuleMovementBounds(from);

            if (!usePrefabBoxCollider && !_missingPlayerBoxColliderWarningLogged)
            {
                string reason = moveCollider == null
                    ? "인스턴스에서 BoxCollider를 찾지 못함"
                    : !moveCollider.enabled
                        ? "BoxCollider가 비활성 상태"
                        : !moveCollider.gameObject.activeInHierarchy
                            ? "BoxCollider 오브젝트가 비활성 상태"
                            : "BoxCollider의 월드 Bounds가 비어 있음";
                Debug.LogWarning($"[Movement] {reason}. 콜라이더는 변경하지 않고 기존 캡슐 물리 질의로 이동합니다.", this);
                _missingPlayerBoxColliderWarningLogged = true;
            }
            else if (usePrefabBoxCollider)
            {
                _missingPlayerBoxColliderWarningLogged = false;
            }

            bool Blocked(Vector3 candidate)
            {
                // 기존 BoxCollider의 실제 월드 경계를 후보 위치로 평행 이동해 겹침 깊이를 비교한다.
                // 캡슐 질의는 장애물 후보 검색에만 쓰며, 실제 Collider 컴포넌트는 추가하지 않는다.
                Vector3 delta = candidate - from;
                Bounds candidatePlayerBounds = new Bounds(currentPlayerBounds.center + delta, currentPlayerBounds.size);

                foreach (var obstacle in Blockers(candidate))
                {
                    if (obstacle == null) continue;

                    float currentDepth = BoundsPenetrationDepth(obstacle.bounds, currentPlayerBounds);
                    float candidateDepth = BoundsPenetrationDepth(obstacle.bounds, candidatePlayerBounds);
                    const float collisionTolerance = 0.002f;

                    // 새 장애물과 겹치거나 기존 장애물 안쪽으로 더 들어갈 때만 막는다.
                    // 시작부터 겹친 가구를 따라 옆으로 이동하거나 빠져나오는 것은 허용한다.
                    if (candidateDepth > collisionTolerance
                        && candidateDepth > currentDepth + collisionTolerance)
                        return true;
                }

                // 생성 벽은 Collider가 없으므로 같은 캡슐 크기의 렌더 경계 판정을 유지한다.
                float candidateWallDepth = Board.GeneratedWallPenetrationDepth(candidate, PlayerRadius, PlayerCapsuleHeight);
                float currentWallDepth = Board.GeneratedWallPenetrationDepth(from, PlayerRadius, PlayerCapsuleHeight);
                const float wallTolerance = 0.002f;
                return candidateWallDepth > wallTolerance
                    && (currentWallDepth <= wallTolerance || candidateWallDepth > currentWallDepth + wallTolerance);
            }

            if (Blocked(to))
            {
                // 대각선으로 막히면 벽을 따라 미끄러질 수 있도록 축별 이동을 시도한다.
                var alongX = from + new Vector3(step.x, 0, 0);
                var alongZ = from + new Vector3(0, 0, step.z);
                if (!Blocked(alongX)) to = alongX;
                else if (!Blocked(alongZ)) to = alongZ;
                else return;
            }

            me.position = to;
            me.rotation = Quaternion.Slerp(me.rotation, Quaternion.LookRotation(dir), 1f - Mathf.Exp(-14f * Time.deltaTime));

            string room = BoardView.RoomStrictlyAt(to);
            if (room == null || room == s.PlayerRoom) return;
            var result = s.MovePlayer(room);
            if (!result.Success)
            {
                me.position = from;
                Toast(PlaytestTexts.Failure(result.Failure));
                return;
            }
            AfterStateChange();
        }

        private static Bounds CapsuleMovementBounds(Vector3 feetPosition)
        {
            return new Bounds(
                feetPosition + Vector3.up * PlayerCapsuleCenter,
                new Vector3(PlayerRadius * 2f, PlayerCapsuleHeight, PlayerRadius * 2f));
        }

        private static float BoundsPenetrationDepth(Bounds obstacle, Bounds player)
        {
            if (!obstacle.Intersects(player)) return 0f;
            float x = Mathf.Min(obstacle.max.x, player.max.x) - Mathf.Max(obstacle.min.x, player.min.x);
            float y = Mathf.Min(obstacle.max.y, player.max.y) - Mathf.Max(obstacle.min.y, player.min.y);
            float z = Mathf.Min(obstacle.max.z, player.max.z) - Mathf.Max(obstacle.min.z, player.min.z);
            if (x <= 0f || y <= 0f || z <= 0f) return 0f;
            return Mathf.Min(x, Mathf.Min(y, z));
        }

        /// <summary>
        /// 기존 충돌체를 새로 만들지 않고 capsule 형태의 물리 질의로 장애물을 찾는다.
        /// CapsuleCollider 컴포넌트는 생성하지 않으며, Floor·인물 말·책상 마커는 제외한다.
        /// </summary>
        private List<Collider> Blockers(Vector3 feetPosition)
        {
            var list = new List<Collider>();
            float segmentHalf = Mathf.Max(0f, PlayerCapsuleHeight * 0.5f - PlayerRadius);
            Vector3 center = feetPosition + Vector3.up * PlayerCapsuleCenter;
            Vector3 bottom = center - Vector3.up * segmentHalf;
            Vector3 top = center + Vector3.up * segmentHalf;

            foreach (var collider in Physics.OverlapCapsule(
                bottom, top, PlayerRadius, ~0, QueryTriggerInteraction.Ignore))
            {
                if (collider == null || !Board.IsHouseCollision(collider))
                    continue;
                if (collider.GetComponent<RoomFloorMarker>() != null
                    || collider.GetComponentInParent<PieceView>() != null
                    || collider.GetComponentInParent<DeskObjectMarker>() != null)
                    continue;

                list.Add(collider);
            }

            return list;
        }

        /// <summary>카메라 자세: 캐릭터 머리 쪽을 중심으로 yaw·pitch 궤도, 휠로 정한 거리.</summary>
        private void CameraPose(Transform me, out Vector3 position, out Quaternion rotation)
        {
            var focus = me.position + Vector3.up * (Rooms.TempLayoutV1.PlayerHeight * 0.6f);
            rotation = Quaternion.Euler(_camPitch, _camYaw, 0);
            position = focus - rotation * Vector3.forward * _camDistance;
        }

        private bool _mouseLook;
        private bool _boardCameraInputAllowed;

        private void SetMouseLook(bool on)
        {
            if (on == _mouseLook) return;
            _mouseLook = on;
            Cursor.lockState = on ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !on;
        }

        private void OnDisable() => SetMouseLook(false);

        /// <summary>
        /// 탐사 카메라(사용자 지정): 캐릭터를 중심으로 마우스를 움직이면 좌우·위아래로 돈다(커서 잠금 상태).
        /// 위아래는 18~32도 사이에서 조금만 조절한다. 휠로 거리를 조절한다. 시작은 캐릭터 뒤쪽.
        /// </summary>
        /// <summary>
        /// 벽이 플레이어 바로 뒤에 있을 때 벽 충돌 보정이 카메라를 플레이어 중심까지 밀어 넣지 않도록 한다.
        /// 양쪽 어깨 방향으로 우회 위치를 검사하고, 가능한 위치 중 현재 카메라와 가까운 쪽을 유지한다.
        /// 충돌체를 만들거나 프리팹 콜라이더 값을 바꾸지 않는다.
        /// </summary>
        private Vector3 ResolveBoardCameraPosition(Vector3 focus, Vector3 desired, Vector3 current)
        {
            if (Board == null) return desired;

            Vector3 direct = Board.ResolveCameraPosition(focus, desired);
            float minimumPlayerClearance = Mathf.Max(0.9f, PlayerRadius * 2.2f);
            float minimumSqr = minimumPlayerClearance * minimumPlayerClearance;
            if ((direct - focus).sqrMagnitude >= minimumSqr)
                return direct;

            Vector3 cameraRight = Quaternion.Euler(0f, _camYaw, 0f) * Vector3.right;
            const float shoulderOffset = 0.75f;
            Vector3 left = Board.ResolveCameraPosition(focus, desired - cameraRight * shoulderOffset);
            Vector3 right = Board.ResolveCameraPosition(focus, desired + cameraRight * shoulderOffset);
            bool leftSafe = (left - focus).sqrMagnitude >= minimumSqr;
            bool rightSafe = (right - focus).sqrMagnitude >= minimumSqr;

            if (leftSafe && rightSafe)
                return (left - current).sqrMagnitude <= (right - current).sqrMagnitude ? left : right;
            if (leftSafe) return left;
            if (rightSafe) return right;

            Vector3 raised = Board.ResolveCameraPosition(focus, desired + Vector3.up * 0.85f);
            if ((raised - focus).sqrMagnitude >= minimumSqr)
                return raised;

            // 좁은 벽 틈에서 우회 경로가 전부 막혀도 카메라가 플레이어 몸체 안에 머무르지 않게 한다.
            Vector3 fallbackDirection = (direct - focus).normalized;
            if (fallbackDirection.sqrMagnitude < 0.0001f)
                fallbackDirection = (desired - focus).normalized;
            return focus + fallbackDirection * minimumPlayerClearance;
        }

        private void UpdateBoardCamera(bool allowInput)
        {
            var me = Board.PlayerPiece(Session);
            if (me == null) return;
            var mouse = Mouse.current;
            if (mouse != null && allowInput && !_trailerRecordingMode)
            {
                var delta = mouse.delta.ReadValue();
                _camYaw += delta.x * MouseLookSensitivity;
                _camPitch = Mathf.Clamp(_camPitch - delta.y * MouseLookSensitivity, CamPitchMin, CamPitchMax);
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                    _camDistance = Mathf.Clamp(_camDistance - Mathf.Sign(scroll) * 0.6f, 2.4f, 12f);
            }
            if (_trailerRecordingMode && _trailerCameraPoseCaptured)
            {
                // 고정된 거리·높이로 체스말 뒤를 따라간다. 마우스 입력은 받지 않는다.
                // 사람이 마우스로 돌리듯 걷는 방향 쪽으로 천천히 돌아간다. 멈춰서 NPC·물건 쪽으로 몸을 틀 때는 카메라를 돌리지 않는다.
                var playerForward = me.forward;
                playerForward.y = 0f;
                var piece = me.GetComponent<PieceView>();
                if (playerForward.sqrMagnitude > 0.0004f && piece != null && piece.IsMoving)
                {
                    float targetYaw = Quaternion.LookRotation(playerForward).eulerAngles.y;
                    _camYaw = Mathf.SmoothDampAngle(_camYaw, targetYaw, ref _trailerCamYawVelocity, TrailerCameraTurnSmoothing);
                }
                _camPitch = TrailerCameraPitch;
                _camDistance = TrailerCameraDistance;
            }

            CameraPose(me, out var pos, out var rot);
            var focus = me.position + Vector3.up * (Rooms.TempLayoutV1.PlayerHeight * 0.6f);
            var t = MainCamera.transform;

            if (_trailerRecordingMode && _trailerCameraPoseCaptured)
            {
                // 벽 때문에 당겨질 때는 빨리 따라가 벽에 가리지 않게 하고, 다시 멀어질 때는 천천히 물러나 화면이 툭툭 줌인·줌아웃하지 않게 한다.
                var safe = ResolveBoardCameraPosition(focus, pos, t.position);
                bool pullingIn = (safe - focus).sqrMagnitude < (t.position - focus).sqrMagnitude;
                float follow = 1f - Mathf.Exp(-(pullingIn ? 14f : 3.5f) * Time.deltaTime);
                var next = ResolveBoardCameraPosition(focus, Vector3.Lerp(t.position, safe, follow), t.position);
                t.position = next;
                t.rotation = Quaternion.LookRotation(focus - t.position, Vector3.up);
                _boardCamPos = t.position;
                _boardCamRot = t.rotation;
                return;
            }

            float k = 1f - Mathf.Exp(-16f * Time.deltaTime);
            var safeDesiredPosition = ResolveBoardCameraPosition(focus, pos, t.position);
            var smoothedPosition = Vector3.Lerp(t.position, safeDesiredPosition, k);
            // 보간 중에도 벽과 플레이어 몸체 안으로 들어가지 않도록 최종 위치를 다시 확인한다.
            smoothedPosition = ResolveBoardCameraPosition(focus, smoothedPosition, t.position);
            t.position = smoothedPosition;
            t.rotation = Quaternion.LookRotation(focus - t.position);
            _boardCamPos = t.position;
            _boardCamRot = t.rotation;
        }

        // ───────────────────────── 접근 안내·상호작용 ─────────────────────────

        private readonly List<FieldHud.WorldMark> _nameMarks = new List<FieldHud.WorldMark>();
        private readonly List<(Vector3, Texture2D)> _statusIcons = new List<(Vector3, Texture2D)>();

        /// <summary>
        /// 09 §2·§4: 가까이 간 NPC·경찰·조사 대상의 이름 띠, 지금 E로 할 수 있는 행동 안내, 다른 NPC와 대화 중인 NPC 머리 위 대화 아이콘.
        /// 세 표시의 조건(거리·가능 행동·상태)은 따로 판정한다.
        /// </summary>
        private void UpdateFieldMarks(bool blocked)
        {
            var s = Session;
            _nameMarks.Clear();
            _statusIcons.Clear();
            if (blocked || s.State.CurrentPhase != GamePhase.Investigation)
            {
                _field.HideWorldUi();
                return;
            }

            foreach (var n in Board.NearbyTargets(s, FieldHud.NamePlateRange, includeDead: true))
                _nameMarks.Add(new FieldHud.WorldMark { Position = n.Position, Name = MarkName(n), IsPerson = n.Kind != BoardView.InteractableKind.Object });

            FieldHud.WorldMark? prompt = null;
            bool talk = false;
            string caption = null;
            if (!s.State.IsTimeBlockEnded)
            {
                var kind = Board.FindInteractable(s, out var id);
                switch (kind)
                {
                    case BoardView.InteractableKind.Object:
                        prompt = new FieldHud.WorldMark { Position = Board.ObjectPosition(id).Value, IsPerson = false };
                        caption = "조사";
                        break;
                    case BoardView.InteractableKind.Npc:
                        prompt = new FieldHud.WorldMark { Position = Board.PiecePosition(id).Value, IsPerson = true };
                        talk = true;
                        caption = "대화";
                        break;
                    case BoardView.InteractableKind.Police:
                        prompt = new FieldHud.WorldMark { Position = Board.PiecePosition(id).Value, IsPerson = true };
                        talk = true;
                        caption = "대화";
                        break;
                }
            }

            var mePos = Board.PiecePosition(s.PlayerId);
            void AddIcon(string id, Texture2D tex)
            {
                var p = Board.PiecePosition(id);
                if (p.HasValue && mePos.HasValue && Board.IsPieceVisible(id) && Vector3.Distance(p.Value, mePos.Value) <= FieldHud.StatusIconRange)
                    _statusIcons.Add((p.Value, tex));
            }
            foreach (var id in Board.TalkingIds) AddIcon(id, Art.StatusTalk);
            // NPC·경찰 행동 아이콘(07 "NPC의 대부분 행동은 아이콘으로 표시"): 지난 15분 턴에 조사 대상을 살펴본 인물 위에 눈.
            foreach (var r in s.RecentInvestigations.Where(r => r.Minute > s.WorldMinute - GameStateController.SlotMinutes))
                if (!Board.TalkingIds.Contains(r.ActorId)) AddIcon(r.ActorId, Art.StatusEye);

            _field.UpdateWorldUi(MainCamera, _nameMarks, prompt, talk, caption, _statusIcons);
        }

        private string MarkName(BoardView.Nearby n) => n.Kind switch
        {
            BoardView.InteractableKind.Object => ContractContent.CaseCatalog.ObjectName(n.Id),
            BoardView.InteractableKind.Police => PlaytestTexts.PoliceName(n.Id) + (n.Id == Session.HandlerPoliceId ? " · 담당" : ""),
            _ => Session.Npcs.Get(n.Id).IsAlive
                ? PlaytestTexts.TempName(Session, n.Id)
                : $"{PlaytestTexts.TempName(Session, n.Id)} · {PlaytestTexts.PublicRole(Session, Session.Npcs.Get(n.Id))}"
        };

        /// <summary>가까이 있는 대상과 상호작용(E): 조사 오브젝트는 조사(1시간), NPC는 대화(30분), 담당 경찰은 대화.</summary>
        // ───────────────────────── 후방 접근 살해 ─────────────────────────

        /// <summary>살아 있는 NPC·경찰의 뒤 2m 이내에 접근한 상태에서만 살해 선택지를 연다.</summary>
        private bool TryOpenAssassinationPrompt()
        {
            var s = Session;
            if (s == null || s.State.CurrentPhase != GamePhase.Investigation || s.State.IsTimeBlockEnded || Board == null)
                return false;

            var player = Board.PlayerPiece(s);
            if (player == null) return false;

            var candidates = Board.NearbyTargets(s, Rooms.TempLayoutV1.ConversationRange)
                .Where(n => n.Kind == BoardView.InteractableKind.Npc || n.Kind == BoardView.InteractableKind.Police)
                .OrderBy(n => n.Distance);

            foreach (var target in candidates)
            {
                var forwardValue = Board.PieceForward(target.Id);
                if (!forwardValue.HasValue) continue;

                Vector3 targetForward = forwardValue.Value;
                targetForward.y = 0f;
                Vector3 directionToPlayer = player.position - target.Position;
                directionToPlayer.y = 0f;
                if (targetForward.sqrMagnitude < 0.0001f || directionToPlayer.sqrMagnitude < 0.0001f)
                    continue;

                // 대상의 정면 반대쪽 120도 범위(내적 -0.5 이하)를 뒤쪽으로 판정한다.
                float behindDot = Vector3.Dot(targetForward.normalized, directionToPlayer.normalized);
                if (behindDot > -0.5f) continue;

                string id = target.Id;
                string name = target.Kind == BoardView.InteractableKind.Police
                    ? PlaytestTexts.PoliceName(id)
                    : PlaytestTexts.TempName(s, id);

                _dialogueOpenedFrame = Time.frameCount;
                _field.ShowDialogue("나", new[] { $"{name}을(를) 살해할까?" }, new List<(string, Action)>
                {
                    ("살해한다", () => AttemptAssassination(id)),
                    ("그만둔다", null)
                });
                return true;
            }

            return false;
        }

        private void AttemptAssassination(string targetId)
        {
            var s = Session;
            if (s == null) return;
            bool isPolice = PoliceRoster.AllPoliceIds.Contains(targetId);
            string name = isPolice ? PlaytestTexts.PoliceName(targetId) : PlaytestTexts.TempName(s, targetId);

            var result = s.AttemptAssassination(targetId);
            if (!result.Success)
            {
                Act(result);
                return;
            }

            PlaySound(GunshotSound);
            bool stillAlive = isPolice ? s.PoliceLife.IsAlive(targetId) : s.Npcs.Get(targetId).IsAlive;
            Act(result, stillAlive ? $"{name}을(를) 살해하지 못했다." : $"{name}을(를) 살해했다.");
        }

        private int _dialogueOpenedFrame = -1;
        /// <summary>대화창을 여는 중이라 말 위치 갱신을 미룬다.</summary>
        private bool _holdPiecesForDialogue;
        /// <summary>대화 중 미룬 말 위치 갱신이 있다 — 대화창이 닫히면 걸어서 옮긴다.</summary>
        private bool _pieceSyncPending;

        private void InteractNearest()
        {
            _dialogueOpenedFrame = Time.frameCount;
            if (Session.State.CurrentPhase != GamePhase.Investigation || Session.State.IsTimeBlockEnded) return;
            switch (Board.FindInteractable(Session, out var id))
            {
                case BoardView.InteractableKind.Object: ObjectInteraction(id); break;
                case BoardView.InteractableKind.Npc: NpcInteraction(id); break;
                case BoardView.InteractableKind.Police: PoliceDialogue(id); break;
            }
        }

        /// <summary>
        /// 사용자 지정 2026-11-23: 조사 대상에 E — 가져갈 수 있는 것(조직 지정 물건·귀중품·시신)이나 컴퓨터(서재)가 있으면 선택지로 고른다.
        /// 없으면 바로 조사한다.
        /// </summary>
        private void ObjectInteraction(string objectId)
        {
            PlaySound(BoardObjectInteractSound);
            var s = Session;
            var stealable = s.StealableMaterialsHere().Where(m => m.ObjectId == objectId).ToList();
            bool computer = Rooms.HouseLayoutFactory.RoomHasComputer(s.PlayerRoom);
            if (stealable.Count == 0 && !computer) { InvestigateObject(objectId); return; }

            var choices = new List<(string, Action)>();
            if (!s.InvestigatedObjectIds.Contains(objectId)) choices.Add(("조사한다 (1시간)", () => InvestigateObject(objectId)));
            foreach (var m in stealable)
            {
                string mid = m.MaterialId;
                bool body = s.IsBodyMaterial(mid);
                string label = body ? "시신을 치운다 (15분 · 같은 방 인물은 목격)"
                    : $"가져간다 (1시간 · 같은 방 인물은 목격) — {(s.Clues.Exists(mid) ? PlaytestTexts.MaterialTitle(s, mid) : ContractContent.CaseCatalog.ObjectName(m.ObjectId) + " 안의 물건")}{(mid == s.CurrentContract.OrgCondition.TargetId ? " · 조직 지정" : "")}";
                choices.Add((label, () => Act(s.Steal(mid), body ? "시신을 현장에서 치웠다." : "물건을 챙겼다.")));
            }
            if (computer) choices.Add(("컴퓨터를 켠다 (대상자 번호 파일)", () => OpenWindow(() => _computer.OpenPasswordPrompt())));
            choices.Add(("그만둔다", null));
            _field.ShowDialogue(ContractContent.CaseCatalog.ObjectName(objectId), new[] { "무엇을 할까?" }, choices);
        }

        /// <summary>사용자 지정 2026-11-23: 인물에게 E — 이 방에서 대화가 오가는 중이면 엿들을지 말을 걸지 고른다.</summary>
        private void NpcInteraction(string npcId)
        {
            var s = Session;
            int talking = s.CurrentOverhearableExchanges().Count;
            if (talking == 0) { TalkDialogue(npcId); return; }
            var choices = new List<(string, Action)>();
            if (s.State.RemainingTimeSlots >= GameSession.OverhearCost) choices.Add(("엿듣는다 (30분)", () => Act(s.Overhear())));
            choices.Add(("말을 건다 (30분)", () => TalkDialogue(npcId)));
            choices.Add(("그만둔다", null));
            _field.ShowDialogue(PlaytestTexts.TempName(s, npcId), new[] { $"지금 이 방에서 대화가 오가고 있다({talking}건)." }, choices);
        }

        /// <summary>
        /// NPC와 대화(30분, 06). 09 §3 대화창에 얻은 증언을 한 장씩 보이고, 끝나면 선택지(관찰·회유·대화 종료)를 보인다.
        /// 선택지 문구·구성은 09에서 별도 시각 설계 범위라 이미 있는 행동만 묶었다(TEST_TEMP).
        /// </summary>
        private void TalkDialogue(string npcId)
        {
            var s = Session;
            var result = s.TalkTo(npcId);
            if (!result.Success) { Act(result); return; }
            PlaySound(NpcDialogueStartSound);
            string name = PlaytestTexts.TempName(s, npcId);
            var heard = HeardTestimonies(npcId);
            var lines = new List<string> { OpeningLine(npcId) };
            lines.AddRange(result.NewClueIds.Select(id => PlaytestTexts.MaterialBody(s, id)).Where(t => !string.IsNullOrWhiteSpace(t)));
            if (result.NewClueIds.Count == 0)
                lines.Add(heard.Count > 0 ? "\"아까 말씀드린 게 제가 아는 전부예요.\"" : "\"그 시간엔… 딱히 본 게 없어요.\"");
            ReportResult(result, null);
            // 대화창이 뜨기 전 상태 갱신에서도 말을 옮기지 않는다(대화가 끝난 뒤 걸어간다).
            _holdPiecesForDialogue = true;
            try
            {
                AfterStateChange();
                if (Session.State.CurrentPhase != GamePhase.Investigation || Current != View.Board) return;
                _field.ShowDialogue(name, lines, TalkChoices(npcId));
                Board.SetNpcPiecesPaused(Session, true);
            }
            finally { _holdPiecesForDialogue = false; }
        }

        /// <summary>대화가 끝난 뒤 선택지: 들은 증언 다시 듣기(시간 없음)·관찰·회유·대화 종료.</summary>
        private List<(string, Action)> TalkChoices(string npcId)
        {
            var s = Session;
            var choices = new List<(string, Action)>();
            var heard = HeardTestimonies(npcId);
            if (heard.Count > 0)
                choices.Add(("방금 한 이야기를 다시 듣는다", () => _field.ShowDialogue(PlaytestTexts.TempName(s, npcId),
                    heard.Select(id => PlaytestTexts.MaterialBody(s, id)).ToList(), TalkChoices(npcId))));
            bool canAct = !s.State.IsTimeBlockEnded;
            if (canAct && s.State.RemainingTimeSlots >= GameSession.TalkCost) choices.Add(("지켜본다 (관찰 30분)", () => ObserveNpc(npcId)));
            if (canAct && !s.Campaign.PersuasionAttempted) choices.Add(("회유한다 (1시간)", () => Persuade(npcId)));
            choices.Add(("대화를 마친다", null));
            return choices;
        }

        /// <summary>이 인물에게서 대화로 이미 얻은 증언 자료.</summary>
        private List<string> HeardTestimonies(string npcId) =>
            Session.Materials.Where(m => m.Acquisition == ContractContent.MaterialAcquisition.TalkToNpc && m.SourceNpcId == npcId && Session.Clues.Exists(m.MaterialId))
                .Select(m => m.MaterialId).ToList();

        /// <summary>
        /// 대화 첫마디. 그 인물이 플레이어에게 갖는 관계 의심도(07)를 「개인 의견 점수 구간별 행동·대사 표현(1-1)」의 다섯 구간 표현 강도에 맞춘다.
        /// 문장은 원문이 없어 TEST_TEMP다(정식은 AI 대사 생성). 상태는 바꾸지 않는다.
        /// </summary>
        private string OpeningLine(string npcId)
        {
            float suspicion = Session.Relationships.GetSuspicion(npcId, Session.PlayerId);
            return suspicion switch
            {
                < 20 => "\"무슨 일이시죠? 제가 아는 거라면 말씀드릴게요.\"",
                < 40 => "\"…또 물어보실 게 있나요?\"",
                < 60 => "\"용건만 짧게 말씀해 주세요.\"",
                < 80 => "\"왜 자꾸 저한테만 캐묻는 거죠?\"",
                _ => "\"당신하고는 더 할 얘기 없어요.\""
            };
        }

        /// <summary>
        /// 담당 경찰과 대화. 경찰 대화의 규칙·대사가 기획에 없어 시간을 쓰지 않고 정보도 주지 않는다(TEST_TEMP).
        /// 기존 행동인 의뢰 포기 알림만 선택지로 둔다.
        /// </summary>
        private void RequestMeetingFromPolice()
        {
            var s = Session;
            if (!s.State.IsTimeBlockEnded)
            {
                var r = s.EndInvestigationEarly();
                if (!r.Success) { Act(r); return; }
            }
            AfterStateChange();
            if (s.State.CurrentPhase == GamePhase.Investigation && s.State.IsTimeBlockEnded && Current == View.Board)
                GoMeeting();
        }

        private void PoliceDialogue(string policeId)
        {
            PlaySound(NpcDialogueStartSound);
            var lines = new List<string> { "\"현장은 우리가 넘긴 개요 그대로요. 필요한 건 직접 확인하시오.\"" };
            var choices = new List<(string, Action)>
            {
                // 사용자 확정 2026-11-20: 조사 시간이 남았을 때 회의를 하려면 담당 경찰에게 요청한다.
                // 기존 '조사 종료' 규칙대로 시간대 끝까지 진행한 뒤 손패 고르기로 넘어간다.
                ("회의를 열자고 한다 (조사 종료 → 회의)", RequestMeetingFromPolice),
                ("의뢰 포기를 알린다 (조직 신뢰도 -2)", ConfirmAbandon),
                ("대화를 마친다", null)
            };
            _field.ShowDialogue(PlaytestTexts.PoliceName(policeId), lines, choices);
        }
    }
}
