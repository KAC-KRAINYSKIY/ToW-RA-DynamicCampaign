using System;
using System.Collections.Generic;

namespace ToWDynamicCampaign
{
    public sealed class AiUnitSpec
    {
        public string FullName;
        public string DisplayName;
        public string Classification;
        public int Cost;
        public int Wave;       // 0 = garrison/initial, 1 = wave 1, 2 = wave 2
        public string CrewLevel;
    }

    public sealed class AiForcePlan
    {
        public string DoctrineName;
        public int TargetBudget;
        public int ActualCost;
        public List<AiUnitSpec> Units = new List<AiUnitSpec>();
    }

    /// <summary>
    /// AI Director: simulates enemy faction tech-tree research (strictly following StarterTechIds,
    /// Prerequisites, and TP costs with no historical year lock) and generates dynamically scaled
    /// enemy battlegroups strictly from the AI's researched unit pool.
    /// </summary>
    public static class AiDirector
    {
        private enum AiBranch
        {
            Infantry,
            AtArtillery,
            Armor
        }

        public static int GetHistoricalYear(int day)
        {
            if (day < 1) day = 1;
            return Math.Min(1945, 1941 + ((day - 1) / 8));
        }

        /// <summary>
        /// Ensures the AI has an initialized tech tree (seeding StarterTechIds and strategic focus).
        /// For legacy mid-campaign saves where EnemyUnlockedTechIds is empty and CurrentDay &gt; 1,
        /// deterministically simulates Day 1..(CurrentDay - 1) research so enemy tech matches campaign progress.
        /// Returns true if CampaignState was initialized/migrated.
        /// </summary>
        public static bool EnsureEnemyTechInitialized(CampaignState st, FactionConfig enemyFaction, UnitCatalog units)
        {
            if (st == null || enemyFaction == null) return false;
            if (st.EnemyUnlockedTechIds == null) st.EnemyUnlockedTechIds = new List<string>();
            if (st.EnemyUnlockedTechIds.Count > 0) return false;

            if (string.IsNullOrEmpty(st.EnemyTechFocus))
            {
                Random focusRng = new Random(st.RandomSeed ^ 0x4E29);
                int pick = focusRng.Next(3);
                st.EnemyTechFocus = pick == 0 ? "Balanced" : (pick == 1 ? "Armor" : "InfantryArtillery");
            }

            if (enemyFaction.StarterTechIds != null)
            {
                foreach (string tid in enemyFaction.StarterTechIds)
                {
                    if (!string.IsNullOrEmpty(tid) && !ContainsIgnoreCase(st.EnemyUnlockedTechIds, tid))
                        st.EnemyUnlockedTechIds.Add(tid);
                }
            }

            // Starting Day-1 research stipend matching player opening pace
            int startTp = 5;
            if (string.Equals(st.Difficulty, "Easy", StringComparison.OrdinalIgnoreCase)) startTp = 3;
            else if (string.Equals(st.Difficulty, "Hard", StringComparison.OrdinalIgnoreCase)) startTp = 7;
            st.EnemyTp = Math.Max(st.EnemyTp, startTp);
            SpendEnemyResearchTp(st, enemyFaction, units, 1);

            // Catch-up simulation for legacy saves opened mid-campaign
            int targetDay = Math.Max(1, st.CurrentDay);
            for (int simDay = 1; simDay < targetDay; simDay++)
            {
                st.EnemyTp += ComputeEnemyBattleTp(simDay, st.Difficulty, true);
                SpendEnemyResearchTp(st, enemyFaction, units, simDay + 1);
            }

            return true;
        }

        /// <summary>
        /// Called after each settled battle when advancing to the next day: grants the AI battle TP
        /// and lets it unlock eligible tech-tree unit nodes (or bank TP toward its chosen target).
        /// </summary>
        public static void AdvanceEnemyResearchAfterBattle(CampaignState st, FactionConfig enemyFaction, UnitCatalog units, bool playerVictory)
        {
            if (st == null || enemyFaction == null) return;
            EnsureEnemyTechInitialized(st, enemyFaction, units);
            st.EnemyTp += ComputeEnemyBattleTp(st.CurrentDay, st.Difficulty, playerVictory);
            SpendEnemyResearchTp(st, enemyFaction, units, st.CurrentDay + 1);
        }

