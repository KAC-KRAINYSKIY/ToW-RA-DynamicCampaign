using System;
using System.Collections.Generic;
using System.IO;
using ToWRearmedEditor;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Scans game saves (header.xml + reservs.sav) and log.lst [DC_REPORT] to build an
    /// AfterActionReport with unit survival/damage/casualties, veteran progression,
    /// captured enemy equipment detection, and resource rewards.
    /// </summary>
    public static class BattleResultSync
    {
        public static AfterActionReport ScanAndBuildReport(CampaignState state, CampaignEngine engine, string gameRoot, string explicitSaveDir)
        {
            AfterActionReport report = new AfterActionReport();
            report.Day = state.CurrentDay;
            report.Mode = state.CurrentMode;
            report.MapId = state.CurrentMapId;

            ReserveSaveReport raw = null;
            if (!string.IsNullOrEmpty(explicitSaveDir) && Directory.Exists(explicitSaveDir))
            {
                raw = ReserveSavParser.ReadSaveReport(explicitSaveDir, gameRoot);
            }
            else
            {
                List<SaveHeaderInfo> saves = ReserveSavParser.ScanSaves(gameRoot, MissionAssembler.CampaignSid);
                SaveHeaderInfo best = PickBestSave(saves, state);
                if (best != null)
                {
                    raw = ReserveSavParser.ReadSaveReport(best.SaveDir, gameRoot);
                }
            }

            if (raw == null || raw.Header == null)
            {
                // Graceful manual fallback if game didn't save yet or crashed.
                report.AutoDetected = false;
                report.Victory = true;
                report.DiagnosticsNote = Loc.T("msg.aar_no_save");
                BuildManualFallbackOutcomes(state, report);
                ComputeRewards(state, report);
                return report;
            }

            report.AutoDetected = true;
            report.SourceSaveDir = raw.Header.SaveDir;
            report.Victory = raw.Header.MissionSuccess;
            if (raw.LogReport != null && raw.LogReport.Day == state.CurrentDay && !string.IsNullOrEmpty(raw.LogReport.Result))
            {
                report.Victory = string.Equals(raw.LogReport.Result, "WIN", StringComparison.OrdinalIgnoreCase);
                if (raw.LogReport.HasSupportTelemetry)
                {
                    report.HasSupportTelemetry = true;
                    report.RemainingMortarCalls = raw.LogReport.RemainingMortarCalls;
                    report.RemainingArtilleryCalls = raw.LogReport.RemainingArtilleryCalls;
                    report.RemainingAirCalls = raw.LogReport.RemainingAirCalls;
                }
            }

            report.DiagnosticsNote = Loc.F("msg.aar_loaded_save",
                raw.Header.SaveFolderName, raw.SurvivingUnits.Count, Loc.T(report.Victory ? "common.result.win" : "common.result.lose"));

            // If we read kills from autoend_ebs_*, also overlay post-Skills allocations (skills/rank/awards/XP)
            // from the matching autoend_eas_* save when available!
            ReserveSaveReport postSkillsEas = null;
            if (string.IsNullOrEmpty(explicitSaveDir) &&
                raw.Header.SaveFolderName.StartsWith("autoend_ebs_", StringComparison.OrdinalIgnoreCase))
            {
                List<SaveHeaderInfo> allSaves = ReserveSavParser.ScanSaves(gameRoot, MissionAssembler.CampaignSid);
                foreach (SaveHeaderInfo h in allSaves)
                {
                    if (h.HasReservesSav && h.SaveFolderName.StartsWith("autoend_eas_", StringComparison.OrdinalIgnoreCase) &&
                        h.SaveTime >= raw.Header.SaveTime)
                    {
                        postSkillsEas = ReserveSavParser.ReadSaveReport(h.SaveDir, string.Empty);
                        if (postSkillsEas != null && postSkillsEas.SurvivingUnits.Count > 0)
                        {
                            break;
                        }
                    }
                }
            }

            CrewReferenceData crewRef = CrewReferenceData.Load(gameRoot, state.OverlayModName);
            VehiclePartsCatalog partsCat = VehiclePartsCatalog.Load(gameRoot, state.OverlayModName);
            MatchSurvivingAndCaptured(state, engine, raw.SurvivingUnits, postSkillsEas != null ? postSkillsEas.SurvivingUnits : null, crewRef, partsCat, report);
            BuildDestroyedEnemyEquipment(state, raw.LogReport, report);
            ComputeRewards(state, report);
            return report;
        }

        /// <summary>
        /// Returns the current maximum SaveTime (as string) across all saves for the given campaign.
        /// Used as a watermark before launching a mission so auto-settlement only fires for a brand-new save.
        /// </summary>
        public static string CaptureSaveWatermark(string gameRoot, string campaignId)
        {
            long maxTime = 0;
            List<SaveHeaderInfo> saves = ReserveSavParser.ScanSaves(gameRoot, campaignId);
            foreach (SaveHeaderInfo h in saves)
            {
                if (h.SaveTime > maxTime) maxTime = h.SaveTime;
            }
            return maxTime.ToString();
        }

        public static bool HasNewSaveSinceWatermark(string gameRoot, string campaignId, string lastWatermark)
        {
            long wm = 0;
            long.TryParse(lastWatermark ?? "", out wm);
            List<SaveHeaderInfo> saves = ReserveSavParser.ScanSaves(gameRoot, campaignId);
            foreach (SaveHeaderInfo h in saves)
            {
                if (h.HasReservesSav && h.SaveTime > wm) return true;
            }
            return false;
        }

        /// <summary>
        /// Reads live log.lst (FileShare.ReadWrite) to detect mission restart/abort lifecycle markers.
        ///   - "DESTROY GAME" is logged immediately by Mission.destroy() on Restart or exit to menu.
        ///   - "START MISSION" is logged each time a mission starts (>=2 means definite Restart).
        /// </summary>
        public static void ReadMissionLogLifecycle(string gameRoot, out int destroyCount, out int startMissionCount)
        {
            destroyCount = 0;
            startMissionCount = 0;
            if (string.IsNullOrEmpty(gameRoot)) return;
            string logPath = Path.Combine(gameRoot, "log.lst");
            if (!File.Exists(logPath)) return;
            try
            {
                using (FileStream fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader sr = new StreamReader(fs))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        if (line.IndexOf("================== DESTROY GAME =====================", StringComparison.OrdinalIgnoreCase) >= 0)
                            destroyCount++;
                        else if (line.IndexOf("================== START MISSION", StringComparison.OrdinalIgnoreCase) >= 0)
                            startMissionCount++;
                    }
                }
            }
            catch
            {
            }
        }

        public static bool HasPostSkillsSaveSinceWatermark(string gameRoot, string campaignId, string lastWatermark)
        {
            long wm = 0;
            long.TryParse(lastWatermark ?? "", out wm);
            List<SaveHeaderInfo> saves = ReserveSavParser.ScanSaves(gameRoot, campaignId);
            foreach (SaveHeaderInfo h in saves)
            {
                if (h.SaveTime <= wm) continue;
                if (h.SaveFolderName.StartsWith("autoend_eas_", StringComparison.OrdinalIgnoreCase) && h.HasReservesSav)
                    return true;
                if (h.SaveFolderName.StartsWith("autostart_", StringComparison.OrdinalIgnoreCase) &&
                    h.SaveFolderName.EndsWith("day_next", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static SaveHeaderInfo PickBestSave(List<SaveHeaderInfo> saves, CampaignState state)
        {
            if (saves == null || saves.Count == 0) return null;
            string expectedDayNew = string.Format("Day_{0}", state.CurrentDay);
            string expectedDayOld = string.Format("DAY_{0:000}", state.CurrentDay);
            long wm = 0;
            long.TryParse(state != null ? (state.LastMissionSaveWatermark ?? "") : "", out wm);

            // 1. Prefer autoend_ebs_* (End Before Skills) strictly newer than watermark:
            //    ToW:RA clears damageStat kill counters in autoend_eas_* AFTER Skills screen!
            if (wm > 0)
            {
                foreach (SaveHeaderInfo h in saves)
                {
                    if (h.HasReservesSav && h.SaveTime > wm &&
                        h.SaveFolderName.StartsWith("autoend_ebs_", StringComparison.OrdinalIgnoreCase))
                        return h;
                }
                foreach (SaveHeaderInfo h in saves)
                {
                    if (h.HasReservesSav && h.SaveTime > wm &&
                        h.SaveFolderName.StartsWith("autoend_eas_", StringComparison.OrdinalIgnoreCase))
                        return h;
                }
                foreach (SaveHeaderInfo h in saves)
                {
                    if (h.HasReservesSav && h.MissionJustEnded && h.SaveTime > wm) return h;
                }
                foreach (SaveHeaderInfo h in saves)
                {
                    if (h.HasReservesSav && h.SaveTime > wm &&
                        (string.Equals(h.MissionId, expectedDayNew, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(h.MissionId, expectedDayOld, StringComparison.OrdinalIgnoreCase)))
                        return h;
                }
                foreach (SaveHeaderInfo h in saves)
                {
                    if (h.HasReservesSav && h.SaveTime > wm) return h;
                }
            }

            // 2. Fallback: prefer newest autoend_ebs_* with reservs.sav
            foreach (SaveHeaderInfo h in saves)
            {
                if (h.HasReservesSav && h.SaveFolderName.StartsWith("autoend_ebs_", StringComparison.OrdinalIgnoreCase))
                    return h;
            }
            // 3. Fallback: prefer autoend_eas_* / missionJustEnded with reservs.sav
            foreach (SaveHeaderInfo h in saves)
            {
                if (h.HasReservesSav && h.MissionJustEnded) return h;
            }
            // 4. Match current day missionID with reservs.sav
            foreach (SaveHeaderInfo h in saves)
            {
                if (h.HasReservesSav &&
                    (string.Equals(h.MissionId, expectedDayNew, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(h.MissionId, expectedDayOld, StringComparison.OrdinalIgnoreCase)))
                    return h;
            }
            // 5. Newest save with reservs.sav
            foreach (SaveHeaderInfo h in saves)
            {
                if (h.HasReservesSav) return h;
            }
            return saves[0];
        }

        private static void MatchSurvivingAndCaptured(
            CampaignState state,
            CampaignEngine engine,
            List<ParsedReserveUnit> surviving,
            List<ParsedReserveUnit> postSkillsUnits,
            CrewReferenceData crewRef,
            VehiclePartsCatalog partsCat,
            AfterActionReport report)
        {
            bool[] usedParsed = new bool[surviving.Count];
            List<RosterUnit> deployed = new List<RosterUnit>();
            foreach (RosterUnit ru in state.Roster)
            {
                if (ru.Deployed && string.Equals(ru.Status, "Active", StringComparison.OrdinalIgnoreCase))
                    deployed.Add(ru);
            }

            // Pass 1: exact tracking ID match (UserName / RegimentName / GroupName == DC_Uxxxx)
            // Pass 2: FullName match fallback
            Dictionary<string, int> matchedIdx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (RosterUnit ru in deployed)
            {
                int found = -1;
                for (int i = 0; i < surviving.Count; i++)
                {
                    if (usedParsed[i]) continue;
                    ParsedReserveUnit p = surviving[i];
                    if (string.Equals(p.UserName, ru.Id, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(p.RegimentName, ru.Id, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(p.GroupName, ru.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        found = i;
                        break;
                    }
                }
                if (found >= 0)
                {
                    usedParsed[found] = true;
                    matchedIdx[ru.Id] = found;
                }
            }

            // Pass 1.5: match by surviving persistent crew name overlap (same FullName) so losing
            // one sibling gun/tank/squad never shifts kills/veterans onto the wrong RosterUnit!
            foreach (RosterUnit ru in deployed)
            {
                if (matchedIdx.ContainsKey(ru.Id)) continue;
                if (ru.Crew == null || ru.Crew.Count == 0) continue;
                HashSet<string> knownNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (CrewMemberState cm in ru.Crew)
                {
                    if (cm != null && !cm.IsFreshRecruit && !string.IsNullOrEmpty(cm.FirstName))
                        knownNames.Add(cm.FullNameDisplay);
                }
                if (knownNames.Count == 0) continue;

                int bestIdx = -1;
                int bestOverlap = 0;
                for (int i = 0; i < surviving.Count; i++)
                {
                    if (usedParsed[i]) continue;
                    ParsedReserveUnit p = surviving[i];
                    if (!string.Equals(UnitCatalog.NormalizeFullName(p.UnitPath), ru.FullName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    int overlap = 0;
                    foreach (ParsedCrewMember pcm in p.Crew)
                    {
                        if (pcm.DisplayFullName.Length > 0 && knownNames.Contains(pcm.DisplayFullName))
                            overlap++;
                    }
                    if (overlap > bestOverlap)
                    {
                        bestOverlap = overlap;
                        bestIdx = i;
                    }
                }
                if (bestIdx >= 0)
                {
                    usedParsed[bestIdx] = true;
                    matchedIdx[ru.Id] = bestIdx;
                }
            }

            // Pass 2: FullName fallback (preferring entries with surviving crew over empty shells)
            foreach (RosterUnit ru in deployed)
            {
                if (matchedIdx.ContainsKey(ru.Id)) continue;
                int found = -1;
                for (int i = 0; i < surviving.Count; i++)
                {
                    if (usedParsed[i]) continue;
                    ParsedReserveUnit p = surviving[i];
                    if (!string.Equals(UnitCatalog.NormalizeFullName(p.UnitPath), ru.FullName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (p.Crew.Count > 0)
                    {
                        found = i;
                        break;
                    }
                    if (found < 0) found = i;
                }
                if (found >= 0)
                {
                    usedParsed[found] = true;
                    matchedIdx[ru.Id] = found;
                }
            }

            foreach (RosterUnit ru in deployed)
            {
                UnitBattleOutcome uo = new UnitBattleOutcome();
                uo.RosterId = ru.Id;
                uo.DisplayName = ru.DisplayName;
                uo.FullName = ru.FullName;
                uo.CrewBefore = ru.CurrentCrew;
                uo.OldVetLevel = ru.VeteranLevel;

                int idx;
                if (matchedIdx.TryGetValue(ru.Id, out idx))
                {
                    ParsedReserveUnit p = surviving[idx];
                    bool isDet = IsDetachment(ru);
                    string unitCountry = !string.IsNullOrEmpty(ru.Country) ? ru.Country : ExtractCountryFromHumanPath(ru.FullName, engine.PlayerFaction.CountryCode);
                    bool isForeignCaptured = !isDet && !string.IsNullOrEmpty(unitCountry) &&
                        !string.Equals(unitCountry, engine.PlayerFaction.CountryCode, StringComparison.OrdinalIgnoreCase);
                    // ToW:RA's reservs.sav ALWAYS strips crew to 0 (blk 00-00-00-00-FF-FF-FF-FF)
                    // on foreign-country vehicles (e.g. captured Pz III J in Soviet army) even when
                    // completely undamaged & unengaged! Do NOT treat that as "crew wiped"!
                    bool foreignCrewStripped = isForeignCaptured && !p.WasKilled && p.Crew.Count == 0;

                    uo.CrewAfter = foreignCrewStripped
                        ? uo.CrewBefore
                        : Math.Min(ru.MaxCrew, Math.Max(0, p.Crew.Count));
                    uo.KillsDelta = Math.Max(0, p.TotalKills);
                    uo.HumanKillsDelta = Math.Max(0, p.HumanKills);
                    uo.VehicleKillsDelta = Math.Max(0, p.VehicleKills);
                    uo.LightVehicleKillsDelta = Math.Max(0, p.LightVehicleKills);
                    uo.TankKillsDelta = Math.Max(0, p.TankKills);
                    uo.SpgKillsDelta = Math.Max(0, p.SpgKills);
                    uo.EmplacedKillsDelta = Math.Max(0, p.EmplacedKills);
                    uo.CapturesDelta = Math.Max(0, p.Captures);
                    uo.MenLostDelta = Math.Max(0, uo.CrewBefore - uo.CrewAfter);
                    uo.LeadPersonName = foreignCrewStripped ? ru.LeadPersonName : p.DisplayPersonLead;
                    report.TotalEnemyKills += uo.KillsDelta;
                    report.TotalEnemyHumanKills += uo.HumanKillsDelta;
                    report.TotalEnemyVehicleKills += uo.VehicleKillsDelta;
                    report.TotalEnemyEmplacedKills += uo.EmplacedKillsDelta;
                    report.TotalPlayerMenLost += uo.MenLostDelta;

                    List<DamagedPartState> realBroken = (!isDet && partsCat != null && p.DamagedPartIndices.Count > 0)
                        ? partsCat.ResolveParts(ru.FullName, p.DamagedPartIndices, ru.BaseCost, state.CurrentDay)
                        : new List<DamagedPartState>();

                    if (p.WasKilled)
                    {
                        if (report.Victory && !isDet)
                        {
                            uo.Outcome = "Damaged";
                            uo.BrokenParts = realBroken;
                            if (realBroken.Count > 0)
                            {
                                uo.DamageRepairPct = VehiclePartsCatalog.ComputeTotalRepairPercent(realBroken);
                                uo.DamageSeverity = uo.DamageRepairPct + "%";
                                List<string> pNames = new List<string>();
                                foreach (DamagedPartState bp in realBroken)
                                {
                                    pNames.Add(bp.DisplayName);
                                    uo.DamagedParts.Add(bp.DisplayName);
                                }
                                uo.DamageSummary = string.Join("、", pNames.ToArray());
                            }
                            else
                            {
                                uo.DamageRepairPct = 75;
                                uo.DamageSeverity = "75%";
                                uo.DamageSummary = Loc.T("msg.dmg_destroyed_tow");
                                uo.DamagedParts.Add(Loc.T("part.hull_critical"));
                            }
                        }
                        else
                        {
                            uo.Outcome = "Lost";
                            uo.BrokenParts = realBroken;
                            uo.DamageRepairPct = 100;
                            uo.DamageSeverity = "击毁报废";
                            uo.DamageSummary = Loc.T("msg.dmg_destroyed_total");
                        }
                    }
                    else if (p.Crew.Count == 0 && isDet)
                    {
                        uo.Outcome = "Lost";
                        uo.DamageSeverity = "-";
                        uo.DamageSummary = string.Empty;
                    }
                    else if (realBroken.Count > 0)
                    {
                        uo.Outcome = "Damaged";
                        uo.BrokenParts = realBroken;
                        uo.DamageRepairPct = VehiclePartsCatalog.ComputeTotalRepairPercent(realBroken);
                        uo.DamageSeverity = uo.DamageRepairPct + "%";
                        List<string> pNames = new List<string>();
                        foreach (DamagedPartState bp in realBroken)
                        {
                            pNames.Add(bp.DisplayName);
                            uo.DamagedParts.Add(bp.DisplayName);
                        }
                        uo.DamageSummary = string.Join("、", pNames.ToArray());
                    }
                    else if (p.WasDamaged)
                    {
                        uo.Outcome = "Damaged";
                        int flagCount = p.DamagedFlagIndices.Count + p.DamagedVisibleFlagIndices.Count;
                        int flagPct = Math.Min(60, Math.Max(10, flagCount * 10));
                        uo.DamageRepairPct = flagPct;
                        uo.DamageSeverity = flagPct + "%";
                        foreach (int fi in p.DamagedFlagIndices) uo.DamagedParts.Add(Loc.F("part.flag_damage", fi));
                        foreach (int fi in p.DamagedVisibleFlagIndices)
                        {
                            if (!p.DamagedFlagIndices.Contains(fi)) uo.DamagedParts.Add(Loc.F("part.flag_cosmetic", fi));
                        }
                        uo.DamageSummary = Loc.F("msg.dmg_flag_summary", flagCount);
                    }
                    else if (p.Crew.Count == 0 && !isDet && !foreignCrewStripped)
                    {
                        // Heavy weapon/vehicle itself is UNDAMAGED (no WasKilled, no BrokenParts, no bWasDamaged).
                        // Pure crew casualties do NOT count as damage to the weapon/vehicle itself!
                        if (report.Victory)
                        {
                            uo.Outcome = "Survived";
                            uo.DamageSeverity = "完好";
                            uo.DamageSummary = string.Empty;
                        }
                        else
                        {
                            uo.Outcome = "Lost";
                            uo.DamageSeverity = "遗弃";
                            uo.DamageSummary = string.Empty;
                        }
                    }
                    else
                    {
                        // Crew losses alone never count as damage to the vehicle/weapon itself!
                        uo.Outcome = "Survived";
                        uo.DamageSeverity = isDet ? "-" : "完好";
                        uo.DamageSummary = string.Empty;
                    }

                    if (uo.Outcome == "Damaged")
                    {
                        int pct = uo.DamageRepairPct;
                        if (pct <= 0)
                        {
                            pct = uo.BrokenParts.Count > 0
                                ? VehiclePartsCatalog.ComputeTotalRepairPercent(uo.BrokenParts)
                                : 20;
                        }
                        uo.DamageRepairPct = pct;
                        uo.EstimatedRepairAp = VehiclePartsCatalog.ComputeRepairResourceCost(ru.BaseCost, pct);
                    }

                    if (uo.Outcome == "Lost")
                    {
                        if (IsVehicleUnit(ru.Classification, ru.FullName)) report.TotalPlayerVehiclesLost++;
                        else if (IsEmplacedWeaponUnit(ru.Classification, ru.FullName)) report.TotalPlayerEmplacedLost++;
                    }

                    // Promote veteran based on survived battles & kills (skip if crew wiped)
                    int promo = ru.VeteranLevel;
                    if (uo.CrewAfter > 0)
                    {
                        int newBattles = ru.BattlesSurvived + 1;
                        int newKills = ru.Kills + uo.KillsDelta;
                        if (promo < 3 && (newBattles >= 5 || newKills >= 12)) promo = 3;
                        else if (promo < 2 && (newBattles >= 2 || newKills >= 4)) promo = 2;
                        else if (promo < 1 && newBattles >= 1) promo = 1;
                    }
                    uo.NewVetLevel = promo;

                    if (IsVehicleUnit(ru.Classification, ru.FullName))
                    {
                        SyncUnitTacticalNumber(ru, p, uo);
                    }

                    // Sync individual persistent crew members (identity, skills, ranks, medals, skins, kills)
                    // and archive any missing veterans into FallenCrew!
                    // For foreign/captured vehicles whose crew was stripped by ToW:RA's reserve serializer,
                    // preserve the pre-battle crew verbatim instead of falsely marking them KIA.
                    if (foreignCrewStripped)
                    {
                        if (ru.Crew != null)
                        {
                            foreach (CrewMemberState oldM in ru.Crew)
                            {
                                if (oldM != null)
                                {
                                    CrewMemberState keep = oldM.Clone();
                                    keep.MissionsCarried = Math.Max(1, keep.MissionsCarried + 1);
                                    uo.SurvivingCrew.Add(keep);
                                }
                            }
                        }
                    }
                    else
                    {
                        SyncUnitCrewSnapshots(ru, p, postSkillsUnits, crewRef, engine.Units, engine.PlayerFaction.CountryCode, state.CurrentDay, uo);
                    }
                }
                else
                {
                    // Unit did not appear in reservs.sav:
                    uo.Outcome = "Lost";
                    if (IsVehicleUnit(ru.Classification, ru.FullName)) report.TotalPlayerVehiclesLost++;
                    else if (IsEmplacedWeaponUnit(ru.Classification, ru.FullName)) report.TotalPlayerEmplacedLost++;
                    uo.DamageSeverity = "击毁报废";
                    uo.DamageSummary = Loc.T("msg.dmg_missing_total");
                    uo.CrewAfter = 0;
                    uo.MenLostDelta = Math.Max(0, uo.CrewBefore);
                    report.TotalPlayerMenLost += uo.MenLostDelta;
                    uo.NewVetLevel = ru.VeteranLevel;
                    if (ru.Crew != null)
                    {
                        foreach (CrewMemberState oldM in ru.Crew)
                        {
                            if (oldM != null && !oldM.IsFreshRecruit && !string.IsNullOrEmpty(oldM.FirstName))
                            {
                                CrewMemberState fallen = oldM.Clone();
                                fallen.Alive = false;
                                fallen.FallenOnDay = state.CurrentDay;
                                uo.FallenCrew.Add(fallen);
                            }
                        }
                    }
                }

                report.UnitOutcomes.Add(uo);
            }

            // Remaining unmatched surviving units from reservs.sav => Captured enemy equipment! (Phase 2 T2.1.2)
            string playerCountry = engine.PlayerFaction.CountryCode;
            for (int i = 0; i < surviving.Count; i++)
            {
                if (usedParsed[i]) continue;
                ParsedReserveUnit p = surviving[i];
                if (string.IsNullOrEmpty(p.UnitPath)) continue;
                if (p.UnitPath.StartsWith("__", StringComparison.Ordinal)) continue;
                if (string.IsNullOrEmpty(p.Country)) continue;
                if (string.Equals(p.Classification, "human", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.Classification, "detachment", StringComparison.OrdinalIgnoreCase))
                    continue;

                bool foreignCountry = !string.Equals(p.Country, playerCountry, StringComparison.OrdinalIgnoreCase);
                if (!foreignCountry) continue;

                UnitCatalogEntry info = engine.Units != null ? engine.Units.Find(p.UnitPath) : null;
                int estCost = info != null ? info.Cost : (p.Cost > 0 ? p.Cost : 180);

                CapturedLootItem loot = new CapturedLootItem();
                loot.FullName = UnitCatalog.NormalizeFullName(p.UnitPath);
                loot.DisplayName = info != null ? info.DisplayName : p.XmlName;
                loot.Classification = p.Classification;
                loot.Country = p.Country;
                loot.EstimatedCost = estCost;
                loot.CrewCount = p.Crew.Count;
                loot.SellMpValue = Math.Max(3, (int)Math.Floor(estCost * 0.50));
                loot.KeepInRoster = true;
                if (IsVehicleUnit(p.Classification, loot.FullName))
                {
                    if (p.PaintNumbers != null && p.PaintNumbers.Count > 0)
                    {
                        foreach (VehiclePaintNumber pn in p.PaintNumbers)
                            loot.PaintNumbers.Add(new VehiclePaintNumber { Name = pn.Name, Number = pn.Number });
                    }
                    loot.TacticalNumber = ResolveDisplayTacticalNumber(string.Empty, p.GuiRegimentName, p.PaintNumbers);
                }
                if (partsCat != null && p.DamagedPartIndices.Count > 0)
                {
                    loot.BrokenParts = partsCat.ResolveParts(loot.FullName, p.DamagedPartIndices, estCost, state.CurrentDay);
                }
                // Preserve any player-faction crew who captured this enemy vehicle/gun!
                for (int ci = 0; ci < p.Crew.Count; ci++)
                {
                    ParsedCrewMember pcm = p.Crew[ci];
                    string cCountry = ExtractCountryFromHumanPath(pcm.FullName, playerCountry);
                    string rName = crewRef != null ? crewRef.GetRankNameById(cCountry, pcm.RankId) : string.Empty;
                    string lootJob = pcm.Job;
                    if (string.IsNullOrEmpty(lootJob) && info != null && info.CrewSlots != null && ci < info.CrewSlots.Count)
                        lootJob = info.CrewSlots[ci].Job;
                    loot.CapturedCrew.Add(new CrewMemberState
                    {
                        SlotIndex = ci,
                        Job = lootJob ?? string.Empty,
                        HumanUnitPath = pcm.FullName,
                        PresetName = pcm.PresetName,
                        NameKey = pcm.NameKey,
                        FirstName = pcm.FirstName,
                        PresetLastName = pcm.PresetLastName,
                        LastNameKey = pcm.LastNameKey,
                        LastName = pcm.LastName,
                        PresetFace = pcm.PresetFace,
                        HeadSkinName = pcm.HeadSkinName,
                        HumanSkin = pcm.HumanSkin,
                        Rank = rName,
                        RankId = pcm.RankId,
                        Level = pcm.SkillLevel,
                        Accuracy = pcm.Accuracy,
                        Driver = pcm.Driver,
                        Gunlayer = pcm.Gunlayer,
                        Leadership = pcm.Leadership,
                        LeadershipStore = pcm.LeadershipStore,
                        Scout = pcm.Scout,
                        Intelligence = pcm.Intelligence,
                        Experience = pcm.Experience,
                        ExperienceBattle = pcm.ExperienceBattle,
                        ExperienceBonus = pcm.ExperienceBonus,
                        ExperiencePrevMission = pcm.ExperiencePrevMission,
                        AwardIds = pcm.AwardIds != null ? new List<int>(pcm.AwardIds) : new List<int>(),
                        MissionsCarried = Math.Max(1, pcm.MissionsCarried),
                        Health = pcm.Health > 0 ? pcm.Health : 100,
                        Alive = true,
                        IsFreshRecruit = false
                    });
                }
                report.CapturedLoot.Add(loot);
            }
        }

        private static void BuildManualFallbackOutcomes(CampaignState state, AfterActionReport report)
        {
            foreach (RosterUnit ru in state.Roster)
            {
                if (!ru.Deployed || !string.Equals(ru.Status, "Active", StringComparison.OrdinalIgnoreCase))
                    continue;
                report.UnitOutcomes.Add(new UnitBattleOutcome
                {
                    RosterId = ru.Id,
                    DisplayName = ru.DisplayName,
                    FullName = ru.FullName,
                    Outcome = "Survived",
                    CrewBefore = ru.CurrentCrew,
                    CrewAfter = ru.CurrentCrew,
                    OldVetLevel = ru.VeteranLevel,
                    NewVetLevel = Math.Min(3, ru.VeteranLevel + (ru.BattlesSurvived >= 1 ? 1 : 0))
                });
            }
        }

        public static void ComputeRewards(CampaignState state, AfterActionReport report)
        {
            double diffMult = 1.0;
            if (string.Equals(state.Difficulty, "Easy", StringComparison.OrdinalIgnoreCase)) diffMult = 1.25;
            else if (string.Equals(state.Difficulty, "Hard", StringComparison.OrdinalIgnoreCase)) diffMult = 0.85;

            int dayFactor = Math.Min(25, state.CurrentDay);
            if (report.Victory)
            {
                // MpReward = RP (Resources, now funds recruitment, repairs, support & gear)
                // RpReward = TP (Tech Points)
                // ApReward = MP (Manpower, 1/man infantry, 2/man technical, +1/man Ace)
                report.MpReward = (int)((300 + dayFactor * 42 + report.TotalEnemyKills * 12) * diffMult);
                report.RpReward = (int)Math.Round((4.0 + (dayFactor / 3.0)) * diffMult);
                report.ApReward = Math.Max(12, (int)Math.Round((24.0 + dayFactor * 1.5) * diffMult));
            }
            else
            {
                // Defeat still grants modest emergency reinforcement stipend so player is never soft-locked
                report.MpReward = (int)((160 + dayFactor * 18) * diffMult);
                report.RpReward = Math.Max(1, (int)Math.Round(2.0 * diffMult));
                report.ApReward = Math.Max(8, (int)Math.Round((14.0 + dayFactor * 0.8) * diffMult));
            }
        }

        public static void ApplyAfterAction(CampaignState state, CampaignEngine engine, AfterActionReport report, string gameRoot, bool advanceDay)
        {
            if (report.Victory) state.TotalWins++;
            else state.TotalLosses++;

            int lostCount = 0;
            int dmgCount = 0;
            int vehiclesLost = 0;
            int emplacedLost = 0;
            int deployedCount = report.UnitOutcomes.Count;
            List<string> damagedDetails = new List<string>();
            List<BattleUnitLossRecord> lostUnits = new List<BattleUnitLossRecord>();
            List<BattleUnitLossRecord> damagedUnits = new List<BattleUnitLossRecord>();
            List<BattleFallenSoldierRecord> fallenSoldiers = new List<BattleFallenSoldierRecord>();
            MapEntryDef curMap = engine.GetCurrentMap(state);
            string mapNameZh = curMap != null ? curMap.NameZh : state.CurrentMapId;

            Dictionary<string, RosterUnit> byId = new Dictionary<string, RosterUnit>(StringComparer.OrdinalIgnoreCase);
            foreach (RosterUnit u in state.Roster) byId[u.Id] = u;

            foreach (UnitBattleOutcome uo in report.UnitOutcomes)
            {
                RosterUnit u;
                if (!byId.TryGetValue(uo.RosterId, out u)) continue;
                int menLost = Math.Max(0, uo.MenLostDelta > 0 ? uo.MenLostDelta : (uo.CrewBefore - uo.CrewAfter));
                if (string.Equals(uo.Outcome, "Lost", StringComparison.OrdinalIgnoreCase))
                {
                    if (IsVehicleUnit(u.Classification, u.FullName)) vehiclesLost++;
                    else if (IsEmplacedWeaponUnit(u.Classification, u.FullName)) emplacedLost++;
                    damagedDetails.Add(Loc.F("msg.dmg_detail_destroyed", u.DisplayName));
                    lostUnits.Add(new BattleUnitLossRecord
                    {
                        UnitId = u.Id,
                        DisplayName = u.DisplayName,
                        FullName = u.FullName,
                        Classification = u.Classification ?? string.Empty,
                        Outcome = "Lost",
                        CrewBefore = uo.CrewBefore,
                        CrewAfter = 0,
                        VeteranLevel = u.VeteranLevel,
                        BattlesSurvived = u.BattlesSurvived,
                        Kills = u.Kills,
                        LeadPersonName = u.LeadPersonName ?? string.Empty,
                        DamageSeverity = "击毁报废",
                        DamageSummary = string.Empty
                    });
                    if (u.Crew != null)
                    {
                        foreach (CrewMemberState cm in u.Crew)
                        {
                            if (cm != null && !cm.IsFreshRecruit && !string.IsNullOrEmpty(cm.FirstName))
                                fallenSoldiers.Add(BuildFallenSoldierRecord(u, cm, true));
                        }
                    }
                    state.Roster.Remove(u);
                    lostCount++;
                }
                else if (string.Equals(uo.Outcome, "Damaged", StringComparison.OrdinalIgnoreCase))
                {
                    string sum = !string.IsNullOrEmpty(uo.DamageSummary) ? uo.DamageSummary : Loc.T("msg.dmg_pending_repair");
                    u.Status = "Damaged";
                    u.DamageSummary = sum;
                    u.DamagedParts = uo.DamagedParts != null ? new List<string>(uo.DamagedParts) : new List<string>();
                    if (u.BrokenParts == null) u.BrokenParts = new List<DamagedPartState>();
                    if (uo.BrokenParts != null && uo.BrokenParts.Count > 0)
                    {
                        HashSet<int> existingIdx = new HashSet<int>();
                        foreach (DamagedPartState ep in u.BrokenParts) existingIdx.Add(ep.PartIndex);
                        foreach (DamagedPartState np in uo.BrokenParts)
                        {
                            if (existingIdx.Add(np.PartIndex)) u.BrokenParts.Add(np);
                        }
                    }
                    int dmgPct = u.BrokenParts.Count > 0
                        ? VehiclePartsCatalog.ComputeTotalRepairPercent(u.BrokenParts)
                        : (uo.DamageRepairPct > 0 ? uo.DamageRepairPct : 20);
                    string sev = dmgPct + "%";
                    u.DamageRepairPct = dmgPct;
                    u.DamageSeverity = sev;
                    if (u.DamageHistory == null) u.DamageHistory = new List<VehicleDamageRecord>();
                    int estRp = VehiclePartsCatalog.ComputeRepairResourceCost(u.BaseCost, dmgPct);
                    u.DamageHistory.Add(new VehicleDamageRecord
                    {
                        Day = state.CurrentDay,
                        Mode = state.CurrentMode ?? string.Empty,
                        MapNameZh = mapNameZh,
                        EventType = "战损",
                        Severity = sev,
                        CrewBefore = uo.CrewBefore,
                        CrewAfter = uo.CrewAfter,
                        CrewLost = menLost,
                        DamagedParts = new List<string>(u.DamagedParts),
                        RepairApCost = estRp,
                        Note = sum,
                        TimestampUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm")
                    });
                    damagedDetails.Add(string.Format("{0}({1}: {2})", u.DisplayName, sev, sum));
                    damagedUnits.Add(new BattleUnitLossRecord
                    {
                        UnitId = u.Id,
                        DisplayName = u.DisplayName,
                        FullName = u.FullName,
                        Classification = u.Classification ?? string.Empty,
                        Outcome = "Damaged",
                        CrewBefore = uo.CrewBefore,
                        CrewAfter = Math.Max(0, uo.CrewAfter),
                        VeteranLevel = Math.Max(u.VeteranLevel, uo.NewVetLevel),
                        BattlesSurvived = u.BattlesSurvived + 1,
                        Kills = u.Kills + uo.KillsDelta,
                        LeadPersonName = u.LeadPersonName ?? string.Empty,
                        DamageSeverity = sev,
                        DamageSummary = sum
                    });
                    u.Deployed = false;
                    u.CurrentCrew = Math.Max(0, uo.CrewAfter);
                    u.Kills += uo.KillsDelta;
                    u.HumanKills += uo.HumanKillsDelta;
                    u.VehicleKills += uo.VehicleKillsDelta;
                    u.EmplacedKills += uo.EmplacedKillsDelta;
                    u.TotalLossesMen += menLost;
                    u.BattlesSurvived++;
                    u.VeteranLevel = Math.Max(u.VeteranLevel, uo.NewVetLevel);
                    if (!string.IsNullOrEmpty(uo.TacticalNumber))
                        u.TacticalNumber = uo.TacticalNumber;
                    if (uo.PaintNumbers != null && uo.PaintNumbers.Count > 0)
                        u.PaintNumbers = ClonePaintNumbers(uo.PaintNumbers);
                    if (uo.CrewAfter <= 0)
                    {
                        // Crew completely lost/abandoned: clear active roster so reinforcement recruits fresh crew.
                        u.Crew = new List<CrewMemberState>();
                        u.LeadPersonName = string.Empty;
                    }
                    else if (uo.SurvivingCrew.Count > 0)
                    {
                        u.Crew = uo.SurvivingCrew;
                        if (!string.IsNullOrEmpty(uo.LeadPersonName)) u.LeadPersonName = uo.LeadPersonName;
                    }
                    if (uo.FallenCrew.Count > 0)
                    {
                        if (u.FallenCrew == null) u.FallenCrew = new List<CrewMemberState>();
                        u.FallenCrew.AddRange(uo.FallenCrew);
                        foreach (CrewMemberState fc in uo.FallenCrew)
                            fallenSoldiers.Add(BuildFallenSoldierRecord(u, fc, false));
                    }
                    dmgCount++;
                }
                else
                {
                    u.Status = "Active";
                    if (uo.CrewAfter <= 0 && !IsDetachment(u))
                    {
                        // Undamaged weapon/vehicle lost all crew — stay Active (0 AP), require reinforce/transfer before deploy
                        u.CurrentCrew = 0;
                        u.Deployed = false;
                        u.Crew = new List<CrewMemberState>();
                        u.LeadPersonName = string.Empty;
                    }
                    else
                    {
                        u.CurrentCrew = Math.Max(1, uo.CrewAfter);
                        if (uo.SurvivingCrew.Count > 0) u.Crew = uo.SurvivingCrew;
                        if (!string.IsNullOrEmpty(uo.LeadPersonName)) u.LeadPersonName = uo.LeadPersonName;
                    }
                    u.Kills += uo.KillsDelta;
                    u.HumanKills += uo.HumanKillsDelta;
                    u.VehicleKills += uo.VehicleKillsDelta;
                    u.EmplacedKills += uo.EmplacedKillsDelta;
                    u.TotalLossesMen += menLost;
                    u.BattlesSurvived++;
                    u.VeteranLevel = Math.Max(u.VeteranLevel, uo.NewVetLevel);
                    if (!string.IsNullOrEmpty(uo.TacticalNumber))
                        u.TacticalNumber = uo.TacticalNumber;
                    if (uo.PaintNumbers != null && uo.PaintNumbers.Count > 0)
                        u.PaintNumbers = ClonePaintNumbers(uo.PaintNumbers);
                    if (uo.FallenCrew.Count > 0)
                    {
                        if (u.FallenCrew == null) u.FallenCrew = new List<CrewMemberState>();
                        u.FallenCrew.AddRange(uo.FallenCrew);
                        foreach (CrewMemberState fc in uo.FallenCrew)
                            fallenSoldiers.Add(BuildFallenSoldierRecord(u, fc, false));
                    }
                }
            }

            report.TotalPlayerVehiclesLost = vehiclesLost;
            report.TotalPlayerEmplacedLost = emplacedLost;

            state.TotalKills += report.TotalEnemyKills;
            state.TotalHumanKills += report.TotalEnemyHumanKills;
            state.TotalVehicleKills += report.TotalEnemyVehicleKills;
            state.TotalEmplacedKills += report.TotalEnemyEmplacedKills;
            state.TotalMenLost += report.TotalPlayerMenLost;
            state.TotalVehiclesLost += vehiclesLost;
            state.TotalEmplacedLost += emplacedLost;

            // Process captured enemy loot (keep in roster OR sell for MP)
            int lootMp = 0;
            int keptLoot = 0;
            foreach (CapturedLootItem loot in report.CapturedLoot)
            {
                if (loot.KeepInRoster)
                {
                    RosterUnit cap = CampaignEngine.CreateRosterUnit(state, loot.FullName, engine.Units, true);
                    cap.DisplayName = loot.DisplayName;
                    cap.BaseCost = loot.EstimatedCost;
                    cap.Deployed = false;
                    cap.TacticalNumber = loot.TacticalNumber ?? string.Empty;
                    cap.PaintNumbers = ClonePaintNumbers(loot.PaintNumbers);
                    if (loot.CapturedCrew != null && loot.CapturedCrew.Count > 0)
                    {
                        cap.Crew = new List<CrewMemberState>(loot.CapturedCrew);
                        cap.CurrentCrew = Math.Min(cap.MaxCrew, cap.Crew.Count);
                        cap.LeadPersonName = cap.Crew[0].FullNameDisplay;
                    }
                    else
                    {
                        // Captured empty gun/HMG shell: keep CurrentCrew=0 until player clicks Reinforce (补员)
                        cap.CurrentCrew = 0;
                        cap.Crew = new List<CrewMemberState>();
                    }
                    if (loot.BrokenParts != null && loot.BrokenParts.Count > 0)
                    {
                        cap.BrokenParts = new List<DamagedPartState>(loot.BrokenParts);
                        cap.Status = "Damaged";
                        cap.DamageRepairPct = VehiclePartsCatalog.ComputeTotalRepairPercent(cap.BrokenParts);
                        cap.DamageSeverity = cap.DamageRepairPct + "%";
                        List<string> bpNames = new List<string>();
                        foreach (DamagedPartState bp in cap.BrokenParts) bpNames.Add(bp.DisplayName);
                        cap.DamagedParts = bpNames;
                        cap.DamageSummary = string.Join("、", bpNames.ToArray());
                    }
                    cap.DamageHistory.Add(new VehicleDamageRecord
                    {
                        Day = state.CurrentDay,
                        Mode = state.CurrentMode ?? string.Empty,
                        MapNameZh = mapNameZh,
                        EventType = "缴获",
                        Severity = cap.BrokenParts.Count > 0 ? cap.DamageSeverity : (cap.CurrentCrew > 0 ? "完好" : "待配员"),
                        CrewBefore = 0,
                        CrewAfter = cap.CurrentCrew,
                        CrewLost = 0,
                        DamagedParts = cap.DamagedParts != null ? new List<string>(cap.DamagedParts) : new List<string>(),
                        Note = cap.BrokenParts.Count > 0
                            ? Loc.F("msg.capture_note_damaged", cap.DamageSummary)
                            : Loc.T(cap.CurrentCrew > 0 ? "msg.capture_note_crewed" : "msg.capture_note_empty"),
                        TimestampUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm")
                    });
                    state.Roster.Add(cap);
                    keptLoot++;
                }
                else
                {
                    lootMp += loot.SellMpValue;
                }
            }

            // Deduct off-map support charges using exact [DC_SUP_REM] telemetry when present;
            // fall back to conservative 1-charge drain only when log telemetry is unavailable.
            ApplySupportChargeUsage(state, report, gameRoot);

            state.Mp += report.MpReward + lootMp;
            state.Rp += report.RpReward;
            state.Ap += report.ApReward;

            state.History.Add(new BattleRecord
            {
                Day = state.CurrentDay,
                Mode = state.CurrentMode,
                MapId = state.CurrentMapId,
                MapNameZh = mapNameZh,
                Victory = report.Victory,
                PlayerDeployed = deployedCount,
                PlayerLost = lostCount,
                PlayerDamaged = dmgCount,
                DamagedDetails = damagedDetails,
                LostUnits = lostUnits,
                DamagedUnits = damagedUnits,
                FallenSoldiers = fallenSoldiers,
                DestroyedEnemyEquipment = report.DestroyedEnemyEquipment != null
                    ? new List<BattleDestroyedEquipmentRecord>(report.DestroyedEnemyEquipment)
                    : new List<BattleDestroyedEquipmentRecord>(),
                EnemyKills = report.TotalEnemyKills,
                EnemyHumanKills = report.TotalEnemyHumanKills,
                EnemyVehicleKills = report.TotalEnemyVehicleKills,
                EnemyEmplacedKills = report.TotalEnemyEmplacedKills,
                PlayerMenLost = report.TotalPlayerMenLost,
                PlayerVehiclesLost = vehiclesLost,
                PlayerEmplacedLost = emplacedLost,
                CapturedCount = keptLoot,
                MpEarned = report.MpReward + lootMp,
                RpEarned = report.RpReward,
                ApEarned = report.ApReward,
                TimestampUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm")
            });

            if (advanceDay)
            {
                AiDirector.AdvanceEnemyResearchAfterBattle(state, engine.EnemyFaction, engine.Units, report.Victory);
                state.CurrentDay++;
                state.CurrentMissionGenerated = false;
                state.LastMissionSaveWatermark = string.Empty;
                state.CurrentMissionEnemyHeavy = new List<MissionEnemyHeavyManifest>();
                CampaignEngine.RollDailyBattle(state, engine.Theater, gameRoot, false);
            }
            else
            {
                state.CurrentMissionGenerated = false;
            }
        }

        private static void SyncUnitCrewSnapshots(
            RosterUnit ru,
            ParsedReserveUnit p,
            List<ParsedReserveUnit> postSkillsUnits,
            CrewReferenceData crewRef,
            UnitCatalog units,
            string playerCountry,
            int currentDay,
            UnitBattleOutcome uo)
        {
            if (p == null) return;
            // Even if p.Crew.Count == 0 (all crew killed or abandoned gun), archive previous named veterans into FallenCrew!
            if (p.Crew.Count == 0)
            {
                if (ru.Crew != null)
                {
                    foreach (CrewMemberState pm in ru.Crew)
                    {
                        if (pm != null && !pm.IsFreshRecruit && !string.IsNullOrEmpty(pm.FirstName))
                        {
                            CrewMemberState fallen = pm.Clone();
                            fallen.Alive = false;
                            fallen.FallenOnDay = currentDay;
                            uo.FallenCrew.Add(fallen);
                        }
                    }
                }
                uo.LeadPersonName = string.Empty;
                return;
            }
            bool isDet = IsDetachment(ru);
            UnitCatalogEntry unitInfo = units != null ? units.Find(ru.FullName) : null;

            // Build lookup of post-Skills crew members (across matching unit paths in EAS save) by full name.
            Dictionary<string, ParsedCrewMember> easByName = new Dictionary<string, ParsedCrewMember>(StringComparer.OrdinalIgnoreCase);
            if (postSkillsUnits != null)
            {
                foreach (ParsedReserveUnit eu in postSkillsUnits)
                {
                    if (!string.Equals(UnitCatalog.NormalizeFullName(eu.UnitPath), ru.FullName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    foreach (ParsedCrewMember ecm in eu.Crew)
                    {
                        string key = ecm.DisplayFullName;
                        if (key.Length > 0 && !easByName.ContainsKey(key))
                            easByName[key] = ecm;
                    }
                }
            }

            // Build lookup of previous persistent crew members by full name so we preserve cumulative lifetime kills/missions.
            Dictionary<string, CrewMemberState> prevByName = new Dictionary<string, CrewMemberState>(StringComparer.OrdinalIgnoreCase);
            if (ru.Crew != null)
            {
                foreach (CrewMemberState pm in ru.Crew)
                {
                    if (pm != null && !pm.IsFreshRecruit && !string.IsNullOrEmpty(pm.FirstName))
                    {
                        string k = pm.FullNameDisplay;
                        if (!prevByName.ContainsKey(k)) prevByName[k] = pm;
                    }
                }
            }

            HashSet<string> matchedPrevNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < p.Crew.Count && i < ru.MaxCrew; i++)
            {
                ParsedCrewMember src = p.Crew[i];
                ParsedCrewMember easMatch;
                if (src.DisplayFullName.Length > 0 && easByName.TryGetValue(src.DisplayFullName, out easMatch))
                {
                    // Overlay post-Skills attributes (allocated skill points, promoted rank, newly awarded medals, XP)
                    // while keeping EBS kill deltas intact!
                    int killsKeep = src.Kills;
                    int humanKillsKeep = src.HumanKills;
                    int vehKillsKeep = src.VehicleKills;
                    int lightVehKillsKeep = src.LightVehicleKills;
                    int tankKillsKeep = src.TankKills;
                    int spgKillsKeep = src.SpgKills;
                    int empKillsKeep = src.EmplacedKills;
                    int capKeep = src.Captures;
                    src = easMatch;
                    src.Kills = killsKeep;
                    src.HumanKills = humanKillsKeep;
                    src.VehicleKills = vehKillsKeep;
                    src.LightVehicleKills = lightVehKillsKeep;
                    src.TankKills = tankKillsKeep;
                    src.SpgKills = spgKillsKeep;
                    src.EmplacedKills = empKillsKeep;
                    src.Captures = capKeep;
                }

                CrewMemberState prev = null;
                if (src.DisplayFullName.Length > 0 && prevByName.TryGetValue(src.DisplayFullName, out prev))
                {
                    matchedPrevNames.Add(src.DisplayFullName);
                }

                CrewMemberState cm = new CrewMemberState();
                cm.SlotIndex = i;
                string resolvedJob = !string.IsNullOrEmpty(src.Job) ? src.Job : (prev != null ? prev.Job : string.Empty);
                if (string.IsNullOrEmpty(resolvedJob) && unitInfo != null && unitInfo.CrewSlots != null && i < unitInfo.CrewSlots.Count)
                    resolvedJob = unitInfo.CrewSlots[i].Job;
                if (string.IsNullOrEmpty(resolvedJob))
                    resolvedJob = isDet ? (i == 0 ? "commander" : "infantry") : (i == 0 ? "commander" : "loader");
                cm.Job = resolvedJob.ToLowerInvariant();
                cm.HumanUnitPath = !string.IsNullOrEmpty(src.FullName) ? src.FullName : (prev != null ? prev.HumanUnitPath : string.Empty);
                cm.PresetName = src.PresetName;
                cm.NameKey = src.NameKey;
                cm.FirstName = src.FirstName;
                cm.PresetLastName = src.PresetLastName;
                cm.LastNameKey = src.LastNameKey;
                cm.LastName = src.LastName;
                cm.PresetFace = src.PresetFace;
                cm.HeadSkinName = src.HeadSkinName;
                cm.HumanSkin = src.HumanSkin;

                cm.RankId = src.RankId;
                string crewCountry = ExtractCountryFromHumanPath(cm.HumanUnitPath, playerCountry);
                string rankName = crewRef != null ? crewRef.GetRankNameById(crewCountry, src.RankId) : string.Empty;
                cm.Rank = !string.IsNullOrEmpty(rankName) ? rankName : (prev != null ? prev.Rank : string.Empty);
                cm.Level = src.SkillLevel;
                cm.Accuracy = src.Accuracy;
                cm.Driver = src.Driver;
                cm.Gunlayer = src.Gunlayer;
                cm.Leadership = src.Leadership;
                cm.LeadershipStore = src.LeadershipStore;
                cm.Scout = src.Scout;
                cm.Intelligence = src.Intelligence;
                cm.Experience = src.Experience;
                cm.ExperienceBattle = src.ExperienceBattle;
                cm.ExperienceBonus = src.ExperienceBonus;
                cm.ExperiencePrevMission = src.ExperiencePrevMission;
                cm.AwardIds = src.AwardIds != null ? new List<int>(src.AwardIds) : new List<int>();
                cm.Health = src.Health > 0 ? src.Health : 100;
                cm.Alive = true;
                cm.IsFreshRecruit = false;

                // Lifetime missions & kills accumulate across battles
                cm.MissionsCarried = Math.Max(src.MissionsCarried, (prev != null ? prev.MissionsCarried + 1 : 1));
                if (isDet)
                {
                    cm.Kills = (prev != null ? prev.Kills : 0) + src.Kills;
                    cm.HumanKills = (prev != null ? prev.HumanKills : 0) + src.HumanKills;
                    cm.VehicleKills = (prev != null ? prev.VehicleKills : 0) + src.VehicleKills;
                    cm.LightVehicleKills = (prev != null ? prev.LightVehicleKills : 0) + src.LightVehicleKills;
                    cm.TankKills = (prev != null ? prev.TankKills : 0) + src.TankKills;
                    cm.SpgKills = (prev != null ? prev.SpgKills : 0) + src.SpgKills;
                    cm.EmplacedKills = (prev != null ? prev.EmplacedKills : 0) + src.EmplacedKills;
                    cm.Captures = (prev != null ? prev.Captures : 0) + src.Captures;
                }
                else
                {
                    // For vehicle/gun crew, record battle kill credit cleanly (mirrors vehicle kills on unit)
                    cm.Kills = (prev != null ? prev.Kills : 0) + uo.KillsDelta;
                    cm.HumanKills = (prev != null ? prev.HumanKills : 0) + uo.HumanKillsDelta;
                    cm.VehicleKills = (prev != null ? prev.VehicleKills : 0) + uo.VehicleKillsDelta;
                    cm.LightVehicleKills = (prev != null ? prev.LightVehicleKills : 0) + uo.LightVehicleKillsDelta;
                    cm.TankKills = (prev != null ? prev.TankKills : 0) + uo.TankKillsDelta;
                    cm.SpgKills = (prev != null ? prev.SpgKills : 0) + uo.SpgKillsDelta;
                    cm.EmplacedKills = (prev != null ? prev.EmplacedKills : 0) + uo.EmplacedKillsDelta;
                    cm.Captures = (prev != null ? prev.Captures : 0) + uo.CapturesDelta;
                }

                uo.SurvivingCrew.Add(cm);
            }

            if (uo.SurvivingCrew.Count > 0)
            {
                uo.LeadPersonName = uo.SurvivingCrew[0].FullNameDisplay;
            }

            // Archive any previous named veteran who did not survive this battle!
            foreach (KeyValuePair<string, CrewMemberState> kv in prevByName)
            {
                if (!matchedPrevNames.Contains(kv.Key))
                {
                    CrewMemberState fallen = kv.Value.Clone();
                    fallen.Alive = false;
                    fallen.FallenOnDay = currentDay;
                    uo.FallenCrew.Add(fallen);
                }
            }
        }

        public static bool IsVehicleClass(string classification)
        {
            string c = (classification ?? string.Empty).Trim().ToLowerInvariant();
            return c == "tanks" || c == "tank" || c == "spg" || c == "armoredcar" ||
                   c == "car" || c == "apc" || c == "truck";
        }

        public static bool IsEmplacedWeaponClass(string classification)
        {
            string c = (classification ?? string.Empty).Trim().ToLowerInvariant();
            return c == "artillery" || c == "howitzer" || c == "hmg" || c == "mg" ||
                   c == "flak" || c == "mortar";
        }

        public static bool IsVehicleUnit(string classification, string fullName)
        {
            if (IsVehicleClass(classification)) return true;
            string c = (classification ?? string.Empty).Trim().ToLowerInvariant();
            return c == "flak" && CampaignEngine.IsMotorizedAaPath(fullName);
        }

        public static bool IsEmplacedWeaponUnit(string classification, string fullName)
        {
            string c = (classification ?? string.Empty).Trim().ToLowerInvariant();
            if (c == "flak" && CampaignEngine.IsMotorizedAaPath(fullName)) return false;
            return IsEmplacedWeaponClass(classification);
        }

        private static string ExtractCountryFromHumanPath(string humanUnitPath, string fallbackCountry)
        {
            if (!string.IsNullOrEmpty(humanUnitPath))
            {
                string[] parts = humanUnitPath.Replace('\\', '/').Trim('/').Split('/');
                if (parts.Length >= 2 && !string.IsNullOrEmpty(parts[1]))
                    return parts[1];
            }
            return string.IsNullOrEmpty(fallbackCountry) ? "rus" : fallbackCountry;
        }

        private static void ApplySupportChargeUsage(CampaignState state, AfterActionReport report, string gameRoot)
        {
            if (state == null || state.Supports == null || state.Supports.Count == 0) return;
            if (report == null || !report.HasSupportTelemetry)
            {
                foreach (SupportSlot sup in state.Supports)
                {
                    if (sup.Charges > 0) sup.Charges = Math.Max(0, sup.Charges - 1);
                }
                return;
            }

            SupportPresetCatalog supCat = null;
            if (!string.IsNullOrEmpty(gameRoot))
            {
                string supIni = ModAssetResolver.ResolveReadPath(gameRoot, state.OverlayModName, "Data/Settings/support.ini");
                if (!string.IsNullOrEmpty(supIni))
                    supCat = SupportPresetCatalog.LoadFromFile(supIni);
            }

            List<SupportSlot> mortarSlots = new List<SupportSlot>();
            List<SupportSlot> artSlots = new List<SupportSlot>();
            List<SupportSlot> airSlots = new List<SupportSlot>();
            List<SupportSlot> otherSlots = new List<SupportSlot>();

            foreach (SupportSlot sup in state.Supports)
            {
                if (sup.Charges <= 0) continue;
                string bucket = ClassifySupportBucket(sup, supCat);
                if (bucket == "MORTAR") mortarSlots.Add(sup);
                else if (bucket == "ARTILLERY") artSlots.Add(sup);
                else if (bucket == "AIR") airSlots.Add(sup);
                else otherSlots.Add(sup);
            }

            int overflowM = DeductSupportBucket(mortarSlots, report.RemainingMortarCalls);
            int overflowA = DeductSupportBucket(artSlots, report.RemainingArtilleryCalls);
            DeductSupportBucket(airSlots, report.RemainingAirCalls);

            // If a JetMortar/unclassified slot was counted under Mortar or Artillery by the engine,
            // deduct any remaining spent delta cleanly without overcharging unused slots.
            int extraSpent = overflowM + overflowA;
            if (extraSpent > 0 && otherSlots.Count > 0)
            {
                foreach (SupportSlot sup in otherSlots)
                {
                    if (extraSpent <= 0) break;
                    int take = Math.Min(sup.Charges, extraSpent);
                    sup.Charges -= take;
                    extraSpent -= take;
                }
            }
        }

        private static string ClassifySupportBucket(SupportSlot sup, SupportPresetCatalog supCat)
        {
            string st = string.Empty;
            if (supCat != null && !string.IsNullOrEmpty(sup.Preset))
            {
                SupportPresetInfo info = supCat.Find(sup.Preset);
                if (info != null && !string.IsNullOrEmpty(info.SupportType))
                    st = info.SupportType.Trim();
            }

            if (string.Equals(st, "Mortar", StringComparison.OrdinalIgnoreCase)) return "MORTAR";
            if (string.Equals(st, "Artillery", StringComparison.OrdinalIgnoreCase)) return "ARTILLERY";
            if (string.Equals(st, "Attack", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(st, "Fighter", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(st, "Bomber", StringComparison.OrdinalIgnoreCase)) return "AIR";
            if (string.Equals(st, "JetMortar", StringComparison.OrdinalIgnoreCase)) return "OTHER";

            string p = (sup.Preset ?? string.Empty).ToLowerInvariant();
            if (p.Contains("plane") || p.Contains("bomber") || p.Contains("divebomber") || p.Contains("fighter") ||
                p.Contains("il_2") || p.Contains("il_10") || p.Contains("pe_2") || p.Contains("hs_129"))
                return "AIR";
            if (p.Contains("bm_13") || p.Contains("nebelwerfer"))
                return "OTHER";
            if (p.Contains("mortar") || p.Contains("82mm") || p.Contains("120mm") || p.Contains("81mm"))
                return "MORTAR";
            return "ARTILLERY";
        }

        private static int DeductSupportBucket(List<SupportSlot> slots, int reportedRemaining)
        {
            if (slots == null || slots.Count == 0) return 0;
            int totalInit = 0;
            foreach (SupportSlot s in slots) totalInit += s.Charges;
            int rem = Math.Max(0, reportedRemaining);
            int spent = Math.Max(0, totalInit - rem);
            foreach (SupportSlot s in slots)
            {
                if (spent <= 0) break;
                int take = Math.Min(s.Charges, spent);
                s.Charges -= take;
                spent -= take;
            }
            return spent;
        }

        private static bool IsDetachment(RosterUnit u)
        {
            return u != null && string.Equals(u.Classification, "detachment", StringComparison.OrdinalIgnoreCase);
        }

        internal static BattleFallenSoldierRecord BuildFallenSoldierRecord(RosterUnit u, CrewMemberState cm, bool unitLost)
        {
            return new BattleFallenSoldierRecord
            {
                UnitId = u != null ? (u.Id ?? string.Empty) : string.Empty,
                UnitDisplayName = u != null ? (u.DisplayName ?? string.Empty) : string.Empty,
                HumanUnitPath = cm.HumanUnitPath ?? string.Empty,
                Country = ExtractCountryFromHumanPath(cm.HumanUnitPath, u != null ? u.Country : string.Empty),
                FullName = cm.FullNameDisplay,
                Job = cm.Job ?? string.Empty,
                Rank = cm.Rank ?? string.Empty,
                RankId = cm.RankId,
                Level = cm.Level,
                MissionsCarried = cm.MissionsCarried,
                Kills = cm.Kills,
                HumanKills = cm.HumanKills,
                VehicleKills = cm.VehicleKills,
                LightVehicleKills = cm.LightVehicleKills,
                TankKills = cm.TankKills,
                SpgKills = cm.SpgKills,
                EmplacedKills = cm.EmplacedKills,
                Captures = cm.Captures,
                AwardIds = cm.AwardIds != null ? new List<int>(cm.AwardIds) : new List<int>(),
                UnitLost = unitLost
            };
        }

        public static void BuildDestroyedEnemyEquipment(CampaignState state, LogReportInfo logReport, AfterActionReport report)
        {
            if (report == null) return;
            report.DestroyedEnemyEquipment = new List<BattleDestroyedEquipmentRecord>();
            if (state == null || logReport == null || !logReport.HasEnemyHeavyTelemetry) return;
            if (state.CurrentMissionEnemyHeavy == null || state.CurrentMissionEnemyHeavy.Count == 0) return;

            Dictionary<string, MissionEnemyHeavyManifest> byGroup = new Dictionary<string, MissionEnemyHeavyManifest>(StringComparer.OrdinalIgnoreCase);
            foreach (MissionEnemyHeavyManifest m in state.CurrentMissionEnemyHeavy)
            {
                if (!string.IsNullOrEmpty(m.GroupName) && !byGroup.ContainsKey(m.GroupName))
                    byGroup[m.GroupName] = m;
            }

            Dictionary<string, int> capturedCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (report.CapturedLoot != null)
            {
                foreach (CapturedLootItem loot in report.CapturedLoot)
                {
                    string key = UnitCatalog.NormalizeFullName(loot.FullName);
                    if (string.IsNullOrEmpty(key)) continue;
                    int prev;
                    capturedCounts.TryGetValue(key, out prev);
                    capturedCounts[key] = prev + 1;
                }
            }

            Dictionary<string, BattleDestroyedEquipmentRecord> grouped = new Dictionary<string, BattleDestroyedEquipmentRecord>(StringComparer.OrdinalIgnoreCase);
            foreach (string grp in logReport.DestroyedEnemyHeavyGroups)
            {
                MissionEnemyHeavyManifest m;
                if (!byGroup.TryGetValue(grp, out m)) continue;
                string key = UnitCatalog.NormalizeFullName(m.FullName);
                int capRem;
                if (capturedCounts.TryGetValue(key, out capRem) && capRem > 0)
                {
                    // Captured loot was reported empty/abandoned or removed; do not double-count as destroyed.
                    capturedCounts[key] = capRem - 1;
                    continue;
                }
                BattleDestroyedEquipmentRecord rec;
                if (!grouped.TryGetValue(key, out rec))
                {
                    rec = new BattleDestroyedEquipmentRecord
                    {
                        FullName = key,
                        DisplayName = string.IsNullOrEmpty(m.DisplayName) ? key : m.DisplayName,
                        Classification = m.Classification ?? string.Empty,
                        Category = m.Category ?? string.Empty,
                        Count = 0
                    };
                    grouped[key] = rec;
                }
                rec.Count++;
            }

            List<BattleDestroyedEquipmentRecord> list = new List<BattleDestroyedEquipmentRecord>(grouped.Values);
            list.Sort(delegate(BattleDestroyedEquipmentRecord a, BattleDestroyedEquipmentRecord b)
            {
                int ra = EnemyEquipmentSortRank(a.Classification);
                int rb = EnemyEquipmentSortRank(b.Classification);
                int cmp = ra.CompareTo(rb);
                if (cmp != 0) return cmp;
                cmp = b.Count.CompareTo(a.Count);
                if (cmp != 0) return cmp;
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });
            report.DestroyedEnemyEquipment = list;
        }

        private static int EnemyEquipmentSortRank(string classification)
        {
            string c = (classification ?? string.Empty).Trim().ToLowerInvariant();
            if (c == "tanks" || c == "tank") return 0;
            if (c == "spg") return 1;
            if (c == "armoredcar" || c == "apc") return 2;
            if (c == "car" || c == "truck") return 3;
            if (c == "artillery" || c == "howitzer") return 4;
            if (c == "flak") return 5;
            if (c == "mortar") return 6;
            if (c == "hmg" || c == "mg") return 7;
            return 8;
        }

        private static List<VehiclePaintNumber> ClonePaintNumbers(List<VehiclePaintNumber> src)
        {
            List<VehiclePaintNumber> dst = new List<VehiclePaintNumber>();
            if (src == null) return dst;
            foreach (VehiclePaintNumber pn in src)
            {
                if (pn != null && !string.IsNullOrEmpty(pn.Name) && pn.Number >= 0)
                    dst.Add(new VehiclePaintNumber { Name = pn.Name, Number = pn.Number });
            }
            return dst;
        }

        private static void SyncUnitTacticalNumber(RosterUnit ru, ParsedReserveUnit p, UnitBattleOutcome uo)
        {
            if (p != null && p.PaintNumbers != null && p.PaintNumbers.Count > 0)
                uo.PaintNumbers = ClonePaintNumbers(p.PaintNumbers);
            else if (ru.PaintNumbers != null && ru.PaintNumbers.Count > 0)
                uo.PaintNumbers = ClonePaintNumbers(ru.PaintNumbers);

            string guiReg = p != null ? (p.GuiRegimentName ?? string.Empty) : string.Empty;
            uo.TacticalNumber = ResolveDisplayTacticalNumber(ru.TacticalNumber, guiReg, uo.PaintNumbers);
        }

        internal static string ResolveDisplayTacticalNumber(string existingDisplay, string guiRegimentName, List<VehiclePaintNumber> numbers)
        {
            int primaryNum = -1;
            if (numbers != null && numbers.Count > 0)
            {
                foreach (VehiclePaintNumber pn in numbers)
                {
                    if (pn != null && string.Equals(pn.Name, "big", StringComparison.OrdinalIgnoreCase) && pn.Number >= 0)
                    {
                        primaryNum = pn.Number;
                        break;
                    }
                }
                if (primaryNum < 0 && numbers[0] != null && numbers[0].Number >= 0)
                    primaryNum = numbers[0].Number;
            }
            if (primaryNum < 0 && !string.IsNullOrWhiteSpace(guiRegimentName))
            {
                int parsedGui;
                if (int.TryParse(guiRegimentName.Trim(), out parsedGui) && parsedGui >= 0)
                    primaryNum = parsedGui;
            }

            if (!string.IsNullOrWhiteSpace(existingDisplay))
            {
                int existingInt;
                if (int.TryParse(existingDisplay.Trim(), out existingInt) && existingInt >= 0)
                {
                    // Preserve leading zeros (e.g. "039") when numeric value matches engine's integer!
                    if (primaryNum < 0 || existingInt == primaryNum)
                        return existingDisplay.Trim();
                }
            }
            if (!string.IsNullOrWhiteSpace(guiRegimentName))
                return guiRegimentName.Trim();
            if (primaryNum >= 0)
                return primaryNum.ToString();
            return existingDisplay ?? string.Empty;
        }
    }
}
