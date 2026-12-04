using System;
using System.Collections;
using System.Collections.Generic;
using CaseFileOmission.Props;
using CaseFileOmission.UI;
using UnityEngine;

namespace CaseFileOmission.Playtest
{
    /// <summary>통화 한 단계: 상대 대사, 플레이어 대사, 또는 선택지(고르면 콜백).</summary>
    public sealed class CallStep
    {
        public string Caller;
        public string Text;
        public bool IsPlayer;
        public string[] Choices;
        public Action<int> OnChosen;

        public static CallStep Say(string caller, string text) => new CallStep { Caller = caller, Text = text };
        public static CallStep Me(string text) => new CallStep { IsPlayer = true, Text = text };
        public static CallStep Choose(string prompt, string[] choices, Action<int> onChosen) =>
            new CallStep { Text = prompt, Choices = choices, OnChosen = onChosen };
    }

    /// <summary>
    /// 09 전화기 흐름: 전화기 클릭 → 줌인 → 수화기 들기 → 상대 말풍선·하단 플레이어 대사/선택지 → 클릭 진행(자동 진행 없음)
    /// → 통화 종료 → 수화기 내림 → 줌아웃. 화면은 보유한 PhoneCallUI·TelephoneHandsetAnimator를 그대로 쓰고,
    /// 대사 내용만 게임 상태에서 받는다(선택지를 고르면 단계 목록에 다음 단계를 덧붙일 수 있다).
    /// </summary>
    public sealed class PhoneController : MonoBehaviour
    {
        private TelephoneHandsetAnimator _handset;
        private PhoneCallUI _ui;
        private Camera _camera;
        private PlaytestGame _game;
        private readonly List<CallStep> _steps = new List<CallStep>();
        private int _index;
        private Action _onFinished;
        private Vector3 _homePos;
        private Quaternion _homeRot;

        public bool InCall { get; private set; }

        // 상대방 음성 효과의 크기를 화면 음파 세기에 맞춘다.
        private void Update()
        {
            if (InCall && _ui != null) _game?.SetPhoneCallerVoiceLevel(_ui.CallerVoiceLevel);
        }

        public void Bind(GameObject telephone, Camera camera, PlaytestGame game)
        {
            _camera = camera;
            _game = game;
            _handset = telephone.GetComponentInChildren<TelephoneHandsetAnimator>();
            _ui = telephone.GetComponentInChildren<PhoneCallUI>();

            // 프리팹에 들어 있는 테스트용 진행기·클릭 처리는 끈다(게임 흐름이 대신 맡는다).
            foreach (var demo in telephone.GetComponentsInChildren<PhoneCallDemo>()) demo.enabled = false;
            foreach (var interaction in telephone.GetComponentsInChildren<TelephoneInteraction>()) interaction.enabled = false;
            if (_handset != null)
            {
                // 수화기 테스트용 E 입력으로 통화 선택을 건너뛰거나 통화가 닫히지 않게 한다.
                _handset.SetTestKeyEnabled(false);
                _handset.PickedUp += OnPickedUp;
                _handset.HungUp += OnHungUp;
            }
        }

        private void OnDestroy()
        {
            if (_handset != null)
            {
                _handset.PickedUp -= OnPickedUp;
                _handset.HungUp -= OnHungUp;
            }
        }

        /// <summary>단계 목록 뒤에 단계를 더한다(선택지 콜백 안에서 다음 대사를 이어 붙일 때).</summary>
        public void Append(params CallStep[] steps) => _steps.AddRange(steps);

        public void StartCall(
            IEnumerable<CallStep> steps,
            Action onFinished,
            float autoAdvanceSeconds = 0f,
            int autoChoiceIndex = -1)
        {
            if (InCall) return;
            InCall = true;
            _game?.StartPhoneLineAmbience();
            _steps.Clear();
            _steps.AddRange(steps);
            _index = -1;
            _onFinished = onFinished;
            _ui?.ConfigureAutoAdvance(autoAdvanceSeconds, autoChoiceIndex);
            StartCoroutine(BeginRoutine());
        }

        /// <summary>F8 트레일러를 중단할 때 전화 UI·수화기·카메라를 정리한다.</summary>
        public void CancelCall()
        {
            if (!InCall) return;
            StopAllCoroutines();
            _game?.StopPhoneCallerVoice();
            _game?.StopPhoneLineAmbience();
            InCall = false;
            _steps.Clear();
            _onFinished = null;
            _ui?.HideAll();
            _ui?.ConfigureAutoAdvance(0f, -1);
            if (isActiveAndEnabled)
                StartCoroutine(CancelReturnRoutine());
        }

        private IEnumerator CancelReturnRoutine()
        {
            while (_handset != null && _handset.IsBusy)
                yield return null;

            if (_handset != null && _handset.IsLifted)
            {
                _game?.PlaySound(_game.HandsetHangUpSound);
                _handset.HangUp();
                while (_handset.IsBusy) yield return null;
            }

            if (_hasHomePose && _camera != null)
                yield return MoveCamera(_homePos, _homeRot, _homeFov);
            _hasHomePose = false;
        }

