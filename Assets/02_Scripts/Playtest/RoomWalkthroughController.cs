using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 방 프리팹 확인용 1인칭 이동(게임 규칙과 무관). WASD 이동, Shift 달리기, 마우스 시점,
    /// Esc 커서 풀기 / 왼쪽 클릭 다시 잠그기. CharacterController로 벽·가구 충돌체에 막힌다.
    /// </summary>
    public sealed class RoomWalkthroughController : MonoBehaviour
    {
        [SerializeField] private Camera viewCamera;
        [SerializeField] private float walkSpeed = 2.2f;
        [SerializeField] private float runSpeed = 4f;
        [SerializeField] private float lookSensitivity = 0.12f;
        [SerializeField] private float gravity = -9.8f;

        private CharacterController controller;
        private float pitch;
        private float verticalVelocity;

        private void Awake()
        {
            // 이 확인용 이동 스크립트는 CharacterController를 자동 추가하지 않는다.
            // 사용자가 프리팹에 직접 배치해 둔 컨트롤러가 없으면 비활성화한다.
            controller = GetComponent<CharacterController>();
            if (controller == null)
            {
                Debug.LogWarning("[RoomWalkthroughController] 직접 배치한 CharacterController가 없어 이동 스크립트를 비활성화합니다.", this);
                enabled = false;
                return;
            }

            if (viewCamera == null) viewCamera = GetComponentInChildren<Camera>();
            LockCursor(true);
        }

        private void Update()
        {
            if (EscapePressed()) LockCursor(false);
            else if (ClickPressed()) LockCursor(true);

            if (Cursor.lockState == CursorLockMode.Locked)
            {
                var look = LookDelta() * lookSensitivity;
                transform.Rotate(0f, look.x, 0f);
                pitch = Mathf.Clamp(pitch - look.y, -80f, 80f);
                if (viewCamera != null) viewCamera.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            }

            var input = MoveInput();
            var speed = RunHeld() ? runSpeed : walkSpeed;
            var move = (transform.right * input.x + transform.forward * input.y) * speed;

            verticalVelocity = controller.isGrounded ? -1f : verticalVelocity + gravity * Time.deltaTime;
            move.y = verticalVelocity;
            controller.Move(move * Time.deltaTime);
        }

        private static void LockCursor(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        private static Vector2 MoveInput()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return Vector2.zero;
            var v = new Vector2(
                (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f),
                (kb.wKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed ? 1f : 0f));
            return Vector2.ClampMagnitude(v, 1f);
#else
            return Vector2.ClampMagnitude(new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical")), 1f);
#endif
        }

        private static Vector2 LookDelta()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null ? Mouse.current.delta.ReadValue() : Vector2.zero;
#else
            return new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y")) * 10f;
#endif
        }

        private static bool RunHeld()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.leftShiftKey.isPressed;
#else
            return Input.GetKey(KeyCode.LeftShift);
#endif
        }

        private static bool EscapePressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Escape);
#endif
        }

        private static bool ClickPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
#else
            return Input.GetMouseButtonDown(0);
#endif
        }
    }
}
