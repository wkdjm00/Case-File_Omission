using System;
using System.Collections.Generic;
using System.Linq;
using CaseFileOmission.Contracts;
using CaseFileOmission.ContractContent;
using CaseFileOmission.Core;
using CaseFileOmission.Evidence;
using CaseFileOmission.Endings;
using CaseFileOmission.Game;
using CaseFileOmission.MainCase;
using CaseFileOmission.Meeting;
using CaseFileOmission.NPC;
using CaseFileOmission.Police;
using NUnit.Framework;

namespace CaseFileOmission.Tests
{
    public class GameSessionTests
    {
        private static GameSession NewSession(int seed = 7) =>
            new GameSession(new GameSessionConfig { Random = new Random(seed) });

        private static GameSession StartContract(int seed = 7)
        {
            var session = NewSession(seed);
            session.StartNewGame();
            session.CompletePrologue();
            session.OfferContract();
            Assert.IsTrue(session.AcceptContract().Success);
            return session;
        }

        [Test]
        public void GetCaseBoard_IsSharedAndAvailableBeforeAnyContract()
        {
            var session = NewSession();

            var first = session.GetCaseBoard();
            var second = session.GetCaseBoard();

            Assert.IsNull(session.CurrentContract);
            Assert.AreEqual(GameSession.MainCaseContractId, first.ContractId);
            Assert.AreSame(first, second, "메인사건 보드는 의뢰 수락 여부와 무관하게 같은 보드 상태를 사용한다.");
        }

        private static Dictionary<string, bool> AllVotes(GameSession s, bool accept) =>
            s.MeetingFlow.ParticipantIds.Where(id => id != s.PlayerId).ToDictionary(id => id, _ => accept);

        [Test]
        public void AcceptedFalseMaterial_RecordsBelievesFalseWithAcquisitionSource()
        {
            var s = StartContract(seed: 61);
            Assert.IsTrue(s.PassTime(s.State.RemainingTimeSlots).Success);
            var receiver = s.Npcs.GetByContract(s.CurrentContract.ContractId)
                .First(n => n.IsAlive && s.Occupancy.HasPosition(n.NpcId));
            s.Relationships.SetSuspicion(receiver.NpcId, s.PlayerId, 0f);

            var falseMaterial = new EvidenceMaterial
            {
                MaterialId = "test-false-card",
                ContractId = s.CurrentContract.ContractId,
                Format = ClueFormat.Testimony,
                TruthStatus = ClueTruthStatus.False,
                SourceNpcId = s.CurrentContract.Truth.PerpetratorId,
                Acquisition = MaterialAcquisition.TalkToNpc,
                Title = "테스트용 거짓 진술",
                Content = "검증되지 않은 거짓 주장",
                StatedInfoIds = { "test-false-claim" }
            };
            s.Materials.Add(falseMaterial);
            s.Clues.Discover(falseMaterial.ToClueDefinition());
            s.Clues.PickUpByPlayer(falseMaterial.MaterialId);

            Assert.IsTrue(s.StartMeeting(new[] { falseMaterial.MaterialId }).Success);
            var result = s.PresentCard(falseMaterial.MaterialId, CardManipulation.None, lying: false, hasSupportingEvidence: false);
            Assert.IsTrue(result.Success);
            Assert.IsTrue(s.LastCardResolution.Judgements.Any(j => j.JudgeId == receiver.NpcId && j.Accepts));

            var record = receiver.InfoHistory.LastOrDefault(r => r.InfoId == "test-false-claim");
            Assert.IsNotNull(record, "NPC가 거짓 자료를 수용하면 정보 이력이 남아야 한다.");
            Assert.AreEqual(NpcInformationState.BelievesFalse, record.State);
            Assert.AreEqual(NpcInfoAcquisitionMethod.Dialogue, record.Method);
            Assert.AreEqual(falseMaterial.MaterialId, record.SourceEvidenceId);
            Assert.AreEqual(s.PlayerId, record.SourcePersonId);
            Assert.IsTrue(record.Minute.HasValue);
            Assert.IsTrue(record.SourceEventId.StartsWith("npc-accepted-belief:", StringComparison.Ordinal));
        }

        [Test]
        public void AcceptedFalseMaterial_AfterSuccessfulVerification_RecordsBelievesFalse()
        {
            var s = StartContract(seed: 62);
            Assert.IsTrue(s.PassTime(s.State.RemainingTimeSlots).Success);
            var receiver = s.Npcs.GetByContract(s.CurrentContract.ContractId)
                .First(n => n.IsAlive && s.Occupancy.HasPosition(n.NpcId));

            var falseMaterial = new EvidenceMaterial
            {
                MaterialId = "test-false-card-verified",
                ContractId = s.CurrentContract.ContractId,
                Format = ClueFormat.Testimony,
                TruthStatus = ClueTruthStatus.False,
                SourceNpcId = s.CurrentContract.Truth.PerpetratorId,
                Acquisition = MaterialAcquisition.TalkToNpc,
                Title = "검증 뒤 수용되는 테스트용 거짓 진술",
                Content = "검증 뒤 수용되는 거짓 주장",
                StatedInfoIds = { "test-false-claim-verified" }
            };
            s.Materials.Add(falseMaterial);
            s.Clues.Discover(falseMaterial.ToClueDefinition());
            s.Clues.PickUpByPlayer(falseMaterial.MaterialId);
            Assert.IsTrue(s.StartMeeting(new[] { falseMaterial.MaterialId }).Success);

            s.Relationships.SetSuspicion(receiver.NpcId, s.PlayerId, 100f);
            Assert.IsTrue(s.PresentCard(falseMaterial.MaterialId, CardManipulation.None, lying: false, hasSupportingEvidence: false).Success);
            var question = s.LastCardResolution.OpenedQuestions.First(q => q.JudgeId == receiver.NpcId);
            Assert.IsNull(receiver.InfoHistory.LastOrDefault(r => r.InfoId == "test-false-claim-verified"),
                "의문을 제기한 직후에는 잘못된 믿음을 기록하지 않는다.");

            Assert.IsTrue(s.RespondToQuestion(question.QuestionId, success: true).Success);
            var record = receiver.InfoHistory.LastOrDefault(r => r.InfoId == "test-false-claim-verified");
            Assert.IsNotNull(record);
            Assert.AreEqual(NpcInformationState.BelievesFalse, record.State);
            Assert.AreEqual(falseMaterial.MaterialId, record.SourceEvidenceId);
        }

