using System;
using System.Linq;
using CaseFileOmission.Contracts;
using CaseFileOmission.ContractContent;
using CaseFileOmission.Evidence;
using CaseFileOmission.NPC;
using NUnit.Framework;

namespace CaseFileOmission.Tests
{
    public class ContractContentGeneratorTests
    {
        private static ContractInstance BuildBareContract(string id = "c1")
        {
            var contract = new ContractInstance(id)
            {
                PrimaryCrimeType = CrimeType.Murder,
                LocationCategory = LocationCategory.Indoor,
                Location = StubLocation.House
            };
            contract.Truth.TimelineEvents.Add("사건 발생");
            return contract;
        }

        [Test]
        public void CreateCast_AssignsPerpetratorVictimAndWitness()
        {
            var contract = BuildBareContract();
            var npcRegistry = new NpcRegistry();

            new ContractContentGenerator(new Random(1)).CreateCast(contract, npcRegistry);

            Assert.IsTrue(npcRegistry.Exists(contract.Truth.PerpetratorId));
            Assert.IsTrue(npcRegistry.Exists(contract.Truth.VictimId));
            // 04 2026-11-12: 참여 NPC 2~6명 — 가해자·피해자·최초 발견자·우연한 목격자 + 관계 설명용 사건 관계자 0~2명.
            Assert.That(npcRegistry.GetByContract("c1").Count, Is.InRange(4, 6));
            Assert.IsFalse(string.IsNullOrEmpty(contract.Truth.PrimaryMotive));
            Assert.IsFalse(string.IsNullOrEmpty(contract.Truth.MethodId), "방법은 04 고정 선택지에서 정한다");
            Assert.IsFalse(string.IsNullOrEmpty(contract.Truth.ToolId), "도구 없음(TOOL-00)도 선택지다");
        }

        [Test]
        public void Pipeline_DoesNotGrantAnyClueAutomatically()
        {
            // 04 확정: 현장에 없는 단서를 자동 지급하지 않는다 — 생성 결과는 단서 저장소를 건드리지 않는다.
            var pipeline = new ContractPipeline(ContractGenerationConfig.CreateDefault(), new Random(11));
            var generated = pipeline.Generate(() => "c1");
            var repository = new ClueRepository();

            Assert.AreEqual(0, repository.GetAllClueIds("c1").Count);
            Assert.IsTrue(generated.Materials.Count > 0, "조사로 얻을 자료는 생성되어 있어야 한다.");
        }

        [Test]
        public void Pipeline_WitnessDiscoversTheScene_AfterTheCoreIncident()
        {
            for (int seed = 0; seed < 20; seed++)
            {
                var generated = new ContractPipeline(ContractGenerationConfig.CreateDefault(), new Random(seed)).Generate(() => $"c{seed}");
                var witness = generated.Npcs.GetByContract(generated.Contract.ContractId)
                    .Single(n => n.ActualRole == NpcActualRole.Witness);
                var core = generated.Timeline.CoreIncident;
                var discovery = generated.Timeline.Discovery;

                Assert.IsFalse(generated.Timeline.HasGrant(witness.NpcId, core.InfoId));
                Assert.IsTrue(generated.Timeline.HasGrant(witness.NpcId, discovery.InfoId));
                Assert.IsTrue(discovery.ParticipantIds.Contains(witness.NpcId));
                Assert.AreNotEqual(core.RoomId, generated.Timeline.GetRoomAt(witness.NpcId, core.StartMinute));
            }
        }

        [Test]
        public void Pipeline_ProducesValidatedContract_WithBoundOrganizationTarget()
        {
            for (int seed = 0; seed < 40; seed++)
            {
                var generated = new ContractPipeline(ContractGenerationConfig.CreateDefault(), new Random(seed)).Generate(() => $"c{seed}");
                var contract = generated.Contract;

                Assert.IsTrue(new ContractValidator().Validate(contract).IsValid);
                var condition = contract.OrgCondition;
                if (condition.Type == OrganizationConditionType.RecoverBody || condition.Type == OrganizationConditionType.RecoverItem)
                    Assert.IsNotNull(generated.GetMaterial(condition.TargetId), "회수 대상은 실제로 생성된 자료여야 한다.");
                if (condition.Type == OrganizationConditionType.DesignateOfficialCulprit)
                    Assert.IsTrue(generated.Npcs.Exists(condition.TargetId));
                Assert.IsFalse(string.IsNullOrEmpty(contract.ExternalState.ReportedSummary));
            }
        }

        [Test]
        public void FalseAlibiChance_FollowsPersonalityTable()
        {
            Assert.AreEqual(0.70, EvidenceMaterialGenerator.FalseAlibiChance(NpcPersonality.FrequentLiar));
            Assert.AreEqual(0.60, EvidenceMaterialGenerator.FalseAlibiChance(NpcPersonality.Secretive));
            Assert.AreEqual(0.50, EvidenceMaterialGenerator.FalseAlibiChance(NpcPersonality.Suspicious));
            Assert.AreEqual(0.50, EvidenceMaterialGenerator.FalseAlibiChance(NpcPersonality.Greedy));
            Assert.AreEqual(0.40, EvidenceMaterialGenerator.FalseAlibiChance(NpcPersonality.Indifferent));
        }
        [Test]
        public void SupportingMaterials_DoNotDirectlyNameOrAttributeThePerpetrator()
        {
            for (int seed = 0; seed < 30; seed++)
            {
                var generated = new ContractPipeline(ContractGenerationConfig.CreateDefault(), new Random(seed))
                    .Generate(() => $"clue-opacity-{seed}");
                string perpetratorName = generated.Npcs.Get(generated.Contract.Truth.PerpetratorId).DisplayName;
                var contextualMaterials = generated.Materials.Where(m =>
                    m.MaterialId.Contains("tool-evidence")
                    || m.MaterialId.Contains("motive-document")
                    || m.MaterialId.Contains("victim-document")
                    || m.MaterialId.Contains("relation-testimony")
                    || m.MaterialId.Contains("subcrime-trace"));

                foreach (var material in contextualMaterials)
                {
                    Assert.IsNull(material.SubjectNpcId, $"{material.MaterialId} must not identify a person by hidden metadata.");
                    StringAssert.DoesNotContain(perpetratorName, material.Title ?? string.Empty, material.MaterialId);
                    StringAssert.DoesNotContain(perpetratorName, material.Content ?? string.Empty, material.MaterialId);
                }
            }
        }

    }
}