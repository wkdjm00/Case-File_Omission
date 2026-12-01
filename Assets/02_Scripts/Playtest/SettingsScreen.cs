using UnityEngine;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 설정 창(사용자 지정 2026-12-01): 볼륨 조절(전체·배경음·효과음)과 조작 키 설명.
    /// 볼륨 값은 PlayerPrefs에 저장한다. 지금은 전체 볼륨만 AudioListener에 적용하고,
    /// 배경음·효과음 값은 소리 재생 코드가 생기면 읽어 쓰도록 저장만 해 둔다.
    /// </summary>
    public sealed class SettingsScreen
    {
        public const string MasterKey = "settings.volume.master";
        public const string MusicKey = "settings.volume.music";
        public const string EffectsKey = "settings.volume.effects";

        private static readonly Color Paper = new Color(0.10f, 0.09f, 0.08f, 0.97f);
        private static readonly Color Accent = new Color(0.62f, 0.13f, 0.10f, 1f);

        private static float Read(string key) => Mathf.Clamp01(PlayerPrefs.GetFloat(key, 1f));

        /// <summary>저장된 전체 볼륨을 적용한다(게임 시작 시 한 번).</summary>
        public void ApplySaved() => AudioListener.volume = Read(MasterKey);

        public void Open(RectTransform layer)
        {
            Ui.Clear(layer);
            var dim = Ui.Stretch(Ui.Panel(layer, "SettingsDim", new Color(0, 0, 0, 0.6f)));
            var body = Ui.Window(dim, "설정", () => { PlayerPrefs.Save(); Ui.Clear(layer); }, out var root, 0.28f, 0.12f, 0.72f, 0.88f);
            root.GetComponent<Image>().color = Paper;
            var content = Ui.Scroll(Ui.Stretch(Ui.Rect(body, "Scroll")), new Color(0, 0, 0, 0));
            content.GetComponent<VerticalLayoutGroup>().spacing = 8;

            Heading(content, "볼륨");
            VolumeRow(content, "전체", MasterKey, v => AudioListener.volume = v);
            VolumeRow(content, "배경음", MusicKey, null);
            VolumeRow(content, "효과음", EffectsKey, null);
            Ui.Line(content, "배경음·효과음은 소리가 들어가면 적용됩니다.", 16, Ui.DimTextColor);

            Ui.Line(content, " ", 8);
            Heading(content, "조작 키");
            KeyGroup(content, "타이틀", new[]
            {
                ("W / S · ↑ / ↓", "메뉴 고르기"),
                ("Enter · Space · 클릭", "고른 메뉴 실행")
            });
            KeyGroup(content, "사무실 책상", new[]
            {
                ("마우스 클릭", "전화기·컴퓨터·보고서·사건보드·타자기 열기"),
                ("게임보드 클릭", "사건 현장으로 이동"),
                ("Esc", "타이틀로")
            });
            KeyGroup(content, "사건 현장", new[]
            {
                ("W A S D", "이동"),
                ("마우스", "시점 돌리기"),
                ("Alt (누르는 동안)", "커서 보이기 — 화면 버튼 누르기"),
                ("마우스 휠", "카메라 거리"),
                ("E", "가까운 인물·물건 조사 / 대화, 대사 넘기기"),
                ("Tab", "의뢰 보고서 열기"),
                ("F", "사격 확정"),
                ("R", "재장전")
            });
            KeyGroup(content, "공통", new[]
            {
                ("F5", "저장(현재 슬롯)"),
                ("F9", "가장 최근 저장 불러오기")
            });
        }

        private static void Heading(RectTransform parent, string text)
        {
            Ui.Line(parent, text, 26, Ui.TextColor);
            var rule = Ui.Panel(parent, "Rule", new Color(Accent.r, Accent.g, Accent.b, 0.8f));
            rule.gameObject.AddComponent<LayoutElement>().preferredHeight = 2;
        }

        private static void KeyGroup(RectTransform parent, string title, (string key, string action)[] rows)
        {
            Ui.Line(parent, title, 20, new Color(0.85f, 0.70f, 0.55f));
            foreach (var (key, action) in rows)
            {
                var row = Ui.Rect(parent, "Key:" + key);
                row.gameObject.AddComponent<LayoutElement>().preferredHeight = 30;
                var k = Ui.Label(row, key, 19, Ui.TextColor, TextAnchor.MiddleLeft);
                Ui.Anchor(k.rectTransform, 0.03f, 0, 0.38f, 1);
                var a = Ui.Label(row, action, 19, Ui.DimTextColor, TextAnchor.MiddleLeft);
                Ui.Anchor(a.rectTransform, 0.40f, 0, 1, 1);
            }
        }

        /// <summary>이름 · 가로 슬라이더 · 퍼센트. 움직일 때마다 저장하고 onChange를 부른다.</summary>
        private static void VolumeRow(RectTransform parent, string label, string key, System.Action<float> onChange)
        {
            var row = Ui.Rect(parent, "Volume:" + label);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 40;
            var name = Ui.Label(row, label, 20, Ui.TextColor, TextAnchor.MiddleLeft);
            Ui.Anchor(name.rectTransform, 0.03f, 0, 0.22f, 1);
            var percent = Ui.Label(row, "", 19, Ui.DimTextColor, TextAnchor.MiddleRight);
            Ui.Anchor(percent.rectTransform, 0.86f, 0, 0.98f, 1);

            var area = Ui.Anchor(Ui.Rect(row, "Slider"), 0.24f, 0.30f, 0.84f, 0.70f);
            var track = Ui.Stretch(Ui.Panel(area, "Track", new Color(0.25f, 0.23f, 0.21f, 1f)));
            var fillArea = Ui.Stretch(Ui.Rect(area, "FillArea"));
            var fill = Ui.Stretch(Ui.Panel(fillArea, "Fill", Accent));
            var handleArea = Ui.Stretch(Ui.Rect(area, "HandleArea"));
            var handle = Ui.Panel(handleArea, "Handle", new Color(0.90f, 0.87f, 0.80f, 1f));
            handle.anchorMin = new Vector2(0, 0);
            handle.anchorMax = new Vector2(0, 1);
            handle.sizeDelta = new Vector2(14, 12);

            var slider = area.gameObject.AddComponent<Slider>();
            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = handle.GetComponent<Image>();
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = 0;
            slider.maxValue = 1;
            slider.value = Read(key);
            percent.text = $"{slider.value * 100:0}%";
            track.GetComponent<Image>().raycastTarget = true;
            slider.onValueChanged.AddListener(v =>
            {
                PlayerPrefs.SetFloat(key, v);
                percent.text = $"{v * 100:0}%";
                onChange?.Invoke(v);
            });
        }
    }
}
