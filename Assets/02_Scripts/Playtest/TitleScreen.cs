using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 타이틀 화면(사용자 시안 2026-12-01): 배경 이미지(제목 포함) 위 왼쪽에 버튼 4개(새 게임·이어하기·설정·게임 종료).
    /// 고른 버튼만 밝은 「선택」 이미지에 붉은 화살표가 붙고, 나머지는 어두운 「선택X」 이미지.
    /// 마우스를 올리거나 설정된 메뉴 위/아래 키로 고르고, 클릭·설정된 확인 키로 실행한다. 버튼 위치는 시안(1672×941) 비율.
    /// </summary>
    public sealed class TitleScreen
    {
        public sealed class Item
        {
            public string Label;
            public Action Run;
            public bool Enabled = true;
        }

        private readonly FieldArt _art;
        private RectTransform _layer;
        private Item[] _items = Array.Empty<Item>();
        private RectTransform[] _rows = Array.Empty<RectTransform>();
        private int _selected;

        private static readonly Color InkSelected = new Color(0.15f, 0.11f, 0.09f);
        private static readonly Color TextIdle = new Color(0.72f, 0.70f, 0.66f);
        private static readonly Color TextDisabled = new Color(0.45f, 0.44f, 0.42f);

        /// <summary>고른 버튼이 바뀔 때·버튼을 실행할 때 낼 소리(PlaytestGame이 연결).</summary>
        public Action OnSelectSound, OnConfirmSound;

        public TitleScreen(FieldArt art) => _art = art ?? new FieldArt();

        public bool IsOpen => _layer != null && _layer.gameObject.activeInHierarchy;

        /// <summary>parent 위에 타이틀을 그린다.</summary>
        public void Show(RectTransform parent, Item[] items)
        {
            _items = items;
            _layer = Ui.Stretch(Ui.Rect(parent, "Title"));
            _layer.gameObject.AddComponent<Image>().color = Color.black;

            if (_art.TitleBackground != null)
            {
                var bg = Ui.Stretch(Ui.Rect(_layer, "Background")).gameObject.AddComponent<RawImage>();
                bg.texture = _art.TitleBackground;
                bg.raycastTarget = false;
                var fit = bg.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                fit.aspectRatio = (float)_art.TitleBackground.width / _art.TitleBackground.height;
            }

            _rows = new RectTransform[items.Length];
            _selected = Array.FindIndex(items, it => it.Enabled);
            if (_selected < 0) _selected = 0;
            Redraw();
        }

        public void Hide()
        {
            if (_layer != null) UnityEngine.Object.Destroy(_layer.gameObject);
            _layer = null;
        }

        /// <summary>설정 화면에서 변경한 메뉴 위·아래·확인 키를 사용한다.</summary>
        public void HandleKeys(Keyboard kb)
        {
            if (!IsOpen || kb == null || _items.Length == 0) return;
            if (GameKeyBindings.WasPressed(kb, GameKeyAction.MenuUp)) Move(-1);
            if (GameKeyBindings.WasPressed(kb, GameKeyAction.MenuDown)) Move(1);
            if (GameKeyBindings.WasPressed(kb, GameKeyAction.MenuConfirm)) Activate(_selected);
        }

        private void Move(int dir)
        {
            for (int step = 1; step <= _items.Length; step++)
            {
                int next = ((_selected + dir * step) % _items.Length + _items.Length) % _items.Length;
                if (_items[next].Enabled) { Select(next); return; }
            }
        }

        private void Select(int index)
        {
            if (index == _selected || !_items[index].Enabled) return;
            _selected = index;
            OnSelectSound?.Invoke();
            Redraw();
        }

        private void Activate(int index)
        {
            if (index < 0 || index >= _items.Length || !_items[index].Enabled) return;
            OnConfirmSound?.Invoke();
            _items[index].Run?.Invoke();
        }

        // 배치: 사용자가 보낸 버튼 시트(1376×768)의 줄 위치·간격을 그대로 줄여서, 타이틀 배치 시안(1672×941)의 버튼 자리에 맞춘다.
        // 시트의 각 줄 가운데(시트 px): 새 게임 (370.5,116.5) · 이어하기 (355.5,307.5) · 설정 (367.5,490) · 게임 종료 (367,676.5).
        // 시트 줄 간격 약 187px → 시안 줄 간격 약 72px이 되도록 축척 0.387(시안 px/시트 px). 시트 x 120(첫 종이 왼쪽) → 시안 x 188.
        private const float MockW = 1672f, MockH = 941f;
        private const float SheetToMock = 0.387f;
        private static readonly Vector2[] SheetCenters = { new Vector2(370.5f, 116.5f), new Vector2(355.5f, 307.5f), new Vector2(367.5f, 490f), new Vector2(367f, 676.5f) };
        private static readonly Vector2 SheetOrigin = new Vector2(120f, 116.5f), MockOrigin = new Vector2(188f, 548f);
        /// <summary>모든 버튼 글자가 시작하는 시트 x(첫 버튼 삼각형·셋째 버튼 리본 바로 오른쪽).</summary>
        private const float TextSheetX = 210f;
        /// <summary>그림 가운데에서 종이 부분 가운데까지의 세로 차이(시트 px, 위가 −).</summary>
        private static readonly float[] PaperOffsetY = { -11f, -7f, -5f, -18f };

        private void Redraw()
        {
            for (int i = 0; i < _rows.Length; i++)
            {
                if (_rows[i] != null) UnityEngine.Object.Destroy(_rows[i].gameObject);
                _rows[i] = Ui.Rect(_layer, "Item:" + _items[i].Label);
                BuildRow(_rows[i], i);
            }
            // 고른 줄을 맨 위에 그린다(찢긴 가장자리가 이웃 줄과 겹치므로).
            if (_selected >= 0 && _selected < _rows.Length) _rows[_selected].SetAsLastSibling();
        }

        private void BuildRow(RectTransform row, int i)
        {
            bool selected = i == _selected;
            var item = _items[i];
            var sheet = i < SheetCenters.Length ? SheetCenters[i] : SheetCenters[SheetCenters.Length - 1] + new Vector2(0, 187f * (i - SheetCenters.Length + 1));
            var mock = MockOrigin + (sheet - SheetOrigin) * SheetToMock;
            row.anchorMin = row.anchorMax = new Vector2(mock.x / MockW, 1 - mock.y / MockH);
            row.pivot = new Vector2(0.5f, 0.5f);

            // 그림은 원본 크기 × 같은 축척(캔버스 1080 기준으로 환산)이라 버튼끼리 크기 비율이 시트와 같다.
            var tex = Pick(selected ? _art.TitleButtons : _art.TitleButtonsOff, i);
            float scale = SheetToMock * 1080f / MockH;
            float width = tex != null ? tex.width * scale : 240;
            float height = tex != null ? tex.height * scale : 70;
            row.sizeDelta = new Vector2(width, height);

            var hit = row.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            if (tex != null)
            {
                var raw = Ui.Stretch(Ui.Rect(row, "Image")).gameObject.AddComponent<RawImage>();
                raw.texture = tex;
                raw.raycastTarget = false;
                if (!item.Enabled) raw.color = new Color(0.6f, 0.6f, 0.6f, 1f);
            }

            // 글자는 버튼마다 위치·크기가 달라도 화면에서 같은 세로줄(시트 x TextSheetX)에서 시작하고,
            // 세로로는 그림 전체가 아니라 종이 부분 가운데에 놓는다(찢긴 아래 가장자리 두께가 버튼마다 다름).
            var labelRect = Label(row, item.Label, 26, selected ? InkSelected : item.Enabled ? TextIdle : TextDisabled);
            float leftInRow = (TextSheetX - sheet.x) * scale + width / 2f;
            float paperDy = (i < PaperOffsetY.Length ? PaperOffsetY[i] : 0f) * scale;
            labelRect.anchorMin = new Vector2(0, 0.5f);
            labelRect.anchorMax = new Vector2(1, 0.5f);
            labelRect.offsetMin = new Vector2(leftInRow, -20 - paperDy);
            labelRect.offsetMax = new Vector2(-10, 20 - paperDy);

            if (selected && _art.TitleArrow != null)
            {
                var arrow = Ui.Rect(row, "Arrow");
                arrow.anchorMin = arrow.anchorMax = new Vector2(0, 0.5f);
                arrow.pivot = new Vector2(1, 0.5f);
                // 시트에서 화살표는 첫 버튼 왼쪽에 거의 붙어 있다(같은 축척).
                arrow.sizeDelta = new Vector2(_art.TitleArrow.width, _art.TitleArrow.height) * scale;
                arrow.anchoredPosition = new Vector2(row.sizeDelta.x * 0.02f, 0);
                var ar = arrow.gameObject.AddComponent<RawImage>();
                ar.texture = _art.TitleArrow;
                ar.raycastTarget = false;
            }

            var button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = hit;
            button.transition = Selectable.Transition.None;
            button.interactable = item.Enabled;
            int index = i;
            button.onClick.AddListener(() => Activate(index));
            var trigger = row.gameObject.AddComponent<EventTrigger>();
            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            enter.callback.AddListener(_ => Select(index));
            trigger.triggers.Add(enter);
        }

        private static Texture2D Pick(Texture2D[] list, int i) => list != null && i < list.Length ? list[i] : null;

        /// <summary>버튼 글자(한 줄, 왼쪽 정렬).</summary>
        private static RectTransform Label(RectTransform parent, string text, int size, Color color)
        {
            var t = Ui.Label(parent, text, size, color, TextAnchor.MiddleLeft);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            return t.rectTransform;
        }
    }
}
