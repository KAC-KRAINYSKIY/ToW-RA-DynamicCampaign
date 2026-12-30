using System;
using System.Collections.Generic;

namespace ToWDynamicCampaign
{
    public sealed class ResolvedBattleDetail
    {
        public List<BattleUnitLossRecord> LostUnits = new List<BattleUnitLossRecord>();
        public List<BattleUnitLossRecord> DamagedUnits = new List<BattleUnitLossRecord>();
        public List<BattleFallenSoldierRecord> FallenSoldiers = new List<BattleFallenSoldierRecord>();
        public List<BattleDestroyedEquipmentRecord> DestroyedEnemyEquipment = new List<BattleDestroyedEquipmentRecord>();
        public bool HasDetailedEnemyEquipment;
        public int UnnamedRecruitsLost;
        public bool ReconstructedFromSnapshots;
    }

    /// <summary>
    /// Resolves full per-battle detail (lost/damaged player units, exact fallen personnel,
    /// and destroyed enemy heavy equipment) for a BattleRecord.
    /// Uses persisted records directly for new battles, and gracefully reconstructs historical
    /// Day 1..N records from snapshots\day_NNN.json and Roster[].FallenCrew.
    /// </summary>
    public static class BattleDetailResolver
    {
        public static ResolvedBattleDetail Resolve(CampaignState state, BattleRecord record, CampaignStateStore store)
        {
            ResolvedBattleDetail result = new ResolvedBattleDetail();
            if (record == null) return result;

            bool hasPersistedUnits = (record.LostUnits != null && record.LostUnits.Count > 0) ||
                                     (record.DamagedUnits != null && record.DamagedUnits.Count > 0);
            bool hasPersistedFallen = record.FallenSoldiers != null && record.FallenSoldiers.Count > 0;
            bool hasPersistedEnemy = record.DestroyedEnemyEquipment != null && record.DestroyedEnemyEquipment.Count > 0;

            if (record.LostUnits != null && record.LostUnits.Count > 0)
                result.LostUnits.AddRange(record.LostUnits);
            if (record.DamagedUnits != null && record.DamagedUnits.Count > 0)
                result.DamagedUnits.AddRange(record.DamagedUnits);
            if (hasPersistedFallen)
                result.FallenSoldiers.AddRange(record.FallenSoldiers);
            if (hasPersistedEnemy)
            {
                result.DestroyedEnemyEquipment.AddRange(record.DestroyedEnemyEquipment);
                result.HasDetailedEnemyEquipment = true;
            }

            bool needUnitReconstruct = !hasPersistedUnits && (record.PlayerLost > 0 || record.PlayerDamaged > 0);
            bool needFallenReconstruct = !hasPersistedFallen && record.PlayerMenLost > 0;

            if ((needUnitReconstruct || needFallenReconstruct) && state != null)
            {
                CampaignState snapBefore = null;
                CampaignState snapAfter = null;
                if (store != null && !string.IsNullOrEmpty(state.CampaignId))
                {
                    snapBefore = store.LoadSnapshot(state.CampaignId, record.Day);
                    snapAfter = store.LoadSnapshot(state.CampaignId, record.Day + 1);
                }
                if (snapAfter == null && record.Day == state.CurrentDay - 1)
                    snapAfter = state;

                List<RosterUnit> reconstructedLost = new List<RosterUnit>();

                if (snapBefore != null && snapAfter != null && (needUnitReconstruct || needFallenReconstruct) && record.PlayerLost > 0)
                {
                    HashSet<string> afterIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (snapAfter.Roster != null)
                    {
                        foreach (RosterUnit au in snapAfter.Roster)
                            if (au != null && !string.IsNullOrEmpty(au.Id)) afterIds.Add(au.Id);
                    }

                    // Collect units that were deployed/active before Day D and absent after Day D
                    List<RosterUnit> missing = new List<RosterUnit>();
                    if (snapBefore.Roster != null)
                    {
                        foreach (RosterUnit bu in snapBefore.Roster)
                        {
                            if (bu == null || string.IsNullOrEmpty(bu.Id)) continue;
                            if (afterIds.Contains(bu.Id)) continue;
                            if (!bu.Deployed) continue;
                            missing.Add(bu);
                        }
                    }

                    // Prefer units whose DisplayName appears in DamagedDetails as destroyed
                    List<string> destroyedDetailNames = ExtractDestroyedNames(record.DamagedDetails);
                    List<RosterUnit> matched = new List<RosterUnit>();
                    bool[] used = new bool[missing.Count];
                    foreach (string dName in destroyedDetailNames)
                    {
                        for (int i = 0; i < missing.Count; i++)
                        {
                            if (used[i]) continue;
                            if (string.Equals(missing[i].DisplayName, dName, StringComparison.OrdinalIgnoreCase))
                            {
                                used[i] = true;
                                matched.Add(missing[i]);
                                break;
                            }
                        }
                    }
                    for (int i = 0; i < missing.Count && matched.Count < record.PlayerLost; i++)
                    {
                        if (!used[i])
                        {
                            used[i] = true;
                            matched.Add(missing[i]);
                        }
                    }
                    reconstructedLost = matched;
                    if (reconstructedLost.Count > 0)
                        result.ReconstructedFromSnapshots = true;
                }

                if (needUnitReconstruct)
                {
                    if (result.LostUnits.Count == 0 && reconstructedLost.Count > 0)
                    {
                        foreach (RosterUnit lu in reconstructedLost)
                        {
                            result.LostUnits.Add(new BattleUnitLossRecord
                            {
                                UnitId = lu.Id,
                                DisplayName = lu.DisplayName,
                                FullName = lu.FullName,
                                Classification = lu.Classification ?? string.Empty,
                                Outcome = "Lost",
                                CrewBefore = lu.CurrentCrew,
                                CrewAfter = 0,
                                VeteranLevel = lu.VeteranLevel,
                                BattlesSurvived = lu.BattlesSurvived,
                                Kills = lu.Kills,
                                LeadPersonName = lu.LeadPersonName ?? string.Empty,
                                DamageSeverity = "击毁报废",
                                DamageSummary = string.Empty
                            });
                        }
                    }

                    if (result.DamagedUnits.Count == 0)
                    {
                        HashSet<string> seenDmg = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        List<CampaignState> scanSources = new List<CampaignState>();
                        if (snapAfter != null) scanSources.Add(snapAfter);
                        if (state != snapAfter) scanSources.Add(state);

                        foreach (CampaignState src in scanSources)
                        {
                            if (src.Roster == null) continue;
                            foreach (RosterUnit ru in src.Roster)
                            {
                                if (ru == null || ru.DamageHistory == null || seenDmg.Contains(ru.Id)) continue;
                                foreach (VehicleDamageRecord dr in ru.DamageHistory)
                                {
                                    if (dr.Day == record.Day && string.Equals(dr.EventType, "战损", StringComparison.Ordinal))
                                    {
                                        seenDmg.Add(ru.Id);
                                        result.DamagedUnits.Add(new BattleUnitLossRecord
                                        {
                                            UnitId = ru.Id,
                                            DisplayName = ru.DisplayName,
                                            FullName = ru.FullName,
                                            Classification = ru.Classification ?? string.Empty,
                                            Outcome = "Damaged",
                                            CrewBefore = dr.CrewBefore,
                                            CrewAfter = dr.CrewAfter,
                                            VeteranLevel = ru.VeteranLevel,
                                            BattlesSurvived = ru.BattlesSurvived,
                                            Kills = ru.Kills,
                                            LeadPersonName = ru.LeadPersonName ?? string.Empty,
                                            DamageSeverity = dr.Severity ?? string.Empty,
                                            DamageSummary = dr.Note ?? string.Empty
                                        });
                                        result.ReconstructedFromSnapshots = true;
                                        break;
                                    }
                                }
                            }
                        }

                        // Fallback: parse DamagedDetails strings if DamageHistory didn't capture them
                        if (result.DamagedUnits.Count == 0 && record.DamagedDetails != null)
                        {
                            foreach (string detail in record.DamagedDetails)
                            {
                                if (string.IsNullOrWhiteSpace(detail)) continue;
                                if (IsDestroyedDetailString(detail))
                                {
                                    if (result.LostUnits.Count < record.PlayerLost)
                                    {
                                        result.LostUnits.Add(new BattleUnitLossRecord
                                        {
                                            UnitId = "-",
                                            DisplayName = StripDestroyedSuffix(detail),
                                            Outcome = "Lost",
                                            DamageSeverity = "击毁报废"
                                        });
                                    }
                                }
                                else
                                {
                                    string name, sev, sum;
                                    ParseDamagedDetailString(detail, out name, out sev, out sum);
                                    result.DamagedUnits.Add(new BattleUnitLossRecord
                                    {
                                        UnitId = "-",
                                        DisplayName = name,
                                        Outcome = "Damaged",
                                        DamageSeverity = sev,
                                        DamageSummary = sum
                                    });
                                }
                            }
                        }
                    }
                }

                if (needFallenReconstruct)
                {
                    HashSet<string> seenFallen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    // 1. FallenCrew entries from surviving units in both current state and snapAfter
                    //    (covers units that survived Day D but were destroyed on a later day!)
                    List<CampaignState> scanSources = new List<CampaignState>();
                    if (snapAfter != null) scanSources.Add(snapAfter);
                    if (state != snapAfter) scanSources.Add(state);

                    foreach (CampaignState src in scanSources)
                    {
                        if (src.Roster == null) continue;
                        foreach (RosterUnit ru in src.Roster)
                        {
                            if (ru == null || ru.FallenCrew == null) continue;
                            foreach (CrewMemberState fc in ru.FallenCrew)
                            {
                                if (fc == null || fc.FallenOnDay != record.Day) continue;
                                string key = ru.Id + "|" + fc.FullNameDisplay;
                                if (!seenFallen.Add(key)) continue;
                                result.FallenSoldiers.Add(BattleResultSync.BuildFallenSoldierRecord(ru, fc, false));
                                result.ReconstructedFromSnapshots = true;
                            }
                        }
                    }

                    // 2. Named crew who perished inside reconstructed lost units on Day D
                    foreach (RosterUnit lu in reconstructedLost)
                    {
                        if (lu.Crew == null) continue;
                        foreach (CrewMemberState cm in lu.Crew)
                        {
                            if (cm == null || cm.IsFreshRecruit || string.IsNullOrEmpty(cm.FirstName)) continue;
                            string key = lu.Id + "|" + cm.FullNameDisplay;
                            if (!seenFallen.Add(key)) continue;
                            result.FallenSoldiers.Add(BattleResultSync.BuildFallenSoldierRecord(lu, cm, true));
                            result.ReconstructedFromSnapshots = true;
                        }
                    }
                }
            }

            result.UnnamedRecruitsLost = Math.Max(0, record.PlayerMenLost - result.FallenSoldiers.Count);
            return result;
        }

