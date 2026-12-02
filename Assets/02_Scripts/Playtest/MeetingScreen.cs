using System;
using System.Collections.Generic;
using System.Linq;
using CaseFileOmission.Core;
using CaseFileOmission.Evidence;
using CaseFileOmission.Game;
using CaseFileOmission.Meeting;
using CaseFileOmission.Police;
using UnityEngine;
using UnityEngine.UI;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 블러핑 카드게임 회의(09·06). 3D 현장과 다른 조작 화면이다.
    /// 1) 회의 전: 보고서의 본인 획득 카드 중 손패 5장을 직접 고른다(나머지는 대체 카드 묶음).
    /// 2) 회의: 카드 제시(그대로/뒤집기=왜곡/끌어오기=은폐), 의문 대응·포기·추가 검증·보류, 차례 넘기기, 결론 제안, 결론 없이 마치기.
    /// 판정은 전부 GameSession이 한다. "근거가 있는지"와 "대응 성공"은 원문에 판정 기준이 없어
    /// 같은 사건 시점·장소를 다루는 다른 사실 자료를 보유했는지로 정한다(TEST_TEMP).
    /// </summary>
    public sealed class MeetingScreen
    {
        private readonly PlaytestGame _g;
        private readonly HashSet<string> _chosen = new HashSet<string>();
        private string _selectedCard;
        private string _accused;
        private string _message = "";
        private GameObject _expandedSubmittedCard;

        public MeetingScreen(PlaytestGame g) => _g = g;

        private GameSession S => _g.Session;

        public void Open()
        {
            _chosen.Clear();
            _flipped.Clear();
            _selectedCard = null;
            _message = "";
            SyncInitialParticipantPlays();
            Rebuild();
            ShowParticipantTurnDialogue(allowRoundChoices: false);
        }

        private void SyncInitialParticipantPlays()
        {
            _tableFlow = S?.MeetingFlow;
            _tableCards.Clear();
            if (S?.LastParticipantPlays == null) return;
            foreach (var play in S.LastParticipantPlays.Where(p => !string.IsNullOrEmpty(p.MaterialId)))
                _tableCards.Add((play.MaterialId, false));
        }

        /// <summary>자동 플레이 전용: 회의 준비 화면에서 멈추지 않고 기존 규칙에 맞춰 보유 자료 중 앞에서부터 손패 한도를 선택한다.</summary>
        public bool StartAutomatedMeeting(out int selectedCount, out int availableCount, out string failureReason)
        {
            selectedCount = 0;
            availableCount = 0;
            failureReason = null;
            if (S?.CurrentContract == null)
            {
                failureReason = "진행 중인 의뢰가 없습니다.";
                return false;
            }
            if (S.State.CurrentPhase != GamePhase.Investigation || !S.State.IsTimeBlockEnded)
            {
                failureReason = "조사 시간대가 종료된 상태가 아니어서 회의를 시작할 수 없습니다.";
                return false;
            }

            var held = S.Clues.GetHeldByPlayerClueIds(S.CurrentContract.ContractId);
            availableCount = held.Count;
            int required = Mathf.Min(CardPresentationLimits.PlayerNormalTurnLimit, held.Count);
            string preferredTarget = S.CurrentContract.OrgCondition.Type == CaseFileOmission.Contracts.OrganizationConditionType.DesignateOfficialCulprit
                ? S.CurrentContract.OrgCondition.TargetId
                : S.CurrentContract.Truth.PerpetratorId;
            var orderedHeld = held.OrderByDescending(id =>
                {
                    if (string.IsNullOrEmpty(preferredTarget)) return 0;
                    var material = S.Materials.FirstOrDefault(m => m.MaterialId == id);
                    return material != null && (material.SubjectNpcId == preferredTarget
                        || (material.IdentifiesPerpetrator && preferredTarget == S.CurrentContract.Truth.PerpetratorId)) ? 1 : 0;
                })
                .ThenBy(id => id, StringComparer.Ordinal);
            var hand = orderedHeld.Take(required).ToList();
            var result = S.StartMeeting(hand);
            if (!result.Success)
            {
                failureReason = PlaytestTexts.Failure(result.Failure);
                _message = failureReason;
                Rebuild();
                return false;
            }

            selectedCount = hand.Count;
            _chosen.Clear();
            foreach (var id in hand) _chosen.Add(id);
            SyncInitialParticipantPlays();
            _accused = S.Report?.GetSection(Reports.ReportSection.Perpetrator).ClaimedNpcId;
            _message = string.Empty;
            _g.Log($"자동 회의 시작 — 손패 {S.MeetingFlow.PlayerHand.Count}장, 보유 자료 {availableCount}장");
            _g.SaveCheckpoint();
            Rebuild();
            return true;
        }

        private void Rebuild()
        {
            Ui.Clear(_g.WindowLayer);
            _g.Stage?.Hide();
            if (S.State.CurrentPhase == GamePhase.Meeting && S.MeetingFlow != null) BuildTable();
            else if (S.State.CurrentPhase == GamePhase.Investigation) BuildHandSelection();
        }

        // ───────── 손패 선택 ─────────

        private void BuildHandSelection()
        {
            var s = S;
            // 보고서 작성 종이를 바탕으로 한 회의 준비(사용자 지정 2026-12-01: 임시 창 대신 보고서 작성처럼).
            var dim = Ui.Stretch(Ui.Panel(_g.WindowLayer, "Dim", new Color(0, 0, 0, 0.55f)));
            var art = _g.Art ?? new FieldArt();
            var paper = ReportScreen.Sheet(Ui.Anchor(Ui.Rect(dim, "Paper"), 0.2f, 0.04f, 0.8f, 0.96f), art.ReportWriting, ReportScreen.WritingUv, ReportScreen.TabPaper);
            var held = s.Clues.GetHeldByPlayerClueIds(s.CurrentContract.ContractId);
            int required = Mathf.Min(CardPresentationLimits.PlayerNormalTurnLimit, held.Count);

            var head = Ui.Label(paper, "회의 준비 — 제시할 자료", 40, ReportScreen.Ink, TextAnchor.MiddleCenter);
            Ui.Anchor(head.rectTransform, 0.08f, 0.88f, 0.92f, 0.96f);
            head.fontStyle = TMPro.FontStyles.Bold;
            var guide = Ui.Label(paper, held.Count == 0
                    ? "보유한 자료가 없다. 자료 없이도 회의는 열 수 있다."
                    : $"보고서에 기록한 자료 중 {required}장을 고른다. 고르지 않은 자료는 대체 묶음이 된다(은폐할 때만 보충).",
                24, ReportScreen.InkDim, TextAnchor.MiddleCenter);
            Ui.Anchor(guide.rectTransform, 0.08f, 0.81f, 0.92f, 0.88f);
            var close = Ui.Label(paper, "✕", 34, ReportScreen.InkDim, TextAnchor.MiddleCenter);
            Ui.Anchor(close.rectTransform, 0.9f, 0.9f, 0.97f, 0.97f);
            close.gameObject.AddComponent<Button>().onClick.AddListener(() => { Ui.Clear(_g.WindowLayer); _g.GoBoard(); });

            var content = Ui.Scroll(Ui.Anchor(Ui.Rect(paper, "List"), 0.07f, 0.14f, 0.93f, 0.8f), new Color(0, 0, 0, 0));
            // 자료 카드를 종이 위에 펼쳐 놓고 눌러서 고른다(고른 카드는 붉은 테두리).
            var grid = Ui.Rect(content, "Cards");
            var g = grid.gameObject.AddComponent<GridLayoutGroup>();
            // 카드 자체를 읽을 수 있게 크게 표시하되, 한 줄에는 3장만 배치한다.
            g.cellSize = new Vector2(292, 466);
            g.spacing = new Vector2(18, 22);
            g.padding = new RectOffset(12, 12, 12, 12);
            g.startAxis = GridLayoutGroup.Axis.Horizontal;
            g.startCorner = GridLayoutGroup.Corner.UpperLeft;
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            g.constraintCount = 3;
            g.childAlignment = TextAnchor.UpperCenter;
            foreach (var id in held)
            {
                string cid = id;
                CardFace(grid, cid, _chosen.Contains(cid), () =>
                {
                    if (!_chosen.Remove(cid)) _chosen.Add(cid);
                    Rebuild();
                }, 292f / 150f);
            }

            var bottom = Ui.Anchor(Ui.Rect(paper, "Bottom"), 0.08f, 0.05f, 0.92f, 0.12f);
            var count = Ui.Label(bottom, $"고른 자료 {_chosen.Count} / {required}   {_message}", 26, _chosen.Count == required ? ReportScreen.Ink : ReportScreen.InkRed, TextAnchor.MiddleLeft);
            Ui.Anchor(count.rectTransform, 0, 0, 0.7f, 1);
            ReportScreen.Stamp(bottom, "회의 시작", () =>
            {
                if (_chosen.Count != required) { _message = $"{required}장을 골라야 한다."; Rebuild(); return; }
                var result = s.StartMeeting(_chosen.ToList());
                if (!result.Success) { _message = PlaytestTexts.Failure(result.Failure); Rebuild(); return; }
                _g.Log($"회의 시작 — 손패 {s.MeetingFlow.PlayerHand.Count}장, 대체 묶음 {s.MeetingFlow.PlayerReserve.Count}장");
                _accused = s.Report?.GetSection(Reports.ReportSection.Perpetrator).ClaimedNpcId;
                _message = "";
                _g.SaveCheckpoint();
                Rebuild();
            });
        }

        // ───────── 회의 테이블 ─────────

        private void BuildTable()
        {
            var s = S;
            var flow = s.MeetingFlow;
            // 회의 공간(3D 무대)을 뒤에 깔고, UI는 가장자리에만 반투명하게 얹어 가운데 원형 공간이 보이게 한다.
            if (_tableFlow != flow) { _tableFlow = flow; _tableCards.Clear(); }
            SyncStage();
            var body = Ui.Stretch(Ui.Rect(_g.WindowLayer, "MeetingOverlay"), 12, 12, 12, 12);
            var panel = new Color(0.03f, 0.03f, 0.035f, 0.72f);

            // 위: 참가자·차례
            var top = Ui.Anchor(Ui.Panel(body, "Participants", panel), 0.2f, 0.93f, 0.8f, 1);
            Ui.Horizontal(top, 10, 8);
            var questionerIds = new HashSet<string>(UniqueOpenQuestionRepresentatives(includeDeferred: true).Select(q => q.JudgeId), StringComparer.Ordinal);
            foreach (var id in flow.ParticipantIds)
            {
                bool turn = id == flow.CurrentTurnId;
                // 같은 자료에 대한 중복 의문은 대표 한 사람에게만 ?를 표시한다.
                bool questioning = questionerIds.Contains(id);
                string name = (id == s.PlayerId ? "나" : PoliceRoster.AllPoliceIds.Contains(id) ? PlaytestTexts.PoliceName(id) + "(담당)" : PlaytestTexts.TempName(s, id))
                              + (questioning ? "  ?" : "");
                var p = Ui.Panel(top, "P", turn ? new Color(0.45f, 0.12f, 0.1f, 0.85f) : new Color(0, 0, 0, 0));
                var t = Ui.Label(p, (turn ? "▶ " : "") + name, 19, Ui.TextColor, TextAnchor.MiddleCenter);
                Ui.Stretch(t.rectTransform);
            }

            // 왼쪽 기록란도 회의 결과를 적어 두는 종이처럼 표시한다.
            var resolutionArea = Ui.Anchor(Ui.Rect(body, "ResolutionPaper"), 0, 0.31f, 0.24f, 0.91f);
            var resolutionPaper = Ui.Stretch(Ui.Rect(resolutionArea, "PaperBackground"));
            ReportScreen.Sheet(resolutionPaper, _g.Art != null ? _g.Art.ReportWriting : null,
                ReportScreen.WritingUv, ReportScreen.TabPaper);
            var resolutionScroll = Ui.Stretch(Ui.Rect(resolutionArea, "ResolutionScroll"));
            var log = Ui.Scroll(resolutionScroll, new Color(0, 0, 0, 0));
            BuildResolution(log);

            // 결론 제안·회의 마치기는 상시 패널이 아니라 차례가 돌아올 때 대화 선택지로만 나온다(사용자 지정 2026-12-01).

            // 아래: 손패와 제시 조작
            var hand = Ui.Anchor(Ui.Rect(body, "Hand"), 0, 0, 1, 0.29f); // 바탕 없이 카드만 무대 위에 뜬다
            BuildHand(hand);
        }

        private MeetingFlow _tableFlow;
        private readonly List<(string clueId, bool distorted)> _tableCards = new List<(string, bool)>();
        /// <summary>3D 회의 무대: 참가자 자리, 머리 위 !/? 아이콘, 가운데 제시 카드를 지금 상태로 맞춘다.</summary>
        private void SyncStage()
        {
            var s = S;
            var stage = _g.Stage;
            if (stage == null) return;
            stage.OnTableCardClicked = ShowSubmittedCardDetails;
            stage.Show(s, _g.Board);
            var art = _g.Art ?? new FieldArt();
            var questionerIds = new HashSet<string>(UniqueOpenQuestionRepresentatives(includeDeferred: true).Select(q => q.JudgeId), StringComparer.Ordinal);
            foreach (var id in s.MeetingFlow.ParticipantIds)
            {
                bool questioning = questionerIds.Contains(id);
                var icon = questioning ? art.StatusQuestion
                    : id == s.MeetingFlow.CurrentTurnId && id != s.PlayerId ? art.StatusExclaim : null;
                stage.SetStatus(id, icon, art.StatusBubble, questioning);
            }
            stage.SetTableCards(_tableCards.Select(c =>
            {
                var m = PlaytestTexts.FindMaterial(s, c.clueId);
                var tex = art.ClueImageFor(m?.Title ?? PlaytestTexts.MaterialTitle(s, c.clueId), s.Clues.Exists(c.clueId) ? s.Clues.GetDefinition(c.clueId).Format : ClueFormat.Document);
                return (c.clueId, tex, c.distorted);
            }).ToList());
        }

        private void BuildResolution(RectTransform content)
        {
            var s = S;
            if (!string.IsNullOrWhiteSpace(_message)) Ui.Line(content, _message, 17, ReportScreen.InkRed);
            var r = s.LastCardResolution;
            if (r != null)
            {
                Ui.Line(content, "지난 제시에 대한 반응", 18, ReportScreen.Ink);
                bool questionShown = false;
                foreach (var j in r.Judgements.Where(j => j.Participated))
                {
                    if (j.RaisesQuestion && !j.LieDetected)
                    {
                        if (questionShown) continue;
                        questionShown = true;
                    }
                    Ui.Line(content, $"· {JudgeName(j.JudgeId)}: {(j.Accepts ? "받아들임" : "받아들이지 않음")}{(j.RaisesQuestion ? " · 의문 제기" : "")}{(j.LieDetected ? " · 거짓을 눈치챔" : "")}", 15, ReportScreen.Ink);
                }
            }

            var questions = UniqueOpenQuestionRepresentatives(includeDeferred: true);
            Ui.Line(content, questions.Count > 0 ? $"미처리 의문 {questions.Count}건" : "미처리 의문 없음", 17, ReportScreen.Ink);
            if (questions.Any(q => q.State == CardQuestionState.Deferred))
                Ui.Line(content, "보류한 의문은 다음 회의에서 다시 처리할 수 있다.", 15, ReportScreen.InkRed);
        }

        private void BuildHand(RectTransform hand)
        {
            var s = S;
            var flow = s.MeetingFlow;
            bool myTurn = flow.CurrentTurnId == s.PlayerId;

            // 손패(사용자 시안 2026-12-01): 화면 아래 가운데에 큰 카드를 서로 겹쳐 부채꼴로 펼친다.
            // 가장자리 카드일수록 더 기울고 조금 내려간다. 고른 카드는 위로 올라오고 커지며 맨 앞에 그린다. 내 차례면 카드에 빛 테두리.
            var cards = Ui.Anchor(Ui.Rect(hand, "Cards"), 0.22f, 0f, 0.78f, 1.2f);
            if (flow.PlayerHand.Count == 0)
            {
                var empty = Ui.Label(cards, "손패가 비었습니다. 회의는 자동으로 끝나지 않습니다 — 결론을 제안하거나 회의를 마치세요.", 18, Ui.DimTextColor, TextAnchor.MiddleCenter);
                Ui.Stretch(empty.rectTransform);
            }
            int n = flow.PlayerHand.Count;
            const float cardW = 240f, cardH = 383f; // 카드 시트 앞면 비율(412×657)
            float step = n <= 1 ? 0 : Mathf.Min(cardW * 0.82f, 1000f / (n - 1)); // 겹쳐서 손패 폭 안에
            RectTransform selectedSlot = null;
            for (int i = 0; i < n; i++)
            {
                string cid = flow.PlayerHand[i];
                bool selected = cid == _selectedCard;
                float t = n <= 1 ? 0f : i / (float)(n - 1) * 2f - 1f; // -1~1
                var slot = Ui.Rect(cards, "Slot_" + cid);
                slot.anchorMin = slot.anchorMax = new Vector2(0.5f, 0f);
                slot.pivot = new Vector2(0.5f, 0f);
                slot.sizeDelta = new Vector2(cardW, cardH);
                slot.anchoredPosition = new Vector2((i - (n - 1) * 0.5f) * step, 14f - t * t * 22f + (selected ? 46f : 0f));
                slot.localRotation = Quaternion.Euler(0, 0, selected ? 0f : -t * 7f);
                slot.localScale = Vector3.one * (selected ? 1.08f : 1f);
                bool flipped = _flipped.Contains(cid);
                // 뒤집은(왜곡) 카드는 어두운 붉은 기운을 두른다. 내 차례면 낼 수 있는 카드에 빛 테두리.
                if (flipped) Glow(slot, new Color(0.45f, 0.02f, 0.08f, 1f));
                else if (myTurn) Glow(slot, selected ? new Color(1f, 0.35f, 0.2f, 0.85f) : new Color(1f, 0.82f, 0.45f, 0.45f));
                CardFace(slot, cid, selected, () => { _selectedCard = cid; Rebuild(); }, cardW / 150f);
                if (flipped)
                {
                    var back = CardImage(Ui.Stretch(Ui.Rect(slot, "FlippedBack")), CardBackUv);
                    back.raycastTarget = false;
                    var name = Ui.Label(slot, PlaytestTexts.MaterialTitle(s, cid), 18, new Color(1f, 0.85f, 0.7f), TextAnchor.MiddleCenter);
                    Ui.Anchor(name.rectTransform, 0.1f, 0.04f, 0.9f, 0.14f);
                    name.raycastTarget = false;
                }
                // 기획 §2 카드 조작: 위(가운데)로 끌면 제시, 옆으로 밀면 뒤집기(왜곡), 아래(내 쪽)로 끌면 끌어오기(은폐).
                var drag = slot.gameObject.AddComponent<CardDrag>();
                drag.Enabled = myTurn;
                drag.OnPresent = () => Present(cid, _flipped.Contains(cid) ? CardManipulation.Distort : CardManipulation.None);
                drag.OnConceal = () => Present(cid, CardManipulation.Conceal);
                drag.OnFlip = () => { if (!_flipped.Remove(cid)) _flipped.Add(cid); Rebuild(); };
                drag.OnCancel = Rebuild;
                if (selected) selectedSlot = slot;
            }
            if (selectedSlot != null) selectedSlot.SetAsLastSibling();
            var hint = Ui.Label(hand, myTurn ? "위로 끌어 제시 · 옆으로 밀어 뒤집기(왜곡) · 아래로 끌어 은폐" : "다른 참가자의 차례", 18, new Color(1, 1, 1, 0.6f), TextAnchor.MiddleCenter);
            Ui.Anchor(hint.rectTransform, 0.25f, -0.05f, 0.75f, 0.04f);

            // 대체 카드 묶음: 오른쪽 아래에 뒷면 더미와 남은 장 수.
            var pile = Ui.Anchor(Ui.Rect(hand, "Reserve"), 0.79f, 0.1f, 0.845f, 0.75f);
            for (int i = Mathf.Min(3, flow.PlayerReserve.Count) - 1; i >= 0; i--)
            {
                var back = CardImage(Ui.Stretch(Ui.Rect(pile, "Back" + i)), CardBackUv);
                ((RectTransform)back.transform).anchoredPosition = new Vector2(i * 3, i * 3);
            }
            var pileText = Ui.Label(pile, $"대체 묶음 {flow.PlayerReserve.Count}장", 16, Ui.TextColor, TextAnchor.UpperCenter);
            Ui.Anchor(pileText.rectTransform, -0.4f, -0.22f, 1.4f, -0.02f);

            // 오른쪽 아래: 이번 차례 제시 수와 차례 넘기기(시안의 End Turn 자리). 결론 제안·회의 마치기는 차례가 돌아온 뒤 대화 선택지로만 나온다.
            var controls = Ui.Anchor(Ui.Rect(hand, "Controls"), 0.855f, 0.1f, 1, 0.75f);
            Ui.Vertical(controls, 8, 6);
            Ui.Line(controls, $"이번 차례 제시 {flow.PresentedThisTurn(s.PlayerId)}/{MeetingFlow.GetTurnLimit(MeetingParticipantKind.Player)}", 18, Ui.DimTextColor);
            Ui.Button(controls, flow.PresentedThisTurn(s.PlayerId) == 0 ? "차례 넘기기" : "차례 끝내기", EndTurn, myTurn, 64, Ui.AccentColor, 24);
        }

        private readonly HashSet<string> _flipped = new HashSet<string>();

        /// <summary>
        /// 차례를 넘기면 다음 참가자(NPC·경찰)가 차례대로 발언한다: 카드를 낸 사람은 그 자료를 가운데에 놓으며 말하고, 아니면 의견을 말한다.
        /// 발언이 끝나 차례가 다시 돌아오면, 지금 가능한 경우에만 결론 제안·회의 마치기를 선택지로 보인다.
        /// </summary>
        /// <summary>
        /// 플레이어가 차례를 끝내면 다른 참가자의 발언·새 카드·의문을 먼저 처리한다.
        /// 모두 새 자료를 내지 않고 미처리 의문도 없을 때만 회의를 계속할지 묻는다.
        /// </summary>
        private void EndTurn()
        {
            var result = S.EndPlayerTurn();
            if (result.Success)
            {
                foreach (var play in S.LastParticipantPlays.Where(p => !string.IsNullOrEmpty(p.MaterialId)))
                    _tableCards.Add((play.MaterialId, false));
            }

            Do(result);
            if (!result.Success || S.State.CurrentPhase != GamePhase.Meeting || S.IsGameOver) return;

            // 다른 참가자의 카드·발언을 먼저 보여 준 뒤, 의문이 있으면 같은 대화 흐름의 마지막에 처리한다.
            // 카드가 없었던 참가자의 태도도 개인 의견에 맞춰 한 번에 보여 준다.
            ShowParticipantTurnDialogue(allowRoundChoices: true);
        }

        private void ShowParticipantTurnDialogue(bool allowRoundChoices)
        {
            var pages = TurnStatements();
            var question = UniqueOpenQuestionRepresentatives(includeDeferred: false).FirstOrDefault();
            IList<(string label, Action act)> choices = null;

            if (question != null)
            {
                pages.Add((QuestionSpeaker(question) + "  ?", QuestionText(question.ClueId)));
                choices = QuestionChoices(question);
            }
            else if (allowRoundChoices)
            {
                pages.Add(("회의", "오늘은 더 이상 새로 제시될 자료가 없는 것 같습니다. 회의를 계속 진행할까요?"));
                choices = RoundChoices();
            }

            if (pages.Count > 0)
                _g.ShowDialogue(pages, choices);
        }

        /// <summary>추가 자료가 없을 때만 표시되는 회의 계속 여부. 결론 제안은 미처리 의문이 없을 때 가능하다.</summary>
        private List<(string, System.Action)> RoundChoices()
        {
            var s = S;
            var choices = new List<(string, System.Action)>();
            bool openQuestions = UniqueOpenQuestionRepresentatives(includeDeferred: false).Count > 0;
            if (_accused != null && !openQuestions)
                choices.Add(($"결론을 제안한다 — {PlaytestTexts.TempName(s, _accused)}{(s.IsSuicideClaim(_accused) ? "(자살)" : "")}", ProposeConclusion));
            choices.Add(("회의를 계속 진행한다", () =>
            {
                _message = "";
                Rebuild();
            }));
            choices.Add(("오늘 회의를 마친다 (다음 조사 시간대로)", () => Do(s.LeaveMeeting())));
            return choices;
        }

        // 카드 시트(카드.png, 2350×768)에서 자른 칸. 앞면은 그림 칸(위)·글 칸(가운데)·이름 띠(아래)가 있는 두 번째 카드, 뒷면은 세 번째 카드.
        internal static readonly Rect CardFrontUv =new Rect(519f / 2350f, 48f / 768f, 412f / 2350f, 657f / 768f);
        private static readonly Rect CardBackUv = new Rect(979f / 2350f, 48f / 768f, 403f / 2350f, 661f / 768f);

        /// <summary>중앙에 제출된 카드를 클릭하면 카드 크기로 확대하고 전체 내용까지 읽을 수 있게 한다.</summary>
        private void ShowSubmittedCardDetails(string clueId, bool distorted)
        {
            if (string.IsNullOrEmpty(clueId) || !S.Clues.Exists(clueId)) return;
            if (_expandedSubmittedCard != null) UnityEngine.Object.Destroy(_expandedSubmittedCard);

            var dim = Ui.Stretch(Ui.Panel(_g.WindowLayer, "SubmittedCardZoom", new Color(0.015f, 0.012f, 0.01f, 0.92f)));
            _expandedSubmittedCard = dim.gameObject;
            dim.SetAsLastSibling();

            // 종이 카드와 본문을 나란히 배치해 카드 안에서 잘려 보이던 긴 내용을 전부 읽을 수 있다.
            var panel = Ui.Anchor(Ui.Panel(dim, "CardDetailPanel", new Color(0.12f, 0.105f, 0.09f, 0.98f)), 0.11f, 0.07f, 0.89f, 0.93f);
            var titleText = PlaytestTexts.MaterialTitle(S, clueId);
            var heading = Ui.Label(panel, distorted ? titleText + "  ·  왜곡하여 제출" : titleText, 34,
                distorted ? new Color(1f, 0.62f, 0.48f) : new Color(0.94f, 0.87f, 0.72f), TextAnchor.MiddleLeft);
            Ui.Anchor(heading.rectTransform, 0.06f, 0.91f, 0.88f, 0.99f);

            var expandedCardArea = Ui.Anchor(Ui.Rect(panel, "ExpandedCard"), 0.055f, 0.11f, 0.365f, 0.89f);
            CardFace(expandedCardArea, clueId, false, () => { }, 1.5f);

            var bodyHeader = Ui.Label(panel, "자료 내용", 23, new Color(0.81f, 0.73f, 0.61f), TextAnchor.MiddleLeft);
            Ui.Anchor(bodyHeader.rectTransform, 0.41f, 0.83f, 0.92f, 0.9f);
            var bodyArea = Ui.Anchor(Ui.Rect(panel, "FullCardTextArea"), 0.405f, 0.14f, 0.93f, 0.82f);
            var bodyContent = Ui.Scroll(bodyArea, new Color(0.055f, 0.05f, 0.045f, 0.96f));
            var bodyText = Ui.Line(bodyContent, PlaytestTexts.MaterialBody(S, clueId), 25, new Color(0.9f, 0.87f, 0.81f));
            bodyText.margin = new Vector4(20f, 18f, 20f, 18f);
            bodyText.lineSpacing = 6f;

            var close = Ui.Button(panel, "닫기", CloseSubmittedCardDetails, true, 52f, new Color(0.34f, 0.12f, 0.09f, 1f), 22);
            Ui.Anchor(close.GetComponent<RectTransform>(), 0.88f, 0.02f, 0.97f, 0.1f);
        }

        private void CloseSubmittedCardDetails()
        {
            if (_expandedSubmittedCard != null)
                UnityEngine.Object.Destroy(_expandedSubmittedCard);
            _expandedSubmittedCard = null;
        }

        private RawImage CardImage(RectTransform rt, Rect uv)
        {
            var art = _g.Art ?? new FieldArt();
            var ri = rt.gameObject.AddComponent<RawImage>();
            if (art.CardSheet != null) { ri.texture = art.CardSheet; ri.uvRect = uv; }
            else ri.color = new Color(0.85f, 0.8f, 0.68f);
            return ri;
        }

        /// <summary>카드 앞면: 그림 칸에 단서 그림, 글 칸에 내용 요약, 아래 띠에 자료 이름. 고른 카드는 붉은 테두리.</summary>
        /// <summary>카드 뒤에 까는 은은한 빛 테두리(낼 수 있는 카드·고른 카드 표시).</summary>
        private static void Glow(RectTransform slot, Color color)
        {
            for (int i = 0; i < 3; i++)
            {
                var g = Ui.Panel(slot, "Glow" + i, new Color(color.r, color.g, color.b, color.a * (0.45f - i * 0.12f)));
                Ui.Stretch(g, -(4 + i * 5), -(4 + i * 5), -(4 + i * 5), -(4 + i * 5));
                g.GetComponent<Image>().raycastTarget = false;
            }
        }

        private void CardFace(RectTransform parent, string clueId, bool selected, UnityEngine.Events.UnityAction onClick, float textScale = 1f)
        {
            var s = S;
            var card = Ui.Rect(parent, "Card_" + clueId);
            if (parent.GetComponent<GridLayoutGroup>() == null) Ui.Stretch(card);
            var img = CardImage(card, CardFrontUv);
            card.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(4, -6);
            var button = card.gameObject.AddComponent<Button>();
            button.targetGraphic = img;
            button.onClick.AddListener(onClick);

            var m = PlaytestTexts.FindMaterial(s, clueId);
            var tex = (_g.Art ?? new FieldArt()).ClueImageFor(m?.Title ?? PlaytestTexts.MaterialTitle(s, clueId), s.Clues.Exists(clueId) ? s.Clues.GetDefinition(clueId).Format : ClueFormat.Document);
            if (tex != null)
            {
                // 비율 맞춤(FitInParent)은 자기 앵커를 부모 전체로 바꾸므로 그림 칸 상자 안에 한 겹 더 둔다.
                var window = Ui.Anchor(Ui.Rect(card, "PictureWindow"), 0.13f, 0.45f, 0.87f, 0.91f);
                var pic = Ui.Stretch(Ui.Rect(window, "Picture"));
                pic.gameObject.AddComponent<RawImage>().texture = tex;
                pic.GetComponent<RawImage>().raycastTarget = false;
                var fit = pic.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio = (float)tex.width / tex.height;
            }
            var body = Ui.Label(card, Shorten(PlaytestTexts.MaterialBody(s, clueId), (int)(48 * Mathf.Min(textScale, 1.5f))), 14, new Color(0.10f, 0.075f, 0.055f), TextAnchor.MiddleCenter);
            Ui.Anchor(body.rectTransform, 0.11f, 0.205f, 0.89f, 0.395f);
            body.fontStyle = TMPro.FontStyles.Bold;
            body.enableAutoSizing = true;
            body.fontSizeMin = 11;
            body.fontSizeMax = 18 * Mathf.Min(textScale, 1.5f);
            body.overflowMode = TMPro.TextOverflowModes.Truncate;
            var title = Ui.Label(card, PlaytestTexts.MaterialTitle(s, clueId), 17, new Color(0.075f, 0.045f, 0.03f), TextAnchor.MiddleCenter);
            // 카드 아래 이름 띠의 좌우 굴곡진 끝을 제외하고 중앙의 평평한 부분에만 이름을 배치한다.
            Ui.Anchor(title.rectTransform, 0.22f, 0.065f, 0.78f, 0.145f);
            title.fontStyle = TMPro.FontStyles.Bold;
            title.enableAutoSizing = true;
            title.fontSizeMin = 9;
            title.fontSizeMax = 18 * Mathf.Min(textScale, 1.45f);
            title.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            title.overflowMode = TMPro.TextOverflowModes.Ellipsis;

            if (selected)
            {
                foreach (var (min, max) in new[] { (new Vector2(0, 1), Vector2.one), (Vector2.zero, new Vector2(1, 0)), (Vector2.zero, new Vector2(0, 1)), (new Vector2(1, 0), Vector2.one) })
                {
                    var e = Ui.Panel(card, "Selected", new Color(0.85f, 0.12f, 0.08f));
                    e.anchorMin = min; e.anchorMax = max;
                    e.offsetMin = new Vector2(min.x == 1 ? -4 : 0, min.y == 1 ? -4 : 0);
                    e.offsetMax = new Vector2(max.x == 0 ? 4 : 0, max.y == 0 ? 4 : 0);
                    e.GetComponent<Image>().raycastTarget = false;
                }
            }
        }

        /// <summary>임시 자동 플레이가 카드를 제시한 뒤 테이블과 손패 UI를 갱신한다.</summary>
        public void RecordAutomatedCard(string clueId)
        {
            if (S.State.CurrentPhase != GamePhase.Meeting || S.MeetingFlow == null) return;
            if (!string.IsNullOrEmpty(clueId))
                _tableCards.Add((clueId, false));
            _selectedCard = null;
            _flipped.Remove(clueId);
            _g.CloseDialogueForAutoPlay();
            Rebuild();
        }

        /// <summary>임시 자동 플레이가 회의 상태를 바꾼 뒤 대화창 없이 카드 UI만 새로 그린다.</summary>
        public void RefreshAfterAutomatedAction()
        {
            _g.CloseDialogueForAutoPlay();
            if (S.State.CurrentPhase == GamePhase.Meeting && !S.IsGameOver)
                Rebuild();
        }

        /// <summary>드래그로 고른 조작대로 카드를 낸다. 거짓 진술 여부는 따로 고르지 않는다(뒤집기 = 왜곡).</summary>
        private void Present(string card, CardManipulation manipulation)
        {
            var s = S;
            var result = s.PresentCard(card, manipulation, false, HasSupport(card));
            if (result.Success)
            {
                // 은폐(끌어오기)는 플레이어 쪽으로 가져가므로 가운데에 놓지 않는다.
                if (manipulation != CardManipulation.Conceal) _tableCards.Add((card, manipulation == CardManipulation.Distort));
                _g.Log($"카드 제시: {PlaytestTexts.MaterialTitle(s, card)} ({manipulation})");
                _selectedCard = null;
                _flipped.Remove(card);
            }
            Do(result);
            if (result.Success && S.State.CurrentPhase == GamePhase.Meeting)
            {
                var pages = ReactionLines(card);
                var question = UniqueOpenQuestionRepresentatives(includeDeferred: false)
                    .FirstOrDefault(q => q.PresenterId == s.PlayerId && q.ClueId == card);
                if (question != null)
                {
                    pages.Add((QuestionSpeaker(question) + "  ?", QuestionText(question.ClueId)));
                    _g.ShowDialogue(pages, QuestionChoices(question));
                }
                else
                {
                    _g.ShowDialogue(pages);
                    ShowNextOpenQuestionDialogue();
                }
            }
        }

        // ───────── 회의 대사(09 2026-11-17: 발언·주장 !, 의문 ?) ─────────
        // 대사 문장은 원문에 없어 판정 결과·자료 내용에서 만든 TEST_TEMP 문장이다. 판정·상태는 바꾸지 않고 보여 주기만 한다.

        /// <summary>카드 제시 반응을 대사로 보인다. 같은 자료에 대한 의문은 마지막 질문 대화 한 번으로 모은다.</summary>
        private List<(string, string)> ReactionLines(string clueId)
        {
            var s = S;
            var resolution = s.LastCardResolution;
            if (resolution == null) return new List<(string, string)>();

            var reactions = resolution.Judgements
                .Where(j => j.Participated && !(j.RaisesQuestion && !j.LieDetected))
                .Select(j =>
                {
                    string mark = j.LieDetected ? "  ?" : "  !";
                    string line;
                    if (j.LieDetected) line = $"\"지금 그 말, 제가 알고 있는 것과 다르군요. '{Title(clueId)}'의 내용을 바꿔 말하고 있지 않습니까?\"";
                    else if (j.Accepts) line = $"\"'{Title(clueId)}'라… 그렇다면 납득이 갑니다.\"";
                    else line = $"\"'{Title(clueId)}'만으로는 받아들일 수 없습니다.\"";
                    return (SpeakerId: j.JudgeId, Mark: mark, Line: line);
                })
                .ToList();

            return GroupRepeatedStatements(
                reactions.Select(x => (SpeakerId: x.SpeakerId, Line: x.Line, Mark: x.Mark)),
                JudgeName);
        }

        /// <summary>동일한 문장과 표식은 한 번만 표시하고, 화자 표기는 모두/나머지 모두로 묶는다.</summary>
        private static List<(string, string)> GroupRepeatedStatements(
            IEnumerable<(string SpeakerId, string Line, string Mark)> source,
            Func<string, string> speakerName)
        {
            var statements = source.ToList();
            var pages = new List<(string, string)>();
            if (statements.Count == 0) return pages;

            var groups = statements
                .GroupBy(x => (x.Line, x.Mark))
                .Select(g => new
                {
                    g.Key.Line,
                    g.Key.Mark,
                    Speakers = g.Select(x => x.SpeakerId).Distinct(StringComparer.Ordinal).ToList()
                })
                .ToList();

            var uniqueGroups = groups.Where(g => g.Speakers.Count == 1).ToList();
            var sharedGroups = groups.Where(g => g.Speakers.Count > 1).ToList();
            int speakerCount = statements.Select(x => x.SpeakerId).Distinct(StringComparer.Ordinal).Count();
            int uniqueSpeakerCount = uniqueGroups.Sum(g => g.Speakers.Count);

            // 내용이 다른 한 사람 발언은 화자를 보존하고, 완전히 같은 문장은 먼저 한 번만 출력한다.
            foreach (var group in uniqueGroups)
                pages.Add((speakerName(group.Speakers[0]) + group.Mark, group.Line));

            foreach (var group in sharedGroups)
            {
                string speaker;
                if (group.Speakers.Count == speakerCount)
                    speaker = "모두";
                else if (sharedGroups.Count == 1
                    && uniqueGroups.Count > 0
                    && group.Speakers.Count + uniqueSpeakerCount == speakerCount)
                    speaker = "나머지 모두";
                else
                    speaker = string.Join(", ", group.Speakers.Select(speakerName));

                pages.Add((speaker + group.Mark, group.Line));
            }

            return pages;
        }

        private static string QuestionGroupKey(CardQuestion q) => q.PresenterId + "\u001f" + q.ClueId;

        /// <summary>같은 제시자·같은 자료에 대한 미처리 의문을 한 명의 대표자로 묶는다.</summary>
        private List<CardQuestion> UniqueOpenQuestionRepresentatives(bool includeDeferred)
        {
            if (S.MeetingResolver == null) return new List<CardQuestion>();
            return S.MeetingResolver.Questions
                .Where(q => !q.IsClosed && (includeDeferred || q.State == CardQuestionState.Open))
                .GroupBy(QuestionGroupKey, StringComparer.Ordinal)
                .Select(group => group.OrderBy(q => q.QuestionId, StringComparer.Ordinal).First())
                .OrderBy(q => q.QuestionId, StringComparer.Ordinal)
                .ToList();
        }

        private List<CardQuestion> QuestionGroup(CardQuestion question)
        {
            if (question == null || S.MeetingResolver == null) return new List<CardQuestion>();
            return S.MeetingResolver.Questions
                .Where(q => !q.IsClosed && q.State == question.State && QuestionGroupKey(q) == QuestionGroupKey(question))
                .OrderBy(q => q.QuestionId, StringComparer.Ordinal)
                .ToList();
        }

        private string QuestionSpeaker(CardQuestion question)
        {
            var group = QuestionGroup(question);
            return group.Count > 1 ? "모두" : JudgeName(question.JudgeId);
        }

        private List<(string, Action)> QuestionChoices(CardQuestion question)
        {
            var s = S;
            var group = QuestionGroup(question);
            bool support = HasSupport(question.ClueId);
            var choices = new List<(string, Action)>
            {
                (support ? "근거로 대응" : "대응(근거 없음)", () => ApplyQuestionGroup(question, id => s.RespondToQuestion(id, support))),
                ("포기", () => ApplyQuestionGroup(question, id => s.GiveUpQuestion(id)))
            };
            if (group.Count > 0 && group.All(q => q.AdditionalVerificationsUsed < MeetingCardResolver.MaxAdditionalVerifications))
                choices.Add(("추가 검증", () => ApplyQuestionGroup(question, id => s.VerifyQuestion(id, support))));
            choices.Add(("보류", () => ApplyQuestionGroup(question, id => s.DeferQuestion(id))));
            return choices;
        }

        private void ApplyQuestionGroup(CardQuestion question, Func<string, GameActionResult> action)
        {
            var group = QuestionGroup(question);
            if (group.Count == 0)
            {
                ShowNextOpenQuestionDialogue();
                return;
            }

            GameActionResult lastResult = null;
            foreach (var q in group)
            {
                lastResult = action(q.QuestionId);
                if (lastResult == null || !lastResult.Success || S.State.CurrentPhase != GamePhase.Meeting || S.IsGameOver)
                    break;
            }

            if (lastResult != null) Do(lastResult);
            if (S.State.CurrentPhase == GamePhase.Meeting && !S.IsGameOver) ShowNextOpenQuestionDialogue();
        }

        private void ShowNextOpenQuestionDialogue()
        {
            if (S.State.CurrentPhase != GamePhase.Meeting || S.MeetingResolver == null) return;
            var question = UniqueOpenQuestionRepresentatives(includeDeferred: false).FirstOrDefault();
            if (question == null) return;
            _g.ShowDialogue(
                new List<(string, string)> { (QuestionSpeaker(question) + "  ?", QuestionText(question.ClueId)) },
                QuestionChoices(question));
        }

        /// <summary>의문의 내용: 제시된 자료가 말하는 시각·장소를 짚어 그 근거를 묻는다.</summary>
        private string QuestionText(string clueId)
        {
            var m = PlaytestTexts.FindMaterial(S, clueId);
            string about = m != null && m.AboutRoomId != null
                ? $"{PlaytestTexts.Clock(m.AboutMinute)}에 {PlaytestTexts.Room(m.AboutRoomId)}이라는 부분"
                : "그 내용";
            return $"\"'{Title(clueId)}' — {about}이 정말 맞습니까? 그걸 뒷받침할 다른 자료가 있나요?\"";
        }

        /// <summary>
        /// 플레이어가 차례를 넘긴 뒤 다른 참가자의 카드 제시·넘김 결과를 보여 준다(!).
        /// 카드 선택·판정은 GameSession.TryParticipantCardPlay에서 처리하며 이 메서드는 결과만 표시한다.
        /// </summary>
        private List<(string, string)> TurnStatements()
        {
            var s = S;
            var pages = new List<(string, string)>();
            var reactionPages = new List<(string, string)>();
            var suspects = PlaytestTexts.AllContractNpcIds(s);
            var statements = new List<(string SpeakerId, string Line, string Mark)>();

            // 참가자별로 발언을 먼저 구성한 뒤, 같은 문장은 한 번만 표시한다.
            var plays = s.LastParticipantPlays.Where(p => p.MaterialId != null).ToList();
            foreach (var p in plays)
            {
                string target = p.TargetId == s.PlayerId ? "탐정" : PlaytestTexts.TempName(s, p.TargetId);
                // 수용 인원은 발언 문장과 분리한다. 같은 내용의 발언을 화자별로 한 번만 묶기 위해서다.
                string line = $"\"{target}에 관해 제가 아는 게 있습니다. '{Title(p.MaterialId)}' — {PlaytestTexts.MaterialBody(s, p.MaterialId)}\"";
                statements.Add((p.PresenterId, line, "  !"));

                // 카드마다 판정자의 실제 수용·거절 반응을 발언으로 표시한다.
                var reactions = p.Judgements
                    .Where(j => j.Participated && !(j.RaisesQuestion && !j.LieDetected))
                    .Select(j =>
                    {
                        string mark = j.LieDetected ? "  ?" : "  !";
                        string reaction = j.LieDetected
                            ? $"\"지금 그 말, 제가 알고 있는 것과 다르군요. '{Title(p.MaterialId)}'의 내용을 바꿔 말하고 있지 않습니까?\""
                            : j.Accepts
                                ? $"\"'{Title(p.MaterialId)}'라… 그렇다면 납득이 갑니다.\""
                                : $"\"'{Title(p.MaterialId)}'만으로는 받아들일 수 없습니다.\"";
                        return (SpeakerId: j.JudgeId, Line: reaction, Mark: mark);
                    });
                reactionPages.AddRange(GroupRepeatedStatements(reactions, JudgeName));
            }

            foreach (var id in s.MeetingFlow.ParticipantIds.Where(p => p != s.PlayerId && plays.All(x => x.PresenterId != p)))
            {
                var target = suspects.Where(x => x != id).OrderByDescending(x => s.Opinions.Get(id, x)).FirstOrDefault();
                if (target == null) continue;
                float score = s.Opinions.Get(id, target);
                string name = PlaytestTexts.TempName(s, target);
                string line = score switch
                {
                    < 20 => $"\"{name} 씨의 설명은 대체로 믿을 만해 보입니다.\"",
                    < 40 => $"\"{name} 씨 말에 조금 걸리는 데가 있긴 합니다만…\"",
                    < 60 => $"\"아직 판단하기 이릅니다. {name} 씨에 대해서는 더 확인이 필요합니다.\"",
                    < 80 => $"\"{name} 씨의 설명에는 모순이 있어요. 그때 정확히 어디 있었습니까?\"",
                    _ => $"\"{name} 씨, 당신이 한 일 아닙니까?\""
                };
                statements.Add((id, line, "  !"));
            }

            // 먼저 발언을 묶어 보여 주고, 그 다음 각 카드에 대한 수용·거절 반응을 보여 준다.
            pages.AddRange(GroupRepeatedStatements(statements, JudgeName));
            pages.AddRange(reactionPages);
            return pages;
        }

        private string Title(string clueId)
        {
            var m = PlaytestTexts.FindMaterial(S, clueId);
            return m?.Title ?? PlaytestTexts.MaterialTitle(S, clueId);
        }

        private void ProposeConclusion()
        {
            var s = S;
            var result = s.ProposeConclusion(_accused);
            _message = $"결론 판정: 찬성 {result.AcceptCount} · 반대 {result.RejectCount} → {OutcomeName(result.Outcome)}";
            _g.Log(_message);
            if (s.State.CurrentPhase != GamePhase.Meeting) { Ui.Clear(_g.WindowLayer); _g.Stage?.Hide(); _g.AfterStateChange(); return; }
            _g.SaveCheckpoint();
            Rebuild();
            _g.ShowMeetingResult("회의 결론", $"찬성 {result.AcceptCount} · 반대 {result.RejectCount}\n{OutcomeName(result.Outcome)}");
        }

        private void Do(GameActionResult result)
        {
            _message = result.Success ? "" : PlaytestTexts.Failure(result.Failure);
            if (S.State.CurrentPhase != GamePhase.Meeting || S.IsGameOver)
            {
                Ui.Clear(_g.WindowLayer);
                _g.Stage?.Hide();
                _g.AfterStateChange();
                return;
            }
            if (result.Success) _g.SaveCheckpoint();
            _g.RefreshHud();
            Rebuild();
        }

        /// <summary>TEST_TEMP: 같은 사건 시점·장소를 다루는 다른 사실 자료를 보고서에 보유하고 있으면 근거가 있다고 본다.</summary>
        private bool HasSupport(string clueId)
        {
            var s = S;
            var m = PlaytestTexts.FindMaterial(s, clueId);
            if (m == null) return false;
            return s.Clues.GetAllClueIds(s.CurrentContract.ContractId).Any(other =>
            {
                if (other == clueId) return false;
                var o = PlaytestTexts.FindMaterial(s, other);
                return o != null && !o.IsFalseOrFabricated && o.AboutMinute == m.AboutMinute && o.AboutRoomId == m.AboutRoomId;
            });
        }

        private string JudgeName(string id) => PoliceRoster.AllPoliceIds.Contains(id) ? PlaytestTexts.PoliceName(id) : PlaytestTexts.TempName(S, id);

        private static string Shorten(string s, int n) => s.Length > n ? s.Substring(0, n) + "…" : s;

        private static string OutcomeName(ConclusionOutcome o) => o switch
        {
            ConclusionOutcome.Adopted => "채택(공식 결론 확정)",
            ConclusionOutcome.NeedsVerification => "과반 미달 — 추가 검증 필요",
            ConclusionOutcome.Unsolved => "미제",
            _ => o.ToString()
        };

    }
}
