using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 종이에 인쇄될 전체 문자열은 한 번만 설정하고 maxVisibleCharacters로 출력 범위만 늘린다.
    /// 글자마다 TMP_Text.text를 다시 만들던 방식은 본문 전체의 메시를 반복 갱신해 깜박임처럼 보일 수 있다.
    /// 한글 음절의 타건음과 줄바꿈 복귀음은 유지하되, 본문 색상·레이아웃은 출력 중 변경하지 않는다.
    /// </summary>
    public sealed class TypewriterText : MonoBehaviour
    {
        public TMPro.TMP_Text Target;
        public RectTransform Carriage;
        public string FullText = "";
        public int StartLength;
        public float StageDelay = 0.03f;
        public float ReturnDelay = 0.18f;
        public Dictionary<int, int> RevealedRanges = new Dictionary<int, int>();
        public Action<int> OnProgress;
        public Action OnFinished;

        public bool IsTyping { get; private set; }

        private bool _skip;
        private static AudioClip _click, _return;
        private AudioSource _audio;

        public void Skip() => _skip = true;

        private object Wait(float seconds) => _skip ? null : new WaitForSeconds(seconds);

        private void Start()
        {
            if (Target == null)
            {
                IsTyping = false;
                OnFinished?.Invoke();
                return;
            }

            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.volume = 0.35f;
            _click ??= MakeClick();
            _return ??= MakeReturn();

            // 문자열과 글꼴 색상은 한 번만 지정한다. 이후에는 표시 문자 수만 늘린다.
            Target.richText = false;
            Target.color = new Color(0.055f, 0.032f, 0.018f, 1f);
            Target.text = FullText ?? "";
            Target.maxVisibleCharacters = Mathf.Clamp(StartLength, 0, Target.textInfo.characterCount);
            StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            IsTyping = true;
            int visible = Mathf.Clamp(StartLength, 0, (FullText ?? "").Length);
            Target.maxVisibleCharacters = visible;
            OnProgress?.Invoke(visible);

            for (int i = visible; i < FullText.Length; i++)
            {
                char c = FullText[i];
                if (c == '\n')
                {
                    // 줄바꿈도 본문 문자열을 다시 만들지 않고 다음 글자 수만 표시한다.
                    visible = i + 1;
                    Target.maxVisibleCharacters = visible;
                    Play(_return);
                    OnProgress?.Invoke(visible);
                    if (!_skip) yield return Wait(ReturnDelay);
                    continue;
                }

                // 한글은 초성·중성·종성의 타건음을 들려주고 완성된 음절을 한 번에 드러낸다.
                // 조합 중간 문자열로 본문 전체를 교체하지 않아 글자 깜박임을 막는다.
                foreach (var _ in ComposeStages(c))
                {
                    Play(_click);
                    if (!_skip) yield return Wait(StageDelay);
                }

                visible = i + 1;
                Target.maxVisibleCharacters = visible;
                OnProgress?.Invoke(visible);
            }

            Target.maxVisibleCharacters = Target.textInfo.characterCount;
            IsTyping = false;
            OnFinished?.Invoke();
        }

        private void Play(AudioClip clip)
        {
            if (_audio != null && clip != null)
                _audio.PlayOneShot(clip);
        }

        private static readonly char[] Choseong =
            { 'ㄱ', 'ㄲ', 'ㄴ', 'ㄷ', 'ㄸ', 'ㄹ', 'ㅁ', 'ㅂ', 'ㅃ', 'ㅅ', 'ㅆ', 'ㅇ', 'ㅈ', 'ㅉ', 'ㅊ', 'ㅋ', 'ㅌ', 'ㅍ', 'ㅎ' };

        /// <summary>한글 음절이면 초성·중성·종성에 해당하는 타건 단계 수를 반환한다.</summary>
        public static IEnumerable<string> ComposeStages(char c)
        {
            if (c < 0xAC00 || c > 0xD7A3)
            {
                yield return c.ToString();
                yield break;
            }

            int index = c - 0xAC00;
            int cho = index / (21 * 28);
            int jung = index % (21 * 28) / 28;
            int jong = index % 28;
            yield return Choseong[cho].ToString();
            yield return ((char)(0xAC00 + (cho * 21 + jung) * 28)).ToString();
            if (jong != 0)
                yield return c.ToString();
        }

        private static AudioClip MakeClick()
        {
            const int rate = 22050;
            int n = rate / 30;
            var data = new float[n];
            var r = new System.Random(7);
            for (int i = 0; i < n; i++)
                data[i] = (float)(r.NextDouble() * 2 - 1) * Mathf.Exp(-i / (n * 0.12f)) * 0.8f;
            var clip = AudioClip.Create("TypewriterClick_TEMP", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip MakeReturn()
        {
            const int rate = 22050;
            int n = rate / 3;
            var data = new float[n];
            for (int i = 0; i < n; i++)
                data[i] = Mathf.Sin(2 * Mathf.PI * 1760f * i / rate) * Mathf.Exp(-i / (n * 0.25f)) * 0.5f;
            var clip = AudioClip.Create("TypewriterReturn_TEMP", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}