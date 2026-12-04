using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CaseFileOmission.UI
{
    /// <summary>
    /// 대화 선택지 한 줄의 마우스 강조(사용자 지정 2026-12-04): 마우스를 올리면 글자가 금빛으로 밝아지고 뒤에 옅은 띠가 깔리며 살짝 오른쪽으로 들어간다.
    /// F8 영상은 마우스를 움직이지 않으므로 FieldHud.HighlightChoiceAt·PhoneCallUI의 자동 선택이 같은 강조를 직접 켠다.
    /// </summary>
    public sealed class ChoiceHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public static readonly Color NormalText = new Color(0.78f, 0.78f, 0.78f, 1f);
        private static readonly Color HoverText = new Color(1f, 0.86f, 0.55f, 1f);
        private static readonly Color HoverBand = new Color(1f, 0.82f, 0.45f, 0.14f);
        private const float HoverIndent = 10f;

        public Image Band;
        public TMP_Text Text;
        private bool _hover;

        public void OnPointerEnter(PointerEventData eventData) => SetHover(true);
        public void OnPointerExit(PointerEventData eventData) => SetHover(false);

        public void SetHover(bool on)
        {
            if (_hover == on) return;
            _hover = on;
            if (Text != null)
            {
                Text.color = on ? HoverText : NormalText;
                var margin = Text.margin;
                margin.x = on ? 3f + HoverIndent : 3f;
                Text.margin = margin;
            }
            if (Band != null) Band.color = on ? HoverBand : Color.clear;
        }
    }
}