        private static List<string> ExtractDestroyedNames(List<string> details)
        {
            List<string> names = new List<string>();
            if (details == null) return names;
            foreach (string d in details)
            {
                if (!string.IsNullOrWhiteSpace(d) && IsDestroyedDetailString(d))
                    names.Add(StripDestroyedSuffix(d));
            }
            return names;
        }

        private static bool IsDestroyedDetailString(string s)
        {
            return s.IndexOf("(击毁)", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   s.IndexOf("(Destroyed)", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string StripDestroyedSuffix(string s)
        {
            int idx = s.IndexOf("(击毁)", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) idx = s.IndexOf("(Destroyed)", StringComparison.OrdinalIgnoreCase);
            return (idx >= 0 ? s.Substring(0, idx) : s).Trim();
        }

        private static void ParseDamagedDetailString(string s, out string name, out string sev, out string sum)
        {
            name = s.Trim();
            sev = string.Empty;
            sum = string.Empty;
            int open = s.IndexOf('(');
            int close = s.LastIndexOf(')');
            if (open > 0 && close > open)
            {
                name = s.Substring(0, open).Trim();
                string inner = s.Substring(open + 1, close - open - 1).Trim();
                int colon = inner.IndexOf(':');
                if (colon > 0)
                {
                    sev = inner.Substring(0, colon).Trim();
                    sum = inner.Substring(colon + 1).Trim();
                }
                else
                {
                    sum = inner;
                }
            }
        }
    }
}
