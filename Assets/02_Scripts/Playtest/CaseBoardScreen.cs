using System;
using System.Collections.Generic;
using System.Linq;
using CaseFileOmission.ContractContent;
using CaseFileOmission.Game;
using CaseFileOmission.Reports;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>실제 사건보드 표면 위의 자료 카드 드래그. 드래그 중 압정과 붉은 실도 같이 이동한다.</summary>
    public sealed class BoardCardDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public string ItemId;
        public Action<BoardCardDrag, PointerEventData> Dragged;
        public Action<BoardCardDrag, PointerEventData> Dropped;

        private Vector2 _pointerOffset;
        private bool _dragActive;

        private Camera ResolveEventCamera(PointerEventData e)
        {
            var canvas = GetComponentInParent<Canvas>();
            if (canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                return null;
            return canvas.worldCamera != null ? canvas.worldCamera : e.pressEventCamera;
        }

        public void OnBeginDrag(PointerEventData e)
        {
            var rt = transform as RectTransform;
            var parent = rt != null ? rt.parent as RectTransform : null;
            if (rt == null || parent == null
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    parent, e.position, ResolveEventCamera(e), out var pointerLocal))
                return;

            // 마우스가 종이의 어느 지점을 잡았는지 보존해 클릭한 지점이 커서에 붙어 움직이게 한다.
            _pointerOffset = rt.anchoredPosition - pointerLocal;
            _dragActive = true;
            transform.SetAsLastSibling();
        }

        public void OnDrag(PointerEventData e)
        {
            if (!_dragActive) return;
            var rt = transform as RectTransform;
            var parent = rt != null ? rt.parent as RectTransform : null;
            if (rt == null || parent == null) return;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    parent, e.position, ResolveEventCamera(e), out var pointerLocal))
            {
                rt.anchoredPosition = pointerLocal + _pointerOffset;
                Dragged?.Invoke(this, e);
            }
        }

        public void OnEndDrag(PointerEventData e)
        {
            if (!_dragActive) return;
            try
            {
                Dropped?.Invoke(this, e);
            }
            finally
            {
                _dragActive = false;
                _pointerOffset = Vector2.zero;
            }
        }

        private void OnDisable()
        {
            _dragActive = false;
            _pointerOffset = Vector2.zero;
        }

    }

    /// <summary>
    /// UI-003 메인사건 공용 사건보드. 별도 UI 창 없이 책상 위 CaseBoard 모델에 월드 공간 Canvas를 겹쳐서 종이만 붙인다.
    /// 획득한 메인사건 단서는 이미지 없이 단서명만 자동 배치하고, 일반 조사 자료는 보고서에서 직접 끌어온다.
    /// Shift를 누른 채 단서의 압정 두 개를 차례로 클릭하면 압정 사이에 붉은 실을 연결하고, Alt+실 클릭으로 해제한다.
    /// </summary>
    public sealed class CaseBoardScreen
    {
        private const float CanvasPixelWidth = 1200f;
        private const float NoteWidth = 220f;
        private const float NoteHeight = 270f;
        private const float PaperPlaneOffset = 0.006f;
        private const float PinPlaneOffset = 0.055f;
        private const float PinScale = 0.10f;
        // 보고서 화면에서 쓰는 단서 사진 프레임(UI/Report/보고서_단서이미지.png)의 그림 영역.
        private static readonly Rect CluePhotoUv = new Rect(0.279f, 0.048f, 0.432f, 0.900f);

        private readonly PlaytestGame _g;
        private CaseBoardState _state;
        private GameObject _canvasObject;
        private RectTransform _canvasRect;
        private RectTransform _cardsLayer;
        private readonly Dictionary<string, RectTransform> _cards = new Dictionary<string, RectTransform>(StringComparer.Ordinal);
        private readonly Dictionary<string, GameObject> _pins = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, LineRenderer> _threads = new Dictionary<string, LineRenderer>(StringComparer.Ordinal);
        private Material _threadMaterial;
        private Vector3 _surfaceCenter, _right, _up, _normal;
        private float _surfaceWidth, _surfaceHeight, _surfaceThickness;
        // 저장 좌표(0~1)를 실제 보드 표면 중 현재 카메라 화면 안쪽 영역으로 변환한다.
        private float _cameraMinX, _cameraMaxX, _cameraMinY, _cameraMaxY;
        private string _threadFromItemId;
        private bool _pinPrefabWarningLogged;

        public CaseBoardScreen(PlaytestGame g) => _g = g;
        private GameSession S => _g.Session;
        public bool IsOpen => _canvasObject != null;

        public void Open()
        {
            if (S == null)
            {
                _g.RestoreCaseBoardCamera();
                return;
            }

            CloseVisuals();
            _state = S.GetCaseBoard();
            if (_state == null || !_g.Desk.TryGetCaseBoardSurface(
                    out _surfaceCenter, out _right, out _up, out _normal,
                    out _surfaceWidth, out _surfaceHeight, out _surfaceThickness))
            {
                _g.RestoreCaseBoardCamera();
                _g.Desk.SetCaseBoardFocusOcclusion(false);
                _g.Toast("사건보드 표면을 찾지 못했습니다. 메인화면 사건보드 오브젝트를 확인하세요.");
                return;
            }

            bool itemsAdded = SyncMainCaseClues();
            CalculateCameraSafeBounds();
            BuildWorldCanvas();
            RebuildItems();
            if (itemsAdded) _g.SaveCheckpoint();
            _g.Toast("Shift를 누른 채 단서에 꽂힌 압정 두 개를 차례로 클릭해 붉은 실을 연결하세요. Alt를 누른 채 실을 클릭하면 풉니다. · Tab: 보고서 · Esc: 책상");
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
            _threadFromItemId = null;
            _state = null;
        }

        /// <summary>F8 트레일러에서 준비한 메인 사건 단서·연결선을 현재 보드 화면에 다시 그린다(저장 슬롯 미사용).</summary>
        public void RefreshForTrailer()
        {
            if (!IsOpen || _state == null) return;
            SyncMainCaseClues();
            RebuildItems();
        }

        /// <summary>보고서 탭에서 위쪽 보드로 끌어온 단서를 실제 보드 면의 해당 좌표에 놓는다.</summary>
        public bool TryAddFromReport(string itemId, Vector2 screenPosition)
        {
            if (!IsOpen || string.IsNullOrEmpty(itemId) || _g.ActiveViewCamera == null || S == null)
                return false;

            var ray = _g.ActiveViewCamera.ScreenPointToRay(screenPosition);
            var plane = new Plane(_normal, _surfaceCenter);
            if (!plane.Raycast(ray, out float distance) || distance <= 0f)
                return false;

            var hit = ray.GetPoint(distance);
            var delta = hit - _surfaceCenter;
            float boardX = Vector3.Dot(delta, _right) / _surfaceWidth + 0.5f;
            float boardY = Vector3.Dot(delta, _up) / _surfaceHeight + 0.5f;
            if (boardX < _cameraMinX || boardX > _cameraMaxX
                || boardY < _cameraMinY || boardY > _cameraMaxY)
                return false;

            // 화면에서 보이는 안쪽 영역 좌표를 보드의 저장 좌표로 변환한다.
            Vector2 layoutPosition = BoardToLayout(boardX, boardY);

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

            if (item == null || !_state.Move(itemId, layoutPosition.x, layoutPosition.y))
                return false;

            RebuildItems();
            _g.SaveCheckpoint();
            return true;
        }

        /// <summary>
        /// 현재 사건보드 카메라 화면의 안쪽을 보드 좌표로 환산한다.
        /// 카드 전체가 화면과 판의 외곽에 닿지 않도록 카드 크기와 최대 회전 여백도 제외한다.
        /// </summary>
        private void CalculateCameraSafeBounds()
        {
            // 시작값은 판의 안쪽 테두리다. 카메라가 실제로 볼 수 있는 범위와 교차해 최종 배치 범위를 얻는다.
            float minX = CaseBoardState.EdgeMargin;
            float maxX = 1f - CaseBoardState.EdgeMargin;
            float minY = CaseBoardState.EdgeMargin;
            float maxY = 1f - CaseBoardState.EdgeMargin;

            var camera = _g.ActiveViewCamera;
            bool hasCameraProjection = camera != null && _surfaceWidth > 0.001f && _surfaceHeight > 0.001f;
            if (hasCameraProjection)
            {
                const float viewportInset = 0.08f;
                const int samplesPerAxis = 9;
                var plane = new Plane(_normal, _surfaceCenter);
                float viewMinX = float.PositiveInfinity;
                float viewMaxX = float.NegativeInfinity;
                float viewMinY = float.PositiveInfinity;
                float viewMaxY = float.NegativeInfinity;
                int validSamples = 0;

                // 일부 화면 모서리는 기울어진 보드 평면 뒤에 놓일 수 있으므로,
                // 화면 안쪽의 여러 지점을 샘플링해 실제로 보이는 보드 범위만 수집한다.
                for (int yIndex = 0; yIndex < samplesPerAxis; yIndex++)
                {
                    float viewportY = Mathf.Lerp(viewportInset, 1f - viewportInset,
                        yIndex / (float)(samplesPerAxis - 1));
                    for (int xIndex = 0; xIndex < samplesPerAxis; xIndex++)
                    {
                        float viewportX = Mathf.Lerp(viewportInset, 1f - viewportInset,
                            xIndex / (float)(samplesPerAxis - 1));
                        Ray viewRay = camera.ViewportPointToRay(new Vector3(viewportX, viewportY, 0f));
                        if (!plane.Raycast(viewRay, out float distance) || distance <= 0f)
                            continue;

                        Vector3 hit = viewRay.GetPoint(distance);
                        Vector3 delta = hit - _surfaceCenter;
                        float x = Vector3.Dot(delta, _right) / _surfaceWidth + 0.5f;
                        float y = Vector3.Dot(delta, _up) / _surfaceHeight + 0.5f;
                        viewMinX = Mathf.Min(viewMinX, x);
                        viewMaxX = Mathf.Max(viewMaxX, x);
                        viewMinY = Mathf.Min(viewMinY, y);
                        viewMaxY = Mathf.Max(viewMaxY, y);
                        validSamples++;
                    }
                }

                if (validSamples > 0)
                {
                    minX = Mathf.Max(minX, viewMinX);
                    maxX = Mathf.Min(maxX, viewMaxX);
                    minY = Mathf.Max(minY, viewMinY);
                    maxY = Mathf.Min(maxY, viewMaxY);
                }
                else
                {
                    // 카메라와 보드 면이 교차하지 않을 땐 화면 밖에 종이를 흩뿌리지 않도록 중앙에만 제한한다.
                    minX = maxX = 0.5f;
                    minY = maxY = 0.5f;
                    Debug.LogWarning("[CaseBoard] 현재 메인 카메라의 화면 안쪽과 사건보드 표면이 교차하지 않습니다. 보드 카메라 구도를 확인하세요.");
                }
            }

            float worldScale = _surfaceWidth / CanvasPixelWidth;
            float halfCardWidth = NoteWidth * worldScale * 0.5f;
            float halfCardHeight = NoteHeight * worldScale * 0.5f;
            float maxRotation = 8f * Mathf.Deg2Rad;
            float cos = Mathf.Abs(Mathf.Cos(maxRotation));
            float sin = Mathf.Abs(Mathf.Sin(maxRotation));
            float cardHalfExtentX = (cos * halfCardWidth + sin * halfCardHeight) / _surfaceWidth;
            float cardHalfExtentY = (sin * halfCardWidth + cos * halfCardHeight) / _surfaceHeight;
            const float boardFrameMargin = 0.02f;

            minX += cardHalfExtentX + boardFrameMargin;
            maxX -= cardHalfExtentX + boardFrameMargin;
            minY += cardHalfExtentY + boardFrameMargin;
            maxY -= cardHalfExtentY + boardFrameMargin;

            // 뷰포트가 좁아도 임의의 전체 판 범위로 확대하지 않는다. 범위가 교차했다면 그 범위를 그대로 유지한다.
            if (maxX < minX)
            {
                float centerX = Mathf.Clamp((minX + maxX) * 0.5f, CaseBoardState.EdgeMargin, 1f - CaseBoardState.EdgeMargin);
                minX = maxX = centerX;
            }
            if (maxY < minY)
            {
                float centerY = Mathf.Clamp((minY + maxY) * 0.5f, CaseBoardState.EdgeMargin, 1f - CaseBoardState.EdgeMargin);
                minY = maxY = centerY;
            }

            _cameraMinX = minX;
            _cameraMaxX = maxX;
            _cameraMinY = minY;
            _cameraMaxY = maxY;
        }

        private Vector2 LayoutToBoard(float x, float y)
        {
            float logicalMin = CaseBoardState.EdgeMargin;
            float logicalMax = 1f - CaseBoardState.EdgeMargin;
            return new Vector2(
                Mathf.Lerp(_cameraMinX, _cameraMaxX, Mathf.InverseLerp(logicalMin, logicalMax, x)),
                Mathf.Lerp(_cameraMinY, _cameraMaxY, Mathf.InverseLerp(logicalMin, logicalMax, y)));
        }

        private Vector2 BoardToLayout(float x, float y)
        {
            float logicalMin = CaseBoardState.EdgeMargin;
            float logicalMax = 1f - CaseBoardState.EdgeMargin;
            return new Vector2(
                Mathf.Lerp(logicalMin, logicalMax, Mathf.InverseLerp(_cameraMinX, _cameraMaxX, x)),
                Mathf.Lerp(logicalMin, logicalMax, Mathf.InverseLerp(_cameraMinY, _cameraMaxY, y)));
        }

        private Vector2 CanvasToLayout(Vector2 anchoredPosition)
        {
            float boardX = anchoredPosition.x / Mathf.Max(1f, _canvasRect.rect.width) + 0.5f;
            float boardY = anchoredPosition.y / Mathf.Max(1f, _canvasRect.rect.height) + 0.5f;
            return BoardToLayout(boardX, boardY);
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
            // 월드 캔버스가 책상 프리팹 부모의 축 변환을 상속해 좌우 반전되지 않도록 씬 루트에 둔다.
            _canvasObject.transform.SetParent(null, true);

            var canvas = _canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = _g.ActiveViewCamera;
            canvas.overrideSorting = true;
            canvas.sortingOrder = 20;

            var scaler = _canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;
            scaler.referencePixelsPerUnit = 100f;

            _canvasRect = _canvasObject.GetComponent<RectTransform>();
            _canvasRect.sizeDelta = new Vector2(CanvasPixelWidth, canvasHeight);
            _canvasRect.position = _surfaceCenter + _normal * PaperPlaneOffset;
            _canvasRect.rotation = Quaternion.LookRotation(-_normal, _up);
            _canvasRect.localScale = Vector3.one * scale;

            _cardsLayer = Ui.Stretch(Ui.Rect(_canvasRect, "CluePapers"));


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
                else if (!_pinPrefabWarningLogged)
                {
                    Debug.LogWarning("[CaseBoard] Pushpin.fbx 모델 프리팹이 지정되지 않아 압정을 생성하지 못했습니다. DeskView.CaseBoardPinPrefab을 확인하세요.");
                    _pinPrefabWarningLogged = true;
                }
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

            // 카드는 회의용 카드나 큰 배경 텍스처로 만들지 않는다.
            // 전체 RectTransform은 드래그 판정에만 사용하고 실제 화면에는 작은 단서 사진 프레임만 표시한다.
            var hitArea = card.gameObject.AddComponent<Image>();
            hitArea.color = new Color(1f, 1f, 1f, 0.001f);
            hitArea.raycastTarget = true;

            string title;
            Texture2D clueTexture = null;
            RectTransform captionParent = card;
            Vector4 captionAnchors = new Vector4(0.08f, 0.15f, 0.92f, 0.34f);
            bool mainCaseNameOnly = CaseBoardState.TryGetMainCaseClueName(item.ItemId, out var mainCaseClueName);
            if (item.BoardDecorationOnly)
            {
                title = "메모";
            }
            else
            {
                // 메인사건 자동 단서도 이제 이름만 두지 않고 해당 이름의 단서 이미지를 함께 표시한다.
                title = mainCaseNameOnly ? mainCaseClueName : PlaytestTexts.MaterialTitle(S, item.ItemId);
                var material = mainCaseNameOnly ? null : PlaytestTexts.FindMaterial(S, item.ItemId);
                var definition = !mainCaseNameOnly && S.Clues.Exists(item.ItemId)
                    ? S.Clues.GetDefinition(item.ItemId)
                    : null;
                var format = definition != null ? definition.Format : (material?.Format ?? Evidence.ClueFormat.Document);
                clueTexture = art.ClueImageFor(title, format);

                // 씬의 단서 이미지 배열 연결이 비어 있는 경우에도 빈 사진 칸으로 끝나지 않게 기본 문서 이미지를 찾는다.
                if (clueTexture == null && art.ClueImages != null)
                    clueTexture = art.ClueImages.FirstOrDefault(t => t != null && t.name == "서류철");
                if (clueTexture == null)
                    Debug.LogWarning($"[CaseBoard] 단서 이미지가 연결되지 않았습니다: '{title}'. PlaytestGame.Art.ClueImages 연결을 확인하세요.");

                // 보고서의 단서 이미지 UI 텍스처를 기존 크기의 28%로 표시한다.
                const float photoFrameScale = 0.28f;
                const float photoFrameCenterX = 0.5f;
                const float photoFrameCenterY = 0.62f;
                float halfFrameWidth = photoFrameScale * 0.5f;
                float halfFrameHeight = photoFrameScale * 0.5f;
                var photoFrame = Ui.Anchor(
                    Ui.Rect(card, "CluePhotoTexture"),
                    photoFrameCenterX - halfFrameWidth,
                    photoFrameCenterY - halfFrameHeight,
                    photoFrameCenterX + halfFrameWidth,
                    photoFrameCenterY + halfFrameHeight);

                if (art.ReportPhoto != null)
                {
                    ReportScreen.Sheet(photoFrame, art.ReportPhoto, CluePhotoUv, ReportScreen.TabPaper);
                }
                else
                {
                    Debug.LogWarning("[CaseBoard] 보고서_단서이미지 텍스처가 연결되지 않았습니다. PlaytestGame.Art.ReportPhoto를 확인하세요.");
                    var fallbackFrame = photoFrame.gameObject.AddComponent<Image>();
                    fallbackFrame.color = ReportScreen.TabPaper;
                }

                var frameGraphic = photoFrame.GetComponent<Graphic>();
                if (frameGraphic != null)
                {
                    frameGraphic.raycastTarget = false;
                    frameGraphic.color = Color.white;
                }
                photoFrame.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(1.5f, -2f);

                // 사진은 보고서와 같은 사진 구멍 안에 배치한다. RawImage를 프레임 하위에 추가해 프레임이 덮이지 않게 한다.
                if (clueTexture != null)
                {
                    var picture = Ui.Anchor(Ui.Rect(photoFrame, "ClueImage"), 0.09f, 0.20f, 0.88f, 0.915f);
                    var raw = picture.gameObject.AddComponent<RawImage>();
                    raw.texture = clueTexture;
                    raw.color = Color.white;
                    raw.raycastTarget = false;
                    var fit = picture.gameObject.AddComponent<AspectRatioFitter>();
                    fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                    fit.aspectRatio = (float)clueTexture.width / Mathf.Max(1, clueTexture.height);
                }

                captionParent = photoFrame;
                captionAnchors = new Vector4(0.08f, 0.04f, 0.92f, 0.18f);
            }

            // 일반 자료는 사진 프레임 맨 아래 캡션 칸에, 이미지 없는 메인사건 단서는 종이 중앙에 이름만 표시한다.
            var label = Ui.Label(captionParent, title, 15, ReportScreen.Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(label.rectTransform, captionAnchors.x, captionAnchors.y, captionAnchors.z, captionAnchors.w);
            label.enableAutoSizing = true;
            label.fontSizeMin = 9;
            label.fontSizeMax = 15;
            label.textWrappingMode = TMPro.TextWrappingModes.Normal;
            label.overflowMode = TMPro.TextOverflowModes.Ellipsis;

            var drag = card.gameObject.AddComponent<BoardCardDrag>();
            drag.ItemId = item.ItemId;
            drag.Dragged = OnDragging;
            drag.Dropped = OnDropped;
            return card;
        }

        private Vector2 NormalizedToCanvas(float x, float y)
        {
            Vector2 boardPosition = LayoutToBoard(x, y);
            return new Vector2(
                (boardPosition.x - 0.5f) * _canvasRect.rect.width,
                (boardPosition.y - 0.5f) * _canvasRect.rect.height);
        }

        private Vector3 WorldAt(float x, float y, float normalOffset)
        {
            Vector2 boardPosition = LayoutToBoard(x, y);
            return _surfaceCenter
                + _right * ((boardPosition.x - 0.5f) * _surfaceWidth)
                + _up * ((boardPosition.y - 0.5f) * _surfaceHeight)
                + _normal * normalOffset;
        }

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
            var alignedRotation = Quaternion.FromToRotation(pin.transform.up, _normal) * pin.transform.rotation;
            // 압정마다 보드의 가로·세로 축(X/Y)에 -20~+20도 기울기를 저장해 자연스럽게 꽂힌 모양을 만든다.
            pin.transform.rotation = alignedRotation * Quaternion.Euler(item.PinTiltX, item.PinTiltY, 0f);
            pin.transform.localScale = Vector3.one * Mathf.Max(0.025f, PinScale * (scale / 0.002f));
            foreach (var collider in pin.GetComponentsInChildren<Collider>())
                collider.enabled = false;
            _pins[item.ItemId] = pin;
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
            Vector2 layoutPosition = CanvasToLayout(rt.anchoredPosition);
            _state.Move(card.ItemId, layoutPosition.x, layoutPosition.y);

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
            {
                rt.anchoredPosition = NormalizedToCanvas(item.X, item.Y);
                _g.PlaySound(_g.BoardClueMoveSound);
            }
            UpdatePinsAndThreads();
            _g.SaveCheckpoint();
        }

        /// <summary>
        /// 의뢰가 아닌 메인사건 진행 추적기에 실제로 획득 기록이 있는 단서명을 공용 보드에 자동 등록한다.
        /// 각 항목은 별도 단서 이미지 없이 사진 영역을 비워 둔 이름표 카드로 표시한다.
        /// </summary>
        private bool SyncMainCaseClues()
        {
            if (_state == null || S?.MainCase == null)
                return false;

            var itemIds = S.MainCase.AcquiredClueNames
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .Select(CaseBoardState.CreateMainCaseNameItemId)
                .ToList();

            bool hasNewItems = itemIds.Any(id => _state.Get(id) == null);
            if (hasNewItems)
                _state.SyncMaterials(itemIds, decorationCount: 0);
            return hasNewItems;
        }

        private static string BoardItemTitle(GameSession session, string itemId) =>
            CaseBoardState.TryGetMainCaseClueName(itemId, out var name)
                ? name
                : PlaytestTexts.MaterialTitle(session, itemId);

        /// <summary>
        /// 실제 3D 압정 모델과 붉은 실의 화면 투영 위치로 입력을 판정한다.
        /// Shift+압정 두 개 클릭은 연결, Alt+붉은 실 클릭은 해당 연결 해제다.
        /// 물리 콜라이더를 추가하지 않고 모델·선의 화면상 위치만 검사한다.
        /// </summary>
        public void HandlePointerInput()
        {
            if (!IsOpen || _state == null || _g.ActiveViewCamera == null)
                return;
            if (_g.Report != null && _g.Report.IsBoardTabOpen)
                return;

            var mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame)
                return;

            Vector2 pointer = mouse.position.ReadValue();
            var keyboard = Keyboard.current;
            bool altHeld = keyboard != null
                && (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed);
            bool shiftHeld = keyboard != null
                && (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed);

            // Alt는 연결 해제 전용이다. 카드·압정을 눌러도 연결을 시작하지 않는다.
            if (altHeld)
            {
                TryRemoveThreadAt(pointer);
                return;
            }

            if (shiftHeld && TryFindPinAt(pointer, out var itemId))
                SelectPinForThread(itemId);
        }

        private bool TryFindPinAt(Vector2 pointer, out string itemId)
        {
            itemId = null;
            const float pinHitRadius = 30f;
            float bestDistance = pinHitRadius * pinHitRadius;
            var camera = _g.ActiveViewCamera;

            foreach (var pair in _pins)
            {
                var item = _state.Get(pair.Key);
                if (item == null || !item.OnBoard || item.BoardDecorationOnly || pair.Value == null)
                    continue;

                Vector3 screen = camera.WorldToScreenPoint(pair.Value.transform.position);
                if (screen.z <= 0f)
                    continue;

                float distance = ((Vector2)screen - pointer).sqrMagnitude;
                if (distance > bestDistance)
                    continue;

                bestDistance = distance;
                itemId = pair.Key;
            }

            return !string.IsNullOrEmpty(itemId);
        }

        private void SelectPinForThread(string itemId)
        {
            var target = _state.Get(itemId);
            if (target == null || !target.OnBoard || target.BoardDecorationOnly)
                return;

            if (string.IsNullOrEmpty(_threadFromItemId))
            {
                _threadFromItemId = itemId;
                SetThreadSelectionOutline();
                _g.Toast($"'{BoardItemTitle(S, itemId)}' 압정을 선택했어요. Shift를 누른 채 연결할 압정을 클릭하세요.");
                return;
            }

            string firstId = _threadFromItemId;
            if (firstId == itemId)
            {
                ClearThreadSelection();
                _g.Toast("붉은 실 연결 선택을 취소했어요.");
                return;
            }

            bool connected = _state.Connect(firstId, itemId);
            ClearThreadSelection();
            if (!connected)
            {
                _g.Toast("이미 붉은 실이 연결된 두 압정입니다.");
                return;
            }

            RebuildItems();
            _g.SaveCheckpoint();
            _g.Toast("선택한 두 압정 사이에 붉은 실을 연결했어요.");
        }

        private void TryRemoveThreadAt(Vector2 pointer)
        {
            const float threadHitRadius = 18f;
            float bestDistance = threadHitRadius * threadHitRadius;
            string selectedKey = null;
            var camera = _g.ActiveViewCamera;

            foreach (var pair in _threads)
            {
                var line = pair.Value;
                if (line == null || !line.enabled || line.positionCount < 2)
                    continue;

                Vector3 a3 = camera.WorldToScreenPoint(line.GetPosition(0));
                Vector3 b3 = camera.WorldToScreenPoint(line.GetPosition(1));
                if (a3.z <= 0f || b3.z <= 0f)
                    continue;

                float distance = DistanceToSegmentSquared(pointer, a3, b3);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    selectedKey = pair.Key;
                }
            }

            if (selectedKey == null)
                return;

            var parts = selectedKey.Split('\n');
            if (parts.Length != 2 || !_state.Disconnect(parts[0], parts[1]))
                return;

            ClearThreadSelection();
            RebuildItems();
            _g.SaveCheckpoint();
            _g.Toast("Alt 클릭한 붉은 실을 해제했어요.");
        }

        private static float DistanceToSegmentSquared(Vector2 point, Vector3 start, Vector3 end)
        {
            Vector2 a = start;
            Vector2 b = end;
            Vector2 segment = b - a;
            float lengthSquared = segment.sqrMagnitude;
            if (lengthSquared <= 0.001f)
                return (point - a).sqrMagnitude;

            float t = Mathf.Clamp01(Vector2.Dot(point - a, segment) / lengthSquared);
            Vector2 closest = a + segment * t;
            return (point - closest).sqrMagnitude;
        }

        private void SetThreadSelectionOutline()
        {
            // 단서 카드를 선택해 실을 연결할 때도 카드 바깥에 별도 테두리를 추가하지 않는다.
            // 선택 상태는 기존 안내 문구와 연결 동작으로 구분한다.
        }

        private void ClearThreadSelection()
        {
            _threadFromItemId = null;
            foreach (var card in _cards.Values)
            {
                if (card == null) continue;
                var outline = card.GetComponent<Outline>();
                if (outline != null)
                    UnityEngine.Object.Destroy(outline);
            }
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

}