        [Test]
        public void NpcReportsFirsthandInformationToHandlerPoliceOnlyOnce()
        {
            var s = StartContract(seed: 71);
            // 신고 후보는 가장 이른 직접 목격 사실 하나만 나오므로, 이미 직접 본 사실(예: 최초 발견)이 없는 인물로 시험한다.
            var reporter = s.Npcs.GetByContract(s.CurrentContract.ContractId)
                .First(n => n.IsAlive && n.NpcId != s.CurrentContract.Truth.PerpetratorId && s.Occupancy.HasPosition(n.NpcId)
                    && !n.InfoHistory.Any(r => r != null && r.State == NpcInformationState.KnowsFact
                        && r.SourceEventId != null && n.WitnessedEventIds.Contains(r.SourceEventId)));
            string room = s.PlayerRoom;
            s.Occupancy.PlaceAt(reporter.NpcId, room);
            s.Occupancy.PlaceAt(s.HandlerPoliceId, room);
            const string infoId = "test-firsthand-report-fact";
            const string sourceEventId = "test-firsthand-report-event";
            reporter.MarkWitnessed(sourceEventId);
            reporter.LearnInfo(infoId, NpcJudgement.Believe, new NpcInfoRecord
            {
                State = NpcInformationState.KnowsFact,
                Method = NpcInfoAcquisitionMethod.DirectObservation,
                Minute = s.Campaign.NpcMinute,
                SourceEventId = sourceEventId
            });

            var source = new NpcInteractionBehaviorSource(s);
            var candidate = source.GetCandidates(reporter, room, s.Campaign.NpcMinute)
                .FirstOrDefault(x => x.Kind == NpcBehaviorKind.Report && x.InfoId == infoId);
            Assert.IsNotNull(candidate, "직접 목격한 사실은 담당 경찰과 같은 방에서 신고 후보가 된다.");

            candidate.Execute();

            Assert.IsTrue(s.HasNpcReportedInfo(reporter.NpcId, infoId));
            var report = s.Materials.Single(m => m.MaterialId.StartsWith("npc-report-material:", StringComparison.Ordinal)
                && m.StatedInfoIds.Contains(infoId));
            Assert.AreEqual(reporter.NpcId, report.SourceNpcId);
            Assert.IsTrue(s.Capacity.GetHeldClues(s.HandlerPoliceId).Contains(report.MaterialId));
            Assert.IsFalse(s.Clues.Exists(report.MaterialId), "경찰에 한 신고 자료를 플레이어에게 자동 지급하지 않는다.");
            Assert.IsFalse(s.ReportNpcInfoToPolice(reporter.NpcId, infoId, room, s.Campaign.NpcMinute),
                "같은 NPC·정보의 신고는 한 번만 처리한다.");
        }

        [Test]
        public void NpcDoesNotAutomaticallyReportTransferredRumorToPolice()
        {
            var s = StartContract(seed: 72);
            var reporter = s.Npcs.GetByContract(s.CurrentContract.ContractId)
                .First(n => n.IsAlive && s.Occupancy.HasPosition(n.NpcId));
            string room = s.PlayerRoom;
            s.Occupancy.PlaceAt(reporter.NpcId, room);
            s.Occupancy.PlaceAt(s.HandlerPoliceId, room);
            const string infoId = "test-transferred-rumor";
            reporter.LearnInfo(infoId, NpcJudgement.Believe, new NpcInfoRecord
            {
                State = NpcInformationState.BelievesTrue,
                Method = NpcInfoAcquisitionMethod.NpcTransfer,
                Minute = s.Campaign.NpcMinute,
                SourceEventId = "rumor-source-event",
                SourcePersonId = s.Npcs.GetByContract(s.CurrentContract.ContractId)
                    .First(n => n.NpcId != reporter.NpcId).NpcId
            });

            var candidates = new NpcInteractionBehaviorSource(s)
                .GetCandidates(reporter, room, s.Campaign.NpcMinute);
            Assert.IsFalse(candidates.Any(x => x.Kind == NpcBehaviorKind.Report && x.InfoId == infoId),
                "NPC 간 전달로 들은 믿음은 직접 목격한 사실로 바꾸어 신고하지 않는다.");
        }

