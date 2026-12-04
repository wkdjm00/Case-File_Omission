using System.Collections.Generic;
using System.Linq;
using CaseFileOmission.ContractContent;
using CaseFileOmission.Game;
using CaseFileOmission.MainCase;
using CaseFileOmission.NPC;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 컴퓨터 UI(09): 메인 화면(상단 검색창 + 사건 목록) → 사건 선택 시 보고서 폴더 창·인물 정보 창 → 자료 내용 창(최대 2개 비교, 창마다 상단 검색).
    /// 인물 이름은 ID를 찾기 전 ????????. 인물 정보를 올바르게 특정하면 ID를 얻고, ID를 검색해도 해금된다.
    /// 문서 본문·사건명은 TEST_TEMP(정식 사건명·보고서명은 미정).
    /// </summary>
    public sealed class ComputerScreen
    {
        private sealed class Doc
        {
            public string Id, Title, Body;
        }

        private sealed class CaseEntry
        {
            public string Name;
            public List<Doc> Docs = new List<Doc>();
            public List<string> PersonIds = new List<string>();
        }

        private readonly PlaytestGame _g;
        private readonly HashSet<string> _unlockedPersonCodes = new HashSet<string>();
        private readonly Dictionary<string, (string occupation, string cause, string tool)> _personGuesses =
            new Dictionary<string, (string, string, string)>();
        private readonly List<string> _openDocIds = new List<string>();
        private readonly List<(TMP_InputField field, System.Action<string> submit)> _searchInputs =
            new List<(TMP_InputField, System.Action<string>)>();
        private bool _submittingSearch;
        private int _selectedCase = -1;
        private string _selectedPerson;
        private string _message = "";

        // 04의 고정 선택지 ID/표시명을 사용해 실제 사건 데이터와 같은 값으로 비교한다.
        private const string NoDeathProfile = "생존 / 사망 원인 없음";
        private static readonly string[] CauseOptions = CaseCatalog.Methods
            .Where(m => new[] { "METHOD-01", "METHOD-02", "METHOD-03", "METHOD-05", "METHOD-06", "METHOD-07" }.Contains(m.Id))
            .Select(m => m.Name)
            .Concat(new[] { NoDeathProfile })
            .ToArray();
        private static readonly string[] ToolOptions = CaseCatalog.Tools.Select(t => t.Name).ToArray();
        private static readonly string[] OccupationOptions = CaseCatalog.Occupations.ToArray();

        public ComputerScreen(PlaytestGame g) => _g = g;

        private GameSession S => _g.Session;

        public void Open() => Rebuild();

        /// <summary>컴퓨터 화면만 도트 폰트(Ui.ComputerFont)로 그린다. 나머지 화면은 기본 폰트를 쓴다.</summary>
        private void Rebuild()
        {
            var normal = Ui.Font;
            if (Ui.ComputerFont != null) Ui.Font = Ui.ComputerFont;
            try { RebuildCore(); }
            finally { Ui.Font = normal; }
        }

        // ───────── 컴퓨터 화면 외형(09 컴퓨터 UI 배치 시안) ─────────
        private static readonly Color CText = new Color(0.86f, 0.87f, 0.74f, 1f);
        private static readonly Color CDim = new Color(0.55f, 0.57f, 0.48f, 1f);
        private static readonly Color CWindowFill = new Color(0.03f, 0.05f, 0.045f, 0.82f);
        private static readonly Color CSelected = new Color(0.82f, 0.84f, 0.70f, 0.16f);

        private string _expandedField;

        private FieldArt Art => _g.Art ?? new FieldArt();

        private void RebuildCore()
        {
            _g.CloseWindow(keepComputerAmbience: true);
            _g.StartComputerAmbience();
            _searchInputs.Clear();
            var screen = Ui.Stretch(Ui.Rect(_g.WindowLayer, "Computer"));
            var bg = Ui.Stretch(Ui.Rect(screen, "Background"));
            if (Art.ComputerBackground != null) bg.gameObject.AddComponent<RawImage>().texture = Art.ComputerBackground;
            else bg.gameObject.AddComponent<Image>().color = new Color(0.02f, 0.04f, 0.035f, 1f);

            var cases = BuildCases();
            if (_selectedCase >= cases.Count) _selectedCase = -1;

            if (_selectedCase < 0)
                BuildCaseList(screen, cases);
            else if (_openDocIds.Count >= 2)
                for (int i = 0; i < 2; i++) BuildDocWindow(screen, cases, i, i == 0 ? 0.086f : 0.519f, 0.481f - 0.086f, null);
            else
                BuildCaseView(screen, cases);

            if (!string.IsNullOrEmpty(_message))
            {
                var msg = Ui.Label(screen, _message, 22, CText, TextAnchor.MiddleCenter);
                Ui.Anchor(msg.rectTransform, 0.1f, 0.04f, 0.9f, 0.11f);
            }

            // 맨 앞에 화면 질감 레이어(클릭은 통과)
            if (Art.ComputerOverlay != null)
            {
                var overlay = Ui.Stretch(Ui.Rect(screen, "Overlay")).gameObject.AddComponent<RawImage>();
                overlay.texture = Art.ComputerOverlay;
                overlay.raycastTarget = false;
            }
        }

        /// <summary>메인 사건 목록: 큰 창 하나(검색창 + 사건 폴더 목록). 창의 X는 컴퓨터를 끈다.</summary>
        private void BuildCaseList(RectTransform screen, List<CaseEntry> cases)
        {
            var body = CWindow(screen, "메인 사건 목록", 0.086f, 0.125f, 0.914f, 0.87f, () => { _g.CloseWindow(); _g.RefreshHud(); });
            var search = CSearch(body, "검색", q => Search(q, cases));
            Ui.Anchor((RectTransform)search.transform, 0, 1, 1, 1).offsetMin = new Vector2(0, -52);
            var list = Ui.Scroll(Ui.Stretch(Ui.Rect(body, "Cases"), 0, 0, 0, 64), Color.clear);
            for (int i = 0; i < cases.Count; i++)
            {
                int index = i;
                CItem(list, Art.ComputerIconMainCase ?? Art.ComputerIconFolder, cases[i].Name, false,
                    () => { _selectedCase = index; _openDocIds.Clear(); _selectedPerson = null; _expandedField = null; _message = ""; Rebuild(); });
            }
        }

        /// <summary>사건을 고른 화면: 왼쪽 위 '메인 사건 목록' 아이콘, 보고서 폴더 창, 오른쪽에 자료 또는 인물 정보 창.</summary>
        private void BuildCaseView(RectTransform screen, List<CaseEntry> cases)
        {
            var selected = cases[_selectedCase];
            UnityEngine.Events.UnityAction back = () => { _selectedCase = -1; _openDocIds.Clear(); _selectedPerson = null; _expandedField = null; _message = ""; Rebuild(); };
            CDesktopIcon(screen, Art.ComputerIconMainCase ?? Art.ComputerIconFolder, "메인 사건 목록", 0.078f, 0.745f, 0.173f, 0.885f, back);

            var folder = CWindow(screen, "보고서 폴더", 0.233f, 0.125f, 0.481f, 0.87f, back);
            var footer = Ui.Label(folder, selected.Name, 18, CDim, TextAnchor.MiddleLeft);
            Ui.Anchor(footer.rectTransform, 0, 0, 1, 0).offsetMax = new Vector2(0, 44);
            var line = Ui.Panel(folder, "FooterLine", new Color(CText.r, CText.g, CText.b, 0.6f));
            Ui.Anchor(line, 0, 0, 1, 0);
            line.offsetMin = new Vector2(-6, 48); line.offsetMax = new Vector2(6, 50);
            var list = Ui.Scroll(Ui.Stretch(Ui.Rect(folder, "Docs"), 0, 56, 0, 0), Color.clear);
            foreach (var doc in selected.Docs)
            {
                var d = doc;
                CItem(list, Art.ComputerIconDocument, d.Title, _openDocIds.Contains(d.Id), () => OpenDoc(d.Id));
            }
            foreach (var id in selected.PersonIds)
            {
                string pid = id;
                CItem(list, Art.ComputerIconPerson, IsUnlocked(pid) ? PlaytestTexts.TempName(S, pid) : "????????", pid == _selectedPerson,
                    () => { _selectedPerson = pid; _expandedField = null; Rebuild(); });
            }

            if (_selectedPerson != null)
                BuildPersonWindow(screen, selected);
            else if (_openDocIds.Count == 1)
                BuildDocWindow(screen, cases, 0, 0.519f, 0.481f - 0.086f, null);
            else
            {
                var empty = CWindow(screen, "자료 제목", 0.519f, 0.125f, 0.914f, 0.87f, null);
                var search = CSearch(empty, "[ID 검색]", q => Search(q, cases));
                Ui.Anchor((RectTransform)search.transform, 0, 1, 1, 1).offsetMin = new Vector2(0, -52);
                var hint = Ui.Label(empty, "보고서 폴더에서 자료를 고르거나 ID를 검색하세요.", 20, CDim, TextAnchor.MiddleCenter);
                Ui.Stretch(hint.rectTransform, 20, 20, 20, 80);
            }
        }

        /// <summary>자료 내용 창. 창 위 검색으로 이 창에 다른 자료를 열고, X로 닫는다.</summary>
        private void BuildDocWindow(RectTransform screen, List<CaseEntry> cases, int slot, float minX, float width, string title)
        {
            var doc = FindDoc(cases, _openDocIds[slot]);
            var win = CWindow(screen, title ?? (doc != null ? doc.Title : "자료"), minX, 0.125f, minX + width, 0.87f,
                () => { _openDocIds.RemoveAt(slot); Rebuild(); });
            var search = CSearch(win, "[ID 검색]", q =>
            {
                var found = FindDoc(cases, q);
                if (found != null) { _openDocIds[slot] = found.Id; Rebuild(); }
                else Search(q, cases);
            });
            Ui.Anchor((RectTransform)search.transform, 0, 1, 1, 1).offsetMin = new Vector2(0, -52);
            var content = Ui.Scroll(Ui.Stretch(Ui.Rect(win, "Body"), 0, 0, 0, 64), Color.clear);
            Ui.Line(content, doc != null ? doc.Body : "(자료 없음)", 22, CText);
        }

        /// <summary>인물 정보 창: 인물 이미지, 이름(ID 해금 전 ????????), 직업·사망 원인·사망 요인/도구 선택.</summary>
        private void BuildPersonWindow(RectTransform screen, CaseEntry selected)
        {
            string person = _selectedPerson;
            var win = CWindow(screen, "인물 정보", 0.519f, 0.125f, 0.914f, 0.87f, () => { _selectedPerson = null; _expandedField = null; Rebuild(); });
            var content = Ui.Scroll(Ui.Stretch(Ui.Rect(win, "Scroll")), Color.clear);

            var holder = Ui.Rect(content, "PortraitRow");
            holder.gameObject.AddComponent<LayoutElement>().preferredHeight = 230;
            var frame = Ui.Rect(holder, "Portrait");
            frame.anchorMin = frame.anchorMax = new Vector2(0.5f, 1);
            frame.pivot = new Vector2(0.5f, 1);
            frame.sizeDelta = new Vector2(220, 220);
            var portrait = frame.gameObject.AddComponent<RawImage>();
            portrait.texture = PortraitFor(person);
            portrait.raycastTarget = false;
            CBorder(frame, 2);

            Ui.Line(content, "이름: " + (IsUnlocked(person) ? $"{PlaytestTexts.TempName(S, person)} ({PlaytestTexts.PersonCode(person)})" : "????????"), 24, CText);
            _personGuesses.TryGetValue(person, out var guess);
            ChoiceRow(content, "occupation", "직업", OccupationOptions, guess.occupation, v => SetGuess(person, v, null, null));
            ChoiceRow(content, "cause", "사망 원인", CauseOptions, guess.cause, v => SetGuess(person, null, v, null));
            ChoiceRow(content, "tool", "사망 요인/도구", ToolOptions, guess.tool, v => SetGuess(person, null, null, v));
        }

        /// <summary>해금 전에는 실루엣(00), 해금 후에는 인물 코드로 고른 임시 초상(TEST_TEMP).</summary>
        private Texture2D PortraitFor(string personId)
        {
            var portraits = Art.Portraits;
            if (portraits == null || portraits.Length == 0) return null;
            if (!IsUnlocked(personId) || portraits.Length == 1) return portraits[0];
            return portraits[1 + (int)(GameSession.StableSeed(personId) % (portraits.Length - 1))];
        }

        /// <summary>"항목: 값"을 누르면 아래에 선택지 목록이 펼쳐진다.</summary>
        private void ChoiceRow(RectTransform parent, string key, string label, string[] options, string current, System.Action<string> onPick)
        {
            bool open = _expandedField == key;
            CTextButton(parent, $"{label}: {current ?? "선택"}", 24, open, () => { _expandedField = open ? null : key; Rebuild(); });
            if (!open) return;
            foreach (var o in options)
            {
                string v = o;
                CTextButton(parent, "   " + o, 20, o == current, () => { _expandedField = null; onPick(v); });
            }
        }

        // ───────── 컴퓨터 화면 부품 ─────────

        /// <summary>창 틀(9분할) + [제목] + 제목줄 X 버튼. 반환값은 본문 영역.</summary>
        private RectTransform CWindow(RectTransform parent, string title, float minX, float minY, float maxX, float maxY, UnityEngine.Events.UnityAction onClose)
        {
            var root = Ui.Anchor(Ui.Rect(parent, "Window:" + title), minX, minY, maxX, maxY);
            var fill = Ui.Stretch(Ui.Panel(root, "Fill", CWindowFill), 6, 6, 6, 6);
            fill.GetComponent<Image>().raycastTarget = true;
            var frame = Ui.Stretch(Ui.Rect(root, "Frame"));
            var img = frame.gameObject.AddComponent<Image>();
            if (Art.ComputerWindow != null)
            {
                img.sprite = Art.ComputerWindow;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 1.25f;
            }
            else img.color = Color.clear;
            img.raycastTarget = false;

            // 도트 폰트가 위로 뜨는 만큼 아래로 내려 제목줄(위 선~아래 선) 가운데에 맞춘다.
            var titleText = Ui.Label(root, $"[{title}]", 22, CText, TextAnchor.MiddleLeft);
            Ui.Anchor(titleText.rectTransform, 0, 1, 1, 1);
            titleText.rectTransform.offsetMin = new Vector2(22, -60);
            titleText.rectTransform.offsetMax = new Vector2(-120, -12);

            if (onClose != null)
            {
                var close = Ui.Rect(root, "Close");
                close.anchorMin = close.anchorMax = close.pivot = new Vector2(1, 1);
                close.sizeDelta = new Vector2(40, 40);
                close.anchoredPosition = new Vector2(-8, -6);
                var hit = close.gameObject.AddComponent<Image>();
                hit.color = Color.clear;
                var closeButton = close.gameObject.AddComponent<Button>();
                closeButton.onClick.AddListener(Click);
                closeButton.onClick.AddListener(onClose);
            }

            var body = Ui.Rect(root, "Body");
            Ui.Stretch(body, 24, 20, 24, 62);
            return body;
        }

        /// <summary>컴퓨터 화면의 버튼·아이콘·목록을 누를 때 마우스 클릭음.</summary>
        private void Click() => _g.PlaySound(_g.MouseClickSound);

        /// <summary>돋보기 검색창(9분할). 설정된 메뉴 확인 키로 검색한다.</summary>
        private TMP_InputField CSearch(RectTransform parent, string placeholder, System.Action<string> onSubmit)
        {
            var rt = Ui.Rect(parent, "Search");
            var img = rt.gameObject.AddComponent<Image>();
            if (Art.ComputerSearch != null)
            {
                img.sprite = Art.ComputerSearch;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 5.6f;
            }
            else img.color = new Color(0, 0, 0, 0.4f);

            var input = Ui.InputOn(rt, placeholder, "", false, 22, CText, CDim, new Vector4(48, 4, 14, 4));
            input.targetGraphic = img;
            input.transition = Selectable.Transition.None;
            input.onValueChanged.AddListener(_ => _g.PlayComputerTypingSound());
            _searchInputs.Add((input, onSubmit));
            input.onEndEdit.AddListener(v =>
            {
                if (_submittingSearch) return;
                var kb = UnityEngine.InputSystem.Keyboard.current;
                if (GameKeyBindings.WasPressed(kb, GameKeyAction.MenuConfirm))
                    onSubmit(v.Trim());
            });
            return input;
        }

        /// <summary>메뉴 확인 키로 현재 포커스된 컴퓨터 검색창을 제출한다(키 설정 변경에 대응).</summary>
        public bool HandleKeyInput(Keyboard keyboard)
        {
            if (!GameKeyBindings.WasPressed(keyboard, GameKeyAction.MenuConfirm))
                return false;

            foreach (var entry in _searchInputs)
            {
                if (entry.field == null || !entry.field.isFocused)
                    continue;

                string value = entry.field.text;
                _submittingSearch = true;
                entry.field.DeactivateInputField();
                _submittingSearch = false;
                entry.submit?.Invoke(value.Trim());
                return true;
            }

            return false;
        }

        /// <summary>목록 한 줄: 아이콘 + [이름]. 선택된 줄은 테두리와 옅은 바탕.</summary>
        private void CItem(RectTransform list, Texture2D icon, string label, bool selected, UnityEngine.Events.UnityAction onClick)
        {
            var row = Ui.Rect(list, "Item:" + label);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 54;
            var bg = row.gameObject.AddComponent<Image>();
            bg.color = selected ? CSelected : Color.clear;
            if (selected) CBorder(row, 2);
            var button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1, 1, 1, 1);
            button.colors = colors;
            button.onClick.AddListener(Click);
            button.onClick.AddListener(onClick);

            if (icon != null)
            {
                var ic = Ui.Rect(row, "Icon");
                ic.anchorMin = ic.anchorMax = new Vector2(0, 0.5f);
                ic.sizeDelta = new Vector2(46, 46);
                ic.anchoredPosition = new Vector2(32, 0);
                var ri = ic.gameObject.AddComponent<RawImage>();
                ri.texture = icon;
                ri.raycastTarget = false;
            }
            var text = Ui.Label(row, $"[{label}]", 24, CText, TextAnchor.MiddleLeft);
            Ui.Stretch(text.rectTransform, icon != null ? 68 : 12, 0, 8, 0);
        }

        /// <summary>바탕화면 아이콘(아이콘 + 아래 이름, 테두리).</summary>
        private void CDesktopIcon(RectTransform parent, Texture2D icon, string label, float minX, float minY, float maxX, float maxY, UnityEngine.Events.UnityAction onClick)
        {
            var root = Ui.Anchor(Ui.Rect(parent, "Desktop:" + label), minX, minY, maxX, maxY);
            var bg = root.gameObject.AddComponent<Image>();
            bg.color = new Color(0, 0, 0, 0.01f);
            CBorder(root, 2);
            var desktopButton = root.gameObject.AddComponent<Button>();
            desktopButton.onClick.AddListener(Click);
            desktopButton.onClick.AddListener(onClick);
            if (icon != null)
            {
                var ic = Ui.Anchor(Ui.Rect(root, "Icon"), 0.2f, 0.35f, 0.8f, 0.95f);
                var ri = ic.gameObject.AddComponent<RawImage>();
                ri.texture = icon;
                ri.raycastTarget = false;
            }
            var text = Ui.Label(root, label, 20, CText, TextAnchor.MiddleCenter);
            Ui.Anchor(text.rectTransform, 0, 0.02f, 1, 0.34f);
        }

        /// <summary>글자만 있는 버튼(선택지 줄).</summary>
        private void CTextButton(RectTransform parent, string label, int size, bool highlighted, UnityEngine.Events.UnityAction onClick)
        {
            var row = Ui.Rect(parent, "Choice:" + label);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = size + 18;
            var img = row.gameObject.AddComponent<Image>();
            img.color = highlighted ? CSelected : Color.clear;
            var button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = img;
            button.onClick.AddListener(Click);
            button.onClick.AddListener(onClick);
            var t = Ui.Label(row, label, size, CText, TextAnchor.MiddleLeft);
            Ui.Stretch(t.rectTransform, 8, 0, 8, 0);
        }

        /// <summary>얇은 크림색 테두리(위·아래·왼쪽·오른쪽 4줄).</summary>
        private static void CBorder(RectTransform target, float width)
        {
            void Edge(float minX, float minY, float maxX, float maxY, Vector2 offMin, Vector2 offMax)
            {
                var e = Ui.Panel(target, "Border", CText);
                e.anchorMin = new Vector2(minX, minY);
                e.anchorMax = new Vector2(maxX, maxY);
                e.offsetMin = offMin;
                e.offsetMax = offMax;
                e.GetComponent<Image>().raycastTarget = false;
            }
            Edge(0, 1, 1, 1, new Vector2(0, -width), Vector2.zero);
            Edge(0, 0, 1, 0, Vector2.zero, new Vector2(0, width));
            Edge(0, 0, 0, 1, Vector2.zero, new Vector2(width, 0));
            Edge(1, 0, 1, 1, new Vector2(-width, 0), Vector2.zero);
        }

        /// <summary>직업·사망 원인·도구를 실제 사건 데이터와 모두 일치시켜야 인물 ID를 해금한다.</summary>
        private void SetGuess(string personId, string occupation, string cause, string tool)
        {
            _personGuesses.TryGetValue(personId, out var g);
            g = (occupation ?? g.occupation, cause ?? g.cause, tool ?? g.tool);
            _personGuesses[personId] = g;

            var contract = S.CurrentContract ?? S.LastContract;
            if (contract != null && S.Npcs.Exists(personId)
                && !string.IsNullOrEmpty(g.occupation)
                && !string.IsNullOrEmpty(g.cause)
                && !string.IsNullOrEmpty(g.tool))
            {
                var npc = S.Npcs.Get(personId);
                bool occupationOk = string.Equals(g.occupation, npc.Occupation, System.StringComparison.Ordinal);
                bool isCaseVictim = personId == contract.Truth.VictimId
                    || contract.Truth.AdditionalVictimIds.Contains(personId);
                bool hasKnownDeathProfile = isCaseVictim
                    && contract.PrimaryCrimeType == Contracts.CrimeType.Murder
                    && !npc.IsAlive;

                bool causeOk;
                bool toolOk;
                if (hasKnownDeathProfile)
                {
                    var expectedCause = CaseCatalog.Methods.FirstOrDefault(m => m.Id == contract.Truth.MethodId)?.Name;
                    var expectedTool = CaseCatalog.Tools.FirstOrDefault(t => t.Id == contract.Truth.ToolId)?.Name;
                    causeOk = expectedCause != null && string.Equals(g.cause, expectedCause, System.StringComparison.Ordinal);
                    toolOk = expectedTool != null && string.Equals(g.tool, expectedTool, System.StringComparison.Ordinal);
                }
                else
                {
                    // 이 사건의 실제 진실에 사망 프로필이 정의되지 않은 인물에게 임의의 원인을 정답으로 부여하지 않는다.
                    causeOk = npc.IsAlive && string.Equals(g.cause, NoDeathProfile, System.StringComparison.Ordinal);
                    toolOk = npc.IsAlive && string.Equals(g.tool, CaseCatalog.Tools.First(t => t.Id == "TOOL-00").Name, System.StringComparison.Ordinal);
                }

                if (occupationOk && causeOk && toolOk
                    && _unlockedPersonCodes.Add(PlaytestTexts.PersonCode(personId)))
                    _message = $"인물 정보를 올바르게 특정했습니다. ID 획득: {PlaytestTexts.PersonCode(personId)}";
            }
            Rebuild();
        }

        private bool IsUnlocked(string personId) => _unlockedPersonCodes.Contains(PlaytestTexts.PersonCode(personId));

        private const string OrgDocPrefix = "ORGDOC-";

        /// <summary>F8 트레일러: 컴퓨터의 실제 진행 중 의뢰 개요 문서를 연다.</summary>
        public bool OpenFirstDocumentForTrailer()
        {
            var cases = BuildCases();
            int caseIndex = cases.FindIndex(c => c.Docs.Any(d => d.Id.StartsWith("DOC-", System.StringComparison.Ordinal)));
            if (caseIndex < 0) return false;

            var doc = cases[caseIndex].Docs.FirstOrDefault(d => d.Id.StartsWith("DOC-", System.StringComparison.Ordinal));
            if (doc == null) return false;
            _selectedCase = caseIndex;
            _openDocIds.Clear();
            _selectedPerson = null;
            _expandedField = null;
            _message = "";
            OpenDoc(doc.Id);
            return true;
        }

        /// <summary>F8 트레일러: 의뢰인의 요구와 조직의 추가 조건을 같은 컴퓨터에서 이어 보여 준다.</summary>
        public bool OpenOrganizationConditionForTrailer()
        {
            var cases = BuildCases();
            int caseIndex = cases.FindIndex(c => c.Docs.Any(d => d.Id.StartsWith("CONDITION-", System.StringComparison.Ordinal)));
            if (caseIndex < 0) return false;

            var doc = cases[caseIndex].Docs.FirstOrDefault(d => d.Id.StartsWith("CONDITION-", System.StringComparison.Ordinal));
            if (doc == null) return false;
            _selectedCase = caseIndex;
            _openDocIds.Clear();
            _selectedPerson = null;
            _expandedField = null;
            _message = "";
            OpenDoc(doc.Id);
            return true;
        }

        private void OpenDoc(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || _openDocIds.Contains(id)) return;

            // 컴퓨터 문서 열람은 무료다. 세계 시각·NPC·경찰 행동을 진행하지 않는다.
            var read = S.ReadDocument(id, spendTime: false);
            if (!read.Success)
            {
                _message = PlaytestTexts.Failure(read.Failure);
                Rebuild();
                return;
            }

            if (id.StartsWith(OrgDocPrefix))
                S.OrgSupplementary.MarkRead(id.Substring(OrgDocPrefix.Length));

            if (_openDocIds.Count >= 2) _openDocIds.RemoveAt(0);
            _openDocIds.Add(id);
            _message = "";
            _g.SaveCheckpoint();
            Rebuild();
        }

        private void Search(string query, List<CaseEntry> cases)
        {
            query = (query ?? "").Trim();
            if (query.Length == 0) return;
            var personId = cases.SelectMany(c => c.PersonIds).FirstOrDefault(p => PlaytestTexts.PersonCode(p) == query);
            _g.PlaySound(_g.ComputerSearchCompleteSound);
            if (personId != null)
            {
                _unlockedPersonCodes.Add(query);
                _message = $"인물 ID {query} 확인 — 이름이 표시됩니다.";
                _selectedPerson = personId;
                _selectedCase = cases.FindIndex(c => c.PersonIds.Contains(personId));
                Rebuild();
                return;
            }
            var doc = FindDoc(cases, query);
            if (doc != null)
            {
                _selectedCase = cases.FindIndex(c => c.Docs.Contains(doc));
                OpenDoc(doc.Id);
                return;
            }
            _message = $"'{query}'에 해당하는 자료가 없습니다.";
            Rebuild();
        }

        private static Doc FindDoc(List<CaseEntry> cases, string id) =>
            cases.SelectMany(c => c.Docs).FirstOrDefault(d => d.Id == id);

        /// <summary>메인 사건 관련 사건 목록. 진행 중인 의뢰의 경찰·조직 제공 자료도 컴퓨터에서 확인한다(09).</summary>
        private List<CaseEntry> BuildCases()
        {
            var cases = new List<CaseEntry>();
            var contract = S.CurrentContract;
            if (contract != null)
            {
                var entry = new CaseEntry { Name = $"진행 중 의뢰 — {PlaytestTexts.Crime(contract.PoliceCrimeType)} 사건(경찰 분류)" };
                string victim = PlaytestTexts.TempName(S, contract.Truth.VictimId);
                entry.Docs.Add(new Doc
                {
                    Id = "DOC-" + (GameSession.StableSeed(contract.ContractId) % 9000 + 1000),
                    Title = "경찰 제공 — 사건 개요",
                    Body = $"[경찰 제공 사건 개요]\n경찰 분류: {PlaytestTexts.Crime(contract.PoliceCrimeType)}\n장소: 주택 — 현장 {PlaytestTexts.Room(S.Campaign.SceneRoomId)}\n" +
                           $"피해자: {victim} ({PlaytestTexts.PersonCode(contract.Truth.VictimId)})\n담당 경찰: {PlaytestTexts.PoliceName(contract.HandlerPoliceId)}\n" +
                           $"사건 발생일: {contract.IncidentDate} · 인계: {PlaytestTexts.WorldClock(S, GameSession.InvestigationStartMinute(contract))}\n접수 분류: {ContractContent.CaseCatalog.Name(ContractContent.CaseCatalog.RepresentativeSubtypes[contract.PoliceCrimeType], contract.Truth.RepresentativeSubtypeId)}\n\n관련 인물 {PlaytestTexts.AllContractNpcIds(S).Count}명. 인물 신원은 인물 정보 창에서 확인."
                });
                entry.PersonIds.AddRange(PlaytestTexts.AllContractNpcIds(S));
                cases.Add(entry);
            }

            var main = new CaseEntry { Name = "사건 기록 #1 (메인 사건 — 사건명 미정)" };
            foreach (var name in S.MainCase.AcquiredClueNames.OrderBy(n => n))
            {
                main.Docs.Add(new Doc
                {
                    Id = "MC-" + (GameSession.StableSeed(name) % 9000 + 1000),
                    // 같은 문서명의 다른 판본(예: 참가자 운영 규칙 안내문 배포본·내부 상세본)은 문서 번호로 구분해 따로 보인다.
                    Title = MainCaseDocumentCatalog.DisplayTitle(name),
                    Body = string.IsNullOrEmpty(MainCaseDocumentCatalog.Header(name))
                        ? MainCaseDocumentBody(name)
                        : MainCaseDocumentCatalog.Header(name) + "\n────────\n" + MainCaseDocumentBody(name)
                });
            }
            cases.Add(main);

            // 조직 전달 폴더에는 실제 전달된 보조 자료와 현재/최근 의뢰의 조건 기록을 함께 둔다.
            var org = new CaseEntry { Name = "조직 전달 자료" };
            var conditionContract = S.CurrentContract ?? S.PendingOffer?.Contract ?? S.LastContract;
            if (conditionContract != null)
            {
                string orgCondition = conditionContract.OrgCondition != null && conditionContract.OrgCondition.HasCondition
                    ? PlaytestTexts.Condition(S, conditionContract.OrgCondition)
                    : "별도 조직 추가 조건 없음";
                string conditionRoomId = S.Campaign.SceneRoomId;
                if (S.PendingOffer != null
                    && S.PendingOffer.Contract != null
                    && S.PendingOffer.Contract.ContractId == conditionContract.ContractId
                    && S.PendingOffer.Timeline != null)
                    conditionRoomId = S.PendingOffer.Timeline.SceneRoomId;

                org.Docs.Add(new Doc
                {
                    Id = "CONDITION-" + conditionContract.ContractId,
                    Title = "조직 전달 — 의뢰 조건",
                    Body = "[의뢰 내용]\\n" +
                           $"사건 유형: {PlaytestTexts.Crime(conditionContract.PoliceCrimeType)}\\n" +
                           $"사건 장소: 주택 — {PlaytestTexts.Room(conditionRoomId)}\\n" +
                           "의뢰 내용: 사건의 정황을 조사하고 관련 자료를 확인한다.\\n\\n" +
                           "[조직 추가 조건]\\n" + orgCondition
                });
            }

            // 전달된 보조 자료는 계속 보관하고 다시 열 수 있다. 목록에는 제목·수신 시각·새 자료 표시·열람 여부만 보인다.
            foreach (var state in S.DeliveredOrgReports)
            {
                var def = Organization.OrgSupplementarySupportService.GetDefinition(state.Id);
                if (def == null) continue;
                org.Docs.Add(new Doc
                {
                    Id = OrgDocPrefix + state.Id,
                    Title = $"{(state.Read ? "" : "[새 자료] ")}{def.Title} · 수신 {PlaytestTexts.WorldClock(S, state.DeliveredWorldMinute)}{(state.Read ? " · 열람함" : "")}",
                    Body = def.Body
                });
            }
            cases.Add(org);
            return cases;
        }

        /// <summary>메인 사건 문서 본문. 노션 원문을 확보한 문서는 원문을, 나머지는 자리표시 문구를 보여 준다.</summary>
        private string MainCaseDocumentBody(string name)
        {
            switch (name)
            {
                case MainCaseClueNames.BloodiedRebelReport: return EndingScripts.BloodiedRebelReport;
                case MainCaseClueNames.FamilyDeathReport: return EndingScripts.FamilyDeathReport;
                case MainCaseClueNames.FamilyNotificationRecord: return EndingScripts.FamilyNotificationRecord;
                case MainCaseClueNames.NieceDeathReport:
                    // 03 2026-11-13: 조카 사망 보고서를 열면 형제자매 가족 사망 보고서와 연락 담당 코드(경-84-07)를 비교할 수 있다.
                    return (MainCaseDocumentTexts.Bodies.TryGetValue(name, out var report)
                               ? report
                               : $"[{name}]\n문서 번호 내안-84-1014-27 · 국가보안국 특별조사과 · 실험 대상자 84-031") +
                           (S.MainCase.HasAcquired(MainCaseClueNames.FamilyDeathReport)
                               ? "\n\n[대조] 연락 담당 코드 경-84-07 — 「형제자매 가족 사망·사고 처리 보고서」의 연락 담당 코드와 같다."
                               : "");
                default:
                    return MainCaseDocumentTexts.Bodies.TryGetValue(name, out var original)
                        ? original
                        : $"[{name}]\n확보 시점: 완료 의뢰 {S.MainCase.ContractsCompletedSinceAcquired(name)}건 전\n\n(노션 원문이 아직 없는 문서 — TEST_TEMP)";
            }
        }

        // ───────── 서재 컴퓨터: 대상자 번호 파일 ─────────

        public void OpenPasswordPrompt()
        {
            _g.StartComputerAmbience();
            var body = Ui.Window(_g.WindowLayer, "서재 컴퓨터 — 대상자 번호 파일", () => { _g.CloseWindow(); _g.RefreshHud(); }, out _, 0.3f, 0.3f, 0.7f, 0.7f);
            Ui.Vertical(body, 10, 16);
            Ui.Line(body, "고위 관계자 서신을 확보한 뒤 비밀번호를 입력하면 대상자 번호 파일을 열 수 있습니다.", 20, Ui.DimTextColor);
            var input = Ui.Input(body, "비밀번호");
            Ui.Button(body, "입력", () =>
            {
                var outcome = S.EnterSubjectFilePassword(input.text, roomHasComputer: true);
                _g.Toast(outcome == MainCaseClueAcquireOutcome.Acquired ? "대상자 번호 파일을 확보했습니다." : "열리지 않는다: " + outcome);
                _g.CloseWindow();
                _g.AfterStateChange();
            }, true, 48, Ui.AccentColor);
        }
    }
}
