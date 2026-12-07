using System.Collections.Generic;
using System.Linq;
using CaseFileOmission.Contracts;
using CaseFileOmission.Evidence;
using CaseFileOmission.Game;
using CaseFileOmission.Reports;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 의뢰 보고서(04 V-13·「무작위」 2026-11-12 확정). 이 의뢰에서 확보한 자료를 모두 보관·열람하고(사건보드에서 버려도 남는다),
    /// 공개된 문단마다 핵심 문장을 자연어로 써서 제출한다. 시스템이 내용 정확성과 획득 증거 충분성을 따로 검증하고,
    /// 둘 다 통과해야 완료·후속 조사 방향 공개. 수동 증거 연결 UI·단서 이름 입력은 없다. 메인 사건 타자기 보고서(UI-404)와 다른 화면이다.
    /// 배치는 사용자 UI 시안(1 보고서 목록 · 2 보고서 내용 · 3 보고서 이미지 배치, 1376×768 기준 좌표)을 따른다.
    /// </summary>
    public sealed class ReportScreen
    {
        private readonly PlaytestGame _g;
        private string _selectedClue;
        private float _clueListScrollPosition = 1f;
        private ClueFormat _tab = ClueFormat.Document;
        private readonly Dictionary<int, string> _drafts = new Dictionary<int, string>();
        private readonly Dictionary<int, string> _feedback = new Dictionary<int, string>();
        private int _frontFolder;

        // 사건보드 위에 실제 의뢰 보고서를 그대로 겹쳐 띄운다. 단서 사진을 위로 드래그하면 아래 보드 면에 놓인다.
        private RectTransform _boardTabRoot;
        private RectTransform _boardTabDragGhost;
        private Vector2 _clueImageDragStart;
        private bool _clueImageDragActive;
        private int _clueImageDragPointerId = int.MinValue;
        private bool _boardMode;
        private RectTransform _windowRoot;

        public ReportScreen(PlaytestGame g) => _g = g;

        private GameSession S => _g.Session;
        private FieldArt Art => _g.Art ?? new FieldArt();
        public bool IsOpen => _windowRoot != null;
        public bool IsBoardTabOpen => _boardMode && _boardTabRoot != null;

        /// <summary>의뢰 보고서의 열기·닫기는 키보드 Tab으로만 처리한다.</summary>
        public void CloseByTab()
        {
            if (_boardMode)
            {
                CloseBoardTab();
                return;
            }

            _g.CloseWindow();
            _g.RefreshHud();
        }

        /// <summary>공통 창 전환·닫기에서 현재 보고서 화면의 참조를 정리한다.</summary>
        public void DestroyVisual()
        {
            _windowRoot = null;
            DestroyBoardTabVisual();
        }

        public void Open()
        {
            _boardMode = _g.CaseBoard != null && _g.CaseBoard.IsOpen;
            _g.PlaySound(_g.ReportOpenSound);
            Rebuild();
        }

        /// <summary>F8 트레일러: 방금 확보한 실제 단서를 선택해 의뢰 보고서에서 내용과 이미지를 보여 준다.</summary>
        public void OpenForTrailer(string selectedClueId = null)
        {
            _boardMode = _g.CaseBoard != null && _g.CaseBoard.IsOpen;
            var clues = S?.CurrentContract != null
                ? S.Clues.GetAllClueIds(S.CurrentContract.ContractId)
                : new List<string>();

            if (!string.IsNullOrEmpty(selectedClueId) && clues.Contains(selectedClueId))
                _selectedClue = selectedClueId;
            else if (string.IsNullOrEmpty(_selectedClue) || !clues.Contains(_selectedClue))
                _selectedClue = clues.FirstOrDefault();

            if (!IsOpen) _g.PlaySound(_g.ReportOpenSound);
            Rebuild();
        }

        // 종이 위 글자색(밝은 종이라 어두운 잉크색을 쓴다).
        internal static readonly Color Ink = new Color(0.16f, 0.12f, 0.09f);
        internal static readonly Color InkDim = new Color(0.38f, 0.32f, 0.26f);
        internal static readonly Color InkRed = new Color(0.55f, 0.12f, 0.08f);
        private static readonly Color InkGreen = new Color(0.12f, 0.40f, 0.16f);
        private static readonly Color InkBlue = new Color(0.12f, 0.24f, 0.45f);
        private static readonly Color Chalk = new Color(0.86f, 0.83f, 0.74f);
        private static readonly Color ChalkDim = new Color(0.62f, 0.60f, 0.53f);
        internal static readonly Color TabPaper = new Color(0.86f, 0.82f, 0.72f);
        private static readonly Color TabPaperDim = new Color(0.66f, 0.62f, 0.53f);

        // 시안 이미지(1376×768)의 픽셀 좌표 → 화면 비율 앵커.
        private const float MockW = 1376f, MockH = 768f;

        private static RectTransform Mock(Transform parent, string name, float x0, float y0, float x1, float y1) =>
            Ui.Anchor(Ui.Rect(parent, name), x0 / MockW, 1 - y1 / MockH, x1 / MockW, 1 - y0 / MockH);

        /// <summary>투명 여백이 있는 시안 이미지에서 그림 부분(uv)만 잘라 영역에 채운다. 이미지가 없으면 대체 색.</summary>
        internal static RectTransform Sheet(RectTransform rt, Texture2D tex, Rect uv, Color fallback)
        {
            if (tex != null)
            {
                var raw = rt.gameObject.AddComponent<RawImage>();
                raw.texture = tex;
                raw.uvRect = uv;
            }
            else rt.gameObject.AddComponent<Image>().color = fallback;
            return rt;
        }

        // 각 시안 이미지의 그림 영역(알파 경계). 이미지를 바꾸면 다시 잰다.
        private static readonly Rect CoverUv = new Rect(0.037f, 0.000f, 0.940f, 0.982f);
        internal static readonly Rect WritingUv = new Rect(0.231f, 0.051f, 0.491f, 0.854f);
        private static readonly Rect ListUv = new Rect(0.056f, 0.074f, 0.889f, 0.852f);
        private static readonly Rect DetailUv = new Rect(0.135f, 0.056f, 0.751f, 0.921f);
        private static readonly Rect PhotoUv = new Rect(0.279f, 0.048f, 0.432f, 0.900f);
        private static readonly Rect FolderUv = new Rect(0.190f, 0.053f, 0.618f, 0.906f);
        private static readonly Rect StripUv = new Rect(0.087f, 0.205f, 0.826f, 0.595f);

        // ───────── 1. 보고서 목록(메인 책상의 보고서 뭉치) ─────────

        private sealed class FolderEntry
        {
            public ContractInstance Contract;
            public bool Current;
        }

        private List<FolderEntry> Folders()
        {
            var list = new List<FolderEntry>();
            if (S.CurrentContract != null) list.Add(new FolderEntry { Contract = S.CurrentContract, Current = true });
            if (S.LastContract != null && S.LastContract != S.CurrentContract) list.Add(new FolderEntry { Contract = S.LastContract });
            return list;
        }

        /// <summary>
        /// 보고서 목록: 서류철을 부채꼴로 겹쳐 놓고, 앞 서류철에 사건 번호·간략한 설명을 적는다.
        /// 뒤 서류철을 누르면 앞으로 오고, 진행 중 의뢰의 앞 서류철을 누르면 보고서가 열린다.
        /// 지난 의뢰는 기록만 보인다(보고서 데이터는 진행 중 의뢰만 남는다).
        /// </summary>
        public void OpenList(bool playSound = true)
        {
            if (_g.CaseBoard != null && _g.CaseBoard.IsOpen)
            {
                OpenBoardTab();
                return;
            }
            _boardMode = false;
            _g.CloseWindow();
            var folders = Folders();
            if (folders.Count == 0) { _g.Toast("보고서가 없습니다."); return; }
            // 책상 위 보고서 뭉치를 집어 드는 소리(서류철을 넘길 때는 넘기는 소리를 따로 낸다).
            if (playSound) _g.PlaySound(_g.ReportBundleSound);
            _frontFolder = Mathf.Clamp(_frontFolder, 0, folders.Count - 1);

            var root = Ui.Stretch(Ui.Rect(_g.WindowLayer, "Window:보고서 목록"));
            _windowRoot = root;
            root.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.75f);

            // 그림 비율(850:695) 유지. 뒤 장은 좌우로 비켜 살짝 기울인다(시안 1의 부채꼴).
            const float w = 820, h = 670;
            var order = Enumerable.Range(0, folders.Count).OrderByDescending(i => Mathf.Abs(i - _frontFolder)).ToList();
            // 실제 보고서가 하나뿐이면 빈 서류철 두 장을 뒤에 깔아 뭉치처럼 보이게 한다(장식, 내용 없음).
            if (folders.Count == 1)
            {
                Folder(root, null, -1, new Vector2(-150, 10), 6f, w, h, false);
                Folder(root, null, -1, new Vector2(150, 10), -6f, w, h, false);
            }
            foreach (int i in order)
            {
                int offset = i - _frontFolder;
                Folder(root, folders[i], i, new Vector2(offset * 230, -Mathf.Abs(offset) * 14), -offset * 5f, w, h, i == _frontFolder);
            }

        }

        private void Folder(RectTransform root, FolderEntry entry, int index, Vector2 offset, float angle, float w, float h, bool front)
        {
            var rt = Ui.Rect(root, entry == null ? "Folder:빈 서류철" : "Folder:" + entry.Contract.ContractId);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.47f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = offset;
            rt.localRotation = Quaternion.Euler(0, 0, angle);
            Sheet(rt, Art.ReportFolder, FolderUv, new Color(0.18f, 0.17f, 0.15f));
            if (!front && entry != null) rt.GetComponent<Graphic>().color = new Color(0.72f, 0.72f, 0.72f);
            if (entry == null) { rt.GetComponent<Graphic>().color = new Color(0.6f, 0.6f, 0.6f); return; }

            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = rt.GetComponent<Graphic>();
            if (!front) button.onClick.AddListener(() => { _frontFolder = index; _g.PlaySound(_g.ReportPageTurnSound); OpenList(playSound: false); });
            else if (entry.Current) button.onClick.AddListener(() => { _g.CloseWindow(); _g.PlaySound(_g.ReportOpenSound); Rebuild(); });

            var c = entry.Contract;
            // 탭(그림 오른쪽 위 꺾인 부분)에 사건 번호 약칭.
            var tab = Ui.Label(rt, $"C-{index + 1:00}", 22, Chalk, TextAnchor.MiddleCenter);
            Ui.Anchor(tab.rectTransform, 0.80f, 0.925f, 0.97f, 0.99f);

            var body = Ui.Anchor(Ui.Rect(rt, "Body"), 0.07f, 0.08f, 0.93f, 0.90f);
            Ui.Vertical(body, 10, 6);
            Ui.Line(body, $"CASE {index + 1:000} / [{PlaytestTexts.Crime(c.PoliceCrimeType)} 사건 — 경찰 분류]", 30, Chalk);
            var rule = Ui.Panel(body, "Rule", new Color(Chalk.r, Chalk.g, Chalk.b, 0.6f));
            rule.gameObject.AddComponent<LayoutElement>().preferredHeight = 2;
            Ui.Line(body, $"피해자: {PlaytestTexts.TempName(S, c.Truth.VictimId)} ({PlaytestTexts.PersonCode(c.Truth.VictimId)})", 22, Chalk);
            Ui.Line(body, $"사건 발생일: {c.IncidentDate}", 22, Chalk);
            Ui.Line(body, $"담당 경찰: {PlaytestTexts.PoliceName(c.HandlerPoliceId)}", 22, Chalk);
            if (entry.Current && S.Report != null)
            {
                var targets = S.GetReportTargets();
                int done = targets.Count(t => S.Report.GetOrAddSlot(t.Index).Status == ReportSlotStatus.Completed);
                int clues = S.Clues.GetAllClueIds(c.ContractId).Count;
                Ui.Line(body, $"보관 자료 {clues}건 · 완성 문단 {done} / {targets.Count}", 22, Chalk);
                Ui.Line(body, " ", 10);
                Ui.Line(body, front ? "▶ 눌러서 보고서 열기" : "", 22, ChalkDim);
            }
            else
            {
                Ui.Line(body, "종료된 의뢰 — 기록만 남아 있다.", 22, ChalkDim);
            }
        }

        // ───────── 사건보드에서 사용하는 기존 보고서 화면 ─────────

        /// <summary>
        /// 사건보드가 확대된 상태에서는 새 보고서 UI를 만들지 않고,
        /// 기존 보고서의 분류 탭·단서 목록·선택 단서 사진을 아래쪽에 그대로 배치한다.
        /// 선택한 단서 사진을 위쪽 사건보드로 드래그하면 보드에 배치된다.
        /// </summary>
        public void OpenBoardTab()
        {
            if (!IsOpen) _g.PlaySound(_g.ReportOpenSound);
            if (_g.CaseBoard == null || !_g.CaseBoard.IsOpen)
            {
                _boardMode = false;
                Rebuild();
                return;
            }

            _boardMode = true;
            Rebuild();
        }

        public void CloseBoardTab()
        {
            _boardMode = false;
            _g.CloseWindow();
            _g.RefreshHud();
        }

        /// <summary>PlaytestGame의 공통 창 닫기 경로에서 보드용 보고서 화면 참조도 정리한다.</summary>
        public void DestroyBoardTabVisual()
        {
            CancelClueImageDrag();
            if (_boardTabRoot != null)
                UnityEngine.Object.Destroy(_boardTabRoot.gameObject);
            _boardTabRoot = null;
        }

        public void BeginClueImageDrag(PointerEventData e)
        {
            if (!_boardMode || _boardTabRoot == null || string.IsNullOrEmpty(_selectedClue)
                || S == null || !S.Clues.Exists(_selectedClue))
                return;

            CancelClueImageDrag();
            _clueImageDragStart = e.position;
            _clueImageDragPointerId = e.pointerId;
            _clueImageDragActive = true;

            string titleText = PlaytestTexts.MaterialTitle(S, _selectedClue);
            var definition = S.Clues.GetDefinition(_selectedClue);
            var texture = Art.ClueImageFor(titleText, definition.Format);

            _boardTabDragGhost = Ui.Rect(_boardTabRoot, "DraggingReportImage_" + _selectedClue);
            _boardTabDragGhost.anchorMin = _boardTabDragGhost.anchorMax = new Vector2(0.5f, 0.5f);
            _boardTabDragGhost.pivot = new Vector2(0.5f, 0.5f);
            _boardTabDragGhost.sizeDelta = new Vector2(235f, 205f);
            _boardTabDragGhost.SetAsLastSibling();

            var paper = _boardTabDragGhost.gameObject.AddComponent<Image>();
            paper.color = new Color(0.98f, 0.96f, 0.9f, 0.98f);
            paper.raycastTarget = false;
            _boardTabDragGhost.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(3f, -4f);

            if (texture != null)
            {
                var image = Ui.Anchor(Ui.Rect(_boardTabDragGhost, "Image"), 0.08f, 0.23f, 0.92f, 0.94f);
                var raw = image.gameObject.AddComponent<RawImage>();
                raw.texture = texture;
                raw.raycastTarget = false;
                var fit = image.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio = (float)texture.width / Mathf.Max(1, texture.height);
            }

            var caption = Ui.Label(_boardTabDragGhost, titleText, 13, Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(caption.rectTransform, 0.025f, 0.025f, 0.975f, 0.23f);
            caption.raycastTarget = false;
            MoveClueImageDrag(e);
        }

        private Camera BoardTabEventCamera(PointerEventData e)
        {
            var canvas = _boardTabRoot != null ? _boardTabRoot.GetComponentInParent<Canvas>() : null;
            if (canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                return null;
            return canvas.worldCamera != null ? canvas.worldCamera : e.pressEventCamera;
        }

        public void MoveClueImageDrag(PointerEventData e)
        {
            if (!_clueImageDragActive || e.pointerId != _clueImageDragPointerId
                || _boardTabRoot == null || _boardTabDragGhost == null)
                return;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _boardTabRoot, e.position, BoardTabEventCamera(e), out var local))
                _boardTabDragGhost.anchoredPosition = local;
        }

        public void EndClueImageDrag(PointerEventData e)
        {
            if (!_clueImageDragActive || e.pointerId != _clueImageDragPointerId)
            {
                CancelClueImageDrag();
                return;
            }

            string draggedClue = _selectedClue;
            bool shouldPlace = false;
            try
            {
                MoveClueImageDrag(e);

                if (_boardMode && !string.IsNullOrEmpty(draggedClue)
                    && _g.CaseBoard != null && _g.CaseBoard.IsOpen)
                {
                    // 아래·옆으로 옮기는 동작은 보고서 안에서 읽는 동작이다.
                    // 충분히 위쪽으로 끌어 올려 보드 영역에 놓았을 때만 사건보드에 추가한다.
                    float upwardDistance = e.position.y - _clueImageDragStart.y;
                    shouldPlace = upwardDistance >= Mathf.Max(36f, Screen.height * 0.045f)
                        && e.position.y >= Screen.height * 0.52f;
                }
            }
            finally
            {
                // 성공·실패·잘못된 드롭 위치와 관계없이 놓는 순간 드래그 이미지를 해제한다.
                CancelClueImageDrag();
            }

            if (!shouldPlace) return;

            if (_g.CaseBoard.TryAddFromReport(draggedClue, e.position))
                _g.Toast("선택한 보고서 단서를 사건보드에 붙였다.");
            else
                _g.Toast("단서 이미지를 사건보드 표면 안쪽에 놓아야 한다.");
        }

        public void CancelClueImageDrag()
        {
            if (_boardTabDragGhost != null)
                UnityEngine.Object.Destroy(_boardTabDragGhost.gameObject);
            _boardTabDragGhost = null;
            _clueImageDragActive = false;
            _clueImageDragPointerId = int.MinValue;
        }

        // ───────── 2·3. 보고서 내용 ─────────

        /// <summary>
        /// 보고서 내용(시안 2·3): 가죽 커버 위 왼쪽은 보고서 작성 종이(문단별 칸), 오른쪽은 기록·증언·물증 탭,
        /// 단서 목록 종이와 스크롤 막대, 그 아래 단서 사진과 펼친 노트(단서 상세 설명).
        /// </summary>
        private void Rebuild()
        {
            _g.CloseWindow();
            var s = S;
            var art = Art;
            var report = s.Report;
            if (_tab == ClueFormat.Recording) _tab = ClueFormat.Document;

            var root = Ui.Stretch(Ui.Rect(_g.WindowLayer, "Window:의뢰 보고서"));
            _windowRoot = root;
            _boardTabRoot = _boardMode ? root : null;

            // 책상에서 여는 것과 똑같은 실제 의뢰 보고서가 사건보드 위에 겹친다.
            // 보드 전용 축약 UI를 따로 만들지 않고 기존 커버·작성지·단서 목록·사진을 그대로 사용한다.
            root.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, _boardMode ? 0.88f : 0.75f);
            Sheet(Mock(root, "Cover", 60, 14, 1340, 768), art.ReportCover, CoverUv, Ui.PanelColor);


            if (report == null || s.CurrentContract == null)
            {
                var none = Ui.Label(root, "진행 중인 의뢰가 없습니다.", 26, Chalk, TextAnchor.MiddleCenter);
                Ui.Stretch(none.rectTransform);
                return;
            }

            s.RefreshReportUnlocks();
            var clues = s.Clues.GetAllClueIds(s.CurrentContract.ContractId);

            BuildWriting(root, s, report, clues);
            var normalListPaper = Sheet(Mock(root, "ClueList", 723, 112, 1157, 392), art.ReportListPaper, ListUv, TabPaper);
            BuildTabs(root);
            BuildClueTab(normalListPaper, s, clues);
            BuildClueDetail(root, s);
        }

        /// <summary>지금 화면에 그려진 문단별 핵심 문장 입력칸과 제출 동작(F8 영상이 실제 칸에 써서 제출할 때 쓴다).</summary>
        private readonly Dictionary<int, (TMP_InputField input, UnityEngine.Events.UnityAction submit)> _paragraphInputs =
            new Dictionary<int, (TMP_InputField, UnityEngine.Events.UnityAction)>();

        /// <summary>F8 영상용: 지금 열린 보고서에서 문단 index의 입력칸과 제출 동작을 찾는다(없으면 false).</summary>
        public bool TryGetParagraphInput(int index, out TMP_InputField input, out UnityEngine.Events.UnityAction submit)
        {
            input = null;
            submit = null;
            if (!IsOpen || !_paragraphInputs.TryGetValue(index, out var entry) || entry.input == null) return false;
            input = entry.input;
            submit = entry.submit;
            return true;
        }

        /// <summary>왼쪽 보고서 종이: 제목, 사건·날짜 칸, 문단마다 테두리 칸(제목·공통 문장·보유 자료 문장·질문·핵심 문장 쓰는 줄·제출 도장).</summary>
        private void BuildWriting(RectTransform root, GameSession s, ContractReportState report, IReadOnlyCollection<string> clues)
        {
            var paper = Sheet(Mock(root, "Writing", 157, 100, 668, 748), Art.ReportWriting, WritingUv, TabPaper);
            float px(float x) => (x - 157) / (668 - 157);
            float py(float y) => 1 - (y - 100) / (748 - 100);

            var title = Ui.Label(paper, "의뢰 보고서", 34, Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(title.rectTransform, px(200), py(162), px(625), py(118));
            var underline = Ui.Panel(paper, "TitleRule", Ink);
            Ui.Anchor(underline, px(330), py(164), px(495), py(162));

            var c = s.CurrentContract;
            InkBox(paper, $"사건: {PlaytestTexts.Crime(c.PoliceCrimeType)} 사건(경찰 분류)", px(188), py(200), px(440), py(172));
            InkBox(paper, $"날짜: {c.IncidentDate}", px(450), py(200), px(640), py(172));

            var scroll = Ui.Scroll(Ui.Anchor(Ui.Rect(paper, "Paragraphs"), px(186), py(728), px(642), py(208)), new Color(0, 0, 0, 0));
            scroll.GetComponent<VerticalLayoutGroup>().spacing = 10;
            _paragraphInputs.Clear();
            var held = new HashSet<string>(clues);
            var targets = s.GetReportTargets().ToList();

            // 모든 작성 문단이 검증 완료되면 작성용 입력란을 걷어 내고,
            // 같은 종이 위에 사건 개요·확인 내용·근거 자료를 모은 완성 보고서로 바꾼다.
            if (targets.Count > 0 && targets.All(target =>
                    report.GetOrAddSlot(target.Index).Status == ReportSlotStatus.Completed))
            {
                var finished = Ui.Line(scroll, "조사 결과 보고서", 23, Ink);
                finished.fontStyle = FontStyles.Bold;
                finished.alignment = TextAlignmentOptions.Center;
                Ui.Line(scroll, $"사건: {PlaytestTexts.Crime(c.PoliceCrimeType)} 사건", 17, Ink);
                Ui.Line(scroll, $"사건 발생일: {c.IncidentDate}", 16, InkDim);
                Ui.Line(scroll, "작성 상태: 모든 항목 확인 완료", 16, InkGreen);

                foreach (var target in targets)
                {
                    var slot = report.GetOrAddSlot(target.Index);
                    var section = Ui.Rect(scroll, "FinishedSection" + target.Index);
                    Ui.Vertical(section, 5, 9);
                    Border(section, InkDim);

                    var sectionHeading = Ui.Line(section, $"{target.Category}", 21, Ink);
                    sectionHeading.fontStyle = FontStyles.Bold;
                    Ui.Line(section, target.CommonText, 17, Ink);
                    Ui.Line(section, "확인된 내용", 16, InkDim);
                    Ui.Line(section, slot.LastAnswer ?? "", 18, Ink);

                    var evidenceIds = target.EvidenceGroups
                        .SelectMany(group => group)
                        .Distinct()
                        .Where(held.Contains)
                        .ToList();
                    if (evidenceIds.Count > 0)
                    {
                        Ui.Line(section, "근거 자료", 16, InkDim);
                        foreach (var id in evidenceIds)
                            Ui.Line(section, "· " + PlaytestTexts.MaterialTitle(s, id), 15, Ink);
                    }
                }

                var completion = Ui.Line(scroll, "— 보고서 작성 완료 —", 18, InkGreen);
                completion.alignment = TextAlignmentOptions.Center;
                return;
            }

            foreach (var target in targets)
            {
                var slot = report.GetOrAddSlot(target.Index);
                var section = Ui.Rect(scroll, "Paragraph" + target.Index);
                Ui.Vertical(section, 4, 10);
                Border(section, InkDim);

                if (!slot.Unlocked)
                {
                    Ui.Line(section, $"문단 {target.Index + 1}", 22, InkDim);
                    Ui.Line(section, "잠김 — 관련 자료를 더 찾거나 앞 문단을 완성하면 열립니다.", 17, InkDim);
                    continue;
                }

                Ui.Line(section, $"문단 {target.Index + 1} · {target.Category}", 22, Ink);
                Ui.Line(section, target.CommonText, 17, Ink);
                // 조건부 문장: 이 문단의 증거 묶음에 들어 있는 자료 중 실제로 보유한 것만 보여 준다.
                foreach (var id in target.EvidenceGroups.SelectMany(g => g).Distinct().Where(held.Contains))
                    Ui.Line(section, "· " + PlaytestTexts.MaterialBody(s, id), 15, InkDim);
                Ui.Line(section, "질문: " + target.Question, 18, InkRed);

                if (slot.Status == ReportSlotStatus.Completed)
                {
                    Ui.Line(section, Ui.CheckMark + " " + slot.LastAnswer, 18, InkGreen);
                    Ui.Line(section, NarrativeReportJudge.FeedbackCorrectSupported, 15, InkDim);
                    Ui.Line(section, "다음 조사 방향: " + target.FollowUpHint, 16, InkBlue);
                    continue;
                }

                // 핵심 문장 칸·제출 버튼은 종이에 어울리게(사용자 지정 2026-12-01): 바탕 상자 없이 줄 친 종이에 잉크로 쓰고, 제출은 잉크 도장 모양.
                int index = target.Index;
                _drafts.TryGetValue(index, out var draft);
                var input = PaperInput(section, draft ?? slot.LastAnswer ?? "");
                input.onValueChanged.AddListener(v => _drafts[index] = v);
                var stampRow = Ui.Rect(section, "StampRow");
                stampRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 38;
                UnityEngine.Events.UnityAction submit = () =>
                {
                    var status = s.SubmitReportAnswer(index, input.text);
                    _feedback[index] = NarrativeReportJudge.Feedback(status);
                    _drafts.Remove(index);
                    _g.Log($"보고서 문단 {index + 1} 제출 → {StatusName(status)}");
                    Rebuild();
                    _g.RefreshHud();
                };
                Stamp(stampRow, "제출", submit);
                _paragraphInputs[index] = (input, submit);
                if (_feedback.TryGetValue(index, out var fb) || slot.Status != ReportSlotStatus.Unanswered)
                    Ui.Line(section, $"[{StatusName(slot.Status)}] {fb ?? NarrativeReportJudge.Feedback(slot.Status)}", 16, InkRed);
            }
        }

        /// <summary>오른쪽 위 탭: 단서 종류(사용자 지정 2026-12-01). 고른 탭은 「단서목록_선택」, 나머지는 「단서목록_선택X」 이미지.</summary>
        private void BuildTabs(RectTransform root)
        {
            // 기록·증언·물증 탭은 시안 위치대로 단서 목록 종이 윗변(y 112)에 붙여 둔다(사용자 시안 2026-12-04).
            var kinds = new[] { ClueFormat.Document, ClueFormat.Testimony, ClueFormat.PhysicalObject };
            const float x0 = 728f, width = 112f, gap = 6f;
            for (int i = 0; i < kinds.Length; i++)
                TabButton(root, FormatName(kinds[i]), kinds[i], x0 + i * (width + gap), x0 + i * (width + gap) + width);
        }

        private void TabButton(RectTransform root, string label, ClueFormat tab, float x0, float x1)
        {
            bool active = _tab == tab;
            // 고른 탭은 종이 쪽으로 조금 내려와 종이에 겹쳐 붙어 보이게 하고, 나머지도 종이 윗변에 닿게 둔다.
            var rt = Mock(root, "Tab:" + label, x0, active ? 80 : 84, x1, active ? 116 : 113);
            var tex = active && Art.ReportItemSelected != null ? Art.ReportItemSelected : Art.ReportItem;
            Graphic g;
            if (tex != null)
            {
                var raw = rt.gameObject.AddComponent<RawImage>();
                raw.texture = tex;
                raw.uvRect = StripUv;
                if (!active) raw.color = new Color(0.86f, 0.84f, 0.80f, 1f); // 고르지 않은 탭은 조금 어둡게
                g = raw;
            }
            else
            {
                g = rt.gameObject.AddComponent<Image>();
                g.color = active ? TabPaper : TabPaperDim;
            }
            var button = rt.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = g;
            button.onClick.AddListener(() =>
            {
                if (_tab != tab) _g.PlaySound(_g.ReportClueListSound != null ? _g.ReportClueListSound : _g.ReportPageTurnSound);
                _tab = tab;
                _clueListScrollPosition = 1f;
                Rebuild();
            });
            var text = Ui.Label(rt, label, 18, active ? Ink : InkDim, TextAnchor.MiddleCenter);
            text.fontStyle = active ? FontStyles.Bold : FontStyles.Normal;
            Ui.Stretch(text.rectTransform);
        }

        private static string FormatName(ClueFormat f) => f switch
        {
            ClueFormat.Document or ClueFormat.Recording => "기록",
            ClueFormat.Testimony => "증언",
            _ => "물증"
        };

        private RectTransform PaperScroll(RectTransform listPaper, string heading)
        {
            var title = Ui.Label(listPaper, heading, 26, Ink, TextAnchor.MiddleLeft);
            Ui.Anchor(title.rectTransform, 0.05f, 0.84f, 0.95f, 0.96f);
            var rule = Ui.Panel(listPaper, "HeadingRule", InkDim);
            Ui.Anchor(rule, 0.05f, 0.835f, 0.95f, 0.835f);
            rule.offsetMax = new Vector2(0, 2);
            var area = Ui.Anchor(Ui.Rect(listPaper, "Scroll"), 0.04f, 0.05f, 0.96f, 0.82f);
            var content = Ui.Scroll(area, new Color(0, 0, 0, 0));
            ScrollBar((RectTransform)listPaper.parent, area, 1178, 160, 1190, 340);
            return content;
        }

        /// <summary>목록 종이 오른쪽 바깥의 세로 스크롤 막대(시안 위치).</summary>
        private static void ScrollBar(RectTransform root, RectTransform scrollArea, float x0, float y0, float x1, float y1)
        {
            var track = Mock(root, "ScrollTrack", x0, y0, x1, y1);
            track.gameObject.AddComponent<Image>().color = new Color(0.15f, 0.13f, 0.11f, 0.7f);
            var area = Ui.Stretch(Ui.Rect(track, "HandleArea"));
            var handle = Ui.Stretch(Ui.Rect(area, "Handle"));
            var hi = handle.gameObject.AddComponent<Image>();
            hi.color = new Color(0.90f, 0.88f, 0.82f, 0.95f);
            var bar = track.gameObject.AddComponent<Scrollbar>();
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.handleRect = handle;
            bar.targetGraphic = hi;
            var sr = scrollArea.GetComponent<ScrollRect>();
            sr.verticalScrollbar = bar;
            // 목록이 종이보다 길 때만 막대가 보인다.
            sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        }

        private void BuildClueTab(RectTransform listPaper, GameSession s, IReadOnlyCollection<string> clues)
        {
            var list = PaperScroll(listPaper, $"단서 목록 — {FormatName(_tab)}");
            var shown = clues.Where(id =>
            {
                var format = s.Clues.GetDefinition(id).Format;
                return _tab == ClueFormat.Document
                    ? format == ClueFormat.Document || format == ClueFormat.Recording
                    : format == _tab;
            }).ToList();
            if (shown.Count == 0) Ui.Line(list, "(이 종류의 단서는 아직 없음 — 현장에서 조사·대화·엿듣기로 얻습니다)", 17, InkDim);
            int noteIndex = 0;
            foreach (var id in shown)
            {
                string cid = id;
                float tilt = noteIndex++ % 2 == 0 ? -0.25f : 0.25f;
                ClueStrip(list, Art, PlaytestTexts.MaterialTitle(s, cid), cid == _selectedClue, () =>
                {
                    var scroll = list.GetComponentInParent<ScrollRect>();
                    if (scroll != null)
                        _clueListScrollPosition = scroll.verticalNormalizedPosition;
                    if (_selectedClue != cid) _g.PlaySound(_g.ReportClueSelectSound);
                    _selectedClue = cid;
                    Rebuild();
                }, tilt);
            }

            // 단서 선택 뒤 화면을 다시 그려도 목록이 맨 위로 튀지 않도록 스크롤 위치를 유지한다.
            var listScroll = list.GetComponentInParent<ScrollRect>();
            if (listScroll != null)
                listScroll.verticalNormalizedPosition = _clueListScrollPosition;
        }

        /// <summary>
        /// 고른 단서에 할 수 있는 일(노트 왼쪽 장 아래 글자 버튼). 탭 자리가 단서 종류로 바뀌어 버리기·조작을 여기로 옮겼다(임시 자리).
        /// 06 §8 단서 버리기(15분, 지금 있는 방에 남음, 보고서 기록 유지) / 물리적 증거 왜곡·은폐(성공 70%, 1시간).
        /// </summary>
        private void BuildClueActions(RectTransform side, GameSession s, string clueId)
        {
            if (s.State.CurrentPhase != Core.GamePhase.Investigation) return;
            var held = s.Clues.GetHeldByPlayerClueIds(s.CurrentContract.ContractId);
            if (!held.Contains(clueId)) return;
            bool canAct = !s.State.IsTimeBlockEnded;
            InkLink(side, Ui.ArrowMark + " 버린다 (15분 · 경찰 앞이면 발각)", canAct, () =>
            {
                var r = s.DropClue(clueId);
                _g.Toast(r.Success ? "단서를 내려놓았다(보고서 기록은 남는다)." : "버릴 수 없다: " + r.Failure);
                _g.CloseWindow();
                _g.AfterStateChange();
            });
            if (s.Clues.GetDefinition(clueId).Format != ClueFormat.PhysicalObject) return;
            if (!s.IsPhysicalManipulationUnlocked) { Ui.Line(side, "조작 잠김: 최종 보고서 완성 + 첫 회의 이후", 14, InkDim); return; }
            InkLink(side, Ui.ArrowMark + " 왜곡한다 (1시간 · 성공 70%)", true, () => Attempt(clueId, ManipulationType.Distort));
            InkLink(side, Ui.ArrowMark + " 은폐한다 (1시간 · 성공 70%)", held.Count >= 2, () => Attempt(clueId, ManipulationType.Conceal));
        }

        /// <summary>종이 위 글자 버튼. 글자색은 상태와 관계없이 잉크색으로 고정하고, 비활성 상태만 옅게 표시한다.</summary>
        private static void InkLink(RectTransform parent, string label, bool enabled, UnityEngine.Events.UnityAction onClick)
        {
            var rt = Ui.Rect(parent, "Link:" + label);
            rt.gameObject.AddComponent<LayoutElement>().minHeight = 24;
            var hit = rt.gameObject.AddComponent<Image>();
            hit.color = Color.clear;

            var text = Ui.Label(rt, label, 15, enabled ? Ink : InkDim, TextAnchor.MiddleLeft);
            Ui.Stretch(text.rectTransform);

            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = hit;
            button.transition = Selectable.Transition.None;
            button.interactable = enabled;
            if (onClick != null)
                button.onClick.AddListener(onClick);
        }

        /// <summary>오른쪽 아래: 펼친 노트(오른쪽 장 = 단서 상세 설명, 왼쪽 장 아래 = 출처·상태)와 그 위에 겹친 단서 사진.</summary>
        private void BuildClueDetail(RectTransform root, GameSession s)
        {
            // 사건보드 모드에서는 이전에 사용하던 하단 배치로 되돌린다.
            // 단서 상세 설명은 아래쪽 넓은 노트, 단서 사진은 그 왼쪽에 배치한다.
            if (_boardMode)
            {
                var notebook = Sheet(Mock(root, "ClueDetail", 535, 530, 1340, 754), Art.ReportDetail, DetailUv, TabPaper);
                var photo = Sheet(Mock(root, "CluePhoto", 550, 542, 800, 742), Art.ReportPhoto, PhotoUv, TabPaper);
                photo.localRotation = Quaternion.Euler(0, 0, 1.5f);

                var heading = Ui.Label(notebook, "단서 상세 설명", 20, InkDim, TextAnchor.MiddleLeft);
                Ui.Anchor(heading.rectTransform, 0.35f, 0.82f, 0.96f, 0.97f);
                var detail = Ui.Scroll(Ui.Anchor(Ui.Rect(notebook, "Detail"),
                    0.35f, 0.06f, 0.96f, 0.80f), new Color(0, 0, 0, 0));

                var drag = photo.gameObject.AddComponent<ReportClueImageDrag>();
                drag.Owner = this;

                if (_selectedClue == null || !s.Clues.Exists(_selectedClue))
                {
                    Ui.Line(detail, "단서 목록에서 자료를 고르면 사진과 상세 내용이 여기에 펼쳐집니다.", 17, InkDim);
                    return;
                }

                var record = s.Clues.GetRecord(_selectedClue);
                var material = PlaytestTexts.FindMaterial(s, _selectedClue);
                var texture = Art.ClueImageFor(
                    material?.Title ?? PlaytestTexts.MaterialTitle(s, _selectedClue),
                    s.Clues.GetDefinition(_selectedClue).Format);
                if (texture != null)
                {
                    var holder = Ui.Anchor(Ui.Rect(photo, "Hole"), 0.07f, 0.18f, 0.93f, 0.94f);
                    var pic = Ui.Stretch(Ui.Rect(holder, "Image"));
                    var raw = pic.gameObject.AddComponent<RawImage>();
                    raw.texture = texture;
                    raw.raycastTarget = false;
                    var fit = pic.gameObject.AddComponent<AspectRatioFitter>();
                    fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                    fit.aspectRatio = (float)texture.width / Mathf.Max(1, texture.height);
                }

                var caption = Ui.Label(photo, PlaytestTexts.MaterialTitle(s, _selectedClue), 15, Ink, TextAnchor.MiddleCenter);
                Ui.Anchor(caption.rectTransform, 0.05f, 0.015f, 0.95f, 0.19f);
                caption.enableAutoSizing = true;
                caption.fontSizeMin = 10;
                caption.fontSizeMax = 15;
                caption.overflowMode = TextOverflowModes.Ellipsis;

                Ui.Line(detail, PlaytestTexts.MaterialTitle(s, _selectedClue), 19, Ink);
                Ui.Line(detail, BuildMaterialDetails(s, _selectedClue), 16, Ink);
                Ui.Line(detail, "사진을 위쪽 사건보드로 드래그하면 해당 위치에 붙습니다.", 14, InkDim);
                if (record.WorldState != ClueWorldState.HeldByPlayer)
                    Ui.Line(detail, "현장에 내려놓음(보고서 기록은 유지)", 15, InkDim);
                if (record.ConfirmedByPoliceIds.Count > 0)
                    Ui.Line(detail, "담당 경찰이 내용을 확인한 자료", 15, InkDim);
                BuildClueActions(detail, s, _selectedClue);
                return;
            }

            // 일반 보고서 화면: 시안 위치(사용자 시안 2026-12-04). 펼친 노트는 단서 목록 아래(730~1192),
            // 오른쪽 장 = 단서 상세 설명, 왼쪽 장 아래(사진 밑) = 출처·상태·행동 버튼.
            var normalNotebook = Sheet(Mock(root, "ClueDetail", 730, 437, 1192, 742), Art.ReportDetail, DetailUv, TabPaper);
            float nx(float x) => (x - 730) / (1192 - 730);
            float ny(float y) => 1 - (y - 437) / (742 - 437);
            var normalHeading = Ui.Label(normalNotebook, "단서 상세 설명", 20, InkDim, TextAnchor.MiddleLeft);
            Ui.Anchor(normalHeading.rectTransform, nx(968), ny(478), nx(1150), ny(452));
            var normalDetail = Ui.Scroll(Ui.Anchor(Ui.Rect(normalNotebook, "Detail"), nx(962), ny(728), nx(1178), ny(480)), new Color(0, 0, 0, 0));
            var normalSide = Ui.Scroll(Ui.Anchor(Ui.Rect(normalNotebook, "Source"), nx(742), ny(730), nx(946), ny(592)), new Color(0, 0, 0, 0));

            var normalPhoto = Sheet(Mock(root, "CluePhoto", 712, 345, 916, 582), Art.ReportPhoto, PhotoUv, TabPaper);
            normalPhoto.localRotation = Quaternion.Euler(0, 0, 2f);

            if (_selectedClue == null || !s.Clues.Exists(_selectedClue))
            {
                Ui.Line(normalDetail, "단서 목록에서 자료를 고르면 큰 사진과 상세 내용이 보입니다.", 17, InkDim);
                return;
            }

            var normalRecord = s.Clues.GetRecord(_selectedClue);
            var normalMaterial = PlaytestTexts.FindMaterial(s, _selectedClue);
            var clueTexture = Art.ClueImageFor(
                normalMaterial?.Title ?? PlaytestTexts.MaterialTitle(s, _selectedClue),
                s.Clues.GetDefinition(_selectedClue).Format);
            if (clueTexture != null)
            {
                var holder = Ui.Anchor(Ui.Rect(normalPhoto, "Hole"), 0.09f, 0.20f, 0.88f, 0.915f);
                var picture = Ui.Stretch(Ui.Rect(holder, "Image"));
                var raw = picture.gameObject.AddComponent<RawImage>();
                raw.texture = clueTexture;
                raw.raycastTarget = false;
                var fit = picture.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio = (float)clueTexture.width / Mathf.Max(1, clueTexture.height);
            }
            var normalCaption = Ui.Label(normalPhoto, PlaytestTexts.MaterialTitle(s, _selectedClue), 18, Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(normalCaption.rectTransform, 0.08f, 0.04f, 0.92f, 0.18f);
            normalCaption.enableAutoSizing = true;
            normalCaption.fontSizeMin = 12;
            normalCaption.fontSizeMax = 18;
            normalCaption.overflowMode = TextOverflowModes.Truncate;

            Ui.Line(normalDetail, PlaytestTexts.MaterialTitle(s, _selectedClue), 19, Ink);
            Ui.Line(normalDetail, BuildMaterialDetails(s, _selectedClue), 16, Ink);
            if (normalRecord.WorldState != ClueWorldState.HeldByPlayer)
                Ui.Line(normalSide, "현장에 내려놓음(보고서 기록은 유지)", 15, InkDim);
            if (normalRecord.ConfirmedByPoliceIds.Count > 0)
                Ui.Line(normalSide, "담당 경찰이 내용을 확인한 자료", 15, InkDim);
            BuildClueActions(normalSide, s, _selectedClue);
        }

        /// <summary>단서 화면에 표시되는 원문과 획득 정보를 모은다. 내부 추론용 진실 메모는 노출하지 않는다.</summary>
        private static string BuildMaterialDetails(GameSession s, string clueId)
        {
            var lines = new List<string>();
            var body = PlaytestTexts.MaterialBody(s, clueId);
            if (!string.IsNullOrWhiteSpace(body))
                lines.Add(body);

            var definition = s.Clues.GetDefinition(clueId);
            void AddIfNew(string label, string value)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                if (lines.Any(x => string.Equals(x, value, System.StringComparison.Ordinal))) return;
                lines.Add(string.IsNullOrWhiteSpace(label) ? value : label + value);
            }

            AddIfNew("", definition.DisplayedContent);

            // SourceDescription / AcquisitionCondition은 자료 생성 과정의 내부 ID와 조건 문자열이다.
            // 플레이어에게 표시하지 않는다. 아래 MaterialSource와 시각·장소·인물 정보만 한국어로 표시한다.
            var material = PlaytestTexts.FindMaterial(s, clueId);
            if (material != null)
            {
                AddIfNew("획득 경로: ", PlaytestTexts.MaterialSource(s, clueId));
                if (material.AboutMinute >= 0)
                    AddIfNew("관련 시각: ", PlaytestTexts.Clock(material.AboutMinute));
                if (!string.IsNullOrEmpty(material.AboutRoomId))
                    AddIfNew("관련 장소: ", PlaytestTexts.Room(material.AboutRoomId));
                if (!string.IsNullOrEmpty(material.RoomId) && material.RoomId != material.AboutRoomId)
                    AddIfNew("확보 장소: ", PlaytestTexts.Room(material.RoomId));
                if (!string.IsNullOrEmpty(material.SourceNpcId))
                    AddIfNew("출처 인물: ", PlaytestTexts.TempName(s, material.SourceNpcId));
                if (!string.IsNullOrEmpty(material.SubjectNpcId))
                    AddIfNew("관련 인물: ", PlaytestTexts.TempName(s, material.SubjectNpcId));
            }

            return string.Join("\n\n", lines.Distinct());
        }

        /// <summary>단서 목록의 한 줄: 선택/미선택 종이 띠 이미지 위에 자료 이름. onClick이 null이면 누를 수 없다.</summary>
        private static void ClueStrip(Transform parent, FieldArt art, string label, bool selected, UnityEngine.Events.UnityAction onClick, float tiltDegrees)
        {
            var rt = Ui.Rect(parent, "Clue:" + label);
            rt.localRotation = Quaternion.Euler(0, 0, tiltDegrees);
            var shadow = rt.gameObject.AddComponent<Shadow>();
            shadow.effectDistance = new Vector2(1.2f, -1.4f);
            shadow.effectColor = new Color(0, 0, 0, 0.18f);
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = le.preferredHeight = selected ? 52 : 48;
            var tex = art.ReportItem;
            Graphic g;
            if (tex != null)
            {
                var raw = rt.gameObject.AddComponent<RawImage>();
                raw.texture = tex;
                raw.uvRect = StripUv;
                g = raw;
            }
            else
            {
                g = rt.gameObject.AddComponent<Image>();
                g.color = new Color(0.9f, 0.86f, 0.76f);
            }
            var button = rt.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = g;
            button.interactable = onClick != null;
            if (onClick != null) button.onClick.AddListener(onClick);
            var text = Ui.Label(rt, (selected ? "• " : "  ") + label, 18, onClick != null ? Ink : InkDim, TextAnchor.MiddleLeft);
            text.fontStyle = selected ? FontStyles.Bold : FontStyles.Normal;
            Ui.Stretch(text.rectTransform, 18, 2, 12, 2);
        }

        /// <summary>핵심 문장 쓰는 곳: 바탕 상자 없이 종이 위 연한 밑줄 3줄, 글자는 잉크색.</summary>
        private static TMP_InputField PaperInput(RectTransform parent, string value)
        {
            const float lineHeight = 26f;
            var input = Ui.Input(parent, "여기에 핵심 문장을 쓴다…", value, true, lineHeight * 3 + 6);
            input.GetComponent<Image>().color = new Color(0, 0, 0, 0.001f); // 클릭 영역만
            input.textComponent.color = Ink;
            input.pointSize = 18;
            var ph = (TMP_Text)input.placeholder;
            ph.color = new Color(InkDim.r, InkDim.g, InkDim.b, 0.7f);
            ph.fontSize = 18;
            ph.fontStyle = FontStyles.Italic;
            input.caretColor = Ink;
            input.selectionColor = new Color(0.55f, 0.12f, 0.08f, 0.25f);
            var rt = (RectTransform)input.transform;
            for (int i = 1; i <= 3; i++)
            {
                var rule = Ui.Panel(rt, "Rule", new Color(InkDim.r, InkDim.g, InkDim.b, 0.45f));
                rule.anchorMin = new Vector2(0, 1);
                rule.anchorMax = new Vector2(1, 1);
                rule.offsetMin = new Vector2(4, -i * lineHeight - 4);
                rule.offsetMax = new Vector2(-4, -i * lineHeight - 3);
                rule.GetComponent<Image>().raycastTarget = false;
                rule.SetAsFirstSibling();
            }
            return input;
        }

        /// <summary>제출 도장: 오른쪽 끝의 붉은 잉크 테두리 글자(살짝 기울임). 마우스를 올리면 진해진다.</summary>
        internal static void Stamp(RectTransform row, string label, UnityEngine.Events.UnityAction onClick, float width = 96f)
        {
            var rt = Ui.Rect(row, "Stamp:" + label);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1, 0.5f);
            rt.sizeDelta = new Vector2(width, 34);
            rt.anchoredPosition = new Vector2(-6, 0);
            rt.localRotation = Quaternion.Euler(0, 0, 4f);
            var hit = rt.gameObject.AddComponent<Image>();
            hit.color = new Color(InkRed.r, InkRed.g, InkRed.b, 0.20f);
            var border = Ui.Stretch(Ui.Rect(rt, "Border"));
            Border(border, InkRed);
            Border(Ui.Stretch(Ui.Rect(rt, "Inner"), 3, 3, 3, 3), new Color(InkRed.r, InkRed.g, InkRed.b, 0.6f));
            var text = Ui.Label(rt, label, 20, InkRed, TextAnchor.MiddleCenter);
            text.fontStyle = FontStyles.Bold;
            Ui.Stretch(text.rectTransform);
            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = hit;
            var colors = button.colors;
            // 바탕 붉은기: 평소 옅게(0.2×0.3), 올리면 진하게(0.2×1).
            colors.normalColor = new Color(1, 1, 1, 0.3f);
            colors.highlightedColor = Color.white;
            colors.pressedColor = Color.white;
            colors.selectedColor = colors.normalColor;
            button.colors = colors;
            button.onClick.AddListener(onClick);
        }

        /// <summary>잉크 테두리 칸 + 안쪽 글자(사건·날짜 칸).</summary>
        private static void InkBox(RectTransform parent, string text, float x0, float y0, float x1, float y1)
        {
            var box = Ui.Anchor(Ui.Rect(parent, "Box"), x0, y0, x1, y1);
            Border(box, InkDim);
            var t = Ui.Label(box, text, 17, Ink, TextAnchor.MiddleLeft);
            Ui.Stretch(t.rectTransform, 8, 0, 6, 0);
            t.enableAutoSizing = true;
            t.fontSizeMin = 11;
            t.fontSizeMax = 17;
            t.overflowMode = TextOverflowModes.Truncate;
        }

        /// <summary>얇은 잉크 테두리(레이아웃 계산에서 빠진다).</summary>
        internal static void Border(RectTransform target, Color color)
        {
            void Edge(Vector2 min, Vector2 max, Vector2 offMin, Vector2 offMax)
            {
                var e = Ui.Panel(target, "Border", color);
                e.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                e.anchorMin = min;
                e.anchorMax = max;
                e.offsetMin = offMin;
                e.offsetMax = offMax;
                e.GetComponent<Image>().raycastTarget = false;
            }
            Edge(new Vector2(0, 1), Vector2.one, new Vector2(0, -1.5f), Vector2.zero);
            Edge(Vector2.zero, new Vector2(1, 0), Vector2.zero, new Vector2(0, 1.5f));
            Edge(Vector2.zero, new Vector2(0, 1), Vector2.zero, new Vector2(1.5f, 0));
            Edge(new Vector2(1, 0), Vector2.one, new Vector2(-1.5f, 0), Vector2.zero);
        }

        public static string StatusName(ReportSlotStatus s) => s switch
        {
            ReportSlotStatus.Completed => "완료",
            ReportSlotStatus.CorrectUnsupported => "근거 부족",
            ReportSlotStatus.Partial => "일부만 맞음",
            ReportSlotStatus.Incorrect => "오답",
            ReportSlotStatus.NeedsClarification => "의미 불명확",
            ReportSlotStatus.AnswerPending => "판정 보류",
            _ => "미작성"
        };

        private void Attempt(string clueId, ManipulationType type)
        {
            var outcome = S.AttemptPhysicalManipulation(clueId, type);
            _g.Toast("조작 결과: " + outcome.Outcome);
            _g.CloseWindow();
            _g.AfterStateChange();
        }
    }

    /// <summary>목록 행은 클릭만 처리하고, 선택된 큰 단서 사진에서 드래그를 시작할 때만 사건보드로 옮긴다.</summary>
    public sealed class ReportClueImageDrag : MonoBehaviour,
        IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerUpHandler, ICancelHandler
    {
        public ReportScreen Owner;

        public void OnBeginDrag(PointerEventData e)
        {
            if (Owner != null) Owner.BeginClueImageDrag(e);
        }

        public void OnDrag(PointerEventData e)
        {
            if (Owner != null) Owner.MoveClueImageDrag(e);
        }

        public void OnEndDrag(PointerEventData e)
        {
            if (Owner != null) Owner.EndClueImageDrag(e);
        }

        // 드래그 임계값에 도달하지 않은 클릭이나 취소 입력도 상태를 남기지 않는다.
        public void OnPointerUp(PointerEventData e)
        {
            if (Owner != null) Owner.CancelClueImageDrag();
        }

        public void OnCancel(BaseEventData e)
        {
            if (Owner != null) Owner.CancelClueImageDrag();
        }

        private void OnDisable()
        {
            if (Owner != null) Owner.CancelClueImageDrag();
        }
    }
}
