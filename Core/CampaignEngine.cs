using System;
using System.Collections.Generic;
using System.IO;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Handles Unlimited campaign progression, daily random map draw (no immediate repeats),
    /// Attack/Defense alternation, economy (RP/TP/MP), tech unlocking, deployment cap (Tag-CP),
    /// unit purchasing/repair/reinforcement, and delegates crew transfers &amp; AI force planning.
    /// </summary>
    public sealed class CampaignEngine
    {
        public const float AviationSupportTimeoutSeconds = 180f;

        public static bool IsAviationSupportPreset(string preset, ToWRearmedEditor.SupportPresetCatalog supCat)
        {
            if (string.IsNullOrEmpty(preset)) return false;
            if (preset.StartsWith("Recon_", StringComparison.OrdinalIgnoreCase)) return false;

            if (supCat != null)
            {
                ToWRearmedEditor.SupportPresetInfo info = supCat.Find(preset);
                if (info != null && !string.IsNullOrEmpty(info.SupportType))
                {
                    string st = info.SupportType.Trim();
                    if (string.Equals(st, "Attack", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(st, "Bomber", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(st, "Fighter", StringComparison.OrdinalIgnoreCase))
                        return true;
                    return false;
                }
            }

            string p = preset.ToLowerInvariant();
            if (p.StartsWith("battleplane_") || p.StartsWith("bomber_") ||
                p.StartsWith("divebomber_") || p.StartsWith("fighter_"))
                return true;
            return p.Contains("il_2") || p.Contains("il_10") || p.Contains("pe_2") ||
                   p.Contains("hs_129") || p.Contains("ju_87") || p.Contains("ju-87");
        }

        public readonly UnitCatalog Units;
        public readonly FactionConfig PlayerFaction;
        public readonly FactionConfig EnemyFaction;
        public readonly TheaterConfig Theater;
        private readonly Dictionary<string, TechNodeDef> _playerTechById = new Dictionary<string, TechNodeDef>(StringComparer.OrdinalIgnoreCase);

        public CampaignEngine(UnitCatalog units, FactionConfig playerFaction, FactionConfig enemyFaction, TheaterConfig theater)
        {
            Units = units;
            PlayerFaction = playerFaction;
            EnemyFaction = enemyFaction;
            Theater = theater;
            // Always keep tech node MP costs strictly aligned with in-game unit.ini Cost
            FactionData.SyncCostsFromCatalog(PlayerFaction, Units);
            FactionData.SyncCostsFromCatalog(EnemyFaction, Units);
            foreach (TechNodeDef n in playerFaction.TechTree)
            {
                if (!string.IsNullOrEmpty(n.Id)) _playerTechById[n.Id] = n;
            }
        }

        public void SyncRosterCosts(CampaignState st)
        {
            if (st == null || Units == null) return;
            foreach (RosterUnit u in st.Roster)
            {
                UnitCatalogEntry info = Units.Find(u.FullName);
                if (info != null && info.Cost > 0) u.BaseCost = info.Cost;
            }
        }

        public static CampaignState CreateNewCampaign(
            string name,
            string theaterId,
            string playerFactionId,
            string enemyFactionId,
            string difficulty,
            string overlayModName,
            UnitCatalog catalog,
            FactionConfig playerFaction,
            TheaterConfig theater,
            string gameRoot)
        {
            CampaignState st = new CampaignState();
            st.CampaignId = "dc_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string defaultName = string.Equals(playerFaction.Id, "RUS", StringComparison.OrdinalIgnoreCase)
                ? Loc.T("msg.default_campaign_rus")
                : (string.Equals(playerFaction.Id, "GER", StringComparison.OrdinalIgnoreCase)
                    ? Loc.T("msg.default_campaign_ger")
                    : Loc.F("msg.default_campaign_generic", playerFaction.Id));
            st.CampaignName = string.IsNullOrWhiteSpace(name) ? defaultName : name.Trim();
            st.TheaterId = theaterId;
            st.PlayerFactionId = playerFactionId;
            st.EnemyFactionId = enemyFactionId;
            st.Difficulty = string.IsNullOrEmpty(difficulty) ? "Normal" : difficulty;
            st.OverlayModName = overlayModName ?? string.Empty;
            st.RandomSeed = Environment.TickCount & 0x7FFFFFFF;

            // Difficulty starting resources (Economy v2: Mp=RP Resources, Rp=TP Tech, Ap=MP Manpower)
            st.EconomyVersion = 2;
            if (string.Equals(st.Difficulty, "Easy", StringComparison.OrdinalIgnoreCase))
            {
                st.Mp = 450; st.Rp = 8; st.Ap = 90;
            }
            else if (string.Equals(st.Difficulty, "Hard", StringComparison.OrdinalIgnoreCase))
            {
                st.Mp = 200; st.Rp = 4; st.Ap = 50;
            }
            else
            {
                st.Mp = 300; st.Rp = 6; st.Ap = 70;
            }

            foreach (string tid in playerFaction.StarterTechIds)
            {
                if (!st.UnlockedTechIds.Contains(tid)) st.UnlockedTechIds.Add(tid);
            }

            foreach (string unitFn in playerFaction.StarterRosterUnits)
            {
                RosterUnit ru = CreateRosterUnit(st, unitFn, catalog, false);
                if (ru != null) st.Roster.Add(ru);
            }

            st.CurrentDay = 1;
            st.CurrentMode = "ATTACK";
            RollDailyBattle(st, theater, gameRoot, true);
            return st;
        }

        public static RosterUnit CreateRosterUnit(CampaignState st, string fullName, UnitCatalog catalog, bool isCaptured)
        {
            UnitCatalogEntry info = catalog != null ? catalog.Find(fullName) : null;
            RosterUnit ru = new RosterUnit();
            ru.Id = st.NextRosterId();
            ru.FullName = UnitCatalog.NormalizeFullName(fullName);
            if (info != null)
            {
                ru.DisplayName = info.DisplayName;
                ru.Classification = info.Classification;
                ru.Country = info.Country;
                ru.BaseCost = info.Cost;
                ru.MaxCrew = info.CrewSlots.Count > 0 ? info.CrewSlots.Count : (info.IsDetachment ? 9 : 4);
                ru.CurrentCrew = ru.MaxCrew;
            }
            else
            {
                string[] parts = ru.FullName.Split('/');
                ru.Classification = parts.Length > 0 ? parts[0] : "Tanks";
                ru.Country = parts.Length > 1 ? parts[1] : st.PlayerFactionId.ToLowerInvariant();
                ru.DisplayName = parts.Length > 2 ? parts[2].Replace('_', ' ') : ru.FullName;
                ru.BaseCost = 120;
                ru.MaxCrew = 4;
                ru.CurrentCrew = 4;
            }
            ru.Deployed = true;
            ru.Status = "Active";
            ru.VeteranLevel = 1; // regular by default
            ru.IsCaptured = isCaptured;
            return ru;
        }

        public static List<MapEntryDef> GetAvailableMaps(TheaterConfig theater, string gameRoot)
        {
            List<MapEntryDef> valid = new List<MapEntryDef>();
            if (theater == null || theater.Maps == null) return valid;
            foreach (MapEntryDef m in theater.Maps)
            {
                if (string.IsNullOrEmpty(gameRoot))
                {
                    valid.Add(m);
                    continue;
                }
                string genDir = Path.Combine(Path.Combine(gameRoot, "Generator"), m.GeneratorFolder);
                bool hasAtk = File.Exists(Path.Combine(genDir, "attack_medium.xml")) || File.Exists(Path.Combine(genDir, "attack_large.xml"));
                bool hasDef = File.Exists(Path.Combine(genDir, "defend_medium.xml")) || File.Exists(Path.Combine(genDir, "defend_large.xml"));
                if (Directory.Exists(genDir) && hasAtk && hasDef)
                {
                    valid.Add(m);
                }
            }
            return valid.Count > 0 ? valid : new List<MapEntryDef>(theater.Maps);
        }

        public static void RollDailyBattle(CampaignState st, TheaterConfig theater, string gameRoot, bool keepCurrentMode)
        {
            if (!keepCurrentMode)
            {
                st.CurrentMode = (st.CurrentDay % 2 == 1) ? "ATTACK" : "DEFENSE";
            }

            List<MapEntryDef> maps = GetAvailableMaps(theater, gameRoot);
            if (maps.Count == 0) return;

            int cooldownLimit = Math.Min(4, Math.Max(1, maps.Count - 1));
            List<MapEntryDef> candidates = new List<MapEntryDef>();
            foreach (MapEntryDef m in maps)
            {
                if (!st.RecentMapIds.Contains(m.Id)) candidates.Add(m);
            }
            if (candidates.Count == 0) candidates = maps;

            Random rng = new Random(st.RandomSeed ^ (st.CurrentDay * 7919) ^ Environment.TickCount);
            MapEntryDef picked = candidates[rng.Next(candidates.Count)];
            st.CurrentMapId = picked.Id;
            st.CurrentMissionGenerated = false;

            st.RecentMapIds.Remove(picked.Id);
            st.RecentMapIds.Add(picked.Id);
            while (st.RecentMapIds.Count > cooldownLimit)
                st.RecentMapIds.RemoveAt(0);

            string[] doctrines = new[] { "balanced", "infantry", "armor", "at" };
            st.CurrentEnemyDoctrine = Loc.T("doctrine." + doctrines[rng.Next(doctrines.Length)]);
        }

        public MapEntryDef GetCurrentMap(CampaignState st)
        {
            if (Theater == null || Theater.Maps == null) return null;
            foreach (MapEntryDef m in Theater.Maps)
            {
                if (string.Equals(m.Id, st.CurrentMapId, StringComparison.OrdinalIgnoreCase))
                    return m;
            }
            return Theater.Maps.Count > 0 ? Theater.Maps[0] : null;
        }

        public static int GetUnitTypeSortOrder(string classification)
        {
            string c = (classification ?? string.Empty).Trim().ToLowerInvariant();
            if (c == "detachment" || c == "human" || c == "infantry") return 10;
            if (c == "hmg" || c == "mg") return 20;
            if (c == "mortar") return 30;
            if (c == "artillery") return 40;
            if (c == "howitzer") return 50;
            if (c == "flak" || c == "aa") return 60;
            if (c == "armoredcar") return 70;
            if (c == "tanks" || c == "tank") return 80;
            if (c == "spg") return 90;
            if (c == "apc" || c == "car" || c == "truck") return 100;
            return 200;
        }

        public static int GetNodeCategorySortOrder(TechNodeDef node, UnitCatalog catalog)
        {
            if (node == null) return 999;
            string kind = (node.NodeKind ?? string.Empty).Trim();
            if (string.Equals(kind, "Support", StringComparison.OrdinalIgnoreCase)) return 300;
            if (string.Equals(kind, "CommandCap", StringComparison.OrdinalIgnoreCase)) return 400;

            string cls = string.Empty;
            string unitPath = (node != null) ? node.UnitFullName : string.Empty;
            if (node != null)
            {
                List<TechUnitUnlockDef> eff = node.GetEffectiveUnits();
                if (eff.Count > 0)
                    return GetUnitEntryCategorySortOrder(node, eff[0], catalog);
            }
            if (catalog != null && !string.IsNullOrEmpty(unitPath))
            {
                UnitCatalogEntry uInfo = catalog.Find(unitPath);
                if (uInfo != null && !string.IsNullOrEmpty(uInfo.Classification))
                    cls = uInfo.Classification;
            }
            if (string.IsNullOrEmpty(cls) && !string.IsNullOrEmpty(unitPath))
            {
                string norm = UnitCatalog.NormalizeFullName(unitPath);
                int slash = norm.IndexOf('/');
                cls = slash > 0 ? norm.Substring(0, slash) : norm;
            }
            return GetUnitTypeSortOrder(cls);
        }

        public static int GetUnitEntryCategorySortOrder(TechNodeDef node, TechUnitUnlockDef unitDef, UnitCatalog catalog)
        {
            string unitPath = (unitDef != null && !string.IsNullOrEmpty(unitDef.UnitFullName))
                ? unitDef.UnitFullName
                : (node != null ? node.UnitFullName : string.Empty);
            string cls = string.Empty;
            if (catalog != null && !string.IsNullOrEmpty(unitPath))
            {
                UnitCatalogEntry uInfo = catalog.Find(unitPath);
                if (uInfo != null && !string.IsNullOrEmpty(uInfo.Classification))
                    cls = uInfo.Classification;
            }
            if (string.IsNullOrEmpty(cls) && !string.IsNullOrEmpty(unitPath))
            {
                string norm = UnitCatalog.NormalizeFullName(unitPath);
                int slash = norm.IndexOf('/');
                cls = slash > 0 ? norm.Substring(0, slash) : norm;
            }
            return GetUnitTypeSortOrder(cls);
        }

        // Tag-based Command Point (CP) deployment cap system
        public static int GetTagCpCost(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return 2;
            switch (tag.Trim().ToLowerInvariant())
            {
                case "infantry": return 1;
                case "mg": return 1;
                case "detachment": return 2;
                case "armoredcar": return 2;
                case "aa_gun":
                case "tow_aa_gun":
                case "motorized_aa_gun": return 2;
                case "at_gun": return 2;
                case "artillery": return 3;
                case "light_tank": return 3;
                case "spg": return 4;
                case "medium_tank": return 5;
                case "heavy_tank": return 7;
                default: return 2;
            }
        }

        public string ResolveUnitTag(string fullName, int baseCostFallback)
        {
            string norm = UnitCatalog.NormalizeFullName(fullName);
            if (!string.IsNullOrEmpty(norm))
            {
                foreach (FactionConfig fac in new[] { PlayerFaction, EnemyFaction })
                {
                    if (fac == null || fac.TechTree == null) continue;
                    foreach (TechNodeDef n in fac.TechTree)
                    {
                        if (!string.Equals(n.NodeKind, "Unit", StringComparison.OrdinalIgnoreCase)) continue;
                        foreach (TechUnitUnlockDef u in n.GetEffectiveUnits())
                        {
                            if (string.Equals(UnitCatalog.NormalizeFullName(u.UnitFullName), norm, StringComparison.OrdinalIgnoreCase))
                            {
                                if (u.Tags != null && u.Tags.Count > 0 && !string.IsNullOrEmpty(u.Tags[0]))
                                    return u.Tags[0];
                                if (n.Tags != null && n.Tags.Count > 0 && !string.IsNullOrEmpty(n.Tags[0]))
                                    return n.Tags[0];
                            }
                        }
                    }
                }
            }
            return InferTagFromPath(norm, baseCostFallback);
        }

        public static string InferTagFromPath(string normFullName, int baseCostFallback)
        {
            if (string.IsNullOrEmpty(normFullName)) return "Detachment";
            if (normFullName.Contains("sniper")) return "Infantry";
            string cls = normFullName.Split('/')[0].ToLowerInvariant();
            if (cls == "detachment") return "Detachment";
            if (cls == "human") return "Infantry";
            if (cls == "hmg") return "MG";
            if (cls == "flak")
            {
                if (normFullName.Contains("88mm") || normFullName.Contains("85mm")) return "AT_gun";
                return IsMotorizedAaPath(normFullName) ? "motorized_AA_gun" : "tow_AA_gun";
            }
            if (cls == "howitzer" || cls == "mortar") return "Artillery";
            if (cls == "artillery") return "AT_gun";
            if (cls == "armoredcar" || cls == "car") return "ArmoredCar";
            if (cls == "spg") return "SPG";
            if (cls == "tanks")
            {
                if (baseCostFallback >= 360) return "Heavy_Tank";
                if (baseCostFallback >= 160) return "Medium_Tank";
                return "Light_Tank";
            }
            return "Detachment";
        }

        public static bool IsMotorizedAaPath(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return false;
            string s = UnitCatalog.NormalizeFullName(fullName);
            return s.Contains("sdkfz") || s.Contains("flakpanzer") || s.Contains("gepard") ||
                   s.Contains("zis_5") || s.Contains("zis5") || s.Contains("zsu") ||
                   s.Contains("gaz") || s.Contains("m16") || s.Contains("m19") ||
                   s.Contains("crusader") || s.Contains("wirbelwind") || s.Contains("ostwind") ||
                   s.Contains("mobelwagen") || s.Contains("halftrack") || s.Contains("truck");
        }

        public int GetUnitCpCost(RosterUnit u)
        {
            if (u == null) return 0;
            return GetTagCpCost(ResolveUnitTag(u.FullName, u.BaseCost));
        }

        public int GetDeployCapPoints(CampaignState st)
        {
            int cap = st.BaseDeployCapCp > 0 ? st.BaseDeployCapCp : 30;
            foreach (string tid in st.UnlockedTechIds)
            {
                TechNodeDef n;
                if (_playerTechById.TryGetValue(tid, out n) &&
                    string.Equals(n.NodeKind, "CommandCap", StringComparison.OrdinalIgnoreCase))
                {
                    cap += n.CommandCapBonus;
                }
            }
            return cap;
        }

        public int GetDeployCapUnits(CampaignState st)
        {
            int cap = st.BaseDeployCapUnits;
            foreach (string tid in st.UnlockedTechIds)
            {
                TechNodeDef n;
                if (_playerTechById.TryGetValue(tid, out n) &&
                    string.Equals(n.NodeKind, "CommandCap", StringComparison.OrdinalIgnoreCase))
                {
                    cap += n.CommandUnitsBonus;
                }
            }
            return cap;
        }

        public void GetCurrentDeployedUsage(CampaignState st, out int usedCp, out int usedUnits)
        {
            usedCp = 0;
            usedUnits = 0;
            foreach (RosterUnit u in st.Roster)
            {
                if (u.Deployed && string.Equals(u.Status, "Active", StringComparison.OrdinalIgnoreCase))
                {
                    usedCp += GetUnitCpCost(u);
                    usedUnits++;
                }
            }
        }

        public int GetCurrentDeployedMpValue(CampaignState st)
        {
            int sum = 0;
            foreach (RosterUnit u in st.Roster)
            {
                if (u.Deployed && string.Equals(u.Status, "Active", StringComparison.OrdinalIgnoreCase))
                    sum += u.BaseCost;
            }
            return sum;
        }

        public bool IsTechUnlocked(CampaignState st, string techId)
        {
            return st.UnlockedTechIds.Contains(techId);
        }

        public bool CanUnlockTech(CampaignState st, TechNodeDef node, out string reason)
        {
            reason = string.Empty;
            if (node == null) { reason = Loc.T("msg.node_invalid"); return false; }
            if (IsTechUnlocked(st, node.Id)) { reason = Loc.T("msg.node_unlocked"); return false; }
            if (node.Prerequisites != null)
            {
                foreach (string pre in node.Prerequisites)
                {
                    if (!IsTechUnlocked(st, pre))
                    {
                        TechNodeDef preNode;
                        string preName = _playerTechById.TryGetValue(pre, out preNode) ? Loc.TechNodeDisplayName(preNode, Units) : pre;
                        reason = Loc.F("msg.node_prereq_missing", preName);
                        return false;
                    }
                }
            }
            if (st.Rp < node.RpCost)
            {
                reason = Loc.F("msg.node_rp_short", node.RpCost, st.Rp);
                return false;
            }
            return true;
        }

        public bool UnlockTech(CampaignState st, string techId, out string message)
        {
            TechNodeDef node;
            if (!_playerTechById.TryGetValue(techId, out node))
            {
                message = Loc.F("msg.node_not_found", techId);
                return false;
            }
            string reason;
            if (!CanUnlockTech(st, node, out reason))
            {
                message = reason;
                return false;
            }
            st.Rp -= node.RpCost;
            st.UnlockedTechIds.Add(node.Id);

            if (string.Equals(node.NodeKind, "Support", StringComparison.OrdinalIgnoreCase))
            {
                List<TechSupportUnlockDef> supports = node.GetEffectiveSupports();
                foreach (TechSupportUnlockDef sd in supports)
                {
                    bool exists = false;
                    foreach (SupportSlot s in st.Supports)
                    {
                        if (string.Equals(s.TechId, node.Id, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(s.Preset, sd.SupportPreset, StringComparison.OrdinalIgnoreCase))
                        {
                            exists = true;
                            break;
                        }
                    }
                    if (!exists)
                    {
                        SupportSlot slot = new SupportSlot();
                        slot.TechId = node.Id;
                        slot.Preset = sd.SupportPreset;
                        slot.DisplayName = !string.IsNullOrEmpty(sd.NameZh) ? sd.NameZh : node.NameZh;
                        slot.Country = PlayerFaction.CountryCode;
                        slot.Charges = 1; // Free starter charge upon research!
                        slot.MaxCharges = 3;
                        slot.ApPerCharge = Math.Max(20, sd.ApCost > 0 ? sd.ApCost : node.ApCost);
                        slot.Timeout = IsAviationSupportPreset(slot.Preset, null) ? AviationSupportTimeoutSeconds : 60f;
                        st.Supports.Add(slot);
                    }
                }
            }
            message = Loc.F("msg.node_researched", Loc.TechNodeDisplayName(node, Units));
            return true;
        }

        public bool SyncUnlockedSupportSlots(CampaignState st)
        {
            if (st == null || st.UnlockedTechIds == null) return false;
            if (st.Supports == null) st.Supports = new List<SupportSlot>();
            bool changed = false;

            foreach (string techId in st.UnlockedTechIds)
            {
                TechNodeDef node;
                if (!_playerTechById.TryGetValue(techId, out node)) continue;
                if (!string.Equals(node.NodeKind, "Support", StringComparison.OrdinalIgnoreCase)) continue;

                List<TechSupportUnlockDef> expected = node.GetEffectiveSupports();
                if (expected.Count == 0) continue;

                HashSet<string> expectedPresets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (TechSupportUnlockDef sd in expected)
                    expectedPresets.Add(sd.SupportPreset);

                int migratedCharges = 0;
                for (int i = st.Supports.Count - 1; i >= 0; i--)
                {
                    SupportSlot s = st.Supports[i];
                    if (string.Equals(s.TechId, node.Id, StringComparison.OrdinalIgnoreCase) &&
                        !expectedPresets.Contains(s.Preset ?? string.Empty))
                    {
                        migratedCharges += Math.Max(0, s.Charges);
                        st.Supports.RemoveAt(i);
                        changed = true;
                    }
                }

                bool appliedMigrated = false;
                foreach (TechSupportUnlockDef sd in expected)
                {
                    SupportSlot existing = null;
                    foreach (SupportSlot s in st.Supports)
                    {
                        if (string.Equals(s.TechId, node.Id, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(s.Preset, sd.SupportPreset, StringComparison.OrdinalIgnoreCase))
                        {
                            existing = s;
                            break;
                        }
                    }

                    string disp = !string.IsNullOrEmpty(sd.NameZh) ? sd.NameZh : node.NameZh;
                    int apCost = Math.Max(20, sd.ApCost > 0 ? sd.ApCost : node.ApCost);
                    float targetTimeout = IsAviationSupportPreset(sd.SupportPreset, null) ? AviationSupportTimeoutSeconds : 60f;

                    if (existing != null)
                    {
                        if (existing.DisplayName != disp) { existing.DisplayName = disp; changed = true; }
                        if (existing.ApPerCharge != apCost) { existing.ApPerCharge = apCost; changed = true; }
                        if (IsAviationSupportPreset(sd.SupportPreset, null) && existing.Timeout < AviationSupportTimeoutSeconds)
                        {
                            existing.Timeout = AviationSupportTimeoutSeconds;
                            changed = true;
                        }
                    }
                    else
                    {
                        int initCharges = 0;
                        if (!appliedMigrated && migratedCharges > 0)
                        {
                            initCharges = Math.Min(3, migratedCharges);
                            appliedMigrated = true;
                        }
                        SupportSlot slot = new SupportSlot
                        {
                            TechId = node.Id,
                            Preset = sd.SupportPreset,
                            DisplayName = disp,
                            Country = PlayerFaction.CountryCode,
                            Charges = initCharges,
                            MaxCharges = 3,
                            ApPerCharge = apCost,
                            Timeout = targetTimeout
                        };
                        st.Supports.Add(slot);
                        changed = true;
                    }
                }
            }
            return changed;
        }

        /// <summary>
        /// One-time migration from legacy economy (v0: MP/RP/AP) to v2 (RP Resources / TP Tech / MP Manpower).
        /// Scales legacy AP supply down by /20 (capped at 150 MP) and normalizes any legacy Light/Medium/Heavy
        /// damage severities into WWII component percentage repair values.
        /// </summary>
        public static bool MigrateEconomyIfNeeded(CampaignState st)
        {
            if (st == null || st.EconomyVersion >= 2) return false;
            st.Ap = Math.Min(150, Math.Max(20, st.Ap / 20));
            if (st.Roster != null)
            {
                foreach (RosterUnit u in st.Roster)
                {
                    if (u == null) continue;
                    if (u.BrokenParts != null && u.BrokenParts.Count > 0)
                    {
                        foreach (DamagedPartState bp in u.BrokenParts)
                        {
                            if (bp.RepairCostPct <= 0)
                                bp.RepairCostPct = VehiclePartsCatalog.GetPartRepairPercent(bp.PartType, bp.SectionName, bp.DisplayName, bp.IsCritical);
                            bp.RepairApCost = VehiclePartsCatalog.ComputeRepairResourceCost(u.BaseCost, bp.RepairCostPct);
                        }
                        u.DamageRepairPct = VehiclePartsCatalog.ComputeTotalRepairPercent(u.BrokenParts);
                        u.DamageSeverity = u.DamageRepairPct + "%";
                    }
                    else if (string.Equals(u.Status, "Damaged", StringComparison.OrdinalIgnoreCase) && u.DamageRepairPct <= 0)
                    {
                        if (u.DamageSeverity == "轻伤") u.DamageRepairPct = 15;
                        else if (u.DamageSeverity == "重创") u.DamageRepairPct = 60;
                        else u.DamageRepairPct = 35;
                        u.DamageSeverity = u.DamageRepairPct + "%";
                    }
                }
            }
            st.EconomyVersion = 2;
            return true;
        }

        public static bool IsInfantryManpowerClass(string classification)
        {
            string c = (classification ?? string.Empty).Trim().ToLowerInvariant();
            return c == "detachment" || c == "human" || c == "infantry" || c == "hmg" || c == "mg";
        }

        /// <summary>
        /// Manpower (MP) per soldier:
        ///   - Infantry / HMG: 1 MP/man
        ///   - Technical arms (Tanks, SPG, ArmoredCar, Artillery, Howitzer, Flak, Mortar, etc.): 2 MP/man
        ///   - Ace (VeteranLevel >= 3): +1 extra MP/man
        /// </summary>
        public static int GetManpowerPerSoldier(string classification, int veteranLevel)
        {
            int perMan = IsInfantryManpowerClass(classification) ? 1 : 2;
            if (veteranLevel >= 3) perMan += 1;
            return perMan;
        }

        public int GetRecruitManpowerCost(TechNodeDef node)
        {
            if (node == null || !string.Equals(node.NodeKind, "Unit", StringComparison.OrdinalIgnoreCase)) return 0;
            List<TechUnitUnlockDef> eff = node.GetEffectiveUnits();
            if (eff.Count == 0) return 0;
            return GetRecruitManpowerCost(node, eff[0]);
        }

        public int GetRecruitManpowerCost(TechNodeDef node, TechUnitUnlockDef unitDef)
        {
            if (node == null || !string.Equals(node.NodeKind, "Unit", StringComparison.OrdinalIgnoreCase)) return 0;
            string path = (unitDef != null && !string.IsNullOrEmpty(unitDef.UnitFullName)) ? unitDef.UnitFullName : node.UnitFullName;
            UnitCatalogEntry info = Units != null ? Units.Find(path) : null;
            int crew = (info != null && info.CrewSlots.Count > 0)
                ? info.CrewSlots.Count
                : ((info != null && info.IsDetachment) ? 9 : 4);
            string cls = info != null ? info.Classification : string.Empty;
            return crew * GetManpowerPerSoldier(cls, 0);
        }

        public bool BuyUnit(CampaignState st, TechNodeDef node, out string message)
        {
            TechUnitUnlockDef first = null;
            if (node != null)
            {
                List<TechUnitUnlockDef> eff = node.GetEffectiveUnits();
                if (eff.Count > 0) first = eff[0];
            }
            return BuyUnit(st, node, first, out message);
        }

        public bool BuyUnit(CampaignState st, TechNodeDef node, TechUnitUnlockDef unitDef, out string message)
        {
            if (node == null || !string.Equals(node.NodeKind, "Unit", StringComparison.OrdinalIgnoreCase))
            {
                message = Loc.T("msg.node_not_unit");
                return false;
            }
            if (!IsTechUnlocked(st, node.Id))
            {
                message = Loc.T("msg.node_not_researched");
                return false;
            }
            if (unitDef == null)
            {
                List<TechUnitUnlockDef> eff = node.GetEffectiveUnits();
                if (eff.Count == 0)
                {
                    message = Loc.T("msg.node_not_unit");
                    return false;
                }
                unitDef = eff[0];
            }

            string unitPath = !string.IsNullOrEmpty(unitDef.UnitFullName) ? unitDef.UnitFullName : node.UnitFullName;
            int rpPrice = unitDef.MpCost > 0 ? unitDef.MpCost : node.MpCost;
            int vetLvl = unitDef.InitialVeteranLevel > 0 ? unitDef.InitialVeteranLevel : node.InitialVeteranLevel;

            int mpNeed = GetRecruitManpowerCost(node, unitDef);
            if (st.Mp < rpPrice)
            {
                message = Loc.F("msg.mp_short", rpPrice, st.Mp);
                return false;
            }
            if (st.Ap < mpNeed)
            {
                message = Loc.F("msg.manpower_short", mpNeed, st.Ap);
                return false;
            }

            st.Mp -= rpPrice;
            st.Ap -= mpNeed;
            RosterUnit ru = CreateRosterUnit(st, unitPath, Units, false);
            if (vetLvl > ru.VeteranLevel)
                ru.VeteranLevel = Math.Min(3, vetLvl);
            ru.DisplayName = Loc.TechUnitDisplayName(node, unitDef, Units);
            ru.BaseCost = rpPrice;

            int usedCp, usedUnits;
            GetCurrentDeployedUsage(st, out usedCp, out usedUnits);
            ru.Deployed = (usedCp + GetUnitCpCost(ru) <= GetDeployCapPoints(st)) &&
                          (usedUnits + 1 <= GetDeployCapUnits(st));

            st.Roster.Add(ru);
            message = Loc.F("msg.unit_recruited", ru.DisplayName, ru.Id);
            return true;
        }

        public bool DismissUnit(CampaignState st, string rosterId, out int refundRp)
        {
            int refundMp;
            return DismissUnit(st, rosterId, out refundRp, out refundMp);
        }

        public bool DismissUnit(CampaignState st, string rosterId, out int refundRp, out int refundMp)
        {
            refundRp = 0;
            refundMp = 0;
            for (int i = 0; i < st.Roster.Count; i++)
            {
                if (string.Equals(st.Roster[i].Id, rosterId, StringComparison.OrdinalIgnoreCase))
                {
                    RosterUnit u = st.Roster[i];
                    refundRp = Math.Max(1, (int)Math.Floor(u.BaseCost * (u.Status == "Damaged" ? 0.30 : 0.55)));
                    refundMp = Math.Max(0, (u.CurrentCrew * GetManpowerPerSoldier(u.Classification, 0)) / 2);
                    st.Mp += refundRp;
                    st.Ap += refundMp;
                    st.Roster.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        public int GetRepairPercent(RosterUnit u)
        {
            if (u == null) return 0;
            if (u.BrokenParts != null && u.BrokenParts.Count > 0)
                return VehiclePartsCatalog.ComputeTotalRepairPercent(u.BrokenParts);
            if (!string.Equals(u.Status, "Damaged", StringComparison.OrdinalIgnoreCase)) return 0;
            if (u.DamageRepairPct > 0) return Math.Min(85, u.DamageRepairPct);
            if (u.DamageSeverity == "轻伤") return 15;
            if (u.DamageSeverity == "重创") return 60;
            return 35;
        }

        /// <summary>
        /// Clear semantic alias for GetRepairApCost (returns Resource Point cost = st.ResourcePoints).
        /// </summary>
        public int GetRepairResourceCost(RosterUnit u)
        {
            return GetRepairApCost(u);
        }

        /// <summary>
        /// Returns total Resource Point (RP) cost to repair a damaged unit based strictly on component percentages.
        /// (Method name retained for binary/test compatibility; value is in RP = st.Mp.)
        /// </summary>
        public int GetRepairApCost(RosterUnit u)
        {
            int pct = GetRepairPercent(u);
            if (pct <= 0) return 0;
            return VehiclePartsCatalog.ComputeRepairResourceCost(u.BaseCost, pct);
        }

        public bool RepairPart(CampaignState st, RosterUnit u, DamagedPartState part, out string message)
        {
            if (u == null || part == null || u.BrokenParts == null || !u.BrokenParts.Contains(part))
            {
                message = Loc.T("msg.part_not_found");
                return false;
            }
            int pct = part.RepairCostPct > 0
                ? part.RepairCostPct
                : VehiclePartsCatalog.GetPartRepairPercent(part.PartType, part.SectionName, part.DisplayName, part.IsCritical);
            part.RepairCostPct = pct;
            int rpCost = VehiclePartsCatalog.ComputeRepairResourceCost(u.BaseCost, pct);
            part.RepairApCost = rpCost;

            if (st.Mp < rpCost)
            {
                message = Loc.F("msg.ap_short_part", part.DisplayName, rpCost, st.Mp);
                return false;
            }
            st.Mp -= rpCost;
            u.BrokenParts.Remove(part);
            if (u.DamagedParts != null) u.DamagedParts.Remove(part.DisplayName);

            int remPct = VehiclePartsCatalog.ComputeTotalRepairPercent(u.BrokenParts);
            if (u.DamageHistory == null) u.DamageHistory = new List<VehicleDamageRecord>();
            u.DamageHistory.Add(new VehicleDamageRecord
            {
                Day = st.CurrentDay,
                Mode = st.CurrentMode ?? string.Empty,
                EventType = "部件维修",
                Severity = u.BrokenParts.Count == 0 ? "完好" : (remPct + "%"),
                CrewBefore = u.CurrentCrew,
                CrewAfter = u.CurrentCrew,
                CrewLost = 0,
                DamagedParts = new List<string> { part.DisplayName },
                RepairApCost = rpCost,
                Note = Loc.F("msg.part_repair_note", part.DisplayName, part.PartIndex, rpCost, pct),
                TimestampUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm")
            });

            if (u.BrokenParts.Count == 0)
            {
                u.Status = "Active";
                u.DamageRepairPct = 0;
                u.DamageSeverity = string.Empty;
                u.DamageSummary = string.Empty;
                if (u.DamagedParts != null) u.DamagedParts.Clear();
                message = Loc.F("msg.part_repair_last", u.DisplayName, part.DisplayName, rpCost, pct);
            }
            else
            {
                u.DamageRepairPct = remPct;
                u.DamageSeverity = remPct + "%";
                List<string> leftNames = new List<string>();
                foreach (DamagedPartState bp in u.BrokenParts) leftNames.Add(bp.DisplayName);
                u.DamageSummary = string.Join("、", leftNames.ToArray());
                message = Loc.F("msg.part_repair_more", part.DisplayName, rpCost, u.BrokenParts.Count, pct);
            }
            return true;
        }

        public bool RepairUnit(CampaignState st, RosterUnit u, out string message)
        {
            int pct = GetRepairPercent(u);
            int rpCost = GetRepairApCost(u);
            if (rpCost <= 0) { message = Loc.T("msg.unit_no_repair_needed"); return false; }
            if (st.Mp < rpCost) { message = Loc.F("msg.ap_short", rpCost, st.Mp); return false; }
            string pctLabel = pct + "%";
            string prevSummary = u.DamageSummary ?? string.Empty;
            List<string> prevParts = u.DamagedParts != null ? new List<string>(u.DamagedParts) : new List<string>();
            if (u.BrokenParts != null && u.BrokenParts.Count > 0)
            {
                prevParts.Clear();
                foreach (DamagedPartState bp in u.BrokenParts) prevParts.Add(bp.DisplayName);
                u.BrokenParts.Clear();
            }
            st.Mp -= rpCost;
            u.Status = "Active";
            u.DamageRepairPct = 0;
            u.DamageSeverity = string.Empty;
            u.DamageSummary = string.Empty;
            if (u.DamagedParts != null) u.DamagedParts.Clear();
            if (u.DamageHistory == null) u.DamageHistory = new List<VehicleDamageRecord>();
            u.DamageHistory.Add(new VehicleDamageRecord
            {
                Day = st.CurrentDay,
                Mode = st.CurrentMode ?? string.Empty,
                EventType = "维修",
                Severity = "完好",
                CrewBefore = u.CurrentCrew,
                CrewAfter = u.CurrentCrew,
                CrewLost = 0,
                DamagedParts = prevParts,
                RepairApCost = rpCost,
                Note = Loc.F("msg.repair_note",
                    pctLabel,
                    prevParts.Count > 0 ? ("(" + string.Join(", ", prevParts.ToArray()) + ")") : (prevSummary.Length > 0 ? ("(" + prevSummary + ")") : ""),
                    rpCost),
                TimestampUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm")
            });
            message = Loc.F("msg.repair_done", u.DisplayName, pctLabel, rpCost);
            return true;
        }

        /// <summary>
        /// Clear semantic alias for GetReinforceMpCost (returns Resource Point cost = st.ResourcePoints).
        /// </summary>
        public int GetReinforceResourceCost(RosterUnit u)
        {
            return GetReinforceMpCost(u);
        }

        /// <summary>
        /// Returns Resource Point (RP = st.Mp) equipment/training cost for reinforcing missing crew.
        /// Infantry pays proportional gear cost; technical crews pay per-specialist personal gear RP
        /// (instead of charging hull steel cost for an intact vehicle).
        /// </summary>
        public int GetReinforceMpCost(RosterUnit u)
        {
            if (u == null || u.CurrentCrew >= u.MaxCrew || u.MaxCrew <= 0) return 0;
            int missing = u.MaxCrew - u.CurrentCrew;
            int perManRp;
            if (IsInfantryManpowerClass(u.Classification))
                perManRp = Math.Max(2, (int)Math.Ceiling((double)u.BaseCost / Math.Max(1, u.MaxCrew) * 0.60));
            else
                perManRp = u.VeteranLevel >= 3 ? 8 : 5;
            return missing * perManRp;
        }

        /// <summary>
        /// Returns Manpower (MP = st.Ap) cost for reinforcing missing crew:
        ///   1 MP/man (infantry), 2 MP/man (armor/artillery/technical), +1 MP/man if unit is Ace (VeteranLevel >= 3).
        /// </summary>
        public int GetReinforceManpowerCost(RosterUnit u)
        {
            if (u == null || u.CurrentCrew >= u.MaxCrew || u.MaxCrew <= 0) return 0;
            int missing = u.MaxCrew - u.CurrentCrew;
            return missing * GetManpowerPerSoldier(u.Classification, u.VeteranLevel);
        }

        public bool ReinforceCrew(CampaignState st, RosterUnit u, out string message)
        {
            int rpCost = GetReinforceMpCost(u);
            int mpCost = GetReinforceManpowerCost(u);
            if (rpCost <= 0 && mpCost <= 0) { message = Loc.T("msg.crew_full"); return false; }
            if (st.Mp < rpCost) { message = Loc.F("msg.mp_short", rpCost, st.Mp); return false; }
            if (st.Ap < mpCost) { message = Loc.F("msg.manpower_short", mpCost, st.Ap); return false; }
            int missing = u.MaxCrew - u.CurrentCrew;
            st.Mp -= rpCost;
            st.Ap -= mpCost;
            // Realistic veterancy dilution if replacing >50% of crew
            if (u.VeteranLevel > 1 && missing * 2 > u.MaxCrew) u.VeteranLevel--;
            // Keep all surviving veterans intact; append fresh replacement recruits only for missing slots!
            if (u.Crew != null && u.Crew.Count > 0)
            {
                for (int i = 0; i < missing && u.Crew.Count < u.MaxCrew; i++)
                {
                    u.Crew.Add(new CrewMemberState
                    {
                        SlotIndex = u.Crew.Count,
                        Job = string.Equals(u.Classification, "detachment", StringComparison.OrdinalIgnoreCase) ? "infantry" : "loader",
                        HumanUnitPath = u.Crew[0].HumanUnitPath,
                        Alive = true,
                        IsFreshRecruit = true
                    });
                }
            }
            u.CurrentCrew = u.MaxCrew;
            message = Loc.F("msg.reinforce_done", u.DisplayName, missing, rpCost, mpCost);
            return true;
        }

        public static void EnsureCrewSlotsInitialized(RosterUnit u, UnitCatalog catalog, FactionConfig faction)
        {
            CrewTransferService.EnsureCrewSlotsInitialized(u, catalog, faction);
        }

        public bool TransferCrewMember(RosterUnit fromUnit, CrewMemberState member, RosterUnit toUnit, out string message)
        {
            return CrewTransferService.TransferCrewMember(Units, PlayerFaction, fromUnit, member, toUnit, out message);
        }

        public bool SwapCrewWithinUnit(RosterUnit unit, CrewMemberState memberA, CrewMemberState memberB, out string message)
        {
            return CrewTransferService.SwapCrewWithinUnit(unit, memberA, memberB, out message);
        }

        public bool SwapCrewMembers(RosterUnit unitA, CrewMemberState memberA, RosterUnit unitB, CrewMemberState memberB, out string message)
        {
            return CrewTransferService.SwapCrewMembers(unitA, memberA, unitB, memberB, out message);
        }

        public bool BuySupportCharge(CampaignState st, SupportSlot slot, out string message)
        {
            if (slot == null) { message = Loc.T("msg.support_invalid"); return false; }
            if (slot.Charges >= slot.MaxCharges) { message = Loc.T("msg.support_full"); return false; }
            if (st.Mp < slot.ApPerCharge) { message = Loc.F("msg.ap_short_simple", slot.ApPerCharge); return false; }
            st.Mp -= slot.ApPerCharge;
            slot.Charges++;
            message = Loc.F("msg.support_loaded", slot.DisplayName, slot.Charges, slot.MaxCharges);
            return true;
        }

        public static int GetHistoricalYear(int day)
        {
            return AiDirector.GetHistoricalYear(day);
        }

        public AiForcePlan BuildEnemyForce(CampaignState st)
        {
            return AiDirector.BuildEnemyForce(st, EnemyFaction, Units, GetCurrentDeployedMpValue(st));
        }
    }
}
