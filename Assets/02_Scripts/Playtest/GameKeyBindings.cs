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
        Fire,
        Reload,
        ToggleContractReport,
        Back,
        SaveGame,
        LoadGame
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
            GameKeyAction.Fire,
            GameKeyAction.Reload,
            GameKeyAction.ToggleContractReport,
            GameKeyAction.Back,
            GameKeyAction.SaveGame,
            GameKeyAction.LoadGame
        };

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
                default: return key.ToString();
            }
        }

        public static bool WasPressed(Keyboard keyboard, GameKeyAction action)
        {
            var control = FindControl(keyboard, GetKey(action));
            return control != null && control.wasPressedThisFrame;
        }

        public static bool IsPressed(Keyboard keyboard, GameKeyAction action)
        {
            var control = FindControl(keyboard, GetKey(action));
            return control != null && control.isPressed;
        }

        public static bool TrySetKey(GameKeyAction action, Key key, out string reason)
        {
            if (key == Key.None)
            {
                reason = "이 키는 사용할 수 없습니다.";
                return false;
            }

            // Alt·Shift는 현장 커서/사건보드 보조 조작에 사용한다. F1/F8/F10은 개발 전용 키다.
            if (key == Key.LeftAlt || key == Key.RightAlt
                || key == Key.LeftShift || key == Key.RightShift
                || key == Key.LeftCtrl || key == Key.RightCtrl
                || key == Key.LeftMeta || key == Key.RightMeta)
            {
                reason = "Alt·Shift·Ctrl 같은 보조키는 단독 조작키로 지정할 수 없습니다.";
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
                if (GetKey(other) == key)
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
                case GameKeyAction.Fire: return Key.F;
                case GameKeyAction.Reload: return Key.R;
                case GameKeyAction.ToggleContractReport: return Key.Tab;
                case GameKeyAction.Back: return Key.Escape;
                case GameKeyAction.SaveGame: return Key.F5;
                case GameKeyAction.LoadGame: return Key.F9;
                default: return Key.None;
            }
        }
    }
}