        private Vector3? _focusPos;
        private Quaternion _focusRot;
        private float _focusFov, _homeFov;
        private Vector3? _returnPos;
        private Quaternion _returnRot;
        private float _returnFov;
        private bool _hasHomePose;

        /// <summary>통화할 때 카메라가 갈 구도(메인화면 Blender 확인용 카메라 Check_Telephone). 지정하지 않으면 전화기 크기로 계산한다.</summary>
        public void SetFocus(Vector3 position, Quaternion rotation, float fov)
        {
            _focusPos = position;
            _focusRot = rotation;
            _focusFov = fov;
        }

        /// <summary>통화가 끝난 뒤 복귀할 카메라 위치. 최종 보고서에서 바로 통화할 때 책상 전체 구도로 돌아간다.</summary>
        public void SetReturnPose(Vector3 position, Quaternion rotation, float fov)
        {
            _returnPos = position;
            _returnRot = rotation;
            _returnFov = fov;
        }

        private IEnumerator BeginRoutine()
        {
            // 현재 위치(타자기)는 통화 줌인의 출발점으로 유지하고, 종료 후 돌아갈 곳만 별도로 지정한다.
            _homePos = _camera.transform.position;
            _homeRot = _camera.transform.rotation;
            _homeFov = _camera.fieldOfView;
            _hasHomePose = true;
            if (_returnPos.HasValue)
            {
                _homePos = _returnPos.Value;
                _homeRot = _returnRot;
                _homeFov = _returnFov;
                _returnPos = null;
            }
            if (_focusPos.HasValue)
            {
                yield return MoveCamera(_focusPos.Value, _focusRot, _focusFov);
            }
            else
            {
                var bounds = PhoneBounds();
                var center = bounds.center + Vector3.up * bounds.size.y * 0.35f;
                var dir = (_homePos - center).normalized;
                var targetPos = center + dir * Mathf.Max(0.6f, bounds.size.magnitude * 0.75f);
                yield return MoveCamera(targetPos, Quaternion.LookRotation(center - targetPos, Vector3.up), _homeFov);
            }

            _game?.PlaySound(_game.HandsetPickUpSound);
            if (_handset != null) _handset.PickUp();
            else OnPickedUp();
        }

        private void OnPickedUp()
        {
            if (InCall && _index < 0) Next();
        }

        private void Next()
        {
            // 통화 UI가 선택지를 표시 중이면 선택 버튼 외에는 다음 단계로 넘길 수 없다.
            if (_ui != null && _ui.IsWaitingForChoice) return;
            _index++;
            if (_index >= _steps.Count)
            {
                _ui.HideAll();
                _game?.StopPhoneCallerVoice();
                _game?.PlaySound(_game.HandsetHangUpSound);
                if (_handset != null) _handset.HangUp();
                else OnHungUp();
                return;
            }

            var step = _steps[_index];
            if (step.Choices != null)
            {
                _game?.StopPhoneCallerVoice();
                _ui.ShowChoices(step.Choices, chosen =>
                {
                    _game?.PlaySound(_game.PhoneChoiceSelectSound);
                    step.OnChosen?.Invoke(chosen);
                    _ui.ShowPlayerLine(step.Choices[chosen], Next);
                }, step.Text);
            }
            else if (step.IsPlayer)
            {
                _game?.StopPhoneCallerVoice();
                _ui.ShowPlayerLine(step.Text, Next);
            }
            else
            {
                _game?.PlayPhoneCallerVoice();
                _ui.ShowCallerLine(step.Text, Next, step.Caller);
            }
        }

        private void OnHungUp()
        {
            if (InCall) StartCoroutine(EndRoutine());
        }

        private IEnumerator EndRoutine()
        {
            yield return MoveCamera(_homePos, _homeRot, _homeFov);
            InCall = false;
            _game?.StopPhoneCallerVoice();
            _game?.StopPhoneLineAmbience();
            _hasHomePose = false;
            _ui?.ConfigureAutoAdvance(0f, -1);
            var done = _onFinished;
            _onFinished = null;
            done?.Invoke();
        }

        private IEnumerator MoveCamera(Vector3 pos, Quaternion rot, float fov)
        {
            Vector3 fromPos = _camera.transform.position;
            Quaternion fromRot = _camera.transform.rotation;
            float fromFov = _camera.fieldOfView;
            const float duration = 0.7f;
            for (float t = 0; t < duration; t += Time.deltaTime)
            {
                float k = Mathf.SmoothStep(0, 1, t / duration);
                _camera.transform.SetPositionAndRotation(Vector3.Lerp(fromPos, pos, k), Quaternion.Slerp(fromRot, rot, k));
                _camera.fieldOfView = Mathf.Lerp(fromFov, fov, k);
                yield return null;
            }
            _camera.transform.SetPositionAndRotation(pos, rot);
            _camera.fieldOfView = fov;
        }

        private Bounds PhoneBounds()
        {
            var root = _handset != null ? _handset.gameObject : gameObject;
            var rs = root.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(root.transform.position, Vector3.one * 0.3f);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }
    }
}
