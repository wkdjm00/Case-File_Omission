using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 회의 손패 카드 끌기(회의 카드게임 기획 §2 카드 조작): 위(가운데)로 끌면 제시, 옆으로 밀면 뒤집기(왜곡),
    /// 아래(플레이어 쪽)로 끌면 끌어오기(은폐). 기준 거리에 못 미치면 제자리로 돌아간다. 판정은 콜백을 받은 쪽이 한다.
    /// </summary>
    public sealed class CardDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private const float PresentDistance = 150f, ConcealDistance = 90f, FlipDistance = 110f;

        public bool Enabled = true;
        public Action OnPresent, OnConceal, OnFlip, OnCancel;

        private RectTransform _rt;
        private Vector2 _start;
        private Quaternion _startRotation;
        private float _scale = 1f;
        private bool _dragging;

        private void Awake() => _rt = (RectTransform)transform;

        public void OnBeginDrag(PointerEventData e)
        {
            if (!Enabled) return;
            _dragging = true;
            _start = _rt.anchoredPosition;
            _startRotation = _rt.localRotation;
            var canvas = GetComponentInParent<Canvas>();
            _scale = canvas != null ? canvas.scaleFactor : 1f;
            _rt.SetAsLastSibling();
        }

        public void OnDrag(PointerEventData e)
        {
            if (!_dragging) return;
            _rt.anchoredPosition += e.delta / Mathf.Max(0.01f, _scale);
            var d = _rt.anchoredPosition - _start;
            // 옆으로 미는 만큼 카드가 기울어 뒤집힐 것처럼 보인다.
            _rt.localRotation = _startRotation * Quaternion.Euler(0, Mathf.Clamp(d.x / FlipDistance, -1f, 1f) * 50f, 0);
        }

        public void OnEndDrag(PointerEventData e)
        {
            if (!_dragging) return;
            _dragging = false;
            var d = _rt.anchoredPosition - _start;
            _rt.anchoredPosition = _start;
            _rt.localRotation = _startRotation;
            if (d.y > PresentDistance) OnPresent?.Invoke();
            else if (d.y < -ConcealDistance) OnConceal?.Invoke();
            else if (Mathf.Abs(d.x) > FlipDistance) OnFlip?.Invoke();
            else OnCancel?.Invoke();
        }
    }
}
