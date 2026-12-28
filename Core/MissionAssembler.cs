using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using ToWRearmedEditor;

namespace ToWDynamicCampaign
{
    public sealed class MissionBuildResult
    {
        public string ModRoot;
        public string CampaignDir;
        public string AnchorDir;
        public string MissionDir;
        public string MissionXmlPath;
        public string DayFolder;
        public string DaySid;
        public string DayDisplayName;
        public int PlayerUnitsWritten;
        public int EnemyUnitsWritten;
        public int EnemyCoverInfantryCount;
        public int EnemyCounterAttackInfCount;
        public int EnemyCounterAttackArmorCount;
        public int SupportsWritten;
        public List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// Synthesizes a complete, self-contained, XML-validated ToW:RA dynamic mission Mod into:
    ///   &lt;GameRoot&gt;\mods\ToW_DynamicConquest\Missions\DC_CONQUEST\
    /// Never modifies any base game file.
    /// </summary>
    public sealed class MissionAssembler
    {
        public const string ModName = "ToW_DynamicConquest";
        public const string CampaignSid = "DC_CONQUEST";

        private readonly string _gameRoot;
        private readonly BackupManager _backups;

        public MissionAssembler(string gameRoot, string backupRoot)
        {
            _gameRoot = gameRoot;
            _backups = new BackupManager(backupRoot);
        }

        public static bool IsGameRunning()
        {
            return MissionLauncher.IsGameRunning();
        }

        public static bool IsGameRunning(string gameRoot)
        {
            return MissionLauncher.IsGameRunning(gameRoot);
        }

        public static Process LaunchMissionDirect(string gameRoot, string dayFolder)
        {
            return MissionLauncher.LaunchMissionDirect(gameRoot, dayFolder);
        }

        public static string ResolveSteamAppId(string gameRoot)
        {
            return MissionLauncher.ResolveSteamAppId(gameRoot);
        }

        public MissionBuildResult BuildMission(
            CampaignState state,
            CampaignEngine engine,
            MapEntryDef map,
            AiForcePlan enemyPlan,
            bool updateLoadOrder)
        {
            if (state == null) throw new ArgumentNullException("state");
            if (engine == null) throw new ArgumentNullException("engine");
            if (map == null) throw new ArgumentNullException("map");

            string genDir = Path.Combine(Path.Combine(_gameRoot, "Generator"), map.GeneratorFolder);
            string atkMedPath = Path.Combine(genDir, "attack_medium.xml");
            string atkLargePath = Path.Combine(genDir, "attack_large.xml");
            string defMedPath = Path.Combine(genDir, "defend_medium.xml");
            string defLargePath = Path.Combine(genDir, "defend_large.xml");

            // Always pair attack/defend templates from the SAME size tier (medium+medium OR large+large).
            // On most Kursk Generator maps, medium and large layouts are flipped 180 degrees or rotated;
            // mixing defend_medium with attack_large spawns enemies right next to the player's trenches!
            int playerCount = 0;
            if (state.Roster != null)
            {
                foreach (RosterUnit ru in state.Roster)
                {
                    if (ru.Deployed && string.Equals(ru.Status, "Active", StringComparison.OrdinalIgnoreCase))
                        playerCount++;
                }
            }
            int enemyCount = (enemyPlan != null && enemyPlan.Units != null) ? enemyPlan.Units.Count : 0;

            bool hasMedPair = File.Exists(atkMedPath) && File.Exists(defMedPath);
            bool hasLargePair = File.Exists(atkLargePath) && File.Exists(defLargePath);
            if (!hasMedPair && !hasLargePair)
                throw new FileNotFoundException("Generator map templates not found under: " + genDir);

            bool useLarge = hasLargePair && (!hasMedPair || playerCount > 12 || enemyCount > 14);
            bool playerAttack = string.Equals(state.CurrentMode, "ATTACK", StringComparison.OrdinalIgnoreCase);

            string playerTplPath = useLarge
                ? (playerAttack ? atkLargePath : defLargePath)
                : (playerAttack ? atkMedPath : defMedPath);
            string enemyTplPath = useLarge
                ? (playerAttack ? defLargePath : atkLargePath)
                : (playerAttack ? defMedPath : atkMedPath);

            XmlDocument playerTpl = LoadXml(playerTplPath);
            XmlDocument enemyTpl = LoadXml(enemyTplPath);

            List<PlaceholderSlot> playerSlots = SpawnLayoutSolver.ExtractPlaceholders(playerTpl);
            List<PlaceholderSlot> enemySlots = SpawnLayoutSolver.ExtractPlaceholders(enemyTpl);

            RectBounds playerArea = SpawnLayoutSolver.ExtractRect(playerTpl, "DispositionRect_01");
            if (playerArea == null) playerArea = SpawnLayoutSolver.ExtractRect(playerTpl, "Disposition");
            RectBounds enemyArea = SpawnLayoutSolver.ExtractRect(enemyTpl, "DispositionRect_01");
            if (enemyArea == null && playerAttack) enemyArea = SpawnLayoutSolver.ExtractRect(playerTpl, "RectDefend");
            if (enemyArea == null && !playerAttack) enemyArea = SpawnLayoutSolver.ExtractRect(playerTpl, "RectRetreat");
            if (enemyArea == null) enemyArea = SpawnLayoutSolver.ExtractRect(playerTpl, "RectDefend");

            RectBounds activeTerritory = SpawnLayoutSolver.ParseTerritoryBounds(SelectInner(playerTpl, "/mission/common/Territory", string.Empty));
            SpawnLayoutSolver.FilterEnemyPlaceholders(enemySlots, activeTerritory, playerArea, 305f);

            string modRoot = Path.Combine(Path.Combine(_gameRoot, "mods"), ModName);
            string campaignDir = Path.Combine(Path.Combine(modRoot, "Missions"), CampaignSid);
            string anchorDir = Path.Combine(Path.Combine(_gameRoot, "Missions"), CampaignSid);
            string dayFolder = string.Format("Day_{0}", state.CurrentDay);
            string daySid = string.Format("Day_{0}", state.CurrentDay);
            string dayDisplayName = string.Format("Day {0}", state.CurrentDay);
            string nextFolder = "Day_Next";
            string nextSid = "DAY_NEXT";
            string missionDir = Path.Combine(campaignDir, dayFolder);
            string nextDir = Path.Combine(campaignDir, nextFolder);

            // Clean stale generated captured-unit overrides (Data\Units & 3dobj) from previous
            // battles/factions before deploying bundled squads and regenerating overrides for this battle.
            CleanStaleCapturedOverrides(modRoot);
            DeployBundledModAssets(modRoot, state.OverlayModName);

            Directory.CreateDirectory(missionDir);
            Directory.CreateDirectory(nextDir);

            MissionBuildResult res = new MissionBuildResult();
            res.ModRoot = modRoot;
            res.CampaignDir = campaignDir;
            res.AnchorDir = anchorDir;
            res.MissionDir = missionDir;
            res.MissionXmlPath = Path.Combine(missionDir, "Mission.xml");
            res.DayFolder = dayFolder;
            res.DaySid = daySid;
            res.DayDisplayName = dayDisplayName;

            // 1. Build Mission.xml
            int unitIdSeq = 10;
            List<string> caInfGroups = new List<string>();
            List<string> caArmorGroups = new List<string>();
            List<string> enemyMotorizedAaGroups = new List<string>();
            List<string> enemyTowedFlakGroups = new List<string>();
            XmlDocument mdoc = BuildMissionXml(
                state, engine, map, playerAttack,
                playerTpl, playerSlots, enemySlots, playerArea, enemyArea, activeTerritory,
                enemyPlan, caInfGroups, caArmorGroups, enemyMotorizedAaGroups, enemyTowedFlakGroups, ref unitIdSeq, res);
            SaveXmlAtomic(mdoc, res.MissionXmlPath);

            // 2. Build trigger.ini from engine's proven Generator\CAMPAIGNS\trigger_attack/defend.ini
            TriggerScriptPatcher.BuildTriggerIni(
                _gameRoot, state, playerAttack, Path.Combine(missionDir, "trigger.ini"), res,
                caInfGroups, caArmorGroups, enemyMotorizedAaGroups, enemyTowedFlakGroups);

            // 3. Build briefing.xml, effects.xml, ambient.xml, texts.utf8 (root + zh + en)
            WriteBriefingXml(Path.Combine(missionDir, "briefing.xml"));
            WriteEffectsXml(Path.Combine(missionDir, "effects.xml"));
            CopyAmbientXml(genDir, Path.Combine(missionDir, "ambient.xml"));
            WriteMissionTexts(missionDir, state, map, enemyPlan);

            // 4. Write auto-exit stub for DAY_NEXT so after victory confirmation ToW:RA saves autoend_eas_* + reservs.sav
            //    and immediately invokes DebugApplicationClose() to return control to the commander.
            SaveXmlAtomic(mdoc, Path.Combine(nextDir, "Mission.xml"));
            TriggerScriptPatcher.BuildAutoExitTriggerIni(state, Path.Combine(nextDir, "trigger.ini"));
            WriteBriefingXml(Path.Combine(nextDir, "briefing.xml"));
            WriteEffectsXml(Path.Combine(nextDir, "effects.xml"));
            CopyAmbientXml(genDir, Path.Combine(nextDir, "ambient.xml"));
            WriteMissionTexts(nextDir, state, map, enemyPlan);

            // 5. Build campaign.xml + campaign localization inside Mod
            WriteCampaignXml(campaignDir, state, daySid, dayFolder, nextSid, nextFolder);
            WriteCampaignTexts(campaignDir, state, map, daySid, nextSid);

            // 5b. Ensure anchor folder <GameRoot>\Missions\DC_CONQUEST\campaign.xml exists so
            //     CampaignRecList.getCampaignsDirs() discovers DC_CONQUEST (it scans missions/ directly,
            //     not ModResolver). Never touches any existing vanilla folder/file.
            EnsureAnchorCampaignFile(anchorDir, Path.Combine(campaignDir, "campaign.xml"));

            // 6. Validate all generated XML files
            ValidateAllXml(campaignDir);

            // 7. Put ToW_DynamicConquest at top of mods\loadorder.txt (only back up & rewrite when not already top)
            if (updateLoadOrder)
            {
                string loadOrderPath = Path.Combine(Path.Combine(_gameRoot, "mods"), "loadorder.txt");
                if (!IsModAlreadyTopInLoadOrder(loadOrderPath, ModName))
                {
                    if (File.Exists(loadOrderPath))
                    {
                        string sessionDir = _backups.NewSession();
                        _backups.BackupFile(sessionDir, _gameRoot, loadOrderPath);
                    }
                    ModWorkspace.EnsureTopInLoadOrder(_gameRoot, ModName);
                }
            }

            return res;
        }

