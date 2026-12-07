using System;
using System.Collections.Generic;
using System.Linq;
using CaseFileOmission.Core;
using CaseFileOmission.Game;
using CaseFileOmission.Police;
using CaseFileOmission.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 3D 사건 현장 화면에 쓰는 임시 UI 이미지(사용자가 만든 임시 시안 — 최종 자산 아님). 씬 빌더가 연결한다.
    /// </summary>
    [Serializable]
    public sealed class FieldArt
    {
        [Tooltip("NPC 머리 위 상태 아이콘: 00 느낌표(주의·발견·경계), 01 물음표(의문·혼란), 02 대화(대화 가능·대화 중), 03 땀방울(긴장·당황), 04 눈(주시), 05 발언(말할 내용·발언 중)")]
        public Texture2D StatusExclaim, StatusQuestion, StatusTalk, StatusSweat, StatusEye, StatusSound;
        [Tooltip("상태 아이콘 뒤에 까는 아이콘 전용 말풍선")]
        public Texture2D StatusBubble;
        [Tooltip("접근 안내: E+대화 / E+조사")]
        public Texture2D PromptTalk, PromptInvestigate;
        [Tooltip("이름 띠: 인물 / 물건")]
        public Texture2D PersonNamePlate, ItemNamePlate;
        [Tooltip("컴퓨터 인물 정보 초상(0번 = 실루엣, TEST_TEMP: 인물 코드 해시로 고른다)")]
        public Texture2D[] Portraits = Array.Empty<Texture2D>();

        [Header("의뢰 보고서(임시 시안)")]
        public Texture2D ReportCover, ReportListPaper, ReportItem, ReportItemSelected, ReportDetail, ReportPhoto, ReportWriting;
        [Tooltip("보고서 목록(메인 책상 보고서 뭉치)의 서류철")]
        public Texture2D ReportFolder;

        [Header("게임보드 HUD")]
        [Tooltip("신뢰도·의심도·시계·잔여시간을 한 판에 담은 HUD 바탕")]
        public Texture2D BoardHud;
        [Tooltip("HUD 오른쪽 위 모래시계 아이콘")]
        public Texture2D BoardHourglass;

        [Header("사건보드")]
        [Tooltip("코르크판 바탕(메인화면 사건보드 재질 M_CaseBoard의 그림)")]
        public Texture2D CaseBoardCork;
        [Tooltip("자료를 붙이는 압정(Blender Pushpin 렌더)")]
        public Texture2D CaseBoardPin;

        [Header("회의 카드")]
        [Tooltip("카드 시트(카드.png): 앞면 빈 종이 · 앞면(그림 칸+글 칸+띠) · 뒷면 3종")]
        public Texture2D CardSheet;
        [Tooltip("회의 공간 배경 질감(거친 회색 입자·얼룩, 빠르게 바뀌며 흐른다)")]
        public Texture2D MeetingBackground;

        [Header("타이틀 화면")]
        public Texture2D TitleBackground;
        [Tooltip("고른 버튼 왼쪽에 붙는 붉은 화살표")]
        public Texture2D TitleArrow;
        [Tooltip("버튼 4개(새 게임·이어하기·설정·게임 종료): 고른 상태 / 안 고른 상태")]
        public Texture2D[] TitleButtons = Array.Empty<Texture2D>(), TitleButtonsOff = Array.Empty<Texture2D>();
        [Tooltip("단서 이미지(02_Textures/Clue). 자료 이름에 이미지 이름이 들어 있으면 그 이미지, 없으면 자료 종류별 대표 이미지(TEST_TEMP)")]
        public Texture2D[] ClueImages = Array.Empty<Texture2D>();

        [Header("컴퓨터 화면")]
        [Tooltip("배경 / 맨 앞 화면 질감 레이어")]
        public Texture2D ComputerBackground, ComputerOverlay;
        [Tooltip("창 틀·검색창(9분할 스프라이트)")]
        public Sprite ComputerWindow, ComputerSearch;
        [Tooltip("아이콘: 폴더 / 문서 / 인물 정보 / 메인 사건 폴더")]
        public Texture2D ComputerIconFolder, ComputerIconDocument, ComputerIconPerson, ComputerIconMainCase;

        /// <summary>자료에 붙일 단서 이미지. 이름이 겹치는 이미지 → 종류별 대표 이미지 순으로 고른다(TEST_TEMP).</summary>
        public Texture2D ClueImageFor(string title, Evidence.ClueFormat format)
        {
            if (ClueImages == null || ClueImages.Length == 0) return null;
            if (!string.IsNullOrEmpty(title))
            {
                var hit = ClueImages.Where(t => t != null && title.Contains(t.name.Replace('_', ' ')))
                    .OrderByDescending(t => t.name.Length).FirstOrDefault();
                if (hit != null) return hit;
            }
            string fallback = format switch
            {
                Evidence.ClueFormat.PhysicalObject => "내용물이 든 증거 봉투",
                Evidence.ClueFormat.Document => "서류철",
                _ => "휴대용 녹음기"
            };
            return ClueImages.FirstOrDefault(t => t != null && t.name == fallback);
        }
    }

    /// <summary>
    /// 09 「2026-11-16 — 3D 사건 현장 게임보드 HUD 및 NPC 상태 표시」의 임시 구현.
    /// HUD(UI 시안 4: 왼쪽 위 한 판 — 조직 신뢰도 원형 게이지·인물별 의심도 목록·연도/월일/현재 시각·잔여시간),
    /// NPC 머리 위 상태 아이콘, 접근 시 이름·상호작용 안내, 화면 아래 NPC 대화창을 그린다.
    /// 표시만 하며 게임 상태는 바꾸지 않는다(선택지 동작은 호출자가 넘긴다).
    /// </summary>
    public sealed class FieldHud
    {
        /// <summary>이름 표시 거리. 09 §4에서 미확정 — TEST_TEMP.</summary>
        public const float NamePlateRange = 3f;
        /// <summary>상태 아이콘 표시 거리. 09 §2 "초기 테스트용 제안값 5 m(미확정)".</summary>
        public const float StatusIconRange = 5f;
        /// <summary>인물 이름 띠 높이(말 바닥에서, m). 얼굴 스프라이트(BoardView.FaceRaise로 올림) 바로 위.</summary>
        private const float PersonNameHeight = 1.25f;
        /// <summary>이름 띠 화면 높이(px). 상태 아이콘은 띠 위쪽 끝에 올린다.</summary>
        private const float NamePlateHeight = 54f;

        private static readonly Color PaperColor = new Color(0.86f, 0.80f, 0.66f, 0.95f);
        private static readonly Color InkColor = new Color(0.16f, 0.12f, 0.10f, 1f);

        private readonly FieldArt _art;
        private readonly RectTransform _worldLayer, _dialogueLayer;
        private readonly List<RectTransform> _plates = new List<RectTransform>();
        private readonly List<RawImage> _icons = new List<RawImage>();
        private RectTransform _prompt;
        private RawImage _promptImage;
        private TMP_Text _promptCaption;

        private static Sprite _ring, _disc;
        private static Texture2D _gradient;

        public FieldHud(FieldArt art, RectTransform worldLayer, RectTransform dialogueLayer)
        {
            _art = art ?? new FieldArt();
            _worldLayer = worldLayer;
            _dialogueLayer = dialogueLayer;
        }

        public bool DialogueOpen => _dialogueLayer.childCount > 0;

        private Action _advance;
        private readonly List<Action> _activeChoiceActions = new List<Action>();

        public int ActiveChoiceCount => _activeChoiceActions.Count;

        /// <summary>대화창 선택지를 실제 클릭과 같은 콜백으로 실행한다(F8 자동 진행용).</summary>
        public bool SelectChoiceAt(int index)
        {
            if (!DialogueOpen || index < 0 || index >= _activeChoiceActions.Count)
                return false;
            var action = _activeChoiceActions[index];
            CloseDialogue();
            action?.Invoke();
            return true;
        }

        /// <summary>대사가 보이는 중이면 다음으로 넘긴다(E 키). 선택지 단계에서는 아무것도 하지 않는다.</summary>
        public bool TryAdvance()
        {
            if (!DialogueOpen || _advance == null) return false;
            _advance();
            return true;
        }

        // ───────────────────────── HUD ─────────────────────────

        /// <summary>HUD 바탕 이미지(게임보드_UI.png)의 그림 영역(알파 경계). 이미지를 바꾸면 다시 잰다.</summary>
        private static readonly Rect BoardHudUv = new Rect(0.043f, 0.076f, 0.914f, 0.850f);

        /// <summary>
        /// 현장 HUD를 그린다(UI 시안 4 — 한 판으로 통합). 왼쪽 종이 = 조직 신뢰도, 가운데 칠판 = 의심도 목록,
        /// 오른쪽 위 = 모래시계·작은 연도·월/일, 오른쪽 아래 꼬리표 = 현재 시각, 아래 찢어진 종이 = 잔여시간. 값은 모두 실제 게임 데이터에서 읽는다.
        /// </summary>
        /// <param name="onClock">시계(모래시계) 영역을 눌렀을 때 — 시간 보내기·조사 끝내기 선택지(사용자 지정 2026-11-20).</param>
        public void BuildHud(RectTransform parent, GameSession s, System.Action onClock = null)
        {
            // 화면 왼쪽 위, 그림 비율(1257:653) 유지.
            var panel = Ui.Rect(parent, "BoardHud");
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0, 1);
            panel.sizeDelta = new Vector2(660, 343);
            panel.anchoredPosition = new Vector2(10, -8);
            if (_art.BoardHud != null)
            {
                var bg = panel.gameObject.AddComponent<RawImage>();
                bg.texture = _art.BoardHud;
                bg.uvRect = BoardHudUv;
                bg.raycastTarget = false;
            }
            else panel.gameObject.AddComponent<Image>().color = new Color(0.08f, 0.07f, 0.06f, 0.82f);

            BuildTrust(panel, s);
            BuildSuspicionList(panel, s);
            BuildClock(panel, s, onClock);
            BuildRemaining(panel, s);
        }

        /// <summary>HUD 그림 안 영역(왼쪽에서 x, 위에서 y — 그림 크기 기준 0~1).</summary>
        private static RectTransform Area(RectTransform panel, string name, float x0, float top0, float x1, float top1) =>
            Ui.Anchor(Ui.Rect(panel, name), x0, 1 - top1, x1, 1 - top0);

        /// <summary>왼쪽 세로형 종이: 고정 조직 문양 + 바깥 원형 테두리가 시계 방향으로 채워지는 신뢰도 게이지.</summary>
        private void BuildTrust(RectTransform panel, GameSession s)
        {
            var paper = Area(panel, "OrgTrust", 0.021f, 0.095f, 0.203f, 0.784f);
            var title = Ui.Label(paper, "조직 신뢰도", 20, InkColor, TextAnchor.MiddleCenter);
            Ui.Anchor(title.rectTransform, 0, 0.80f, 1, 0.95f);

            var gauge = Ui.Rect(paper, "Gauge");
            gauge.anchorMin = gauge.anchorMax = new Vector2(0.5f, 0.52f);
            gauge.sizeDelta = new Vector2(96, 96);
            var back = gauge.gameObject.AddComponent<Image>();
            back.sprite = Ring;
            back.color = new Color(0.35f, 0.30f, 0.26f, 0.35f);
            var fill = Ui.Stretch(Ui.Rect(gauge, "Fill")).gameObject.AddComponent<Image>();
            fill.sprite = Ring;
            fill.color = new Color(0.55f, 0.12f, 0.10f, 1f);
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Radial360;
            fill.fillOrigin = (int)Image.Origin360.Top;
            fill.fillClockwise = true;
            fill.fillAmount = Mathf.Clamp01(s.Organization.Trust / 100f);

            // 조직 문양: 정식 문양이 없어 임시 원판 + 글자(TEST_TEMP). 게이지와 달리 값에 따라 바뀌지 않는다.
            var emblem = Ui.Rect(gauge, "Emblem");
            emblem.anchorMin = emblem.anchorMax = new Vector2(0.5f, 0.5f);
            emblem.sizeDelta = new Vector2(64, 64);
            var disc = emblem.gameObject.AddComponent<Image>();
            disc.sprite = Disc;
            disc.color = new Color(0.20f, 0.15f, 0.12f, 1f);
            var mark = Ui.Label(emblem, "◆", 30, PaperColor, TextAnchor.MiddleCenter);
            Ui.Stretch(mark.rectTransform);

            var value = Ui.Label(paper, $"{s.Organization.Trust:0} / 100", 20, InkColor, TextAnchor.MiddleCenter);
            Ui.Anchor(value.rectTransform, 0, 0.12f, 1, 0.26f);
        }

        /// <summary>가운데 칠판 「의심도」 목록: 인물별 한 줄(이름, 가로 게이지, 수치/100 — 초상 없음, 사용자 지정 2026-12-01). 약 3명이 보이고 목록 전체를 위아래로 드래그해 스크롤한다.</summary>
        private void BuildSuspicionList(RectTransform panel, GameSession s)
        {
            var title = Ui.Label(panel, "의심도", 24, Ui.TextColor, TextAnchor.MiddleLeft);
            Ui.Anchor(title.rectTransform, 0.245f, 1 - 0.32f, 0.70f, 1 - 0.12f);
            // 아래 찢어진 종이(잔여시간)와 겹치지 않게 그 위까지만 — 약 3명이 보인다.
            var area = Area(panel, "Suspicion", 0.228f, 0.365f, 0.728f, 0.745f);
            var content = Ui.Scroll(area, new Color(0, 0, 0, 0));
            var scroll = area.GetComponent<ScrollRect>();
            scroll.movementType = ScrollRect.MovementType.Clamped;
            content.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(4, 4, 2, 2);
            content.GetComponent<VerticalLayoutGroup>().spacing = 2;

            foreach (var (id, value) in SuspicionRows(s))
                SuspicionRow(content, id == s.HandlerPoliceId ? PlaytestTexts.PoliceName(id) : PlaytestTexts.TempName(s, id), value);
        }

        /// <summary>
        /// 목록에 올릴 인물: 이 의뢰의 살아 있는 NPC(그 NPC가 플레이어에게 갖는 관계 의심도)와 담당 경찰(경찰 의심도).
        /// 행 순서는 인물 코드 순(내부 ID 순서가 역할을 드러내지 않게).
        /// </summary>
        private static IEnumerable<(string id, float value)> SuspicionRows(GameSession s)
        {
            if (s.CurrentContract == null) yield break;
            string handler = s.HandlerPoliceId;
            if (handler != null && s.PoliceLife.IsAlive(handler))
                yield return (handler, s.PoliceSuspicion.GetSuspicion(handler, s.PlayerId));
            foreach (var id in PlaytestTexts.AllContractNpcIds(s))
            {
                var npc = s.Npcs.Get(id);
                if (npc.IsAlive) yield return (id, s.Relationships.GetSuspicion(id, s.PlayerId));
            }
        }

        private void SuspicionRow(RectTransform content, string name, float value)
        {
            var row = Ui.Rect(content, "Row:" + name);
            var le = row.gameObject.AddComponent<LayoutElement>();
            le.minHeight = le.preferredHeight = 38;

            // 게이지 위 왼쪽 이름, 오른쪽 끝 「68 / 100」(시안 4).
            var label = Ui.Label(row, name, 16, Ui.TextColor, TextAnchor.UpperLeft);
            label.rectTransform.anchorMin = new Vector2(0, 0.5f);
            label.rectTransform.anchorMax = new Vector2(0.7f, 1);
            label.rectTransform.offsetMin = new Vector2(6, 0);
            label.rectTransform.offsetMax = new Vector2(0, -2);
            label.textWrappingMode = TextWrappingModes.NoWrap;

            var number = Ui.Label(row, $"{value:0} / 100", 15, Ui.TextColor, TextAnchor.UpperRight);
            number.rectTransform.anchorMin = new Vector2(0.7f, 0.5f);
            number.rectTransform.anchorMax = new Vector2(1, 1);
            number.rectTransform.offsetMin = Vector2.zero;
            number.rectTransform.offsetMax = new Vector2(-6, -2);

            var bar = Ui.Panel(row, "Bar", new Color(0.22f, 0.20f, 0.18f, 1f));
            bar.anchorMin = new Vector2(0, 0.30f);
            bar.anchorMax = new Vector2(1, 0.30f);
            bar.offsetMin = new Vector2(6, -4);
            bar.offsetMax = new Vector2(-6, 4);
            bar.GetComponent<Image>().raycastTarget = false;
            var fill = Ui.Panel(bar, "Fill", Color.Lerp(new Color(0.75f, 0.65f, 0.35f), new Color(0.78f, 0.25f, 0.18f), value / 100f));
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(Mathf.Clamp01(value / 100f), 1);
            fill.offsetMin = fill.offsetMax = Vector2.zero;
            fill.GetComponent<Image>().raycastTarget = false;
        }

        /// <summary>오른쪽: 위 모래시계, 그 아래 작은 연도, 테이프 아래 칸에 월/일, 아래 꼬리표에 현재 시각.</summary>
        private void BuildClock(RectTransform panel, GameSession s, System.Action onClock)
        {
            var date = WorldDate(s);
            var column = Area(panel, "Clock", 0.75f, 0.10f, 0.952f, 0.80f);
            if (onClock != null)
            {
                column.gameObject.AddComponent<Image>().color = Color.clear;
                column.gameObject.AddComponent<Button>().onClick.AddListener(() => onClock());
            }

            // 모래시계 이미지(사용자 제공 2026-12-01, 원본 색 그대로), 그림 비율 유지.
            var tex = _art.BoardHourglass;
            if (tex != null)
            {
                var icon = Ui.Rect(column, "Hourglass");
                icon.anchorMin = icon.anchorMax = new Vector2(0.5f, 0.75f);
                const float h = 62;
                icon.sizeDelta = new Vector2(h * tex.width / tex.height, h);
                var raw = icon.gameObject.AddComponent<RawImage>();
                raw.texture = tex;
                raw.raycastTarget = false;
            }

            var year = Ui.Label(column, date.Year.ToString(), 16, new Color(0.75f, 0.72f, 0.64f), TextAnchor.MiddleCenter);
            Ui.Anchor(year.rectTransform, 0, 0.43f, 1, 0.56f);

            var day = Ui.Label(column, $"{date.Month}월 {date.Day}일", 24, Ui.TextColor, TextAnchor.MiddleCenter);
            Ui.Anchor(day.rectTransform, 0, 0.02f, 0.9f, 0.30f);

            // 꼬리표 검은 칸(그림 기준 위에서 .773~.985) 가운데에 시각이 오게 한다.
            var tag = Area(panel, "Time", 0.69f, 0.775f, 0.95f, 0.955f);
            tag.localRotation = Quaternion.Euler(0, 0, 3f);
            var time = Ui.Label(tag, date.ToString("HH:mm"), 26, Ui.TextColor, TextAnchor.MiddleCenter);
            Ui.Stretch(time.rectTransform);
            if (onClock != null)
            {
                tag.gameObject.AddComponent<Image>().color = Color.clear;
                tag.gameObject.AddComponent<Button>().onClick.AddListener(() => onClock());
            }
        }

        /// <summary>아래 찢어진 종이: 잔여시간(이번 조사 시간대의 남은 조사 예산). 현재 시각과 별도 영역.</summary>
        private static void BuildRemaining(RectTransform panel, GameSession s)
        {
            int minutes = s.State.RemainingTimeSlots * GameStateController.SlotMinutes;
            var paper = Area(panel, "Remaining", 0.395f, 0.755f, 0.64f, 0.95f);
            var t = Ui.Label(paper, $"잔여시간\n{minutes / 60}시간 {minutes % 60:00}분", 18, InkColor, TextAnchor.MiddleCenter);
            Ui.Stretch(t.rectTransform);
        }

        private static DateTime WorldDate(GameSession s)
        {
            var contract = s.CurrentContract ?? s.LastContract;
            var date = DateTime.TryParse(contract?.IncidentDate, out var d) ? d : new DateTime(1984, 10, 1);
            return date.AddMinutes(s.WorldMinute);
        }

        // ───────────────────────── 화면 위 표시(매 프레임) ─────────────────────────

        public struct WorldMark
        {
            public Vector3 Position;
            public string Name;
            public bool IsPerson;
        }

        /// <summary>
        /// 근접 이름 표시(09 §4)·상호작용 안내·NPC 머리 위 상태 아이콘(09 §2)을 화면 좌표로 옮긴다.
        /// prompt가 null이면 상호작용 안내를 숨긴다. 세 표시는 서로 다른 조건으로 켜고 끈다.
        /// </summary>
        public void UpdateWorldUi(Camera cam, IReadOnlyList<WorldMark> names, WorldMark? prompt, bool promptIsTalk, string promptCaption,
            IReadOnlyList<(Vector3 pos, Texture2D tex)> statusIcons)
        {
            for (int i = 0; i < names.Count; i++)
            {
                var plate = Plate(i);
                bool shown = Place(cam, plate, names[i].Position + Vector3.up * (names[i].IsPerson ? PersonNameHeight : 0.65f));
                plate.gameObject.SetActive(shown);
                if (!shown) continue;
                plate.GetComponent<RawImage>().texture = names[i].IsPerson ? _art.PersonNamePlate : _art.ItemNamePlate;
                plate.GetComponentInChildren<TMP_Text>().text = names[i].Name;
            }
            for (int i = names.Count; i < _plates.Count; i++) _plates[i].gameObject.SetActive(false);

            EnsurePrompt();
            bool promptShown = prompt.HasValue && Place(cam, _prompt, prompt.Value.Position + Vector3.up * (prompt.Value.IsPerson ? 1.25f : 0.65f));
            _prompt.gameObject.SetActive(promptShown);
            if (promptShown)
            {
                _prompt.anchoredPosition += new Vector2(0, -58);
                _promptImage.texture = promptIsTalk ? _art.PromptTalk : _art.PromptInvestigate;
                _promptCaption.text = promptCaption;
            }

            for (int i = 0; i < statusIcons.Count; i++)
            {
                var icon = Icon(i);
                var bubble = (RectTransform)icon.transform.parent;
                // 사용자 지정 2026-12-04: 아래에서부터 얼굴 → 이름 띠 → 상태 아이콘 순서. 이름 띠와 같은 높이에서 띠 위쪽으로 올린다.
                bool shown = statusIcons[i].tex != null && Place(cam, bubble, statusIcons[i].pos + Vector3.up * PersonNameHeight);
                if (shown) bubble.anchoredPosition += new Vector2(0, NamePlateHeight * 0.5f + 4f);
                bubble.gameObject.SetActive(shown);
                icon.texture = statusIcons[i].tex;
            }
            for (int i = statusIcons.Count; i < _icons.Count; i++) _icons[i].transform.parent.gameObject.SetActive(false);
        }

        public void HideWorldUi()
        {
            foreach (var p in _plates) p.gameObject.SetActive(false);
            foreach (var i in _icons) i.transform.parent.gameObject.SetActive(false);
            if (_prompt != null) _prompt.gameObject.SetActive(false);
        }

        private bool Place(Camera cam, RectTransform rt, Vector3 world)
        {
            var screen = cam.WorldToScreenPoint(world);
            if (screen.z <= 0.05f) return false;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_worldLayer, screen, null, out var local)) return false;
            rt.anchoredPosition = local;
            return true;
        }

        private RectTransform Plate(int index)
        {
            while (_plates.Count <= index)
            {
                var rt = Ui.Rect(_worldLayer, "NamePlate");
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(240, NamePlateHeight);
                var raw = rt.gameObject.AddComponent<RawImage>();
                raw.uvRect = new Rect(0.02f, 0.38f, 0.96f, 0.26f); // 시안의 붓 자국 띠 부분만
                raw.raycastTarget = false;
                var label = Ui.Label(rt, "", 22, Color.white, TextAnchor.MiddleCenter);
                Ui.Stretch(label.rectTransform, 16, 0, 16, 0);
                _plates.Add(rt);
            }
            return _plates[index];
        }

        private void EnsurePrompt()
        {
            if (_prompt != null) return;
            _prompt = Ui.Rect(_worldLayer, "InteractionPrompt");
            _prompt.anchorMin = _prompt.anchorMax = new Vector2(0.5f, 0.5f);
            // 잘라 쓰는 띠(원본의 92%×48%)의 가로세로 비율(약 2.9:1)을 그대로 지킨다 — 찌그러지지 않게.
            _prompt.sizeDelta = new Vector2(224, 78);
            _promptImage = _prompt.gameObject.AddComponent<RawImage>();
            _promptImage.uvRect = new Rect(0.04f, 0.27f, 0.92f, 0.48f); // E 키 + 아이콘 띠 부분만
            _promptImage.raycastTarget = false;
            // 행동 이름은 띠 안 E 키와 아이콘 사이 빈칸에 쓴다(사용자 지정 2026-12-01: 띠 아래가 아니라 E 옆).
            _promptCaption = Ui.Label(_prompt, "", 24, Color.white, TextAnchor.MiddleCenter);
            _promptCaption.rectTransform.anchorMin = new Vector2(0.31f, 0.15f);
            _promptCaption.rectTransform.anchorMax = new Vector2(0.62f, 0.85f);
            _promptCaption.rectTransform.offsetMin = _promptCaption.rectTransform.offsetMax = Vector2.zero;
        }

        private RawImage Icon(int index)
        {
            // 아이콘 전용 말풍선(사용자 지정 2026-12-01)을 머리 위에 그리고, 그 위에 상태 아이콘을 얹는다.
            // 말풍선 그림의 알파 경계 uv(0.026, 0.088, 0.951, 0.800) — 가로세로 약 1.19:1.
            while (_icons.Count <= index)
            {
                var bubble = Ui.Rect(_worldLayer, "StatusBubble");
                bubble.anchorMin = bubble.anchorMax = new Vector2(0.5f, 0.5f);
                bubble.pivot = new Vector2(0.5f, 0f); // 머리 위 지점에 말풍선 아래쪽이 닿게
                bubble.sizeDelta = new Vector2(112, 94);
                if (_art.StatusBubble != null)
                {
                    var bg = bubble.gameObject.AddComponent<RawImage>();
                    bg.texture = _art.StatusBubble;
                    bg.uvRect = new Rect(0.026f, 0.088f, 0.951f, 0.800f);
                    bg.raycastTarget = false;
                }
                var rt = Ui.Rect(bubble, "StatusIcon");
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.52f);
                rt.sizeDelta = new Vector2(64, 64);
                var raw = rt.gameObject.AddComponent<RawImage>();
                raw.raycastTarget = false;
                _icons.Add(raw);
            }
            return _icons[index];
        }

        // ───────────────────────── NPC 대화창 ─────────────────────────

        /// <summary>
        /// 09 §3 NPC 대화창(UI 시안 5·6): 화면 아래 진한 그라데이션 안에 이름(글자만) + 밑줄 + 대화 내용.
        /// 대사는 클릭·E로 넘기고, 마지막 대사에서는 전화기처럼 대화 내용 자리에 그 대사와 「> 선택지」를 보인다(사용자 지정 2026-12-01).
        /// 선택지를 고르면 창을 닫고 그 동작을 실행한다.
        /// </summary>
        public void ShowDialogue(string speaker, IList<string> lines, IList<(string label, Action act)> choices) =>
            ShowPages(lines.Select(l => (speaker, l)).ToList(), choices, speaker);

        /// <summary>
        /// 여러 화자의 대사를 한 장씩 보인다(회의 반응 등). 말하는 사람 이름 옆에 상태 표시(!·?)를 붙일 수 있다.
        /// 마지막 장에 선택지가 있으면 함께 보이고, 없으면 넘길 때 창을 닫는다.
        /// </summary>
        public void ShowPages(IList<(string speaker, string line)> pages, IList<(string label, Action act)> choices, string choiceSpeaker = "", int index = 0)
        {
            Ui.Clear(_dialogueLayer);
            _advance = null;
            _activeChoiceActions.Clear();
            bool hasChoices = choices != null && choices.Count > 0;
            if (index >= pages.Count && !hasChoices) { CloseDialogue(); return; }

            // 선택지가 많을수록 대화창을 세로로 키워 글과 선택지가 서로 붙지 않게 한다.
            float dialogueHeight = hasChoices
                ? Mathf.Clamp(0.48f + Mathf.Max(0, choices.Count - 3) * 0.035f, 0.48f, 0.68f)
                : 0.46f;
            var box = Ui.Anchor(Ui.Rect(_dialogueLayer, "Dialogue"), 0, 0, 1, dialogueHeight);
            var bg = box.gameObject.AddComponent<RawImage>();
            bg.texture = Gradient;
            bg.color = Color.white;

            // 전화기처럼 이름·대사·선택지 모두 그라데이션의 진한 부분(아래 GradientSolid) 안에 둔다. 이름은 글자만(이미지 띠 없음).
            string speaker = index < pages.Count ? pages[index].speaker : choiceSpeaker;
            if (!string.IsNullOrEmpty(speaker))
            {
                var name = Ui.Label(box, speaker, 29, new Color(0.95f, 0.92f, 0.82f), TextAnchor.LowerLeft);
                Ui.Anchor(name.rectTransform, 0.07f, 0.66f, 0.72f, 0.80f);
                var rule = Ui.Panel(box, "NameRule", new Color(0.86f, 0.83f, 0.74f, 0.45f));
                Ui.Anchor(rule, 0.07f, 0.625f, 0.38f, 0.625f);
                rule.offsetMax = new Vector2(0, 2);
                rule.GetComponent<Image>().raycastTarget = false;
            }

            // 대화 내용·선택지 자리(이름 밑줄 아래).
            var area = Ui.Anchor(Ui.Rect(box, "Body"), 0.07f, 0.055f, 0.93f, 0.595f);
            bool lastPage = index >= pages.Count - 1;
            if (!lastPage || !hasChoices)
            {
                var text = Ui.Label(area, pages[index].line, 28, Ui.TextColor, TextAnchor.UpperLeft);
                Ui.Stretch(text.rectTransform, 2, 6, 4, 6);
                text.lineSpacing = 5f;
                text.paragraphSpacing = 7f;
                text.margin = new Vector4(2, 4, 4, 4);

                // 선택지가 예정되어 있다면 마지막 대사까지 넘길 수는 있지만, 선택지 화면에서는 반드시 선택해야 한다.
                var hint = Ui.Label(box, $"클릭 또는 {GameKeyBindings.GetDisplayName(GameKeyAction.Interact)}로 계속 ▼", 20, Ui.DimTextColor, TextAnchor.LowerRight);
                Ui.Anchor(hint.rectTransform, 0.69f, 0.015f, 0.94f, 0.10f);
                _advance = () =>
                {
                    if (hasChoices && index >= pages.Count - 1)
                    {
                        ShowPages(pages, choices, choiceSpeaker, index);
                        return;
                    }
                    ShowPages(pages, choices, choiceSpeaker, index + 1);
                };
                var click = box.gameObject.AddComponent<Button>();
                click.transition = Selectable.Transition.None;
                click.onClick.AddListener(() => _advance?.Invoke());
                return;
            }

            // 전화기 선택지처럼(PhoneCallUI): 대화 내용 자리에 마지막 대사를 질문 줄로 두고, 그 아래 「> 선택지」를 글자만 쌓는다.
            var list = Ui.Stretch(Ui.Rect(area, "Choices"));
            var v = Ui.Vertical(list, 6, 0);
            v.childAlignment = TextAnchor.UpperLeft;
            if (index < pages.Count)
            {
                var prompt = Ui.Line(list, pages[index].line, 25, Ui.DimTextColor);
                prompt.lineSpacing = 4f;
                prompt.paragraphSpacing = 6f;
                prompt.margin = new Vector4(2, 4, 2, 8);
            }
            int size = choices.Count > 6 ? 23 : 26;
            _choiceViews.Clear();
            for (int i = 0; i < choices.Count; i++)
            {
                int choiceIndex = i;
                _activeChoiceActions.Add(choices[i].act);
                _choiceViews.Add(ChoiceLine(list, choices[i].label, size, () => SelectChoiceAt(choiceIndex)));
            }
        }

        private readonly List<ChoiceHover> _choiceViews = new List<ChoiceHover>();

        /// <summary>
        /// 마우스를 올린 것처럼 index번 선택지를 강조한다(F8 영상이 선택지를 누르기 직전에 쓴다). -1이면 모두 해제.
        /// </summary>
        public void HighlightChoiceAt(int index)
        {
            for (int i = 0; i < _choiceViews.Count; i++)
                if (_choiceViews[i] != null) _choiceViews[i].SetHover(i == index);
        }

        /// <summary>전화기 선택지와 같은 모양: 상자 없이 「> 글자」, 마우스를 올리면 밝은 금빛 띠와 함께 강조된다.</summary>
        private static ChoiceHover ChoiceLine(RectTransform parent, string label, int size, UnityEngine.Events.UnityAction onClick)
        {
            var rt = Ui.Rect(parent, "Choice:" + label);
            var layout = rt.gameObject.AddComponent<LayoutElement>();
            layout.minHeight = size + 13;
            layout.preferredHeight = size + 13;
            var band = rt.gameObject.AddComponent<Image>();
            band.color = Color.clear; // 클릭 영역이자 강조 띠
            var text = Ui.Label(rt, "> " + label, size, ChoiceHover.NormalText, TextAnchor.MiddleLeft);
            Ui.Stretch(text.rectTransform, 4, 3, 4, 3);
            text.lineSpacing = 3f;
            text.margin = new Vector4(3, 2, 3, 2);
            var button = rt.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None; // 색 변화는 ChoiceHover가 맡는다.
            button.onClick.AddListener(onClick);
            var hover = rt.gameObject.AddComponent<ChoiceHover>();
            hover.Band = band;
            hover.Text = text;
            return hover;
        }

        public void CloseDialogue()
        {
            _advance = null;
            _activeChoiceActions.Clear();
            Ui.Clear(_dialogueLayer);
        }

        // ───────────────────────── 임시 도형 텍스처 ─────────────────────────

        private static Sprite Ring => _ring != null ? _ring : _ring = CircleSprite(0.70f);
        private static Sprite Disc => _disc != null ? _disc : _disc = CircleSprite(0f);

        private static Sprite CircleSprite(float inner)
        {
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2 - 1, dy = (y + 0.5f) / n * 2 - 1;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01((1f - r) * n * 0.5f) * Mathf.Clamp01((r - inner) * n * 0.5f);
                px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
        }

        /// <summary>대화창 바탕에서 진한 채로 두는 아래쪽 비율. 이름·대사는 이 안에 놓는다.</summary>
        private const float GradientSolid = 0.62f;

        /// <summary>검은 그라데이션(대화창 바탕). 전화기 아래 그라데이션처럼 아래쪽은 진한 채로 두고 그 위로 서서히 투명해진다.</summary>
        private static Texture2D Gradient
        {
            get
            {
                if (_gradient != null) return _gradient;
                const int h = 64;
                const float solid = GradientSolid, alpha = 0.96f;
                _gradient = new Texture2D(1, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < h; y++)
                    _gradient.SetPixel(0, y, new Color(0, 0, 0, alpha * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(solid, 1f, y / (h - 1f))))));
                _gradient.Apply();
                return _gradient;
            }
        }
    }
}
