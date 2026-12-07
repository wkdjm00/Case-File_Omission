using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace CaseFileOmission.Playtest
{
    /// <summary>게임에서 사용하는 기본 키와 플레이어가 변경한 키를 한 곳에서 관리한다.</summary>
    public enum GameKeyAction
    {
        MenuUp,
        MenuDown,
        MenuConfirm,
        MoveForward,
        MoveBackward,
        MoveLeft,
        MoveRight,
        Interact,
        ToggleContractReport,
        Back,
        SaveGame,
        LoadGame,
        /// <summary>결과지·기록지 닫기 보조 키(확인·뒤로 키와 함께 동작).</summary>
        DismissResult,
        /// <summary>현장: 이 키를 누른 채 조사 키를 누르면 살해 시도.</summary>
        AssassinateModifier,
        /// <summary>현장: 누르는 동안 마우스 커서를 보이게 한다.</summary>
        ShowCursor,
        /// <summary>사건보드: 누른 채 압정 두 개를 클릭하면 붉은 실 연결.</summary>
        BoardConnectModifier,
        /// <summary>사건보드: 누른 채 실을 클릭하면 연결 해제.</summary>
        BoardUnlinkModifier
    }

    public static class GameKeyBindings
    {
        private const string PreferencePrefix = "controls.key.";
        private static readonly GameKeyAction[] Actions =
        {
            GameKeyAction.MenuUp,
            GameKeyAction.MenuDown,
            GameKeyAction.MenuConfirm,
            GameKeyAction.MoveForward,
            GameKeyAction.MoveBackward,
            GameKeyAction.MoveLeft,
            GameKeyAction.MoveRight,
            GameKeyAction.Interact,
            GameKeyAction.ToggleContractReport,
            GameKeyAction.Back,
            GameKeyAction.SaveGame,
            GameKeyAction.LoadGame,
            GameKeyAction.DismissResult,
            GameKeyAction.AssassinateModifier,
            GameKeyAction.ShowCursor,
            GameKeyAction.BoardConnectModifier,
            GameKeyAction.BoardUnlinkModifier
        };

        /// <summary>
        /// 누른 채로 다른 조작과 함께 쓰는 보조 키 기능. 보조키(Shift·Alt·Ctrl)도 지정할 수 있고,
        /// 같은 화면에서 쓰는 보조 키끼리만 겹치지 않으면 된다(현장의 Shift와 사건보드의 Shift는 함께 써도 된다).
        /// </summary>
        public static bool IsHoldAction(GameKeyAction action) =>
            action == GameKeyAction.AssassinateModifier || action == GameKeyAction.ShowCursor
            || action == GameKeyAction.BoardConnectModifier || action == GameKeyAction.BoardUnlinkModifier;

        private static int HoldGroup(GameKeyAction action) =>
            action == GameKeyAction.BoardConnectModifier || action == GameKeyAction.BoardUnlinkModifier ? 1 : 0;

        private static bool IsModifierKey(Key key) =>
            key == Key.LeftAlt || key == Key.RightAlt || key == Key.LeftShift || key == Key.RightShift
            || key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftMeta || key == Key.RightMeta;

        /// <summary>왼쪽·오른쪽이 있는 보조키는 양쪽 모두 같은 키로 본다.</summary>
        private static Key PairedKey(Key key)
        {
            switch (key)
            {
                case Key.LeftShift: return Key.RightShift;
                case Key.RightShift: return Key.LeftShift;
                case Key.LeftAlt: return Key.RightAlt;
                case Key.RightAlt: return Key.LeftAlt;
                case Key.LeftCtrl: return Key.RightCtrl;
                case Key.RightCtrl: return Key.LeftCtrl;
                default: return Key.None;
            }
        }

        private static bool SameKey(Key a, Key b) => a == b || (a != Key.None && PairedKey(a) == b);

        public static GameKeyAction[] AllActions => (GameKeyAction[])Actions.Clone();

        public static Key GetKey(GameKeyAction action)
        {
            string preference = PreferencePrefix + action;
            if (PlayerPrefs.HasKey(preference))
            {
                int value = PlayerPrefs.GetInt(preference, (int)DefaultKey(action));
                if (Enum.IsDefined(typeof(Key), value))
                {
                    var saved = (Key)value;
                    if (saved != Key.None) return saved;
                }
            }
            return DefaultKey(action);
        }

        public static string GetDisplayName(GameKeyAction action) => DisplayName(GetKey(action));

        public static string DisplayName(Key key)
        {
            switch (key)
            {
                case Key.UpArrow: return "↑";
                case Key.DownArrow: return "↓";
                case Key.LeftArrow: return "←";
                case Key.RightArrow: return "→";
                case Key.Escape: return "Esc";
                case Key.Space: return "Space";
                case Key.NumpadEnter: return "Num Enter";
                case Key.LeftShift: case Key.RightShift: return "Shift";
                case Key.LeftAlt: case Key.RightAlt: return "Alt";
                case Key.LeftCtrl: case Key.RightCtrl: return "Ctrl";
                default: return key.ToString();
            }
        }

        public static bool WasPressed(Keyboard keyboard, GameKeyAction action)
        {
            var key = GetKey(action);
            var control = FindControl(keyboard, key);
            var paired = FindControl(keyboard, PairedKey(key));
            return (control != null && control.wasPressedThisFrame) || (paired != null && paired.wasPressedThisFrame);
        }

        public static bool IsPressed(Keyboard keyboard, GameKeyAction action)
        {
            var key = GetKey(action);
            var control = FindControl(keyboard, key);
            var paired = FindControl(keyboard, PairedKey(key));
            return (control != null && control.isPressed) || (paired != null && paired.isPressed);
        }

        public static bool TrySetKey(GameKeyAction action, Key key, out string reason)
        {
            if (key == Key.None)
            {
                reason = "이 키는 사용할 수 없습니다.";
                return false;
            }

            // 보조키(Alt·Shift·Ctrl)는 '누른 채' 쓰는 기능에만 지정한다. F1/F8/F10은 개발 전용 키다.
            bool hold = IsHoldAction(action);
            if (IsModifierKey(key) && !hold)
            {
                reason = "Alt·Shift·Ctrl 같은 보조키는 '누른 채' 쓰는 기능에만 지정할 수 있습니다.";
                return false;
            }

            if (key == Key.F1 || key == Key.F8 || key == Key.F10)
            {
                reason = "F1·F8·F10은 개발 테스트용 키라 지정할 수 없습니다.";
                return false;
            }

            foreach (var other in Actions)
            {
                if (other == action) continue;
                bool otherHold = IsHoldAction(other);
                // 누른 채 쓰는 보조 키는 같은 화면(현장/사건보드)의 다른 보조 키와만 겹치면 안 된다.
                if (hold && otherHold && HoldGroup(action) != HoldGroup(other)) continue;
                if (hold != otherHold && (IsModifierKey(key) || IsModifierKey(GetKey(other)))) continue;
                if (SameKey(GetKey(other), key))
                {
                    reason = "이미 다른 기능에 지정된 키입니다.";
                    return false;
                }
            }

            PlayerPrefs.SetInt(PreferencePrefix + action, (int)key);
            PlayerPrefs.Save();
            reason = null;
            return true;
        }

        public static void ResetToDefaults()
        {
            foreach (var action in Actions)
                PlayerPrefs.DeleteKey(PreferencePrefix + action);
            PlayerPrefs.Save();
        }

        private static KeyControl FindControl(Keyboard keyboard, Key key)
        {
            if (keyboard == null) return null;
            var controls = keyboard.allKeys;
            for (int i = 0; i < controls.Count; i++)
            {
                if (controls[i].keyCode == key)
                    return controls[i];
            }
            return null;
        }

        private static Key DefaultKey(GameKeyAction action)
        {
            switch (action)
            {
                case GameKeyAction.MenuUp: return Key.UpArrow;
                case GameKeyAction.MenuDown: return Key.DownArrow;
                case GameKeyAction.MenuConfirm: return Key.Enter;
                case GameKeyAction.MoveForward: return Key.W;
                case GameKeyAction.MoveBackward: return Key.S;
                case GameKeyAction.MoveLeft: return Key.A;
                case GameKeyAction.MoveRight: return Key.D;
                case GameKeyAction.Interact: return Key.E;
                case GameKeyAction.ToggleContractReport: return Key.Tab;
                case GameKeyAction.Back: return Key.Escape;
                case GameKeyAction.SaveGame: return Key.F5;
                case GameKeyAction.LoadGame: return Key.F9;
                case GameKeyAction.DismissResult: return Key.Space;
                case GameKeyAction.AssassinateModifier: return Key.LeftShift;
                case GameKeyAction.ShowCursor: return Key.LeftAlt;
                case GameKeyAction.BoardConnectModifier: return Key.LeftShift;
                case GameKeyAction.BoardUnlinkModifier: return Key.LeftAlt;
                default: return Key.None;
            }
        }
    }
}