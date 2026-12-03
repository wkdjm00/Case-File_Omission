using System.Collections;
using System.Collections.Generic;
using System.Linq;
using CaseFileOmission.Game;
using CaseFileOmission.MainCase;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 최종 보고서는 타자기를 확대한 3D 장면의 종이 위에 직접 표시한다.
    /// 화면 전체를 덮는 창이나 실행 버튼은 두지 않는다. 종이 아래 필기선에 단서 이름을 입력하고 Enter로 적용한다.
    /// </summary>
    public sealed class FinalReportScreen
    {
        private const int MaxTrapWords = 5;
        private const float PaperStartY = 2f;
        private const float PaperMaxY = 2.9f;
        private const float PaperPixelWidth = 920f;

        private readonly PlaytestGame _g;
        private string _message = "";
        private int _shownLength;
        private FloatingWords _words;
        private TypewriterText _typewriter;
        private object _reportIdentity;

        private GameObject _paperCanvasObject;
        private Vector3 _paperStartPosition;
        private RectTransform _paper;
        private RectTransform _documentLayer;
        private ScrollRect _scroll;
        private TMPro.TMP_InputField _input;
        private TMPro.TMP_Text _statusLabel;
        private bool _followTail = true;
        private bool _settingScrollPosition;
        private float _paperPixelHeight = 1240f;

        public FinalReportScreen(PlaytestGame g) => _g = g;
        private GameSession S => _g.Session;
        public bool IsOpen => _paperCanvasObject != null;

        public void Open()
        {
            if (!ReferenceEquals(_reportIdentity, S.FinalReport.Report))
            {
                _reportIdentity = S.FinalReport.Report;
                _shownLength = 0;
                _message = "";
            }
            Rebuild();
        }

        /// <summary>Escape 또는 다른 화면으로 전환할 때 종이를 접는다.</summary>
        public void Close()
        {
            _g.ExitFinalReport();
        }

        /// <summary>PlaytestGame이 다른 화면으로 전환할 때 월드 공간 종이를 제거한다.</summary>
        public void DestroyVisual()
        {
            if (_paperCanvasObject != null)
                UnityEngine.Object.Destroy(_paperCanvasObject);
            _paperCanvasObject = null;
            _paper = null;
            _documentLayer = null;
            _scroll = null;
            _input = null;
            _statusLabel = null;
            _typewriter = null;
            _words = null;
        }

        private void Rebuild()
        {
            _g.CloseWindow();
            var s = S;

            if (_g.Desk == null || _g.Desk.RoomRoot == null || _g.Desk.Typewriter == null || _g.MainCamera == null)
            {
                _g.Toast("타자기 종이를 배치할 수 없습니다. 메인화면 타자기 오브젝트를 확인하세요.");
                return;
            }

            CreateWorldPaper();

            // 이 빈 앵커는 화면을 그리지 않는다. 책상 오브젝트와 카메라 조작만 막는다.
            // 실제 종이·입력란은 확대된 타자기 앞에 있는 World Space Canvas다.
            Ui.Rect(_g.WindowLayer, "FinalReportActiveBlocker");

            _documentLayer = Ui.Stretch(Ui.Rect(_paper, "DocumentLayer"));
            if (!s.FinalReport.CanWriteFinalReport)
            {
                ShowLockedMessage(s);
                return;
            }

            BuildDocument(s);
        }

        private Transform FindPaperAnchor()
        {
            var root = _g.Desk != null ? _g.Desk.RoomRoot : null;
            var typewriter = _g.Desk != null ? _g.Desk.Typewriter : null;
            if (root == null || typewriter == null) return null;

            bool NearTypewriter(Transform t)
            {
                return t != null
                    && (t == typewriter
                        || t.IsChildOf(typewriter)
                        || Vector3.Distance(t.position, typewriter.position) <= 2.75f);
            }

            int NamePriority(Transform t)
            {
                string name = t.name.Replace("_", "").Replace("-", "").Replace(" ", "").ToLowerInvariant();
                if (name.Contains("finalreportpaper") || name.Contains("finalreportplane")) return 0;
                if (name.Contains("reportpaper") || name.Contains("reportplane")) return 1;
                if (name.Contains("typewriterpaper") || name.Contains("typewriterplane")) return 2;
                if (name == "plane") return 3;
                if (name.Contains("paper")) return 4;
                return 5;
            }

            // 우선 사용자가 배치한 종이 기준 Plane을 찾는다. 못 찾으면 타자기 모델에서 기본 크기·위치를 계산한다.
            var sceneTransforms = UnityEngine.Object.FindObjectsOfType<Transform>(true)
                .Where(t => t != null && t.gameObject.scene == root.gameObject.scene);
            return root.GetComponentsInChildren<Transform>(true)
                .Concat(sceneTransforms)
                .Distinct()
                .Where(t => t != root
                    && t != typewriter
                    && NearTypewriter(t)
                    && (t.name.IndexOf("paper", System.StringComparison.OrdinalIgnoreCase) >= 0
                        || t.name.IndexOf("plane", System.StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(NamePriority)
                .FirstOrDefault();
        }

        private void CreateWorldPaper()
        {
            var typewriter = _g.Desk.Typewriter;
            var renderers = typewriter.GetComponentsInChildren<Renderer>(true)
                .Where(r => r != null && r.enabled && r.gameObject.activeInHierarchy)
                .ToArray();

            Bounds bounds;
            if (renderers.Length > 0)
            {
                bounds = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++)
                    bounds.Encapsulate(renderers[i].bounds);
            }
            else
            {
                bounds = new Bounds(typewriter.position, new Vector3(0.8f, 0.35f, 0.5f));
            }

            Vector3 up = Vector3.up;
            Transform paperAnchor = FindPaperAnchor();
            Vector3 facingPoint = paperAnchor != null ? paperAnchor.position : bounds.center;
            Vector3 cameraOffset = _g.MainCamera.transform.position - facingPoint;
            Vector3 towardCamera = Vector3.ProjectOnPlane(cameraOffset, up);
            if (towardCamera.sqrMagnitude < 0.001f)
                towardCamera = Vector3.ProjectOnPlane(-_g.MainCamera.transform.forward, up);
            if (towardCamera.sqrMagnitude < 0.001f)
                towardCamera = Vector3.forward;
            Vector3 normal = towardCamera.normalized;

            // 사용자가 세워 둔 Plane이 종이 앵커라면 그 표면 방향을 우선한다.
            // 앵커가 수평인 경우(수직 방향과 노멀이 거의 평행)는 기본 카메라 정렬을 유지한다.
            if (paperAnchor != null)
            {
                Vector3 anchorNormal = paperAnchor.up.normalized;
                if (Mathf.Abs(Vector3.Dot(anchorNormal, Vector3.up)) < 0.65f)
                {
                    if (Vector3.Dot(anchorNormal, cameraOffset) < 0f)
                        anchorNormal = -anchorNormal;
                    normal = anchorNormal;

                    Vector3 anchorUp = Vector3.ProjectOnPlane(paperAnchor.forward, normal).normalized;
                    if (anchorUp.sqrMagnitude > 0.001f)
                    {
                        if (Vector3.Dot(anchorUp, Vector3.up) < 0f)
                            anchorUp = -anchorUp;
                        if (Mathf.Abs(Vector3.Dot(anchorUp, Vector3.up)) > 0.5f)
                            up = anchorUp;
                    }
                }
            }

            Vector3 right = Vector3.Cross(up, normal).normalized;
            if (right.sqrMagnitude < 0.001f)
                right = typewriter.right.normalized;

            float paperWidthWorld;
            float paperHeightWorld;
            Vector3 paperCenter;

            if (paperAnchor != null)
            {
                // 이 Plane은 위치·크기·방향 기준점으로만 사용한다. 보이는 종이는 아래 World Space Canvas가 그린다.
                var anchorRendererToHide = paperAnchor.GetComponent<Renderer>()
                    ?? paperAnchor.GetComponentInChildren<Renderer>(true);
                if (anchorRendererToHide != null)
                    anchorRendererToHide.enabled = false;

                var meshFilter = paperAnchor.GetComponent<MeshFilter>()
                    ?? paperAnchor.GetComponentInChildren<MeshFilter>(true);

                if (meshFilter != null && meshFilter.sharedMesh != null)
                {
                    Bounds meshBounds = meshFilter.sharedMesh.bounds;
                    Vector3 widthVector = meshFilter.transform.TransformVector(
                        Vector3.right * Mathf.Abs(meshBounds.size.x));
                    Vector3 heightVector = meshFilter.transform.TransformVector(
                        Vector3.forward * Mathf.Abs(meshBounds.size.z));

                    paperWidthWorld = Mathf.Abs(Vector3.Dot(widthVector, right));
                    if (paperWidthWorld < 0.05f) paperWidthWorld = widthVector.magnitude;
                    paperHeightWorld = Mathf.Abs(Vector3.Dot(heightVector, up));
                    if (paperHeightWorld < 0.05f) paperHeightWorld = heightVector.magnitude;
                }
                else
                {
                    var anchorRenderer = paperAnchor.GetComponent<Renderer>()
                        ?? paperAnchor.GetComponentInChildren<Renderer>(true);
                    if (anchorRenderer != null)
                    {
                        paperWidthWorld = Mathf.Max(0.2f, Vector3.Dot(anchorRenderer.bounds.size, new Vector3(
                            Mathf.Abs(right.x), Mathf.Abs(right.y), Mathf.Abs(right.z))));
                        paperHeightWorld = Mathf.Max(0.2f, anchorRenderer.bounds.size.y);
                    }
                    else
                    {
                        paperWidthWorld = 0.9f;
                        paperHeightWorld = paperWidthWorld * (1240f / PaperPixelWidth);
                    }
                }

                paperCenter = paperAnchor.position;
                Debug.Log($"[FinalReport] 종이 기준 오브젝트 '{paperAnchor.name}'의 위치와 크기를 사용합니다.");
            }
            else
            {
                float minRight = float.PositiveInfinity;
                float maxRight = float.NegativeInfinity;
                float minUp = float.PositiveInfinity;
                float maxUp = float.NegativeInfinity;
                float minDepth = float.PositiveInfinity;
                float maxDepth = float.NegativeInfinity;

                if (renderers.Length > 0)
                {
                    foreach (var renderer in renderers)
                    {
                        IncludeProjection(renderer.bounds, right, ref minRight, ref maxRight);
                        IncludeProjection(renderer.bounds, up, ref minUp, ref maxUp);
                        IncludeProjection(renderer.bounds, normal, ref minDepth, ref maxDepth);
                    }
                }
                else
                {
                    IncludeProjection(bounds, right, ref minRight, ref maxRight);
                    IncludeProjection(bounds, up, ref minUp, ref maxUp);
                    IncludeProjection(bounds, normal, ref minDepth, ref maxDepth);
                }

                paperWidthWorld = Mathf.Clamp((maxRight - minRight) * 1.45f, 0.78f, 1.05f);
                paperHeightWorld = paperWidthWorld * (1240f / PaperPixelWidth);
                float centerRight = (minRight + maxRight) * 0.5f;
                float platenDepth = maxDepth + 0.012f;
                Vector3 paperBottom = right * centerRight
                    + up * (maxUp - (maxUp - minUp) * 0.22f)
                    + normal * platenDepth;
                paperCenter = paperBottom + up * (paperHeightWorld * 0.5f);
            }

            // 종이 크기는 타자기 프리팹 안의 작은 Plane 크기에 끌려가지 않도록 고정한다.
            // 세로형 보고서 비율(920 × 1240)을 유지해 종이가 화면에서 작아지지 않게 한다.
            paperWidthWorld = 1.45f;
            paperHeightWorld = paperWidthWorld * (1240f / PaperPixelWidth);

            // 종이 아래쪽은 타자기 영역에 걸치고, 본문이 실제로 넘칠 때만 종이가 위로 공급된다.
            paperCenter.y = PaperStartY;
            paperCenter += normal * 0.018f;
            _paperStartPosition = paperCenter;
            _paperStartPosition.y = PaperStartY;

            float unitsPerPixel = paperWidthWorld / PaperPixelWidth;
            float paperPixelHeight = 1240f;
            _paperPixelHeight = paperPixelHeight;

            var canvasObject = new GameObject(
                "FinalReportPaperOnTypewriter",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster));

            _paperCanvasObject = canvasObject;
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = _g.MainCamera;
            canvas.overrideSorting = true;
            canvas.sortingOrder = 50;

            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;
            scaler.referencePixelsPerUnit = 100f;

            var canvasRect = canvasObject.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(PaperPixelWidth, paperPixelHeight);
            // Canvas의 가로축이 화면의 오른쪽과 일치하도록 방향을 잡아 글씨가 좌우 반전되지 않게 한다.
            canvasRect.position = _paperStartPosition;
            // normal은 종이에서 카메라를 향한다. +normal을 화면 앞면으로 두어 글자가 뒤집히거나 뒷면에 그려지지 않게 한다.
            canvasRect.rotation = Quaternion.LookRotation(normal, up);
            canvasRect.localScale = Vector3.one * unitsPerPixel;

            _paper = Ui.Stretch(Ui.Rect(canvasRect, "PhysicalPaper"));
            ReportScreen.Sheet(
                _paper,
                _g.Art != null ? _g.Art.ReportWriting : null,
                ReportScreen.WritingUv,
                new Color(0.97f, 0.945f, 0.875f, 1f));
        }

        private void UpdatePaperRise(int shownLength, string fullText)
        {
            if (_paperCanvasObject == null) return;

            int safeLength = Mathf.Clamp(shownLength, 0, fullText != null ? fullText.Length : 0);
            string visibleText = string.IsNullOrEmpty(fullText) ? string.Empty : fullText.Substring(0, safeLength);
            int visibleLineCapacity = Mathf.Max(1, Mathf.FloorToInt(_paperPixelHeight * (0.895f - 0.235f) / 45f));
            int overflowLines = Mathf.Max(0, EstimateLineCount(visibleText) - visibleLineCapacity);

            // 본문이 종이의 표시 영역을 넘은 줄 수만큼만 종이를 올린다. 한 줄도 넘지 않으면 전혀 움직이지 않는다.
            const float risePerOverflowLine = 0.045f;
            float rise = Mathf.Min(PaperMaxY - PaperStartY, overflowLines * risePerOverflowLine);
            Vector3 position = _paperStartPosition;
            position.y = PaperStartY + rise;
            _paperCanvasObject.transform.position = position;
        }

        private static void IncludeProjection(Bounds bounds, Vector3 axis, ref float min, ref float max)
        {
            Vector3 center = bounds.center;
            Vector3 extents = bounds.extents;
            for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
            for (int z = -1; z <= 1; z += 2)
            {
                Vector3 corner = center + Vector3.Scale(extents, new Vector3(x, y, z));
                float projection = Vector3.Dot(corner, axis);
                min = Mathf.Min(min, projection);
                max = Mathf.Max(max, projection);
            }
        }

        private void ShowLockedMessage(GameSession s)
        {
            var heading = Ui.Label(_paper, "최종 보고서를 작성할 수 없습니다.", 34, ReportScreen.Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(heading.rectTransform, 0.08f, 0.58f, 0.92f, 0.72f);

            var detail = Ui.Label(
                _paper,
                $"메인 사건 진행: {PlaytestGame.StageName(s.MainCase.CurrentStage)}\n" +
                "1~4단계의 진실을 밝혀 '설계자의 진실' 단계에 도달해야 합니다.",
                25,
                ReportScreen.InkDim,
                TextAnchor.MiddleCenter);
            Ui.Anchor(detail.rectTransform, 0.08f, 0.38f, 0.92f, 0.57f);

            var hint = Ui.Label(
                _paper,
                "확보한 메인 사건 단서: " +
                (s.MainCase.AcquiredClueNames.Count == 0
                    ? "없음"
                    : string.Join(", ", s.MainCase.AcquiredClueNames)),
                21,
                ReportScreen.Ink,
                TextAnchor.MiddleCenter);
            Ui.Anchor(hint.rectTransform, 0.08f, 0.20f, 0.92f, 0.35f);
        }

        /// <summary>종이 위 본문·떠다니는 단어·밑줄 입력칸을 한 번에 만든다. 화면/종이 자체는 다시 생성하지 않는다.</summary>
        private void BuildDocument(GameSession s)
        {
            if (_documentLayer == null)
                _documentLayer = Ui.Stretch(Ui.Rect(_paper, "DocumentLayer"));
            else
                Ui.Clear(_documentLayer);

            _input = null;
            _statusLabel = null;
            _scroll = null;
            _typewriter = null;
            _words = null;
            _followTail = true;

            var report = s.FinalReport.Report;
            string full = report.GetTypedTextUntilCurrentStop();
            UpdatePaperRise(_shownLength, full.Length);

            // 고정 높이의 텍스트 영역을 사용한다. 글자 하나 입력될 때마다 레이아웃 크기가 달라지지 않도록
            // ContentSizeFitter/자동 글꼴 크기 변경을 사용하지 않아 본문이 깜박이거나 옅어지지 않는다.
            var textViewport = Ui.Anchor(
                Ui.Rect(_documentLayer, "WrittenTextViewport"),
                0.085f, 0.235f, 0.915f, 0.895f);
            var viewportImage = textViewport.gameObject.AddComponent<Image>();
            viewportImage.color = new Color(1f, 1f, 1f, 0f);
            viewportImage.raycastTarget = true;

            _scroll = textViewport.gameObject.AddComponent<ScrollRect>();
            _scroll.horizontal = false;
            _scroll.vertical = true;
            _scroll.scrollSensitivity = 38f;
            _scroll.movementType = ScrollRect.MovementType.Clamped;

            var viewport = Ui.Stretch(Ui.Rect(textViewport, "Viewport"));
            viewport.gameObject.AddComponent<RectMask2D>();

            var content = Ui.Rect(viewport, "Content");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            float viewportHeightPixels = _paperPixelHeight * (0.895f - 0.235f);
            content.sizeDelta = new Vector2(0f, Mathf.Max(viewportHeightPixels, EstimateTextHeight(full)));

            _scroll.viewport = viewport;
            _scroll.content = content;
            SetScrollToTypedEnd(full, _shownLength);
            _scroll.onValueChanged.AddListener(position =>
            {
                if (_settingScrollPosition) return;
                // 사용자가 직접 스크롤한 경우에만 현재 입력 위치를 따라갈지 판단한다.
                float expected = GetScrollPosition(full, _shownLength, content.rect.height, viewport.rect.height);
                _followTail = Mathf.Abs(position.y - expected) < 0.025f;
            });

            var paperText = Ui.Label(content, "", 30, new Color(0.045f, 0.025f, 0.012f, 1f), TextAnchor.UpperLeft);
            Ui.Stretch(paperText.rectTransform, 18f, 12f, 18f, 12f);
            paperText.richText = false;
            paperText.color = new Color(0.045f, 0.025f, 0.012f, 1f);
            paperText.enableAutoSizing = false;
            paperText.textWrappingMode = TMPro.TextWrappingModes.Normal;
            paperText.overflowMode = TMPro.TextOverflowModes.Overflow;
            paperText.lineSpacing = 2f;
            paperText.margin = new Vector4(0f, 0f, 0f, 0f);

            _typewriter = paperText.gameObject.AddComponent<TypewriterText>();
            _typewriter.Target = paperText;
            _typewriter.FullText = full;
            _typewriter.StartLength = Mathf.Min(_shownLength, full.Length);
            _typewriter.OnProgress = n =>
            {
                _shownLength = n;
                UpdatePaperRise(n, full);
                if (_scroll != null && _followTail)
                    SetScrollToTypedEnd(full, n);
            };

            if (!report.IsComplete)
            {
                var wordsArea = Ui.Anchor(
                    Ui.Rect(_documentLayer, "FloatingWords"),
                    0.085f, 0.235f, 0.915f, 0.895f);
                _words = wordsArea.gameObject.AddComponent<FloatingWords>();
                _words.Area = wordsArea;
                _words.Paper = textViewport;
                _words.PaperText = paperText;
                _words.Font = Ui.Font;
                _words.Build(
                    WordsForCurrentStop(report),
                    GameSession.StableSeed("ui404:" + report.CurrentGroupBlankIndices.FirstOrDefault()));
                // 붉은 단서 글씨는 보고서 본문 타이핑이 끝난 뒤에만 나타난다.
                wordsArea.gameObject.SetActive(false);
                _typewriter.OnFinished = () =>
                {
                    UpdatePaperRise(_shownLength, full);
                    if (_scroll != null && _followTail)
                        SetScrollToTypedEnd(full, _shownLength);
                    if (_words != null && wordsArea != null)
                        wordsArea.gameObject.SetActive(true);
                };
            }

            int filled = report.Blanks.Count(b => b.IsFilled);
            string status = report.IsComplete
                ? "보고서 완성 — Esc를 누르면 전화가 연결된다."
                : $"빈칸 {filled}/{report.Blanks.Count}  ·  {_message}";

            _statusLabel = Ui.Label(_documentLayer, status, 22, ReportScreen.Ink, TextAnchor.MiddleLeft);
            Ui.Anchor(_statusLabel.rectTransform, 0.09f, 0.165f, 0.91f, 0.215f);
            if (report.IsComplete) return;

            // 보고서 작성 화면처럼 배경 상자·확인 버튼 없이 종이 위에 글을 쓰는 밑줄만 둔다.
            var inputRect = Ui.Anchor(Ui.Rect(_documentLayer, "ClueInputLine"), 0.115f, 0.075f, 0.885f, 0.135f);
            var transparentBackground = inputRect.gameObject.AddComponent<Image>();
            transparentBackground.color = new Color(1f, 1f, 1f, 0f);
            transparentBackground.raycastTarget = true;

            _input = Ui.InputOn(
                inputRect,
                "단서 이름을 종이에 입력",
                "",
                false,
                28,
                ReportScreen.Ink,
                new Color(0.36f, 0.29f, 0.22f, 1f),
                new Vector4(8f, 4f, 8f, 4f));
            _input.targetGraphic = transparentBackground;
            _input.caretColor = ReportScreen.InkRed;
            _input.selectionColor = new Color(0.7f, 0.3f, 0.2f, 0.28f);
            _input.lineType = TMPro.TMP_InputField.LineType.SingleLine;
            _input.onSubmit.AddListener(_ => SubmitInput());

            var underline = Ui.Anchor(Ui.Rect(_documentLayer, "ClueInputUnderline"), 0.115f, 0.071f, 0.885f, 0.073f);
            underline.gameObject.AddComponent<Image>().color = ReportScreen.InkDim;

            SetScrollToTypedEnd(full, _shownLength);
            _input.Select();
            _input.ActivateInputField();
        }

        private static int EstimateLineCount(string text)
        {
            if (string.IsNullOrEmpty(text)) return 1;

            int lines = 0;
            foreach (string line in text.Split('\n'))
                lines += Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(1, line.Length) / 26f));
            return Mathf.Max(1, lines);
        }

        private static float EstimateTextHeight(string text) =>
            EstimateLineCount(text) * 45f + 50f;

        private static float GetScrollPosition(string fullText, int shownLength, float contentHeight, float viewportHeight)
        {
            if (contentHeight <= viewportHeight + 1f) return 1f;

            int safeLength = Mathf.Clamp(shownLength, 0, fullText != null ? fullText.Length : 0);
            string typedText = string.IsNullOrEmpty(fullText) ? string.Empty : fullText.Substring(0, safeLength);
            float typedHeight = EstimateTextHeight(typedText);
            if (typedHeight <= viewportHeight) return 1f;

            float maxScroll = Mathf.Max(1f, contentHeight - viewportHeight);
            float desiredOffset = typedHeight - viewportHeight;
            return Mathf.Clamp01(1f - desiredOffset / maxScroll);
        }

        private void SetScrollToTypedEnd(string fullText, int shownLength)
        {
            if (_scroll == null || _scroll.content == null || _scroll.viewport == null) return;

            float position = GetScrollPosition(
                fullText,
                shownLength,
                _scroll.content.rect.height,
                _scroll.viewport.rect.height);
            _settingScrollPosition = true;
            _scroll.verticalNormalizedPosition = position;
            _settingScrollPosition = false;
        }

        private void SubmitInput()
        {
            if (_input == null || S == null)
                return;

            string answer = _input.text;
            if (string.IsNullOrWhiteSpace(answer))
            {
                _input.ActivateInputField();
                return;
            }

            var report = S.FinalReport.Report;
            var outcome = S.WriteFinalReport(answer.Trim());
            _message = OutcomeText(outcome);

            if (_statusLabel != null)
            {
                int filled = report.Blanks.Count(b => b.IsFilled);
                _statusLabel.text = report.IsComplete
                    ? "보고서 완성 — Esc를 누르면 전화가 연결된다."
                    : $"빈칸 {filled}/{report.Blanks.Count}  ·  {_message}";
            }

            if (outcome == FillBlankOutcome.PartiallyFilled)
            {
                _words?.Remove(MainCaseClueNames.ResolveCanonical(answer, ignoreWhitespace: true));
                _words?.Remove(answer.Trim());
                _input.SetTextWithoutNotify("");
                _input.ActivateInputField();
                return;
            }

            if (outcome == FillBlankOutcome.Filled)
            {
                _input.interactable = false;
                if (_words != null)
                {
                    var oldWords = _words;
                    _words = null;
                    oldWords.FadeOutAndDestroy();
                    _g.StartCoroutine(RebuildAfterWordFade());
                }
                else
                {
                    BuildDocument(S);
                }

                if (report.IsComplete)
                    _g.Log("최종 보고서 완성 — 수화기 질문으로 이어진다.");
                return;
            }

            _input.SetTextWithoutNotify("");
            _input.ActivateInputField();
        }

        private IEnumerator RebuildAfterWordFade()
        {
            yield return new WaitForSeconds(0.85f);
            if (_paperCanvasObject == null || _paper == null || S == null)
                yield break;
            BuildDocument(S);
        }

        private IEnumerable<string> WordsForCurrentStop(FinalReportState report)
        {
            var current = report.CurrentGroupBlankIndices.Select(i => report.Blanks[i]).ToList();
            var core = current
                .SelectMany(b => b.AcceptedClueNames.Where(n => !b.CollectedClueNames.Contains(n)))
                .Distinct()
                .ToList();

            // 진행 추적용 키/영문 출처 ID는 단서 이름이 아니므로 함정 단어에서 제외한다.
            var traps = S.MainCase.AcquiredClueNames
                .Where(n => !core.Contains(n) && !n.Contains('#') && n.Any(ch => ch >= 0xAC00 && ch <= 0xD7A3))
                .OrderBy(n => GameSession.StableSeed("trap:" + n + current.FirstOrDefault()?.Index))
                .Take(MaxTrapWords);

            return core.Concat(traps).OrderBy(n => GameSession.StableSeed("order:" + n));
        }

        private static string OutcomeText(FillBlankOutcome outcome) => outcome switch
        {
            FillBlankOutcome.Filled => "맞았다 — 떠다니던 글자가 종이 위에 기록된다.",
            FillBlankOutcome.PartiallyFilled => "맞는 단서다. 이 문장에 필요한 나머지 단서도 입력하라.",
            FillBlankOutcome.AlreadyFilled => "이미 채운 칸이다.",
            FillBlankOutcome.AlreadyCollected => "이미 입력한 단서다.",
            FillBlankOutcome.IncorrectClueName => "이 칸에 맞지 않는 단서 이름이다.",
            FillBlankOutcome.ClueNotAcquired => "아직 확보하지 않은 단서다.",
            FillBlankOutcome.BlankNotConfigured => "이 칸의 정답이 설정되지 않았다(기획 데이터 필요).",
            _ => outcome.ToString()
        };
    }
}
