using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 메인화면(책상 화면) 전용 분위기(사용자 지정 2026-12-01): 평소보다 살짝 어둡고, 위에서 오는 은은한 빛과 창으로 들어오는 빛으로 은은하게 밝은 느낌.
    /// 씬의 DeskMood 오브젝트(메뉴 「Case File/메인화면 분위기 씬에 배치」로 만든다)에서 조명(Lights 아래)·볼륨 프로필·해/환경광 값을 직접 고친다.
    /// 책상 화면일 때만 조명·볼륨을 켜고 해·환경광을 아래 값으로 바꾸며, 다른 화면에서는 원래 값으로 되돌린다.
    /// 씬에 배치하지 않았으면 같은 기본값으로 실행 중에 만든다.
    /// </summary>
    public sealed class DeskMood : MonoBehaviour
    {
        private const string DeskOnlyLayerName = "DeskOnly";

        [Header("씬 오브젝트(비우면 실행 중 기본값으로 만든다)")]
        public Volume Volume;
        public Transform Lights;

        [Header("책상 화면일 때 해(Directional Light)")]
        public float SunIntensity = 1.1f;
        public Color SunColor = new Color(0.92f, 0.95f, 1f);
        [Tooltip("해 방향(오일러). 기본은 씬 원래 해 방향")]
        public Vector3 SunEuler = new Vector3(50f, 330f, 0f);

        [Header("책상 화면일 때 환경광")]
        [Range(0f, 3f)] public float AmbientIntensity = 1.2f;
        [Range(0f, 2f)] public float ReflectionIntensity = 0.9f;

        [Header("후처리: 밝기와 색")]
        [Tooltip("전체 화면 노출. 낮추면 어두워지고 높이면 밝아집니다.")]
        [Range(-3f, 3f)] public float PostExposure = 0.6f;
        [Range(-100f, 100f)] public float Contrast = 6f;
        [Range(-100f, 100f)] public float Saturation = -8f;
        [Tooltip("메인화면 전체에 입히는 색감")]
        public Color ColorFilter = new Color(0.93f, 0.95f, 1f);
        [Tooltip("그림자 영역의 색감")]
        [ColorUsage(true, true)] public Color ShadowTint = new Color(0.82f, 0.88f, 1.15f, 1f);

        [Header("후처리: 효과 강도")]
        [Range(0f, 1f)] public float VignetteIntensity = 0.1f;
        [Range(0f, 1f)] public float VignetteSmoothness = 0.5f;
        [Range(0f, 5f)] public float BloomIntensity = 0.65f;
        [Range(0f, 5f)] public float BloomThreshold = 0.85f;
        [Range(0f, 1f)] public float FilmGrainIntensity = 0.1f;

        [Header("책상 위 조명: 위쪽 부드러운 빛")]
        public Color TopSoftColor = new Color(1f, 0.94f, 0.85f);
        [Range(0f, 10f)] public float TopSoftIntensity = 3.2f;
        [Range(0f, 20f)] public float TopSoftRange = 7.2f;

        [Header("책상 위 조명: 창문 자연광")]
        public Color WindowLightColor = new Color(0.86f, 0.92f, 1f);
        [Range(0f, 30f)] public float WindowLightIntensity = 14f;
        [Range(0f, 30f)] public float WindowLightRange = 14f;
        [Range(1f, 179f)] public float WindowLightAngle = 88f;

        [Header("책상 위 조명: 스탠드")]
        public Color LampLightColor = new Color(1f, 0.82f, 0.6f);
        [Range(0f, 15f)] public float LampLightIntensity = 4.5f;
        [Range(0f, 15f)] public float LampLightRange = 4f;
        [Range(1f, 179f)] public float LampLightAngle = 120f;

        [Header("책상 위 조명: 앞쪽 채움빛")]
        public Color FrontFillColor = new Color(1f, 0.92f, 0.82f);
        [Range(0f, 5f)] public float FrontFillIntensity = 1.55f;
        [Range(0f, 15f)] public float FrontFillRange = 5.8f;

        private Camera _camera;
        private Light[] _roomLights = new Light[0];
        private bool[] _roomLightWasEnabled = new bool[0];
        private bool _on;
        private Light _sun;
        private float _sunIntensity, _ambientIntensity, _reflectionIntensity;
        private Color _sunColor;
        private Quaternion _sunRotation;
        private bool _cameraPost;
        private bool _initialized;

        private void OnValidate()
        {
            // 플레이 중 인스펙터에서 값을 바꾸면 메인화면에 즉시 반영한다.
            if (!_initialized || !Application.isPlaying) return;
            ApplyInspectorSettings();
        }

        public void Init(DeskView desk, Camera camera)
        {
            _camera = camera;
            _sun = RenderSettings.sun;
            if (Volume == null) Volume = CreateVolume(transform, CreateProfile());
            if (Lights == null && desk != null) Lights = CreateLights(desk.transform, desk.RoomRoot, desk.CameraPose != null ? desk.CameraPose.position : (Vector3?)null);

            // 책상과 책상 전용 조명을 별도 레이어로 분리한다.
            // 씬 루트에 놓인 Directional Light도 DeskOnly 레이어만 비추게 해 게임보드와 조명을 분리한다.
            IsolateDeskLighting(desk);

            // Room_MainMenu 프리팹 자체에 들어 있는 조명도 책상 전용이다.
            // DeskMoodLights만 끄면 프리팹의 포인트/스포트 라이트가 현장 보드를 계속 비추게 된다.
            _roomLights = desk != null && desk.RoomRoot != null
                ? desk.RoomRoot.GetComponentsInChildren<Light>(true)
                : new Light[0];
            _roomLightWasEnabled = new bool[_roomLights.Length];
            for (int i = 0; i < _roomLights.Length; i++)
                _roomLightWasEnabled[i] = _roomLights[i] != null && _roomLights[i].enabled;

            _initialized = true;
            ApplyInspectorSettings();

            _on = true; // 씬에 켜진 채 놓여 있어도 처음에 확실히 끄도록
            Set(false, force: true);
        }

        public void Set(bool on) => Set(on, false);

        private void Set(bool on, bool force)
        {
            if (on == _on && !force) return;
            _on = on;
            var data = _camera != null ? _camera.GetComponent<UniversalAdditionalCameraData>() : null;
            if (on)
            {
                ApplyInspectorSettings();
                if (_sun != null)
                {
                    _sunIntensity = _sun.intensity;
                    _sunColor = _sun.color;
                    _sunRotation = _sun.transform.rotation;
                    _sun.intensity = SunIntensity;
                    _sun.color = SunColor;
                    _sun.transform.rotation = Quaternion.Euler(SunEuler);
                }
                _ambientIntensity = RenderSettings.ambientIntensity;
                _reflectionIntensity = RenderSettings.reflectionIntensity;
                RenderSettings.ambientIntensity = AmbientIntensity;
                RenderSettings.reflectionIntensity = ReflectionIntensity;
                if (data != null) { _cameraPost = data.renderPostProcessing; data.renderPostProcessing = true; }
            }
            else if (!force)
            {
                if (_sun != null) { _sun.intensity = _sunIntensity; _sun.color = _sunColor; _sun.transform.rotation = _sunRotation; }
                RenderSettings.ambientIntensity = _ambientIntensity;
                RenderSettings.reflectionIntensity = _reflectionIntensity;
                if (data != null) data.renderPostProcessing = _cameraPost;
            }
            if (Volume != null) Volume.gameObject.SetActive(on);
            if (Lights != null) Lights.gameObject.SetActive(on);

            // 책상 화면일 때만 Room_MainMenu 프리팹의 원래 라이트를 켠다.
            for (int i = 0; i < _roomLights.Length; i++)
                if (_roomLights[i] != null)
                    _roomLights[i].enabled = on && i < _roomLightWasEnabled.Length && _roomLightWasEnabled[i];
        }

        /// <summary>
        /// 인스펙터의 밝기·색·조명 세기를 현재 메인화면 조명과 후처리에 적용한다.
        /// Volume.profile은 런타임용 복제본이므로 프로젝트의 Volume Profile 에셋 원본은 변경하지 않는다.
        /// </summary>
        private void ApplyInspectorSettings()
        {
            ApplyLocalLightSettings();
            ApplyVolumeSettings();
        }

        private void ApplyLocalLightSettings()
        {
            SetLight("TopSoft", TopSoftColor, TopSoftIntensity, TopSoftRange);
            SetLight("WindowLight", WindowLightColor, WindowLightIntensity, WindowLightRange, WindowLightAngle);
            SetLight("LampLight", LampLightColor, LampLightIntensity, LampLightRange, LampLightAngle);
            SetLight("FrontFill", FrontFillColor, FrontFillIntensity, FrontFillRange);
        }

        private void SetLight(string childName, Color color, float intensity, float range, float spotAngle = 0f)
        {
            if (Lights == null) return;
            var child = Lights.Find(childName);
            if (child == null) return;
            var light = child.GetComponent<Light>();
            if (light == null) return;

            light.color = color;
            light.intensity = intensity;
            light.range = range;
            if (light.type == LightType.Spot && spotAngle > 0f)
                light.spotAngle = spotAngle;
        }

        private void ApplyVolumeSettings()
        {
            if (Volume == null) return;
            var profile = Volume.profile;
            if (profile == null) return;

            if (profile.TryGet<ColorAdjustments>(out var color))
            {
                color.postExposure.Override(PostExposure);
                color.contrast.Override(Contrast);
                color.saturation.Override(Saturation);
                color.colorFilter.Override(ColorFilter);
            }

            if (profile.TryGet<ShadowsMidtonesHighlights>(out var shadows))
                shadows.shadows.Override(new Vector4(ShadowTint.r, ShadowTint.g, ShadowTint.b, 0f));

            if (profile.TryGet<Vignette>(out var vignette))
            {
                vignette.intensity.Override(VignetteIntensity);
                vignette.smoothness.Override(VignetteSmoothness);
            }

            if (profile.TryGet<Bloom>(out var bloom))
            {
                bloom.intensity.Override(BloomIntensity);
                bloom.threshold.Override(BloomThreshold);
            }

            if (profile.TryGet<FilmGrain>(out var grain))
                grain.intensity.Override(FilmGrainIntensity);
        }

        /// <summary>
        /// 책상 오브젝트와 책상 조명을 DeskOnly 레이어에 격리한다.
        /// 씬 루트에 있는 방향광도 DeskOnly만 비추도록 제한해 같은 씬의 게임보드에는 영향을 주지 않는다.
        /// </summary>
        private void IsolateDeskLighting(DeskView desk)
        {
            if (desk == null) return;

            int deskLayer = LayerMask.NameToLayer(DeskOnlyLayerName);
            if (deskLayer < 0)
            {
                Debug.LogError($"'{DeskOnlyLayerName}' 레이어가 없습니다. ProjectSettings/TagManager에서 레이어를 확인하세요.");
                return;
            }

            int deskMask = 1 << deskLayer;
            SetLayerRecursively(desk.transform, deskLayer);
            if (Lights != null) SetLayerRecursively(Lights, deskLayer);

            // 책상 아래의 포인트/스포트 조명은 책상 레이어만 비추게 한다.
            foreach (var light in desk.GetComponentsInChildren<Light>(true))
                if (light != null) light.cullingMask = deskMask;

            if (Lights != null)
                foreach (var light in Lights.GetComponentsInChildren<Light>(true))
                    if (light != null) light.cullingMask = deskMask;

            // P0_Playtest 씬의 별도 루트 방향광은 DeskView 자식이 아니어서 기존 비활성화 처리에서 빠져 있었다.
            // 씬 루트 방향광을 책상 전용으로 제한한다. 방 프리팹 안의 게임보드 조명은 건드리지 않는다.
            foreach (var light in FindObjectsByType<Light>(FindObjectsInactive.Include))
            {
                if (light == null || light.type != LightType.Directional) continue;
                if (light.gameObject.scene != gameObject.scene || light.transform.parent != null) continue;
                light.cullingMask = deskMask;
            }
        }

        private static void SetLayerRecursively(Transform root, int layer)
        {
            if (root == null) return;
            root.gameObject.layer = layer;
            foreach (Transform child in root)
                SetLayerRecursively(child, layer);
        }

        // ───────── 기본값으로 만들기(실행 중 대체용, 씬 배치 메뉴도 같은 값을 쓴다) ─────────

        /// <summary>은은한 후처리: 살짝 낮은 채도·약한 대비, 약한 비네팅·블룸·그레인.</summary>
        public static VolumeProfile CreateProfile()
        {
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.Add<Tonemapping>(true).mode.Override(TonemappingMode.ACES);
            var color = profile.Add<ColorAdjustments>(true);
            color.postExposure.Override(0.6f);
            color.contrast.Override(6f);
            color.saturation.Override(-8f);
            color.colorFilter.Override(new Color(0.93f, 0.95f, 1f)); // 살짝 남색빛
            var smh = profile.Add<ShadowsMidtonesHighlights>(true);
            smh.shadows.Override(new Vector4(0.82f, 0.88f, 1.15f, 0f)); // 어두운 배경을 남색 쪽으로
            var vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.1f);
            vignette.smoothness.Override(0.5f);
            var bloom = profile.Add<Bloom>(true);
            bloom.intensity.Override(0.65f);
            bloom.threshold.Override(0.85f);
            var grain = profile.Add<FilmGrain>(true);
            grain.type.Override(FilmGrainLookup.Medium1);
            grain.intensity.Override(0.1f);
            return profile;
        }

        public static Volume CreateVolume(Transform parent, VolumeProfile profile)
        {
            var go = new GameObject("DeskMoodVolume");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<Volume>();
            v.isGlobal = true;
            v.priority = 50;
            v.sharedProfile = profile;
            return v;
        }

        /// <summary>책상 위에서 은은하게 내려오는 빛, 창 앞의 차가운 빛, 스탠드의 따뜻한 빛, 앞쪽의 약한 채움빛.</summary>
        public static Transform CreateLights(Transform desk, Transform room, Vector3? cameraPos)
        {
            var root = new GameObject("DeskMoodLights").transform;
            root.SetParent(desk, false);
            Vector3 deskTop = desk.position + Vector3.up * 0.8f;
            var deskR = Find(room, "MainScreen_Desk");
            if (deskR != null) deskTop = new Vector3(deskR.bounds.center.x, deskR.bounds.max.y, deskR.bounds.center.z);

            AddPoint(root, "TopSoft", deskTop + Vector3.up * 1.5f, new Color(1f, 0.94f, 0.85f), 3.2f, 7.2f);

            var window = Find(room, "Wall_Back_Window");
            if (window != null)
            {
                var w = window.bounds.center;
                var inward = deskTop - w; inward.y = 0; inward.Normalize();
                // 창틀 바로 안쪽에서 책상 쪽으로 부드럽게 뻗는 차가운 자연광. 넓은 내부 각도로 스포트라이트 경계가 두드러지지 않게 한다.
                AddSpot(root, "WindowLight", w + inward * 0.35f + Vector3.up * 0.15f, deskTop, new Color(0.86f, 0.92f, 1f), 14f, 14f, 88f, LightShadows.None, 0.82f);
            }

            var lamp = Find(room, "DeskLamp");
            if (lamp != null)
            {
                var b = lamp.bounds;
                var head = new Vector3(b.center.x, b.max.y - b.size.y * 0.32f, b.center.z);
                AddSpot(root, "LampLight", head, Vector3.Lerp(new Vector3(head.x, deskTop.y, head.z), deskTop, 0.35f), new Color(1f, 0.82f, 0.6f), 4.5f, 4f, 120f);
            }

            if (cameraPos.HasValue)
                AddPoint(root, "FrontFill", deskTop + Vector3.up * 0.6f + (cameraPos.Value - deskTop).normalized * 0.8f, new Color(1f, 0.92f, 0.82f), 1.55f, 5.8f);
            return root;
        }

        private static Renderer Find(Transform room, string name)
        {
            if (room == null) return null;
            var t = room.Find(name);
            return t != null ? t.GetComponentInChildren<Renderer>() : null;
        }

        private static void AddSpot(Transform root, string name, Vector3 pos, Vector3 target, Color color, float intensity, float range, float angle, LightShadows shadows = LightShadows.Soft, float innerSpotAngleFactor = 0.45f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, true);
            go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(target - pos));
            var l = go.AddComponent<Light>();
            l.type = LightType.Spot;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.spotAngle = angle;
            l.innerSpotAngle = angle * innerSpotAngleFactor;
            l.shadows = shadows;
        }

        private static void AddPoint(Transform root, string name, Vector3 pos, Color color, float intensity, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, true);
            go.transform.position = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
        }
    }
}
