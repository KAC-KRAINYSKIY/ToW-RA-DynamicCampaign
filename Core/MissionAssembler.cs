using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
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

            string atkTplPath = useLarge ? atkLargePath : atkMedPath;
            string defTplPath = useLarge ? defLargePath : defMedPath;
            XmlDocument atkTpl = LoadXml(atkTplPath);
            XmlDocument defTpl = LoadXml(defTplPath);

            // Detect vanilla Generator templates where attack/defend XMLs were accidentally swapped
            // (e.g. WinterMap_03: attack_large.xml holds all 214 trenches/forts + 7 AT/HMG positions).
            List<MapCoverPoint> mapCover = MapCoverCatalog.Load(_gameRoot, map.MapName, state.OverlayModName);
            RectBounds swappedObjectiveRect = null;
            if (DetectSwappedAttackDefendTemplates(atkTpl, defTpl, mapCover))
            {
                XmlDocument tmpTpl = atkTpl;
                atkTpl = defTpl;
                defTpl = tmpTpl;
                RectBounds realDefArea = SpawnLayoutSolver.ExtractRect(defTpl, "DispositionRect_01");
                if (realDefArea == null) realDefArea = SpawnLayoutSolver.ExtractRect(defTpl, "Disposition");
                swappedObjectiveRect = ComputeObjectiveRectFromFortifications(mapCover, realDefArea);
            }

            XmlDocument playerTpl = playerAttack ? atkTpl : defTpl;
            XmlDocument enemyTpl = playerAttack ? defTpl : atkTpl;

            List<PlaceholderSlot> playerSlots = SpawnLayoutSolver.ExtractPlaceholders(playerTpl);
            List<PlaceholderSlot> enemySlots = SpawnLayoutSolver.ExtractPlaceholders(enemyTpl);

            RectBounds playerArea = SpawnLayoutSolver.ExtractRect(playerTpl, "DispositionRect_01");
            if (playerArea == null) playerArea = SpawnLayoutSolver.ExtractRect(playerTpl, "Disposition");
            RectBounds enemyArea = SpawnLayoutSolver.ExtractRect(enemyTpl, "DispositionRect_01");
            if (enemyArea == null && playerAttack) enemyArea = SpawnLayoutSolver.ExtractRect(playerTpl, "RectDefend");
            if (enemyArea == null && !playerAttack) enemyArea = SpawnLayoutSolver.ExtractRect(playerTpl, "RectRetreat");
            if (enemyArea == null) enemyArea = SpawnLayoutSolver.ExtractRect(playerTpl, "RectDefend");

            RectBounds activeTerritory = SpawnLayoutSolver.ParseTerritoryBounds(SelectInner(playerTpl, "/mission/common/Territory", string.Empty));
            bool attackerAreaOverridden = ApplyMapAttackerSpawnOverrides(
                map, playerAttack, activeTerritory,
                ref playerArea, ref enemyArea, playerSlots, enemySlots);
            RectBounds defenderObjRect;
            bool defenderAreaOverridden = ApplyMapDefenderSpawnOverrides(
                map, playerAttack, activeTerritory,
                ref playerArea, ref enemyArea, playerSlots, enemySlots, out defenderObjRect);
            if (defenderAreaOverridden && swappedObjectiveRect == null)
                swappedObjectiveRect = defenderObjRect;
            bool playerAreaTrimmed = SpawnLayoutSolver.EnsureSeparatedAreas(
                ref playerArea, ref enemyArea, activeTerritory, playerSlots, enemySlots, 320f);
            if ((playerAttack && attackerAreaOverridden) || (!playerAttack && defenderAreaOverridden))
                playerAreaTrimmed = true;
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
            List<string> enemyHeavyGroups = new List<string>();
            List<MissionEnemyHeavyManifest> enemyHeavyManifest = new List<MissionEnemyHeavyManifest>();
            XmlDocument mdoc = BuildMissionXml(
                state, engine, map, playerAttack,
                playerTpl, playerSlots, enemySlots, playerArea, enemyArea, activeTerritory, playerAreaTrimmed, attackerAreaOverridden, swappedObjectiveRect,
                enemyPlan, caInfGroups, caArmorGroups, enemyMotorizedAaGroups, enemyTowedFlakGroups, enemyHeavyGroups, enemyHeavyManifest, ref unitIdSeq, res);
            SaveXmlAtomic(mdoc, res.MissionXmlPath);
            state.CurrentMissionEnemyHeavy = enemyHeavyManifest;

            // 2. Build trigger.ini from engine's proven Generator\CAMPAIGNS\trigger_attack/defend.ini
            TriggerScriptPatcher.BuildTriggerIni(
                _gameRoot, state, playerAttack, Path.Combine(missionDir, "trigger.ini"), res,
                caInfGroups, caArmorGroups, enemyMotorizedAaGroups, enemyTowedFlakGroups, enemyHeavyGroups);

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
            bool playerAreaTrimmed,
            bool attackerAreaOverridden,
            RectBounds swappedObjectiveRect,
            AiForcePlan enemyPlan,
            List<string> caInfGroups,
            List<string> caArmorGroups,
            List<string> enemyMotorizedAaGroups,
            List<string> enemyTowedFlakGroups,
            List<string> enemyHeavyGroups,
            List<MissionEnemyHeavyManifest> enemyHeavyManifest,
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
            if (swappedObjectiveRect != null && playerAttack)
                AppendText(doc, common, "ActiveReckonRects", "Rect_1");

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
                XmlElement rectsEl = root.SelectSingleNode("rects") as XmlElement;
                if (rectsEl != null)
                {
                    if (playerAreaTrimmed && playerArea != null)
                    {
                        XmlElement dispEl = null;
                        foreach (XmlNode rn in rectsEl.SelectNodes("rect"))
                        {
                            XmlElement rel = rn as XmlElement;
                            if (rel == null) continue;
                            if (string.Equals(rel.GetAttribute("name"), activeDisp, StringComparison.OrdinalIgnoreCase))
                            {
                                dispEl = rel;
                                break;
                            }
                            if (dispEl == null && string.Equals(rel.GetAttribute("name"), "DispositionRect_01", StringComparison.OrdinalIgnoreCase))
                                dispEl = rel;
                        }
                        if (dispEl != null)
                        {
                            dispEl.SetAttribute("x", playerArea.X.ToString("0.###", CultureInfo.InvariantCulture));
                            dispEl.SetAttribute("y", playerArea.Y.ToString("0.###", CultureInfo.InvariantCulture));
                            dispEl.SetAttribute("width", playerArea.W.ToString("0.###", CultureInfo.InvariantCulture));
                            dispEl.SetAttribute("height", playerArea.H.ToString("0.###", CultureInfo.InvariantCulture));
                        }
                        if (attackerAreaOverridden && playerAttack)
                        {
                            SetOrCreateRect(doc, rectsEl, "RectRetreat", "255, 210, 0", playerArea);
                        }
                    }
                    if (swappedObjectiveRect != null)
                    {
                        SetOrCreateRect(doc, rectsEl, "RectDefend", "255, 210, 0", swappedObjectiveRect);
                        if (playerAttack)
                        {
                            RectBounds reckonRect = new RectBounds
                            {
                                X = (swappedObjectiveRect.X + swappedObjectiveRect.W * 0.5f) - 40f,
                                Y = (swappedObjectiveRect.Y + swappedObjectiveRect.H * 0.5f) - 40f,
                                W = 80f,
                                H = 80f
                            };
                            SetOrCreateRect(doc, rectsEl, "Rect_1", "255, 210, 0", reckonRect);
                        }
                        if (playerArea != null)
                        {
                            SetOrCreateRect(doc, rectsEl, "RectRetreat", "255, 210, 0", playerArea);
                            RectBounds reinfRect = new RectBounds
                            {
                                X = playerArea.X + Math.Min(10f, playerArea.W * 0.1f),
                                Y = playerArea.Y + Math.Min(10f, playerArea.H * 0.1f),
                                W = Math.Min(160f, Math.Max(40f, playerArea.W - 20f)),
                                H = Math.Min(160f, Math.Max(40f, playerArea.H - 20f))
                            };
                            SetOrCreateRect(doc, rectsEl, "RectReinforce_1", "255, 210, 0", reinfRect);
                        }
                    }
                    // Always emit DC_EnemyRetreatRect behind enemyArea (for BOTH Attack and Defense victory routs)
                    AppendEnemyRetreatRect(doc, rectsEl, playerArea, enemyArea, activeTerritory);
                }
            }
            ImportOrEmpty(doc, root, playerTpl, "/mission/points", "points");
            if (swappedObjectiveRect != null)
            {
                XmlElement pointsEl = root.SelectSingleNode("points") as XmlElement;
                if (pointsEl != null)
                {
                    float objCx = swappedObjectiveRect.X + swappedObjectiveRect.W * 0.5f;
                    float objCy = swappedObjectiveRect.Y + swappedObjectiveRect.H * 0.5f;
                    float pCx = playerArea != null ? (playerArea.X + playerArea.W * 0.5f) : objCx;
                    float pCy = playerArea != null ? (playerArea.Y + playerArea.H * 0.5f) : objCy;
                    float eCx = enemyArea != null ? (enemyArea.X + enemyArea.W * 0.5f) : objCx;
                    float eCy = enemyArea != null ? (enemyArea.Y + enemyArea.H * 0.5f) : objCy;
                    SetOrCreatePoint(doc, pointsEl, "PointMission", objCx, objCy);
                    SetOrCreatePoint(doc, pointsEl, "CameraCurrentPosition", playerAttack ? pCx : objCx, playerAttack ? pCy : objCy);
                    SetOrCreatePoint(doc, pointsEl, "CameraCurrentTarget", playerAttack ? objCx : eCx, playerAttack ? objCy : eCy);
                }
            }
            ImportOrEmpty(doc, root, playerTpl, "/mission/zones", "zones");
            ImportOrEmpty(doc, root, playerTpl, "/mission/arrays", "arrays");

            // <support> slots (Phase 2 T2.1.4) + dedicated in-game Retreat trigger button (RECON)
            float[] spCoords = SpawnLayoutSolver.ComputeSupportSpawnPoint(territory);
            string spawnPt = string.Format(CultureInfo.InvariantCulture, "{0:0} {1:0} 350", spCoords[0], spCoords[1]);
            SupportPresetCatalog supCat = null;
            string supIniPath = ModAssetResolver.ResolveReadPath(_gameRoot, state.OverlayModName, "Data/Settings/support.ini");
            if (!string.IsNullOrEmpty(supIniPath))
                supCat = SupportPresetCatalog.LoadFromFile(supIniPath);
            foreach (SupportSlot sup in state.Supports)
            {
                if (sup.Charges <= 0 || string.IsNullOrEmpty(sup.Preset)) continue;
                float effectiveTimeout = CampaignEngine.IsAviationSupportPreset(sup.Preset, supCat)
                    ? Math.Max(sup.Timeout, CampaignEngine.AviationSupportTimeoutSeconds)
                    : sup.Timeout;
                XmlElement supEl = doc.CreateElement("support");
                AppendText(doc, supEl, "Army", "1");
                AppendText(doc, supEl, "SpawnPoint", spawnPt);
                AppendText(doc, supEl, "Preset", sup.Preset);
                AppendText(doc, supEl, "Country", sup.Country ?? engine.PlayerFaction.CountryCode);
                AppendText(doc, supEl, "Delay", sup.Delay.ToString("0.##", CultureInfo.InvariantCulture));
                AppendText(doc, supEl, "Timeout", effectiveTimeout.ToString("0.##", CultureInfo.InvariantCulture));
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
                    ru.Crew, ru.BrokenParts, crewSetOverride, vehicleSkinOverride,
                    ru.TacticalNumber, ru.PaintNumbers, state.OverlayModName,
                    slot, playerArea, engine.PlayerFaction, engine.Units, true, ref unitIdSeq);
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

                bool isEnemyVeh = BattleResultSync.IsVehicleUnit(ai.Classification, ai.FullName);
                bool isEnemyEmp = !isEnemyVeh && BattleResultSync.IsEmplacedWeaponUnit(ai.Classification, ai.FullName);
                if ((isEnemyVeh || isEnemyEmp) && enemyHeavyGroups != null && enemyHeavyManifest != null)
                {
                    string dispName = ai.DisplayName;
                    if (string.IsNullOrEmpty(dispName) && engine.Units != null)
                    {
                        UnitCatalogEntry uInfo = engine.Units.Find(ai.FullName);
                        if (uInfo != null && !string.IsNullOrEmpty(uInfo.DisplayName))
                            dispName = uInfo.DisplayName;
                    }
                    if (string.IsNullOrEmpty(dispName)) dispName = ai.FullName;
                    enemyHeavyGroups.Add(grpName);
                    enemyHeavyManifest.Add(new MissionEnemyHeavyManifest
                    {
                        GroupName = grpName,
                        FullName = UnitCatalog.NormalizeFullName(ai.FullName),
                        DisplayName = dispName,
                        Classification = ai.Classification ?? string.Empty,
                        Category = isEnemyVeh ? "Vehicle" : "Emplaced"
                    });
                }

                XmlElement grpEl = doc.CreateElement("group");
                AppendText(doc, grpEl, "Name", grpName);
                AppendText(doc, grpEl, "Sleep", "False");
                AppendText(doc, grpEl, "Cost", "0");
                AppendText(doc, grpEl, "DynamicCost", "False");

                XmlElement unitEl = BuildUnitElement(
                    doc, ai.FullName, string.Empty, ai.CrewLevel, 99,
                    null, null, null, null, null, null, state.OverlayModName,
                    slot, null, engine.EnemyFaction, engine.Units, false, ref unitIdSeq);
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
            string tacticalNumber,
            List<VehiclePaintNumber> paintNumbers,
            string overlayModName,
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

            // Persist vehicle tactical/hull numbers via ACPaintScheme XML format:
            // <Numbers><Number Name="big" I="388" /></Numbers>
            if (info == null || !info.IsDetachment)
            {
                List<VehiclePaintNumber> effectiveNums = BuildEffectivePaintNumbers(
                    fullName, tacticalNumber, paintNumbers, overlayModName);
                if (effectiveNums.Count > 0)
                {
                    XmlElement numsEl = doc.CreateElement("Numbers");
                    foreach (VehiclePaintNumber pn in effectiveNums)
                    {
                        XmlElement nEl = doc.CreateElement("Number");
                        nEl.SetAttribute("Name", pn.Name);
                        nEl.SetAttribute("I", pn.Number.ToString(CultureInfo.InvariantCulture));
                        numsEl.AppendChild(nEl);
                    }
                    u.AppendChild(numsEl);
                }
            }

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

        private List<VehiclePaintNumber> BuildEffectivePaintNumbers(
            string unitFullName,
            string tacticalNumber,
            List<VehiclePaintNumber> paintNumbers,
            string overlayModName)
        {
            List<VehiclePaintNumber> result = new List<VehiclePaintNumber>();
            if (paintNumbers != null)
            {
                foreach (VehiclePaintNumber pn in paintNumbers)
                {
                    if (pn != null && !string.IsNullOrEmpty(pn.Name) && pn.Number >= 0)
                        result.Add(new VehiclePaintNumber { Name = pn.Name, Number = pn.Number });
                }
            }

            int customNum = -1;
            bool hasCustom = !string.IsNullOrWhiteSpace(tacticalNumber) &&
                             int.TryParse(tacticalNumber.Trim(), out customNum) && customNum >= 0;
            if (hasCustom)
            {
                int targetIdx = -1;
                for (int i = 0; i < result.Count; i++)
                {
                    if (string.Equals(result[i].Name, "big", StringComparison.OrdinalIgnoreCase))
                    {
                        targetIdx = i;
                        break;
                    }
                }
                if (targetIdx < 0 && result.Count > 0)
                    targetIdx = 0;

                if (targetIdx >= 0)
                {
                    result[targetIdx].Number = customNum;
                }
                else
                {
                    string slotName = ResolvePrimaryDigitsSlotName(_gameRoot, overlayModName, unitFullName);
                    result.Add(new VehiclePaintNumber { Name = slotName, Number = customNum });
                }
            }
            return result;
        }

        public static string ResolvePrimaryDigitsSlotName(string gameRoot, string overlayModName, string unitFullName)
        {
            if (string.IsNullOrEmpty(gameRoot) || string.IsNullOrEmpty(unitFullName))
                return "big";
            try
            {
                string norm = UnitCatalog.NormalizeFullName(unitFullName);
                string skinsRel = null;
                string unitIniPath = ModAssetResolver.ResolveReadPath(gameRoot, overlayModName, "Data/Units/" + norm + "/unit.ini");
                if (!string.IsNullOrEmpty(unitIniPath) && File.Exists(unitIniPath))
                {
                    string txt = File.ReadAllText(unitIniPath, Encoding.GetEncoding(1251));
                    foreach (string raw in txt.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
                    {
                        string t = raw.Trim();
                        if (t.StartsWith("MeshName", StringComparison.OrdinalIgnoreCase) ||
                            t.StartsWith("Mesh ", StringComparison.OrdinalIgnoreCase) ||
                            t.StartsWith("Mesh\t", StringComparison.OrdinalIgnoreCase))
                        {
                            string[] parts = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                            if (parts.Length >= 2)
                            {
                                string meshPath = parts[1].Replace('\\', '/');
                                int slash = meshPath.LastIndexOf('/');
                                if (slash > 0)
                                    skinsRel = meshPath.Substring(0, slash) + "/skins.ini";
                                break;
                            }
                        }
                    }
                }
                if (string.IsNullOrEmpty(skinsRel))
                    skinsRel = "3dobj/" + norm + "/skins.ini";

                string skinsPath = ModAssetResolver.ResolveReadPath(gameRoot, overlayModName, skinsRel);
                if (!string.IsNullOrEmpty(skinsPath) && File.Exists(skinsPath))
                {
                    string firstSlot = null;
                    string sTxt = File.ReadAllText(skinsPath, Encoding.GetEncoding(1251));
                    foreach (string raw in sTxt.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
                    {
                        string t = raw.Trim();
                        if (!t.StartsWith("Digits_", StringComparison.OrdinalIgnoreCase)) continue;
                        string[] parts = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length < 2) continue;
                        string slot = parts[0].Substring("Digits_".Length).Trim();
                        if (string.Equals(slot, "big", StringComparison.OrdinalIgnoreCase))
                            return "big";
                        if (firstSlot == null && slot.Length > 0)
                            firstSlot = slot.ToLowerInvariant();
                    }
                    if (!string.IsNullOrEmpty(firstSlot))
                        return firstSlot;
                }
            }
            catch
            {
            }
            return "big";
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
                Path.Combine(Path.Combine(modRoot, "Data"), "Guns"),
                Path.Combine(Path.Combine(modRoot, "Data"), "Ammo"),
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

            // 1. Copy static bundled subtrees (custom Detachments, Human classes, Artillery, Guns/Ammo, Items, 3dobj, winter icon fix)
            string[] staticSubtrees = new[]
            {
                Path.Combine("Data", Path.Combine("Units", "Detachment")),
                Path.Combine("Data", Path.Combine("Units", "Human")),
                Path.Combine("Data", Path.Combine("Units", "Tanks")),
                Path.Combine("Data", Path.Combine("Units", "Artillery")),
                Path.Combine("Data", Path.Combine("Units", "Flak")),
                Path.Combine("Data", Path.Combine("Units", "SPG")),
                Path.Combine("Data", "Guns"),
                Path.Combine("Data", "Ammo"),
                Path.Combine("Data", "Items"),
                Path.Combine("Data", "GUI"),
                "3dobj",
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
                new[] { "Human_Rus_Kursk1943_Sniper.ini",   "Data/Units/Human/Rus/Kursk1943_Sniper/parts.ini" },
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

            // 2b. Non-destructively append pure-ASCII SettingsPatches (e.g. awards_rus.ini -> Data/Settings/awards.ini)
            //     preserving CP1251 Russian comments and existing IDs 0..35 byte-for-byte.
            string settingsPatchDir = Path.Combine(bundledRoot, "SettingsPatches");
            if (Directory.Exists(settingsPatchDir))
            {
                Encoding cp1251 = Encoding.GetEncoding(1251);
                string awardsPatch = Path.Combine(settingsPatchDir, "awards_rus.ini");
                if (File.Exists(awardsPatch))
                {
                    string relAwards = "Data/Settings/awards.ini";
                    string upstreamAwards = ModAssetResolver.ResolveReadPath(_gameRoot, overlayModName, relAwards, false);
                    if (!string.IsNullOrEmpty(upstreamAwards) && File.Exists(upstreamAwards))
                    {
                        byte[] origBytes = File.ReadAllBytes(upstreamAwards);
                        string origText = cp1251.GetString(origBytes);
                        string patchText = File.ReadAllText(awardsPatch, Encoding.ASCII);
                        string toAppend = ExtractMissingIniSections(origText, patchText);
                        if (toAppend.Length > 0)
                        {
                            byte[] appendBytes = Encoding.ASCII.GetBytes("\r\n\r\n" + toAppend);
                            byte[] merged = new byte[origBytes.Length + appendBytes.Length];
                            Buffer.BlockCopy(origBytes, 0, merged, 0, origBytes.Length);
                            Buffer.BlockCopy(appendBytes, 0, merged, origBytes.Length, appendBytes.Length);
                            string dstFile = Path.Combine(modRoot, relAwards.Replace('/', Path.DirectorySeparatorChar));
                            string dstDir = Path.GetDirectoryName(dstFile);
                            if (!string.IsNullOrEmpty(dstDir)) Directory.CreateDirectory(dstDir);
                            TextFile.WriteBytesAtomic(dstFile, merged);
                        }
                    }
                }

                // 2c. Non-destructively append pure-ASCII multi-ethnic RUS name patches into
                //     Data/Units/Human/PersonNames.ini and PersonLastNames.ini, keeping all vanilla entries intact.
                KeyValuePair<string, string>[] namePatches = new[]
                {
                    new KeyValuePair<string, string>("person_names_rus_1941.ini", "Data/Units/Human/PersonNames.ini"),
                    new KeyValuePair<string, string>("person_last_names_rus_1941.ini", "Data/Units/Human/PersonLastNames.ini")
                };
                foreach (KeyValuePair<string, string> np in namePatches)
                {
                    string patchFile = Path.Combine(settingsPatchDir, np.Key);
                    if (!File.Exists(patchFile)) continue;
                    string upstreamFile = ModAssetResolver.ResolveReadPath(_gameRoot, overlayModName, np.Value, false);
                    if (string.IsNullOrEmpty(upstreamFile) || !File.Exists(upstreamFile)) continue;
                    byte[] origBytes = File.ReadAllBytes(upstreamFile);
                    string origText = Encoding.ASCII.GetString(origBytes);
                    string nl = origText.Contains("\r\n") ? "\r\n" : "\n";
                    string patchText = File.ReadAllText(patchFile, Encoding.ASCII);
                    string mergedText = MergeIniSectionEntries(origText, patchText, nl);
                    if (!string.Equals(mergedText, origText, StringComparison.Ordinal))
                    {
                        string dstFile = Path.Combine(modRoot, np.Value.Replace('/', Path.DirectorySeparatorChar));
                        string dstDir = Path.GetDirectoryName(dstFile);
                        if (!string.IsNullOrEmpty(dstDir)) Directory.CreateDirectory(dstDir);
                        TextFile.WriteBytesAtomic(dstFile, Encoding.ASCII.GetBytes(mergedText));
                    }
                }

                // 2d. Non-destructively merge pure-ASCII direct-fire canister patches onto
                //     Data/Settings/damage.ini, ammogroup.ini, and ammorating.ini (CP1251-safe).
                KeyValuePair<string, string>[] canisterSettingsPatches = new[]
                {
                    new KeyValuePair<string, string>("damage_canister.ini", "Data/Settings/damage.ini"),
                    new KeyValuePair<string, string>("ammogroup_canister.ini", "Data/Settings/ammogroup.ini")
                };
                foreach (KeyValuePair<string, string> csp in canisterSettingsPatches)
                {
                    string patchFile = Path.Combine(settingsPatchDir, csp.Key);
                    if (!File.Exists(patchFile)) continue;
                    string upstreamFile = ModAssetResolver.ResolveReadPath(_gameRoot, overlayModName, csp.Value, false);
                    if (string.IsNullOrEmpty(upstreamFile) || !File.Exists(upstreamFile)) continue;
                    byte[] origBytes = File.ReadAllBytes(upstreamFile);
                    string origText = cp1251.GetString(origBytes);
                    string nl = origText.Contains("\r\n") ? "\r\n" : "\n";
                    string patchText = File.ReadAllText(patchFile, Encoding.ASCII);
                    string mergedText = MergeIniSectionEntries(origText, patchText, nl);
                    if (!string.Equals(mergedText, origText, StringComparison.Ordinal))
                    {
                        string dstFile = Path.Combine(modRoot, csp.Value.Replace('/', Path.DirectorySeparatorChar));
                        string dstDir = Path.GetDirectoryName(dstFile);
                        if (!string.IsNullOrEmpty(dstDir)) Directory.CreateDirectory(dstDir);
                        TextFile.WriteBytesAtomic(dstFile, cp1251.GetBytes(mergedText));
                    }
                }

                string relAmmoRating = "Data/Settings/ammorating.ini";
                string upstreamAmmoRating = ModAssetResolver.ResolveReadPath(_gameRoot, overlayModName, relAmmoRating, false);
                if (!string.IsNullOrEmpty(upstreamAmmoRating) && File.Exists(upstreamAmmoRating))
                {
                    byte[] origBytes = File.ReadAllBytes(upstreamAmmoRating);
                    string origText = cp1251.GetString(origBytes);
                    string nl = origText.Contains("\r\n") ? "\r\n" : "\n";
                    string mergedText = PatchAmmoRatingForCanister(origText, nl);
                    if (!string.Equals(mergedText, origText, StringComparison.Ordinal))
                    {
                        string dstFile = Path.Combine(modRoot, relAmmoRating.Replace('/', Path.DirectorySeparatorChar));
                        string dstDir = Path.GetDirectoryName(dstFile);
                        if (!string.IsNullOrEmpty(dstDir)) Directory.CreateDirectory(dstDir);
                        TextFile.WriteBytesAtomic(dstFile, cp1251.GetBytes(mergedText));
                    }
                }
            }

            // 2e. Non-destructively patch 5 upstream towed artillery guns & 8 upstream towed artillery units with direct-fire canister ammo
            //     (towed artillery only; excludes muzzle-braked 76mm ZiS-3 / SU-76M, all tanks/armored cars, and native German guns).
            DeployCanisterGunPatches(modRoot, overlayModName);
            DeployCanisterUnitPatches(modRoot, overlayModName);

            // 3. Non-destructively merge Local\{zh,en}\{units,guns,items,awards,names}.utf8 onto upstream localization files
            //    so vanilla/upstream names are never blanked out by whole-file override.
            //    For awards.utf8, bundled entries may override existing keys in-place (fixing vanilla RUS_4 mistranslation).
            foreach (string lang in new[] { "zh", "en" })
            {
                foreach (string fileName in new[] { "units.utf8", "guns.utf8", "items.utf8", "awards.utf8", "names.utf8" })
                {
                    string bundledLoc = Path.Combine(bundledRoot, Path.Combine("Local", Path.Combine(lang, fileName)));
                    if (!File.Exists(bundledLoc)) continue;
                    string relLoc = "Local/" + lang + "/" + fileName;
                    string upstreamLoc = ModAssetResolver.ResolveReadPath(_gameRoot, overlayModName, relLoc, false);
                    if (string.IsNullOrEmpty(upstreamLoc) || !File.Exists(upstreamLoc)) continue;

                    bool allowOverride = string.Equals(fileName, "awards.utf8", StringComparison.OrdinalIgnoreCase);

                    byte[] origBytes = File.ReadAllBytes(upstreamLoc);
                    bool hasBom = origBytes.Length >= 3 && origBytes[0] == 0xEF && origBytes[1] == 0xBB && origBytes[2] == 0xBF;
                    string origText = Encoding.UTF8.GetString(origBytes, hasBom ? 3 : 0, origBytes.Length - (hasBom ? 3 : 0));
                    string nl = origText.Contains("\r\n") ? "\r\n" : "\n";

                    Dictionary<string, string> bundledOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    List<string> bundledOrder = new List<string>();
                    foreach (string raw in File.ReadAllLines(bundledLoc, Encoding.UTF8))
                    {
                        string s = raw.Trim();
                        if (s.Length == 0) continue;
                        int tab = s.IndexOf('\t');
                        if (tab <= 0) continue;
                        string key = s.Substring(0, tab).Trim();
                        if (!bundledOverrides.ContainsKey(key))
                            bundledOrder.Add(key);
                        bundledOverrides[key] = raw.TrimEnd('\r', '\n');
                    }

                    string[] origLines = origText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                    HashSet<string> existingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    bool changed = false;

                    for (int li = 0; li < origLines.Length; li++)
                    {
                        string s = origLines[li].Trim();
                        int tab = s.IndexOf('\t');
                        if (tab <= 0) continue;
                        string key = s.Substring(0, tab).Trim();
                        existingKeys.Add(key);
                        string repl;
                        if (allowOverride && bundledOverrides.TryGetValue(key, out repl) && !string.Equals(origLines[li], repl, StringComparison.Ordinal))
                        {
                            origLines[li] = repl;
                            changed = true;
                        }
                    }

                    List<string> missingLines = new List<string>();
                    foreach (string key in bundledOrder)
                    {
                        if (!existingKeys.Contains(key))
                        {
                            missingLines.Add(bundledOverrides[key]);
                            existingKeys.Add(key);
                            changed = true;
                        }
                    }

                    if (changed)
                    {
                        StringBuilder sb = new StringBuilder();
                        for (int li = 0; li < origLines.Length; li++)
                        {
                            if (li > 0) sb.Append(nl);
                            sb.Append(origLines[li]);
                        }
                        if (missingLines.Count > 0)
                        {
                            if (sb.Length > 0 && sb[sb.Length - 1] != '\n') sb.Append(nl);
                            foreach (string ml in missingLines)
                            {
                                sb.Append(ml);
                                sb.Append(nl);
                            }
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

            // 3b. Non-destructively merge INI-section-style Local\{zh,en}\award_desc.utf8 onto upstream
            //     so in-game medal hover tooltips stay populated (fixing RUS_4 title and appending RUS_7..11)
            //     while preserving UTF-8 BOM and all other nations' descriptions intact.
            foreach (string lang in new[] { "zh", "en" })
            {
                string bundledDesc = Path.Combine(bundledRoot, Path.Combine("Local", Path.Combine(lang, "award_desc.utf8")));
                if (!File.Exists(bundledDesc)) continue;
                string relDesc = "Local/" + lang + "/award_desc.utf8";
                string upstreamDesc = ModAssetResolver.ResolveReadPath(_gameRoot, overlayModName, relDesc, false);
                if (string.IsNullOrEmpty(upstreamDesc) || !File.Exists(upstreamDesc)) continue;

                byte[] origBytes = File.ReadAllBytes(upstreamDesc);
                bool hasBom = origBytes.Length >= 3 && origBytes[0] == 0xEF && origBytes[1] == 0xBB && origBytes[2] == 0xBF;
                string origText = Encoding.UTF8.GetString(origBytes, hasBom ? 3 : 0, origBytes.Length - (hasBom ? 3 : 0));
                string nl = origText.Contains("\r\n") ? "\r\n" : "\n";

                byte[] patchBytes = File.ReadAllBytes(bundledDesc);
                bool patchBom = patchBytes.Length >= 3 && patchBytes[0] == 0xEF && patchBytes[1] == 0xBB && patchBytes[2] == 0xBF;
                string patchText = Encoding.UTF8.GetString(patchBytes, patchBom ? 3 : 0, patchBytes.Length - (patchBom ? 3 : 0));

                string mergedText = MergeIniSectionsWithOverride(origText, patchText, nl);
                if (!string.Equals(mergedText, origText, StringComparison.Ordinal))
                {
                    byte[] bodyBytes = new UTF8Encoding(false).GetBytes(mergedText);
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
                    string dstDesc = Path.Combine(modRoot, relDesc.Replace('/', Path.DirectorySeparatorChar));
                    string dstDescDir = Path.GetDirectoryName(dstDesc);
                    if (!string.IsNullOrEmpty(dstDescDir)) Directory.CreateDirectory(dstDescDir);
                    TextFile.WriteBytesAtomic(dstDesc, outBytes);
                }
            }
        }

        private sealed class CanisterGunPatchDef
        {
            public string RelPath;
            public string MagPath;
            public int Speed;
            public int AimMaxDist;
            public int HistMaxDist;
        }

        private sealed class CanisterUnitPatchDef
        {
            public string RelPath;
            public string MagPath;
            public string GroupAmmoToken;
            public int AddCount;
        }

        private void DeployCanisterGunPatches(string modRoot, string overlayModName)
        {
            // Towed non-muzzle-brake artillery only (76_2mm_M1902_30 is already updated directly in ModAssets).
            CanisterGunPatchDef[] guns = new[]
            {
                new CanisterGunPatchDef { RelPath = "Data/Guns/Rus/45mm_AT_obr_37.ini",      MagPath = "Rus\\45mm_USh_243_Canister",  Speed = 320, AimMaxDist = 150, HistMaxDist = 200 },
                new CanisterGunPatchDef { RelPath = "Data/Guns/Rus/45mm_AT_obr_42.ini",      MagPath = "Rus\\45mm_USh_243_Canister",  Speed = 320, AimMaxDist = 150, HistMaxDist = 200 },
                new CanisterGunPatchDef { RelPath = "Data/Guns/Rus/57mm_ZIS_2.ini",          MagPath = "Rus\\57mm_USh_271_Canister",  Speed = 340, AimMaxDist = 200, HistMaxDist = 250 },
                new CanisterGunPatchDef { RelPath = "Data/Guns/Rus/76_2mm_Polk_obr_27.ini",  MagPath = "Rus\\76_2mm_USh_353_Canister", Speed = 330, AimMaxDist = 220, HistMaxDist = 260 },
                new CanisterGunPatchDef { RelPath = "Data/Guns/Rus/76_2mm_Polk_obr_43.ini",  MagPath = "Rus\\76_2mm_USh_353_Canister", Speed = 330, AimMaxDist = 220, HistMaxDist = 260 }
            };

            Encoding cp1251 = Encoding.GetEncoding(1251);
            foreach (CanisterGunPatchDef g in guns)
            {
                string upstream = ModAssetResolver.ResolveReadPath(_gameRoot, overlayModName, g.RelPath, false);
                if (string.IsNullOrEmpty(upstream) || !File.Exists(upstream)) continue;

                byte[] origBytes = File.ReadAllBytes(upstream);
                string origText = cp1251.GetString(origBytes);
                string nl = origText.Contains("\r\n") ? "\r\n" : "\n";
                string patched = PatchGunIniForCanister(origText, g, nl);
                if (!string.Equals(patched, origText, StringComparison.Ordinal))
                {
                    string dstFile = Path.Combine(modRoot, g.RelPath.Replace('/', Path.DirectorySeparatorChar));
                    string dstDir = Path.GetDirectoryName(dstFile);
                    if (!string.IsNullOrEmpty(dstDir)) Directory.CreateDirectory(dstDir);
                    TextFile.WriteBytesAtomic(dstFile, cp1251.GetBytes(patched));
                }
            }
        }

        private static string PatchGunIniForCanister(string origText, CanisterGunPatchDef g, string nl)
        {
            bool trailingNl = origText.EndsWith("\r\n") || origText.EndsWith("\n");
            string[] rawLines = origText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            int effectiveLen = rawLines.Length;
            if (trailingNl && effectiveLen > 0 && rawLines[effectiveLen - 1].Length == 0)
                effectiveLen--;

            List<string> lines = new List<string>(effectiveLen + 16);
            bool hasSection = false;
            bool inProperties = false;
            bool changed = false;

            for (int i = 0; i < effectiveLen; i++)
            {
                string line = rawLines[i];
                string t = line.Trim();
                if (t.StartsWith("[") && t.EndsWith("]"))
                {
                    string secName = t.Substring(1, t.Length - 2).Trim();
                    inProperties = string.Equals(secName, "Properties", StringComparison.OrdinalIgnoreCase);
                    if (string.Equals(secName, g.MagPath, StringComparison.OrdinalIgnoreCase))
                        hasSection = true;
                }
                else if (inProperties && !t.StartsWith("//") && !t.StartsWith(";") && !t.StartsWith("#"))
                {
                    string code = line;
                    string comment = string.Empty;
                    int ci = FindIniCommentStart(line);
                    if (ci >= 0)
                    {
                        code = line.Substring(0, ci);
                        comment = line.Substring(ci);
                    }
                    Match m = Regex.Match(code, @"^(\s*(?:Magazines|ammoUsed)\s+)(.+?)\s*$", RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        string val = m.Groups[2].Value;
                        string[] tokens = Regex.Split(val, @"\s+");
                        bool exists = false;
                        for (int ti = 0; ti < tokens.Length; ti++)
                        {
                            if (string.Equals(tokens[ti], g.MagPath, StringComparison.OrdinalIgnoreCase))
                            {
                                exists = true;
                                break;
                            }
                        }
                        if (!exists)
                        {
                            line = m.Groups[1].Value + val + " " + g.MagPath + comment;
                            changed = true;
                        }
                    }
                }
                lines.Add(line);
            }

            if (!hasSection)
            {
                if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0)
                    lines.Add(string.Empty);
                lines.Add("[" + g.MagPath + "]");
                lines.Add("Ammo        \t" + g.MagPath);
                lines.Add("Speed       \t" + g.Speed.ToString(CultureInfo.InvariantCulture));
                // Single-float Detonator strictly required: two floats trigger +0.5s in ACAmmoDescriptor.getDetonationTime()!
                lines.Add("Detonator   \t0.005");
                lines.Add("aimMinDist  \t2");
                lines.Add("aimMaxDist  \t" + g.AimMaxDist.ToString(CultureInfo.InvariantCulture));
                lines.Add("HistMaxDist \t" + g.HistMaxDist.ToString(CultureInfo.InvariantCulture));
                lines.Add("Dispersion  \t1000 6.0");
                lines.Add("LinesH      \t0\t50\t100\t150\t200\t300\t10000");
                lines.Add("Penetration \t4\t2\t1\t0\t0\t0\t0");
                changed = true;
            }

            if (!changed) return origText;
            return string.Join(nl, lines.ToArray()) + (trailingNl ? nl : string.Empty);
        }

        private void DeployCanisterUnitPatches(string modRoot, string overlayModName)
        {
            const string m45 = "Rus\\45mm_USh_243_Canister";
            const string m57 = "Rus\\57mm_USh_271_Canister";
            const string m76r = "Rus\\76_2mm_USh_353_Canister";

            // All 8 upstream towed artillery units (Artillery/Rus/76mm_M1902 is already updated directly in ModAssets).
            // Strictly excludes tanks and armored cars.
            CanisterUnitPatchDef[] units = new[]
            {
                new CanisterUnitPatchDef { RelPath = "Data/Units/Artillery/rus/45mm_AT_gun_mod_1938/parts.ini",        MagPath = m45,  GroupAmmoToken = "45mm_",   AddCount = 8 },
                new CanisterUnitPatchDef { RelPath = "Data/Units/Artillery/rus/45mm_at_gun_mod_1942/parts.ini",        MagPath = m45,  GroupAmmoToken = "45mm_",   AddCount = 8 },
                new CanisterUnitPatchDef { RelPath = "Data/Units/Artillery/rus/45mm_M_37_Kursk1943/parts.ini",         MagPath = m45,  GroupAmmoToken = "45mm_",   AddCount = 8 },
                new CanisterUnitPatchDef { RelPath = "Data/Units/Artillery/rus/45mm_M_42_Kursk1943/parts.ini",         MagPath = m45,  GroupAmmoToken = "45mm_",   AddCount = 8 },
                new CanisterUnitPatchDef { RelPath = "Data/Units/Artillery/rus/57mm_ZIS_2/parts.ini",                  MagPath = m57,  GroupAmmoToken = "57mm_",   AddCount = 8 },
                new CanisterUnitPatchDef { RelPath = "Data/Units/Artillery/rus/76mm_obr_1927_Kursk1943/parts.ini",     MagPath = m76r, GroupAmmoToken = "76_2mm_", AddCount = 10 },
                new CanisterUnitPatchDef { RelPath = "Data/Units/Artillery/rus/76_mm_obr_1943/parts.ini",              MagPath = m76r, GroupAmmoToken = "76_2mm_", AddCount = 10 },
                new CanisterUnitPatchDef { RelPath = "Data/Units/Artillery/rus/76_2mm_regimental_gun_1943/parts.ini",  MagPath = m76r, GroupAmmoToken = "76_2mm_", AddCount = 10 }
            };

            Encoding cp1251 = Encoding.GetEncoding(1251);
            foreach (CanisterUnitPatchDef u in units)
            {
                string upstream = ModAssetResolver.ResolveReadPath(_gameRoot, overlayModName, u.RelPath, false);
                if (string.IsNullOrEmpty(upstream) || !File.Exists(upstream)) continue;

                byte[] origBytes = File.ReadAllBytes(upstream);
                string origText = cp1251.GetString(origBytes);
                string nl = origText.Contains("\r\n") ? "\r\n" : "\n";
                string patched = PatchUnitPartsForCanister(origText, u, nl);
                if (!string.Equals(patched, origText, StringComparison.Ordinal))
                {
                    string dstFile = Path.Combine(modRoot, u.RelPath.Replace('/', Path.DirectorySeparatorChar));
                    string dstDir = Path.GetDirectoryName(dstFile);
                    if (!string.IsNullOrEmpty(dstDir)) Directory.CreateDirectory(dstDir);
                    TextFile.WriteBytesAtomic(dstFile, cp1251.GetBytes(patched));
                }
            }
        }

        private static string PatchUnitPartsForCanister(string origText, CanisterUnitPatchDef u, string nl)
        {
            bool trailingNl = origText.EndsWith("\r\n") || origText.EndsWith("\n");
            string[] rawLines = origText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            int effectiveLen = rawLines.Length;
            if (trailingNl && effectiveLen > 0 && rawLines[effectiveLen - 1].Length == 0)
                effectiveLen--;

            List<string> lines = new List<string>(rawLines.Length + 16);
            for (int i = 0; i < effectiveLen; i++) lines.Add(rawLines[i]);

            bool changed = false;
            int idx = 0;
            while (idx < lines.Count)
            {
                string t = lines[idx].Trim();
                if (!t.StartsWith("[BackPackSet_", StringComparison.OrdinalIgnoreCase) || !t.EndsWith("]"))
                {
                    idx++;
                    continue;
                }
                int secStart = idx + 1;
                int secEnd = secStart;
                while (secEnd < lines.Count)
                {
                    string nt = lines[secEnd].Trim();
                    if (nt.StartsWith("[") && nt.EndsWith("]")) break;
                    secEnd++;
                }

                // Scan groups inside this [BackPackSet_*]
                Dictionary<int, int> groupMaxItemsLine = new Dictionary<int, int>();
                Dictionary<int, int> groupLastItemLine = new Dictionary<int, int>();
                Dictionary<int, int> groupMaxItemNum = new Dictionary<int, int>();
                HashSet<int> groupMatchedToken = new HashSet<int>();
                HashSet<int> groupAlreadyHasCanister = new HashSet<int>();

                for (int li = secStart; li < secEnd; li++)
                {
                    string line = lines[li];
                    string lt = line.Trim();
                    if (lt.Length == 0 || lt.StartsWith("//") || lt.StartsWith(";") || lt.StartsWith("#")) continue;

                    Match mMax = Regex.Match(line, @"^\s*Group(\d+)_MaxItems(\s+)(\d+)", RegexOptions.IgnoreCase);
                    if (mMax.Success)
                    {
                        int gnum = int.Parse(mMax.Groups[1].Value, CultureInfo.InvariantCulture);
                        groupMaxItemsLine[gnum] = li;
                        continue;
                    }
                    Match mItem = Regex.Match(line, @"^\s*Group(\d+)_Item(\d+)\s+(.+)$", RegexOptions.IgnoreCase);
                    if (mItem.Success)
                    {
                        int gnum = int.Parse(mItem.Groups[1].Value, CultureInfo.InvariantCulture);
                        int inum = int.Parse(mItem.Groups[2].Value, CultureInfo.InvariantCulture);
                        string val = mItem.Groups[3].Value;
                        groupLastItemLine[gnum] = li;
                        int prevMax;
                        if (!groupMaxItemNum.TryGetValue(gnum, out prevMax) || inum > prevMax)
                            groupMaxItemNum[gnum] = inum;
                        if (val.IndexOf(u.MagPath, StringComparison.OrdinalIgnoreCase) >= 0)
                            groupAlreadyHasCanister.Add(gnum);
                        if (val.IndexOf(u.GroupAmmoToken, StringComparison.OrdinalIgnoreCase) >= 0)
                            groupMatchedToken.Add(gnum);
                    }
                }

                // Collect insertions descending by line index so offsets stay valid
                List<KeyValuePair<int, string>> insertions = new List<KeyValuePair<int, string>>();
                foreach (int gnum in groupMatchedToken)
                {
                    if (groupAlreadyHasCanister.Contains(gnum)) continue;
                    int maxLine;
                    int lastLine;
                    if (!groupMaxItemsLine.TryGetValue(gnum, out maxLine) || !groupLastItemLine.TryGetValue(gnum, out lastLine))
                        continue;

                    Match mMax = Regex.Match(lines[maxLine], @"^(\s*Group\d+_MaxItems\s+)(\d+)(.*)$", RegexOptions.IgnoreCase);
                    if (!mMax.Success) continue;
                    int oldCap = int.Parse(mMax.Groups[2].Value, CultureInfo.InvariantCulture);
                    lines[maxLine] = mMax.Groups[1].Value + (oldCap + u.AddCount).ToString(CultureInfo.InvariantCulture) + mMax.Groups[3].Value;

                    int nextNum = groupMaxItemNum[gnum] + 1;
                    string insertText = string.Format(CultureInfo.InvariantCulture, "Group{0}_Item{1:00}\tMagazines\\{2} {3}",
                        gnum, nextNum, u.MagPath, u.AddCount);
                    insertions.Add(new KeyValuePair<int, string>(lastLine + 1, insertText));
                    changed = true;
                }

                insertions.Sort(delegate(KeyValuePair<int, string> a, KeyValuePair<int, string> b) { return b.Key.CompareTo(a.Key); });
                foreach (KeyValuePair<int, string> ins in insertions)
                {
                    lines.Insert(ins.Key, ins.Value);
                    secEnd++;
                }

                idx = secEnd;
            }

            if (!changed) return origText;
            return string.Join(nl, lines.ToArray()) + (trailingNl ? nl : string.Empty);
        }

        private static string PatchAmmoRatingForCanister(string origText, string nl)
        {
            if (origText.IndexOf("[GROUP_INC]", StringComparison.OrdinalIgnoreCase) >= 0)
                return origText;

            bool trailingNl = origText.EndsWith("\r\n") || origText.EndsWith("\n");
            string[] rawLines = origText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            int effectiveLen = rawLines.Length;
            if (trailingNl && effectiveLen > 0 && rawLines[effectiveLen - 1].Length == 0)
                effectiveLen--;

            List<string> lines = new List<string>(effectiveLen + 16);
            string curSec = null;
            bool flinchHasInc = false;
            int flinchInsertIdx = -1;
            int gunHeaderIdx = -1;
            int prevGroupCount = 0;

            for (int i = 0; i < effectiveLen; i++)
            {
                string line = rawLines[i];
                string t = line.Trim();
                if (t.StartsWith("[") && t.EndsWith("]"))
                {
                    curSec = t.Substring(1, t.Length - 2).Trim();
                    if (string.Equals(curSec, "Gun", StringComparison.OrdinalIgnoreCase) && gunHeaderIdx < 0)
                        gunHeaderIdx = lines.Count;
                }
                else if (string.Equals(curSec, "FLINCH_SETTINGS", StringComparison.OrdinalIgnoreCase) &&
                         t.Length > 0 && !t.StartsWith("//") && !t.StartsWith(";") && !t.StartsWith("#"))
                {
                    string[] toks = Regex.Split(t, @"\s+");
                    if (toks.Length > 0 && string.Equals(toks[0], "INC", StringComparison.OrdinalIgnoreCase))
                        flinchHasInc = true;
                    flinchInsertIdx = lines.Count + 1;
                }
                else if (string.Equals(curSec, "Gun", StringComparison.OrdinalIgnoreCase) &&
                         t.Length > 0 && !t.StartsWith("//") && !t.StartsWith(";") && !t.StartsWith("#"))
                {
                    string code = line;
                    string comment = string.Empty;
                    int ci = FindIniCommentStart(line);
                    if (ci >= 0) { code = line.Substring(0, ci); comment = line.Substring(ci); }
                    string ct = code.Trim();
                    string[] toks = Regex.Split(ct, @"\s+");
                    if (toks.Length >= 2)
                    {
                        string key = toks[0];
                        if (string.Equals(key, "AMMO", StringComparison.OrdinalIgnoreCase))
                        {
                            prevGroupCount = toks.Length - 1;
                            if (ct.IndexOf("GROUP_INC", StringComparison.OrdinalIgnoreCase) < 0)
                                line = code.TrimEnd() + "\tGROUP_INC" + comment;
                        }
                        else if (!string.Equals(key, "KDistance", StringComparison.OrdinalIgnoreCase) &&
                                 !string.Equals(key, "GroupingDist", StringComparison.OrdinalIgnoreCase) &&
                                 !string.Equals(key, "SizeTargetForGrouping", StringComparison.OrdinalIgnoreCase))
                        {
                            if (prevGroupCount > 0 && toks.Length - 1 == prevGroupCount * 2)
                            {
                                string pair = "-1\t0";
                                if (string.Equals(key, "Human", StringComparison.OrdinalIgnoreCase)) pair = "95\t0";
                                else if (string.Equals(key, "Artillery", StringComparison.OrdinalIgnoreCase) ||
                                         string.Equals(key, "ArtilleryHeavy", StringComparison.OrdinalIgnoreCase) ||
                                         string.Equals(key, "HMGun", StringComparison.OrdinalIgnoreCase) ||
                                         string.Equals(key, "Mortar", StringComparison.OrdinalIgnoreCase)) pair = "85\t0";
                                else if (string.Equals(key, "Flak_Art", StringComparison.OrdinalIgnoreCase)) pair = "80\t0";
                                else if (string.Equals(key, "Car", StringComparison.OrdinalIgnoreCase)) pair = "70\t0";
                                else if (string.Equals(key, "SPGOpen", StringComparison.OrdinalIgnoreCase)) pair = "65\t0";
                                line = code.TrimEnd() + "\t" + pair + comment;
                            }
                        }
                    }
                }
                lines.Add(line);
            }

            if (gunHeaderIdx >= 0)
            {
                string[] groupInc = new[]
                {
                    "[GROUP_INC]",
                    "AMMO            INC",
                    "QUOTA           100",
                    string.Empty
                };
                lines.InsertRange(gunHeaderIdx, groupInc);
            }
            if (!flinchHasInc && flinchInsertIdx >= 0)
            {
                lines.Insert(flinchInsertIdx, "INC\t\t\t10 15");
            }

            return string.Join(nl, lines.ToArray()) + (trailingNl ? nl : string.Empty);
        }

        private static int FindIniCommentStart(string line)
        {
            if (string.IsNullOrEmpty(line)) return -1;
            int idx = -1;
            int sl = line.IndexOf("//", StringComparison.Ordinal);
            if (sl >= 0) idx = sl;
            int sc = line.IndexOf(';');
            if (sc >= 0 && (idx < 0 || sc < idx)) idx = sc;
            int sh = line.IndexOf('#');
            if (sh >= 0 && (idx < 0 || sh < idx)) idx = sh;
            return idx;
        }

        private static string MergeIniSectionEntries(string upstreamText, string patchText, string nl)
        {
            Dictionary<string, List<string>> patchSections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string curSec = null;
            foreach (string raw in patchText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
            {
                string t = raw.Trim();
                if (t.Length == 0 || t.StartsWith("//") || t.StartsWith(";") || t.StartsWith("#")) continue;
                if (t.StartsWith("[") && t.EndsWith("]"))
                {
                    curSec = t.Substring(1, t.Length - 2).Trim();
                    if (!patchSections.ContainsKey(curSec))
                        patchSections[curSec] = new List<string>();
                }
                else if (curSec != null)
                {
                    patchSections[curSec].Add(t);
                }
            }
            if (patchSections.Count == 0) return upstreamText;

            bool trailingNewline = upstreamText.EndsWith("\r\n") || upstreamText.EndsWith("\n");
            string[] lines = upstreamText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            int effectiveLen = lines.Length;
            if (trailingNewline && effectiveLen > 0 && lines[effectiveLen - 1].Length == 0)
                effectiveLen--;

            List<string> outLines = new List<string>(effectiveLen + 1024);
            string activeSec = null;
            HashSet<string> activeExisting = null;
            int activeInsertPos = -1;
            HashSet<string> handledSecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool changed = false;

            Action flushSection = delegate
            {
                if (activeSec == null) return;
                List<string> toCheck;
                if (patchSections.TryGetValue(activeSec, out toCheck))
                {
                    handledSecs.Add(activeSec);
                    List<string> missing = new List<string>();
                    foreach (string entry in toCheck)
                    {
                        if (!activeExisting.Contains(entry))
                        {
                            missing.Add(entry);
                            activeExisting.Add(entry);
                        }
                    }
                    if (missing.Count > 0)
                    {
                        int ins = activeInsertPos >= 0 ? activeInsertPos : outLines.Count;
                        outLines.InsertRange(ins, missing);
                        changed = true;
                    }
                }
                activeSec = null;
                activeExisting = null;
                activeInsertPos = -1;
            };

            for (int i = 0; i < effectiveLen; i++)
            {
                string raw = lines[i];
                string t = raw.Trim();
                if (t.StartsWith("[") && t.EndsWith("]"))
                {
                    flushSection();
                    activeSec = t.Substring(1, t.Length - 2).Trim();
                    activeExisting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    outLines.Add(raw);
                    activeInsertPos = outLines.Count;
                }
                else
                {
                    outLines.Add(raw);
                    if (activeSec != null && t.Length > 0 && !t.StartsWith("//") && !t.StartsWith(";") && !t.StartsWith("#"))
                    {
                        activeExisting.Add(t);
                        activeInsertPos = outLines.Count;
                    }
                }
            }
            flushSection();

            foreach (KeyValuePair<string, List<string>> kv in patchSections)
            {
                if (handledSecs.Contains(kv.Key) || kv.Value.Count == 0) continue;
                if (outLines.Count > 0 && outLines[outLines.Count - 1].Trim().Length > 0)
                    outLines.Add(string.Empty);
                outLines.Add("[" + kv.Key + "]");
                outLines.AddRange(kv.Value);
                changed = true;
            }

            if (!changed) return upstreamText;
            return string.Join(nl, outLines.ToArray()) + (trailingNewline ? nl : string.Empty);
        }

        private static string MergeIniSectionsWithOverride(string upstreamText, string patchText, string nl)
        {
            List<KeyValuePair<string, string>> upstreamBlocks = ParseIniSectionBlocks(upstreamText, nl);
            List<KeyValuePair<string, string>> patchBlocks = ParseIniSectionBlocks(patchText, nl);
            if (patchBlocks.Count == 0) return upstreamText;

            Dictionary<string, string> patchMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<string> patchOrder = new List<string>();
            foreach (KeyValuePair<string, string> kv in patchBlocks)
            {
                if (!patchMap.ContainsKey(kv.Key)) patchOrder.Add(kv.Key);
                patchMap[kv.Key] = kv.Value;
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> outBlocks = new List<string>();
            bool changed = false;

            foreach (KeyValuePair<string, string> kv in upstreamBlocks)
            {
                if (string.IsNullOrEmpty(kv.Key))
                {
                    if (!string.IsNullOrEmpty(kv.Value)) outBlocks.Add(kv.Value);
                    continue;
                }
                seen.Add(kv.Key);
                string repl;
                if (patchMap.TryGetValue(kv.Key, out repl))
                {
                    if (!string.Equals(kv.Value, repl, StringComparison.Ordinal))
                        changed = true;
                    outBlocks.Add(repl);
                }
                else
                {
                    outBlocks.Add(kv.Value);
                }
            }

            foreach (string key in patchOrder)
            {
                if (!seen.Contains(key))
                {
                    outBlocks.Add(patchMap[key]);
                    seen.Add(key);
                    changed = true;
                }
            }

            if (!changed) return upstreamText;
            return string.Join(nl + nl, outBlocks.ToArray()) + nl;
        }

        private static List<KeyValuePair<string, string>> ParseIniSectionBlocks(string text, string nl)
        {
            List<KeyValuePair<string, string>> blocks = new List<KeyValuePair<string, string>>();
            string curHeader = string.Empty;
            StringBuilder curBody = new StringBuilder();
            Action flush = delegate
            {
                string trimmed = curBody.ToString().TrimEnd('\r', '\n');
                if (!string.IsNullOrEmpty(curHeader) || !string.IsNullOrEmpty(trimmed))
                    blocks.Add(new KeyValuePair<string, string>(curHeader, trimmed));
            };

            string[] lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            foreach (string raw in lines)
            {
                string t = raw.Trim();
                if (t.StartsWith("[") && t.EndsWith("]"))
                {
                    flush();
                    curHeader = t;
                    curBody.Length = 0;
                    curBody.Append(raw);
                }
                else
                {
                    if (curBody.Length > 0) curBody.Append(nl);
                    curBody.Append(raw);
                }
            }
            flush();
            return blocks;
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

        /// <summary>
        /// Detects vanilla Generator attack/defend template pairs that were accidentally swapped
        /// (attacker template contains static emplacements AND all map fortifications while defender
        /// template has zero emplacements and zero fortifications). Verified across all 45 European maps:
        /// triggers solely on WinterMap_03.
        /// </summary>
        public static bool DetectSwappedAttackDefendTemplates(
            XmlDocument atkTpl,
            XmlDocument defTpl,
            List<MapCoverPoint> mapCover)
        {
            if (atkTpl == null || defTpl == null || mapCover == null || mapCover.Count == 0)
                return false;

            int atkEmpl = CountEmplacedPlaceholders(atkTpl);
            int defEmpl = CountEmplacedPlaceholders(defTpl);
            if (atkEmpl <= 0 || defEmpl != 0)
                return false;

            RectBounds atkDisp = SpawnLayoutSolver.ExtractRect(atkTpl, "DispositionRect_01");
            if (atkDisp == null) atkDisp = SpawnLayoutSolver.ExtractRect(atkTpl, "Disposition");
            RectBounds defDisp = SpawnLayoutSolver.ExtractRect(defTpl, "DispositionRect_01");
            if (defDisp == null) defDisp = SpawnLayoutSolver.ExtractRect(defTpl, "Disposition");
            if (atkDisp == null || defDisp == null)
                return false;

            int atkForts = CountFortificationsInRect(mapCover, atkDisp, 50f);
            int defForts = CountFortificationsInRect(mapCover, defDisp, 50f);
            return atkForts >= 10 && defForts == 0;
        }

        private static int CountEmplacedPlaceholders(XmlDocument tpl)
        {
            int count = 0;
            XmlNodeList list = tpl.SelectNodes("/mission/ArmyComposition/Placeholders/Placeholder/Classification");
            if (list == null) return 0;
            foreach (XmlNode n in list)
            {
                string c = (n.InnerText ?? string.Empty).Trim().ToUpperInvariant();
                if (c == "ARTILLERY" || c == "HMG" || c == "FLAK" || c == "MORTAR")
                    count++;
            }
            return count;
        }

        private static int CountFortificationsInRect(List<MapCoverPoint> mapCover, RectBounds rect, float margin)
        {
            int count = 0;
            float minX = rect.X - margin;
            float maxX = rect.X + rect.W + margin;
            float minY = rect.Y - margin;
            float maxY = rect.Y + rect.H + margin;
            for (int i = 0; i < mapCover.Count; i++)
            {
                MapCoverPoint cp = mapCover[i];
                if (cp == null || cp.Kind != CoverKind.Fortification) continue;
                if (cp.X >= minX && cp.X <= maxX && cp.Y >= minY && cp.Y <= maxY)
                    count++;
            }
            return count;
        }

        private static RectBounds ComputeObjectiveRectFromFortifications(List<MapCoverPoint> mapCover, RectBounds defArea)
        {
            if (defArea == null) return null;
            if (mapCover == null || mapCover.Count == 0) return defArea;

            float fMinX = float.MaxValue, fMaxX = float.MinValue;
            float fMinY = float.MaxValue, fMaxY = float.MinValue;
            int found = 0;
            float dMinX = defArea.X - 50f, dMaxX = defArea.X + defArea.W + 50f;
            float dMinY = defArea.Y - 50f, dMaxY = defArea.Y + defArea.H + 50f;
            for (int i = 0; i < mapCover.Count; i++)
            {
                MapCoverPoint cp = mapCover[i];
                if (cp == null || cp.Kind != CoverKind.Fortification) continue;
                if (cp.X >= dMinX && cp.X <= dMaxX && cp.Y >= dMinY && cp.Y <= dMaxY)
                {
                    if (cp.X < fMinX) fMinX = cp.X;
                    if (cp.X > fMaxX) fMaxX = cp.X;
                    if (cp.Y < fMinY) fMinY = cp.Y;
                    if (cp.Y > fMaxY) fMaxY = cp.Y;
                    found++;
                }
            }
            if (found < 3) return defArea;

            float pad = 50f;
            float x1 = Math.Max(defArea.X, fMinX - pad);
            float y1 = Math.Max(defArea.Y, fMinY - pad);
            float x2 = Math.Min(defArea.X + defArea.W, fMaxX + pad);
            float y2 = Math.Min(defArea.Y + defArea.H, fMaxY + pad);
            if (x2 - x1 < 80f || y2 - y1 < 80f) return defArea;
            return new RectBounds { X = x1, Y = y1, W = x2 - x1, H = y2 - y1 };
        }

        public static bool ApplyMapAttackerSpawnOverrides(
            MapEntryDef map,
            bool playerAttack,
            RectBounds activeTerritory,
            ref RectBounds playerArea,
            ref RectBounds enemyArea,
            List<PlaceholderSlot> playerSlots,
            List<PlaceholderSlot> enemySlots)
        {
            if (map == null) return false;
            bool isKurskMp02 =
                string.Equals(map.MapName, "Kursk_MP_MAP_02", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(map.GeneratorFolder, "Kursk_MP_MAP_02", StringComparison.OrdinalIgnoreCase);
            if (!isKurskMp02) return false;

            // Move attacker deployment zone north behind the exposed hill crest (away from SW RectDefend).
            // Large (Territory 112 306 1600 1600): x=775 y=1580 w=415 h=300 (user red box).
            // Medium (Territory 557 390 1200 1200): shift north to x=714 y=1370 w=400 h=200.
            RectBounds target;
            if (activeTerritory != null && activeTerritory.Y + activeTerritory.H >= 1890f)
            {
                target = new RectBounds { X = 775f, Y = 1580f, W = 415f, H = 300f };
            }
            else if (activeTerritory != null)
            {
                target = new RectBounds
                {
                    X = 714f,
                    Y = Math.Max(activeTerritory.Y + 20f, activeTerritory.Y + activeTerritory.H - 220f),
                    W = 400f,
                    H = 200f
                };
            }
            else
            {
                target = new RectBounds { X = 775f, Y = 1580f, W = 415f, H = 300f };
            }

            RectBounds oldAttacker = playerAttack ? playerArea : enemyArea;
            List<PlaceholderSlot> attackerSlots = playerAttack ? playerSlots : enemySlots;
            if (oldAttacker != null && attackerSlots != null && attackerSlots.Count > 0)
            {
                float oldW = Math.Max(1f, oldAttacker.W);
                float oldH = Math.Max(1f, oldAttacker.H);
                foreach (PlaceholderSlot slot in attackerSlots)
                {
                    float nx = (slot.X - oldAttacker.X) / oldW;
                    float ny = (slot.Y - oldAttacker.Y) / oldH;
                    float newX = target.X + nx * target.W;
                    float newY = target.Y + ny * target.H;
                    SpawnLayoutSolver.ClampPointToRect(ref newX, ref newY, target, 12f);
                    float dx = newX - slot.X;
                    float dy = newY - slot.Y;
                    slot.X = newX;
                    slot.Y = newY;
                    if (slot.HumanOffsets != null)
                    {
                        foreach (float[] pt in slot.HumanOffsets)
                        {
                            if (pt == null || pt.Length < 2) continue;
                            float hx = pt[0] + dx;
                            float hy = pt[1] + dy;
                            SpawnLayoutSolver.ClampPointToRect(ref hx, ref hy, target, 4f);
                            pt[0] = hx;
                            pt[1] = hy;
                        }
                    }
                }
            }

            if (playerAttack) playerArea = target;
            else enemyArea = target;
            return true;
        }

        public static bool ApplyMapDefenderSpawnOverrides(
            MapEntryDef map,
            bool playerAttack,
            RectBounds activeTerritory,
            ref RectBounds playerArea,
            ref RectBounds enemyArea,
            List<PlaceholderSlot> playerSlots,
            List<PlaceholderSlot> enemySlots,
            out RectBounds overriddenObjectiveRect)
        {
            overriddenObjectiveRect = null;
            if (map == null) return false;
            bool isWinterMap04 =
                string.Equals(map.MapName, "WinterMap_04", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(map.GeneratorFolder, "WinterMap_04", StringComparison.OrdinalIgnoreCase);
            if (!isWinterMap04) return false;

            // Move defender deployment zone west from the far east edge (1719.73, 767.07, 180x180)
            // to the north-south trench & village defensive belt (X=[1200..1600], Y=[375..1675]),
            // covering all 313 fortifications including the isolated eastern trench at X=1560..1574, Y=953..989.
            RectBounds target = new RectBounds { X = 1200f, Y = 375f, W = 400f, H = 1300f };
            if (activeTerritory != null)
            {
                float x1 = Math.Max(activeTerritory.X, target.X);
                float y1 = Math.Max(activeTerritory.Y, target.Y);
                float x2 = Math.Min(activeTerritory.X + activeTerritory.W, target.X + target.W);
                float y2 = Math.Min(activeTerritory.Y + activeTerritory.H, target.Y + target.H);
                if (x2 > x1 && y2 > y1)
                    target = new RectBounds { X = x1, Y = y1, W = x2 - x1, H = y2 - y1 };
            }

            RectBounds oldDefender = playerAttack ? enemyArea : playerArea;
            List<PlaceholderSlot> defenderSlots = playerAttack ? enemySlots : playerSlots;
            if (oldDefender != null && defenderSlots != null && defenderSlots.Count > 0)
            {
                float oldW = Math.Max(1f, oldDefender.W);
                float oldH = Math.Max(1f, oldDefender.H);
                foreach (PlaceholderSlot slot in defenderSlots)
                {
                    float nx = (slot.X - oldDefender.X) / oldW;
                    float ny = (slot.Y - oldDefender.Y) / oldH;
                    float newX = target.X + nx * target.W;
                    float newY = target.Y + ny * target.H;
                    SpawnLayoutSolver.ClampPointToRect(ref newX, ref newY, target, 12f);
                    float dx = newX - slot.X;
                    float dy = newY - slot.Y;
                    slot.X = newX;
                    slot.Y = newY;
                    if (slot.HumanOffsets != null)
                    {
                        foreach (float[] pt in slot.HumanOffsets)
                        {
                            if (pt == null || pt.Length < 2) continue;
                            float hx = pt[0] + dx;
                            float hy = pt[1] + dy;
                            SpawnLayoutSolver.ClampPointToRect(ref hx, ref hy, target, 4f);
                            pt[0] = hx;
                            pt[1] = hy;
                        }
                    }
                }
            }

            if (playerAttack) enemyArea = target;
            else playerArea = target;
            overriddenObjectiveRect = target;
            return true;
        }

        private static void SetOrCreateRect(XmlDocument doc, XmlElement rectsEl, string name, string color, RectBounds r)
        {
            if (doc == null || rectsEl == null || r == null) return;
            XmlElement el = null;
            foreach (XmlNode rn in rectsEl.SelectNodes("rect"))
            {
                XmlElement rel = rn as XmlElement;
                if (rel != null && string.Equals(rel.GetAttribute("name"), name, StringComparison.OrdinalIgnoreCase))
                {
                    el = rel;
                    break;
                }
            }
            if (el == null)
            {
                el = doc.CreateElement("rect");
                el.SetAttribute("name", name);
                el.SetAttribute("color", color);
                rectsEl.AppendChild(el);
            }
            el.SetAttribute("x", r.X.ToString("0.###", CultureInfo.InvariantCulture));
            el.SetAttribute("y", r.Y.ToString("0.###", CultureInfo.InvariantCulture));
            el.SetAttribute("width", r.W.ToString("0.###", CultureInfo.InvariantCulture));
            el.SetAttribute("height", r.H.ToString("0.###", CultureInfo.InvariantCulture));
        }

        private static void SetOrCreatePoint(XmlDocument doc, XmlElement pointsEl, string name, float x, float y)
        {
            if (doc == null || pointsEl == null) return;
            XmlElement el = null;
            foreach (XmlNode pn in pointsEl.SelectNodes("point"))
            {
                XmlElement pel = pn as XmlElement;
                if (pel != null && string.Equals(pel.GetAttribute("name"), name, StringComparison.OrdinalIgnoreCase))
                {
                    el = pel;
                    break;
                }
            }
            if (el == null)
            {
                el = doc.CreateElement("point");
                el.SetAttribute("name", name);
                pointsEl.AppendChild(el);
            }
            el.SetAttribute("x", x.ToString("0.###", CultureInfo.InvariantCulture));
            el.SetAttribute("y", y.ToString("0.###", CultureInfo.InvariantCulture));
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
