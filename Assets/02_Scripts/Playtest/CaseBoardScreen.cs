using System;
using System.Collections.Generic;
using System.Linq;
using CaseFileOmission.Game;
using CaseFileOmission.Reports;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>실제 사건보드 표면 위의 자료 카드 드래그. 드래그 중 압정과 붉은 실도 같이 이동한다.</summary>
    public sealed class BoardCardDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler
    {
        public string ItemId;
        public Action<BoardCardDrag, PointerEventData> Dragged;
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
            {
                rt.anchoredPosition = local;
                Dragged?.Invoke(this, e);
            }
        }

        public void OnEndDrag(PointerEventData e)
        {
            _dragging = false;
            Dropped?.Invoke(this, e);
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (!_dragging && !e.dragging)
                Clicked?.Invoke(this);
        }
    }

    /// <summary>
    /// UI-003 사건보드. 별도 UI 창 없이 책상 위 CaseBoard 모델에 월드 공간 Canvas를 겹쳐서 종이만 붙인다.
    /// 보고서 탭에서 단서 이미지를 위로 끌어 보드에 놓으면 해당 위치에 종이가 생긴다.
    /// Shift-클릭으로 두 종이를 선택하면 모델 위 압정 사이에 붉은 실을 잇거나 제거한다.
    /// </summary>
    public sealed class CaseBoardScreen
    {
        private const float CanvasPixelWidth = 1200f;
        private const float NoteWidth = 150f;
        private const float NoteHeight = 190f;
        private const float PaperPlaneOffset = 0.006f;
        private const float PinPlaneOffset = 0.055f;
        private const float PinScale = 0.10f;

        private readonly PlaytestGame _g;
        private CaseBoardState _state;
        private GameObject _canvasObject;
        private RectTransform _canvasRect;
        private RectTransform _cardsLayer;
        private readonly Dictionary<string, RectTransform> _cards = new Dictionary<string, RectTransform>(StringComparer.Ordinal);
        private readonly Dictionary<string, GameObject> _pins = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, LineRenderer> _threads = new Dictionary<string, LineRenderer>(StringComparer.Ordinal);
        private string _threadFrom;
        private Material _threadMaterial;
        private Vector3 _surfaceCenter, _right, _up, _normal;
        private float _surfaceWidth, _surfaceHeight, _surfaceThickness;

        public CaseBoardScreen(PlaytestGame g) => _g = g;
        private GameSession S => _g.Session;
        public bool IsOpen => _canvasObject != null;

        public void Open()
        {
            if (S == null || S.CurrentContract == null)
            {
                _g.Toast("진행 중인 의뢰가 없습니다.");
                return;
            }

            CloseVisuals();
            _state = S.GetCaseBoard();
            if (_state == null || !_g.Desk.TryGetCaseBoardSurface(
                    out _surfaceCenter, out _right, out _up, out _normal,
                    out _surfaceWidth, out _surfaceHeight, out _surfaceThickness))
            {
                _g.Desk.SetCaseBoardFocusOcclusion(false);
                _g.Toast("사건보드 표면을 찾지 못했습니다. 메인화면 사건보드 오브젝트를 확인하세요.");
                return;
            }

            BuildWorldCanvas();
            RebuildItems();
            _g.Toast("Tab: 보고서 단서 탭 열기 · Shift-클릭 두 번: 붉은 실 연결 · Esc: 책상으로");
        }

        /// <summary>보드 확대 화면을 벗어날 때 배치한 종이·압정·실을 지운다. 저장된 위치·연결은 유지된다.</summary>
        public void CloseVisuals()
        {
            ClearWorldObjects();
            if (_canvasObject != null)
                UnityEngine.Object.Destroy(_canvasObject);
            _canvasObject = null;
            _canvasRect = null;
            _cardsLayer = null;
            _state = null;
            _threadFrom = null;
        }

        /// <summary>보고서 탭에서 위쪽 보드로 끌어온 단서를 실제 보드 면의 해당 좌표에 놓는다.</summary>
        public bool TryAddFromReport(string itemId, Vector2 screenPosition)
        {
            if (!IsOpen || string.IsNullOrEmpty(itemId) || _g.MainCamera == null || S == null)
                return false;

            var ray = _g.MainCamera.ScreenPointToRay(screenPosition);
            var plane = new Plane(_normal, _surfaceCenter);
            if (!plane.Raycast(ray, out float distance) || distance <= 0f)
                return false;

            var hit = ray.GetPoint(distance);
            var delta = hit - _surfaceCenter;
            float x = Vector3.Dot(delta, _right) / _surfaceWidth + 0.5f;
            float y = Vector3.Dot(delta, _up) / _surfaceHeight + 0.5f;
            if (x < 0.035f || x > 0.965f || y < 0.035f || y > 0.965f)
                return false;

            _state = S.GetCaseBoard();
            var item = _state.Get(itemId);
            if (item == null)
            {
                // 보고서 자료는 여기에 놓을 때에만 보드 항목으로 복제한다. 보고서 원본·소유 상태는 건드리지 않는다.
                _state.SyncMaterials(new[] { itemId }, decorationCount: 0);
                item = _state.Get(itemId);
            }
            else if (!item.OnBoard)
            {
                _state.Restore(itemId);
            }

            if (item == null || !_state.Move(itemId, x, y))
                return false;

            RebuildItems();
            _g.SaveCheckpoint();
            return true;
        }

        private void BuildWorldCanvas()
        {
            var room = _g.Desk.RoomRoot != null ? _g.Desk.RoomRoot : _g.Desk.transform;
            float scale = _surfaceWidth / CanvasPixelWidth;
            float canvasHeight = _surfaceHeight / scale;

            _canvasObject = new GameObject(
                "CaseBoard_WorldPaperCanvas",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            _canvasObject.transform.SetParent(room, true);

            var canvas = _canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = _g.MainCamera;
            canvas.overrideSorting = true;
            canvas.sortingOrder = 20;

            var scaler = _canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;
            scaler.referencePixelsPerUnit = 100f;

            _canvasRect = _canvasObject.GetComponent<RectTransform>();
            _canvasRect.sizeDelta = new Vector2(CanvasPixelWidth, canvasHeight);
            _canvasRect.position = _surfaceCenter + _normal * PaperPlaneOffset;
            _canvasRect.rotation = Quaternion.LookRotation(_normal, _up);
            _canvasRect.localScale = Vector3.one * scale;

            _cardsLayer = Ui.Stretch(Ui.Rect(_canvasRect, "CluePapers"));

            // 보드 모델 가장자리에 작은 서류 탭을 붙인다. 별도 보드 UI를 열지 않고 이 탭 또는 키보드 Tab으로 보고서를 펼친다.
            var reportTab = Ui.Anchor(Ui.Rect(_canvasRect, "PhysicalReportTab"), 0.018f, 0.015f, 0.17f, 0.105f);
            var tabImage = reportTab.gameObject.AddComponent<Image>();
            tabImage.color = new Color(0.91f, 0.86f, 0.75f, 0.98f);
            tabImage.raycastTarget = true;
            reportTab.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(1f, -2f);
            var tabText = Ui.Label(reportTab, "보고서", 20, ReportScreen.Ink, TextAnchor.MiddleCenter);
            Ui.Stretch(tabText.rectTransform);
            var tabButton = reportTab.gameObject.AddComponent<Button>();
            tabButton.transition = Selectable.Transition.None;
            tabButton.targetGraphic = tabImage;
            tabButton.onClick.AddListener(() => _g.Report.OpenBoardTab());
        }

        private void RebuildItems()
        {
            if (_canvasRect == null || _state == null) return;

            ClearWorldObjects();
            _cards.Clear();
            Ui.Clear(_cardsLayer);

            // 붉은 실은 종이 뒤, 3D 압정은 종이 앞에 둔다.
            foreach (var link in _state.Links)
                CreateThread(link);

            var art = _g.Art ?? new FieldArt();
            foreach (var item in _state.VisibleItems)
            {
                var card = BuildPaper(item, art);
                _cards[item.ItemId] = card;

                if (_g.Desk.CaseBoardPinPrefab != null)
                    CreateModelPin(item);
                else
                    CreateFallbackPin(item, art, card);
            }

            UpdatePinsAndThreads();
        }

        private RectTransform BuildPaper(CaseBoardItem item, FieldArt art)
        {
            var card = Ui.Rect(_cardsLayer, "CluePaper_" + item.ItemId);
            card.anchorMin = card.anchorMax = new Vector2(0.5f, 0.5f);
            card.pivot = new Vector2(0.5f, 0.5f);
            card.sizeDelta = new Vector2(NoteWidth, NoteHeight);
            card.anchoredPosition = NormalizedToCanvas(item.X, item.Y);
            card.localRotation = Quaternion.Euler(0, 0, item.RotationDegrees);

            Graphic background;
            if (art.CardSheet != null)
            {
                var raw = card.gameObject.AddComponent<RawImage>();
                raw.texture = art.CardSheet;
                raw.uvRect = MeetingScreen.CardFrontUv;
                background = raw;
            }
            else
            {
                var image = card.gameObject.AddComponent<Image>();
                image.color = new Color(0.96f, 0.93f, 0.85f, 1f);
                background = image;
            }
            background.raycastTarget = true;
            card.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(2, -3);

            string title;
            Texture2D clueTexture = null;
            if (item.BoardDecorationOnly)
            {
                title = "메모";
            }
            else
            {
                title = PlaytestTexts.MaterialTitle(S, item.ItemId);
                var material = PlaytestTexts.FindMaterial(S, item.ItemId);
                var definition = S.Clues.Exists(item.ItemId) ? S.Clues.GetDefinition(item.ItemId) : null;
                var format = definition != null ? definition.Format : (material?.Format ?? Evidence.ClueFormat.Document);
                clueTexture = art.ClueImageFor(title, format);
            }

            if (clueTexture != null)
            {
                var picture = Ui.Anchor(Ui.Rect(card, "ClueImage"), 0.13f, 0.32f, 0.87f, 0.88f);
                var raw = picture.gameObject.AddComponent<RawImage>();
                raw.texture = clueTexture;
                raw.raycastTarget = false;
                var fit = picture.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio = (float)clueTexture.width / Mathf.Max(1, clueTexture.height);
            }

            var label = Ui.Label(card, title, 15, ReportScreen.Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(label.rectTransform, 0.08f, 0.07f, 0.92f, 0.28f);
            label.enableAutoSizing = true;
            label.fontSizeMin = 9;
            label.fontSizeMax = 15;
            label.textWrappingMode = TMPro.TextWrappingModes.Normal;
            label.overflowMode = TMPro.TextOverflowModes.Ellipsis;

            var drag = card.gameObject.AddComponent<BoardCardDrag>();
            drag.ItemId = item.ItemId;
            drag.Dragged = OnDragging;
            drag.Dropped = OnDropped;
            drag.Clicked = OnClicked;
            return card;
        }

        private Vector2 NormalizedToCanvas(float x, float y) =>
            new Vector2((x - 0.5f) * _canvasRect.rect.width, (y - 0.5f) * _canvasRect.rect.height);

        private Vector3 WorldAt(float x, float y, float normalOffset) =>
            _surfaceCenter
            + _right * ((x - 0.5f) * _surfaceWidth)
            + _up * ((y - 0.5f) * _surfaceHeight)
            + _normal * normalOffset;

        private Vector3 PinWorldPosition(CaseBoardItem item)
        {
            var basePosition = WorldAt(item.X, item.Y, PinPlaneOffset);
            float halfHeight = NoteHeight * (_surfaceWidth / CanvasPixelWidth) * 0.5f;
            var rotatedTop = Quaternion.AngleAxis(item.RotationDegrees, _normal) * (_up * (halfHeight - 0.025f));
            return basePosition + rotatedTop;
        }

        private Vector3 ThreadWorldPosition(CaseBoardItem item)
        {
            var basePosition = WorldAt(item.X, item.Y, 0f);
            float halfHeight = NoteHeight * (_surfaceWidth / CanvasPixelWidth) * 0.5f;
            var rotatedTop = Quaternion.AngleAxis(item.RotationDegrees, _normal) * (_up * (halfHeight - 0.025f));
            return basePosition + rotatedTop;
        }

        private void CreateModelPin(CaseBoardItem item)
        {
            var room = _g.Desk.RoomRoot != null ? _g.Desk.RoomRoot : _g.Desk.transform;
            var pin = UnityEngine.Object.Instantiate(_g.Desk.CaseBoardPinPrefab, room);
            pin.name = "CaseBoardPin_" + item.ItemId;
            var scale = _surfaceWidth / CanvasPixelWidth;
            pin.transform.position = PinWorldPosition(item);
            pin.transform.rotation = Quaternion.FromToRotation(pin.transform.up, _normal) * pin.transform.rotation;
            pin.transform.localScale = Vector3.one * Mathf.Max(0.025f, PinScale * (scale / 0.002f));
            foreach (var collider in pin.GetComponentsInChildren<Collider>())
                collider.enabled = false;
            _pins[item.ItemId] = pin;
        }

        private void CreateFallbackPin(CaseBoardItem item, FieldArt art, RectTransform card)
        {
            // 모델이 연결되지 않은 환경에서도 압정 표식은 종이의 상단에 붙어서 함께 이동한다.
            var pin = Ui.Rect(card, "Pin_" + item.ItemId);
            pin.anchorMin = pin.anchorMax = new Vector2(0.5f, 0.5f);
            pin.sizeDelta = new Vector2(34, 34);
            pin.anchoredPosition = new Vector2(0, NoteHeight * 0.5f - 15f);
            if (art.CaseBoardPin != null)
            {
                var raw = pin.gameObject.AddComponent<RawImage>();
                raw.texture = art.CaseBoardPin;
                raw.raycastTarget = false;
            }
            else
            {
                var image = pin.gameObject.AddComponent<Image>();
                image.color = new Color(0.72f, 0.05f, 0.04f, 1f);
                image.raycastTarget = false;
            }
        }

        private void CreateThread(CaseBoardLink link)
        {
            var room = _g.Desk.RoomRoot != null ? _g.Desk.RoomRoot : _g.Desk.transform;
            var a = _state.Get(link.ItemA);
            var b = _state.Get(link.ItemB);
            if (a == null || b == null || !a.OnBoard || !b.OnBoard) return;

            var go = new GameObject("RedThread_" + link.ItemA + "_" + link.ItemB);
            go.transform.SetParent(room, true);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.startWidth = 0.008f;
            line.endWidth = 0.008f;
            line.numCapVertices = 3;
            line.numCornerVertices = 2;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            if (_threadMaterial == null)
            {
                var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
                if (shader != null) _threadMaterial = new Material(shader);
            }
            if (_threadMaterial != null) line.material = _threadMaterial;
            line.startColor = new Color(0.62f, 0.025f, 0.02f, 1f);
            line.endColor = new Color(0.62f, 0.025f, 0.02f, 1f);
            _threads[LinkKey(link.ItemA, link.ItemB)] = line;
        }

        private void OnDragging(BoardCardDrag card, PointerEventData e)
        {
            if (_state == null || _canvasRect == null) return;
            var rt = (RectTransform)card.transform;
            var rect = _canvasRect.rect;
            float x = rt.anchoredPosition.x / Mathf.Max(1f, rect.width) + 0.5f;
            float y = rt.anchoredPosition.y / Mathf.Max(1f, rect.height) + 0.5f;
            _state.Move(card.ItemId, x, y);

            // 가장자리 밖으로 종이가 빠지지 않게 보드 상태 좌표로 바로 맞추고,
            // 이 프레임에 연결선과 실제 3D 압정도 함께 움직인다.
            var item = _state.Get(card.ItemId);
            if (item != null) rt.anchoredPosition = NormalizedToCanvas(item.X, item.Y);
            UpdatePinsAndThreads();
        }

        private void OnDropped(BoardCardDrag card, PointerEventData e)
        {
            OnDragging(card, e);
            var item = _state?.Get(card.ItemId);
            var rt = card != null ? card.transform as RectTransform : null;
            if (item != null && rt != null)
                rt.anchoredPosition = NormalizedToCanvas(item.X, item.Y);
            UpdatePinsAndThreads();
            _g.SaveCheckpoint();
        }

        private void OnClicked(BoardCardDrag card)
        {
            var keyboard = Keyboard.current;
            bool shift = keyboard != null && (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed);
            if (!shift)
            {
                _threadFrom = null;
                return;
            }

            if (_threadFrom == null)
            {
                _threadFrom = card.ItemId;
                _g.Toast("다른 단서 종이를 Shift-클릭하면 붉은 실로 연결합니다.");
                return;
            }

            if (_threadFrom == card.ItemId)
            {
                _threadFrom = null;
                return;
            }

            bool exists = _state.Links.Any(l => l.Connects(_threadFrom, card.ItemId));
            bool changed = false;
            if (exists)
            {
                changed = _state.Disconnect(_threadFrom, card.ItemId);
            }
            else if (_state.Connect(_threadFrom, card.ItemId))
            {
                changed = true;
            }
            else
            {
                _g.Toast("이 두 자료는 연결할 수 없습니다.");
            }

            _threadFrom = null;
            RebuildItems();
            if (changed) _g.SaveCheckpoint();
        }

        private void UpdatePinsAndThreads()
        {
            foreach (var pair in _pins)
            {
                var item = _state?.Get(pair.Key);
                if (item != null && pair.Value != null)
                    pair.Value.transform.position = PinWorldPosition(item);
            }

            foreach (var pair in _threads)
            {
                var parts = pair.Key.Split('\n');
                if (parts.Length != 2) continue;
                var a = _state?.Get(parts[0]);
                var b = _state?.Get(parts[1]);
                if (a == null || b == null || !a.OnBoard || !b.OnBoard || pair.Value == null) continue;
                pair.Value.SetPosition(0, ThreadWorldPosition(a));
                pair.Value.SetPosition(1, ThreadWorldPosition(b));
            }
        }

        private void ClearWorldObjects()
        {
            foreach (var pin in _pins.Values)
                if (pin != null) UnityEngine.Object.Destroy(pin);
            _pins.Clear();

            foreach (var thread in _threads.Values)
                if (thread != null) UnityEngine.Object.Destroy(thread.gameObject);
            _threads.Clear();
        }

        private static string LinkKey(string a, string b) =>
            string.CompareOrdinal(a, b) <= 0 ? a + "\n" + b : b + "\n" + a;
    }

    /// <summary>보고서 창에서는 자료를 보관한 채로, 끌어다 놓을 때만 사건보드에 배치한다.</summary>
    public sealed class ReportClueDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public string ClueId;
        public ReportScreen Owner;

        public void OnBeginDrag(PointerEventData e) => Owner?.BeginBoardTabDrag(this, e);
        public void OnDrag(PointerEventData e) => Owner?.MoveBoardTabDrag(this, e);
        public void OnEndDrag(PointerEventData e) => Owner?.EndBoardTabDrag(this, e);
    }
}