        [Test]
        public void PoliceDiscoversNewBodyDuringInvestigation_AndAddsItToPoliceEvidence()
        {
            var s = StartContract(seed: 73);
            var target = s.Npcs.GetByContract(s.CurrentContract.ContractId)
                .First(n => n.IsAlive
                    && n.NpcId != s.CurrentContract.Truth.PerpetratorId
                    && n.NpcId != s.CurrentContract.Truth.VictimId
                    && s.Occupancy.HasPosition(n.NpcId));
            string policeRoom = s.Occupancy.GetRoom(s.HandlerPoliceId);
            s.Occupancy.PlaceAt(target.NpcId, policeRoom);
            target.MarkDeceased();
            s.Campaign.LaterVictimIds.Add(target.NpcId);

            Assert.IsTrue(s.PassTime(1).Success);

            var body = s.Materials.SingleOrDefault(m => m.IsBody && m.SubjectNpcId == target.NpcId);
            Assert.IsNotNull(body, "조사 중 사망한 인물에는 별도 시신 자료가 생긴다.");
            Assert.AreEqual(policeRoom, body.RoomId);
            Assert.IsTrue(s.GetInvestigationObjects().Any(o => o.ObjectId == body.ObjectId),
                "동적으로 생성된 시신도 플레이어의 조사 대상 목록에 들어간다.");
            Assert.IsTrue(s.Campaign.PoliceInspectedObjectIds.Contains(body.ObjectId));
            Assert.IsTrue(s.Capacity.GetHeldClues(s.HandlerPoliceId).Contains(body.MaterialId));
            Assert.IsTrue(s.State.EventLog.GetOrdered().Any(e =>
                e.EventId == $"police-found-body:{s.CurrentContract.ContractId}:{target.NpcId}"));
            Assert.IsFalse(s.Clues.Exists(body.MaterialId), "경찰의 시신 발견만으로 플레이어가 단서를 자동 획득하지 않는다.");

            var json = SaveLoad.SaveGameService.ToJson(s.CaptureSave());
            var loaded = GameSession.Load(
                SaveLoad.SaveGameService.FromJson(json),
                new GameSessionConfig { Random = new Random(74) });
            var restoredBody = loaded.Materials.Single(m => m.MaterialId == body.MaterialId);
            Assert.IsTrue(restoredBody.IsBody, "시신 자료의 종류는 저장/복원 뒤에도 유지된다.");
            Assert.IsTrue(loaded.GetInvestigationObjects().Any(o => o.ObjectId == restoredBody.ObjectId),
                "불러온 뒤에도 시신은 플레이어의 조사 대상으로 남는다.");
            Assert.IsTrue(loaded.Capacity.GetHeldClues(loaded.HandlerPoliceId).Contains(restoredBody.MaterialId),
                "경찰이 직접 확보한 시신 자료도 저장/복원된다.");
        }

        [Test]
        public void NewGame_GivesDiaryAtStart_AndDeathReportAfterPrologue()
        {
            var s = NewSession();
            s.StartNewGame();
            Assert.IsTrue(s.MainCase.HasAcquired(MainCaseClueNames.NieceDiary));
            Assert.IsFalse(s.MainCase.HasAcquired(MainCaseClueNames.NieceDeathReport));

            s.CompletePrologue();
            Assert.IsTrue(s.MainCase.HasAcquired(MainCaseClueNames.NieceDeathReport));
        }

        [Test]
        public void Offer_RevealsCondition_Accept_LocksConditionAndAssignsOneHandler()
        {
            var s = NewSession();
            var offer = s.OfferContract();
            Assert.AreEqual(GamePhase.Idle, s.State.CurrentPhase);
            Assert.AreSame(offer, s.OfferContract(), "수락 전에는 같은 제안을 유지한다.");

            Assert.IsTrue(s.AcceptContract().Success);

            Assert.AreEqual(GamePhase.Investigation, s.State.CurrentPhase);
            Assert.IsTrue(s.CurrentContract.OrgCondition.IsLocked);
            CollectionAssert.Contains(PoliceRoster.AllPoliceIds.ToList(), s.HandlerPoliceId);
            Assert.AreEqual(GameStateController.TimeSlotsPerBlock, s.State.RemainingTimeSlots);
            Assert.Throws<InvalidOperationException>(() => s.CurrentContract.OrgCondition.Type = OrganizationConditionType.KeepUnsolved);
        }

        [Test]
        public void Investigation_SpendsTimeSlots_AndBlockEndsWhenBudgetRunsOut()
        {
            var s = StartContract();
            // 플레이어는 현장에서 시작한다. 현장 흔적은 현장 방의 조사 오브젝트에 놓여 있다.
            string sceneObject = s.Materials.First(m => m.MaterialId.Contains("scene-trace")).ObjectId;
            var first = s.InvestigateObject(sceneObject);
            Assert.IsTrue(first.Success);
            Assert.AreEqual(28, s.State.RemainingTimeSlots, "새 대상 조사 1시간 = 4칸.");
            Assert.IsTrue(first.NewClueIds.Count > 0, "현장 조사로 현장 자료를 얻는다.");

            var again = s.InvestigateObject(sceneObject);
            Assert.AreEqual(24, s.State.RemainingTimeSlots);
            Assert.AreEqual(0, again.NewClueIds.Count, "이미 얻은 자료는 다시 얻지 않는다.");

            while (s.State.RemainingTimeSlots > 0)
                Assert.IsTrue(s.InvestigateRoom().Success);

            Assert.IsTrue(s.State.IsTimeBlockEnded);
            Assert.AreEqual(GameActionFailure.TimeBlockEnded, s.InvestigateRoom().Failure);

            Assert.IsTrue(s.AdvanceToNextTimeBlock().Success);
            Assert.AreEqual(TimeBlock.Evening, s.State.CurrentTimeBlock);
            Assert.AreEqual(32, s.State.RemainingTimeSlots);
        }

        [Test]
        public void MoveToUnconnectedRoom_Fails_WithoutSpendingTime()
        {
            var s = StartContract();
            string far = s.Rooms.AllRoomIds.First(r => r != s.PlayerRoom && !s.Rooms.AreConnected(s.PlayerRoom, r));

            Assert.AreEqual(GameActionFailure.RoomNotConnected, s.MovePlayer(far).Failure);
            Assert.AreEqual(32, s.State.RemainingTimeSlots);
        }

        [Test]
        public void FullContract_MeetingConclusionAdopted_SettlesAndReturnsToIdle()
        {
            var s = StartContract();
            s.InvestigateRoom();
            Assert.IsTrue(s.EndInvestigationEarly().Success);
            Assert.IsTrue(s.StartMeeting().Success);
            Assert.AreEqual(GamePhase.Meeting, s.State.CurrentPhase);
            Assert.LessOrEqual(s.MeetingFlow.PlayerHand.Count, 5);

            var contract = s.CurrentContract;
            float trustBefore = s.Organization.Trust;
            var result = s.ProposeConclusion(contract.Truth.PerpetratorId, AllVotes(s, true));

            Assert.AreEqual(ConclusionOutcome.Adopted, result.Outcome);
            Assert.AreEqual(GamePhase.Idle, s.State.CurrentPhase);
            Assert.IsNull(s.CurrentContract);
            Assert.AreSame(contract, s.LastContract);
            Assert.IsTrue(contract.OfficialConclusion.IsFinalized);
            Assert.AreEqual(ContractOutcome.Resolved, contract.OfficialConclusion.Outcome);
            Assert.AreEqual(1, s.MainCase.CompletedContractCount);
            if (!contract.OrgCondition.HasCondition)
                Assert.AreEqual(trustBefore, s.Organization.Trust, "조건 없는 의뢰는 신뢰도 변화가 없다.");
            else
                Assert.IsTrue(contract.OrgCondition.Achieved.HasValue, "조건이 있으면 종료 시 자동 판정한다.");
        }

