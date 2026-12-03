using System;
using System.Collections.Generic;
using System.Linq;
using CaseFileOmission.Game;
using CaseFileOmission.Meeting;
using UnityEngine;
using UnityEngine.EventSystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 회의 공간(회의 카드게임 기획 §5·§6, 사용자 지정 2026-12-01). 집과 멀리 떨어진 검은 원형 공간에
    /// 참가자마다 작은 개인 연설대를 원형으로 두고(앞면이 가운데), 그 뒤에 게임말(몸체+오브젝트 헤드)을 세운다.
    /// 가운데는 실제로 제시된 카드만 놓는다. 배경은 거친 회색 질감이 빠르게 바뀌고 희미한 먼지가 빠르게 지나간다.
    /// 연설대는 정식 모델이 없어 임시 상자로 만든다(TEST_TEMP).
    /// </summary>
    public sealed class MeetingStage : MonoBehaviour
    {
        private static readonly Vector3 Origin = new Vector3(0, -300f, 0);
        private const float Radius = 2.6f;
        private const float LecternHeight = 0.55f;

        public Texture2D Background;
        /// <summary>개인 연설대 모델(높이 1 m, 말하는 쪽 -Z·앞면 +Z). 없으면 임시 상자.</summary>
        public GameObject LecternPrefab;
        /// <summary>연설대 크기 배율: 다른 가구처럼 말 1 m = 사람 1.7 m 비율.</summary>
        private const float LecternScale = 0.6f;
        public Texture2D CardSheet;
        public Rect CardFrontUv;
        public Action<string, bool> OnTableCardClicked;

        private Camera _cam;
        private Transform _root, _seatsRoot, _cardsRoot;
        private Renderer _background;
        private float _nextScratch;
        private string _builtKey;
        private readonly Dictionary<string, Transform> _bubbles = new Dictionary<string, Transform>();
        private readonly List<string> _cardKeys = new List<string>();

        public bool IsShown => _root != null && _root.gameObject.activeSelf;

        private void Update()
        {
            // 배경 질감은 표시 중일 때만 빠르게 바꾼다.
            if (IsShown && _background != null && Time.time >= _nextScratch)
            {
                _nextScratch = Time.time + UnityEngine.Random.Range(0.06f, 0.1f);
                var m = _background.material;
                var scale = new Vector2(UnityEngine.Random.value < 0.5f ? 0.8f : -0.8f, UnityEngine.Random.value < 0.5f ? 0.8f : -0.8f);
                var offset = new Vector2(UnityEngine.Random.Range(0f, 0.2f) + (scale.x < 0 ? 0.8f : 0f), UnityEngine.Random.Range(0f, 0.2f) + (scale.y < 0 ? 0.8f : 0f));
                m.mainTextureScale = scale;
                m.mainTextureOffset = offset;
                if (m.HasProperty("_BaseMap"))
                {
                    m.SetTextureScale("_BaseMap", scale);
                    m.SetTextureOffset("_BaseMap", offset);
                }
            }

            if (_root == null || !_root.gameObject.activeInHierarchy || _cam == null || _cardsRoot == null)
                return;
            if (!TryGetPointerClick(out var screenPosition))
                return;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                return;

            Ray ray = _cam.ScreenPointToRay(screenPosition);
            MeetingStageCardHitTarget bestTarget = null;
            float bestDistance = float.PositiveInfinity;

            foreach (Transform card in _cardsRoot)
            {
                if (card == null || !card.gameObject.activeInHierarchy) continue;
                var target = card.GetComponent<MeetingStageCardHitTarget>();
                if (target == null) continue;

                var plane = new Plane(card.forward, card.position);
                if (!plane.Raycast(ray, out float distance) || distance < 0f || distance >= bestDistance)
                    continue;

                Vector3 local = card.InverseTransformPoint(ray.GetPoint(distance));
                if (Mathf.Abs(local.x) > 0.23f || Mathf.Abs(local.y) > 0.34f)
                    continue;

                bestDistance = distance;
                bestTarget = target;
            }

            bestTarget?.TriggerClick();
        }

        private static bool TryGetPointerClick(out Vector2 screenPosition)
        {
#if ENABLE_INPUT_SYSTEM
            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                screenPosition = mouse.position.ReadValue();
                return true;
            }
#else
            if (Input.GetMouseButtonDown(0))
            {
                screenPosition = Input.mousePosition;
                return true;
            }
#endif
            screenPosition = Vector2.zero;
            return false;
        }

        private void EnsureBuilt()
        {
            if (_root != null) return;
            _root = new GameObject("MeetingStage").transform;
            _root.SetParent(transform, false);
            _root.position = Origin;

            var camGo = new GameObject("MeetingCamera");
            camGo.transform.SetParent(_root, false);
            _cam = camGo.AddComponent<Camera>();
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.01f, 0.01f, 0.012f);
            _cam.fieldOfView = 62f;
            _cam.nearClipPlane = 0.1f;
            _cam.farClipPlane = 60f;
            _cam.depth = 5; // 메인 카메라 위에 그린다(UI는 화면 오버레이라 그대로 보인다)
            // 카드 선택은 Collider/PhysicsRaycaster 대신 화면 광선과 카드 평면으로 계산한다.
            // 플레이어 쪽에서, 앉은 눈높이보다 높고 뒤로 물러나 가운데·원형 책상·참가자가 함께 보이게.
            // 플레이어 말 바로 뒤 위에서 내려다봐 전경에 플레이어 연설대가, 그 너머로 다른 참가자가 보인다.
            camGo.transform.localPosition = new Vector3(0, 2.4f, -Radius - 2.0f);
            camGo.transform.localRotation = Quaternion.LookRotation(new Vector3(0, 0.1f, 0.2f) - camGo.transform.localPosition);

            // 바닥면은 두지 않는다: 주변 조명에 바닥이 밝게 떠 벽·바닥 경계가 드러나므로, 배경 질감만 깔린 검은 공간으로 둔다.

            var lightGo = new GameObject("TopLight");
            lightGo.transform.SetParent(_root, false);
            lightGo.transform.localPosition = new Vector3(0, 6f, 0);
            lightGo.transform.localRotation = Quaternion.Euler(90, 0, 0);
            var spot = lightGo.AddComponent<Light>();
            spot.type = LightType.Spot;
            spot.spotAngle = 75f;
            spot.innerSpotAngle = 40f;
            spot.range = 12f;
            spot.intensity = 9f;
            spot.color = new Color(1f, 0.93f, 0.82f);
            spot.shadows = LightShadows.Soft;

            BuildBackground(camGo.transform);
            BuildDust(camGo.transform);

            _seatsRoot = new GameObject("Seats").transform;
            _seatsRoot.SetParent(_root, false);
            _cardsRoot = new GameObject("TableCards").transform;
            _cardsRoot.SetParent(_root, false);
            _root.gameObject.SetActive(false);
        }

        /// <summary>카메라에 붙은 배경판: 화면을 꽉 채우고, 무늬 위치·뒤집기를 짧은 간격으로 바꿔 연필 자국이 빠르게 바뀌는 느낌을 낸다.</summary>
        private void BuildBackground(Transform cam)
        {
            var quad = VisualOnlyMeshFactory.Create(PrimitiveType.Quad);
            quad.name = "BackgroundTexture";
            quad.transform.SetParent(cam, false);
            const float dist = 40f;
            float h = 2f * dist * Mathf.Tan(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.15f;
            quad.transform.localPosition = new Vector3(0, 0, dist);
            quad.transform.localScale = new Vector3(h * 16f / 9f * 1.1f, h, 1);
            var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture"));
            if (Background != null)
            {
                mat.mainTexture = Background;
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", Background);
            }
            var tint = Background != null ? new Color(0.75f, 0.75f, 0.75f) : new Color(0.03f, 0.03f, 0.03f);
            mat.color = tint;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            _background = quad.GetComponent<Renderer>();
            _background.material = mat;
        }

        /// <summary>작고 희미한 먼지가 빠르게 흩날린다(배경 질감과 분리한 파티클).</summary>
        private void BuildDust(Transform cam)
        {
            var go = new GameObject("Dust");
            go.transform.SetParent(cam, false);
            go.transform.localPosition = new Vector3(0, 0, 6f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.6f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.04f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.85f, 0.85f, 0.85f, 0.10f), new Color(0.9f, 0.9f, 0.9f, 0.32f));
            main.maxParticles = 400;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            var emission = ps.emission;
            emission.rateOverTime = 120f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(14f, 8f, 6f);
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            vel.x = new ParticleSystem.MinMaxCurve(-3.5f, 3.5f);
            vel.y = new ParticleSystem.MinMaxCurve(-1.2f, 1.2f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.5f, 0.5f);
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 1.5f;
            noise.frequency = 1.2f;
            noise.scrollSpeed = 2f;
            var fade = ps.colorOverLifetime;
            fade.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.2f), new GradientAlphaKey(1, 0.7f), new GradientAlphaKey(0, 1) });
            fade.color = g;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.material = new Material(Shader.Find("Sprites/Default")) { mainTexture = DotTexture() };
            ps.Play();
        }

        private static Texture2D DotTexture()
        {
            const int n = 16;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n / 2f, n / 2f)) / (n / 2f);
                tex.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(1f - d) * Mathf.Clamp01(1f - d)));
            }
            tex.Apply();
            return tex;
        }

        public void Hide()
        {
            if (_root != null) _root.gameObject.SetActive(false);
            if (FaceCamera.Override == _cam) FaceCamera.Override = null;
        }

        /// <summary>회의 참가자 자리를 맞추고 무대를 켠다. 참가자 구성이 같으면 다시 만들지 않는다.</summary>
        public void Show(GameSession s, BoardView board)
        {
            EnsureBuilt();
            _root.gameObject.SetActive(true);
            FaceCamera.Override = _cam;
            var ids = s.MeetingFlow.ParticipantIds.ToList();
            // 플레이어를 맨 앞(카메라 쪽)에 두고 나머지는 원을 따라 둘러선다.
            ids.Remove(s.PlayerId);
            ids.Insert(0, s.PlayerId);
            string key = s.CurrentContract.ContractId + "|" + string.Join(",", ids);
            if (key == _builtKey) return;
            _builtKey = key;
            for (int i = _seatsRoot.childCount - 1; i >= 0; i--) Destroy(_seatsRoot.GetChild(i).gameObject);
            for (int i = _cardsRoot.childCount - 1; i >= 0; i--) Destroy(_cardsRoot.GetChild(i).gameObject);
            _bubbles.Clear();
            _cardKeys.Clear();

            for (int i = 0; i < ids.Count; i++)
            {
                float angle = (-90f + 360f * i / ids.Count) * Mathf.Deg2Rad;
                var dir = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                var seat = new GameObject("Seat_" + ids[i]).transform;
                seat.SetParent(_seatsRoot, false);
                seat.localPosition = dir * Radius;
                seat.localRotation = Quaternion.LookRotation(-dir); // 앞(+Z)이 가운데
                BuildLectern(seat);
                var piece = board.CreateMeetingPiece(s, ids[i], seat);
                piece.transform.localPosition = new Vector3(0, 0, -0.42f);
                piece.transform.localRotation = Quaternion.identity;
                _bubbles[ids[i]] = BuildBubble(seat);
            }
        }

        /// <summary>개인 연설대: Lectern 모델(앞면이 가운데, 말은 뒤 -Z 쪽). 모델이 없으면 임시 상자.</summary>
        private void BuildLectern(Transform seat)
        {
            if (LecternPrefab != null)
            {
                var lectern = Instantiate(LecternPrefab, seat);
                lectern.name = "Lectern";
                lectern.transform.localPosition = Vector3.zero;
                lectern.transform.localRotation = Quaternion.identity;
                lectern.transform.localScale *= LecternScale;
                return;
            }
            var wood = BoardView.MakeMaterial(new Color(0.80f, 0.68f, 0.50f));
            var body = VisualOnlyMeshFactory.Create(PrimitiveType.Cube);
            body.name = "Lectern";
            body.transform.SetParent(seat, false);
            body.transform.localPosition = new Vector3(0, LecternHeight * 0.5f, 0);
            body.transform.localScale = new Vector3(0.36f, LecternHeight, 0.24f);
            body.GetComponent<Renderer>().material = wood;
            var top = VisualOnlyMeshFactory.Create(PrimitiveType.Cube);
            top.name = "LecternTop";
            top.transform.SetParent(seat, false);
            top.transform.localPosition = new Vector3(0, LecternHeight + 0.02f, -0.02f);
            top.transform.localRotation = Quaternion.Euler(18f, 0, 0); // 말 쪽(뒤)이 높다
            top.transform.localScale = new Vector3(0.44f, 0.025f, 0.32f);
            top.GetComponent<Renderer>().material = wood;
        }

        private Transform BuildBubble(Transform seat)
        {
            var go = new GameObject("StatusBubble");
            go.transform.SetParent(seat, false);
            go.transform.localPosition = new Vector3(0, 1.5f, -0.42f);
            go.AddComponent<FaceCamera>();
            go.AddComponent<SpriteRenderer>().sortingOrder = 10;
            var icon = new GameObject("Icon").AddComponent<SpriteRenderer>();
            icon.transform.SetParent(go.transform, false);
            icon.transform.localPosition = new Vector3(0, 0.03f, -0.01f);
            icon.sortingOrder = 11;
            go.SetActive(false);
            return go.transform;
        }

        private static readonly Dictionary<Texture2D, Sprite> Sprites = new Dictionary<Texture2D, Sprite>();

        private static Sprite SpriteOf(Texture2D tex, float worldWidth)
        {
            if (tex == null) return null;
            if (!Sprites.TryGetValue(tex, out var sp))
                Sprites[tex] = sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), tex.width / worldWidth);
            return sp;
        }

        /// <summary>
        /// 머리 위 아이콘(§7): 발언 중이면 !, 의문 제기면 ?. 의심도는 아이콘으로 쓰지 않는다.
        /// highlighted는 지금 처리 대상으로 고른 의문 제기자(크게 보인다).
        /// </summary>
        public void SetStatus(string id, Texture2D icon, Texture2D bubble, bool highlighted)
        {
            if (!_bubbles.TryGetValue(id, out var t)) return;
            t.gameObject.SetActive(icon != null);
            if (icon == null) return;
            t.GetComponent<SpriteRenderer>().sprite = SpriteOf(bubble, 0.42f);
            t.GetChild(0).GetComponent<SpriteRenderer>().sprite = SpriteOf(icon, 0.22f);
            t.localScale = Vector3.one * (highlighted ? 1.35f : 1f);
        }

        /// <summary>가운데 공용 영역에 제시된 카드를 놓는다(이미 놓인 카드는 그대로). 왜곡된 카드는 어두운 붉은 기운을 두른다.</summary>
        public void SetTableCards(IReadOnlyList<(string clueId, Texture2D picture, bool distorted)> cards)
        {
            if (_cardsRoot == null) return;
            for (int i = _cardKeys.Count; i < cards.Count; i++)
            {
                var (clueId, picture, distorted) = cards[i];
                _cardKeys.Add(clueId);
                int seed = GameSession.StableSeed("table-card:" + clueId + i);
                var card = new GameObject("Card_" + clueId).transform;
                card.SetParent(_cardsRoot, false);
                var hitTarget = card.gameObject.AddComponent<MeetingStageCardHitTarget>();
                hitTarget.Initialize(this, clueId, distorted);
                float a = i * 2.4f, r = 0.25f + 0.22f * (i % 4);
                card.localPosition = new Vector3(Mathf.Cos(a) * r, 0.01f + i * 0.002f, Mathf.Sin(a) * r * 0.8f);
                card.localRotation = Quaternion.Euler(90, seed % 50 - 25, 0);

                if (distorted)
                {
                    var aura = VisualOnlyMeshFactory.Create(PrimitiveType.Quad);
                    aura.name = "DistortAura";
                    aura.transform.SetParent(card, false);
                    aura.transform.localPosition = new Vector3(0, 0, 0.002f);
                    aura.transform.localScale = new Vector3(0.46f, 0.68f, 1);
                    aura.GetComponent<Renderer>().material = BoardView.MakeMaterial(new Color(0.25f, 0.02f, 0.05f));
                }
                var face = VisualOnlyMeshFactory.Create(PrimitiveType.Quad);
                face.name = "Face";
                face.transform.SetParent(card, false);
                face.transform.localScale = new Vector3(0.38f, 0.6f, 1);
                face.GetComponent<Renderer>().material = UnlitTexture(CardSheet, CardFrontUv);
                if (picture != null)
                {
                    var pic = VisualOnlyMeshFactory.Create(PrimitiveType.Quad);
                    pic.name = "Picture";
                    pic.transform.SetParent(card, false);
                    pic.transform.localPosition = new Vector3(0, 0.1f, -0.001f);
                    pic.transform.localScale = new Vector3(0.28f, 0.28f, 1);
                    pic.GetComponent<Renderer>().material = UnlitTexture(picture, new Rect(0, 0, 1, 1));
                }
            }
        }

        internal void NotifyTableCardClicked(string clueId, bool distorted)
        {
            OnTableCardClicked?.Invoke(clueId, distorted);
        }

        private static Material UnlitTexture(Texture2D tex, Rect uv)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Transparent Cutout"));
            if (tex == null) { m.color = new Color(0.9f, 0.86f, 0.76f); return m; }
            m.mainTexture = tex;
            m.mainTextureScale = uv.size;
            m.mainTextureOffset = uv.position;
            if (m.HasProperty("_BaseMap"))
            {
                m.SetTexture("_BaseMap", tex);
                m.SetTextureScale("_BaseMap", uv.size);
                m.SetTextureOffset("_BaseMap", uv.position);
            }
            if (m.HasProperty("_AlphaClip"))
            {
                m.SetFloat("_AlphaClip", 1f);
                m.SetFloat("_Cutoff", 0.4f);
                m.EnableKeyword("_ALPHATEST_ON");
                m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            }
            return m;
        }
    }
}


namespace CaseFileOmission.Playtest
{
    /// <summary>회의 무대 중앙 카드의 포인터 클릭을 MeetingStage로 전달한다.</summary>
    public sealed class MeetingStageCardHitTarget : MonoBehaviour, IPointerClickHandler
    {
        private MeetingStage _stage;
        private string _clueId;
        private bool _distorted;

        public void Initialize(MeetingStage stage, string clueId, bool distorted)
        {
            _stage = stage;
            _clueId = clueId;
            _distorted = distorted;
        }

        public void TriggerClick()
        {
            _stage?.NotifyTableCardClicked(_clueId, _distorted);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left) return;
            TriggerClick();
        }
    }
}