        public bool DeactivateDynamicMod(out string message)
        {
            string modRoot = Path.Combine(Path.Combine(_gameRoot, "mods"), ModName);
            string disabledRoot = Path.Combine(Path.Combine(_gameRoot, "mods_disabled"), ModName);
            string anchorDir = Path.Combine(Path.Combine(_gameRoot, "Missions"), CampaignSid);
            bool hadMod = Directory.Exists(modRoot);
            bool hadAnchor = Directory.Exists(anchorDir);
            if (!hadMod && !hadAnchor)
            {
                message = Loc.T("msg.mod_not_active");
                return false;
            }
            string sessionDir = _backups.NewSession();
            string loadOrder = Path.Combine(Path.Combine(_gameRoot, "mods"), "loadorder.txt");
            if (File.Exists(loadOrder))
            {
                _backups.BackupFile(sessionDir, _gameRoot, loadOrder);
                List<string> kept = new List<string>();
                foreach (string line in File.ReadAllLines(loadOrder, Encoding.UTF8))
                {
                    if (!string.Equals(line.Trim(), ModName, StringComparison.OrdinalIgnoreCase))
                        kept.Add(line);
                }
                TextFile.WriteBytesAtomic(loadOrder, new UTF8Encoding(false).GetBytes(string.Join("\r\n", kept.ToArray()) + "\r\n"));
            }

            if (hadMod)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(disabledRoot));
                if (Directory.Exists(disabledRoot)) Directory.Delete(disabledRoot, true);
                Directory.Move(modRoot, disabledRoot);
            }

            if (hadAnchor)
            {
                string anchorCampaignXml = Path.Combine(anchorDir, "campaign.xml");
                if (File.Exists(anchorCampaignXml))
                    _backups.BackupFile(sessionDir, _gameRoot, anchorCampaignXml);
                Directory.Delete(anchorDir, true);
            }

            message = Loc.F("msg.mod_deactivated", ModName, CampaignSid);
            return true;
        }

