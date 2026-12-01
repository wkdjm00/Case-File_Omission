using System;
using System.Linq;
using CaseFileOmission.Game;
using CaseFileOmission.Reports;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>보드 위 자료 카드 드래그·클릭. 놓은 위치를 화면에 알려 주기만 하고 판정은 하지 않는다.</summary>
    public sealed class BoardCardDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler
    {
        public string ItemId;
        public Action<BoardCardDrag, PointerEventData> Dropped;
        public Action<BoardCardDrag> Clicked;
        private bool _dragging;

        public void OnBeginDrag(PointerEventData e)
        {
            _dragging = true;
            transform.SetAsLastSibling();
        }

        public void OnDrag(PointerEventData e)
        {
            var rt = (RectTransform)transform;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)rt.parent, e.position, e.pressEventCamera, out var local))
                rt.anchoredPosition = local;
        }

        public void OnEndDrag(PointerEventData e)
        {
            _dragging = false;
            Dropped?.Invoke(this, e);
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (!_dragging && !e.dragging) Clicked?.Invoke(this);
        }
    }

    /// <summary>
    /// UI-003 사건보드(09 2026-11-13 계약). 코르크판(화면 전체가 아님) + 아래쪽 폐기 영역 + 중앙 메모.
    /// 자료를 끌어 옮기고, 아래로 끌어 버리고(보고서 원본 유지), 두 자료를 직접 골라 붉은 선으로 잇는다.
    /// 상태는 <see cref="CaseBoardState"/>(저장 대상)에 있고 이 화면은 그 상태를 그리기만 한다.
    /// </summary>
    public sealed class CaseBoardScreen
    {
        private readonly PlaytestGame _g;
        private RectTransform _boardArea, _discardZone;
        private string _selected, _linkFrom;
        private bool _linkMode;

        public CaseBoardScreen(PlaytestGame g) => _g = g;

        private GameSession S => _g.Session;

        public void Open() => Rebuild();

        private void Rebuild()
        {
            _g.CloseWindow();
            var s = S;
            var board = s.GetCaseBoard();
            var body = Ui.Window(_g.WindowLayer, "사건보드", () => { _g.CloseWindow(); _g.RefreshHud(); }, out _);
            if (board == null) { Ui.Line(body, "진행 중인 의뢰가 없습니다."); return; }

            // 코르크판(메인화면 사건보드와 같은 재질 그림)과 아래쪽 폐기 영역
            var art = _g.Art ?? new FieldArt();
            _boardArea = Ui.Anchor(Ui.Panel(body, "Cork", new Color(0.62f, 0.45f, 0.28f)), 0, 0.17f, 0.74f, 1);
            if (art.CaseBoardCork != null)
            {
                var cork = Ui.Stretch(Ui.Rect(_boardArea, "CorkTexture")).gameObject.AddComponent<RawImage>();
                cork.texture = art.CaseBoardCork;
                cork.raycastTarget = false; // 판 그림에 나무 틀이 들어 있어 반복하지 않고 한 장으로 깐다
            }
            _discardZone = Ui.Anchor(Ui.Panel(body, "DiscardZone", new Color(0.12f, 0.1f, 0.09f)), 0, 0, 0.74f, 0.15f);
            var dz = Ui.Label(_discardZone, "아래쪽 여백 — 자료를 여기로 끌어 내리면 보드에서 떼어 버립니다(보고서 원본은 남음)", 18, Ui.DimTextColor, TextAnchor.MiddleCenter);
            Ui.Stretch(dz.rectTransform);

            var lines = Ui.Stretch(Ui.Rect(_boardArea, "Lines"));
            var cards = Ui.Stretch(Ui.Rect(_boardArea, "Cards"));

            // 중앙 메모(연결선이 있을 때만)
            if (board.IsMemoVisible)
            {
                var memo = Ui.Anchor(Ui.Panel(_boardArea, "CenterMemo", new Color(0.98f, 0.93f, 0.55f)),
                    CaseBoardState.MemoMinX, CaseBoardState.MemoMinY, CaseBoardState.MemoMaxX, CaseBoardState.MemoMaxY);
                var t = Ui.Label(memo, "중앙 메모 — 내가 이은 관계\n" + string.Join("\n", board.BuildMemoLines(id => ShortTitle(id))), 15, new Color(0.15f, 0.12f, 0.1f));
                Ui.Stretch(t.rectTransform, 8, 6, 8, 6);
            }

            Canvas.ForceUpdateCanvases();
            var size = _boardArea.rect.size;

            // 붉은 실: 두 자료를 꽂은 압정 머리끼리 잇는다(사용자 지정 2026-12-01). 실 위를 누르면 연결을 지운다.
            foreach (var link in board.Links)
            {
                var pa = PinPosition(board.Get(link.ItemA), size);
                var pb = PinPosition(board.Get(link.ItemB), size);
                var line = Ui.Rect(lines, $"Link_{link.ItemA}_{link.ItemB}");
                line.anchorMin = line.anchorMax = new Vector2(0.5f, 0.5f);
                line.sizeDelta = new Vector2(Vector2.Distance(pa, pb), 4f);
                line.anchoredPosition = (pa + pb) * 0.5f;
                line.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(pb.y - pa.y, pb.x - pa.x) * Mathf.Rad2Deg);
                var img = line.gameObject.AddComponent<Image>();
                img.color = new Color(0.72f, 0.04f, 0.04f, 0.95f);
                line.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(2, -3); // 판에서 살짝 떠 있는 실
                var btn = line.gameObject.AddComponent<Button>();
                string la = link.ItemA, lb = link.ItemB;
                btn.onClick.AddListener(() => { board.Disconnect(la, lb); Rebuild(); });
            }

            var pins = Ui.Stretch(Ui.Rect(_boardArea, "Pins")); // 실보다 위에 압정이 보이게
            foreach (var item in board.VisibleItems)
            {
                var card = PaperNote(cards, item, art);
                var drag = card.gameObject.AddComponent<BoardCardDrag>();
                drag.ItemId = item.ItemId;
                drag.Dropped = OnDropped;
                drag.Clicked = OnClicked;

                // 압정: 종이 위쪽 가운데에 꽂는다. 실 끝도 이 자리.
                var pin = Ui.Rect(pins, "Pin_" + item.ItemId);
                pin.anchorMin = pin.anchorMax = new Vector2(0.5f, 0.5f);
                pin.pivot = new Vector2(0.5f, 0.18f); // 그림의 바늘 끝 근처를 꽂힌 자리로
                pin.sizeDelta = new Vector2(46, 46);
                pin.anchoredPosition = PinPosition(item, size);
                if (art.CaseBoardPin != null)
                {
                    var ri = pin.gameObject.AddComponent<RawImage>();
                    ri.texture = art.CaseBoardPin;
                    ri.raycastTarget = false;
                }
                else
                {
                    var dot = pin.gameObject.AddComponent<Image>();
                    dot.color = new Color(0.75f, 0.1f, 0.08f);
                    dot.raycastTarget = false;
                }
            }

            BuildSide(Ui.Anchor(Ui.Rect(body, "Side"), 0.75f, 0, 1, 1), board);
        }

        private void BuildSide(RectTransform side, CaseBoardState board)
        {
            var s = S;
            var content = Ui.Scroll(side);
            Ui.Button(content, _linkMode ? "연결 모드: 켜짐 (자료 두 개를 차례로 클릭)" : "연결 모드: 꺼짐", () => { _linkMode = !_linkMode; _linkFrom = null; Rebuild(); },
                true, 46, _linkMode ? Ui.AccentColor : (Color?)null, 17);
            Ui.Line(content, "붉은 선을 클릭하면 연결을 지웁니다. 연결은 내 추론일 뿐, 진실을 보증하지 않습니다.", 15, Ui.DimTextColor);

            if (_selected != null && board.Get(_selected) != null && !board.Get(_selected).BoardDecorationOnly)
            {
                Ui.Line(content, "선택한 자료", 19);
                Ui.Line(content, PlaytestTexts.MaterialTitle(s, _selected), 18);
                Ui.Line(content, PlaytestTexts.MaterialBody(s, _selected), 17);
                Ui.Line(content, "출처: " + PlaytestTexts.MaterialSource(s, _selected), 15, Ui.DimTextColor);
            }
            else if (_selected != null)
                Ui.Line(content, "관련 없는 메모지다. (장식 — 증거 아님)", 17, Ui.DimTextColor);

            Ui.Line(content, "보고서에 남아 있는 뗀 자료", 19);
            var removed = board.Items.Where(i => !i.OnBoard && !i.BoardDecorationOnly).ToList();
            if (removed.Count == 0) Ui.Line(content, "(없음)", 16, Ui.DimTextColor);
            foreach (var item in removed)
            {
                string id = item.ItemId;
                Ui.Button(content, "다시 붙이기: " + ShortTitle(id), () => { board.Restore(id); Rebuild(); }, true, 40, null, 15);
            }
        }

        private void OnClicked(BoardCardDrag card)
        {
            var board = S.GetCaseBoard();
            if (_linkMode)
            {
                if (_linkFrom == null) _linkFrom = card.ItemId;
                else
                {
                    if (!board.Connect(_linkFrom, card.ItemId)) _g.Toast("연결할 수 없습니다(같은 자료·이미 연결됨·장식 메모지).");
                    _linkFrom = null;
                }
            }
            _selected = card.ItemId;
            Rebuild();
        }

        private void OnDropped(BoardCardDrag card, PointerEventData e)
        {
            var board = S.GetCaseBoard();
            if (RectTransformUtility.RectangleContainsScreenPoint(_discardZone, e.position, e.pressEventCamera))
            {
                board.Discard(card.ItemId);
                if (_selected == card.ItemId) _selected = null;
            }
            else if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_boardArea, e.position, e.pressEventCamera, out var local))
            {
                var r = _boardArea.rect;
                board.Move(card.ItemId, (local.x - r.xMin) / r.width, (local.y - r.yMin) / r.height);
            }
            Rebuild();
        }

        // 사건보드 카드 비율은 회의 준비의 카드 선택 UI와 동일하게 유지한다.
        private static readonly Vector2 NoteSize = new Vector2(135, 215);

        /// <summary>압정이 꽂힌 자리(판 가운데 기준): 종이 위쪽 가운데에서 조금 아래, 종이 기울기만큼 돌린다.</summary>
        private static Vector2 PinPosition(CaseBoardItem item, Vector2 boardSize)
        {
            var center = new Vector2((item.X - 0.5f) * boardSize.x, (item.Y - 0.5f) * boardSize.y);
            var local = new Vector2(0, NoteSize.y * 0.5f - 14f);
            return center + (Vector2)(Quaternion.Euler(0, 0, item.RotationDegrees) * local);
        }

        /// <summary>사건보드 카드: 회의 준비에서 고르는 카드와 같은 앞면·그림·내용·제목 배치를 쓴다.</summary>
        private RectTransform PaperNote(RectTransform parent, CaseBoardItem item, FieldArt art)
        {
            var size = _boardArea.rect.size;
            var paperColor = item.BoardDecorationOnly ? new Color(0.92f, 0.90f, 0.82f) : CardColor(item.ItemId);
            var card = Ui.Rect(parent, "Card_" + item.ItemId);
            card.anchorMin = card.anchorMax = new Vector2(0.5f, 0.5f);
            card.sizeDelta = NoteSize;
            card.anchoredPosition = new Vector2((item.X - 0.5f) * size.x, (item.Y - 0.5f) * size.y);
            card.localRotation = Quaternion.Euler(0, 0, item.RotationDegrees);

            Graphic background;
            if (art.CardSheet != null)
            {
                var back = card.gameObject.AddComponent<RawImage>();
                back.texture = art.CardSheet;
                back.uvRect = MeetingScreen.CardFrontUv;
                background = back;
            }
            else
            {
                var image = card.gameObject.AddComponent<Image>();
                image.color = paperColor;
                background = image;
            }
            background.raycastTarget = true;
            card.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(4, -6);
            bool selected = item.ItemId == _selected || item.ItemId == _linkFrom;

            Texture2D tex = null;
            string titleText = item.BoardDecorationOnly ? "관련 없는 메모지" : ShortTitle(item.ItemId);
            string bodyText = item.BoardDecorationOnly ? "장식용 메모 — 단서 아님" : PlaytestTexts.MaterialBody(S, item.ItemId);
            if (!item.BoardDecorationOnly)
            {
                var m = PlaytestTexts.FindMaterial(S, item.ItemId);
                var def = S.Clues.Exists(item.ItemId) ? S.Clues.GetDefinition(item.ItemId) : null;
                tex = art.ClueImageFor(m?.Title ?? PlaytestTexts.MaterialTitle(S, item.ItemId), def?.Format ?? (m?.Format ?? Evidence.ClueFormat.Document));
            }
            if (tex != null)
            {
                var window = Ui.Anchor(Ui.Rect(card, "PictureWindow"), 0.13f, 0.45f, 0.87f, 0.91f);
                var pic = Ui.Stretch(Ui.Rect(window, "Picture"));
                var ri = pic.gameObject.AddComponent<RawImage>();
                ri.texture = tex;
                ri.raycastTarget = false;
                var fit = pic.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio = (float)tex.width / tex.height;
            }

            if (bodyText.Length > 68) bodyText = bodyText.Substring(0, 65) + "…";
            var body = Ui.Label(card, bodyText, 11, new Color(0.15f, 0.11f, 0.08f), TextAnchor.MiddleCenter);
            Ui.Anchor(body.rectTransform, 0.13f, 0.21f, 0.87f, 0.39f);
            body.enableAutoSizing = true;
            body.fontSizeMin = 8;
            body.fontSizeMax = 12;
            body.overflowMode = TMPro.TextOverflowModes.Truncate;

            var label = Ui.Label(card, titleText, 13, new Color(0.12f, 0.08f, 0.05f), TextAnchor.MiddleCenter);
            Ui.Anchor(label.rectTransform, 0.14f, 0.08f, 0.86f, 0.17f);
            label.enableAutoSizing = true;
            label.fontSizeMin = 8;
            label.fontSizeMax = 14;
            label.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            label.overflowMode = TMPro.TextOverflowModes.Ellipsis;

            if (selected)
            {
                foreach (var (min, max) in new[] { (new Vector2(0, 1), Vector2.one), (Vector2.zero, new Vector2(1, 0)), (Vector2.zero, new Vector2(0, 1)), (new Vector2(1, 0), Vector2.one) })
                {
                    var e = Ui.Panel(card, "Selected", new Color(0.85f, 0.1f, 0.08f));
                    e.anchorMin = min; e.anchorMax = max;
                    e.offsetMin = new Vector2(min.x == 1 ? -3 : 0, min.y == 1 ? -3 : 0);
                    e.offsetMax = new Vector2(max.x == 0 ? 3 : 0, max.y == 0 ? 3 : 0);
                    e.GetComponent<Image>().raycastTarget = false;
                }
            }
            return card;
        }

        private string ShortTitle(string id)
        {
            var t = PlaytestTexts.MaterialTitle(S, id);
            return t.Length > 28 ? t.Substring(0, 28) + "…" : t;
        }

        private Color CardColor(string id)
        {
            var m = PlaytestTexts.FindMaterial(S, id);
            if (m == null) return new Color(0.95f, 0.95f, 0.9f);
            return m.Format == Evidence.ClueFormat.Testimony ? new Color(1f, 0.95f, 0.55f) : new Color(0.85f, 0.9f, 0.95f);
        }
    }
}
