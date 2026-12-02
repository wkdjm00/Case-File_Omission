using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// UI-404 떠다니는 단어(03 진행 방식 3·4·6·7). 핵심 단어와 함정 단어가 보고서 주변을 서로 다른 방향·속도로 천천히 떠다니고,
    /// 단어 자체는 선명하다. 움직임은 단어에만 적용하며, 보고서 본문은 읽기 쉽도록 색상과 위치를 유지한다.
    /// 문장에 필요한 단어를 모두 입력하면 모든 단어가 흐려진 뒤 사라진다(FadeOutAndDestroy).
    /// 함정 단어 목록은 노션에 없어(미정) 호출자가 임시 목록을 넘긴다.
    /// </summary>
    public sealed class FloatingWords : MonoBehaviour
    {
        public RectTransform Area;
        public RectTransform Paper;
        public TMPro.TMP_Text PaperText;
        public Font Font;

        private sealed class Word
        {
            public RectTransform Rect;
            public TMPro.TMP_Text Text;
            public Vector2 Velocity;
            public string Value;
        }

        private readonly List<Word> _words = new List<Word>();
        private bool _fading;

        public void Build(IEnumerable<string> words, int seed)
        {
            var random = new System.Random(seed);
            var size = Area.rect.size;
            foreach (var value in words)
            {
                var go = new GameObject("Word:" + value, typeof(RectTransform));
                go.transform.SetParent(Area, false);
                var rt = (RectTransform)go.transform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(320, 34);
                rt.anchoredPosition = new Vector2((float)(random.NextDouble() - 0.5) * size.x * 0.9f, (float)(random.NextDouble() - 0.5) * size.y * 0.9f);
                var text = go.AddComponent<TMPro.TextMeshProUGUI>();
                var tmpFont = Ui.TmpFont(Font);
                if (tmpFont != null) text.font = tmpFont;
                text.fontSize = 30;
                text.alignment = TMPro.TextAlignmentOptions.Center;
                text.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
                text.color = new Color(0.62f, 0.035f, 0.025f, 1f);
                text.raycastTarget = false;
                text.text = value;
                float angle = (float)(random.NextDouble() * Mathf.PI * 2);
                float speed = 12f + (float)random.NextDouble() * 26f;
                _words.Add(new Word { Rect = rt, Text = text, Value = value, Velocity = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * speed });
            }
        }

        private void Update()
        {
            if (_fading || Area == null) return;
            var half = Area.rect.size * 0.5f;
            foreach (var w in _words)
            {
                var p = w.Rect.anchoredPosition + w.Velocity * Time.deltaTime;
                if (Mathf.Abs(p.x) > half.x - 100) w.Velocity.x = -w.Velocity.x;
                if (Mathf.Abs(p.y) > half.y - 24) w.Velocity.y = -w.Velocity.y;
                w.Rect.anchoredPosition = new Vector2(
                    Mathf.Clamp(p.x, -half.x + 100, half.x - 100),
                    Mathf.Clamp(p.y, -half.y + 24, half.y - 24));
            }

            // 중요: 떠다니는 단어가 본문에 가까워져도 보고서 글씨의 색상·좌표는 변경하지 않는다.
            // 매 프레임 투명도와 위치를 흔들던 처리가 타자기 글자를 깜박이고 흐리게 보이게 했다.
        }

        /// <summary>맞힌 핵심 단어를 떠다니는 영역에서 없앤다.</summary>
        public void Remove(string value)
        {
            var w = _words.Find(x => x.Value == value);
            if (w == null) return;
            Destroy(w.Rect.gameObject);
            _words.Remove(w);
        }

        /// <summary>모든 힌트·함정 단어를 점차 흐린 뒤 지운다.</summary>
        public void FadeOutAndDestroy(float seconds = 0.8f) => StartCoroutine(Fade(seconds));

        private IEnumerator Fade(float seconds)
        {
            if (_fading) yield break;
            _fading = true;

            if (Area == null || _words.Count == 0)
            {
                Destroy(gameObject);
                yield break;
            }

            // 정답 단어는 제자리에서 흐려지지 않고, 종이의 입력선 쪽으로 모여 실제 기록되는 듯 이동한다.
            // 이 연출은 떠다니는 단어에만 적용하고, 이미 찍힌 본문 텍스트에는 손대지 않는다.
            Vector2 landing = new Vector2(0f, -Area.rect.height * 0.5f + 20f);
            var origins = new Vector2[_words.Count];
            for (int i = 0; i < _words.Count; i++)
                origins[i] = _words[i].Rect != null ? _words[i].Rect.anchoredPosition : landing;

            float duration = Mathf.Max(0.1f, seconds);
            for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
            {
                float t = Mathf.Clamp01(elapsed / duration);
                float travel = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.72f));
                float fade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.58f) / 0.42f));

                for (int i = 0; i < _words.Count; i++)
                {
                    var word = _words[i];
                    if (word.Rect == null || word.Text == null) continue;

                    // 각 단어는 살짝 다른 속도로 모여들어 한 줄에 흡수된다.
                    float individual = Mathf.Clamp01(travel * (0.92f + i * 0.025f));
                    word.Rect.anchoredPosition = Vector2.Lerp(origins[i], landing, individual);
                    word.Rect.localScale = Vector3.one * Mathf.Lerp(1f, 0.58f, individual);
                    var color = word.Text.color;
                    color.a = 1f - fade;
                    word.Text.color = color;
                }
                yield return null;
            }

            Destroy(gameObject);
        }
    }
}