        [Test]
        public void PassTime_AdvancesBudgetAndNpcClock_WithoutOtherActions()
        {
            var s = StartContract();
            string room = s.PlayerRoom;
            int minute = s.Campaign.NpcMinute;
            int clues = s.Clues.GetHeldByPlayerClueIds(s.CurrentContract.ContractId).Count;

            Assert.IsTrue(s.PassTime(3).Success);

            Assert.AreEqual(29, s.State.RemainingTimeSlots);
            Assert.AreEqual(minute + 3 * GameSession.NpcMinutesPerTimeSlot, s.Campaign.NpcMinute);
            Assert.AreEqual(room, s.PlayerRoom, "시간 보내기 동안 플레이어는 제자리에 머문다.");
            Assert.AreEqual(clues, s.Clues.GetHeldByPlayerClueIds(s.CurrentContract.ContractId).Count, "조사를 자동 실행하지 않는다.");

            Assert.AreEqual(GameActionFailure.NotEnoughTime, s.PassTime(30).Failure, "남은 예산보다 긴 시간은 거부한다.");
            Assert.AreEqual(29, s.State.RemainingTimeSlots);
            Assert.AreEqual(GameActionFailure.InvalidInput, s.PassTime(0).Failure);

            Assert.IsTrue(s.PassTime(29).Success);
            Assert.IsTrue(s.State.IsTimeBlockEnded);
        }

        [Test]
        public void ReadDocument_FirstReadCostsOneHour_RereadIsFree_AndReadIdPersists()
        {
            var s = StartContract(seed: 31);
            int startingBudget = s.State.RemainingTimeSlots;
            int startingMinute = s.Campaign.NpcMinute;

            var first = s.ReadDocument("DOC-test-read-once");
            Assert.IsTrue(first.Success);
            Assert.AreEqual(GameSession.ReadDocumentCost, first.TimeSpent);
            Assert.AreEqual(startingBudget - GameSession.ReadDocumentCost, s.State.RemainingTimeSlots);
            Assert.AreEqual(startingMinute + GameSession.ReadDocumentCost * GameSession.NpcMinutesPerTimeSlot, s.Campaign.NpcMinute);

            int rereadBudget = s.State.RemainingTimeSlots;
            int rereadMinute = s.Campaign.NpcMinute;
            var reread = s.ReadDocument("DOC-test-read-once");
            Assert.IsTrue(reread.Success);
            Assert.AreEqual(0, reread.TimeSpent);
            Assert.AreEqual(rereadBudget, s.State.RemainingTimeSlots);
            Assert.AreEqual(rereadMinute, s.Campaign.NpcMinute);

            string json = SaveLoad.SaveGameService.ToJson(s.CaptureSave());
            var loaded = GameSession.Load(SaveLoad.SaveGameService.FromJson(json), new GameSessionConfig { Random = new Random(32) });
            int loadedBudget = loaded.State.RemainingTimeSlots;
            int loadedMinute = loaded.Campaign.NpcMinute;
            var rereadAfterLoad = loaded.ReadDocument("DOC-test-read-once");
            Assert.IsTrue(rereadAfterLoad.Success);
            Assert.AreEqual(0, rereadAfterLoad.TimeSpent);
            Assert.AreEqual(loadedBudget, loaded.State.RemainingTimeSlots);
            Assert.AreEqual(loadedMinute, loaded.Campaign.NpcMinute);
        }

        [Test]
        public void NpcInteractionSource_TimidNpcMovesToAdjacentRoomWhenSharingPlayerRoom()
        {
            var s = StartContract(seed: 41);
            // 프롤로그 뒤 의뢰는 살인이라 첫 인물이 숨진 피해자일 수 있다 — 살아 있는 인물로 시험한다.
            var npc = s.Npcs.GetByContract(s.CurrentContract.ContractId).First(n => n.IsAlive);
            npc.Personality = NpcPersonality.Timid;
            string sharedRoom = s.PlayerRoom;
            s.Occupancy.PlaceAt(npc.NpcId, sharedRoom);

            Assert.IsTrue(s.Rooms.GetAdjacentRooms(sharedRoom).Count > 0);
            Assert.IsTrue(s.PassTime(1).Success);

            string newRoom = s.Occupancy.GetRoom(npc.NpcId);
            Assert.AreNotEqual(sharedRoom, newRoom);
            Assert.IsTrue(s.Rooms.AreConnected(sharedRoom, newRoom), "회피는 인접한 방으로 한 칸 이동해야 한다.");
        }

        [Test]
        public void NpcInteractionSource_QuestionUsesRespondersKnownInfoAndRecordsExchange()
        {
            var s = StartContract(seed: 43);
            var npcs = s.Npcs.GetByContract(s.CurrentContract.ContractId).Where(n => n.IsAlive).Take(2).ToList();
            var asker = npcs[0];
            var responder = npcs[1];
            asker.KnownInfoIds.Clear();
            asker.Beliefs.Clear();
            responder.KnownInfoIds.Clear();
            responder.Beliefs.Clear();
            responder.LearnInfo("question-fact", NpcJudgement.Believe);
            string room = s.PlayerRoom;
            s.Occupancy.PlaceAt(asker.NpcId, room);
            s.Occupancy.PlaceAt(responder.NpcId, room);

            var source = new NpcInteractionBehaviorSource(s);
            var candidate = source.GetCandidates(asker, room, s.Campaign.NpcMinute)
                .FirstOrDefault(c => c.Kind == NpcBehaviorKind.Question && c.TargetId == responder.NpcId && c.InfoId == "question-fact");
            Assert.IsNotNull(candidate, "같은 방의 상대가 알고 있지만 질문자가 모르는 사실은 질문 후보가 되어야 한다.");

            candidate.Execute();

            Assert.IsTrue(s.RecentExchanges.Any(e => e.SpeakerId == responder.NpcId && e.ListenerId == asker.NpcId && e.InfoId == "question-fact"));
        }

