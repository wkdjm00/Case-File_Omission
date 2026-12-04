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
    /// 최종 보고서 본문과 떠다니는 단서는 타자기를 확대한 3D 종이 위에 표시한다.
    /// 단서 이름 입력은 카메라 화면 아래쪽의 종이색 패널에서 받고 Enter로 적용한다.
    /// </summary>
    public sealed class FinalReportScreen
    {
        private const int MaxTrapWords = 5;
        private const float MaxPaperRise = 0.9f;
        private const float PaperPixelWidth = 920f;
        private const float EstimatedGlyphWidthPixels = 30f;
        private const float TextLineHeightPixels = 45f;
        private const float ReportTextVerticalOffsetPixels = 30f;
        // 종이 바랜 테두리를 피하는 실제 인쇄 가능 영역(종이 바깥선 기준 비율).
        private const float PrintableAreaLeft = 0.10f;
        private const float PrintableAreaRight = 0.90f;
        private const float PrintableAreaBottom = 0.235f;
        private const float PrintableAreaTop = 0.91f;
        private const float PrintableTextWidthPixels = PaperPixelWidth * (PrintableAreaRight - PrintableAreaLeft);
        // 글씨 시작점은 고정하고, 종이 Plane만 높이의 5%만큼 위로 올린다.
        private const float PaperTopRevealFraction = 0.05f;
        // 기존 글씨 크기(30 px)의 절반 높이만큼 종이와 글씨를 함께 추가 이동한다.
        private const float TextStartExtraHalfHeightPixels = 15f;

        private readonly PlaytestGame _g;
        private string _message = "";
        private int _shownLength;
        private FloatingWords _words;
        private TypewriterText _typewriter;
        private object _reportIdentity;

        private GameObject _paperCanvasObject;
        private Vector3 _paperStartPosition;
        private Vector3 _paperRiseAxis = Vector3.up;
        private float _paperLineHeightWorld;
        private Transform _paperSurface;
        private Vector3 _paperSurfaceStartPosition;
        private Vector3 _paperSurfaceOriginalPosition;
        private bool _hasOriginalPaperSurfacePosition;
        private Renderer _paperSurfaceRenderer;
        private Material[] _originalPaperMaterials;
        private bool _originalPaperRendererEnabled;
        private MeshFilter _paperSurfaceMeshFilter;
        private Mesh _originalPaperMesh;
        private Mesh _runtimePaperMesh;
        private Material _runtimePaperMaterial;
        private GameObject _generatedPaperPlane;
        private RectTransform _paper;
        private RectTransform _documentLayer;
        private RectTransform _writtenTextViewport;
        private RectTransform _entryPanelRoot;
        private RectTransform _floatingWordsCanvasRoot;
        private Texture2D _entryGradientTexture;
        private ScrollRect _scroll;
        private TMPro.TMP_InputField _input;
        private TMPro.TMP_Text _statusLabel;
        private float _paperPixelHeight = 1240f;

        public FinalReportScreen(PlaytestGame g) => _g = g;
        private GameSession S => _g.Session;
        public bool IsOpen => _paperCanvasObject != null;
        public bool IsTyping => _typewriter != null && _typewriter.IsTyping;
        public bool CanEnterTrailerAnswer => _input != null && _input.interactable && _input.gameObject.activeInHierarchy;

        /// <summary>현재 보고서 빈칸 묶음에서 아직 제출하지 않은 정답 이름을 읽기만 한다(게임 상태는 바꾸지 않는다).</summary>
        public string NextTrailerAnswer
        {
            get
            {
                var report = S?.FinalReport?.Report;
                if (report == null || report.IsComplete || report.CurrentGroupBlankIndices == null)
                    return null;

                foreach (int index in report.CurrentGroupBlankIndices)
                {
                    if (index < 0 || index >= report.Blanks.Count) continue;
                    var blank = report.Blanks[index];
                    string next = blank.AcceptedClueNames.FirstOrDefault(name => !blank.CollectedClueNames.Contains(name));
                    if (!string.IsNullOrWhiteSpace(next)) return next;
                }
                return null;
            }
        }

        /// <summary>
        /// F8 녹화용 입력 재생. 실제 보고서 TMP_InputField에 글자별로 표시하고
        /// 플레이어 Enter와 같은 onSubmit 이벤트를 발생시킨다. 보고서 판정은 기존 SubmitInput만 수행한다.
        /// </summary>
        public IEnumerator TypeAnswerForTrailer(string answer, float characterDelay = 0.085f)
        {
            if (string.IsNullOrWhiteSpace(answer) || !CanEnterTrailerAnswer)
                yield break;

            var input = _input;
            input.SetTextWithoutNotify("");
            input.Select();
            input.ActivateInputField();
            yield return null;

            foreach (char character in answer)
            {
                if (input == null || _input != input || !input.interactable)
                    yield break;

                input.text += character;
                if (characterDelay > 0f)
                    yield return new WaitForSecondsRealtime(characterDelay);
            }

            if (input != null && _input == input && input.interactable)
                input.onSubmit.Invoke(input.text);
        }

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

        /// <summary>
        /// F8 영상 마지막 장면 전용: 타자기에 빈 종이만 끼운 최종 보고서 화면을 띄운다(글이 써지기 직전).
        /// 잠금 안내·본문·입력란은 만들지 않고 보고서 상태도 바꾸지 않는다. 정리는 CloseWindow가 한다.
        /// </summary>
        public bool OpenBlankForTrailer()
        {
            _g.CloseWindow();
            if (_g.Desk == null || _g.Desk.RoomRoot == null || _g.Desk.Typewriter == null || _g.MainCamera == null)
                return false;
            CreateWorldPaper();
            Ui.Rect(_g.WindowLayer, "FinalReportActiveBlocker");
            _documentLayer = Ui.Stretch(Ui.Rect(_paper, "DocumentLayer"));
            return true;
        }

        /// <summary>Escape 또는 다른 화면으로 전환할 때 종이를 접는다.</summary>
        public void Close()
        {
            _g.ExitFinalReport();
        }

        /// <summary>PlaytestGame이 다른 화면으로 전환할 때 월드 공간 종이를 제거한다.</summary>
        public void DestroyVisual()
        {
            if (_rebuildRoutine != null)
            {
                _g.StopCoroutine(_rebuildRoutine);
                _rebuildRoutine = null;
            }
            if (_paperCanvasObject != null)
                UnityEngine.Object.Destroy(_paperCanvasObject);
            _paperCanvasObject = null;

            // 종이는 사용자가 배치한 Plane을 사용한다. 보고서 창을 닫을 때 원본 위치·메쉬·재질을 되돌린다.
            if (_paperSurface != null && _hasOriginalPaperSurfacePosition)
                _paperSurface.position = _paperSurfaceOriginalPosition;
            if (_paperSurfaceMeshFilter != null && _originalPaperMesh != null)
                _paperSurfaceMeshFilter.sharedMesh = _originalPaperMesh;
            if (_paperSurfaceRenderer != null)
            {
                if (_originalPaperMaterials != null)
                    _paperSurfaceRenderer.sharedMaterials = _originalPaperMaterials;
                _paperSurfaceRenderer.enabled = _originalPaperRendererEnabled;
            }

            if (_runtimePaperMesh != null)
                UnityEngine.Object.Destroy(_runtimePaperMesh);
            if (_runtimePaperMaterial != null)
                UnityEngine.Object.Destroy(_runtimePaperMaterial);
            if (_generatedPaperPlane != null)
                UnityEngine.Object.Destroy(_generatedPaperPlane);

            _paperSurface = null;
            _paperSurfaceRenderer = null;
            _originalPaperMaterials = null;
            _paperSurfaceMeshFilter = null;
            _originalPaperMesh = null;
            _runtimePaperMesh = null;
            _runtimePaperMaterial = null;
            _generatedPaperPlane = null;
            _hasOriginalPaperSurfacePosition = false;

            if (_entryPanelRoot != null)
                UnityEngine.Object.Destroy(_entryPanelRoot.gameObject);
            _entryPanelRoot = null;
            if (_entryGradientTexture != null)
                UnityEngine.Object.Destroy(_entryGradientTexture);
            _entryGradientTexture = null;

            if (_floatingWordsCanvasRoot != null)
                UnityEngine.Object.Destroy(_floatingWordsCanvasRoot.gameObject);
            _floatingWordsCanvasRoot = null;

            _paper = null;
            _documentLayer = null;
            _writtenTextViewport = null;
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

        private static T SelfOrChild<T>(Transform t) where T : Component
        {
            var own = t.GetComponent<T>();
            return own != null ? own : t.GetComponentInChildren<T>(true);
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
            var sceneTransforms = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include)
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

            Bounds typewriterBounds;
            if (renderers.Length > 0)
            {
                typewriterBounds = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++)
                    typewriterBounds.Encapsulate(renderers[i].bounds);
            }
            else
            {
                typewriterBounds = new Bounds(typewriter.position, new Vector3(0.8f, 0.35f, 0.5f));
            }

            var paperTexture = _g.Art != null ? _g.Art.ReportWriting : null;
            Transform paperAnchor = FindPaperAnchor();
            // 에디터의 GetComponent는 없을 때 '가짜 null'을 돌려줘 ??가 동작하지 않으므로 Unity null 비교로 고른다.
            MeshFilter anchorMeshFilter = paperAnchor != null ? SelfOrChild<MeshFilter>(paperAnchor) : null;
            Renderer anchorRenderer = anchorMeshFilter != null
                ? SelfOrChild<Renderer>(anchorMeshFilter.transform)
                : paperAnchor != null ? SelfOrChild<Renderer>(paperAnchor) : null;

            Vector3 pageRight = Vector3.right;
            Vector3 pageUp = Vector3.up;
            Vector3 towardCamera = -_g.MainCamera.transform.forward;
            Vector3 paperCenter = typewriter.position;
            float paperWidthWorld = 0f;
            float paperHeightWorld = 0f;
            bool pageUpUsesLocalX = false;
            bool flipTextureU = false;
            bool flipTextureV = false;

            // 사용자가 배치한 Plane의 실제 메쉬 크기를 보고 가로축·세로축을 판정한다.
            // Unity Plane(XZ)와 Quad(XY)를 모두 지원하며, 오브젝트 회전·비균등 스케일까지 계산한다.
            if (paperAnchor != null && anchorMeshFilter != null && anchorMeshFilter.sharedMesh != null && anchorRenderer != null)
            {
                paperAnchor = anchorMeshFilter.transform;
                var mesh = anchorMeshFilter.sharedMesh;
                var meshSize = mesh.bounds.size;

                Vector3 localXAxis = anchorMeshFilter.transform.TransformVector(Vector3.right * meshSize.x);
                Vector3 localOtherAxis;
                if (meshSize.z >= meshSize.y)
                    localOtherAxis = anchorMeshFilter.transform.TransformVector(Vector3.forward * meshSize.z);
                else
                    localOtherAxis = anchorMeshFilter.transform.TransformVector(Vector3.up * meshSize.y);

                if (localXAxis.sqrMagnitude < 0.000001f || localOtherAxis.sqrMagnitude < 0.000001f)
                {
                    paperAnchor = null;
                }
                else
                {
                    var camera = _g.MainCamera.transform;
                    pageUpUsesLocalX = Mathf.Abs(Vector3.Dot(localXAxis.normalized, camera.up))
                        >= Mathf.Abs(Vector3.Dot(localOtherAxis.normalized, camera.up));

                    Vector3 rawPageUp = pageUpUsesLocalX ? localXAxis.normalized : localOtherAxis.normalized;
                    Vector3 rawPageRight = pageUpUsesLocalX ? localOtherAxis.normalized : localXAxis.normalized;
                    paperWidthWorld = pageUpUsesLocalX ? localOtherAxis.magnitude : localXAxis.magnitude;
                    paperHeightWorld = pageUpUsesLocalX ? localXAxis.magnitude : localOtherAxis.magnitude;

                    flipTextureU = Vector3.Dot(rawPageRight, camera.right) < 0f;
                    flipTextureV = Vector3.Dot(rawPageUp, camera.up) < 0f;
                    pageRight = flipTextureU ? -rawPageRight : rawPageRight;
                    pageUp = flipTextureV ? -rawPageUp : rawPageUp;

                    var surfaceNormal = Vector3.Cross(pageRight, pageUp).normalized;
                    towardCamera = _g.MainCamera.transform.position - paperAnchor.position;
                    if (Vector3.Dot(surfaceNormal, towardCamera) < 0f)
                        surfaceNormal = -surfaceNormal;
                    if (surfaceNormal.sqrMagnitude < 0.001f)
                        surfaceNormal = -camera.forward;

                    paperCenter = paperAnchor.position;
                    _paperSurface = paperAnchor;
                    _paperSurfaceOriginalPosition = paperCenter;
                    _hasOriginalPaperSurfacePosition = true;
                    _paperSurfaceRenderer = anchorRenderer;
                    _originalPaperMaterials = anchorRenderer.sharedMaterials;
                    _originalPaperRendererEnabled = anchorRenderer.enabled;
                    _paperSurfaceMeshFilter = anchorMeshFilter;
                    _originalPaperMesh = anchorMeshFilter.sharedMesh;

                    if (paperTexture != null && mesh.uv != null && mesh.uv.Length == mesh.vertexCount)
                    {
                        // 원본 Mesh와 사용자가 넣은 MeshCollider는 건드리지 않는다.
                        // MeshFilter에만 UV를 재배치한 복제 메쉬를 넣어 투명 종이 이미지를 올린다.
                        _runtimePaperMesh = UnityEngine.Object.Instantiate(mesh);
                        var originalUv = mesh.uv;
                        var writingUv = ReportScreen.WritingUv;
                        var mappedUv = new Vector2[originalUv.Length];
                        for (int i = 0; i < originalUv.Length; i++)
                        {
                            float sourceU = pageUpUsesLocalX ? originalUv[i].y : originalUv[i].x;
                            float sourceV = pageUpUsesLocalX ? originalUv[i].x : originalUv[i].y;
                            if (flipTextureU) sourceU = 1f - sourceU;
                            if (flipTextureV) sourceV = 1f - sourceV;
                            mappedUv[i] = new Vector2(
                                writingUv.x + sourceU * writingUv.width,
                                writingUv.y + sourceV * writingUv.height);
                        }
                        _runtimePaperMesh.uv = mappedUv;
                        _runtimePaperMesh.name = "FinalReportPaperPlaneUV";
                        anchorMeshFilter.sharedMesh = _runtimePaperMesh;

                        _runtimePaperMaterial = CreatePaperTextureMaterial(paperTexture);
                        var materials = anchorRenderer.sharedMaterials;
                        if (materials == null || materials.Length == 0)
                            materials = new[] { _runtimePaperMaterial };
                        else
                            materials[0] = _runtimePaperMaterial;
                        anchorRenderer.sharedMaterials = materials;
                        anchorRenderer.enabled = true;
                    }

                    _paperRiseAxis = pageUp.normalized;
                    // 종이와 글씨 Canvas를 함께 올린다. 기존 종이 노출량에 글씨 높이의 절반을 추가한다.
                    float halfGlyphHeightWorld = (paperWidthWorld / PaperPixelWidth) * TextStartExtraHalfHeightPixels;
                    Vector3 initialTopRevealOffset = _paperRiseAxis
                        * (paperHeightWorld * PaperTopRevealFraction + halfGlyphHeightWorld);
                    _paperSurfaceStartPosition = paperCenter + initialTopRevealOffset;
                    _paperSurface.position = _paperSurfaceStartPosition;
                    _paperStartPosition = paperCenter + surfaceNormal * 0.002f + initialTopRevealOffset;
                    Debug.Log($"[FinalReport] 실제 Plane '{paperAnchor.name}' 크기 사용: {paperWidthWorld:0.###} × {paperHeightWorld:0.###} m");
                }
            }
            else
            {
                paperAnchor = null;
                paperWidthWorld = 0f;
                paperHeightWorld = 0f;
            }

            // Plane이 없는 경우에만 타자기 크기에서 작은 대체 종이를 계산한다.
            if (paperAnchor == null)
            {
                var camera = _g.MainCamera.transform;
                pageRight = camera.right.normalized;
                pageUp = camera.up.normalized;
                towardCamera = -camera.forward.normalized;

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
                        IncludeProjection(renderer.bounds, pageRight, ref minRight, ref maxRight);
                        IncludeProjection(renderer.bounds, pageUp, ref minUp, ref maxUp);
                        IncludeProjection(renderer.bounds, towardCamera, ref minDepth, ref maxDepth);
                    }
                }
                else
                {
                    IncludeProjection(typewriterBounds, pageRight, ref minRight, ref maxRight);
                    IncludeProjection(typewriterBounds, pageUp, ref minUp, ref maxUp);
                    IncludeProjection(typewriterBounds, towardCamera, ref minDepth, ref maxDepth);
                }

                paperWidthWorld = Mathf.Clamp((maxRight - minRight) * 0.72f, 0.42f, 0.72f);
                paperHeightWorld = paperWidthWorld * 1.35f;
                float centerRight = (minRight + maxRight) * 0.5f;
                float platenDepth = maxDepth + 0.012f;
                paperCenter = pageRight * centerRight
                    + pageUp * (maxUp - (maxUp - minUp) * 0.22f)
                    + towardCamera * platenDepth;

                _paperRiseAxis = pageUp.normalized;
                float halfGlyphHeightWorld = (paperWidthWorld / PaperPixelWidth) * TextStartExtraHalfHeightPixels;
                Vector3 initialTopRevealOffset = _paperRiseAxis
                    * (paperHeightWorld * PaperTopRevealFraction + halfGlyphHeightWorld);
                _paperSurfaceStartPosition = paperCenter + initialTopRevealOffset;
                _paperStartPosition = paperCenter + initialTopRevealOffset;
                _generatedPaperPlane = VisualOnlyMeshFactory.Create(PrimitiveType.Quad);
                _generatedPaperPlane.name = "FinalReportPaperPlane_Fallback";
                _generatedPaperPlane.transform.position = _paperSurfaceStartPosition;
                _generatedPaperPlane.transform.rotation = Quaternion.LookRotation(
                    Vector3.Cross(pageRight, pageUp).normalized,
                    pageUp);
                _generatedPaperPlane.transform.localScale = new Vector3(paperWidthWorld, paperHeightWorld, 1f);

                if (paperTexture != null)
                {
                    var meshFilter = _generatedPaperPlane.GetComponent<MeshFilter>();
                    _originalPaperMesh = meshFilter.sharedMesh;
                    _runtimePaperMesh = UnityEngine.Object.Instantiate(_originalPaperMesh);
                    var uv = _runtimePaperMesh.uv;
                    var writingUv = ReportScreen.WritingUv;
                    for (int i = 0; i < uv.Length; i++)
                        uv[i] = new Vector2(
                            writingUv.x + uv[i].x * writingUv.width,
                            writingUv.y + uv[i].y * writingUv.height);
                    _runtimePaperMesh.uv = uv;
                    _runtimePaperMesh.name = "FinalReportFallbackPaperUV";
                    meshFilter.sharedMesh = _runtimePaperMesh;

                    _runtimePaperMaterial = CreatePaperTextureMaterial(paperTexture);
                    _generatedPaperPlane.GetComponent<Renderer>().sharedMaterial = _runtimePaperMaterial;
                }
            }

            paperWidthWorld = Mathf.Max(0.05f, paperWidthWorld);
            paperHeightWorld = Mathf.Max(0.05f, paperHeightWorld);
            float unitsPerPixel = paperWidthWorld / PaperPixelWidth;
            float paperPixelHeight = Mathf.Max(1f, PaperPixelWidth * paperHeightWorld / paperWidthWorld);
            _paperPixelHeight = paperPixelHeight;
            _paperLineHeightWorld = TextLineHeightPixels * unitsPerPixel;

            var canvasObject = new GameObject(
                "FinalReportTextOnPaper",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster));

            _paperCanvasObject = canvasObject;
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = _g.MainCamera;
            canvas.overrideSorting = true;
            canvas.sortingOrder = 51;

            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;
            scaler.referencePixelsPerUnit = 100f;

            var canvasRect = canvasObject.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(PaperPixelWidth, paperPixelHeight);
            canvasRect.position = _paperStartPosition;
            // 가로·세로축을 실제 Plane의 UV 방향과 맞춘다. 카메라 반대쪽에 캔버스 앞축을 두어 글씨가 좌우 반전되지 않게 한다.
            canvasRect.rotation = Quaternion.LookRotation(Vector3.Cross(pageRight, pageUp).normalized, pageUp);
            canvasRect.localScale = Vector3.one * unitsPerPixel;

            // 실제 종이 텍스처는 Plane 렌더러가 그리고, 이 캔버스에는 글씨·빈칸·입력선만 올린다.
            _paper = Ui.Stretch(Ui.Rect(canvasRect, "PhysicalPaperTextLayer"));
        }

        private static Material CreatePaperTextureMaterial(Texture2D texture)
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Transparent");
            var material = new Material(shader);
            material.mainTexture = texture;
            material.color = Color.white;
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
            if (material.HasProperty("_Surface")) material.SetFloat("_Surface", 1f);
            if (material.HasProperty("_Blend")) material.SetFloat("_Blend", 0f);
            if (material.HasProperty("_SrcBlend"))
                material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (material.HasProperty("_DstBlend"))
                material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (material.HasProperty("_ZWrite")) material.SetFloat("_ZWrite", 0f);
            if (material.HasProperty("_Cull")) material.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return material;
        }

        private void UpdatePaperRise(int shownLength, string fullText)
        {
            if (_paperCanvasObject == null || _typewriter == null || _typewriter.Target == null)
                return;

            var target = _typewriter.Target;
            var textInfo = target.textInfo;
            int safeLength = Mathf.Clamp(shownLength, 0, fullText != null ? fullText.Length : 0);
            if (safeLength <= 0 || textInfo == null || textInfo.characterInfo == null
                || textInfo.characterCount <= 0 || textInfo.lineInfo == null || textInfo.lineCount <= 0)
                return;

            // 추정 글자 수가 아니라 TextMeshPro가 실제 배치한 마지막 글자의 줄 번호를 사용한다.
            // 같은 줄에서 여러 번 OnProgress가 호출되어도 줄 번호가 같으므로 추가 급지가 발생하지 않는다.
            int characterIndex = Mathf.Clamp(safeLength - 1, 0, textInfo.characterCount - 1);
            int printedLineIndex = Mathf.Max(0, textInfo.characterInfo[characterIndex].lineNumber);
            int lineInfoIndex = Mathf.Clamp(printedLineIndex, 0, textInfo.lineCount - 1);

            // 현재 글꼴·실제 줄 간격을 월드 단위로 환산해 정확히 한 줄만큼 급지한다.
            float lineHeightPixels = textInfo.lineInfo[lineInfoIndex].lineHeight;
            if (lineHeightPixels > 0.001f)
            {
                float measuredWorldHeight = target.rectTransform
                    .TransformVector(Vector3.up * lineHeightPixels).magnitude;
                if (measuredWorldHeight > 0.0001f)
                    _paperLineHeightWorld = measuredWorldHeight;
            }

            float rise = Mathf.Min(MaxPaperRise, printedLineIndex * _paperLineHeightWorld);
            Vector3 offset = _paperRiseAxis * rise;

            // 위치를 누적 이동하지 않고 시작 위치 + 실제 줄 번호로 계산한다.
            // 같은 줄에서 콜백이 여러 번 오더라도 종이는 두 번 올라가지 않는다.
            if (_paperSurface != null)
                _paperSurface.position = _paperSurfaceStartPosition + offset;
            if (_generatedPaperPlane != null)
                _generatedPaperPlane.transform.position = _paperSurfaceStartPosition + offset;
            _paperCanvasObject.transform.position = _paperStartPosition + offset;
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

        /// <summary>종이 위 본문·떠다니는 단서를 만들고, 입력 패널은 화면 아래쪽에 별도로 만든다.</summary>
        private void BuildDocument(GameSession s)
        {
            if (_documentLayer == null)
                _documentLayer = Ui.Stretch(Ui.Rect(_paper, "DocumentLayer"));
            else
                Ui.Clear(_documentLayer);

            if (_floatingWordsCanvasRoot != null)
                UnityEngine.Object.Destroy(_floatingWordsCanvasRoot.gameObject);
            _floatingWordsCanvasRoot = null;

            _input = null;
            _statusLabel = null;
            _scroll = null;
            _typewriter = null;
            _words = null;
            _writtenTextViewport = null;
            if (_entryPanelRoot != null)
                UnityEngine.Object.Destroy(_entryPanelRoot.gameObject);
            _entryPanelRoot = null;
            if (_entryGradientTexture != null)
                UnityEngine.Object.Destroy(_entryGradientTexture);
            _entryGradientTexture = null;

            var report = s.FinalReport.Report;
            string full = report.GetTypedTextUntilCurrentStop();
            UpdatePaperRise(_shownLength, full);

            // 고정 높이의 텍스트 영역을 사용한다. 글자 하나 입력될 때마다 레이아웃 크기가 달라지지 않도록
            // ContentSizeFitter/자동 글꼴 크기 변경을 사용하지 않아 본문이 깜박이거나 옅어지지 않는다.
            // 종이의 바랜 가장자리에서 떨어진 안쪽 인쇄 영역을 사용한다.
            // 첫 글자는 종이 바깥선이 아니라 이 인쇄 영역의 왼쪽 위에서 시작한다.
            // 본문 시작점을 30px 위로 이동하되, 마스크도 같은 만큼 위로 넓혀 제목이 잘리지 않게 한다.
            float shiftedPrintableTop = PrintableAreaTop + ReportTextVerticalOffsetPixels / _paperPixelHeight;
            var textViewport = Ui.Anchor(
                Ui.Rect(_documentLayer, "WrittenTextViewport"),
                PrintableAreaLeft, PrintableAreaBottom, PrintableAreaRight, shiftedPrintableTop);
            _writtenTextViewport = textViewport;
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
            float viewportHeightPixels = _paperPixelHeight * (shiftedPrintableTop - PrintableAreaBottom);
            content.sizeDelta = new Vector2(0f, Mathf.Max(viewportHeightPixels, EstimateTextHeight(full)));

            _scroll.viewport = viewport;
            _scroll.content = content;
            // 타이핑 중에는 ScrollRect가 글씨만 따로 움직이지 않는다.
            // 종이 급지는 UpdatePaperRise 하나로만 처리하고, 스크롤은 사용자가 직접 읽을 때 사용한다.
            _scroll.verticalNormalizedPosition = 1f;

            var paperText = Ui.Label(content, "", 30, new Color(0.045f, 0.025f, 0.012f, 1f), TextAnchor.UpperLeft);
            // 글씨는 확장된 본문 영역의 위쪽에서 시작하므로 별도 이동 오프셋을 주지 않는다.
            Ui.Stretch(paperText.rectTransform, 0f, 0f, 0f, 0f);
            paperText.richText = false;
            paperText.color = new Color(0.045f, 0.025f, 0.012f, 1f);
            paperText.enableAutoSizing = false;
            paperText.textWrappingMode = TMPro.TextWrappingModes.Normal;
            paperText.overflowMode = TMPro.TextOverflowModes.Overflow;
            paperText.lineSpacing = 2f;
            paperText.margin = new Vector4(0f, 0f, 0f, 0f);

            _typewriter = paperText.gameObject.AddComponent<TypewriterText>();
            _typewriter.Target = paperText;
            _g.ApplyTypewriterBreakSounds(_typewriter);
            _typewriter.TypingLoopSound = _g.TypewriterPrintingSound;
            _typewriter.FullText = full;
            _typewriter.StartLength = Mathf.Min(_shownLength, full.Length);
            _typewriter.OnProgress = n =>
            {
                _shownLength = n;
                UpdatePaperRise(n, full);
            };

            if (!report.IsComplete)
            {
                // 붉은 단서는 종이 캔버스가 아니라 화면 전체의 별도 레이어에 둔다.
                // 종이의 화면상 경계를 계산해 단어가 종이 바깥 주변 배경에서 움직이게 한다.
                var wordsCanvasRoot = Ui.Stretch(Ui.Rect(_g.WindowLayer, "FinalReportFloatingWordsCanvas"));
                _floatingWordsCanvasRoot = wordsCanvasRoot;
                var wordsCanvas = wordsCanvasRoot.gameObject.AddComponent<Canvas>();
                wordsCanvas.overrideSorting = true;
                wordsCanvas.sortingOrder = 60;
                wordsCanvasRoot.gameObject.AddComponent<GraphicRaycaster>();

                var wordsArea = Ui.Stretch(Ui.Rect(wordsCanvasRoot, "FloatingWords"));
                Canvas.ForceUpdateCanvases();
                _words = wordsArea.gameObject.AddComponent<FloatingWords>();
                _words.Area = wordsArea;
                _words.Paper = _paperCanvasObject.GetComponent<RectTransform>();
                _words.PaperText = paperText;
                _words.ProjectionCamera = _g.MainCamera;
                _words.Font = Ui.Font;
                _words.Build(
                    WordsForCurrentStop(report),
                    GameSession.StableSeed("ui404:" + report.CurrentGroupBlankIndices.FirstOrDefault()));
                // 붉은 단서 글씨는 보고서 본문 타이핑이 끝난 뒤에만 나타난다.
                wordsArea.gameObject.SetActive(false);
                _typewriter.OnFinished = () =>
                {
                    UpdatePaperRise(_shownLength, full);
                    if (_words != null && wordsArea != null)
                        wordsArea.gameObject.SetActive(true);
                };
            }

            int filled = report.Blanks.Count(b => b.IsFilled);
            string status = report.IsComplete
                ? "보고서 완성 — Esc를 누르면 전화가 연결된다."
                : $"빈칸 {filled}/{report.Blanks.Count}  ·  {_message}";

            // 진행 문구는 이전처럼 종이 위 아래쪽에 둔다. 단서 이름 입력만 화면 하단 대사 배경으로 분리한다.
            _statusLabel = Ui.Label(_documentLayer, status, 22, ReportScreen.Ink, TextAnchor.MiddleLeft);
            Ui.Anchor(_statusLabel.rectTransform, 0.09f, 0.165f, 0.91f, 0.215f);
            if (report.IsComplete) return;

            BuildCameraEntryPanel();
            _scroll.verticalNormalizedPosition = 1f;
        }

        /// <summary>전화 수신 시 조직 대사 뒤에 깔리는 흐릿한 번짐처럼, 화면 아래 입력 영역의 배경만 만든다.</summary>
        /// <summary>전화 대화창처럼 아래쪽이 진하고, 본문 시작점 아래에서 사라지는 입력 배경.</summary>
        private void BuildCameraEntryPanel()
        {
            if (_g.WindowLayer == null) return;

            var entryLayer = Ui.Stretch(Ui.Rect(_g.WindowLayer, "FinalReportDialogueLayer"));
            _entryPanelRoot = entryLayer;
            var entryCanvas = entryLayer.gameObject.AddComponent<Canvas>();
            entryCanvas.overrideSorting = true;
            entryCanvas.sortingOrder = 70;
            entryLayer.gameObject.AddComponent<GraphicRaycaster>();

            Canvas.ForceUpdateCanvases();

            // 종이의 실제 화면상 본문 시작선을 계산해, 그보다 조금 아래까지만 그라데이션을 올린다.
            float gradientHeight = GetEntryGradientHeight(entryLayer);
            var gradient = Ui.Rect(entryLayer, "FinalReportBottomGradient");
            gradient.anchorMin = new Vector2(0f, 0f);
            gradient.anchorMax = new Vector2(1f, 0f);
            gradient.pivot = new Vector2(0.5f, 0f);
            gradient.anchoredPosition = Vector2.zero;
            gradient.sizeDelta = new Vector2(0f, gradientHeight);

            var gradientImage = gradient.gameObject.AddComponent<RawImage>();
            _entryGradientTexture = CreateEntryGradientTexture();
            gradientImage.texture = _entryGradientTexture;
            gradientImage.color = new Color(0f, 0f, 0f, 0.98f);
            gradientImage.raycastTarget = false;
            gradient.SetAsFirstSibling();
            gradient.gameObject.SetActive(true);

            // 입력문과 밑줄은 기존 위치·디자인을 유지한다.
            var inputRect = Ui.Anchor(Ui.Rect(entryLayer, "ClueEntryLine"), 0.24f, 0.035f, 0.76f, 0.095f);
            var transparentBackground = inputRect.gameObject.AddComponent<Image>();
            transparentBackground.color = Color.clear;
            transparentBackground.raycastTarget = true;

            _input = Ui.InputOn(
                inputRect,
                "단서 이름을 종이에 입력",
                "",
                false,
                28,
                new Color(0.95f, 0.94f, 0.86f, 1f),
                new Color(0.68f, 0.70f, 0.62f, 0.95f),
                new Vector4(8f, 4f, 8f, 4f));
            _input.targetGraphic = transparentBackground;
            _input.caretColor = new Color(0.92f, 0.28f, 0.20f, 1f);
            _input.selectionColor = new Color(0.7f, 0.3f, 0.2f, 0.28f);
            _input.lineType = TMPro.TMP_InputField.LineType.SingleLine;
            _input.onSubmit.AddListener(_ => SubmitInput());
            // 플레이어가 단서 이름을 칠 때 타자기 타건음을 낸다(겹쳐 재생하지 않는다).
            _input.onValueChanged.AddListener(_ => _g.PlayTypewriterKeySound());

            var underline = Ui.Anchor(Ui.Rect(entryLayer, "ClueEntryUnderline"), 0.24f, 0.029f, 0.76f, 0.031f);
            underline.gameObject.AddComponent<Image>().color = new Color(0.86f, 0.85f, 0.76f, 0.78f);

            _input.Select();
            _input.ActivateInputField();
        }

        private float GetEntryGradientHeight(RectTransform entryLayer)
        {
            // 전화 대화창의 하단 그라데이션 높이와 비슷한 크기를 기본값으로 사용한다.
            // 본문 시작선 계산에 실패해도 1px짜리 그라데이션으로 줄어들지 않게 한다.
            float preferredHeight = Mathf.Min(620f, entryLayer.rect.height * 0.58f);
            if (_writtenTextViewport == null || _g.MainCamera == null)
            {
                Debug.Log("[FinalReport] 입력 그라데이션: 기본 높이 사용");
                return preferredHeight;
            }

            var corners = new Vector3[4];
            _writtenTextViewport.GetWorldCorners(corners);
            Vector3 topCenter = (corners[1] + corners[2]) * 0.5f;
            Vector3 screenPoint = _g.MainCamera.WorldToScreenPoint(topCenter);
            if (screenPoint.z <= 0.01f)
            {
                Debug.LogWarning("[FinalReport] 본문 시작선이 카메라 뒤에 있어 입력 그라데이션 기본 높이를 사용합니다.");
                return preferredHeight;
            }

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                entryLayer, screenPoint, null, out Vector2 localTop))
            {
                Debug.LogWarning("[FinalReport] 본문 시작선 투영에 실패해 입력 그라데이션 기본 높이를 사용합니다.");
                return preferredHeight;
            }

            const float gapBelowTextStart = 8f;
            float allowedHeight = localTop.y - entryLayer.rect.yMin - gapBelowTextStart;

            // 계산된 값이 거의 0이면 투영 좌표가 비정상적인 것으로 보고 기본 높이로 대체한다.
            if (allowedHeight < 120f)
            {
                Debug.LogWarning($"[FinalReport] 본문 시작선 계산값이 너무 작습니다({allowedHeight:0}px). 기본 높이 사용.");
                return preferredHeight;
            }

            float result = Mathf.Min(preferredHeight, allowedHeight);
            Debug.Log($"[FinalReport] 입력 그라데이션 높이: {result:0}px (본문 시작선 아래 제한)");
            return result;
        }

        /// <summary>아래는 어둡게 유지하고 위쪽은 부드럽게 투명해지는 대화창 스타일 그라데이션.</summary>
        private static Texture2D CreateEntryGradientTexture()
        {
            const int height = 128;
            var texture = new Texture2D(1, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "FinalReportEntryGradient"
            };

            const float solidPortion = 0.56f;
            for (int y = 0; y < height; y++)
            {
                float t = y / (height - 1f);
                float alpha;
                if (t <= solidPortion)
                    alpha = 1f;
                else
                {
                    float fade = Mathf.InverseLerp(solidPortion, 1f, t);
                    alpha = 1f - (fade * fade * (3f - 2f * fade));
                }

                texture.SetPixel(0, y, new Color(1f, 1f, 1f, alpha));
            }

            texture.Apply();
            return texture;
        }

        private static int EstimateLineCount(string text)
        {
            if (string.IsNullOrEmpty(text)) return 1;

            int lines = 0;
            float charactersPerLine = PrintableTextWidthPixels / EstimatedGlyphWidthPixels;
            foreach (string line in text.Split('\n'))
                lines += Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(1, line.Length) / charactersPerLine));
            return Mathf.Max(1, lines);
        }

        private static float EstimateTextHeight(string text) =>
            EstimateLineCount(text) * TextLineHeightPixels + 50f;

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
                    if (_rebuildRoutine != null) _g.StopCoroutine(_rebuildRoutine);
                    _rebuildRoutine = _g.StartCoroutine(RebuildAfterWordFade(_paperCanvasObject));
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

        private Coroutine _rebuildRoutine;

        /// <summary>단어가 사라진 뒤 종이를 다시 그린다. 그사이 창을 닫았다 열어 종이가 바뀌었으면 새 종이에 두 번 그리지 않는다.</summary>
        private IEnumerator RebuildAfterWordFade(GameObject paperAtStart)
        {
            yield return new WaitForSeconds(0.85f);
            _rebuildRoutine = null;
            if (_paperCanvasObject == null || _paperCanvasObject != paperAtStart || _paper == null || S == null)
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
