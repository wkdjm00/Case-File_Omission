using System.Collections.Generic;
using System;
using System.Collections;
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
        /// <summary>대상 TMP 텍스트에 지정된 색상을 유지한다. 보고서 본문 기본값은 기존 인쇄 잉크색이다.</summary>
        public bool PreserveTargetColor;
        public string FullText = "";
        public int StartLength;
        public float StageDelay = 0.03f;
        public float ReturnDelay = 0.18f;
        public Action<int> OnProgress;
        public Action OnFinished;
        [Tooltip("최종 보고서 타자기 줄바꿈 복귀음")]
        public AudioClip LineBreakSound;
        [Tooltip("줄바꿈 소리 후보(여러 개면 무작위로 하나). 비어 있으면 LineBreakSound")]
        public AudioClip[] LineBreakSounds;
        [Tooltip("문단을 크게 바꿀 때(빈 줄) 소리")]
        public AudioClip ParagraphBreakSound;
        [Tooltip("참이면 줄을 내릴 때 소리를 내지 않는다(문단바꿈 소리는 그대로)")]
        public bool MuteLineBreaks;
        [Tooltip("지정하면 글자마다 내는 합성 타건음 대신, 타이핑하는 동안 이 소리를 반복 재생한다")]
        public AudioClip TypingLoopSound;

        public bool IsTyping { get; private set; }
        private AudioSource _loopAudio;

        private bool _skip;
        private RectTransform _caret;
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
            _audio.volume = 0.65f * SettingsScreen.EffectsVolume;
            _click ??= MakeClick();
            _return ??= MakeReturn();

            // 문자열과 글꼴 색상은 한 번만 지정한다. 이후에는 표시 문자 수만 늘린다.
            FullText = FullText ?? "";
            Target.richText = false;
            if (!PreserveTargetColor)
                Target.color = new Color(0.055f, 0.032f, 0.018f, 1f);
            Target.text = FullText;
            Target.maxVisibleCharacters = Mathf.Clamp(StartLength, 0, (FullText ?? "").Length);
            CreateCaret();
            Target.ForceMeshUpdate();
            UpdateCaret(Target.maxVisibleCharacters);
            StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            IsTyping = true;
            int visible = Mathf.Clamp(StartLength, 0, (FullText ?? "").Length);
            if (TypingLoopSound != null && visible < FullText.Length)
            {
                _loopAudio = gameObject.AddComponent<AudioSource>();
                _loopAudio.playOnAwake = false;
                _loopAudio.loop = true;
                _loopAudio.volume = 0.8f * SettingsScreen.EffectsVolume;
                _loopAudio.clip = TypingLoopSound;
                _loopAudio.Play();
            }
            Target.maxVisibleCharacters = visible;
            OnProgress?.Invoke(visible);
            UpdateCaret(visible);

            for (int i = visible; i < FullText.Length; i++)
            {
                char c = FullText[i];
                if (c == '\n')
                {
                    // 줄바꿈도 본문 문자열을 다시 만들지 않고 다음 글자 수만 표시한다.
                    visible = i + 1;
                    Target.maxVisibleCharacters = visible;
                    Target.ForceMeshUpdate();
                    UpdateCaret(visible);
                    // 빈 줄(줄바꿈 두 번)은 문단 바꿈: 첫 줄바꿈에서 문단바꿈 소리를 한 번만 내고 두 번째는 조용히 넘긴다.
                    bool paragraphStart = i + 1 < FullText.Length && FullText[i + 1] == '\n';
                    bool paragraphSecond = i > 0 && FullText[i - 1] == '\n';
                    if (paragraphStart && ParagraphBreakSound != null) Play(ParagraphBreakSound);
                    else if (!MuteLineBreaks && !(paragraphSecond && ParagraphBreakSound != null)) Play(PickLineBreakSound());
                    OnProgress?.Invoke(visible);
                    if (!_skip) yield return Wait(ReturnDelay);
                    continue;
                }

                // 한글은 초성·중성·종성의 타건음을 들려주고 완성된 음절을 한 번에 드러낸다.
                // 조합 중간 문자열로 본문 전체를 교체하지 않아 글자 깜박임을 막는다.
                foreach (var _ in ComposeStages(c))
                {
                    if (_loopAudio == null) Play(_click);
                    if (!_skip) yield return Wait(StageDelay);
                }

                visible = i + 1;
                Target.maxVisibleCharacters = visible;
                Target.ForceMeshUpdate();
                UpdateCaret(visible);
                OnProgress?.Invoke(visible);
            }

            Target.maxVisibleCharacters = (FullText ?? "").Length;
            if (_caret != null) _caret.gameObject.SetActive(false);
            StopLoopAudio();
            IsTyping = false;
            OnFinished?.Invoke();
        }

        private void StopLoopAudio()
        {
            if (_loopAudio == null) return;
            _loopAudio.Stop();
            Destroy(_loopAudio);
            _loopAudio = null;
        }

        // 이 컴포넌트만 지워지고 오브젝트가 남아도 반복 타이핑 소리가 계속 울리지 않게 한다.
        private void OnDisable() => StopLoopAudio();

        private void CreateCaret()
        {
            if (Target == null || _caret != null) return;
            var go = new GameObject("TypewriterPrintedCaret", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            go.transform.SetParent(Target.transform, false);
            _caret = (RectTransform)go.transform;
            _caret.anchorMin = _caret.anchorMax = new Vector2(0.5f, 0.5f);
            _caret.pivot = new Vector2(0.5f, 0.5f);
            _caret.sizeDelta = new Vector2(2.5f, Mathf.Max(18f, Target.fontSize));
            var image = go.GetComponent<UnityEngine.UI.Image>();
            image.color = new Color(0.055f, 0.032f, 0.018f, 1f);
            image.raycastTarget = false;
        }

        private void UpdateCaret(int visibleCharacters)
        {
            if (_caret == null || Target == null) return;
            var info = Target.textInfo;
            if (info == null || info.characterCount == 0)
            {
                _caret.anchoredPosition = new Vector2(
                    Target.rectTransform.rect.xMin + Target.margin.x,
                    Target.rectTransform.rect.yMax - Target.margin.y - Target.fontSize * 0.65f);
                return;
            }

            int index = Mathf.Clamp(visibleCharacters - 1, 0, info.characterCount - 1);
            while (index >= 0 && !info.characterInfo[index].isVisible)
                index--;
            if (index < 0)
            {
                _caret.anchoredPosition = new Vector2(
                    Target.rectTransform.rect.xMin + Target.margin.x,
                    Target.rectTransform.rect.yMax - Target.margin.y - Target.fontSize * 0.65f);
                return;
            }

            var character = info.characterInfo[index];
            float height = Mathf.Max(18f, character.ascender - character.descender);
            _caret.localPosition = character.topRight + new Vector3(1.5f, -height * 0.5f, 0f);
            _caret.sizeDelta = new Vector2(2.5f, height * 0.78f);
        }

        private AudioClip PickLineBreakSound()
        {
            if (LineBreakSounds != null)
            {
                var candidates = System.Array.FindAll(LineBreakSounds, c => c != null);
                if (candidates.Length > 0) return candidates[UnityEngine.Random.Range(0, candidates.Length)];
            }
            return LineBreakSound != null ? LineBreakSound : _return;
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