        [Test]
        public void StartMeeting_WithChosenHand_UsesExactlyTheChosenCards_AndRejectsUnheldOnes()
        {
            var s = StartContract();
            // 조사가 실패해 시간이 흐르지 않으면(의뢰가 도중에 끝난 경우 등) 무한 반복하지 않도록 횟수를 제한한다.
            for (int guard = 0; !s.State.IsTimeBlockEnded; guard++)
            {
                Assert.Less(guard, 200, "시간대가 끝나지 않는다: " + s.State.CurrentPhase);
                Assume.That(s.CurrentContract, Is.Not.Null, "조사 중 의뢰가 끝났다.");
                foreach (var npc in s.Npcs.GetByContract(s.CurrentContract.ContractId).Where(n => n.IsAlive).ToList())
                    if (!s.State.IsTimeBlockEnded && s.Occupancy.HasPosition(npc.NpcId) && s.Occupancy.GetRoom(npc.NpcId) == s.PlayerRoom)
                        s.TalkTo(npc.NpcId);
                if (!s.State.IsTimeBlockEnded) s.InvestigateRoom();
            }
            var held = s.Clues.GetHeldByPlayerClueIds(s.CurrentContract.ContractId).ToList();
            Assume.That(held.Count, Is.GreaterThan(0));

            Assert.AreEqual(GameActionFailure.InvalidInput, s.StartMeeting(new[] { "not-held" }).Failure);
            Assert.AreEqual(GamePhase.Investigation, s.State.CurrentPhase, "잘못된 선택이면 회의를 열지 않는다.");

            var chosen = held.Take(5).ToList();
            Assert.IsTrue(s.StartMeeting(chosen).Success);
            CollectionAssert.AreEquivalent(chosen, s.MeetingFlow.PlayerHand);
            CollectionAssert.AreEquivalent(held.Skip(5), s.MeetingFlow.PlayerReserve);

            string first = chosen[0];
            Assert.IsTrue(s.PresentCard(first, CardManipulation.None, false, false).Success);
            CollectionAssert.DoesNotContain(s.MeetingFlow.PlayerHand, first, "제시한 카드는 손패에서 소진된다.");
            Assert.AreEqual(chosen.Count - 1, s.MeetingFlow.PlayerHand.Count, "제시한 카드는 보충하지 않는다.");
        }

        [Test]
        public void MeetingWithoutMajority_AfterTwoVerifications_EndsUnsolved()
        {
            var s = StartContract();
            s.EndInvestigationEarly();
            s.StartMeeting();
            var contract = s.CurrentContract;

            Assert.AreEqual(ConclusionOutcome.NeedsVerification, s.ProposeConclusion("x", AllVotes(s, false)).Outcome);
            Assert.AreEqual(ConclusionOutcome.NeedsVerification, s.ProposeConclusion("x", AllVotes(s, false)).Outcome);
            Assert.AreEqual(ConclusionOutcome.Unsolved, s.ProposeConclusion("x", AllVotes(s, false)).Outcome);

            Assert.AreEqual(ContractOutcome.Unsolved, contract.OfficialConclusion.Outcome);
            Assert.AreEqual(GamePhase.Idle, s.State.CurrentPhase);
        }

        [Test]
        public void LeaveMeeting_ReturnsToInvestigation_InNextTimeBlock()
        {
            var s = StartContract();
            s.EndInvestigationEarly();
            s.StartMeeting();

            Assert.IsTrue(s.LeaveMeeting().Success);

            Assert.AreEqual(GamePhase.Investigation, s.State.CurrentPhase);
            Assert.AreEqual(TimeBlock.Evening, s.State.CurrentTimeBlock);
            Assert.AreEqual(32, s.State.RemainingTimeSlots);
        }

        [Test]
        public void SkippingTurnWithoutCards_RaisesHandlerSuspicion()
        {
            var s = StartContract();
            s.EndInvestigationEarly();
            s.StartMeeting();
            string handler = s.HandlerPoliceId;
            float before = s.PoliceSuspicion.GetSuspicion(handler, s.PlayerId);

            Assert.IsTrue(s.EndPlayerTurn().Success);

            Assert.AreEqual(before + 5f, s.PoliceSuspicion.GetSuspicion(handler, s.PlayerId), 0.001f, "첫 차례 넘기기 +5.");
            Assert.AreEqual(s.PlayerId, s.MeetingFlow.CurrentTurnId);
        }

        [Test]
        public void AbandonContract_CostsTwoTrust()
        {
            var s = StartContract();
            Assert.IsTrue(s.AbandonContract().Success);
            Assert.AreEqual(38f, s.Organization.Trust);
            Assert.AreEqual(GamePhase.Idle, s.State.CurrentPhase);
        }