        public static int ComputeEnemyBattleTp(int day, string difficulty, bool playerVictory)
        {
            int dayFactor = Math.Min(25, Math.Max(1, day));
            double baseTp = 4.0 + (dayFactor / 3.0);

            double diffMult = 1.0;
            if (string.Equals(difficulty, "Easy", StringComparison.OrdinalIgnoreCase)) diffMult = 0.80;
            else if (string.Equals(difficulty, "Hard", StringComparison.OrdinalIgnoreCase)) diffMult = 1.25;

            // Player defeat gives AI extra momentum; player victory keeps steady baseline research pressure.
            double outcomeMult = playerVictory ? 0.95 : 1.25;
            return Math.Max(2, (int)Math.Round(baseTp * diffMult * outcomeMult));
        }

        public static AiForcePlan BuildEnemyForce(CampaignState st, FactionConfig enemyFaction, UnitCatalog units, int playerDeployedMpValue)
        {
            EnsureEnemyTechInitialized(st, enemyFaction, units);

            AiForcePlan plan = new AiForcePlan();
            plan.DoctrineName = Loc.DoctrineLabel(st.CurrentEnemyDoctrine);
            string doctrineKey = Loc.NormalizeDoctrineKey(st.CurrentEnemyDoctrine);
            bool aiAttacking = string.Equals(st.CurrentMode, "DEFENSE", StringComparison.OrdinalIgnoreCase);

            double diffMult = 1.0;
            double diffExpBias = 0.0;
            if (string.Equals(st.Difficulty, "Easy", StringComparison.OrdinalIgnoreCase))
            {
                diffMult = 0.80;
                diffExpBias = -0.15;
            }
            else if (string.Equals(st.Difficulty, "Hard", StringComparison.OrdinalIgnoreCase))
            {
                diffMult = 1.28;
                diffExpBias = 0.18;
            }

            double baseBudget = (480.0 + st.CurrentDay * 145.0) * diffMult;
            // Soft clamp around player force so neither steamroll nor impossible brick wall
            double softMin = Math.Max(380.0, playerDeployedMpValue * 0.85 * diffMult);
            double softMax = Math.Max(700.0, playerDeployedMpValue * 1.50 * diffMult);
            double target = Math.Max(softMin, Math.Min(softMax, baseBudget));
            if (aiAttacking)
                target *= 1.25; // Attacker brings noticeably more force

            plan.TargetBudget = (int)Math.Round(target);

            HashSet<string> unlockedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (st.EnemyUnlockedTechIds != null)
            {
                foreach (string tid in st.EnemyUnlockedTechIds)
                    if (!string.IsNullOrEmpty(tid)) unlockedSet.Add(tid);
            }

            List<AiCandidate> infPool = new List<AiCandidate>();
            List<AiCandidate> atPool = new List<AiCandidate>();
            List<AiCandidate> armorPool = new List<AiCandidate>();

            foreach (TechNodeDef n in enemyFaction.TechTree)
            {
                if (!string.Equals(n.NodeKind, "Unit", StringComparison.OrdinalIgnoreCase)) continue;
                if (!unlockedSet.Contains(n.Id)) continue;
                foreach (TechUnitUnlockDef u in n.GetEffectiveUnits())
                {
                    AiCandidate cand = new AiCandidate { Node = n, Unit = u };
                    // When AI is attacking, exclude towed AT guns (incl. 88mm Flak AT), towed AA guns, and heavy MGs from all pools
                    // (motorized_AA_gun self-propelled AA vehicles ARE allowed in attacking AI columns)
                    if (aiAttacking && (HasCandTag(cand, "AT_gun") || HasCandTag(cand, "tow_AA_gun") || HasCandTag(cand, "MG")))
                        continue;

                    AiBranch branch = ClassifyCandidateBranch(cand, units);
                    if (branch == AiBranch.Infantry) infPool.Add(cand);
                    else if (branch == AiBranch.AtArtillery) atPool.Add(cand);
                    else armorPool.Add(cand);
                }
            }

            Random rng = new Random(st.RandomSeed ^ (st.CurrentDay * 3571) ^ 0x5A5A);
            double expProg = Math.Max(0.0, Math.Min(1.0, (st.CurrentDay - 1) / 24.0 + diffExpBias));

            double infShare = 0.32, atShare = 0.23, armorShare = 0.45;
            if (doctrineKey == "infantry") { infShare = 0.50; atShare = 0.25; armorShare = 0.25; }
            else if (doctrineKey == "armor") { infShare = 0.20; atShare = 0.15; armorShare = 0.65; }
            else if (doctrineKey == "at") { infShare = 0.30; atShare = 0.42; armorShare = 0.28; }

            int atBudget = (int)(plan.TargetBudget * atShare);
            int beforeAtCost = plan.ActualCost;
            FillPool(plan, atPool, units, atBudget, rng, expProg, aiAttacking ? 4 : 8);
            int unusedAtBudget = Math.Max(0, atBudget - (plan.ActualCost - beforeAtCost));

            int infBudget = (int)(plan.TargetBudget * infShare);
            int beforeInfCost = plan.ActualCost;
            FillPool(plan, infPool, units, infBudget, rng, expProg, 12);
            int unusedInfBudget = Math.Max(0, infBudget - (plan.ActualCost - beforeInfCost));

            FillPool(plan, armorPool, units, (int)(plan.TargetBudget * armorShare) + unusedAtBudget + unusedInfBudget, rng, expProg, 15);

            if (plan.Units.Count == 0 && infPool.Count > 0)
            {
                AddAiUnit(plan, infPool[0], units, RollCrewLevel(rng, expProg, infPool[0]), 0);
            }
            else if (plan.Units.Count == 0 && armorPool.Count > 0)
            {
                AddAiUnit(plan, armorPool[0], units, RollCrewLevel(rng, expProg, armorPool[0]), 0);
            }

            for (int i = 0; i < plan.Units.Count; i++)
            {
                plan.Units[i].Wave = 0;
            }

            return plan;
        }

