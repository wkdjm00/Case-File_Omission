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
        private ClueFormat _tab = ClueFormat.Document;
        private readonly Dictionary<int, string> _drafts = new Dictionary<int, string>();
        private readonly Dictionary<int, string> _feedback = new Dictionary<int, string>();
        private int _frontFolder;

        // 사건보드를 확대해 둔 상태에서 여는 보고서 탭. 별도 전체 화면이 아니라 아래쪽 서류 띠만 겹친다.
        private RectTransform _boardTabRoot;
        private RectTransform _boardTabDragGhost;
        private ClueFormat _boardTabFormat = ClueFormat.Document;

        public ReportScreen(PlaytestGame g) => _g = g;

        private GameSession S => _g.Session;
        private FieldArt Art => _g.Art ?? new FieldArt();
        public bool IsBoardTabOpen => _boardTabRoot != null;

        public void Open()
        {
            if (_g.CaseBoard != null && _g.CaseBoard.IsOpen)
            {
                OpenBoardTab();
                return;
            }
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
        public void OpenList()
        {
            if (_g.CaseBoard != null && _g.CaseBoard.IsOpen)
            {
                OpenBoardTab();
                return;
            }
            _g.CloseWindow();
            var folders = Folders();
            if (folders.Count == 0) { _g.Toast("보고서가 없습니다."); return; }
            _frontFolder = Mathf.Clamp(_frontFolder, 0, folders.Count - 1);

            var root = Ui.Stretch(Ui.Rect(_g.WindowLayer, "Window:보고서 목록"));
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

            var close = Ui.Button(root, "닫기", () => { _g.CloseWindow(); _g.RefreshHud(); }, true, 44, new Color(0.12f, 0.10f, 0.08f, 0.95f));
            Ui.Anchor((RectTransform)close.transform, 0.90f, 0.92f, 0.98f, 0.97f);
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
            if (!front) button.onClick.AddListener(() => { _frontFolder = index; OpenList(); });
            else if (entry.Current) button.onClick.AddListener(() => { _g.CloseWindow(); Rebuild(); });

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

        // ───────── 사건보드에 올릴 단서 선택 탭 ─────────

        /// <summary>
        /// 사건보드 확대 화면을 유지하면서 아래쪽에 보고서의 단서 탭만 펼친다.
        /// 단서 그림을 위로 끌어 실제 보드 모델 위에 놓을 수 있다.
        /// </summary>
        public void OpenBoardTab()
        {
            if (_g.CaseBoard == null || !_g.CaseBoard.IsOpen)
            {
                Rebuild();
                return;
            }
            BuildBoardTab();
        }

        public void CloseBoardTab()
        {
            DestroyBoardTabVisual();
        }

        /// <summary>PlaytestGame의 공통 창 닫기 경로에서도 탭 참조가 남지 않게 한다.</summary>
        public void DestroyBoardTabVisual()
        {
            if (_boardTabRoot != null)
                UnityEngine.Object.Destroy(_boardTabRoot.gameObject);
            _boardTabRoot = null;
            _boardTabDragGhost = null;
        }

        private void BuildBoardTab()
        {
            DestroyBoardTabVisual();
            _boardTabRoot = Ui.Stretch(Ui.Rect(_g.WindowLayer, "ReportTab_OnCaseBoard"));

            // 종이 탭은 화면 아래쪽에만 있으며, 실제 사건보드는 위쪽에 계속 보인다.
            var paper = Ui.Anchor(Ui.Rect(_boardTabRoot, "ReportTabPaper"), 0.012f, 0.015f, 0.988f, 0.405f);
            var background = paper.gameObject.AddComponent<Image>();
            background.color = new Color(0.91f, 0.87f, 0.77f, 0.985f);
            background.raycastTarget = true;
            paper.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(0f, 5f);

            var title = Ui.Label(paper, "보고서", 24, Ink, TextAnchor.MiddleLeft);
            Ui.Anchor(title.rectTransform, 0.022f, 0.79f, 0.13f, 0.97f);

            DrawBoardTabLabel(paper, "기록", ClueFormat.Document, 0.15f, 0.24f);
            DrawBoardTabLabel(paper, "증언", ClueFormat.Testimony, 0.25f, 0.34f);
            DrawBoardTabLabel(paper, "물증", ClueFormat.PhysicalObject, 0.35f, 0.44f);

            var instruction = Ui.Label(paper, "단서 그림을 위쪽 사건보드로 끌어 놓기  ·  Esc로 접기", 17, InkDim, TextAnchor.MiddleRight);
            Ui.Anchor(instruction.rectTransform, 0.47f, 0.79f, 0.975f, 0.97f);

            var rule = Ui.Panel(paper, "ReportTabRule", InkDim);
            Ui.Anchor(rule, 0.02f, 0.765f, 0.98f, 0.77f);

            BuildBoardTabClues(paper);
        }

        private void DrawBoardTabLabel(RectTransform paper, string label, ClueFormat format, float x0, float x1)
        {
            bool selected = _boardTabFormat == format;
            var tab = Ui.Anchor(Ui.Rect(paper, "Tab_" + label), x0, 0.80f, x1, 0.965f);
            tab.gameObject.AddComponent<Image>().color = selected
                ? new Color(0.72f, 0.66f, 0.55f, 0.75f)
                : new Color(0f, 0f, 0f, 0f);
            var text = Ui.Label(tab, label, 18, selected ? InkRed : InkDim, TextAnchor.MiddleCenter);
            Ui.Stretch(text.rectTransform);
            var button = tab.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = tab.GetComponent<Image>();
            button.onClick.AddListener(() =>
            {
                _boardTabFormat = format;
                BuildBoardTab();
            });
        }

        private void BuildBoardTabClues(RectTransform paper)
        {
            var s = S;
            if (s == null || s.CurrentContract == null)
            {
                var none = Ui.Label(paper, "진행 중인 의뢰가 없습니다.", 18, InkDim, TextAnchor.MiddleCenter);
                Ui.Anchor(none.rectTransform, 0.04f, 0.10f, 0.96f, 0.70f);
                return;
            }

            var viewportRoot = Ui.Anchor(Ui.Rect(paper, "ClueTray"), 0.018f, 0.07f, 0.982f, 0.735f);
            var viewport = Ui.Stretch(Ui.Rect(viewportRoot, "Viewport"));
            viewport.gameObject.AddComponent<RectMask2D>();
            var viewportHit = viewport.gameObject.AddComponent<Image>();
            viewportHit.color = new Color(0f, 0f, 0f, 0f);
            viewportHit.raycastTarget = true;

            var scroll = viewportRoot.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = true;
            scroll.vertical = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 45f;
            scroll.viewport = viewport;

            var content = Ui.Rect(viewport, "Content");
            content.anchorMin = new Vector2(0f, 0f);
            content.anchorMax = new Vector2(0f, 1f);
            content.pivot = new Vector2(0f, 0.5f);
            content.anchoredPosition = Vector2.zero;

            var clues = s.Clues.GetAllClueIds(s.CurrentContract.ContractId)
                .Where(id =>
                {
                    var format = s.Clues.GetDefinition(id).Format;
                    return _boardTabFormat == ClueFormat.Document
                        ? format == ClueFormat.Document || format == ClueFormat.Recording
                        : format == _boardTabFormat;
                })
                .ToList();

            const float cardWidth = 118f;
            const float stride = 132f;
            content.sizeDelta = new Vector2(Mathf.Max(1f, 14f + clues.Count * stride), 0f);

            if (clues.Count == 0)
            {
                var empty = Ui.Label(content, "아직 이 종류의 단서가 없습니다.", 18, InkDim, TextAnchor.MiddleLeft);
                empty.rectTransform.anchorMin = empty.rectTransform.anchorMax = new Vector2(0f, 0.5f);
                empty.rectTransform.pivot = new Vector2(0f, 0.5f);
                empty.rectTransform.sizeDelta = new Vector2(400f, 52f);
                empty.rectTransform.anchoredPosition = new Vector2(12f, 0f);
            }

            for (int i = 0; i < clues.Count; i++)
            {
                string id = clues[i];
                var clueCard = Ui.Rect(content, "ClueDrag_" + id);
                clueCard.anchorMin = clueCard.anchorMax = new Vector2(0f, 0.5f);
                clueCard.pivot = new Vector2(0f, 0.5f);
                clueCard.sizeDelta = new Vector2(cardWidth, 104f);
                clueCard.anchoredPosition = new Vector2(8f + i * stride, 0f);
                clueCard.gameObject.AddComponent<Image>().color = new Color(0.98f, 0.96f, 0.9f, 1f);
                clueCard.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(1f, -2f);

                string titleText = PlaytestTexts.MaterialTitle(s, id);
                var definition = s.Clues.GetDefinition(id);
                var texture = Art.ClueImageFor(titleText, definition.Format);
                if (texture != null)
                {
                    var imageArea = Ui.Anchor(Ui.Rect(clueCard, "CluePicture"), 0.09f, 0.27f, 0.91f, 0.94f);
                    var raw = imageArea.gameObject.AddComponent<RawImage>();
                    raw.texture = texture;
                    raw.raycastTarget = false;
                    var fit = imageArea.gameObject.AddComponent<AspectRatioFitter>();
                    fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                    fit.aspectRatio = (float)texture.width / Mathf.Max(1, texture.height);
                }

                var caption = Ui.Label(clueCard, titleText, 12, Ink, TextAnchor.MiddleCenter);
                Ui.Anchor(caption.rectTransform, 0.03f, 0.035f, 0.97f, 0.27f);
                caption.enableAutoSizing = true;
                caption.fontSizeMin = 9;
                caption.fontSizeMax = 12;
                caption.textWrappingMode = TextWrappingModes.Normal;
                caption.overflowMode = TextOverflowModes.Ellipsis;

                var drag = clueCard.gameObject.AddComponent<ReportClueDrag>();
                drag.ClueId = id;
                drag.Owner = this;
            }

            scroll.content = content;
            scroll.horizontalNormalizedPosition = 0f;
        }

        public void BeginBoardTabDrag(ReportClueDrag drag, PointerEventData e)
        {
            if (_boardTabRoot == null || drag == null || S == null) return;
            if (_boardTabDragGhost != null)
                UnityEngine.Object.Destroy(_boardTabDragGhost.gameObject);

            string titleText = PlaytestTexts.MaterialTitle(S, drag.ClueId);
            var definition = S.Clues.GetDefinition(drag.ClueId);
            var texture = Art.ClueImageFor(titleText, definition.Format);

            _boardTabDragGhost = Ui.Rect(_boardTabRoot, "DraggingClue_" + drag.ClueId);
            _boardTabDragGhost.anchorMin = _boardTabDragGhost.anchorMax = new Vector2(0.5f, 0.5f);
            _boardTabDragGhost.pivot = new Vector2(0.5f, 0.5f);
            _boardTabDragGhost.sizeDelta = new Vector2(140f, 132f);
            _boardTabDragGhost.SetAsLastSibling();
            _boardTabDragGhost.gameObject.AddComponent<Image>().color = new Color(0.98f, 0.96f, 0.9f, 0.97f);
            _boardTabDragGhost.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(3f, -4f);

            if (texture != null)
            {
                var image = Ui.Anchor(Ui.Rect(_boardTabDragGhost, "Image"), 0.08f, 0.30f, 0.92f, 0.94f);
                var raw = image.gameObject.AddComponent<RawImage>();
                raw.texture = texture;
                raw.raycastTarget = false;
                var fit = image.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio = (float)texture.width / Mathf.Max(1, texture.height);
            }
            var caption = Ui.Label(_boardTabDragGhost, titleText, 12, Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(caption.rectTransform, 0.025f, 0.035f, 0.975f, 0.30f);
            caption.raycastTarget = false;
            MoveBoardTabDrag(drag, e);
        }

        public void MoveBoardTabDrag(ReportClueDrag drag, PointerEventData e)
        {
            if (_boardTabRoot == null || _boardTabDragGhost == null) return;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _boardTabRoot, e.position, null, out var local))
                _boardTabDragGhost.anchoredPosition = local;
        }

        public void EndBoardTabDrag(ReportClueDrag drag, PointerEventData e)
        {
            if (_boardTabDragGhost != null)
                UnityEngine.Object.Destroy(_boardTabDragGhost.gameObject);
            _boardTabDragGhost = null;

            if (drag == null || _g.CaseBoard == null || !_g.CaseBoard.IsOpen)
                return;

            // 보고서 종이 위나 화면 밖에 놓으면 보드에 올리지 않는다.
            if (e.position.y < Screen.height * 0.40f)
                return;

            if (_g.CaseBoard.TryAddFromReport(drag.ClueId, e.position))
                _g.Toast("단서를 사건보드에 붙였다.");
            else
                _g.Toast("단서 그림을 실제 사건보드 표면 위에 놓아야 한다.");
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
            root.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.75f);
            Sheet(Mock(root, "Cover", 60, 14, 1340, 768), art.ReportCover, CoverUv, Ui.PanelColor);

            var close = Ui.Button(root, "✕", () => { _g.CloseWindow(); _g.RefreshHud(); }, true, 40, new Color(0.12f, 0.10f, 0.08f, 0.95f), 24);
            var crt = (RectTransform)close.transform;
            Ui.Anchor(crt, 1290 / MockW, 1 - 70 / MockH, 1330 / MockW, 1 - 30 / MockH);

            if (report == null || s.CurrentContract == null)
            {
                var none = Ui.Label(root, "진행 중인 의뢰가 없습니다.", 26, Chalk, TextAnchor.MiddleCenter);
                Ui.Stretch(none.rectTransform);
                return;
            }
            s.RefreshReportUnlocks();
            var clues = s.Clues.GetAllClueIds(s.CurrentContract.ContractId);

            BuildWriting(root, s, report, clues);
            var listPaper = Sheet(Mock(root, "ClueList", 723, 112, 1157, 392), art.ReportListPaper, ListUv, TabPaper);
            BuildTabs(root);
            BuildClueTab(listPaper, s, clues);
            BuildClueDetail(root, s);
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
            var held = new HashSet<string>(clues);
            foreach (var target in s.GetReportTargets())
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
                    Ui.Line(section, "✓ " + slot.LastAnswer, 18, InkGreen);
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
                Stamp(stampRow, "제출", () =>
                {
                    var status = s.SubmitReportAnswer(index, input.text);
                    _feedback[index] = NarrativeReportJudge.Feedback(status);
                    _drafts.Remove(index);
                    _g.Log($"보고서 문단 {index + 1} 제출 → {StatusName(status)}");
                    Rebuild();
                    _g.RefreshHud();
                });
                if (_feedback.TryGetValue(index, out var fb) || slot.Status != ReportSlotStatus.Unanswered)
                    Ui.Line(section, $"[{StatusName(slot.Status)}] {fb ?? NarrativeReportJudge.Feedback(slot.Status)}", 16, InkRed);
            }
        }

        /// <summary>오른쪽 위 탭: 단서 종류(사용자 지정 2026-12-01). 고른 탭은 「단서목록_선택」, 나머지는 「단서목록_선택X」 이미지.</summary>
        private void BuildTabs(RectTransform root)
        {
            // 단서는 세 종류로 묶는다. 문서와 녹음은 모두 기록으로 표시한다.
            var kinds = new[] { ClueFormat.Document, ClueFormat.Testimony, ClueFormat.PhysicalObject };
            const float x0 = 727, width = 138, gap = 5;
            for (int i = 0; i < kinds.Length; i++)
                TabButton(root, FormatName(kinds[i]), kinds[i], x0 + i * (width + gap), x0 + i * (width + gap) + width);
        }

        private void TabButton(RectTransform root, string label, ClueFormat tab, float x0, float x1)
        {
            bool active = _tab == tab;
            // 고른 탭은 종이 쪽으로 조금 내려와 붙어 보이게 한다.
            // 탭이 단서 종이 아래쪽에 붙어 보이게 종이 테두리와 약간 겹치게 둔다.
            var rt = Mock(root, "Tab:" + label, x0, active ? 378 : 382, x1, active ? 423 : 419);
            var shadow = rt.gameObject.AddComponent<Shadow>();
            shadow.effectDistance = new Vector2(1.5f, -1.5f);
            shadow.effectColor = new Color(0, 0, 0, 0.22f);
            var tex = active ? Art.ReportItemSelected : Art.ReportItem;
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
                g.color = active ? TabPaper : TabPaperDim;
            }
            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = g;
            button.onClick.AddListener(() => { _tab = tab; Rebuild(); });
            var text = Ui.Label(rt, label, 18, active ? Ink : InkDim, TextAnchor.MiddleCenter);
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
                ClueStrip(list, Art, PlaytestTexts.MaterialTitle(s, cid), cid == _selectedClue, () => { _selectedClue = cid; Rebuild(); }, tilt);
            }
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
            InkLink(side, "▸ 버린다 (15분 · 경찰 앞이면 발각)", canAct, () =>
            {
                var r = s.DropClue(clueId);
                _g.Toast(r.Success ? "단서를 내려놓았다(보고서 기록은 남는다)." : "버릴 수 없다: " + r.Failure);
                _g.CloseWindow();
                _g.AfterStateChange();
            });
            if (s.Clues.GetDefinition(clueId).Format != ClueFormat.PhysicalObject) return;
            if (!s.IsPhysicalManipulationUnlocked) { Ui.Line(side, "조작 잠김: 최종 보고서 완성 + 첫 회의 이후", 14, InkDim); return; }
            InkLink(side, "▸ 왜곡한다 (1시간 · 성공 70%)", true, () => Attempt(clueId, ManipulationType.Distort));
            InkLink(side, "▸ 은폐한다 (1시간 · 성공 70%)", held.Count >= 2, () => Attempt(clueId, ManipulationType.Conceal));
        }

        /// <summary>종이 위 글자 버튼(상자 없음, 마우스를 올리면 붉어진다).</summary>
        private static void InkLink(RectTransform parent, string label, bool enabled, UnityEngine.Events.UnityAction onClick)
        {
            var rt = Ui.Rect(parent, "Link:" + label);
            rt.gameObject.AddComponent<LayoutElement>().minHeight = 24;
            rt.gameObject.AddComponent<Image>().color = Color.clear;
            var text = Ui.Label(rt, label, 15, Color.white, TextAnchor.MiddleLeft);
            Ui.Stretch(text.rectTransform);
            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = text;
            button.interactable = enabled;
            var colors = button.colors;
            colors.normalColor = Ink;
            colors.highlightedColor = InkRed;
            colors.pressedColor = InkRed;
            colors.selectedColor = Ink;
            colors.disabledColor = new Color(InkDim.r, InkDim.g, InkDim.b, 0.6f);
            button.colors = colors;
            button.onClick.AddListener(onClick);
        }

        /// <summary>오른쪽 아래: 펼친 노트(오른쪽 장 = 단서 상세 설명, 왼쪽 장 아래 = 출처·상태)와 그 위에 겹친 단서 사진.</summary>
        private void BuildClueDetail(RectTransform root, GameSession s)
        {
            var notebook = Sheet(Mock(root, "ClueDetail", 730, 437, 1192, 742), Art.ReportDetail, DetailUv, TabPaper);
            float nx(float x) => (x - 730) / (1192 - 730);
            float ny(float y) => 1 - (y - 437) / (742 - 437);

            var heading = Ui.Label(notebook, "단서 상세 설명", 20, InkDim, TextAnchor.MiddleLeft);
            Ui.Anchor(heading.rectTransform, nx(968), ny(478), nx(1150), ny(452));
            var detail = Ui.Scroll(Ui.Anchor(Ui.Rect(notebook, "Detail"), nx(962), ny(728), nx(1178), ny(480)), new Color(0, 0, 0, 0));
            var side = Ui.Scroll(Ui.Anchor(Ui.Rect(notebook, "Source"), nx(742), ny(730), nx(946), ny(592)), new Color(0, 0, 0, 0));

            var photo = Sheet(Mock(root, "CluePhoto", 712, 424, 916, 661), Art.ReportPhoto, PhotoUv, TabPaper);
            photo.localRotation = Quaternion.Euler(0, 0, 2f);

            if (_selectedClue == null || !s.Clues.Exists(_selectedClue))
            {
                Ui.Line(detail, "단서 목록에서 자료를 고르면 사진과 내용이 보입니다.", 17, InkDim);
                return;
            }

            var record = s.Clues.GetRecord(_selectedClue);
            var m = PlaytestTexts.FindMaterial(s, _selectedClue);
            var tex = Art.ClueImageFor(m?.Title ?? PlaytestTexts.MaterialTitle(s, _selectedClue), s.Clues.GetDefinition(_selectedClue).Format);
            if (tex != null)
            {
                // 사진 틀의 검은 칸(그림 기준 x .074~.892, 아래에서 .187~.928) 안에 단서 이미지를 넣는다.
                var holder = Ui.Anchor(Ui.Rect(photo, "Hole"), 0.09f, 0.20f, 0.88f, 0.915f);
                var pic = Ui.Stretch(Ui.Rect(holder, "Image"));
                pic.gameObject.AddComponent<RawImage>().texture = tex;
                var fit = pic.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio = (float)tex.width / tex.height;
            }
            var caption = Ui.Label(photo, PlaytestTexts.MaterialTitle(s, _selectedClue), 18, Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(caption.rectTransform, 0.08f, 0.04f, 0.92f, 0.18f);
            caption.enableAutoSizing = true;
            caption.fontSizeMin = 12;
            caption.fontSizeMax = 18;
            caption.overflowMode = TextOverflowModes.Truncate;

            Ui.Line(detail, PlaytestTexts.MaterialTitle(s, _selectedClue), 19, Ink);
            Ui.Line(detail, PlaytestTexts.MaterialBody(s, _selectedClue), 16, Ink);
            Ui.Line(side, "출처: " + PlaytestTexts.MaterialSource(s, _selectedClue), 15, InkDim);
            if (record.WorldState != ClueWorldState.HeldByPlayer) Ui.Line(side, "현장에 내려놓음(보고서 기록은 유지)", 15, InkDim);
            if (record.ConfirmedByPoliceIds.Count > 0) Ui.Line(side, "담당 경찰이 내용을 확인한 자료", 15, InkRed);
            BuildClueActions(side, s, _selectedClue);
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
            le.minHeight = le.preferredHeight = 48;
            var tex = selected ? art.ReportItemSelected : art.ReportItem;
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
                g.color = selected ? new Color(0.8f, 0.7f, 0.5f) : new Color(0.9f, 0.86f, 0.76f);
            }
            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = g;
            button.interactable = onClick != null;
            if (onClick != null) button.onClick.AddListener(onClick);
            var text = Ui.Label(rt, (selected ? "▶ " : "· ") + label, 18, selected ? InkRed : (onClick != null ? Ink : InkDim), TextAnchor.MiddleLeft);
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
        internal static void Stamp(RectTransform row, string label, UnityEngine.Events.UnityAction onClick)
        {
            var rt = Ui.Rect(row, "Stamp:" + label);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1, 0.5f);
            rt.sizeDelta = new Vector2(96, 34);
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
}
