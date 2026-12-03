using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 붉은 단서 이름을 종이 바깥의 화면 주변 배경에 띄운다.
    /// 화면 가장자리·종이 경계·다른 단어와 충돌하면 튕기며, 붉은 글씨 뒤의 넓은 번짐도 함께 움직인다.
    /// </summary>
    public sealed class FloatingWords : MonoBehaviour
    {
        public RectTransform Area;
        public RectTransform Paper;
        public TMPro.TMP_Text PaperText;
        public Camera ProjectionCamera;
        public Font Font;

        private const float PaperPadding = 20f;
        private const float ScreenPadding = 8f;
        private const float WordCollisionPadding = 6f;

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
        private Texture2D _hazeTexture;
        private bool _fading;

        private void OnDestroy()
        {
            if (_hazeTexture != null)
                Destroy(_hazeTexture);
        }

        public void Build(IEnumerable<string> words, int seed)
        {
            if (Area == null) return;
            Canvas.ForceUpdateCanvases();

            _random = new System.Random(seed);
            var areaSize = Area.rect.size;
            var tmpFont = Ui.TmpFont(Font);

            foreach (var value in words)
            {
                var group = new GameObject("Word:" + value, typeof(RectTransform));
                group.transform.SetParent(Area, false);
                var groupRect = (RectTransform)group.transform;
                groupRect.anchorMin = groupRect.anchorMax = new Vector2(0.5f, 0.5f);
                groupRect.pivot = new Vector2(0.5f, 0.5f);

                // 넓고 부드러운 번짐을 먼저 만들고 붉은 글씨를 그 위에 표시한다.
                if (_hazeTexture == null)
                    _hazeTexture = CreateWideHazeTexture();

                var hazeObject = new GameObject("ClueHaze", typeof(RectTransform), typeof(RawImage));
                hazeObject.transform.SetParent(groupRect, false);
                hazeObject.transform.SetAsFirstSibling();
                var hazeRect = (RectTransform)hazeObject.transform;
                hazeRect.anchorMin = hazeRect.anchorMax = new Vector2(0.5f, 0.5f);
                hazeRect.pivot = new Vector2(0.5f, 0.5f);
                hazeRect.anchoredPosition = Vector2.zero;

                var haze = hazeObject.GetComponent<RawImage>();
                haze.texture = _hazeTexture;
                haze.color = new Color(0.055f, 0.002f, 0.002f, 0.88f);
                haze.raycastTarget = false;

                var textObject = new GameObject("RedClueText", typeof(RectTransform));
                textObject.transform.SetParent(groupRect, false);
                var textRect = (RectTransform)textObject.transform;
                textRect.anchorMin = textRect.anchorMax = new Vector2(0.5f, 0.5f);
                textRect.pivot = new Vector2(0.5f, 0.5f);
                textRect.anchoredPosition = Vector2.zero;

                var text = textObject.AddComponent<TMPro.TextMeshProUGUI>();
                if (tmpFont != null) text.font = tmpFont;
                text.fontSize = 30;
                text.alignment = TMPro.TextAlignmentOptions.Center;
                text.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
                text.color = new Color(0.62f, 0.035f, 0.025f, 1f);
                text.raycastTarget = false;
                text.text = value;

                float preferredWidth = text.GetPreferredValues(value).x + 24f;
                float wordWidth = Mathf.Clamp(preferredWidth, 120f, Mathf.Max(120f, areaSize.x - 24f));
                groupRect.sizeDelta = new Vector2(wordWidth, 42f);
                textRect.sizeDelta = groupRect.sizeDelta;

                // 번짐은 글씨 상자보다 좌우 120px, 위아래 54px 더 넓게 퍼진다.
                hazeRect.sizeDelta = new Vector2(wordWidth + 240f, 150f);

                var word = new Word
                {
                    Rect = groupRect,
                    Text = text,
                    Haze = haze,
                    Value = value
                };
                groupRect.anchoredPosition = FindSafePosition(groupRect.rect.size, word);

                float angle = (float)(_random.NextDouble() * Mathf.PI * 2f);
                float speed = 18f + (float)_random.NextDouble() * 32f;
                word.Velocity = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * speed;
                _words.Add(word);
            }
        }

        private void Update()
        {
            if (_fading || Area == null || _words.Count == 0) return;

            Rect areaRect = Area.rect;
            bool hasPaperBounds = TryGetPaperBounds(out Rect paperBounds);
            float deltaTime = Mathf.Min(Time.deltaTime, 0.05f);

            // 먼저 각 단어를 개별적으로 이동시키고 종이·화면 경계에서 튕긴다.
            foreach (var word in _words)
            {
                if (word.Rect == null) continue;

                Vector2 wordSize = word.Rect.rect.size;
                Vector2 current = word.Rect.anchoredPosition;

                // 종이가 급지되면서 기존 단어 위치를 덮은 경우에만 가장 가까운 안전 여백으로 옮긴다.
                if (hasPaperBounds && OverlapsPaper(current, wordSize, paperBounds, PaperPadding))
                {
                    current = FindSafePosition(wordSize, word);
                    word.Rect.anchoredPosition = current;
                }

                Vector2 next = current + word.Velocity * deltaTime;
                BounceOffScreen(ref next, wordSize, areaRect, ref word.Velocity);

                if (hasPaperBounds)
                    BounceOffPaper(current, ref next, wordSize, paperBounds, ref word.Velocity);

                word.Rect.anchoredPosition = next;
            }

            // 이동을 마친 뒤 단어끼리 겹치는지 검사해 충돌 방향으로 튕겨낸다.
            ResolveWordCollisions(areaRect, hasPaperBounds, paperBounds);
        }

        private void BounceOffScreen(ref Vector2 position, Vector2 size, Rect areaRect, ref Vector2 velocity)
        {
            float minX = areaRect.xMin + size.x * 0.5f + ScreenPadding;
            float maxX = areaRect.xMax - size.x * 0.5f - ScreenPadding;
            float minY = areaRect.yMin + size.y * 0.5f + ScreenPadding;
            float maxY = areaRect.yMax - size.y * 0.5f - ScreenPadding;

            if (minX > maxX)
            {
                position.x = areaRect.center.x;
                velocity.x = 0f;
            }
            else if (position.x < minX)
            {
                position.x = minX;
                if (velocity.x < 0f) velocity.x = Mathf.Abs(velocity.x);
            }
            else if (position.x > maxX)
            {
                position.x = maxX;
                if (velocity.x > 0f) velocity.x = -Mathf.Abs(velocity.x);
            }

            if (minY > maxY)
            {
                position.y = areaRect.center.y;
                velocity.y = 0f;
            }
            else if (position.y < minY)
            {
                position.y = minY;
                if (velocity.y < 0f) velocity.y = Mathf.Abs(velocity.y);
            }
            else if (position.y > maxY)
            {
                position.y = maxY;
                if (velocity.y > 0f) velocity.y = -Mathf.Abs(velocity.y);
            }
        }

        private void BounceOffPaper(
            Vector2 current,
            ref Vector2 next,
            Vector2 wordSize,
            Rect paperBounds,
            ref Vector2 velocity)
        {
            Rect obstacle = ExpandedPaperBounds(paperBounds, wordSize, PaperPadding);
            if (!obstacle.Contains(next)) return;

            bool hitX = false;
            bool hitY = false;

            if (current.x <= obstacle.xMin && next.x > obstacle.xMin)
            {
                next.x = obstacle.xMin - 1f;
                velocity.x = -Mathf.Abs(velocity.x);
                hitX = true;
            }
            else if (current.x >= obstacle.xMax && next.x < obstacle.xMax)
            {
                next.x = obstacle.xMax + 1f;
                velocity.x = Mathf.Abs(velocity.x);
                hitX = true;
            }

            if (current.y <= obstacle.yMin && next.y > obstacle.yMin)
            {
                next.y = obstacle.yMin - 1f;
                velocity.y = -Mathf.Abs(velocity.y);
                hitY = true;
            }
            else if (current.y >= obstacle.yMax && next.y < obstacle.yMax)
            {
                next.y = obstacle.yMax + 1f;
                velocity.y = Mathf.Abs(velocity.y);
                hitY = true;
            }

            // 모서리에 비스듬히 부딪히면 양 축을 모두 반사한다.
            // 시작점이 이미 경계 안쪽인 예외 상황도 가장 가까운 바깥쪽으로 밀어낸다.
            if (!hitX && !hitY)
            {
                float left = Mathf.Abs(current.x - obstacle.xMin);
                float right = Mathf.Abs(current.x - obstacle.xMax);
                float bottom = Mathf.Abs(current.y - obstacle.yMin);
                float top = Mathf.Abs(current.y - obstacle.yMax);
                float nearest = Mathf.Min(left, right, bottom, top);

                if (nearest == left || nearest == right)
                {
                    bool fromLeft = current.x <= obstacle.center.x;
                    next.x = fromLeft ? obstacle.xMin - 1f : obstacle.xMax + 1f;
                    velocity.x = fromLeft ? -Mathf.Abs(velocity.x) : Mathf.Abs(velocity.x);
                }
                else
                {
                    bool fromBottom = current.y <= obstacle.center.y;
                    next.y = fromBottom ? obstacle.yMin - 1f : obstacle.yMax + 1f;
                    velocity.y = fromBottom ? -Mathf.Abs(velocity.y) : Mathf.Abs(velocity.y);
                }
            }

            if (obstacle.Contains(next))
                next = current;
        }

        private void ResolveWordCollisions(Rect areaRect, bool hasPaperBounds, Rect paperBounds)
        {
            for (int i = 0; i < _words.Count; i++)
            {
                var a = _words[i];
                if (a.Rect == null) continue;

                for (int j = i + 1; j < _words.Count; j++)
                {
                    var b = _words[j];
                    if (b.Rect == null) continue;

                    Vector2 aPosition = a.Rect.anchoredPosition;
                    Vector2 bPosition = b.Rect.anchoredPosition;
                    Vector2 aSize = a.Rect.rect.size;
                    Vector2 bSize = b.Rect.rect.size;

                    float overlapX = (aSize.x + bSize.x) * 0.5f
                        + WordCollisionPadding - Mathf.Abs(bPosition.x - aPosition.x);
                    float overlapY = (aSize.y + bSize.y) * 0.5f
                        + WordCollisionPadding - Mathf.Abs(bPosition.y - aPosition.y);

                    if (overlapX <= 0f || overlapY <= 0f) continue;

                    // 겹침이 더 적은 축으로 밀어내 충돌 방향을 정한다.
                    bool horizontalFirst = overlapX <= overlapY;
                    bool separated = TrySeparatePair(
                        a, b, horizontalFirst, overlapX, areaRect, hasPaperBounds, paperBounds);

                    if (!separated)
                    {
                        TrySeparatePair(
                            a, b, !horizontalFirst, horizontalFirst ? overlapY : overlapX,
                            areaRect, hasPaperBounds, paperBounds);
                    }
                }
            }
        }

        private bool TrySeparatePair(
            Word a,
            Word b,
            bool horizontal,
            float overlap,
            Rect areaRect,
            bool hasPaperBounds,
            Rect paperBounds)
        {
            Vector2 aPosition = a.Rect.anchoredPosition;
            Vector2 bPosition = b.Rect.anchoredPosition;
            Vector2 aSize = a.Rect.rect.size;
            Vector2 bSize = b.Rect.rect.size;

            float delta = horizontal ? bPosition.x - aPosition.x : bPosition.y - aPosition.y;
            float direction = Mathf.Abs(delta) > 0.01f
                ? Mathf.Sign(delta)
                : (horizontal ? Mathf.Sign(b.Velocity.x - a.Velocity.x) : Mathf.Sign(b.Velocity.y - a.Velocity.y));
            if (Mathf.Abs(direction) < 0.01f) direction = 1f;

            float separation = overlap + 1.5f;
            Vector2 axis = horizontal ? Vector2.right : Vector2.up;
            Vector2 candidateA = aPosition - axis * (direction * separation * 0.5f);
            Vector2 candidateB = bPosition + axis * (direction * separation * 0.5f);

            bool aFits = CanOccupy(candidateA, aSize, areaRect, hasPaperBounds, paperBounds);
            bool bFits = CanOccupy(candidateB, bSize, areaRect, hasPaperBounds, paperBounds);

            if (aFits && bFits)
            {
                a.Rect.anchoredPosition = candidateA;
                b.Rect.anchoredPosition = candidateB;
            }
            else if (aFits)
            {
                candidateA = aPosition - axis * (direction * separation);
                if (!CanOccupy(candidateA, aSize, areaRect, hasPaperBounds, paperBounds))
                    return false;
                a.Rect.anchoredPosition = candidateA;
            }
            else if (bFits)
            {
                candidateB = bPosition + axis * (direction * separation);
                if (!CanOccupy(candidateB, bSize, areaRect, hasPaperBounds, paperBounds))
                    return false;
                b.Rect.anchoredPosition = candidateB;
            }
            else
            {
                return false;
            }

            // 서로 가까워지는 중일 때만 법선 속도를 교환해 튕기는 느낌을 만든다.
            float velocityA = horizontal ? a.Velocity.x : a.Velocity.y;
            float velocityB = horizontal ? b.Velocity.x : b.Velocity.y;
            float relativeVelocity = (velocityB - velocityA) * direction;
            if (relativeVelocity < 0f)
            {
                if (horizontal)
                {
                    a.Velocity.x = velocityB;
                    b.Velocity.x = velocityA;
                }
                else
                {
                    a.Velocity.y = velocityB;
                    b.Velocity.y = velocityA;
                }
            }

            return true;
        }

        private bool CanOccupy(
            Vector2 position,
            Vector2 size,
            Rect areaRect,
            bool hasPaperBounds,
            Rect paperBounds)
        {
            float halfWidth = size.x * 0.5f;
            float halfHeight = size.y * 0.5f;
            if (position.x - halfWidth < areaRect.xMin + ScreenPadding
                || position.x + halfWidth > areaRect.xMax - ScreenPadding
                || position.y - halfHeight < areaRect.yMin + ScreenPadding
                || position.y + halfHeight > areaRect.yMax - ScreenPadding)
                return false;

            return !hasPaperBounds || !OverlapsPaper(position, size, paperBounds, PaperPadding);
        }

        private Vector2 FindSafePosition(Vector2 wordSize, Word ignore)
        {
            Rect areaRect = Area.rect;
            float minX = areaRect.xMin + wordSize.x * 0.5f + ScreenPadding;
            float maxX = areaRect.xMax - wordSize.x * 0.5f - ScreenPadding;
            float minY = areaRect.yMin + wordSize.y * 0.5f + ScreenPadding;
            float maxY = areaRect.yMax - wordSize.y * 0.5f - ScreenPadding;

            if (minX >= maxX || minY >= maxY)
                return areaRect.center;

            bool hasPaperBounds = TryGetPaperBounds(out Rect paperBounds);

            // 가능한 여백을 넉넉히 탐색해 종이나 다른 글씨와 겹치지 않는 곳에 배치한다.
            for (int attempt = 0; attempt < 480; attempt++)
            {
                Vector2 candidate = new Vector2(
                    Mathf.Lerp(minX, maxX, (float)_random.NextDouble()),
                    Mathf.Lerp(minY, maxY, (float)_random.NextDouble()));

                if (CanOccupy(candidate, wordSize, areaRect, hasPaperBounds, paperBounds)
                    && !OverlapsOtherWords(candidate, wordSize, ignore))
                    return candidate;
            }

            // 화면 대부분을 종이가 차지할 때는 종이의 네 바깥쪽 띠를 따라 위치를 찾는다.
            if (hasPaperBounds)
            {
                Rect obstacle = ExpandedPaperBounds(paperBounds, wordSize, PaperPadding);
                for (int i = 0; i < 24; i++)
                {
                    float t = (i + 0.5f) / 24f;
                    Vector2[] candidates =
                    {
                        new Vector2(obstacle.xMin - 2f, Mathf.Lerp(minY, maxY, t)),
                        new Vector2(obstacle.xMax + 2f, Mathf.Lerp(minY, maxY, t)),
                        new Vector2(Mathf.Lerp(minX, maxX, t), obstacle.yMin - 2f),
                        new Vector2(Mathf.Lerp(minX, maxX, t), obstacle.yMax + 2f)
                    };

                    foreach (var candidate in candidates)
                    {
                        if (CanOccupy(candidate, wordSize, areaRect, true, paperBounds)
                            && !OverlapsOtherWords(candidate, wordSize, ignore))
                            return candidate;
                    }
                }
            }

            // 다른 단어와는 겹쳐도 종이 안에 들어가거나 화면 가장자리에 고정되지 않도록 한다.
            for (int attempt = 0; attempt < 240; attempt++)
            {
                Vector2 candidate = new Vector2(
                    Mathf.Lerp(minX, maxX, (float)_random.NextDouble()),
                    Mathf.Lerp(minY, maxY, (float)_random.NextDouble()));

                if (CanOccupy(candidate, wordSize, areaRect, hasPaperBounds, paperBounds))
                    return candidate;
            }

            // 화면 내부의 마지막 위치. 이후 Update에서 종이 경계에 닿으면 다시 반사 처리한다.
            return new Vector2(
                Mathf.Clamp(areaRect.center.x, minX, maxX),
                Mathf.Clamp(areaRect.center.y, minY, maxY));
        }

        private bool OverlapsOtherWords(Vector2 position, Vector2 size, Word ignore)
        {
            foreach (var other in _words)
            {
                if (other == null || other == ignore || other.Rect == null) continue;
                Vector2 otherPosition = other.Rect.anchoredPosition;
                Vector2 otherSize = other.Rect.rect.size;
                if (Mathf.Abs(position.x - otherPosition.x)
                        < (size.x + otherSize.x) * 0.5f + WordCollisionPadding
                    && Mathf.Abs(position.y - otherPosition.y)
                        < (size.y + otherSize.y) * 0.5f + WordCollisionPadding)
                    return true;
            }
            return false;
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
                Vector3 screen = ProjectionCamera.WorldToScreenPoint(corners[i]);
                if (screen.z <= 0.01f) return false;

                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    Area, screen, null, out Vector2 local))
                    return false;

                min = Vector2.Min(min, local);
                max = Vector2.Max(max, local);
            }

            bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return bounds.width > 1f && bounds.height > 1f;
        }

        private static Rect ExpandedPaperBounds(Rect paperBounds, Vector2 wordSize, float padding)
        {
            float x = wordSize.x * 0.5f + padding;
            float y = wordSize.y * 0.5f + padding;
            return Rect.MinMaxRect(
                paperBounds.xMin - x,
                paperBounds.yMin - y,
                paperBounds.xMax + x,
                paperBounds.yMax + y);
        }

        private static bool OverlapsPaper(Vector2 center, Vector2 size, Rect paperBounds, float padding)
        {
            return ExpandedPaperBounds(paperBounds, size, padding).Contains(center);
        }

        private static Texture2D CreateWideHazeTexture()
        {
            const int width = 160;
            const int height = 96;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "FloatingClueWideHaze"
            };

            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float dx = (x + 0.5f) / width * 2f - 1f;
                float dy = (y + 0.5f) / height * 2f - 1f;
                float radius = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = 1f - Mathf.SmoothStep(0.12f, 1f, Mathf.Clamp01(radius));
                alpha = Mathf.Pow(alpha, 0.72f);
                texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }

            texture.Apply();
            return texture;
        }

        private Vector2 GetPaperLandingPoint()
        {
            if (Paper != null && ProjectionCamera != null && Area != null)
            {
                var corners = new Vector3[4];
                Paper.GetWorldCorners(corners);
                Vector3 bottomCenter = (corners[0] + corners[3]) * 0.5f;
                Vector3 topCenter = (corners[1] + corners[2]) * 0.5f;
                Vector3 bottomScreen = ProjectionCamera.WorldToScreenPoint(bottomCenter);
                Vector3 topScreen = ProjectionCamera.WorldToScreenPoint(topCenter);

                if (bottomScreen.z > 0.01f && topScreen.z > 0.01f
                    && RectTransformUtility.ScreenPointToLocalPointInRectangle(Area, bottomScreen, null, out Vector2 bottomLocal)
                    && RectTransformUtility.ScreenPointToLocalPointInRectangle(Area, topScreen, null, out Vector2 topLocal))
                {
                    Vector2 pageUp = (topLocal - bottomLocal).normalized;
                    return bottomLocal + pageUp * 22f;
                }
            }

            return Area != null ? new Vector2(Area.rect.center.x, Area.rect.yMin + 20f) : Vector2.zero;
        }

        /// <summary>맞힌 핵심 단어를 떠다니는 영역에서 없앤다.</summary>
        public void Remove(string value)
        {
            var word = _words.Find(x => x.Value == value);
            if (word == null) return;
            if (word.Rect != null)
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

                    var textColor = word.Text.color;
                    textColor.a = 1f - fade;
                    word.Text.color = textColor;

                    if (word.Haze != null)
                    {
                        var hazeColor = word.Haze.color;
                        hazeColor.a = 0.88f * (1f - fade);
                        word.Haze.color = hazeColor;
                    }
                }
                yield return null;
            }

            Destroy(gameObject);
        }
    }
}