        private static void SpendEnemyResearchTp(CampaignState st, FactionConfig enemyFaction, UnitCatalog units, int stepDay)
        {
            if (enemyFaction == null || enemyFaction.TechTree == null || enemyFaction.TechTree.Count == 0)
                return;

            Dictionary<string, TechNodeDef> byId = new Dictionary<string, TechNodeDef>(StringComparer.OrdinalIgnoreCase);
            foreach (TechNodeDef n in enemyFaction.TechTree)
                if (!string.IsNullOrEmpty(n.Id)) byId[n.Id] = n;

            HashSet<string> unlocked = new HashSet<string>(st.EnemyUnlockedTechIds, StringComparer.OrdinalIgnoreCase);

            for (int guard = 0; guard < 12; guard++)
            {
                TechNodeDef target = null;
                if (!string.IsNullOrEmpty(st.EnemyPendingTechId))
                {
                    TechNodeDef pending;
                    if (byId.TryGetValue(st.EnemyPendingTechId, out pending) &&
                        string.Equals(pending.NodeKind, "Unit", StringComparison.OrdinalIgnoreCase) &&
                        !unlocked.Contains(pending.Id) &&
                        ArePrerequisitesSatisfied(pending, unlocked))
                    {
                        target = pending;
                    }
                    else
                    {
                        st.EnemyPendingTechId = string.Empty;
                    }
                }

                if (target == null)
                {
                    List<TechNodeDef> frontier = CollectResearchFrontier(enemyFaction, unlocked);
                    if (frontier.Count == 0)
                    {
                        st.EnemyPendingTechId = string.Empty;
                        break;
                    }
                    Random rng = new Random(st.RandomSeed ^ (stepDay * 7919) ^ (unlocked.Count * 1013) ^ (guard * 131) ^ 0x3C6E);
                    target = PickWeightedTarget(st, enemyFaction, units, unlocked, frontier, stepDay, rng);
                    if (target == null) break;
                    st.EnemyPendingTechId = target.Id;
                }

                int cost = Math.Max(0, target.RpCost);
                if (st.EnemyTp >= cost)
                {
                    st.EnemyTp -= cost;
                    st.EnemyUnlockedTechIds.Add(target.Id);
                    unlocked.Add(target.Id);
                    st.EnemyPendingTechId = string.Empty;
                }
                else
                {
                    // Bank remaining TP until next battle to afford the chosen target node.
                    break;
                }
            }
        }