        [Test]
        public void KillingHandlerPolice_EndsContract_AsHandlerDeceased()
        {
            var s = StartContract(seed: 3);
            string handler = s.HandlerPoliceId;
            var contract = s.CurrentContract;

            // 총기 대신 뒤에서 몰래 처치(AttemptAssassination). 같은 방에 있어야 시도할 수 있다.
            for (int i = 0; i < 3 && s.CurrentContract != null && s.PoliceLife.IsAlive(handler); i++)
            {
                s.Occupancy.PlaceAt(handler, s.PlayerRoom);
                s.AttemptAssassination(handler);
            }

            Assume.That(s.PoliceLife.IsAlive(handler), Is.False, "이 시드에서는 3번 안에 성공해야 한다.");
            Assert.AreEqual(ContractOutcome.HandlerPoliceDeceased, contract.OfficialConclusion.Outcome);
            Assert.AreEqual(GamePhase.Idle, s.State.CurrentPhase);
            // 07 2026-11-13: 사망 시점에는 전원 +5, 추가 +10은 다음 의뢰에서 대기열로 배정된 담당에게 적용한다.
            Assert.IsTrue(s.Campaign.PendingHandlerDeathBonus);
            foreach (var id in Police.PoliceRoster.AllPoliceIds.Where(s.PoliceLife.IsAlive))
                Assert.AreEqual(5f, s.PoliceSuspicion.GetSuspicion(id, s.PlayerId), 0.001f);

            s.OfferContract();
            Assert.IsTrue(s.AcceptContract().Success);
            Assert.AreNotEqual(handler, s.HandlerPoliceId);
            Assert.AreEqual(15f, s.PoliceSuspicion.GetSuspicion(s.HandlerPoliceId, s.PlayerId), 0.001f, "다음 담당 경찰은 +5 +10 = +15.");
            Assert.IsFalse(s.Campaign.PendingHandlerDeathBonus);
        }

        [Test]
        public void HandlerSuspicionAtMax_TriggersArrest_AndBlocksActions()
        {
            var s = StartContract();
            s.PoliceSuspicion.ApplyBatch(s.HandlerPoliceId, s.PlayerId, new[] { 100f });

            s.CheckEndings();

            Assert.IsTrue(s.IsGameOver);
            Assert.AreEqual(GameEndingType.Arrest, s.Endings.GameOverEnding);
            Assert.AreEqual(GameActionFailure.GameOver, s.InvestigateRoom().Failure);
        }

        [Test]
        public void SaveAndLoad_MidMeeting_RestoresTurnHandAndResolver()
        {
            var s = StartContract(seed: 19);
            Assert.IsTrue(s.EndInvestigationEarly().Success);
            Assert.IsTrue(s.StartMeeting().Success);
            var expectedTurn = s.MeetingFlow.CurrentTurnId;
            var expectedHand = s.MeetingFlow.PlayerHand.ToArray();
            var expectedReserve = s.MeetingFlow.PlayerReserve.ToArray();
            string json = SaveLoad.SaveGameService.ToJson(s.CaptureSave());

            var loaded = GameSession.Load(SaveLoad.SaveGameService.FromJson(json), new GameSessionConfig { Random = new Random(1) });

            Assert.AreEqual(GamePhase.Meeting, loaded.State.CurrentPhase);
            Assert.IsNotNull(loaded.Meeting);
            Assert.IsNotNull(loaded.MeetingFlow);
            Assert.IsNotNull(loaded.MeetingResolver);
            Assert.AreEqual(expectedTurn, loaded.MeetingFlow.CurrentTurnId);
            CollectionAssert.AreEqual(expectedHand, loaded.MeetingFlow.PlayerHand);
            CollectionAssert.AreEqual(expectedReserve, loaded.MeetingFlow.PlayerReserve);
            Assert.IsTrue(loaded.LeaveMeeting().Success);
            Assert.AreEqual(GamePhase.Investigation, loaded.State.CurrentPhase);
        }

        [Test]
        public void DirectToolEvidence_UsesExplicitMetadataAndSurvivesClueConversion()
        {
            var material = new CaseFileOmission.ContractContent.EvidenceMaterial
            {
                MaterialId = "case-mat-tool-evidence",
                ContractId = "case",
                Format = CaseFileOmission.Evidence.ClueFormat.PhysicalObject,
                IsDirectPerpetratorEvidence = true
            };

            var definition = material.ToClueDefinition();

            Assert.IsTrue(definition.IsDirectPerpetratorEvidence);
            Assert.IsFalse(definition.IdentifiesPerpetrator,
                "직접 증거와 가해자 식별 자료는 별도 성질이어야 한다.");
        }

        [Test]
        public void PersuasionCannotBeUnlockedByCallerSuppliedBooleans()
        {
            var s = StartContract(seed: 29);
            string culprit = s.CurrentContract.Truth.PerpetratorId;
            string room = s.Occupancy.GetRoom(culprit);
            if (s.PlayerRoom != room)
            {
                var path = s.Rooms.FindPath(s.PlayerRoom, room);
                Assert.IsNotNull(path);
                foreach (var next in path)
                    Assert.IsTrue(s.MovePlayer(next).Success);
            }
            int before = s.State.RemainingTimeSlots;

            var result = s.Persuade(culprit, playerKnowsActualCulprit: true,
                hasStrongSupportingEvidence: true, hasUnfavorableDirectEvidence: true);

            Assert.AreEqual(GameActionFailure.InvalidInput, result.Failure);
            Assert.AreEqual(before, s.State.RemainingTimeSlots);
            Assert.IsFalse(s.Campaign.PersuasionAttempted);
        }

        [Test]
        public void SaveAndLoad_MidInvestigation_RestoresContractCluesAndTime()
        {
            var s = StartContract();
            var found = s.InvestigateObject(s.Materials.First(m => m.MaterialId.Contains("scene-trace")).ObjectId).NewClueIds;
            var contract = s.CurrentContract;

            var json = SaveLoad.SaveGameService.ToJson(s.CaptureSave());
            var loaded = GameSession.Load(SaveLoad.SaveGameService.FromJson(json), new GameSessionConfig { Random = new Random(1) });

            Assert.AreEqual(GamePhase.Investigation, loaded.State.CurrentPhase);
            Assert.AreEqual(28, loaded.State.RemainingTimeSlots);
            Assert.AreEqual(s.WorldMinute, loaded.WorldMinute, "세계 시각도 복원한다.");
            Assert.AreEqual(s.BlockEndMinute, loaded.BlockEndMinute);
            Assert.IsNotNull(loaded.CurrentContract);
            Assert.AreEqual(contract.Truth.PerpetratorId, loaded.CurrentContract.Truth.PerpetratorId);
            Assert.AreEqual(contract.HandlerPoliceId, loaded.CurrentContract.HandlerPoliceId);
            Assert.AreEqual(contract.OrgCondition.Type, loaded.CurrentContract.OrgCondition.Type);
            Assert.IsTrue(loaded.CurrentContract.OrgCondition.IsLocked);
            foreach (var clueId in found)
                Assert.IsTrue(loaded.Clues.Exists(clueId));
            Assert.AreEqual(s.Materials.Count, loaded.Materials.Count, "아직 얻지 않은 자료도 되살아나야 한다.");
            Assert.AreEqual(s.PlayerRoom, loaded.PlayerRoom);

            Assert.IsTrue(loaded.InvestigateRoom().Success, "불러온 뒤에도 조사를 이어 갈 수 있다.");
        }

