using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 임시 UI 부품(09 「테스트 빌드용 임시 UI 구현 기준」). 기본 패널·버튼·텍스트(TextMeshPro)·입력창·스크롤만 쓴다.
    /// 외형(색·크기·글꼴)은 여기 한 곳에 모아 두어 최종 스킨으로 바꿀 때 화면 코드를 고치지 않게 한다.
    /// </summary>
    public static class Ui
    {
        public static Font Font;
        /// <summary>컴퓨터 화면 전용 도트 폰트. 비어 있으면 기본 폰트를 쓴다.</summary>
        public static Font ComputerFont;

        public static readonly Color PanelColor = new Color(0.09f, 0.10f, 0.11f, 0.94f);
        public static readonly Color SubPanelColor = new Color(0.16f, 0.17f, 0.19f, 0.96f);
        public static readonly Color ButtonColor = new Color(0.25f, 0.27f, 0.30f, 1f);
        public static readonly Color AccentColor = new Color(0.55f, 0.20f, 0.18f, 1f);
        public static readonly Color TextColor = new Color(0.93f, 0.92f, 0.86f, 1f);
        public static readonly Color DimTextColor = new Color(0.65f, 0.65f, 0.62f, 1f);

        public static RectTransform Rect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static RectTransform Stretch(RectTransform rt, float left = 0, float bottom = 0, float right = 0, float top = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        /// <summary>앵커(0~1)로 화면 비율 영역에 놓는다.</summary>
        public static RectTransform Anchor(RectTransform rt, float minX, float minY, float maxX, float maxY)
        {
            rt.anchorMin = new Vector2(minX, minY);
            rt.anchorMax = new Vector2(maxX, maxY);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }

        public static RectTransform Panel(Transform parent, string name, Color? color = null)
        {
            var rt = Rect(parent, name);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color ?? PanelColor;
            return rt;
        }

        private static readonly Dictionary<Font, TMP_FontAsset> TmpFonts = new Dictionary<Font, TMP_FontAsset>();

        private static TMP_SpriteAsset _symbolSprites;
        private static bool _symbolSpritesLoaded;

        /// <summary>
        /// 게임 글꼴(DXTypeB)에 없는 기호 ✓·✕·▸를 같은 유니코드의 흰색 투명 배경 이미지로 담은 스프라이트 묶음
        /// (Resources/UI/SymbolSprites, 원본 Assets/00_Art/02_Textures/UI/Symbols/SymbolSheet.png).
        /// TextMeshPro는 글꼴에서 못 찾은 글자를 이 묶음에서 유니코드로 찾아 그리므로 문장은 그대로 둔다.
        /// </summary>
        /// <summary>문장에 넣는 기호 이미지(글자 색으로 칠함). OS 기호 글꼴 유무와 상관없이 항상 같은 모양으로 나온다.</summary>
        public const string CheckMark = "<sprite name=\"check\" tint=1>";
        public const string CrossMark = "<sprite name=\"cross\" tint=1>";
        public const string ArrowMark = "<sprite name=\"arrow\" tint=1>";

        public static TMP_SpriteAsset SymbolSprites
        {
            get
            {
                if (!_symbolSpritesLoaded)
                {
                    _symbolSprites = Resources.Load<TMP_SpriteAsset>("UI/SymbolSprites");
                    _symbolSpritesLoaded = true;
                }
                return _symbolSprites;
            }
        }

        /// <summary>
        /// 글꼴(Font)로 만든 동적 SDF 글꼴. 기본 Text는 게임 창이 작으면 작게 그린 뒤 늘려 글자가 깨지므로
        /// 모든 화면 글자를 TextMeshPro로 그린다(사용자 지정 2026-12-01). 같은 글꼴은 한 번만 만든다.
        /// </summary>
        public static TMP_FontAsset TmpFont(Font font)
        {
            if (font == null) return null;
            if (TmpFonts.TryGetValue(font, out var asset) && asset != null) return asset;
            asset = TMP_FontAsset.CreateFontAsset(font);
            if (asset != null)
            {
                asset.isMultiAtlasTexturesEnabled = true;
                // 기본 Text는 없는 글자(✕·▶·◆ 등)를 OS 글꼴로 대신 그렸지만 TextMeshPro는 대체 글꼴을 직접 지정해야 한다.
                asset.fallbackFontAssetTable = SystemFallbacks();
            }
            TmpFonts[font] = asset;
            return asset;
        }

        private static List<TMP_FontAsset> _fallbacks;

        /// <summary>기호·한글 대체용 OS 글꼴(있는 것만). Windows 기준 — 다른 OS에서는 빈 목록일 수 있다.</summary>
        private static List<TMP_FontAsset> SystemFallbacks()
        {
            if (_fallbacks != null) return _fallbacks;
            _fallbacks = new List<TMP_FontAsset>();
            foreach (var family in new[] { "Segoe UI Symbol", "Malgun Gothic", "Segoe UI" })
            {
                try
                {
                    var f = TMP_FontAsset.CreateFontAsset(family, "Regular");
                    if (f == null) continue;
                    f.isMultiAtlasTexturesEnabled = true;
                    _fallbacks.Add(f);
                }
                catch (Exception) { /* 그 글꼴이 없는 시스템 */ }
            }
            return _fallbacks;
        }

        public static TextAlignmentOptions Align(TextAnchor a) => a switch
        {
            TextAnchor.UpperLeft => TextAlignmentOptions.TopLeft,
            TextAnchor.UpperCenter => TextAlignmentOptions.Top,
            TextAnchor.UpperRight => TextAlignmentOptions.TopRight,
            TextAnchor.MiddleLeft => TextAlignmentOptions.Left,
            TextAnchor.MiddleCenter => TextAlignmentOptions.Center,
            TextAnchor.MiddleRight => TextAlignmentOptions.Right,
            TextAnchor.LowerLeft => TextAlignmentOptions.BottomLeft,
            TextAnchor.LowerCenter => TextAlignmentOptions.Bottom,
            _ => TextAlignmentOptions.BottomRight
        };

        /// <summary>글자 하나(TextMeshPro). 가로는 줄바꿈, 세로는 넘쳐도 그린다.</summary>
        public static TextMeshProUGUI Label(Transform parent, string text, int size = 22, Color? color = null, TextAnchor align = TextAnchor.UpperLeft)
        {
            var rt = Rect(parent, "Text");
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            var font = TmpFont(Font);
            if (font != null) t.font = font;
            t.fontSize = size;
            t.color = color ?? TextColor;
            t.alignment = Align(align);
            t.text = text;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Overflow;
            t.richText = true;
            // 글꼴에 없는 기호(✓ ✕ ▸)는 투명 배경 기호 이미지로 대신 그리고, 글자 색으로 칠한다(사용자 지정 2026-12-07).
            if (SymbolSprites != null)
            {
                t.spriteAsset = SymbolSprites;
                t.tintAllSprites = true;
            }

            // 컴퓨터 화면의 도트 폰트에만 아주 약한 자간·행간을 적용해 글자끼리 뭉치는 느낌을 줄인다.
            // 기본 HUD와 다른 대화 UI의 글꼴 간격에는 영향을 주지 않는다.
            if (ComputerFont != null && Font == ComputerFont)
            {
                t.characterSpacing = 0.35f;
                t.lineSpacing = 1.5f;
            }

            t.raycastTarget = false;
            return t;
        }

        /// <summary>레이아웃 그룹 안에서 쓰는 줄 텍스트(높이는 내용에 맞춘다).</summary>
        public static TextMeshProUGUI Line(Transform parent, string text, int size = 22, Color? color = null)
        {
            var t = Label(parent, text, size, color);
            var fitter = t.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return t;
        }

        public static Button Button(Transform parent, string label, UnityAction onClick, bool interactable = true,
            float height = 44f, Color? color = null, int fontSize = 21)
        {
            var rt = Rect(parent, "Button:" + label);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color ?? ButtonColor;
            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = img;
            button.interactable = interactable;
            if (onClick != null) button.onClick.AddListener(onClick);
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;

            var text = Label(rt, label, fontSize, interactable ? TextColor : DimTextColor, TextAnchor.MiddleCenter);
            Stretch(text.rectTransform, 8, 2, 8, 2);
            return button;
        }

        public static VerticalLayoutGroup Vertical(RectTransform rt, float spacing = 6f, int padding = 10, bool fitHeight = false)
        {
            var v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            v.spacing = spacing;
            v.padding = new RectOffset(padding, padding, padding, padding);
            v.childControlHeight = true;
            v.childControlWidth = true;
            v.childForceExpandHeight = false;
            v.childForceExpandWidth = true;
            if (fitHeight)
                rt.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return v;
        }

        public static HorizontalLayoutGroup Horizontal(RectTransform rt, float spacing = 6f, int padding = 0)
        {
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = spacing;
            h.padding = new RectOffset(padding, padding, padding, padding);
            h.childControlHeight = true;
            h.childControlWidth = true;
            h.childForceExpandHeight = false;
            h.childForceExpandWidth = true;
            return h;
        }

        /// <summary>가로로 버튼을 늘어놓는 한 줄.</summary>
        public static RectTransform Row(Transform parent, float height = 44f)
        {
            var rt = Rect(parent, "Row");
            Horizontal(rt);
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;
            return rt;
        }

        /// <summary>세로 스크롤 영역. 반환값은 내용을 넣을 content(세로 레이아웃).</summary>
        public static RectTransform Scroll(RectTransform area, Color? background = null)
        {
            var bg = area.gameObject.GetComponent<Image>();
            if (bg == null) bg = area.gameObject.AddComponent<Image>(); // 에디터의 '가짜 null' 때문에 ?? 대신 명시적으로 비교
            bg.color = background ?? SubPanelColor;
            var scroll = area.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.scrollSensitivity = 30f;

            var viewport = Stretch(Rect(area, "Viewport"));
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = Rect(viewport, "Content");
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.offsetMin = content.offsetMax = Vector2.zero;
            Vertical(content, 6, 8, fitHeight: true);

            scroll.viewport = viewport;
            scroll.content = content;
            return content;
        }

        public static TMP_InputField Input(Transform parent, string placeholder, string value = "", bool multiLine = false, float height = 44f)
        {
            var rt = Rect(parent, "Input");
            var img = rt.gameObject.AddComponent<Image>();
            img.color = new Color(0.05f, 0.05f, 0.06f, 1f);
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;
            var input = InputOn(rt, placeholder, value, multiLine, 21, TextColor, DimTextColor, new Vector4(10, 6, 10, 6));
            input.targetGraphic = img;
            return input;
        }

        /// <summary>
        /// rt 위에 TextMeshPro 입력칸을 만든다(글자 영역 = rt 안쪽 padding만큼, 넘치는 글자는 잘라 보임).
        /// padding: 왼쪽, 아래, 오른쪽, 위.
        /// </summary>
        public static TMP_InputField InputOn(RectTransform rt, string placeholder, string value, bool multiLine, int size, Color textColor, Color placeholderColor, Vector4 padding)
        {
            var area = Stretch(Rect(rt, "TextArea"), padding.x, padding.y, padding.z, padding.w);
            area.gameObject.AddComponent<RectMask2D>();
            var ph = Label(area, placeholder, size, placeholderColor, multiLine ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft);
            Stretch(ph.rectTransform);
            ph.textWrappingMode = multiLine ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            var text = Label(area, "", size, textColor, multiLine ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft);
            Stretch(text.rectTransform);
            text.richText = false;
            text.textWrappingMode = multiLine ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;

            var input = rt.gameObject.AddComponent<TMP_InputField>();
            input.textViewport = area;
            input.textComponent = text;
            input.placeholder = ph;
            input.fontAsset = text.font;
            input.pointSize = size;
            input.richText = false;
            input.lineType = multiLine ? TMP_InputField.LineType.MultiLineNewline : TMP_InputField.LineType.SingleLine;
            input.text = value ?? "";
            return input;
        }

        public static Toggle Toggle(Transform parent, string label, bool value, Action<bool> onChanged)
        {
            var rt = Rect(parent, "Toggle:" + label);
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = 36;
            le.preferredHeight = 36;

            var box = Rect(rt, "Box");
            box.anchorMin = new Vector2(0, 0.5f);
            box.anchorMax = new Vector2(0, 0.5f);
            box.sizeDelta = new Vector2(26, 26);
            box.anchoredPosition = new Vector2(15, 0);
            var boxImg = box.gameObject.AddComponent<Image>();
            boxImg.color = ButtonColor;
            var check = Rect(box, "Check");
            Stretch(check, 5, 5, 5, 5);
            var checkImg = check.gameObject.AddComponent<Image>();
            checkImg.color = AccentColor;

            var text = Label(rt, label, 20, TextColor, TextAnchor.MiddleLeft);
            Stretch(text.rectTransform, 38, 0, 0, 0);

            var toggle = rt.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = boxImg;
            toggle.graphic = checkImg;
            toggle.isOn = value;
            toggle.onValueChanged.AddListener(v => onChanged?.Invoke(v));
            return toggle;
        }

        public static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
        }

        /// <summary>창 제목 + 닫기 버튼이 있는 전체 화면 패널. 반환값은 본문 영역.</summary>
        public static RectTransform Window(Transform parent, string title, UnityAction onClose, out RectTransform root,
            float minX = 0.03f, float minY = 0.04f, float maxX = 0.97f, float maxY = 0.96f)
        {
            root = Anchor(Panel(parent, "Window:" + title), minX, minY, maxX, maxY);
            var header = Anchor(Panel(root, "Header", SubPanelColor), 0, 1, 1, 1);
            header.offsetMin = new Vector2(0, -52);
            var titleText = Label(header, title, 26, TextColor, TextAnchor.MiddleLeft);
            Stretch(titleText.rectTransform, 16, 0, 160, 0);
            if (onClose != null)
            {
                var close = Button(header, "닫기", onClose, true, 40, AccentColor);
                var crt = (RectTransform)close.transform;
                crt.anchorMin = new Vector2(1, 0.5f);
                crt.anchorMax = new Vector2(1, 0.5f);
                crt.sizeDelta = new Vector2(130, 40);
                crt.anchoredPosition = new Vector2(-75, 0);
            }
            var body = Rect(root, "Body");
            Stretch(body, 10, 10, 10, 62);
            return body;
        }

        public static string Join(IEnumerable<string> lines) => string.Join("\n", lines);
    }
}
