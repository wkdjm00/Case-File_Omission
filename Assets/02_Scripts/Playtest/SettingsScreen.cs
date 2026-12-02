using UnityEngine;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 설정 창: 보고서 작성 화면과 같은 서류 커버·작성 종이·잉크 색을 사용한다.
    /// 볼륨 값은 PlayerPrefs에 저장한다. 배경음·효과음 값은 해당 오디오 재생 코드가 연결되면 사용한다.
    /// </summary>
    public sealed class SettingsScreen
    {
        public const string MasterKey = "settings.volume.master";
        public const string MusicKey = "settings.volume.music";
        public const string EffectsKey = "settings.volume.effects";

        private readonly FieldArt _art;
        private static readonly Color Accent = new Color(0.55f, 0.12f, 0.08f, 1f);
        private const float MockW = 1376f, MockH = 768f;

        public SettingsScreen(FieldArt art) => _art = art;

        private static float Read(string key) => Mathf.Clamp01(PlayerPrefs.GetFloat(key, 1f));

        /// <summary>저장된 전체 볼륨을 적용한다(게임 시작 시 한 번).</summary>
        public void ApplySaved() => AudioListener.volume = Read(MasterKey);

        private static RectTransform Mock(Transform parent, string name, float x0, float y0, float x1, float y1) =>
            Ui.Anchor(Ui.Rect(parent, name), x0 / MockW, 1f - y1 / MockH, x1 / MockW, 1f - y0 / MockH);

        public void Open(RectTransform layer)
        {
            Ui.Clear(layer);
            var dim = Ui.Stretch(Ui.Panel(layer, "SettingsDim", new Color(0, 0, 0, 0.68f)));

            // 보고서 UI와 같은 커버를 바탕으로, 작성 종이와 기록 종이를 펼쳐 놓는다.
            ReportScreen.Sheet(Mock(dim, "SettingsCover", 60, 14, 1340, 768),
                _art != null ? _art.ReportCover : null,
                new Rect(0.037f, 0f, 0.940f, 0.982f),
                new Color(0.16f, 0.14f, 0.12f, 1f));

            var volumePaper = ReportScreen.Sheet(Mock(dim, "VolumePaper", 157, 100, 668, 748),
                _art != null ? _art.ReportWriting : null, ReportScreen.WritingUv, ReportScreen.TabPaper);
            var keyPaper = ReportScreen.Sheet(Mock(dim, "KeyPaper", 710, 112, 1157, 660),
                _art != null ? _art.ReportListPaper : null,
                new Rect(0.056f, 0.074f, 0.889f, 0.852f),
                ReportScreen.TabPaper);

            var title = Ui.Label(volumePaper, "설정", 34, ReportScreen.Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(title.rectTransform, 0.10f, 0.875f, 0.90f, 0.95f);
            var titleRule = Ui.Panel(volumePaper, "TitleRule", ReportScreen.Ink);
            Ui.Anchor(titleRule, 0.30f, 0.865f, 0.70f, 0.87f);

            var volumeContent = Ui.Scroll(
                Ui.Anchor(Ui.Rect(volumePaper, "VolumeContent"), 0.09f, 0.12f, 0.91f, 0.82f),
                new Color(0, 0, 0, 0));
            var volumeLayout = volumeContent.GetComponent<VerticalLayoutGroup>();
            volumeLayout.spacing = 9;
            volumeLayout.padding = new RectOffset(8, 8, 4, 4);

            Heading(volumeContent, "볼륨");
            VolumeRow(volumeContent, "전체", MasterKey, v => AudioListener.volume = v);
            VolumeRow(volumeContent, "배경음", MusicKey, null);
            VolumeRow(volumeContent, "효과음", EffectsKey, null);
            var note = Ui.Line(volumeContent, "배경음·효과음은 실제 소리가 연결되면 적용됩니다.", 16, ReportScreen.InkDim);
            note.enableAutoSizing = true;
            note.fontSizeMax = 16;
            note.color = ReportScreen.InkDim;

            var keyTitle = Ui.Label(keyPaper, "조작 키", 30, ReportScreen.Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(keyTitle.rectTransform, 0.08f, 0.86f, 0.92f, 0.94f);
            var keyRule = Ui.Panel(keyPaper, "TitleRule", ReportScreen.Ink);
            Ui.Anchor(keyRule, 0.28f, 0.845f, 0.72f, 0.85f);

            var keyContent = Ui.Scroll(
                Ui.Anchor(Ui.Rect(keyPaper, "KeyContent"), 0.08f, 0.10f, 0.92f, 0.82f),
                new Color(0, 0, 0, 0));
            var keyLayout = keyContent.GetComponent<VerticalLayoutGroup>();
            keyLayout.spacing = 7;
            keyLayout.padding = new RectOffset(8, 8, 4, 4);

            KeyGroup(keyContent, "타이틀", new[]
            {
                ("W / S · ↑ / ↓", "메뉴 고르기"),
                ("Enter · Space · 클릭", "고른 메뉴 실행")
            });
            KeyGroup(keyContent, "사무실 책상", new[]
            {
                ("마우스 클릭", "전화기·컴퓨터·보고서·사건보드·타자기 열기"),
                ("게임보드 클릭", "사건 현장으로 이동"),
                ("Esc", "타이틀로")
            });
            KeyGroup(keyContent, "사건 현장", new[]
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
            KeyGroup(keyContent, "공통", new[]
            {
                ("F5", "저장(현재 슬롯)"),
                ("F9", "가장 최근 저장 불러오기")
            });

            var close = Ui.Button(dim, "닫기", () => { PlayerPrefs.Save(); Ui.Clear(layer); }, true, 42, Accent, 22);
            Ui.Anchor((RectTransform)close.transform, 0.89f, 0.89f, 0.965f, 0.95f);
        }

        private static void Heading(RectTransform parent, string text)
        {
            var heading = Ui.Line(parent, text, 25, ReportScreen.Ink);
            heading.fontStyle = TMPro.FontStyles.Bold;
            var rule = Ui.Panel(parent, "Rule", new Color(Accent.r, Accent.g, Accent.b, 0.8f));
            rule.gameObject.AddComponent<LayoutElement>().preferredHeight = 2;
        }

        private static void KeyGroup(RectTransform parent, string title, (string key, string action)[] rows)
        {
            var heading = Ui.Line(parent, title, 19, ReportScreen.InkRed);
            heading.fontStyle = TMPro.FontStyles.Bold;
            foreach (var (key, action) in rows)
            {
                var row = Ui.Rect(parent, "Key:" + key);
                row.gameObject.AddComponent<LayoutElement>().preferredHeight = 38;
                var k = Ui.Label(row, key, 17, ReportScreen.Ink, TextAnchor.MiddleLeft);
                Ui.Anchor(k.rectTransform, 0.02f, 0, 0.39f, 1);
                var a = Ui.Label(row, action, 17, ReportScreen.InkDim, TextAnchor.MiddleLeft);
                Ui.Anchor(a.rectTransform, 0.41f, 0, 0.99f, 1);
                a.enableAutoSizing = true;
                a.fontSizeMin = 12;
                a.fontSizeMax = 17;
            }
        }

        /// <summary>이름 · 가로 슬라이더 · 퍼센트. 움직일 때마다 저장하고 onChange를 부른다.</summary>
        private static void VolumeRow(RectTransform parent, string label, string key, System.Action<float> onChange)
        {
            var row = Ui.Rect(parent, "Volume:" + label);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 46;
            var name = Ui.Label(row, label, 19, ReportScreen.Ink, TextAnchor.MiddleLeft);
            Ui.Anchor(name.rectTransform, 0.02f, 0, 0.23f, 1);
            var percent = Ui.Label(row, "", 18, ReportScreen.InkDim, TextAnchor.MiddleRight);
            Ui.Anchor(percent.rectTransform, 0.85f, 0, 0.99f, 1);

            var area = Ui.Anchor(Ui.Rect(row, "Slider"), 0.25f, 0.30f, 0.83f, 0.70f);
            Ui.Stretch(Ui.Panel(area, "Track", new Color(0.44f, 0.39f, 0.32f, 1f)));
            var fillArea = Ui.Stretch(Ui.Rect(area, "FillArea"));
            var fill = Ui.Stretch(Ui.Panel(fillArea, "Fill", Accent));
            var handleArea = Ui.Stretch(Ui.Rect(area, "HandleArea"));
            var handle = Ui.Panel(handleArea, "Handle", new Color(0.98f, 0.94f, 0.84f, 1f));
            handle.anchorMin = new Vector2(0, 0);
            handle.anchorMax = new Vector2(0, 1);
            handle.sizeDelta = new Vector2(14, 10);

            var slider = area.gameObject.AddComponent<Slider>();
            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = handle.GetComponent<Image>();
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = 0;
            slider.maxValue = 1;
            slider.value = Read(key);
            percent.text = $"{slider.value * 100:0}%";
            slider.onValueChanged.AddListener(v =>
            {
                PlayerPrefs.SetFloat(key, v);
                percent.text = $"{v * 100:0}%";
                onChange?.Invoke(v);
            });
        }
    }
}