        [Test]
        public void SecondContract_AvoidsImmediateConditionRepeat_WhenAlternativeExists()
        {
            var s = StartContract(seed: 11);
            s.AbandonContract();
            var previous = s.Campaign.PreviousConditionType;

            var next = s.OfferContract().Contract;
            if (previous != OrganizationConditionType.None && next.OrgCondition.HasCondition)
                Assert.AreNotEqual(previous, next.OrgCondition.Type);
        }

        private static void CompleteFinalReportForTest(GameSession s)
        {
            var report = s.FinalReport.Report;
            for (int i = 0; i < report.Blanks.Count; i++)
                report.RestoreProgress(i, true, new string[0]);
        }

        [Test]
        public void PhysicalManipulation_LockedUntilMainFinalReportAndFirstMeeting()
        {
            // 사용자 확정(2026-11-10 C1): 메인 사건 최종 보고서(타자기) 완성 + 첫 회의 종료 이후부터.
            var s = StartContract();
            string clue = s.InvestigateRoom().NewClueIds.First();

            Assert.IsFalse(s.IsPhysicalManipulationUnlocked);
            Assert.AreEqual(Evidence.ManipulationOutcome.Locked, s.AttemptPhysicalManipulation(clue, Evidence.ManipulationType.Distort).Outcome);

            // 의뢰 보고서를 제출해도 풀리지 않는다.
            foreach (var section in Reports.ReportRequirementResolver.GetRequiredSections(s.CurrentContract))
                s.Report.LinkClue(section, clue);
            s.Report.SetClaimedNpcId(Reports.ReportSection.Perpetrator, s.CurrentContract.Truth.PerpetratorId);
            Assert.AreEqual(Reports.ReportSubmissionOutcome.Submitted, s.SubmitReport().Outcome);
            Assert.IsFalse(s.IsPhysicalManipulationUnlocked, "의뢰 보고서 제출은 조건이 아니다.");

            CompleteFinalReportForTest(s);
            Assert.IsFalse(s.IsPhysicalManipulationUnlocked, "첫 회의가 끝나기 전에는 잠겨 있다.");

            s.EndInvestigationEarly();
            s.StartMeeting();
            s.LeaveMeeting();
            Assert.IsTrue(s.IsPhysicalManipulationUnlocked);

            // 06 2026-11-11·12 확정: 보유한 물리적 증거 단서만, 성공 70% 고정(보정 없음).
            var held = s.Clues.GetHeldByPlayerClueIds(s.CurrentContract.ContractId);
            string nonPhysical = held.FirstOrDefault(id => s.Clues.GetDefinition(id).Format != Evidence.ClueFormat.PhysicalObject);
            if (nonPhysical != null)
                Assert.Throws<System.ArgumentException>(() => s.AttemptPhysicalManipulation(nonPhysical, Evidence.ManipulationType.Distort));
            string physical = held.FirstOrDefault(id => s.Clues.GetDefinition(id).Format == Evidence.ClueFormat.PhysicalObject);
            Assume.That(physical, Is.Not.Null, "이 시드에서 물리 증거를 얻지 못함");
            var result = s.AttemptPhysicalManipulation(physical, Evidence.ManipulationType.Distort);
            Assert.AreNotEqual(Evidence.ManipulationOutcome.Locked, result.Outcome);
            Assert.AreEqual(70f, result.ProbabilityUsed);
        }

        [Test]
        public void WrongConclusion_IsNotBlocked_AndBecomesOfficialConclusion()
        {
            // 사용자 확정(2026-11-10 C4): 진실과 다른 결론도 제출·채택될 수 있다.
            var s = StartContract();
            var contract = s.CurrentContract;
            string clue = s.InvestigateRoom().NewClueIds.First();
            string innocent = s.Npcs.GetByContract(contract.ContractId).First(n => n.NpcId != contract.Truth.PerpetratorId).NpcId;

            foreach (var section in Reports.ReportRequirementResolver.GetRequiredSections(contract))
                s.Report.LinkClue(section, clue);
            s.Report.SetClaimedNpcId(Reports.ReportSection.Perpetrator, innocent);
            Assert.AreEqual(Reports.ReportSubmissionOutcome.Submitted, s.SubmitReport().Outcome);

            s.EndInvestigationEarly();
            s.StartMeeting();
            var conclusion = s.ProposeConclusion(null, AllVotes(s, true));

            Assert.AreEqual(ConclusionOutcome.Adopted, conclusion.Outcome);
            Assert.AreEqual(innocent, contract.OfficialConclusion.OfficiallyAccusedNpcId);
            Assert.AreNotEqual(contract.Truth.PerpetratorId, contract.OfficialConclusion.OfficiallyAccusedNpcId, "실제 진실은 바뀌지 않는다.");
        }

        [TestCase(TimeBlock.Morning)]
        [TestCase(TimeBlock.Evening)]
        public void StartTimeBlock_FollowsContractData_NotIncidentTimeline(TimeBlock configured)
        {
            // 사용자 확정(2026-11-10 C5): 발견 시각으로 조사 시작 단계를 정하지 않는다.
            for (int seed = 0; seed < 10; seed++)
            {
                var config = ContractGenerationConfig.CreateDefault();
                config.DefaultStartTimeBlock = configured;
                var s = new GameSession(new GameSessionConfig { Random = new Random(seed), ContractConfig = config });
                var offer = s.OfferContract();
                s.AcceptContract();

                Assert.AreEqual(configured, s.State.CurrentTimeBlock);
                Assert.AreEqual(10, offer.Timeline.SlotMinutes, "사건 시간 정밀도는 10분 단위.");
            }
        }