        private static List<TechNodeDef> CollectResearchFrontier(FactionConfig enemyFaction, HashSet<string> unlocked)
        {
            List<TechNodeDef> list = new List<TechNodeDef>();
            foreach (TechNodeDef n in enemyFaction.TechTree)
            {
                if (!string.Equals(n.NodeKind, "Unit", StringComparison.OrdinalIgnoreCase)) continue;
                if (unlocked.Contains(n.Id)) continue;
                if (!ArePrerequisitesSatisfied(n, unlocked)) continue;
                list.Add(n);
            }
            return list;
        }

        private static bool ArePrerequisitesSatisfied(TechNodeDef node, HashSet<string> unlocked)
        {
            if (node.Prerequisites == null || node.Prerequisites.Count == 0) return true;
            foreach (string pre in node.Prerequisites)
            {
                if (!string.IsNullOrEmpty(pre) && !unlocked.Contains(pre))
                    return false;
            }
            return true;
        }

        private static TechNodeDef PickWeightedTarget(
            CampaignState st,
            FactionConfig enemyFaction,
            UnitCatalog units,
            HashSet<string> unlocked,
            List<TechNodeDef> frontier,
            int stepDay,
            Random rng)
        {
            int infCount = 0, atCount = 0, armCount = 0;
            int infMaxTier = 0, atMaxTier = 0, armMaxTier = 0;
            foreach (TechNodeDef n in enemyFaction.TechTree)
            {
                if (!string.Equals(n.NodeKind, "Unit", StringComparison.OrdinalIgnoreCase)) continue;
                if (!unlocked.Contains(n.Id)) continue;
                AiBranch b = ClassifyBranch(n, units);
                if (b == AiBranch.Infantry) { infCount++; if (n.Tier > infMaxTier) infMaxTier = n.Tier; }
                else if (b == AiBranch.AtArtillery) { atCount++; if (n.Tier > atMaxTier) atMaxTier = n.Tier; }
                else { armCount++; if (n.Tier > armMaxTier) armMaxTier = n.Tier; }
            }

            int lowestMaxTier = Math.Min(infMaxTier, Math.Min(atMaxTier, armMaxTier));
            string focus = st.EnemyTechFocus ?? "Balanced";

            double totalWeight = 0.0;
            double[] weights = new double[frontier.Count];

            for (int i = 0; i < frontier.Count; i++)
            {
                TechNodeDef cand = frontier[i];
                AiBranch b = ClassifyBranch(cand, units);
                int branchCount = b == AiBranch.Infantry ? infCount : (b == AiBranch.AtArtillery ? atCount : armCount);
                int branchMaxTier = b == AiBranch.Infantry ? infMaxTier : (b == AiBranch.AtArtillery ? atMaxTier : armMaxTier);

                double w = 10.0 + cand.Tier * 3.5;
                // Reward pushing deeper down a branch rather than horizontally sweeping every Tier-1 sidegrade
                if (cand.Tier > branchMaxTier) w += 8.0;

                // Apply campaign-long AI research personality
                if (string.Equals(focus, "Armor", StringComparison.OrdinalIgnoreCase))
                {
                    if (b == AiBranch.Armor) w *= 1.9;
                }
                else if (string.Equals(focus, "InfantryArtillery", StringComparison.OrdinalIgnoreCase))
                {
                    if (b == AiBranch.Infantry || b == AiBranch.AtArtillery) w *= 1.7;
                }
                else
                {
                    if (branchMaxTier == lowestMaxTier) w *= 1.4;
                }

                // Prevent any branch from starving at starter-only past Day 3
                if (stepDay >= 3 && branchCount <= 1) w *= 2.2;

                // Gently prefer nodes reachable within ~1-2 battles in early game while still allowing saving
                if (cand.RpCost > st.EnemyTp + 14) w *= 0.55;

                weights[i] = Math.Max(0.5, w);
                totalWeight += weights[i];
            }

            double roll = rng.NextDouble() * totalWeight;
            for (int i = 0; i < frontier.Count; i++)
            {
                roll -= weights[i];
                if (roll <= 0.0) return frontier[i];
            }
            return frontier[frontier.Count - 1];
        }