        private XmlDocument BuildMissionXml(
            CampaignState state,
            CampaignEngine engine,
            MapEntryDef map,
            bool playerAttack,
            XmlDocument playerTpl,
            List<PlaceholderSlot> playerSlots,
            List<PlaceholderSlot> enemySlots,
            RectBounds playerArea,
            RectBounds enemyArea,
            RectBounds activeTerritory,
            AiForcePlan enemyPlan,
            List<string> caInfGroups,
            List<string> caArmorGroups,
            List<string> enemyMotorizedAaGroups,
            List<string> enemyTowedFlakGroups,
            ref int unitIdSeq,
            MissionBuildResult res)
        {
            XmlDocument doc = new XmlDocument();
            doc.AppendChild(doc.CreateXmlDeclaration("1.0", "utf-8", null));
            XmlElement root = doc.CreateElement("mission");
            doc.AppendChild(root);

            // <common>
            XmlElement common = doc.CreateElement("common");
            root.AppendChild(common);

            string activeDisp = SelectInner(playerTpl, "/mission/common/ActiveDispositionRects", "DispositionRect_01");
            string mapName = SelectInner(playerTpl, "/mission/common/Map", map.MapName);
            string territory = SelectInner(playerTpl, "/mission/common/Territory", "200 200 1600 1600");
            string camPos = SelectInner(playerTpl, "/mission/common/CameraInitialPosition", "CameraCurrentPosition 25");
            string camTgt = SelectInner(playerTpl, "/mission/common/CameraInitialTarget", "CameraCurrentTarget 0");

            AppendText(doc, common, "Title", string.Format("Day {0}", state.CurrentDay));
            AppendText(doc, common, "Map", mapName);
            AppendText(doc, common, "ActiveDispositionRects", activeDisp);

            // Align mission season (Summer vs Winter) with the drawn map so date-based vehicle/human skins match terrain!
            bool isWinterMap = (map.Id != null && map.Id.IndexOf("winter", StringComparison.OrdinalIgnoreCase) >= 0) ||
                               (map.MapName != null && map.MapName.IndexOf("winter", StringComparison.OrdinalIgnoreCase) >= 0) ||
                               (map.TerrainTag != null && (map.TerrainTag.Contains("冬") || map.TerrainTag.Contains("雪")));
            int histYear = CampaignEngine.GetHistoricalYear(state.CurrentDay);
            int histMonth = isWinterMap ? 1 : 7;
            int histDay = 1 + (((state.CurrentDay - 1) * 3) % 25);
            DateTime histDate = new DateTime(histYear, histMonth, histDay);
            XmlElement dateEl = doc.CreateElement("Date");
            AppendText(doc, dateEl, "Day", histDate.Day.ToString(CultureInfo.InvariantCulture));
            AppendText(doc, dateEl, "Month", histDate.Month.ToString(CultureInfo.InvariantCulture));
            AppendText(doc, dateEl, "Year", histDate.Year.ToString(CultureInfo.InvariantCulture));
            common.AppendChild(dateEl);

            AppendText(doc, common, "Territory", territory);
            if (!string.IsNullOrEmpty(map.WeatherDefault))
                AppendText(doc, common, "Weather", map.WeatherDefault);
            AppendText(doc, common, "CameraInitialPosition", camPos);
            AppendText(doc, common, "CameraInitialTarget", camTgt);
            AppendText(doc, common, "PlayerArmy", "1");
            AppendText(doc, common, "ManualComposition", "False");
            AppendText(doc, common, "OutdateReserveDetachment", "False");
            AppendText(doc, common, "MPType", "none");

            XmlElement maxIdEl = doc.CreateElement("MaxUnitID");
            common.AppendChild(maxIdEl);

            XmlElement dip = doc.CreateElement("DiplomacyConflicts");
            AppendText(doc, dip, "Army1", "2 ");
            AppendText(doc, dip, "Army2", "1 ");
            common.AppendChild(dip);

            // Copy <rects>, <points>, <zones>, <arrays> from playerTpl
            ImportOrEmpty(doc, root, playerTpl, "/mission/rects", "rects");
            {
                // Always emit DC_EnemyRetreatRect behind enemyArea (for BOTH Attack and Defense victory routs)
                XmlElement rectsEl = root.SelectSingleNode("rects") as XmlElement;
                if (rectsEl != null)
                    AppendEnemyRetreatRect(doc, rectsEl, playerArea, enemyArea, activeTerritory);
            }
            ImportOrEmpty(doc, root, playerTpl, "/mission/points", "points");
            ImportOrEmpty(doc, root, playerTpl, "/mission/zones", "zones");
            ImportOrEmpty(doc, root, playerTpl, "/mission/arrays", "arrays");

            // <support> slots (Phase 2 T2.1.4) + dedicated in-game Retreat trigger button (RECON)
            float[] spCoords = SpawnLayoutSolver.ComputeSupportSpawnPoint(territory);
            string spawnPt = string.Format(CultureInfo.InvariantCulture, "{0:0} {1:0} 350", spCoords[0], spCoords[1]);
            foreach (SupportSlot sup in state.Supports)
            {
                if (sup.Charges <= 0 || string.IsNullOrEmpty(sup.Preset)) continue;
                XmlElement supEl = doc.CreateElement("support");
                AppendText(doc, supEl, "Army", "1");
                AppendText(doc, supEl, "SpawnPoint", spawnPt);
                AppendText(doc, supEl, "Preset", sup.Preset);
                AppendText(doc, supEl, "Country", sup.Country ?? engine.PlayerFaction.CountryCode);
                AppendText(doc, supEl, "Delay", sup.Delay.ToString("0.##", CultureInfo.InvariantCulture));
                AppendText(doc, supEl, "Timeout", sup.Timeout.ToString("0.##", CultureInfo.InvariantCulture));
                AppendText(doc, supEl, "Calldown", sup.Calldown.ToString("0.##", CultureInfo.InvariantCulture));
                AppendText(doc, supEl, "Cost", "0");
                AppendText(doc, supEl, "DynamicCost", "False");
                AppendText(doc, supEl, "NumCalls", sup.Charges.ToString(CultureInfo.InvariantCulture));
                AppendText(doc, supEl, "NumAmmo", sup.Charges.ToString(CultureInfo.InvariantCulture));
                root.AppendChild(supEl);
                res.SupportsWritten++;
            }

            // Always inject a harmless RECON support icon for player Army 1 so clicking it in-game
            // immediately triggers _DC_RetreatWatch -> MissionFail() (Defeat settlement & auto-exit).
            string retreatPreset = string.Equals(engine.PlayerFaction.CountryCode, "ger", StringComparison.OrdinalIgnoreCase)
                ? "Recon_Ger_Fi_156_1unit_5calls"
                : "Recon_Rus_U_2VS_1unit_5calls";
            XmlElement retSup = doc.CreateElement("support");
            AppendText(doc, retSup, "Army", "1");
            AppendText(doc, retSup, "SpawnPoint", spawnPt);
            AppendText(doc, retSup, "Preset", retreatPreset);
            AppendText(doc, retSup, "Country", engine.PlayerFaction.CountryCode);
            AppendText(doc, retSup, "Delay", "999");
            AppendText(doc, retSup, "Timeout", "1");
            AppendText(doc, retSup, "Calldown", "999");
            AppendText(doc, retSup, "Cost", "0");
            AppendText(doc, retSup, "DynamicCost", "False");
            AppendText(doc, retSup, "NumCalls", "1");
            AppendText(doc, retSup, "NumAmmo", "1");
            root.AppendChild(retSup);

            // Player <army> (ArmyId = 1, all deployed units with Sleep=False)
            // Also record exact player placeholders into <ArmyComposition> so generateDynamicDeployment()
            // never bunches or displaces units outside DispositionRect_01 on briefing/restart.
            XmlElement armyCompEl = doc.CreateElement("ArmyComposition");
            armyCompEl.AppendChild(doc.CreateElement("Outdated"));
            armyCompEl.AppendChild(doc.CreateElement("Permission"));
            XmlElement placeholdersEl = doc.CreateElement("Placeholders");
            armyCompEl.AppendChild(placeholdersEl);
            root.AppendChild(armyCompEl);

            XmlElement playerArmyEl = doc.CreateElement("army");
            AppendText(doc, playerArmyEl, "ArmyId", "1");
            AppendText(doc, playerArmyEl, "Country", engine.PlayerFaction.CountryCode.ToUpperInvariant());
            AppendText(doc, playerArmyEl, "InitialExperiencePoints", "0");
            AppendText(doc, playerArmyEl, "Color", "Blue");
            AppendText(doc, playerArmyEl, "state", "static_army");
            XmlElement pGroups = doc.CreateElement("groups");
            playerArmyEl.AppendChild(pGroups);

            List<float[]> usedPlayerPts = new List<float[]>();
            int pFallbackIdx = 0;
            foreach (RosterUnit ru in state.Roster)
            {
                if (!ru.Deployed || !string.Equals(ru.Status, "Active", StringComparison.OrdinalIgnoreCase))
                    continue;

                PlaceholderSlot slot = SpawnLayoutSolver.ClaimPlaceholder(playerSlots, ru.Classification, playerArea, ref pFallbackIdx);
                SpawnLayoutSolver.EnsureInsideRectAndSpaced(slot, playerArea, usedPlayerPts, 10f, 14f);
                usedPlayerPts.Add(new[] { slot.X, slot.Y });

                // Mirror exact slot inside <ArmyComposition><Placeholders>
                XmlElement phEl = doc.CreateElement("Placeholder");
                AppendText(doc, phEl, "Classification", string.IsNullOrEmpty(ru.Classification) ? "TANKS" : ru.Classification.ToUpperInvariant());
                AppendText(doc, phEl, "Point", SpawnLayoutSolver.FormatPoint(slot.X, slot.Y));
                AppendText(doc, phEl, "Azimut", slot.Azimut.ToString("0.#", CultureInfo.InvariantCulture));
                placeholdersEl.AppendChild(phEl);

                XmlElement grpEl = doc.CreateElement("group");
                AppendText(doc, grpEl, "Name", ru.Id);
                AppendText(doc, grpEl, "Sleep", "False");
                AppendText(doc, grpEl, "Cost", "0");
                AppendText(doc, grpEl, "DynamicCost", "False");

                string crewSetOverride = null;
                string vehicleSkinOverride = null;
                if (engine.PlayerFaction != null &&
                    !string.Equals(ru.Country, engine.PlayerFaction.CountryCode, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(ru.Classification, "detachment", StringComparison.OrdinalIgnoreCase))
                {
                    CapturedOverrideResult ov = CapturedUnitCustomizer.EnsureOverrides(
                        res.ModRoot, _gameRoot, state.OverlayModName, ru.FullName, isWinterMap, engine.PlayerFaction, engine.Units);
                    crewSetOverride = ov.CrewSetName;
                    vehicleSkinOverride = ov.VehicleSkinName;
                }

                XmlElement unitEl = BuildUnitElement(
                    doc, ru.FullName, ru.Id, ru.EngineCrewLevel, ru.CurrentCrew,
                    ru.Crew, ru.BrokenParts, crewSetOverride, vehicleSkinOverride, slot, playerArea, engine.PlayerFaction, engine.Units, true, ref unitIdSeq);
                grpEl.AppendChild(unitEl);
                pGroups.AppendChild(grpEl);
                res.PlayerUnitsWritten++;
            }
            root.AppendChild(playerArmyEl);

            // Enemy <army> (ArmyId = 2)
            XmlElement enemyArmyEl = doc.CreateElement("army");
            AppendText(doc, enemyArmyEl, "ArmyId", "2");
            AppendText(doc, enemyArmyEl, "Country", engine.EnemyFaction.CountryCode.ToUpperInvariant());
            AppendText(doc, enemyArmyEl, "InitialExperiencePoints", "0");
            AppendText(doc, enemyArmyEl, "Color", "Red");
            AppendText(doc, enemyArmyEl, "state", "static_army");
            XmlElement eGroups = doc.CreateElement("groups");
            enemyArmyEl.AppendChild(eGroups);

            // Two-pass enemy slot assignment + tactical defense handling:
            //   1) Exact classification match
            //   2) Same-family match (Armor / Gun / Infantry) — armor never steals mortar/HMG/artillery pits!
            //   3) Direction-aware, depth-tiered, staggered fallback (defending armor deploys in rear half behind trenches)
            //   4) Overflow defending AI infantry takes real cover from actors.static around RectDefend,
            //      or pairs with detached armor for an early combined-arms counterattack.
            List<MapCoverPoint> coverPoints = playerAttack ? MapCoverCatalog.Load(_gameRoot, map.MapName, state.OverlayModName) : null;
            EnemyDeploymentPlan tactics = SpawnLayoutSolver.AssignEnemySlotsWithTactics(
                enemyPlan.Units, enemySlots, playerArea, enemyArea, activeTerritory, coverPoints, playerAttack,
                state.RandomSeed ^ (state.CurrentDay * 997));
            PlaceholderSlot[] assignedEnemySlots = tactics.Slots;
            res.EnemyCoverInfantryCount = tactics.CoverAssignedInfantryCount;
            res.EnemyCounterAttackInfCount = tactics.CounterAttackInfantryIndices.Count;
            res.EnemyCounterAttackArmorCount = tactics.CounterAttackArmorIndices.Count;

            for (int i = 0; i < enemyPlan.Units.Count; i++)
            {
                AiUnitSpec ai = enemyPlan.Units[i];
                PlaceholderSlot slot = assignedEnemySlots[i];
                string grpName = string.Format("AI_GRP_{0:00}", i + 1);
                if (tactics.CounterAttackInfantryIndices.Contains(i) && caInfGroups != null)
                    caInfGroups.Add(grpName);
                if (tactics.CounterAttackArmorIndices.Contains(i) && caArmorGroups != null)
                    caArmorGroups.Add(grpName);
                if (string.Equals(ai.Classification, "Flak", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(engine.ResolveUnitTag(ai.FullName, ai.Cost), "motorized_AA_gun", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(engine.ResolveUnitTag(ai.FullName, ai.Cost), "tow_AA_gun", StringComparison.OrdinalIgnoreCase))
                {
                    string resolvedTag = engine.ResolveUnitTag(ai.FullName, ai.Cost);
                    if (string.Equals(resolvedTag, "motorized_AA_gun", StringComparison.OrdinalIgnoreCase))
                    {
                        if (enemyMotorizedAaGroups != null) enemyMotorizedAaGroups.Add(grpName);
                    }
                    else
                    {
                        if (enemyTowedFlakGroups != null) enemyTowedFlakGroups.Add(grpName);
                    }
                }

                XmlElement grpEl = doc.CreateElement("group");
                AppendText(doc, grpEl, "Name", grpName);
                AppendText(doc, grpEl, "Sleep", "False");
                AppendText(doc, grpEl, "Cost", "0");
                AppendText(doc, grpEl, "DynamicCost", "False");

                XmlElement unitEl = BuildUnitElement(
                    doc, ai.FullName, string.Empty, ai.CrewLevel, 99,
                    null, null, null, null, slot, null, engine.EnemyFaction, engine.Units, false, ref unitIdSeq);
                grpEl.AppendChild(unitEl);
                eGroups.AppendChild(grpEl);
                res.EnemyUnitsWritten++;
            }
            root.AppendChild(enemyArmyEl);

            maxIdEl.InnerText = (unitIdSeq + 10).ToString(CultureInfo.InvariantCulture);
            return doc;
        }

        private XmlElement BuildUnitElement(
            XmlDocument doc,
            string fullName,
            string trackingId,
            string crewLevel,
            int maxCrewHeadcount,
            List<CrewMemberState> persistentCrew,
            List<DamagedPartState> brokenParts,
            string crewSetNameOverride,
            string vehicleSkinOverride,
            PlaceholderSlot slot,
            RectBounds clampRect,
            FactionConfig sideFaction,
            UnitCatalog catalog,
            bool forceSideHumanCrew,
            ref int unitIdSeq)
        {
            UnitCatalogEntry info = catalog != null ? catalog.Find(fullName) : null;
            string xmlName = info != null ? info.UnitName : Path.GetFileName(fullName);
            string crewSetName = !string.IsNullOrEmpty(crewSetNameOverride)
                ? crewSetNameOverride
                : ((info != null && !string.IsNullOrEmpty(info.CrewSetName)) ? info.CrewSetName : "Main");
            string bpSet = (info != null && !string.IsNullOrEmpty(info.VehicleBackpackSet)) ? info.VehicleBackpackSet : "Mixed";

            XmlElement u = doc.CreateElement("unit");
            u.SetAttribute("blocked", "False");
            u.SetAttribute("blockedcrew", "False");

            AppendText(doc, u, "Name", xmlName);
            AppendText(doc, u, "UnitID", (unitIdSeq++).ToString(CultureInfo.InvariantCulture));
            AppendText(doc, u, "HealthMultiplier", "1");
            AppendText(doc, u, "FullName", fullName.ToLowerInvariant());
            // Do NOT set <UserName> to DC_Uxxxx — UnitIconPanelEx displays UserName on unit cards.
            // Tracking ID is stored in <group><Name> (GroupName) and matched reliably by BattleResultSync.
            AppendText(doc, u, "Point", SpawnLayoutSolver.FormatPoint(slot.X, slot.Y));
            AppendText(doc, u, "Azimut", slot.Azimut.ToString("0.#", CultureInfo.InvariantCulture));
            AppendText(doc, u, "CrewSetName", crewSetName);
            AppendText(doc, u, "CrewSetLevel", crewLevel);
            if (!string.IsNullOrEmpty(vehicleSkinOverride))
                AppendText(doc, u, "VehicleSkin", vehicleSkinOverride);

            if (info == null || !info.IsDetachment)
            {
                XmlElement bp = doc.CreateElement("BackpackSet");
                AppendText(doc, bp, "Name", bpSet);
                u.AppendChild(bp);
            }

            // Build authentic crew group from parts.ini CrewSlots
            List<CrewSlotDef> slots = (info != null && info.CrewSlots.Count > 0)
                ? info.CrewSlots
                : BuildFallbackCrewSlots(info, sideFaction);

            int countToSpawn = Math.Max(1, Math.Min(slots.Count, maxCrewHeadcount));
            XmlElement crewGrp = doc.CreateElement("group");
            AppendText(doc, crewGrp, "Name", (trackingId.Length > 0 ? trackingId + "_Crew" : sideFaction.Id + "_Crew_" + unitIdSeq));

            for (int i = 0; i < countToSpawn; i++)
            {
                CrewSlotDef cs = slots[i];
                CrewMemberState cm = (persistentCrew != null && i < persistentCrew.Count) ? persistentCrew[i] : null;
                bool useVeteran = cm != null && !cm.IsFreshRecruit && !string.IsNullOrEmpty(cm.FirstName);

                string humanFull = (useVeteran && !string.IsNullOrEmpty(cm.HumanUnitPath))
                    ? cm.HumanUnitPath
                    : cs.HumanUnitPath;
                bool replacedForeignCrew = false;
                if (string.IsNullOrEmpty(humanFull) ||
                    (forceSideHumanCrew && humanFull.IndexOf("/" + sideFaction.CountryCode + "/", StringComparison.OrdinalIgnoreCase) < 0))
                {
                    // Captured enemy vehicle/gun manned by player faction crew!
                    bool isTankLike = info != null &&
                        (string.Equals(info.Classification, "tanks", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(info.Classification, "spg", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(info.Classification, "armoredcar", StringComparison.OrdinalIgnoreCase));
                    humanFull = isTankLike ? sideFaction.HumanUnitTank : sideFaction.HumanUnitInf;
                    replacedForeignCrew = true;
                }

                float cx = slot.X + (float)(Math.Cos(i * 1.1) * 3.5);
                float cy = slot.Y + (float)(Math.Sin(i * 1.1) * 3.5);
                if (i < slot.HumanOffsets.Count)
                {
                    cx = slot.HumanOffsets[i][0];
                    cy = slot.HumanOffsets[i][1];
                }
                if (clampRect != null)
                {
                    SpawnLayoutSolver.ClampPointToRect(ref cx, ref cy, clampRect, 3f);
                }

                XmlElement cu = doc.CreateElement("unit");
                string hName = humanFull.Replace('/', '_');
                AppendText(doc, cu, "Name", hName);
                AppendText(doc, cu, "UnitID", (unitIdSeq++).ToString(CultureInfo.InvariantCulture));
                AppendText(doc, cu, "HealthMultiplier", "1");
                AppendText(doc, cu, "FullName", humanFull.ToLowerInvariant());
                string job = (useVeteran && !string.IsNullOrEmpty(cm.Job)) ? cm.Job : cs.Job;
                AppendText(doc, cu, "Job", string.IsNullOrEmpty(job) ? "infantry" : job);

                XmlElement person = doc.CreateElement("Person");
                if (useVeteran)
                {
                    string presetFirst = !string.IsNullOrEmpty(cm.PresetName) ? cm.PresetName : sideFaction.NamePreset;
                    string presetLast = !string.IsNullOrEmpty(cm.PresetLastName) ? cm.PresetLastName : sideFaction.LastNamePreset;
                    // CRITICAL: ACPersonName.LoadFromXml() calls findId(namePresets, presetName, <Name>)
                    // when CampaignManager.isStrategicMode() is false. PersonNames.ini stores BARE names
                    // (e.g. "Kirill", "Vladimirov"), NOT localized keys ("Name.Rus.Male.Kirill")!
                    string bareFirst = ExtractBarePersonToken(cm.FirstName, cm.NameKey, presetFirst);
                    string bareLast = ExtractBarePersonToken(cm.LastName, cm.LastNameKey, presetLast);

                    AppendText(doc, person, "PresetName", presetFirst);
                    if (!string.IsNullOrEmpty(bareFirst)) AppendText(doc, person, "Name", bareFirst);
                    AppendText(doc, person, "NameLocalDef", !string.IsNullOrEmpty(cm.FirstName) ? cm.FirstName : bareFirst);
                    AppendText(doc, person, "PresetLastName", presetLast);
                    if (!string.IsNullOrEmpty(bareLast)) AppendText(doc, person, "LastName", bareLast);
                    if (!string.IsNullOrEmpty(cm.LastName) || !string.IsNullOrEmpty(bareLast))
                        AppendText(doc, person, "LastNameLocalDef", !string.IsNullOrEmpty(cm.LastName) ? cm.LastName : bareLast);
                }
                else
                {
                    AppendText(doc, person, "PresetName", sideFaction.NamePreset);
                    AppendText(doc, person, "PresetLastName", sideFaction.LastNamePreset);
                }
                cu.AppendChild(person);

                if (useVeteran && !string.IsNullOrEmpty(cm.HumanSkin))
                {
                    AppendText(doc, cu, "HumanSkin", cm.HumanSkin);
                }

                XmlElement skills = doc.CreateElement("Skills");
                if (useVeteran)
                {
                    string vRank = !string.IsNullOrEmpty(cm.Rank)
                        ? cm.Rank
                        : (i == 0 ? sideFaction.DefaultRankCmd : sideFaction.DefaultRankCrew);
                    AppendText(doc, skills, "Rank", vRank);
                    AppendText(doc, skills, "Level", CrewReferenceData.LevelIntToName(cm.Level));
                    AppendText(doc, skills, "LeadershipStore", cm.LeadershipStore.ToString(CultureInfo.InvariantCulture));
                    AppendText(doc, skills, "Leadership", cm.Leadership.ToString(CultureInfo.InvariantCulture));
                    AppendText(doc, skills, "Driver", cm.Driver.ToString(CultureInfo.InvariantCulture));
                    AppendText(doc, skills, "Gunlayer", cm.Gunlayer.ToString(CultureInfo.InvariantCulture));
                    AppendText(doc, skills, "Scout", cm.Scout.ToString(CultureInfo.InvariantCulture));
                    AppendText(doc, skills, "Accuracy", cm.Accuracy.ToString(CultureInfo.InvariantCulture));
                    AppendText(doc, skills, "Intelligence", cm.Intelligence.ToString(CultureInfo.InvariantCulture));
                    AppendText(doc, skills, "Experience", cm.Experience.ToString(CultureInfo.InvariantCulture));
                    AppendText(doc, skills, "ExperienceBattle", cm.ExperienceBattle.ToString(CultureInfo.InvariantCulture));
                    AppendText(doc, skills, "ExperienceBonus", cm.ExperienceBonus.ToString(CultureInfo.InvariantCulture));
                    AppendText(doc, skills, "ExperiencePrevMission", cm.ExperiencePrevMission.ToString(CultureInfo.InvariantCulture));
                    if (cm.AwardIds != null && cm.AwardIds.Count > 0)
                    {
                        List<string> ids = new List<string>();
                        foreach (int aid in cm.AwardIds) ids.Add(aid.ToString(CultureInfo.InvariantCulture));
                        AppendText(doc, skills, "AwardIDs", string.Join(" ", ids.ToArray()));
                    }
                }
                else
                {
                    string rank = !string.IsNullOrEmpty(cs.Rank) && !forceSideHumanCrew
                        ? cs.Rank
                        : (i == 0 ? sideFaction.DefaultRankCmd : sideFaction.DefaultRankCrew);
                    AppendText(doc, skills, "Rank", rank);
                    AppendText(doc, skills, "Level", crewLevel);
                }
                cu.AppendChild(skills);

                if (useVeteran && cm.MissionsCarried > 0)
                {
                    XmlElement uStat = doc.CreateElement("UnitStat");
                    AppendText(doc, uStat, "MissionsCarried", cm.MissionsCarried.ToString(CultureInfo.InvariantCulture));
                    cu.AppendChild(uStat);
                }

                AppendText(doc, cu, "Point", SpawnLayoutSolver.FormatPoint(cx, cy));
                AppendText(doc, cu, "Azimut", slot.Azimut.ToString("0.#", CultureInfo.InvariantCulture));

                if (!replacedForeignCrew && !string.IsNullOrEmpty(cs.BackpackSet))
                {
                    XmlElement cbp = doc.CreateElement("BackpackSet");
                    AppendText(doc, cbp, "Name", cs.BackpackSet);
                    cu.AppendChild(cbp);
                }

                crewGrp.AppendChild(cu);
            }
            u.AppendChild(crewGrp);

            // Persist unrepaired real vehicle damaged parts natively via ACUnit.LoadFromXml format:
            //   <DamagedParts><DamagedPartDataIdx>idx</DamagedPartDataIdx>...</DamagedParts>
            if (brokenParts != null && brokenParts.Count > 0)
            {
                XmlElement dpEl = doc.CreateElement("DamagedParts");
                foreach (DamagedPartState bp in brokenParts)
                {
                    if (bp != null && bp.PartIndex >= 0)
                        AppendText(doc, dpEl, "DamagedPartDataIdx", bp.PartIndex.ToString(CultureInfo.InvariantCulture));
                }
                if (dpEl.HasChildNodes) u.AppendChild(dpEl);
            }
            return u;
        }

        private static string ExtractBarePersonToken(string defVal, string localKey, string presetPrefix)
        {
            if (!string.IsNullOrEmpty(defVal)) return defVal.Trim();
            if (!string.IsNullOrEmpty(localKey))
            {
                string k = localKey.Trim();
                if (!string.IsNullOrEmpty(presetPrefix) &&
                    k.StartsWith(presetPrefix + ".", StringComparison.OrdinalIgnoreCase))
                {
                    return k.Substring(presetPrefix.Length + 1).Trim();
                }
                int dot = k.LastIndexOf('.');
                if (dot >= 0 && dot + 1 < k.Length) return k.Substring(dot + 1).Trim();
                return k;
            }
            return string.Empty;
        }

        private static List<CrewSlotDef> BuildFallbackCrewSlots(UnitCatalogEntry info, FactionConfig side)
        {
            List<CrewSlotDef> list = new List<CrewSlotDef>();
            bool det = info != null && info.IsDetachment;
            string[] jobs = det
                ? new[] { "commander", "infantry", "infantry", "infantry", "infantry", "infantry" }
                : new[] { "commander", "driver", "shooter", "loader" };
            for (int i = 0; i < jobs.Length; i++)
            {
                list.Add(new CrewSlotDef
                {
                    SlotIndex = (i + 1).ToString("00"),
                    Job = jobs[i],
                    HumanUnitPath = det ? side.HumanUnitInf : side.HumanUnitTank,
                    Rank = i == 0 ? side.DefaultRankCmd : side.DefaultRankCrew,
                    BackpackSet = string.Empty
                });
            }
            return list;
        }

        private static void CleanStaleCapturedOverrides(string modRoot)
        {
            if (string.IsNullOrEmpty(modRoot)) return;
            string[] staleDirs = new[]
            {
                Path.Combine(Path.Combine(modRoot, "Data"), "Units"),
                Path.Combine(Path.Combine(modRoot, "Data"), "Items"),
                Path.Combine(modRoot, "3dobj"),
                Path.Combine(modRoot, "models"),
                Path.Combine(modRoot, "Local")
            };
            foreach (string d in staleDirs)
            {
                if (!Directory.Exists(d)) continue;
                try { Directory.Delete(d, true); }
                catch { }
            }
        }

        private void DeployBundledModAssets(string modRoot, string overlayModName)
        {
            string bundledRoot = ModAssetResolver.ResolveBundledAssetsRoot();
            if (string.IsNullOrEmpty(bundledRoot) || !Directory.Exists(bundledRoot)) return;

            // 1. Copy static bundled subtrees (custom Detachments, Human classes, weapon fixes, winter icon fix)
            string[] staticSubtrees = new[]
            {
                Path.Combine("Data", Path.Combine("Units", "Detachment")),
                Path.Combine("Data", Path.Combine("Units", "Human")),
                Path.Combine("Data", "Items"),
                "models"
            };
            foreach (string sub in staticSubtrees)
            {
                string srcDir = Path.Combine(bundledRoot, sub);
                if (!Directory.Exists(srcDir)) continue;
                foreach (string srcFile in Directory.GetFiles(srcDir, "*", SearchOption.AllDirectories))
                {
                    string rel = srcFile.Substring(bundledRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string dstFile = Path.Combine(modRoot, rel);
                    string dstDir = Path.GetDirectoryName(dstFile);
                    if (!string.IsNullOrEmpty(dstDir)) Directory.CreateDirectory(dstDir);
                    TextFile.WriteBytesAtomic(dstFile, File.ReadAllBytes(srcFile));
                }
            }

            // 2. Non-destructively merge pure-ASCII BackPackSet patches onto upstream Human\*\parts.ini
            //    (preserves CP1251 Russian comments byte-for-byte and skips already-existing sections!)
            string[][] bpTargets = new[]
            {
                new[] { "Human_Rus_Infantry.ini",           "Data/Units/Human/Rus/Infantry/parts.ini" },
                new[] { "Human_Rus_Kursk1943_infantry.ini", "Data/Units/Human/Rus/Kursk1943_infantry/parts.ini" },
                new[] { "Human_Ger_Infantry.ini",           "Data/Units/Human/Ger/Infantry/parts.ini" },
                new[] { "Human_Ger_Kursk1943_infantry.ini", "Data/Units/Human/Ger/Kursk1943_infantry/parts.ini" },
                new[] { "Human_Ger_Norm_infantry.ini",      "Data/Units/Human/Ger/Norm_infantry/parts.ini" }
            };
            string patchDir = Path.Combine(bundledRoot, "BackPackPatches");
            if (Directory.Exists(patchDir))
            {
                Encoding cp1251 = Encoding.GetEncoding(1251);
                foreach (string[] pair in bpTargets)
                {
                    string patchFile = Path.Combine(patchDir, pair[0]);
                    if (!File.Exists(patchFile)) continue;

                    string upstreamPath = ModAssetResolver.ResolveReadPath(_gameRoot, overlayModName, pair[1], false);
                    if (string.IsNullOrEmpty(upstreamPath) || !File.Exists(upstreamPath)) continue;

                    byte[] origBytes = File.ReadAllBytes(upstreamPath);
                    string origText = cp1251.GetString(origBytes);
                    string patchText = File.ReadAllText(patchFile, Encoding.ASCII);

                    string toAppend = ExtractMissingIniSections(origText, patchText);
                    if (toAppend.Length > 0)
                    {
                        byte[] appendBytes = Encoding.ASCII.GetBytes("\r\n\r\n" + toAppend);
                        byte[] merged = new byte[origBytes.Length + appendBytes.Length];
                        Buffer.BlockCopy(origBytes, 0, merged, 0, origBytes.Length);
                        Buffer.BlockCopy(appendBytes, 0, merged, origBytes.Length, appendBytes.Length);
                        string dstFile = Path.Combine(modRoot, pair[1].Replace('/', Path.DirectorySeparatorChar));
                        string dstDir = Path.GetDirectoryName(dstFile);
                        if (!string.IsNullOrEmpty(dstDir)) Directory.CreateDirectory(dstDir);
                        TextFile.WriteBytesAtomic(dstFile, merged);
                    }
                    else if (!string.Equals(Path.GetDirectoryName(upstreamPath), Path.Combine(modRoot, Path.GetDirectoryName(pair[1]).Replace('/', Path.DirectorySeparatorChar)), StringComparison.OrdinalIgnoreCase))
                    {
                        // Upstream mod already has every section; no extra write needed (engine loads upstream directly).
                    }
                }
            }

            // 3. Non-destructively merge Local\{zh,en}\units.utf8 onto upstream unit localization files
            //    so vanilla/upstream unit names are never blanked out by whole-file override.
            foreach (string lang in new[] { "zh", "en" })
            {
                string bundledLoc = Path.Combine(bundledRoot, Path.Combine("Local", Path.Combine(lang, "units.utf8")));
                if (!File.Exists(bundledLoc)) continue;
                string relLoc = "Local/" + lang + "/units.utf8";
                string upstreamLoc = ModAssetResolver.ResolveReadPath(_gameRoot, overlayModName, relLoc, false);
                if (string.IsNullOrEmpty(upstreamLoc) || !File.Exists(upstreamLoc)) continue;

                byte[] origBytes = File.ReadAllBytes(upstreamLoc);
                bool hasBom = origBytes.Length >= 3 && origBytes[0] == 0xEF && origBytes[1] == 0xBB && origBytes[2] == 0xBF;
                string origText = Encoding.UTF8.GetString(origBytes, hasBom ? 3 : 0, origBytes.Length - (hasBom ? 3 : 0));
                string nl = origText.Contains("\r\n") ? "\r\n" : "\n";

                HashSet<string> existingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in origText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
                {
                    string s = raw.Trim();
                    int tab = s.IndexOf('\t');
                    if (tab > 0) existingKeys.Add(s.Substring(0, tab).Trim());
                }

                List<string> missingLines = new List<string>();
                foreach (string raw in File.ReadAllLines(bundledLoc, Encoding.UTF8))
                {
                    string s = raw.Trim();
                    if (s.Length == 0) continue;
                    int tab = s.IndexOf('\t');
                    if (tab <= 0) continue;
                    string key = s.Substring(0, tab).Trim();
                    if (!existingKeys.Contains(key))
                    {
                        missingLines.Add(raw.TrimEnd('\r', '\n'));
                        existingKeys.Add(key);
                    }
                }

                if (missingLines.Count > 0)
                {
                    StringBuilder sb = new StringBuilder(origText);
                    if (sb.Length > 0 && sb[sb.Length - 1] != '\n') sb.Append(nl);
                    foreach (string ml in missingLines)
                    {
                        sb.Append(ml);
                        sb.Append(nl);
                    }
                    byte[] bodyBytes = new UTF8Encoding(false).GetBytes(sb.ToString());
                    byte[] outBytes;
                    if (hasBom)
                    {
                        outBytes = new byte[3 + bodyBytes.Length];
                        outBytes[0] = 0xEF; outBytes[1] = 0xBB; outBytes[2] = 0xBF;
                        Buffer.BlockCopy(bodyBytes, 0, outBytes, 3, bodyBytes.Length);
                    }
                    else
                    {
                        outBytes = bodyBytes;
                    }
                    string dstLoc = Path.Combine(modRoot, relLoc.Replace('/', Path.DirectorySeparatorChar));
                    string dstLocDir = Path.GetDirectoryName(dstLoc);
                    if (!string.IsNullOrEmpty(dstLocDir)) Directory.CreateDirectory(dstLocDir);
                    TextFile.WriteBytesAtomic(dstLoc, outBytes);
                }
            }
        }

        private static string ExtractMissingIniSections(string upstreamText, string patchText)
        {
            HashSet<string> existingHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in upstreamText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
            {
                string t = raw.Trim();
                if (t.StartsWith("[") && t.EndsWith("]"))
                    existingHeaders.Add(t);
            }

            StringBuilder result = new StringBuilder();
            string curHeader = null;
            StringBuilder curBlock = null;
            Action flushBlock = delegate
            {
                if (curHeader != null && curBlock != null && !existingHeaders.Contains(curHeader))
                {
                    existingHeaders.Add(curHeader);
                    result.Append(curBlock.ToString().TrimEnd('\r', '\n'));
                    result.Append("\r\n\r\n");
                }
            };

            foreach (string raw in patchText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
            {
                string t = raw.Trim();
                if (t.StartsWith("[") && t.EndsWith("]"))
                {
                    flushBlock();
                    curHeader = t;
                    curBlock = new StringBuilder();
                    curBlock.AppendLine(raw);
                }
                else if (curBlock != null)
                {
                    curBlock.AppendLine(raw);
                }
            }
            flushBlock();
            return result.ToString().TrimEnd('\r', '\n');
        }

        private static bool IsModAlreadyTopInLoadOrder(string loadOrderPath, string modName)
        {
            if (string.IsNullOrEmpty(loadOrderPath) || !File.Exists(loadOrderPath)) return false;
            try
            {
                foreach (string raw in File.ReadAllLines(loadOrderPath, Encoding.UTF8))
                {
                    string t = raw.Trim();
                    if (t.Length == 0) continue;
                    return string.Equals(t, modName, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch
            {
            }
            return false;
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        private void EnsureAnchorCampaignFile(string anchorDir, string modCampaignXmlPath)
        {
            Directory.CreateDirectory(anchorDir);
            string dst = Path.Combine(anchorDir, "campaign.xml");
            byte[] newBytes = File.ReadAllBytes(modCampaignXmlPath);
            if (File.Exists(dst))
            {
                byte[] oldBytes = File.ReadAllBytes(dst);
                if (BytesEqual(oldBytes, newBytes)) return; // Skip redundant backup & write when unchanged
                string sessionDir = _backups.NewSession();
                _backups.BackupFile(sessionDir, _gameRoot, dst);
            }
            TextFile.WriteBytesAtomic(dst, newBytes);
        }

        private static void WriteCampaignXml(string campaignDir, CampaignState state, string daySid, string dayFolder, string nextSid, string nextFolder)
        {
            XmlDocument doc = new XmlDocument();
            doc.AppendChild(doc.CreateXmlDeclaration("1.0", "utf-8", null));
            XmlElement root = doc.CreateElement("Campaign");
            doc.AppendChild(root);

            AppendText(doc, root, "Type", "CAMPAIGN");
            AppendText(doc, root, "SID", CampaignSid);
            AppendText(doc, root, "UserCampaign", "True");
            AppendText(doc, root, "DynamicCampaign", "True");
            AppendText(doc, root, "StrategicMode", "False");
            AppendText(doc, root, "Country", state.PlayerFactionId.ToUpperInvariant());

            XmlElement m0 = doc.CreateElement("Mission");
            AppendText(doc, m0, "Number", "0");
            AppendText(doc, m0, "SID", daySid);
            AppendText(doc, m0, "Name", dayFolder);
            AppendText(doc, m0, "Country", state.PlayerFactionId.ToUpperInvariant());
            AppendText(doc, m0, "Success", nextSid);
            AppendText(doc, m0, "Failed", nextSid);
            root.AppendChild(m0);

            XmlElement m1 = doc.CreateElement("Mission");
            AppendText(doc, m1, "Number", "1");
            AppendText(doc, m1, "SID", nextSid);
            AppendText(doc, m1, "Name", nextFolder);
            AppendText(doc, m1, "Country", state.PlayerFactionId.ToUpperInvariant());
            AppendText(doc, m1, "Success", "END");
            AppendText(doc, m1, "Failed", "MENU");
            root.AppendChild(m1);

            SaveXmlAtomic(doc, Path.Combine(campaignDir, "campaign.xml"));
        }

        private static void WriteCampaignTexts(string campaignDir, CampaignState state, MapEntryDef map, string daySid, string nextSid)
        {
            string modeZh = string.Equals(state.CurrentMode, "ATTACK", StringComparison.OrdinalIgnoreCase) ? "进攻战" : "防御战";
            string modeEn = string.Equals(state.CurrentMode, "ATTACK", StringComparison.OrdinalIgnoreCase) ? "Attack" : "Defense";
            string dayName = string.Format("Day {0}", state.CurrentDay);
            Dictionary<string, string> enDict = Loc.LoadRawDictionary(Loc.ResolveDefaultAppRoot(), "en");
            string mapEn;
            if (!enDict.TryGetValue("map." + map.Id, out mapEn) || string.IsNullOrEmpty(mapEn)) mapEn = map.Id;
            string docEn;
            if (!enDict.TryGetValue("doctrine." + Loc.NormalizeDoctrineKey(state.CurrentEnemyDoctrine), out docEn)) docEn = state.CurrentEnemyDoctrine;
            string zh = string.Format(
                "[{0}.FullName]\r\n{1}\r\n[{0}.Description]\r\n无尽动态征服战役（当前 {2} · {3} · {4}）\r\n" +
                "[{5}.FullName]\r\n{2}\r\n[{5}.Description]\r\n战场：{4}（{6}）\\n模式：{3}\\n敌军侦察：{7}\\n撤退：局内呼叫右下角侦察支援图标即可立即撤退（计为失败）。\r\n" +
                "[{8}.FullName]\r\n{2}\r\n[{8}.Description]\r\n战斗结束\r\n",
                CampaignSid, dayName, dayName, modeZh, map.NameZh,
                daySid, map.TerrainTag, state.CurrentEnemyDoctrine, nextSid);

            string en = string.Format(
                "[{0}.FullName]\r\n{1}\r\n[{0}.Description]\r\nUnlimited Dynamic Conquest ({2} - {3} - {4})\r\n" +
                "[{5}.FullName]\r\n{2}\r\n[{5}.Description]\r\nMap: {4}\\nMode: {3}\\nEnemy Intel: {7}\\nRetreat: Call the Recon support icon in the bottom-right bar (counts as Defeat).\r\n" +
                "[{6}.FullName]\r\n{2}\r\n[{6}.Description]\r\nBattle Complete\r\n",
                CampaignSid, dayName, dayName, modeEn, mapEn, daySid, nextSid, docEn);

            WriteUtf8(Path.Combine(campaignDir, "texts.utf8"), string.Equals(Loc.GameLocale, "en", StringComparison.OrdinalIgnoreCase) ? en : zh);
            WriteUtf8(Path.Combine(Path.Combine(campaignDir, "zh"), "texts.utf8"), zh);
            WriteUtf8(Path.Combine(Path.Combine(campaignDir, "en"), "texts.utf8"), en);
        }

        private static void WriteMissionTexts(string missionDir, CampaignState state, MapEntryDef map, AiForcePlan enemyPlan)
        {
            string dayName = string.Format("Day {0}", state.CurrentDay);
            Dictionary<string, string> enDict = Loc.LoadRawDictionary(Loc.ResolveDefaultAppRoot(), "en");
            string mapEn;
            if (!enDict.TryGetValue("map." + map.Id, out mapEn) || string.IsNullOrEmpty(mapEn)) mapEn = map.Id;
            string zh = string.Format(
                "[Mission.FullName]\r\n{0}\r\n[Mission.Description]\r\n{0} · {1}（{2}）\\n敌军类型：{3}（约 {4} 支单位）\r\n",
                dayName, map.NameZh, map.TerrainTag, enemyPlan.DoctrineName, enemyPlan.Units.Count);
            string en = string.Format(
                "[Mission.FullName]\r\n{0}\r\n[Mission.Description]\r\nMap: {1} ({2})\\nEnemy: {3} units.\r\n",
                dayName, mapEn, state.CurrentMode, enemyPlan.Units.Count);

            WriteUtf8(Path.Combine(missionDir, "texts.utf8"), string.Equals(Loc.GameLocale, "en", StringComparison.OrdinalIgnoreCase) ? en : zh);
            WriteUtf8(Path.Combine(Path.Combine(missionDir, "zh"), "texts.utf8"), zh);
            WriteUtf8(Path.Combine(Path.Combine(missionDir, "en"), "texts.utf8"), en);
        }

        private static void WriteBriefingXml(string path)
        {
            string xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<Briefing>\r\n\t<Mission>\r\n\t\t<Submission>\r\n\t\t\t<Number>0</Number>\r\n\t\t\t<SID>Mission</SID>\r\n\t\t\t<State>HIDE</State>\r\n\t\t\t<EXP>500</EXP>\r\n\t\t</Submission>\r\n\t</Mission>\r\n</Briefing>\r\n";
            WriteUtf8(path, xml);
        }

        private static void WriteEffectsXml(string path)
        {
            WriteUtf8(path, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<Effects />\r\n");
        }

        private static void CopyAmbientXml(string genDir, string dstPath)
        {
            string src = Path.Combine(genDir, "ambient.xml");
            if (File.Exists(src))
            {
                TextFile.WriteBytesAtomic(dstPath, File.ReadAllBytes(src));
            }
            else
            {
                WriteUtf8(dstPath, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<Ambient />\r\n");
            }
        }

        private static void ValidateAllXml(string dir)
        {
            foreach (string xmlFile in Directory.GetFiles(dir, "*.xml", SearchOption.AllDirectories))
            {
                XmlDocument check = new XmlDocument();
                check.XmlResolver = null;
                check.Load(xmlFile);
            }
        }

        private static XmlDocument LoadXml(string path)
        {
            XmlDocument doc = new XmlDocument();
            doc.XmlResolver = null;
            doc.Load(path);
            return doc;
        }

        private static void SaveXmlAtomic(XmlDocument doc, string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            XmlWriterSettings settings = new XmlWriterSettings();
            settings.Encoding = new UTF8Encoding(false);
            settings.Indent = true;
            settings.IndentChars = "\t";
            settings.NewLineChars = "\r\n";
            using (MemoryStream ms = new MemoryStream())
            {
                using (XmlWriter w = XmlWriter.Create(ms, settings))
                    doc.Save(w);
                TextFile.WriteBytesAtomic(path, ms.ToArray());
            }
        }

        private static void WriteUtf8(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            TextFile.WriteBytesAtomic(path, new UTF8Encoding(false).GetBytes(content));
        }

        private static void AppendText(XmlDocument doc, XmlElement parent, string name, string text)
        {
            XmlElement el = doc.CreateElement(name);
            el.InnerText = text ?? string.Empty;
            parent.AppendChild(el);
        }

        private static void AppendEnemyRetreatRect(
            XmlDocument doc,
            XmlElement rectsEl,
            RectBounds playerArea,
            RectBounds enemyArea,
            RectBounds activeTerritory)
        {
            float ecx = enemyArea != null ? enemyArea.X + enemyArea.W * 0.5f : 500f;
            float ecy = enemyArea != null ? enemyArea.Y + enemyArea.H * 0.5f : 500f;
            float pcx = playerArea != null ? playerArea.X + playerArea.W * 0.5f : ecx;
            float pcy = playerArea != null ? playerArea.Y + playerArea.H * 0.5f : ecy + 500f;
            float dx = ecx - pcx;
            float dy = ecy - pcy;
            float len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 1f) { dx = 0f; dy = -1f; len = 1f; }
            float rearX = dx / len;
            float rearY = dy / len;

            // Place the enemy retreat zone far behind the defender's line (away from the attacker),
            // clamped inside the active map territory. Vanilla attack_*.xml often places RectRetreat
            // directly on top of the player's own spawn!
            float tx = ecx + rearX * 520f;
            float ty = ecy + rearY * 520f;
            float rectW = 180f;
            float rectH = 180f;
            if (activeTerritory != null)
            {
                rectW = Math.Min(rectW, Math.Max(60f, activeTerritory.W * 0.25f));
                rectH = Math.Min(rectH, Math.Max(60f, activeTerritory.H * 0.25f));
                float minX = activeTerritory.X + 20f;
                float maxX = activeTerritory.X + activeTerritory.W - rectW - 20f;
                float minY = activeTerritory.Y + 20f;
                float maxY = activeTerritory.Y + activeTerritory.H - rectH - 20f;
                tx = Math.Max(minX, Math.Min(tx - rectW * 0.5f, Math.Max(minX, maxX)));
                ty = Math.Max(minY, Math.Min(ty - rectH * 0.5f, Math.Max(minY, maxY)));
            }
            else
            {
                tx -= rectW * 0.5f;
                ty -= rectH * 0.5f;
            }

            XmlNode existing = rectsEl.SelectSingleNode("rect[@name='DC_EnemyRetreatRect']");
            if (existing != null) rectsEl.RemoveChild(existing);

            XmlElement el = doc.CreateElement("rect");
            el.SetAttribute("name", "DC_EnemyRetreatRect");
            el.SetAttribute("color", "255, 80, 80");
            el.SetAttribute("x", tx.ToString("0.###", CultureInfo.InvariantCulture));
            el.SetAttribute("y", ty.ToString("0.###", CultureInfo.InvariantCulture));
            el.SetAttribute("width", rectW.ToString("0.###", CultureInfo.InvariantCulture));
            el.SetAttribute("height", rectH.ToString("0.###", CultureInfo.InvariantCulture));
            rectsEl.AppendChild(el);
        }

        private static void ImportOrEmpty(XmlDocument dst, XmlElement dstRoot, XmlDocument src, string xpath, string elemName)
        {
            XmlNode found = src.SelectSingleNode(xpath);
            if (found != null) dstRoot.AppendChild(dst.ImportNode(found, true));
            else dstRoot.AppendChild(dst.CreateElement(elemName));
        }

        private static string SelectInner(XmlDocument doc, string xpath, string fallback)
        {
            XmlNode n = doc.SelectSingleNode(xpath);
            if (n == null || string.IsNullOrWhiteSpace(n.InnerText)) return fallback;
            return n.InnerText.Trim();
        }
    }
}
