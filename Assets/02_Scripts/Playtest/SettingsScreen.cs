using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 설정 창: 전체 볼륨과 변경 가능한 게임 조작 키를 관리한다.
    /// 키 변경값은 PlayerPrefs에 저장되어 다음 실행에도 유지된다.
    /// </summary>
    public sealed class SettingsScreen
    {
        public const string MasterKey = "settings.volume.master";
        public const string MusicKey = "settings.volume.music";
        public const string EffectsKey = "settings.volume.effects";

        private readonly FieldArt _art;
        private static readonly Color Accent = new Color(0.55f, 0.12f, 0.08f, 1f);
        private const float MockW = 1376f, MockH = 768f;

        private readonly Dictionary<GameKeyAction, TMP_Text> _keyLabels =
            new Dictionary<GameKeyAction, TMP_Text>();
        private GameKeyAction? _waitingForKey;
        private TMP_Text _captureHint;

        public SettingsScreen(FieldArt art) => _art = art;

        private static float Read(string key) => Mathf.Clamp01(PlayerPrefs.GetFloat(key, 1f));

        /// <summary>설정의 배경음·효과음 크기(0~1). 소리를 낼 때마다 곱한다.</summary>
        public static float MusicVolume => Read(MusicKey);
        public static float EffectsVolume => Read(EffectsKey);

        /// <summary>저장된 전체 볼륨을 적용한다(게임 시작 시 한 번).</summary>
        public void ApplySaved() => AudioListener.volume = Read(MasterKey);

        private static RectTransform Mock(Transform parent, string name, float x0, float y0, float x1, float y1) =>
            Ui.Anchor(Ui.Rect(parent, name), x0 / MockW, 1f - y1 / MockH, x1 / MockW, 1f - y0 / MockH);

        public void Open(RectTransform layer)
        {
            _waitingForKey = null;
            _captureHint = null;
            _keyLabels.Clear();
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

            var keyTitle = Ui.Label(keyPaper, "조작 키", 30, ReportScreen.Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(keyTitle.rectTransform, 0.08f, 0.86f, 0.92f, 0.94f);
            var keyRule = Ui.Panel(keyPaper, "TitleRule", ReportScreen.Ink);
            Ui.Anchor(keyRule, 0.28f, 0.845f, 0.72f, 0.85f);

            _captureHint = Ui.Label(keyPaper, "오른쪽 키를 누르고 새 키를 입력하세요. Esc는 취소.", 14,
                ReportScreen.InkDim, TextAnchor.MiddleCenter);
            Ui.Anchor(_captureHint.rectTransform, 0.04f, 0.775f, 0.68f, 0.825f);

            // 버튼은 보고서의 「제출」 도장과 같은 잉크 도장 모양(사용자 지정 2026-12-04).
            StampButton(Ui.Anchor(Ui.Rect(keyPaper, "ResetStampRow"), 0.70f, 0.77f, 0.97f, 0.83f), "기본값 복원", () =>
            {
                _waitingForKey = null;
                GameKeyBindings.ResetToDefaults();
                foreach (var action in GameKeyBindings.AllActions)
                    RefreshKeyLabel(action);
                if (_captureHint != null) _captureHint.text = "모든 조작 키를 기본값으로 복원했습니다.";
            }, 118f);

            var keyContent = Ui.Scroll(
                Ui.Anchor(Ui.Rect(keyPaper, "KeyContent"), 0.08f, 0.09f, 0.92f, 0.76f),
                new Color(0, 0, 0, 0));
            var keyLayout = keyContent.GetComponent<VerticalLayoutGroup>();
            keyLayout.spacing = 6;
            keyLayout.padding = new RectOffset(7, 7, 4, 4);

            KeyBindingGroup(keyContent, "타이틀", new[]
            {
                ("메뉴 위", GameKeyAction.MenuUp),
                ("메뉴 아래", GameKeyAction.MenuDown),
                ("메뉴 확인·검색 제출", GameKeyAction.MenuConfirm)
            });
            KeyBindingGroup(keyContent, "현장 이동", new[]
            {
                ("앞으로", GameKeyAction.MoveForward),
                ("뒤로", GameKeyAction.MoveBackward),
                ("왼쪽", GameKeyAction.MoveLeft),
                ("오른쪽", GameKeyAction.MoveRight)
            });
            KeyBindingGroup(keyContent, "현장 행동", new[]
            {
                ("조사·대화·대사 넘기기", GameKeyAction.Interact),
                ("살해 시도(누른 채 조사 키, 대상 뒤 2m)", GameKeyAction.AssassinateModifier),
                ("커서 보이기(누르는 동안)", GameKeyAction.ShowCursor)
            });
            KeyBindingGroup(keyContent, "사건보드", new[]
            {
                ("붉은 실 연결(누른 채 압정 클릭)", GameKeyAction.BoardConnectModifier),
                ("붉은 실 해제(누른 채 실 클릭)", GameKeyAction.BoardUnlinkModifier)
            });
            KeyBindingGroup(keyContent, "화면·저장", new[]
            {
                ("의뢰 보고서 열기·닫기", GameKeyAction.ToggleContractReport),
                ("책상 뒤로·결과지 닫기", GameKeyAction.Back),
                ("결과지 닫기(보조)", GameKeyAction.DismissResult),
                ("저장", GameKeyAction.SaveGame),
                ("최근 저장 불러오기", GameKeyAction.LoadGame)
            });

            var fixedTitle = Ui.Line(keyContent,
                "마우스: 클릭·시점 / 휠: 카메라 거리 (마우스 조작은 바꿀 수 없습니다)",
                14, ReportScreen.InkDim);
            fixedTitle.enableAutoSizing = true;
            fixedTitle.fontSizeMax = 14;

            StampButton(Ui.Anchor(Ui.Rect(dim, "CloseStampRow"), 0.86f, 0.88f, 0.965f, 0.95f), "닫기", () =>
            {
                _waitingForKey = null;
                PlayerPrefs.Save();
                Ui.Clear(layer);
            }, 104f);
        }

        /// <summary>보고서 「제출」과 같은 잉크 도장 버튼을 영역 오른쪽에 찍고, 그 글자를 돌려준다.</summary>
        private static TMP_Text StampButton(RectTransform area, string label, UnityEngine.Events.UnityAction onClick, float width)
        {
            ReportScreen.Stamp(area, label, onClick, width);
            var text = area.GetComponentInChildren<TMP_Text>();
            if (text != null)
            {
                text.enableAutoSizing = true;
                text.fontSizeMin = 11;
                text.fontSizeMax = 20;
            }
            return text;
        }

        /// <summary>키 변경 버튼을 누른 뒤 새 키 입력을 기다린다. 입력 대기 중 게임 조작으로 전달하지 않는다.</summary>
        public bool HandleKeyCapture(Keyboard keyboard)
        {
            if (!_waitingForKey.HasValue) return false;
            if (keyboard == null) return true;

            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                var cancelled = _waitingForKey.Value;
                _waitingForKey = null;
                RefreshKeyLabel(cancelled);
                if (_captureHint != null) _captureHint.text = "키 변경을 취소했습니다.";
                return true;
            }

            var keys = keyboard.allKeys;
            for (int i = 0; i < keys.Count; i++)
            {
                var control = keys[i];
                if (!control.wasPressedThisFrame) continue;

                var action = _waitingForKey.Value;
                if (GameKeyBindings.TrySetKey(action, control.keyCode, out string reason))
                {
                    _waitingForKey = null;
                    RefreshKeyLabel(action);
                    if (_captureHint != null) _captureHint.text = "키를 변경했습니다.";
                }
                else if (_captureHint != null)
                {
                    _captureHint.text = reason;
                }
                return true;
            }

            return true;
        }

        private void BeginKeyCapture(GameKeyAction action)
        {
            _waitingForKey = action;
            if (_keyLabels.TryGetValue(action, out var label) && label != null)
                label.text = "입력 대기";
            if (_captureHint != null)
                _captureHint.text = "새 키를 누르세요. Esc는 취소합니다.";
        }

        private void RefreshKeyLabel(GameKeyAction action)
        {
            if (_keyLabels.TryGetValue(action, out var label) && label != null)
                label.text = GameKeyBindings.GetDisplayName(action);
        }

        private static void Heading(RectTransform parent, string text)
        {
            var heading = Ui.Line(parent, text, 25, ReportScreen.Ink);
            heading.fontStyle = TMPro.FontStyles.Bold;
            var rule = Ui.Panel(parent, "Rule", new Color(Accent.r, Accent.g, Accent.b, 0.8f));
            rule.gameObject.AddComponent<LayoutElement>().preferredHeight = 2;
        }

        private void KeyBindingGroup(RectTransform parent, string title, (string label, GameKeyAction action)[] rows)
        {
            var heading = Ui.Line(parent, title, 17, ReportScreen.InkRed);
            heading.fontStyle = TMPro.FontStyles.Bold;

            foreach (var (label, action) in rows)
            {
                var row = Ui.Rect(parent, "Key:" + action);
                row.gameObject.AddComponent<LayoutElement>().preferredHeight = 37;

                var name = Ui.Label(row, label, 15, ReportScreen.Ink, TextAnchor.MiddleLeft);
                Ui.Anchor(name.rectTransform, 0.02f, 0.02f, 0.62f, 0.98f);
                name.enableAutoSizing = true;
                name.fontSizeMin = 10;
                name.fontSizeMax = 15;

                var buttonText = StampButton(Ui.Anchor(Ui.Rect(row, "KeyStampRow"), 0.62f, 0f, 1f, 1f),
                    GameKeyBindings.GetDisplayName(action), () => BeginKeyCapture(action), 108f);
                if (buttonText != null) _keyLabels[action] = buttonText;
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