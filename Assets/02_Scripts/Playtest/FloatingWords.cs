using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 붉은 단서 이름을 종이 바깥의 화면 주변 배경에 띄운다.
    /// 종이와 겹치지 않는 화면 여백을 따라 천천히 움직이며, 정답을 입력하면 종이 아래쪽으로 모여 사라진다.
    /// </summary>
    public sealed class FloatingWords : MonoBehaviour
    {
        public RectTransform Area;
        public RectTransform Paper;
        public TMPro.TMP_Text PaperText;
        public Camera ProjectionCamera;
        public Font Font;

        private sealed class Word
        {
            public RectTransform Rect;
            public TMPro.TMP_Text Text;
            public RawImage Haze;
            public Vector2 Velocity;
            public string Value;
        }

        private readonly List<Word> _words = new List<Word>();
        private System.Random _random;
        private Texture2D _wordHazeTexture;
        private bool _fading;

        private void OnDestroy()
        {
            if (_wordHazeTexture != null)
                Destroy(_wordHazeTexture);
        }

        public void Build(IEnumerable<string> words, int seed)
        {
            if (Area == null) return;
            Canvas.ForceUpdateCanvases();

            _random = new System.Random(seed);
            var size = Area.rect.size;

            foreach (var value in words)
            {
                var go = new GameObject("Word:" + value, typeof(RectTransform));
                go.transform.SetParent(Area, false);
                var rt = (RectTransform)go.transform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);

                if (_wordHazeTexture == null)
                    _wordHazeTexture = CreateWordHazeTexture();

                var hazeObject = new GameObject("WordHaze", typeof(RectTransform), typeof(RawImage));
                hazeObject.transform.SetParent(rt, false);
                var hazeRect = (RectTransform)hazeObject.transform;
                hazeRect.anchorMin = hazeRect.anchorMax = new Vector2(0.5f, 0.5f);
                hazeRect.pivot = new Vector2(0.5f, 0.5f);
                hazeRect.anchoredPosition = Vector2.zero;
                hazeRect.sizeDelta = new Vector2(1f, 68f);
                var haze = hazeObject.GetComponent<RawImage>();
                haze.texture = _wordHazeTexture;
                haze.color = new Color(0.015f, 0.003f, 0.002f, 0.78f);
                haze.raycastTarget = false;

                var textObject = new GameObject("RedClueText", typeof(RectTransform));
                textObject.transform.SetParent(rt, false);
                var textRect = (RectTransform)textObject.transform;
                textRect.anchorMin = textRect.anchorMax = new Vector2(0.5f, 0.5f);
                textRect.pivot = new Vector2(0.5f, 0.5f);
                textRect.anchoredPosition = Vector2.zero;

                var text = textObject.AddComponent<TMPro.TextMeshProUGUI>();
                var tmpFont = Ui.TmpFont(Font);
                if (tmpFont != null) text.font = tmpFont;
                text.fontSize = 30;
                text.alignment = TMPro.TextAlignmentOptions.Center;
                text.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
                text.color = new Color(0.62f, 0.035f, 0.025f, 1f);
                text.raycastTarget = false;
                text.text = value;

                float preferredWidth = text.GetPreferredValues(value).x + 24f;
                float wordWidth = Mathf.Clamp(preferredWidth, 120f, Mathf.Max(120f, size.x - 24f));
                rt.sizeDelta = new Vector2(wordWidth + 84f, 68f);
                hazeRect.sizeDelta = rt.sizeDelta;
                textRect.sizeDelta = new Vector2(wordWidth, 42f);
                rt.anchoredPosition = FindSafePosition(rt.sizeDelta);

                float angle = (float)(_random.NextDouble() * Mathf.PI * 2);
                float speed = 12f + (float)_random.NextDouble() * 26f;
                _words.Add(new Word
                {
                    Rect = rt,
                    Text = text,
                    Haze = haze,
                    Value = value,
                    Velocity = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * speed
                });
            }
        }

        private void Update()
        {
            if (_fading || Area == null) return;

            Rect areaRect = Area.rect;
            bool hasPaperBounds = TryGetPaperBounds(out Rect paperBounds);

            foreach (var word in _words)
            {
                if (word.Rect == null) continue;

                Vector2 wordSize = word.Rect.rect.size;
                Vector2 p = word.Rect.anchoredPosition;

                // 종이가 급지되어 움직일 때 단어가 종이 안으로 들어가면 주변 배경 여백으로 되돌린다.
                if (hasPaperBounds && OverlapsPaper(p, wordSize, paperBounds, 18f))
                    p = FindSafePosition(wordSize);

                Vector2 next = p + word.Velocity * Time.deltaTime;
                float halfWidth = wordSize.x * 0.5f;
                float halfHeight = wordSize.y * 0.5f;
                float minX = areaRect.xMin + halfWidth + 8f;
                float maxX = areaRect.xMax - halfWidth - 8f;
                float minY = areaRect.yMin + halfHeight + 8f;
                float maxY = areaRect.yMax - halfHeight - 8f;

                if (next.x > maxX && word.Velocity.x > 0f)
                    word.Velocity.x = -Mathf.Abs(word.Velocity.x);
                else if (next.x < minX && word.Velocity.x < 0f)
                    word.Velocity.x = Mathf.Abs(word.Velocity.x);

                if (next.y > maxY && word.Velocity.y > 0f)
                    word.Velocity.y = -Mathf.Abs(word.Velocity.y);
                else if (next.y < minY && word.Velocity.y < 0f)
                    word.Velocity.y = Mathf.Abs(word.Velocity.y);

                next = new Vector2(
                    Mathf.Clamp(p.x + word.Velocity.x * Time.deltaTime, minX, maxX),
                    Mathf.Clamp(p.y + word.Velocity.y * Time.deltaTime, minY, maxY));

                // 종이 영역과 충돌하면 종이의 가장 가까운 방향에서 튕긴다.
                if (hasPaperBounds && OverlapsPaper(next, wordSize, paperBounds, 18f))
                {
                    float normalizedX = Mathf.Abs(p.x - paperBounds.center.x) / Mathf.Max(1f, paperBounds.width * 0.5f);
                    float normalizedY = Mathf.Abs(p.y - paperBounds.center.y) / Mathf.Max(1f, paperBounds.height * 0.5f);

                    if (normalizedX >= normalizedY)
                        word.Velocity.x *= -1f;
                    else
                        word.Velocity.y *= -1f;

                    next = p;
                }

                word.Rect.anchoredPosition = next;
            }
        }

        private Vector2 FindSafePosition(Vector2 wordSize)
        {
            Rect areaRect = Area.rect;
            float halfWidth = wordSize.x * 0.5f;
            float halfHeight = wordSize.y * 0.5f;
            float minX = areaRect.xMin + halfWidth + 8f;
            float maxX = areaRect.xMax - halfWidth - 8f;
            float minY = areaRect.yMin + halfHeight + 8f;
            float maxY = areaRect.yMax - halfHeight - 8f;

            if (minX > maxX || minY > maxY)
                return areaRect.center;

            bool hasPaperBounds = TryGetPaperBounds(out Rect paperBounds);
            for (int attempt = 0; attempt < 240; attempt++)
            {
                var candidate = new Vector2(
                    Mathf.Lerp(minX, maxX, (float)_random.NextDouble()),
                    Mathf.Lerp(minY, maxY, (float)_random.NextDouble()));

                if (!hasPaperBounds || !OverlapsPaper(candidate, wordSize, paperBounds, 18f))
                    return candidate;
            }

            // 종이가 화면 대부분을 차지하는 경우에는 종이의 네 모서리 바깥 여백을 우선 사용한다.
            if (hasPaperBounds)
            {
                var candidates = new[]
                {
                    new Vector2(paperBounds.xMin - halfWidth - 22f, Mathf.Clamp(paperBounds.center.y, minY, maxY)),
                    new Vector2(paperBounds.xMax + halfWidth + 22f, Mathf.Clamp(paperBounds.center.y, minY, maxY)),
                    new Vector2(Mathf.Clamp(paperBounds.center.x, minX, maxX), paperBounds.yMin - halfHeight - 22f),
                    new Vector2(Mathf.Clamp(paperBounds.center.x, minX, maxX), paperBounds.yMax + halfHeight + 22f)
                };

                foreach (var candidate in candidates)
                {
                    var clamped = new Vector2(
                        Mathf.Clamp(candidate.x, minX, maxX),
                        Mathf.Clamp(candidate.y, minY, maxY));
                    if (!OverlapsPaper(clamped, wordSize, paperBounds, 18f))
                        return clamped;
                }
            }

            return new Vector2(
                Mathf.Lerp(minX, maxX, (float)_random.NextDouble()),
                Mathf.Lerp(minY, maxY, (float)_random.NextDouble()));
        }

        private bool TryGetPaperBounds(out Rect bounds)
        {
            bounds = default;
            if (Area == null || Paper == null || ProjectionCamera == null)
                return false;

            var corners = new Vector3[4];
            Paper.GetWorldCorners(corners);

            Vector2 min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < corners.Length; i++)
            {
                Vector2 screen = RectTransformUtility.WorldToScreenPoint(ProjectionCamera, corners[i]);
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(Area, screen, null, out Vector2 local))
                    return false;

                min = Vector2.Min(min, local);
                max = Vector2.Max(max, local);
            }

            bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return bounds.width > 1f && bounds.height > 1f;
        }

        private static bool OverlapsPaper(Vector2 center, Vector2 size, Rect paperBounds, float padding)
        {
            var wordBounds = Rect.MinMaxRect(
                center.x - size.x * 0.5f,
                center.y - size.y * 0.5f,
                center.x + size.x * 0.5f,
                center.y + size.y * 0.5f);

            var protectedPaper = Rect.MinMaxRect(
                paperBounds.xMin - padding,
                paperBounds.yMin - padding,
                paperBounds.xMax + padding,
                paperBounds.yMax + padding);

            return protectedPaper.Overlaps(wordBounds);
        }

        private Vector2 GetPaperLandingPoint()
        {
            if (Paper != null && ProjectionCamera != null && Area != null)
            {
                var corners = new Vector3[4];
                Paper.GetWorldCorners(corners);
                Vector3 bottomCenter = (corners[0] + corners[3]) * 0.5f;
                Vector3 topCenter = (corners[1] + corners[2]) * 0.5f;
                Vector2 bottomScreen = RectTransformUtility.WorldToScreenPoint(ProjectionCamera, bottomCenter);
                Vector2 topScreen = RectTransformUtility.WorldToScreenPoint(ProjectionCamera, topCenter);

                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(Area, bottomScreen, null, out Vector2 bottomLocal)
                    && RectTransformUtility.ScreenPointToLocalPointInRectangle(Area, topScreen, null, out Vector2 topLocal))
                {
                    Vector2 pageUp = (topLocal - bottomLocal).normalized;
                    return bottomLocal + pageUp * 22f;
                }
            }

            return Area != null ? new Vector2(Area.rect.center.x, Area.rect.yMin + 20f) : Vector2.zero;
        }

        private static Texture2D CreateWordHazeTexture()
        {
            const int width = 128;
            const int height = 64;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "FloatingClueWordHaze"
            };

            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float dx = (x + 0.5f) / width * 2f - 1f;
                float dy = (y + 0.5f) / height * 2f - 1f;
                float radius = Mathf.Pow(
                    Mathf.Pow(Mathf.Abs(dx), 3f) + Mathf.Pow(Mathf.Abs(dy), 3f),
                    1f / 3f);
                float alpha = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(radius));
                texture.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Pow(alpha, 1.8f)));
            }

            texture.Apply();
            return texture;
        }

        /// <summary>맞힌 핵심 단어를 떠다니는 영역에서 없앤다.</summary>
        public void Remove(string value)
        {
            var word = _words.Find(x => x.Value == value);
            if (word == null) return;
            Destroy(word.Rect.gameObject);
            _words.Remove(word);
        }

        /// <summary>모든 힌트·함정 단어를 점차 흐린 뒤 종이 위로 모아 지운다.</summary>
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

            Vector2 landing = GetPaperLandingPoint();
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

                    float individual = Mathf.Clamp01(travel * (0.92f + i * 0.025f));
                    word.Rect.anchoredPosition = Vector2.Lerp(origins[i], landing, individual);
                    word.Rect.localScale = Vector3.one * Mathf.Lerp(1f, 0.58f, individual);
                    var color = word.Text.color;
                    color.a = 1f - fade;
                    word.Text.color = color;

                    if (word.Haze != null)
                    {
                        var hazeColor = word.Haze.color;
                        hazeColor.a = 0.78f * (1f - fade);
                        word.Haze.color = hazeColor;
                    }
                }
                yield return null;
            }

            Destroy(gameObject);
        }
    }
}