        private struct AiCandidate
        {
            public TechNodeDef Node;
            public TechUnitUnlockDef Unit;
            public int Cost { get { return (Unit != null && Unit.MpCost > 0) ? Unit.MpCost : Node.MpCost; } }
            public int Tier { get { return Node.Tier; } }
        }

        private static bool HasCandTag(AiCandidate cand, string tag)
        {
            if (cand.Unit != null && cand.Unit.Tags != null && cand.Unit.Tags.Count > 0)
            {
                foreach (string t in cand.Unit.Tags)
                    if (string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
            return HasUnitTag(cand.Node, tag);
        }

        private static AiBranch ClassifyBranch(TechNodeDef n, UnitCatalog units)
        {
            List<TechUnitUnlockDef> eff = n.GetEffectiveUnits();
            return ClassifyCandidateBranch(new AiCandidate { Node = n, Unit = eff.Count > 0 ? eff[0] : null }, units);
        }

        private static AiBranch ClassifyCandidateBranch(AiCandidate cand, UnitCatalog units)
        {
            string unitPath = cand.Unit != null ? cand.Unit.UnitFullName : cand.Node.UnitFullName;
            UnitCatalogEntry info = units != null ? units.Find(unitPath) : null;
            string cls = info != null ? info.Classification : string.Empty;
            if (string.Equals(cls, "detachment", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls, "human", StringComparison.OrdinalIgnoreCase))
            {
                return AiBranch.Infantry;
            }
            if (HasCandTag(cand, "motorized_AA_gun"))
            {
                return AiBranch.Armor;
            }
            if (HasCandTag(cand, "Artillery") ||
                HasCandTag(cand, "AT_gun") ||
                HasCandTag(cand, "tow_AA_gun") ||
                HasCandTag(cand, "AA_gun") ||
                HasCandTag(cand, "MG") ||
                string.Equals(cls, "artillery", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls, "howitzer", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls, "mortar", StringComparison.OrdinalIgnoreCase) ||
                (string.Equals(cls, "flak", StringComparison.OrdinalIgnoreCase) && !CampaignEngine.IsMotorizedAaPath(unitPath)) ||
                string.Equals(cls, "hmg", StringComparison.OrdinalIgnoreCase))
            {
                return AiBranch.AtArtillery;
            }
            return AiBranch.Armor;
        }

        private static bool ContainsIgnoreCase(List<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool HasUnitTag(TechNodeDef node, string tag)
        {
            if (node == null || node.Tags == null || string.IsNullOrEmpty(tag)) return false;
            foreach (string t in node.Tags)
            {
                if (string.Equals(t, tag, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string RollCrewLevel(Random rng, double expProg, AiCandidate cand)
        {
            double bonus = 0.0;
            List<string> tags = (cand.Unit != null && cand.Unit.Tags != null && cand.Unit.Tags.Count > 0)
                ? cand.Unit.Tags
                : (cand.Node != null ? cand.Node.Tags : null);
            if (tags != null)
            {
                foreach (string tag in tags)
                {
                    if (string.Equals(tag, "Heavy_Tank", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(tag, "SPG", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(tag, "Artillery", StringComparison.OrdinalIgnoreCase))
                    {
                        bonus = 0.08;
                        break;
                    }
                }
            }
            double p = Math.Max(0.0, Math.Min(1.0, expProg + bonus));

            double wNov, wReg, wVet, wEli;
            if (p <= 0.5)
            {
                double t = p * 2.0;
                wNov = 65.0 + (20.0 - 65.0) * t;
                wReg = 30.0 + (45.0 - 30.0) * t;
                wVet = 5.0 + (28.0 - 5.0) * t;
                wEli = 0.0 + (7.0 - 0.0) * t;
            }
            else
            {
                double t = (p - 0.5) * 2.0;
                wNov = 20.0 + (5.0 - 20.0) * t;
                wReg = 45.0 + (25.0 - 45.0) * t;
                wVet = 28.0 + (45.0 - 28.0) * t;
                wEli = 7.0 + (25.0 - 7.0) * t;
            }

            double roll = rng.NextDouble() * (wNov + wReg + wVet + wEli);
            if (roll < wNov) return "novice";
            roll -= wNov;
            if (roll < wReg) return "regular";
            roll -= wReg;
            if (roll < wVet) return "veteran";
            return "elite";
        }

        private static void FillPool(AiForcePlan plan, List<AiCandidate> pool, UnitCatalog units, int budget, Random rng, double expProg, int safetyMaxCount)
        {
            if (pool.Count == 0 || budget <= 0) return;
            int spent = 0;
            int added = 0;
            int cheapSpamCount = 0;
            int attempts = 0;
            while (spent < budget && added < safetyMaxCount && attempts < 140)
            {
                attempts++;
                AiCandidate pick = pool[rng.Next(pool.Count)];

                // Prefer higher-tier newly researched tech-tree nodes over obsolete starter gear
                if (pool.Count > 1 && rng.NextDouble() < 0.65)
                {
                    AiCandidate pick2 = pool[rng.Next(pool.Count)];
                    if (pick2.Tier > pick.Tier || (pick2.Tier == pick.Tier && pick2.Cost > pick.Cost))
                    {
                        pick = pick2;
                    }
                }

                if (pick.Cost <= 10 && cheapSpamCount >= 4 && pool.Count > 1) continue;
                if (spent + pick.Cost > budget + 80) continue;

                AddAiUnit(plan, pick, units, RollCrewLevel(rng, expProg, pick), 0);
                spent += pick.Cost;
                added++;
                if (pick.Cost <= 10) cheapSpamCount++;
            }

            if (added == 0 && pool.Count > 0)
            {
                AiCandidate cheapest = pool[0];
                foreach (AiCandidate n in pool)
                    if (n.Cost < cheapest.Cost) cheapest = n;
                if (cheapest.Cost <= budget + 120)
                    AddAiUnit(plan, cheapest, units, RollCrewLevel(rng, expProg, cheapest), 0);
            }
        }

        private static void AddAiUnit(AiForcePlan plan, AiCandidate cand, UnitCatalog units, string crewLvl, int wave)
        {
            string unitPath = cand.Unit != null ? cand.Unit.UnitFullName : cand.Node.UnitFullName;
            UnitCatalogEntry info = units != null ? units.Find(unitPath) : null;
            AiUnitSpec spec = new AiUnitSpec();
            spec.FullName = UnitCatalog.NormalizeFullName(unitPath);
            spec.DisplayName = (cand.Unit != null && !string.IsNullOrEmpty(cand.Unit.NameZh)) ? cand.Unit.NameZh : cand.Node.NameZh;
            spec.Classification = info != null ? info.Classification : "Tanks";
            spec.Cost = cand.Cost;
            spec.Wave = wave;
            spec.CrewLevel = crewLvl;
            plan.Units.Add(spec);
            plan.ActualCost += spec.Cost;
        }
    }
}