        private static void ReachDesignerStage(GameSession s)
        {
            foreach (var clue in MainCaseClueNames.PersonalTruthClues
                         .Concat(MainCaseClueNames.SystemicTruthClues)
                         .Concat(MainCaseClueNames.PowerTruthClues)
                         .Concat(MainCaseClueNames.ExperimentTruthClues))
                s.MainCase.AcquireClue(clue);
            while (s.MainCase.TryAdvanceStage()) { }
            Assert.AreEqual(MainCaseTruthStage.DesignerTruth, s.MainCase.CurrentStage);
        }

        private static void MovePlayerTo(GameSession s, string room)
        {
            if (s.PlayerRoom == room)
                return;
            foreach (var step in s.Rooms.FindPath(s.PlayerRoom, room))
            {
                if (step != s.PlayerRoom)
                    Assert.IsTrue(s.MovePlayer(step).Success);
            }
            Assert.AreEqual(room, s.PlayerRoom);
        }

        [Test]
        public void RebelMemo_NotPlacedBeforeDesignerStage()
        {
            var s = StartContract();
            Assert.IsNull(s.Campaign.RebelMemoRoomId);
            Assert.IsNull(s.Campaign.RebelContactNpcId);
        }

        [Test]
        public void RebelMemo_PlacedInContactRoom_AcquiredByInvestigatingThatRoom()
        {
            var s = NewSession();
            ReachDesignerStage(s);
            s.OfferContract();
            s.AcceptContract();

            string contact = s.Campaign.RebelContactNpcId;
            string room = s.Campaign.RebelMemoRoomId;
            Assert.IsNotNull(contact);
            Assert.IsNotNull(room);
            var contactNpc = s.Npcs.Get(contact);
            Assert.AreNotEqual(NpcActualRole.Perpetrator, contactNpc.ActualRole, "가해자는 연락책으로 정하지 않는다.");
            Assert.IsFalse(s.Materials.Any(m => m.MaterialId == GameSession.RebelMemoClueId), "의뢰 보고서 근거 자료 목록에 넣지 않는다.");

            MovePlayerTo(s, room);
            var result = s.InvestigateRoom();

            CollectionAssert.Contains(result.NewMainCaseClues, MainCaseClueNames.RebelInternalCircularMemo);
            Assert.IsTrue(s.MainCase.HasAcquired(MainCaseClueNames.RebelInternalCircularMemo));
            Assert.AreEqual(MainCaseTruthStage.DesignerTruth, s.MainCase.CurrentStage, "필수 단서가 아니므로 단계는 그대로다.");
        }

        [Test]
        public void RebelMemo_NotObtainedByTalkingToContact()
        {
            // 연락책이 살아 있는(대화 가능한) 의뢰를 찾아, 그 방으로 이동해 대화만 한다.
            for (int seed = 0; seed < 50; seed++)
            {
                var s = NewSession(seed);
                ReachDesignerStage(s);
                s.OfferContract();
                s.AcceptContract();
                string contact = s.Campaign.RebelContactNpcId;
                if (contact == null || !s.Npcs.Get(contact).IsAlive || !s.Occupancy.HasPosition(contact))
                    continue;

                MovePlayerTo(s, s.Occupancy.GetRoom(contact));
                Assert.IsTrue(s.TalkTo(contact).Success);
                Assert.IsFalse(s.MainCase.HasAcquired(MainCaseClueNames.RebelInternalCircularMemo), "대화로는 얻지 않는다.");
                return;
            }

            Assert.Fail("50개 시드 안에 살아 있는 연락책이 있는 의뢰가 없다.");
        }

        [Test]
        public void RebelMemo_MissedThenReplacedNextContract_AndNotAfterAcquired()
        {
            var s = NewSession();
            ReachDesignerStage(s);
            s.OfferContract();
            s.AcceptContract();
            Assert.IsNotNull(s.Campaign.RebelMemoRoomId);

            s.AbandonContract();
            Assert.IsNull(s.Campaign.RebelMemoRoomId);

            s.OfferContract();
            s.AcceptContract();
            Assert.IsNotNull(s.Campaign.RebelMemoRoomId, "확보할 때까지 의뢰마다 다시 놓인다.");

            MovePlayerTo(s, s.Campaign.RebelMemoRoomId);
            s.InvestigateRoom();
            s.AbandonContract();

            s.OfferContract();
            s.AcceptContract();
            Assert.IsNull(s.Campaign.RebelMemoRoomId, "한 번 확보하면 다시 등장하지 않는다.");
        }

        [Test]
        public void RebelMemo_Placement_SurvivesSaveLoad()
        {
            var s = NewSession();
            ReachDesignerStage(s);
            s.OfferContract();
            s.AcceptContract();

            var json = SaveLoad.SaveGameService.ToJson(s.CaptureSave());
            var loaded = GameSession.Load(SaveLoad.SaveGameService.FromJson(json), new GameSessionConfig { Random = new Random(1) });

            Assert.AreEqual(s.Campaign.RebelContactNpcId, loaded.Campaign.RebelContactNpcId);
            Assert.AreEqual(s.Campaign.RebelMemoRoomId, loaded.Campaign.RebelMemoRoomId);
        }

        [Test]
        public void MainStoryEnding_ThenContractsContinue()
        {
            var s = NewSession();
            s.Endings.TryExecute(GameEndingType.BossHiddenEnding);

            s.OfferContract();
            Assert.IsTrue(s.AcceptContract().Success, "10 확정: 메인 서사 엔딩 뒤에도 의뢰가 계속된다.");
        }
    }
}
