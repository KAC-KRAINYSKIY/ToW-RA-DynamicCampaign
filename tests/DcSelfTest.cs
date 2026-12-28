using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using ToWRearmedEditor;
using ToWDynamicCampaign;

public static class DcSelfTest
{
    private static int _passed;
    private static int _failed;

    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("Usage: DcSelfTest <GameRoot>");
            return 1;
        }
        string gameRoot = args[0];
        string tmpWork = Path.Combine(Path.GetTempPath(), "ToW_DC_SelfTest_" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(tmpWork);

        try
        {
            Console.WriteLine("=== ToW_DynamicCampaign Automated Self-Test ===");
            Console.WriteLine("GameRoot: " + gameRoot);

            // 1. ReserveSavParser across real saves
            TestReserveParser(gameRoot);

            // 2. UnitCatalog + SupportPresetCatalog + FactionData validation (RUS & GER)
            UnitCatalog catalog = UnitCatalog.Load(gameRoot, string.Empty);
            Assert(catalog.AllUnits.Count > 300, "UnitCatalog loaded " + catalog.AllUnits.Count + " units");

            ModWorkspace baseWs = new ModWorkspace(gameRoot, string.Empty);
            SupportPresetCatalog supCat = SupportPresetCatalog.Load(baseWs);
            Assert(supCat.Presets.Count > 20, "SupportPresetCatalog loaded " + supCat.Presets.Count + " presets");

            string dataRoot = Path.Combine(tmpWork, "Data");
            FactionConfig rus = FactionData.LoadFaction(dataRoot, "RUS");
            FactionConfig ger = FactionData.LoadFaction(dataRoot, "GER");
            TheaterConfig east = FactionData.LoadTheater(dataRoot, "eastern_front");

            List<string> rusErr = FactionData.ValidateFaction(rus, catalog, supCat);
            if (rusErr.Count > 0) foreach (string e in rusErr) Console.WriteLine("  [RUS ERR] " + e);
            Assert(rusErr.Count == 0, "RUS tech tree (" + rus.TechTree.Count + " nodes) validated 0 errors");

            List<string> gerErr = FactionData.ValidateFaction(ger, catalog, supCat);
            if (gerErr.Count > 0) foreach (string e in gerErr) Console.WriteLine("  [GER ERR] " + e);
            Assert(gerErr.Count == 0, "GER tech tree (" + ger.TechTree.Count + " nodes) validated 0 errors");

            List<MapEntryDef> availMaps = CampaignEngine.GetAvailableMaps(east, gameRoot);
            Assert(availMaps.Count == east.Maps.Count, "All " + availMaps.Count + "/" + east.Maps.Count + " Eastern Front Generator maps verified on disk");

            // 3. CampaignEngine: Unlimited 30-day roll, tech unlock, command cap upgrade, buy/repair/reinforce, AI Director
            CampaignEngine engine = new CampaignEngine(catalog, rus, ger, east);
            CampaignState st = CampaignEngine.CreateNewCampaign("测试东线无尽", "eastern_front", "RUS", "GER", "Normal", "", catalog, rus, east, gameRoot);
            Assert(st.Roster.Count == 5, "Starter RUS roster created (5 units)");

            int capBefore = engine.GetDeployCapPoints(st);
            st.Rp = 50;
            st.Mp = 3000;
            st.Ap = 500;
            string msg;
            Assert(engine.UnlockTech(st, "rus_cmd_1", out msg), "Unlocked Phase 2 Command Cap I: " + msg);
            Assert(engine.GetDeployCapPoints(st) == capBefore + 15, "DeployCapPoints (CP) increased by +15");

            // Verify Tag-based CP lookup (including captured foreign German tank via ger.json tag)
            RosterUnit tmpCapPz = new RosterUnit { FullName = "tanks/ger/pz_iiij_l42", BaseCost = 180 };
            RosterUnit tmpTiger = new RosterUnit { FullName = "tanks/ger/pz_vie_tiger", BaseCost = 520 };
            RosterUnit tmpSniper = new RosterUnit { FullName = "detachment/rus/sniper_detachment", BaseCost = 7 };
            RosterUnit tmpInf = new RosterUnit { FullName = "detachment/rus/infantry_detachment", BaseCost = 29 };
            Assert(engine.GetUnitCpCost(tmpCapPz) == 5 &&
                   engine.GetUnitCpCost(tmpTiger) == 7 &&
                   engine.GetUnitCpCost(tmpSniper) == 1 &&
                   engine.GetUnitCpCost(tmpInf) == 2,
                "Tag-based CP costs exact (PzIIIJ=5, Tiger=7, Sniper=1, Detachment=2)");

            Assert(engine.UnlockTech(st, "rus_sup_82m", out msg), "Unlocked Off-map 82mm mortar: " + msg);
            Assert(st.Supports.Count == 1 && st.Supports[0].Charges == 1, "Support slot initialized with 1 free charge");
            int rpBeforeSup = st.Mp;
            int mpBeforeSup = st.Ap;
            Assert(engine.BuySupportCharge(st, st.Supports[0], out msg) && st.Mp == rpBeforeSup - st.Supports[0].ApPerCharge && st.Ap == mpBeforeSup,
                "Bought +1 support charge using RP (st.Mp) without spending MP (st.Ap): " + msg);

            // Damage + Repair (RP) + Crew Reinforce (RP + MP) tests
            RosterUnit u0 = st.Roster[0];
            u0.Status = "Damaged";
            u0.DamageRepairPct = 25;
            u0.CurrentCrew = Math.Max(1, u0.MaxCrew - 2);
            int rpBeforeRep = st.Mp;
            int mpBeforeRep = st.Ap;
            int expectedRepRp = engine.GetRepairApCost(u0);
            Assert(engine.RepairUnit(st, u0, out msg) && st.Mp == rpBeforeRep - expectedRepRp && st.Ap == mpBeforeRep,
                "Repair damaged unit spends RP (st.Mp) and keeps MP (st.Ap) untouched: " + msg);
            Assert(u0.Status == "Active", "Unit status restored to Active");

            int rpBeforeRef = st.Mp;
            int mpBeforeRef = st.Ap;
            int expectedRefRp = engine.GetReinforceMpCost(u0);
            int expectedRefMp = engine.GetReinforceManpowerCost(u0);
            Assert(engine.ReinforceCrew(st, u0, out msg) && st.Mp == rpBeforeRef - expectedRefRp && st.Ap == mpBeforeRef - expectedRefMp,
                "Reinforce crew spends both RP and MP: " + msg);
            Assert(u0.CurrentCrew == u0.MaxCrew, "Unit crew restored to MaxCrew=" + u0.MaxCrew);

            // Economy v2 manpower per-soldier & legacy migration tests
            Assert(CampaignEngine.GetManpowerPerSoldier("Detachment", 0) == 1 &&
                   CampaignEngine.GetManpowerPerSoldier("Detachment", 2) == 1 &&
                   CampaignEngine.GetManpowerPerSoldier("Detachment", 3) == 2 &&
                   CampaignEngine.GetManpowerPerSoldier("HMG", 1) == 1 &&
                   CampaignEngine.GetManpowerPerSoldier("Tanks", 0) == 2 &&
                   CampaignEngine.GetManpowerPerSoldier("Tanks", 2) == 2 &&
                   CampaignEngine.GetManpowerPerSoldier("Tanks", 3) == 3 &&
                   CampaignEngine.GetManpowerPerSoldier("Artillery", 1) == 2 &&
                   CampaignEngine.GetManpowerPerSoldier("Howitzer", 3) == 3,
                "Manpower rules exact: Infantry/HMG=1, Tech(Tank/Arty)=2, Ace(lvl 3)=+1 only");

            CampaignState legacySt = new CampaignState { EconomyVersion = 0, Mp = 20825, Rp = 5, Ap = 3251 };
            legacySt.Roster.Add(new RosterUnit { Id = "L1", Status = "Damaged", DamageSeverity = "中伤", BaseCost = 400 });
            Assert(CampaignEngine.MigrateEconomyIfNeeded(legacySt) &&
                   legacySt.EconomyVersion == 2 && legacySt.Ap == 150 &&
                   legacySt.Roster[0].DamageRepairPct == 35 && legacySt.Roster[0].DamageSeverity == "35%",
                "Legacy Economy v0->v2 migration scales AP 3251->150 MP & converts 中伤->35%");

            // Test 20 days no-repeat random maps + AI Director scaling
            string prevMap = st.CurrentMapId;
            int noRepeatViolations = 0;
            for (int d = 2; d <= 20; d++)
            {
                st.CurrentDay = d;
                CampaignEngine.RollDailyBattle(st, east, gameRoot, false);
                if (st.CurrentMapId == prevMap) noRepeatViolations++;
                prevMap = st.CurrentMapId;
                AiForcePlan plan = engine.BuildEnemyForce(st);
                if (plan.Units.Count == 0) Assert(false, "AI Director returned 0 units on Day " + d);
            }
            Assert(noRepeatViolations == 0, "20-day Unlimited random map draw had 0 back-to-back repeats");

            // 4. Snapshot persistence round-trip
            CampaignStateStore store = new CampaignStateStore(Path.Combine(tmpWork, "saves"));
            st.CurrentDay = 1;
            st.CurrentMode = "ATTACK";
            store.Save(st, true);
            CampaignState loaded = store.Load(st.CampaignId);
            Assert(loaded != null && loaded.Roster.Count == st.Roster.Count && loaded.Supports.Count == st.Supports.Count,
                "CampaignState JSON save/load & snapshot round-trip OK");

            // 5. MissionAssembler into temp fake gameRoot (symlinking/copying only needed Generator read via real gameRoot?
            //    We test MissionAssembler against a temporary fake gameRoot with copied Kursk_Map_01_rus + triggers!)
            TestMissionAssembler(gameRoot, tmpWork, st, engine);

            // 6. BattleResultSync with real autoend_eas_moscow_end (has captured German Pz.III!)
            st.CurrentDay = 1;
            st.CurrentMode = "ATTACK";
            string moscowEndDir = Path.Combine(gameRoot, Path.Combine("Users", Path.Combine("player1", "autoend_eas_moscow_end")));
            if (Directory.Exists(moscowEndDir))
            {
                AfterActionReport aar = BattleResultSync.ScanAndBuildReport(st, engine, gameRoot, moscowEndDir);
                Assert(aar.AutoDetected && aar.Victory, "BattleResultSync read autoend_eas_moscow_end (Victory=True)");
                Assert(aar.CapturedLoot.Count > 0, "BattleResultSync auto-detected captured enemy loot (" + aar.CapturedLoot.Count + " items, e.g. " + (aar.CapturedLoot.Count > 0 ? aar.CapturedLoot[0].FullName : "") + ")");
                int rosterBefore = st.Roster.Count;
                BattleResultSync.ApplyAfterAction(st, engine, aar, gameRoot, true);
                Assert(st.CurrentDay == 2 && st.CurrentMode == "DEFENSE", "ApplyAfterAction advanced Day 1 ATTACK -> Day 2 DEFENSE");
                Assert(st.History.Count == 1, "BattleRecord archived in campaign History");
                Console.WriteLine("  [Info] Post-battle roster count: " + rosterBefore + " -> " + st.Roster.Count + " (MP=" + st.Mp + ", RP=" + st.Rp + ", AP=" + st.Ap + ")");
            }

            // 6b. Real Day 2 EBS save kill/human-kill anti-double-count verification
            string day2Ebs = Path.Combine(gameRoot, Path.Combine("Users", Path.Combine("player1", "autoend_ebs_dc_conquest_day_2")));
            if (Directory.Exists(day2Ebs))
            {
                List<ParsedReserveUnit> ebsUnits = ReserveSavParser.ParseReservesFile(Path.Combine(day2Ebs, "reservs.sav"));
                int ebsKills = 0, ebsHuman = 0, ebsVeh = 0, ebsEmp = 0;
                foreach (ParsedReserveUnit eu in ebsUnits)
                {
                    ebsKills += eu.TotalKills;
                    ebsHuman += eu.HumanKills;
                    ebsVeh += eu.VehicleKills;
                    ebsEmp += eu.EmplacedKills;
                }
                Assert(ebsKills == 31 && ebsHuman == 28 && (ebsHuman + ebsVeh + ebsEmp == ebsKills),
                    string.Format("Day 2 EBS kill stats exact & de-duplicated (Total={0}, Human={1}, Vehicle={2}, Emplaced={3})", ebsKills, ebsHuman, ebsVeh, ebsEmp));
                Assert(BattleResultSync.IsVehicleClass("Tanks") && BattleResultSync.IsVehicleClass("SPG") &&
                       BattleResultSync.IsVehicleClass("ArmoredCar") && BattleResultSync.IsVehicleClass("car") &&
                       !BattleResultSync.IsVehicleClass("Artillery") &&
                       BattleResultSync.IsEmplacedWeaponClass("Artillery") && BattleResultSync.IsEmplacedWeaponClass("Howitzer") &&
                       BattleResultSync.IsEmplacedWeaponClass("HMG") && BattleResultSync.IsEmplacedWeaponClass("Mortar") &&
                       BattleResultSync.IsEmplacedWeaponClass("Flak") && !BattleResultSync.IsEmplacedWeaponClass("Tanks"),
                    "Vehicle vs EmplacedWeapon loss classifiers exact");
                Assert(BattleResultSync.HasPostSkillsSaveSinceWatermark(gameRoot, MissionAssembler.CampaignSid, "1798118061169"),
                    "HasPostSkillsSaveSinceWatermark detects post-Skills autoend_eas_* save");
            }

            // 7. Persistent crew round-trip: CrewReferenceData + medals/ranks/skills XML emission
            TestPersistentCrewRoundTrip(gameRoot, tmpWork, st, engine);

            // 8. Individual crew transfer & swap between units
            TestCrewTransferAndSwap(st, engine);

            // 9. Exact per-component damaged parts (ACUnit.ann[15] + VehiclePartsCatalog + RepairPart + XML persistence)
            TestPerPartVehicleDamage(gameRoot, tmpWork, st, engine);

            // 10. Multi-language localization parity & live switching
            TestLocalizationParityAndSwitching();

            // 11. Defending AI armor rear-echelon placement verification (Kursk_Map_01_rus)
            TestDefendingArmorPlacement(gameRoot, tmpWork, st, engine);

            // 12. Matched-tier template pairing & safe spawn separation across all theater maps (incl. real Data\Theaters\eastern_front.json)
            TestAllMapsSpawnSeparation(gameRoot, tmpWork, engine);

            // 13. Steam AppID resolution from appmanifest
            Assert(MissionAssembler.ResolveSteamAppId(gameRoot) == "2097940",
                "MissionAssembler.ResolveSteamAppId resolves Steam AppID 2097940 from appmanifest");

            // 14. Real on-disk Data\Factions & Data\Theaters full validation + StarterRosterUnits consistency check
            TestRealDiskDataValidation(gameRoot, catalog, supCat);

            // 15. ModAssetResolver priority & VehiclePartsCatalog / CapturedUnitCustomizer overlay mod support
            TestModAssetResolverAndOverlay(tmpWork);

            // 16. P1 checks: precise support telemetry deduction, EN crew/node i18n, economy aliases, stale override cleanup & backup dedup
            TestP1Enhancements(gameRoot, tmpWork, engine);

            // 17. Portability checks: Steam VDF parser, writable data fallback, Workshop mod discovery/priority, cover overlay, font fallback
            TestPortabilityFeatures(gameRoot, tmpWork);
            TestBundledModAssets(gameRoot, tmpWork);

            Console.WriteLine("\n=== SUMMARY: " + _passed + " passed, " + _failed + " failed ===");
            return _failed == 0 ? 0 : 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("UNHANDLED EXCEPTION: " + ex);
            return 3;
        }
        finally
        {
            try { if (Directory.Exists(tmpWork)) Directory.Delete(tmpWork, true); } catch { }
        }
    }

    private static void TestReserveParser(string gameRoot)
    {
        List<SaveHeaderInfo> saves = ReserveSavParser.ScanSaves(gameRoot, string.Empty);
        Assert(saves.Count > 0, "ScanSaves found " + saves.Count + " save folders");

        int parsedCount = 0;
        bool sawCapturedGer = false;
        foreach (SaveHeaderInfo h in saves)
        {
            if (!h.HasReservesSav) continue;
            if (!h.SaveFolderName.StartsWith("autoend_eas_", StringComparison.OrdinalIgnoreCase)) continue;
            List<ParsedReserveUnit> units = ReserveSavParser.ParseReservesFile(Path.Combine(h.SaveDir, "reservs.sav"));
            if (units.Count > 0) parsedCount++;
            foreach (ParsedReserveUnit u in units)
            {
                if (string.Equals(u.Country, "ger", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(h.Country, "rus", StringComparison.OrdinalIgnoreCase))
                {
                    sawCapturedGer = true;
                }
            }
            if (parsedCount >= 5) break;
        }
        Assert(parsedCount >= 3, "ReserveSavParser parsed " + parsedCount + " real autoend_eas_* reservs.sav files");
        Assert(sawCapturedGer, "ReserveSavParser verified foreign/captured enemy tank in real Soviet save");
    }

    private static void TestMissionAssembler(string realGameRoot, string tmpWork, CampaignState st, CampaignEngine engine)
    {
        // Build minimal sandbox gameRoot so we never touch real <GameRoot>\mods during unit test
        string fakeRoot = Path.Combine(tmpWork, "FakeGame");
        string mapName = "Kursk_Map_01_rus";
        CopyDir(
            Path.Combine(Path.Combine(realGameRoot, "Generator"), mapName),
            Path.Combine(Path.Combine(fakeRoot, "Generator"), mapName));
        string fakeCampGen = Path.Combine(Path.Combine(fakeRoot, "Generator"), "CAMPAIGNS");
        Directory.CreateDirectory(fakeCampGen);
        File.Copy(
            Path.Combine(Path.Combine(Path.Combine(realGameRoot, "Generator"), "CAMPAIGNS"), "trigger_attack.ini"),
            Path.Combine(fakeCampGen, "trigger_attack.ini"));
        File.Copy(
            Path.Combine(Path.Combine(Path.Combine(realGameRoot, "Generator"), "CAMPAIGNS"), "trigger_defend.ini"),
            Path.Combine(fakeCampGen, "trigger_defend.ini"));

        MissionAssembler assembler = new MissionAssembler(fakeRoot, Path.Combine(tmpWork, "backups"));
        MapEntryDef map = engine.Theater.Maps[0];

        // Test ATTACK generation
        st.CurrentDay = 1;
        st.CurrentMode = "ATTACK";
        st.CurrentMapId = map.Id;
        AiForcePlan atkEnemy = engine.BuildEnemyForce(st);
        MissionBuildResult rAtk = assembler.BuildMission(st, engine, map, atkEnemy, true);
        Assert(rAtk.PlayerUnitsWritten > 0 && rAtk.EnemyUnitsWritten > 0 && rAtk.SupportsWritten == 1,
            string.Format("MissionAssembler ATTACK OK (Player={0}, Enemy={1}, Support={2})", rAtk.PlayerUnitsWritten, rAtk.EnemyUnitsWritten, rAtk.SupportsWritten));
        Assert(rAtk.DayFolder == "Day_1" && rAtk.DayDisplayName == "Day 1",
            "Day folder & display name strictly 'Day_1' / 'Day 1'");

        XmlDocument mXml = new XmlDocument();
        mXml.Load(rAtk.MissionXmlPath);
        XmlNode titleNode = mXml.SelectSingleNode("/mission/common/Title");
        Assert(titleNode != null && titleNode.InnerText == "Day 1",
            "Mission.xml <Title> is 'Day 1'");

        // Verify #1: no DC_Uxxxx <UserName> on player units (so real vehicle names display)
        XmlNodeList userNames = mXml.SelectNodes("/mission/army[ArmyId='1']/groups/group/unit/UserName");
        Assert(userNames == null || userNames.Count == 0,
            "Player units omit <UserName> so real vehicle names show on HUD cards");

        // Verify #3/#4: <ArmyComposition><Placeholders> mirrors player units inside DispositionRect_01
        XmlNodeList phNodes = mXml.SelectNodes("/mission/ArmyComposition/Placeholders/Placeholder");
        Assert(phNodes != null && phNodes.Count == rAtk.PlayerUnitsWritten,
            "Mission.xml <ArmyComposition><Placeholders> populated (" + (phNodes != null ? phNodes.Count : 0) + ")");

        // Verify all player units strictly inside DispositionRect_01
        XmlNode rectNode = mXml.SelectSingleNode("/mission/rects/rect[@name='DispositionRect_01']");
        bool allInside = rectNode != null;
        if (allInside)
        {
            double rx = double.Parse(rectNode.Attributes["x"].Value, System.Globalization.CultureInfo.InvariantCulture);
            double ry = double.Parse(rectNode.Attributes["y"].Value, System.Globalization.CultureInfo.InvariantCulture);
            double rw = double.Parse(rectNode.Attributes["width"].Value, System.Globalization.CultureInfo.InvariantCulture);
            double rh = double.Parse(rectNode.Attributes["height"].Value, System.Globalization.CultureInfo.InvariantCulture);
            foreach (XmlNode ptNode in mXml.SelectNodes("/mission/army[ArmyId='1']/groups/group/unit/Point"))
            {
                string[] ps = ptNode.InnerText.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                double px = double.Parse(ps[0], System.Globalization.CultureInfo.InvariantCulture);
                double py = double.Parse(ps[1], System.Globalization.CultureInfo.InvariantCulture);
                if (px < rx || px > rx + rw || py < ry || py > ry + rh) { allInside = false; break; }
            }
        }
        Assert(allInside, "All player units strictly inside DispositionRect_01");

        // Verify #5: Retreat RECON support slot injected
        XmlNode retSup = mXml.SelectSingleNode("/mission/support[contains(Preset,'Recon_')]");
        Assert(retSup != null, "Retreat RECON support slot injected into Mission.xml");

        string campZh = File.ReadAllText(Path.Combine(rAtk.CampaignDir, Path.Combine("zh", "texts.utf8")), Encoding.UTF8);
        string campEn = File.ReadAllText(Path.Combine(rAtk.CampaignDir, Path.Combine("en", "texts.utf8")), Encoding.UTF8);
        Assert(campZh.Contains("[Day_1.FullName]\r\nDay 1\r\n") && campZh.Contains("[DC_CONQUEST.FullName]\r\nDay 1\r\n"),
            "Campaign localization uses 'Day 1'");
        // Verify #2: auto-exit sentence removed from briefing
        Assert(!campEn.Contains("exits automatically") && !campZh.Contains("自动退出"),
            "Briefing removes auto-exit sentence");

        string anchorXml = Path.Combine(rAtk.AnchorDir, "campaign.xml");
        Assert(File.Exists(anchorXml), "Anchor Missions\\DC_CONQUEST\\campaign.xml created");
        string campXmlText = File.ReadAllText(Path.Combine(rAtk.CampaignDir, "campaign.xml"), Encoding.UTF8);
        Assert(campXmlText.Contains("<Failed>DAY_NEXT</Failed>"), "campaign.xml routes Failed/Retreat to DAY_NEXT auto-exit");

        string trigAtk = Encoding.GetEncoding(1251).GetString(File.ReadAllBytes(Path.Combine(rAtk.MissionDir, "trigger.ini")));
        Assert(trigAtk.Contains("[DC_REPORT] DAY=1 RESULT=WIN"), "ATTACK trigger.ini contains [DC_REPORT] WIN hook");
        int winSecIdx = trigAtk.IndexOf("[_Mission_Win]", StringComparison.OrdinalIgnoreCase);
        int winSecEnd = winSecIdx >= 0 ? trigAtk.IndexOf("\r\n[", winSecIdx + 10, StringComparison.OrdinalIgnoreCase) : -1;
        string winSec = (winSecIdx >= 0 && winSecEnd > winSecIdx) ? trigAtk.Substring(winSecIdx, winSecEnd - winSecIdx) : trigAtk;
        Assert(!winSec.Contains("MissionWin()"), "ATTACK trigger.ini [_Mission_Win] removes forced auto-win timer");
        Assert(winSec.Contains("SET @dc_e_init_h = 0") &&
               winSec.Contains("MUL(@dc_e_h_x10, 10)") &&
               winSec.Contains("@dc_e_h_x10 <= @dc_e_init_h AND @dc_e_v_now = 0") &&
               winSec.Contains("MUL(@dc_e_h_x100, 100)") &&
               winSec.Contains("MUL(@dc_e_h_3pct, 3)") &&
               winSec.Contains("@dc_e_h_x100 <= @dc_e_h_3pct AND @dc_p_alive > 0") &&
               !winSec.Contains("@dc_e_arm_now") &&
               winSec.Contains("@dc_has_player = 1") &&
               !winSec.Contains("OK_ENGINE, NOT_EMPTY, AND_TANK, AND_SPG, AND_ARMOREDCAR, AND_ARTILLERY, AND_MORTAR, AND_HMG, AND_FLAK, AND_HOWITZER)\r\nSET @dc_e_h_now"),
            "ATTACK trigger.ini [_Mission_Win] checks >=90% + 0 heavy equip, OR >=97% enemy manpower loss immediate win");
        Assert(!winSec.Contains("@humans > 0 AND @power > 0) THEN") &&
               !winSec.Contains("@rate_h < 0 AND @rate_v < 0 AND @power > 0) THEN") &&
               !winSec.Contains("@rate_h < 0 AND @power_enemy_vehicles = 0 AND @power > 0) THEN") &&
               !winSec.Contains("@rate_v < 0 AND @power_enemy = 0 AND @power > 0) THEN") &&
               !winSec.Contains("IF(@power > 0) THEN\r\n\r\n       GOTO _WIN"),
            "ATTACK trigger.ini [_Mission_Win] no longer rejects tank-only capture inside RectDefend");
        Assert(trigAtk.Contains("[_DC_RetreatWatch]") && trigAtk.Contains("SupportIsCalled(ARMY, 1, RECON)") &&
               trigAtk.Contains("RESULT=LOSE") && trigAtk.Contains("REASON=RETREAT"),
            "ATTACK trigger.ini contains _DC_RetreatWatch hook preserving kills on retreat");

        string trigNext = Encoding.GetEncoding(1251).GetString(File.ReadAllBytes(Path.Combine(Path.Combine(rAtk.CampaignDir, "Day_Next"), "trigger.ini")));
        Assert(trigNext.Contains("DebugApplicationClose()") && trigNext.Contains("[DC_REPORT] DAY=1 RESULT=END"),
            "Day_Next trigger.ini contains DebugApplicationClose() auto-exit hook");

        // Test DEFENSE generation
        st.CurrentDay = 2;
        st.CurrentMode = "DEFENSE";
        AiForcePlan defEnemy = engine.BuildEnemyForce(st);
        MissionBuildResult rDef = assembler.BuildMission(st, engine, map, defEnemy, true);
        Assert(rDef.PlayerUnitsWritten > 0 && rDef.EnemyUnitsWritten > 0 && rDef.DayFolder == "Day_2",
            string.Format("MissionAssembler DEFENSE OK (Folder={0}, Player={1}, Enemy={2})", rDef.DayFolder, rDef.PlayerUnitsWritten, rDef.EnemyUnitsWritten));

        string loadOrder = File.ReadAllText(Path.Combine(Path.Combine(fakeRoot, "mods"), "loadorder.txt"));
        Assert(loadOrder.StartsWith(MissionAssembler.ModName, StringComparison.OrdinalIgnoreCase),
            "loadorder.txt topped with " + MissionAssembler.ModName);

        string deactMsg;
        Assert(assembler.DeactivateDynamicMod(out deactMsg), "DeactivateDynamicMod OK: " + deactMsg);
        Assert(!Directory.Exists(rAtk.AnchorDir), "DeactivateDynamicMod removed anchor Missions\\DC_CONQUEST\\");
    }

    private static void TestPersistentCrewRoundTrip(string realGameRoot, string tmpWork, CampaignState st, CampaignEngine engine)
    {
        CrewReferenceData crewRef = CrewReferenceData.Load(realGameRoot);
        Assert(crewRef.FormatAwardZh(22) == "战功奖章" && crewRef.FormatAwardZh(24) == "红星勋章",
            "CrewReferenceData maps RUS award IDs 22/24 to 战功奖章/红星勋章");
        Assert(!string.IsNullOrEmpty(crewRef.GetRankNameById("rus", 8)),
            "CrewReferenceData maps RUS rankId=8 -> " + crewRef.GetRankNameById("rus", 8));

        // Verify parsing decorated veterans with real medals from autoend_eas_moscow_end
        string moscowEnd = Path.Combine(realGameRoot, Path.Combine("Users", Path.Combine("player1", "autoend_eas_moscow_end", "reservs.sav")));
        bool foundMedal = false;
        if (File.Exists(moscowEnd))
        {
            List<ParsedReserveUnit> units = ReserveSavParser.ParseReservesFile(moscowEnd);
            foreach (ParsedReserveUnit u in units)
            {
                foreach (ParsedCrewMember cm in u.Crew)
                {
                    if (cm.AwardIds != null && cm.AwardIds.Count > 0 && !string.IsNullOrEmpty(cm.FirstName))
                    {
                        foundMedal = true;
                        break;
                    }
                }
                if (foundMedal) break;
            }
        }
        Assert(foundMedal, "ReserveSavParser decoded real veteran AwardIDs & names from moscow_end");

        // Regression test: ann[1] holds CURRENT medals (ann[2] held OLD empty medals!)
        string dayNextEas = Path.Combine(realGameRoot, Path.Combine("Users", Path.Combine("player1", "autoend_eas_dc_conquest_day_next", "reservs.sav")));
        if (File.Exists(dayNextEas))
        {
            int awardedCount = 0;
            foreach (ParsedReserveUnit u in ReserveSavParser.ParseReservesFile(dayNextEas))
            {
                foreach (ParsedCrewMember cm in u.Crew)
                {
                    if (cm.AwardIds != null && cm.AwardIds.Contains(22))
                        awardedCount++;
                }
            }
            Assert(awardedCount > 0, "ReserveSavParser decodes current medal (ID 22 战功奖章) from ann[1] in autoend_eas_dc_conquest_day_next (count=" + awardedCount + ")");
        }

        // Verify MissionAssembler writes persistent veteran <Person>, <HumanSkin>, <Skills>, <AwardIDs>
        RosterUnit vet = st.Roster[0];
        vet.Deployed = true;
        vet.Status = "Active";
        vet.CurrentCrew = 2;
        vet.MaxCrew = 2;
        vet.Crew = new List<CrewMemberState>
        {
            new CrewMemberState
            {
                SlotIndex = 0, Job = "commander", HumanUnitPath = "human/rus/tankman",
                PresetName = "Name.Rus.Male", NameKey = "Name.Rus.Male.Ivan", FirstName = "Ivan",
                PresetLastName = "LastName.Rus.Male", LastNameKey = "LastName.Rus.Male.Zaytsev", LastName = "Zaytsev",
                HumanSkin = "Rus_TankmanOff_1938_1943_summer",
                Rank = "Starshiy_Leitenant", RankId = 8, Level = 3,
                Leadership = 75, LeadershipStore = 40, Driver = 20, Gunlayer = 55, Accuracy = 68, Scout = 30, Intelligence = 82,
                Experience = 950, MissionsCarried = 4, Kills = 11,
                AwardIds = new List<int> { 22, 24 },
                Alive = true, IsFreshRecruit = false
            },
            new CrewMemberState
            {
                SlotIndex = 1, Job = "loader", HumanUnitPath = "human/rus/tankman",
                Alive = true, IsFreshRecruit = true
            }
        };

        string fakeRoot = Path.Combine(tmpWork, "FakeCrewGame");
        string mapName = "Kursk_Map_01_rus";
        CopyDir(Path.Combine(Path.Combine(realGameRoot, "Generator"), mapName), Path.Combine(Path.Combine(fakeRoot, "Generator"), mapName));
        string fakeCampGen = Path.Combine(Path.Combine(fakeRoot, "Generator"), "CAMPAIGNS");
        Directory.CreateDirectory(fakeCampGen);
        File.Copy(Path.Combine(Path.Combine(Path.Combine(realGameRoot, "Generator"), "CAMPAIGNS"), "trigger_attack.ini"), Path.Combine(fakeCampGen, "trigger_attack.ini"));
        File.Copy(Path.Combine(Path.Combine(Path.Combine(realGameRoot, "Generator"), "CAMPAIGNS"), "trigger_defend.ini"), Path.Combine(fakeCampGen, "trigger_defend.ini"));

        MissionAssembler assembler = new MissionAssembler(fakeRoot, Path.Combine(tmpWork, "backups2"));
        st.CurrentDay = 5;
        st.CurrentMode = "ATTACK";
        MissionBuildResult res = assembler.BuildMission(st, engine, engine.Theater.Maps[0], engine.BuildEnemyForce(st), false);

        XmlDocument mXml = new XmlDocument();
        mXml.Load(res.MissionXmlPath);
        XmlNode vetNode = mXml.SelectSingleNode("/mission/army[ArmyId='1']/groups/group[Name='" + vet.Id + "']/unit/group/unit[1]");
        Assert(vetNode != null &&
               vetNode.SelectSingleNode("Person/Name").InnerText == "Ivan" &&
               vetNode.SelectSingleNode("Person/LastName").InnerText == "Zaytsev" &&
               vetNode.SelectSingleNode("Person/NameLocalDef").InnerText == "Ivan" &&
               vetNode.SelectSingleNode("Person/LastNameLocalDef").InnerText == "Zaytsev" &&
               vetNode.SelectSingleNode("HumanSkin").InnerText == "Rus_TankmanOff_1938_1943_summer" &&
               vetNode.SelectSingleNode("Skills/Rank").InnerText == "Starshiy_Leitenant" &&
               vetNode.SelectSingleNode("Skills/Level").InnerText == "elite" &&
               vetNode.SelectSingleNode("Skills/Accuracy").InnerText == "68" &&
               vetNode.SelectSingleNode("Skills/AwardIDs").InnerText == "22 24",
            "Mission.xml persists veteran bare Name/LastName + Skin/Rank/Level/Skills/AwardIDs verbatim");

        // Slot 2 is a fresh recruit: should NOT carry NameLocalDef or AwardIDs!
        XmlNode recNode = mXml.SelectSingleNode("/mission/army[ArmyId='1']/groups/group[Name='" + vet.Id + "']/unit/group/unit[2]");
        Assert(recNode != null &&
               recNode.SelectSingleNode("Person/NameLocalDef") == null &&
               recNode.SelectSingleNode("Skills/AwardIDs") == null,
            "Fresh replacement recruit slot stays clean (engine rolls new soldier only for that slot)");
    }

    private static void TestCrewTransferAndSwap(CampaignState st, CampaignEngine engine)
    {
        // Unit A: single surviving ace commander (1/2 crew)
        RosterUnit unitA = new RosterUnit
        {
            Id = "TEST_T_A",
            FullName = "tanks/rus/t-26_1933",
            DisplayName = "T-26 A",
            Classification = "Tanks",
            Status = "Active",
            Deployed = true,
            CurrentCrew = 1,
            MaxCrew = 2,
            Crew = new List<CrewMemberState>
            {
                new CrewMemberState
                {
                    SlotIndex = 0, Job = "commander", HumanUnitPath = "human/rus/tankman",
                    FirstName = "Viktor", LastName = "Belov",
                    HumanSkin = "Rus_TankmanOff_1938_1943_summer",
                    Rank = "Starshiy_Leitenant", RankId = 8, Level = 3,
                    Leadership = 80, Accuracy = 72, Gunlayer = 66,
                    Experience = 1100, MissionsCarried = 5, Kills = 14,
                    AwardIds = new List<int> { 22, 24 },
                    Alive = true, IsFreshRecruit = false
                }
            }
        };

        // Unit B: un-fought unit (Crew.Count == 0, CurrentCrew == 1, MaxCrew == 2) -> has 1 open slot
        RosterUnit unitB = new RosterUnit
        {
            Id = "TEST_T_B",
            FullName = "tanks/rus/t-26_1933",
            DisplayName = "T-26 B",
            Classification = "Tanks",
            Status = "Active",
            Deployed = true,
            CurrentCrew = 1,
            MaxCrew = 2,
            Crew = new List<CrewMemberState>()
        };

        CampaignEngine.EnsureCrewSlotsInitialized(unitB, engine.Units, engine.PlayerFaction);
        Assert(unitB.Crew.Count == 1 && unitB.Crew[0].IsFreshRecruit,
            "EnsureCrewSlotsInitialized populated fresh placeholder slot for un-fought unit");

        string msg;
        CrewMemberState ace = unitA.Crew[0];
        bool okTransfer = engine.TransferCrewMember(unitA, ace, unitB, out msg);
        Assert(okTransfer &&
               unitA.CurrentCrew == 0 && unitA.Crew.Count == 0 && !unitA.Deployed &&
               unitB.CurrentCrew == 2 && unitB.Crew.Count == 2 &&
               unitB.Crew.Contains(ace) &&
               ace.FirstName == "Viktor" && ace.LastName == "Belov" &&
               ace.Rank == "Starshiy_Leitenant" && ace.AwardIds.Count == 2 && ace.Kills == 14 &&
               ace.HumanSkin == "Rus_TankmanOff_1938_1943_summer" &&
               unitB.LeadPersonName == "Viktor Belov" && string.IsNullOrEmpty(unitA.LeadPersonName),
            "TransferCrewMember moves veteran intact, updates CurrentCrew/LeadPersonName & un-deploys empty source");

        // Now unitB is full (2/2): transferring into it must be rejected
        CrewMemberState extra = new CrewMemberState
        {
            SlotIndex = 0, Job = "driver", HumanUnitPath = "human/rus/tankman",
            FirstName = "Pavel", LastName = "Morozov",
            Rank = "Serzhant", RankId = 4, Level = 2,
            Driver = 65, Kills = 3, AwardIds = new List<int> { 22 },
            Alive = true, IsFreshRecruit = false
        };
        unitA.Crew.Add(extra);
        unitA.CurrentCrew = 1;
        unitA.LeadPersonName = "Pavel Morozov";
        bool rejectedFull = !engine.TransferCrewMember(unitA, extra, unitB, out msg);
        Assert(rejectedFull && unitA.Crew.Contains(extra) && unitB.Crew.Count == 2,
            "TransferCrewMember rejects transferring into a full unit");

        // Swap between full unitB (ace) and unitA (extra)
        unitA.MaxCrew = 2;
        unitA.CurrentCrew = 2;
        CrewMemberState rookieA = new CrewMemberState
        {
            SlotIndex = 1, Job = "commander", HumanUnitPath = "human/rus/tankman",
            FirstName = "Sergey", LastName = "Volkov",
            Alive = true, IsFreshRecruit = false
        };
        unitA.Crew.Add(rookieA);
        string aceOldJob = ace.Job;
        string rookieOldJob = rookieA.Job;

        bool okSwap = engine.SwapCrewMembers(unitA, rookieA, unitB, ace, out msg);
        Assert(okSwap &&
               unitA.CurrentCrew == 2 && unitB.CurrentCrew == 2 &&
               unitA.Crew.Contains(ace) && unitB.Crew.Contains(rookieA) &&
               ace.Job == rookieOldJob && rookieA.Job == aceOldJob &&
               ace.AwardIds.Count == 2 && ace.Kills == 14 &&
               unitA.LeadPersonName == "Pavel Morozov" && unitB.LeadPersonName == "Sergey Volkov",
            "SwapCrewMembers swaps members & jobs across full units preserving all veteran stats");

        // Intra-unit swap (within unitA: extra <-> ace)
        string extraJobBefore = extra.Job;
        string aceJobBefore = ace.Job;
        bool okIntra = engine.SwapCrewWithinUnit(unitA, extra, ace, out msg);
        Assert(okIntra &&
               unitA.Crew[0] == ace && unitA.Crew[1] == extra &&
               ace.SlotIndex == 0 && extra.SlotIndex == 1 &&
               ace.Job == extraJobBefore && extra.Job == aceJobBefore &&
               unitA.LeadPersonName == "Viktor Belov",
            "SwapCrewWithinUnit swaps positions, jobs, and LeadPersonName inside the same unit");

        // WWII industrial component percentage repair & RP deduction tracking
        int pctHull = VehiclePartsCatalog.GetPartRepairPercent("hull", "Body_Hull", "车体主结构", true);
        int pctEng = VehiclePartsCatalog.GetPartRepairPercent("diesel", "Diesel_Engine", "发动机", true);
        int pctTur = VehiclePartsCatalog.GetPartRepairPercent("turret", "Turret_Turret", "炮塔", true);
        int pctGun = VehiclePartsCatalog.GetPartRepairPercent("weaponstatic", "WeaponStatic_85mm", "主炮", true);
        int pctMg = VehiclePartsCatalog.GetPartRepairPercent("weaponstatic", "WeaponStatic_Bow_DT", "航向机枪", false);
        int pctTrn = VehiclePartsCatalog.GetPartRepairPercent("armored", "Armor_Transm", "传动装置装甲", true);
        int pctTrk = VehiclePartsCatalog.GetPartRepairPercent("track", "Track_Left", "左履带", true);
        int pctWhl = VehiclePartsCatalog.GetPartRepairPercent("wheel", "Wheel_1", "左侧车轮", false);
        int pctOpt = VehiclePartsCatalog.GetPartRepairPercent("optics", "Optics_1", "瞄准镜", false);
        int pctHat = VehiclePartsCatalog.GetPartRepairPercent("hatch", "Hatch_Cmd", "车长舱盖", false);
        int pctDec = VehiclePartsCatalog.GetPartRepairPercent("decorator", "Antenna", "天线", false);
        Assert(pctHull == 35 && pctEng == 25 && pctTur == 15 && pctGun == 15 && pctTrn == 10 &&
               pctTrk == 8 && pctWhl == 5 && pctOpt == 4 && pctMg == 3 && pctHat == 2 && pctDec == 1,
            "WWII industrial component repair percentages exact (Hull 35% > Eng 25% > Turret/Gun 15% > Transm 10% > Track 8% > Wheel 5% > Optics 4% > MG 3% > Hatch 2% > Deco 1%)");

        // Cap at 85% depot write-off ceiling when Hull+Engine+Turret+Gun all break (35+25+15+15=90 -> 85%)
        List<DamagedPartState> megaBroken = new List<DamagedPartState>
        {
            new DamagedPartState { PartType = "hull", RepairCostPct = 35 },
            new DamagedPartState { PartType = "diesel", RepairCostPct = 25 },
            new DamagedPartState { PartType = "turret", RepairCostPct = 15 },
            new DamagedPartState { PartType = "weapon", RepairCostPct = 15 }
        };
        Assert(VehiclePartsCatalog.ComputeTotalRepairPercent(megaBroken) == 85 &&
               VehiclePartsCatalog.ComputeRepairResourceCost(400, 85) == 340,
            "Component repair percentage sum caps at 85% write-off ceiling (400 RP * 85% = 340 RP)");

        unitA.BaseCost = 200;
        unitA.Status = "Damaged";
        unitA.BrokenParts = new List<DamagedPartState>
        {
            new DamagedPartState { PartIndex = 1, PartType = "track", DisplayName = "左履带", RepairCostPct = 8, RepairApCost = 16 },
            new DamagedPartState { PartIndex = 2, PartType = "diesel", DisplayName = "发动机", RepairCostPct = 25, RepairApCost = 50 }
        };
        unitA.DamageRepairPct = 33;
        unitA.DamageSeverity = "33%";
        int rpNeed = engine.GetRepairApCost(unitA);
        Assert(rpNeed == 66, "Component percentage repair RP exact (200 * 33% = 66 RP, got " + rpNeed + ")");

        int rpBefore = st.Mp;
        int mpBefore = st.Ap;
        st.Mp = Math.Max(st.Mp, rpNeed + 20);
        int rpStart = st.Mp;
        bool okRep = engine.RepairUnit(st, unitA, out msg);
        Assert(okRep && unitA.Status == "Active" &&
               unitA.DamageRepairPct == 0 &&
               string.IsNullOrEmpty(unitA.DamageSeverity) &&
               unitA.DamagedParts.Count == 0 &&
               st.Mp == rpStart - rpNeed && st.Ap == mpBefore &&
               unitA.DamageHistory.Count == 1 &&
               unitA.DamageHistory[0].EventType == "维修" &&
               unitA.DamageHistory[0].RepairApCost == rpNeed,
            "RepairUnit deducts RP (st.Mp), clears DamageRepairPct/parts, and logs 维修 in DamageHistory");
        st.Mp = rpBefore;
    }

    private static void TestPerPartVehicleDamage(string realGameRoot, string tmpWork, CampaignState st, CampaignEngine engine)
    {
        VehiclePartsCatalog partsCat = VehiclePartsCatalog.Load(realGameRoot);

        // Verify real Tiger I damaged parts in autoend_ebs_ussr_ww2_r013
        string r013 = Path.Combine(realGameRoot, Path.Combine("Users", Path.Combine("player1", "autoend_ebs_ussr_ww2_r013", "reservs.sav")));
        bool sawTigerGun = false, sawTigerTurret = false;
        if (File.Exists(r013))
        {
            foreach (ParsedReserveUnit u in ReserveSavParser.ParseReservesFile(r013))
            {
                if (u.UnitPath.IndexOf("tiger_i", StringComparison.OrdinalIgnoreCase) >= 0 && u.DamagedPartIndices.Count > 0)
                {
                    List<DamagedPartState> resolved = partsCat.ResolveParts(u.UnitPath, u.DamagedPartIndices, 500, 1);
                    foreach (DamagedPartState p in resolved)
                    {
                        if (p.SectionName == "WeaponStatic_88mm_KwK_36_L56") sawTigerGun = true;
                        if (p.SectionName == "Turret_Turret") sawTigerTurret = true;
                    }
                }
            }
        }
        Assert(sawTigerGun && sawTigerTurret,
            "VehiclePartsCatalog decoded real Tiger I damaged Turret & 88mm KwK 36 from ann[15]");

        // Verify real Pz.IIIF spat broken Diesel (engine) in autoend_ebs_ussr_ww2_r007
        string r007 = Path.Combine(realGameRoot, Path.Combine("Users", Path.Combine("player1", "autoend_ebs_ussr_ww2_r007", "reservs.sav")));
        bool sawPzEngine = false;
        if (File.Exists(r007))
        {
            foreach (ParsedReserveUnit u in ReserveSavParser.ParseReservesFile(r007))
            {
                if (u.UnitPath.IndexOf("pz_iiif_spat", StringComparison.OrdinalIgnoreCase) >= 0 && u.DamagedPartIndices.Count > 0)
                {
                    List<DamagedPartState> resolved = partsCat.ResolveParts(u.UnitPath, u.DamagedPartIndices, 250, 1);
                    foreach (DamagedPartState p in resolved)
                        if (p.PartType == "diesel" && p.DisplayName == "发动机") sawPzEngine = true;
                }
            }
        }
        Assert(sawPzEngine, "VehiclePartsCatalog decoded real Pz.IIIF spat damaged 发动机 (Diesel) from ann[15]");

        // Verify individual per-part RepairPart
        RosterUnit v = new RosterUnit
        {
            Id = "TEST_PARTS",
            FullName = "tanks/ger/pz_iiif_spat",
            DisplayName = "Pz.IIIF spat",
            Classification = "Tanks",
            Status = "Damaged",
            Deployed = false,
            BaseCost = 200,
            CurrentCrew = 4,
            MaxCrew = 5
        };
        v.BrokenParts = partsCat.ResolveParts(v.FullName, new List<int> { 8, 34 }, 200, 3);
        int rpSum = engine.GetRepairApCost(v);
        int engCost = v.BrokenParts[1].RepairApCost;
        int rpSaved = st.Mp;
        int mpSaved = st.Ap;
        st.Mp = rpSum + 50;
        int rpStart2 = st.Mp;
        string msg;
        Assert(engine.RepairPart(st, v, v.BrokenParts[1], out msg) &&
               v.BrokenParts.Count == 1 && v.Status == "Damaged" &&
               st.Mp == rpStart2 - engCost && st.Ap == mpSaved &&
               engine.GetRepairApCost(v) == v.BrokenParts[0].RepairApCost &&
               v.DamageHistory.Count == 1 && v.DamageHistory[0].EventType == "部件维修",
            "RepairPart repairs single component (发动机), deducts exact RP (st.Mp), keeps remaining damaged part");

        // Verify native Mission.xml <DamagedParts><DamagedPartDataIdx> emission for unrepaired part #8
        string fakeRoot = Path.Combine(tmpWork, "FakePartsGame");
        string mapName = "Kursk_Map_01_rus";
        CopyDir(Path.Combine(Path.Combine(realGameRoot, "Generator"), mapName), Path.Combine(Path.Combine(fakeRoot, "Generator"), mapName));
        string fakeCampGen = Path.Combine(Path.Combine(fakeRoot, "Generator"), "CAMPAIGNS");
        Directory.CreateDirectory(fakeCampGen);
        File.Copy(Path.Combine(Path.Combine(Path.Combine(realGameRoot, "Generator"), "CAMPAIGNS"), "trigger_attack.ini"), Path.Combine(fakeCampGen, "trigger_attack.ini"));
        File.Copy(Path.Combine(Path.Combine(Path.Combine(realGameRoot, "Generator"), "CAMPAIGNS"), "trigger_defend.ini"), Path.Combine(fakeCampGen, "trigger_defend.ini"));

        v.Deployed = true;
        v.Status = "Active"; // simulate deploying with minor unrepaired part #8
        st.Roster.Add(v);
        MissionAssembler assembler = new MissionAssembler(fakeRoot, Path.Combine(tmpWork, "backups_parts"));
        st.CurrentDay = 6;
        st.CurrentMode = "ATTACK";
        MissionBuildResult res = assembler.BuildMission(st, engine, engine.Theater.Maps[0], engine.BuildEnemyForce(st), false);
        XmlDocument mXml = new XmlDocument();
        mXml.Load(res.MissionXmlPath);
        XmlNode dpNode = mXml.SelectSingleNode("/mission/army[ArmyId='1']/groups/group[Name='TEST_PARTS']/unit/DamagedParts/DamagedPartDataIdx");
        Assert(dpNode != null && dpNode.InnerText == "8",
            "Mission.xml emits native <DamagedParts><DamagedPartDataIdx>8</DamagedPartDataIdx></DamagedParts>");

        st.Roster.Remove(v);
        Assert(engine.RepairPart(st, v, v.BrokenParts[0], out msg) &&
               v.BrokenParts.Count == 0 && v.Status == "Active",
            "RepairPart on final broken component restores unit Status=Active");
        st.Mp = rpSaved;

        // Regression test: captured foreign vehicle generates [CrewSet_DC_RUS] override & <CrewSetName>DC_RUS</CrewSetName>
        string fakeCapRoot = Path.Combine(tmpWork, "FakeCapCrewSet");
        CopyDir(Path.Combine(Path.Combine(realGameRoot, "Generator"), "Kursk_Map_01_rus"), Path.Combine(Path.Combine(fakeCapRoot, "Generator"), "Kursk_Map_01_rus"));
        string fcg = Path.Combine(Path.Combine(fakeCapRoot, "Generator"), "CAMPAIGNS");
        Directory.CreateDirectory(fcg);
        File.Copy(Path.Combine(Path.Combine(Path.Combine(realGameRoot, "Generator"), "CAMPAIGNS"), "trigger_attack.ini"), Path.Combine(fcg, "trigger_attack.ini"));
        File.Copy(Path.Combine(Path.Combine(Path.Combine(realGameRoot, "Generator"), "CAMPAIGNS"), "trigger_defend.ini"), Path.Combine(fcg, "trigger_defend.ini"));

        RosterUnit capPz = new RosterUnit
        {
            Id = "TEST_CAP_CS",
            FullName = "tanks/ger/pz_iiij_l42",
            DisplayName = "[缴获] Pz IIIJ L42",
            Classification = "Tanks",
            Country = "Ger",
            BaseCost = 180,
            MaxCrew = 5,
            CurrentCrew = 5,
            Deployed = true,
            Status = "Active",
            IsCaptured = true
        };
        st.Roster.Add(capPz);
        MissionAssembler capAsm = new MissionAssembler(fakeCapRoot, Path.Combine(tmpWork, "backups_cap"));
        st.CurrentDay = 12; st.CurrentMode = "ATTACK";
        MissionBuildResult capRes = capAsm.BuildMission(st, engine, engine.Theater.Maps[0], engine.BuildEnemyForce(st), false);
        st.Roster.Remove(capPz);
        XmlDocument capXml = new XmlDocument();
        capXml.Load(capRes.MissionXmlPath);
        XmlNode csNode = capXml.SelectSingleNode("/mission/army[ArmyId='1']/groups/group[Name='TEST_CAP_CS']/unit/CrewSetName");
        string overrideParts = Path.Combine(capRes.ModRoot, @"Data\Units\tanks\ger\pz_iiij_l42\parts.ini");
        string partsTxt = File.Exists(overrideParts) ? File.ReadAllText(overrideParts, Encoding.GetEncoding(1251)) : "";
        bool partsOk = partsTxt.IndexOf("[CrewSet_DC_RUS]", StringComparison.OrdinalIgnoreCase) >= 0 &&
                       partsTxt.IndexOf("Country     \tRus", StringComparison.OrdinalIgnoreCase) >= 0 &&
                       partsTxt.IndexOf("Data/Units/human/rus/tankman", StringComparison.OrdinalIgnoreCase) >= 0;
        Assert(csNode != null && csNode.InnerText == "DC_RUS" && partsOk,
            "Captured foreign vehicle emits <CrewSetName>DC_RUS</CrewSetName> + [CrewSet_DC_RUS] with explicit Country=Rus");

        // Test full CapturedUnitCustomizer paint + national markings + CrewSet Country against real 3dobj\skins.ini (output to %TEMP% sandbox)
        string capPaintMod = Path.Combine(tmpWork, "cap_paint_mod");
        CapturedOverrideResult ovPz = CapturedUnitCustomizer.EnsureOverrides(capPaintMod, realGameRoot, "tanks/ger/pz_iiij_l42", false, engine.PlayerFaction, engine.Units);
        CapturedOverrideResult ov251 = CapturedUnitCustomizer.EnsureOverrides(capPaintMod, realGameRoot, "armoredcar/ger/sdkfz_251_9_ausf_c", false, engine.PlayerFaction, engine.Units);
        CapturedOverrideResult ovSfh = CapturedUnitCustomizer.EnsureOverrides(capPaintMod, realGameRoot, "howitzer/ger/150mm_sfh18", false, engine.PlayerFaction, engine.Units);

        string pzSkins = File.ReadAllText(Path.Combine(capPaintMod, @"3dobj\tanks\ger\Pz_IIIJ_L42_Kursk1943\skins.ini"), Encoding.GetEncoding(1251));
        string pzMat1 = File.ReadAllText(Path.Combine(capPaintMod, @"3dobj\tanks\ger\Pz_IIIJ_L42_Kursk1943\DC_RUS_Summer\mat1.mat"), Encoding.GetEncoding(1251));
        string sd251Mat1 = File.ReadAllText(Path.Combine(capPaintMod, @"3dobj\ArmoredCar\Ger\SdKfz_251_1_Ausf_C_Kursk1943\DC_RUS_Summer\mat1.mat"), Encoding.GetEncoding(1251));
        string sfhParts = File.ReadAllText(Path.Combine(capPaintMod, @"Data\Units\Howitzer\Ger\150mm_sFH18\parts.ini"), Encoding.GetEncoding(1251));
        Assert(ovPz.VehicleSkinName == "DC_RUS_Summer" && ov251.VehicleSkinName == "DC_RUS_Summer" && ovSfh.VehicleSkinName == "DC_RUS_Summer",
            "CapturedUnitCustomizer generates DC_RUS_Summer VehicleSkin for Pz III J, SdKfz 251/9, and 15cm sFH18");
        Assert(pzSkins.Contains("[Skin_DC_RUS_Summer]") && pzSkins.Contains("[Division_DC_RUS]") &&
               pzSkins.Contains("3dobj/Markers/marker_rus.mat") && pzSkins.Contains("3dobj/digits/rus/Kursk_White"),
            "Captured Pz III J skins.ini switches markings to Soviet Red Star (marker_rus.mat) & Soviet white digits");
        Assert(pzMat1.Contains("../summer1/skin1.dds") && pzMat1.Contains("ColorScale 0.82 0.90 0.68 1.0") &&
               sd251Mat1.Contains("ColorScale 0.82 0.90 0.68 1.0") &&
               sfhParts.Contains("Country     \tRus") && sfhParts.Contains("[VehicleSkin_DC_RUS_Summer]"),
            "Captured .mat wrappers resolve relative DDS paths & apply Soviet 4BO olive green tint + sFH18 Country=Rus");

        // Regression test: real Day 11 captured Pz III J (DC_U0046) was unengaged & undamaged
        // in autoend_ebs_dc_conquest_day_11, yet ToW:RA wrote crew=0 on foreign-country vehicles!
        string day11Ebs = Path.Combine(realGameRoot, Path.Combine("Users", Path.Combine("player1", "autoend_ebs_dc_conquest_day_11")));
        if (Directory.Exists(day11Ebs))
        {
            CampaignState capSt = new CampaignState
            {
                CampaignId = "TEST_CAP_PZ3",
                CurrentDay = 11,
                CurrentMode = "ATTACK",
                PlayerFactionId = "RUS",
                EnemyFactionId = "GER",
                Difficulty = "Normal"
            };
            RosterUnit pz3 = new RosterUnit
            {
                Id = "DC_U0046",
                FullName = "tanks/ger/pz_iiij_l42",
                DisplayName = "[缴获] Pz IIIJ L42",
                Classification = "Tanks",
                Country = "ger",
                BaseCost = 180,
                MaxCrew = 5,
                CurrentCrew = 5,
                Deployed = true,
                Status = "Active",
                IsCaptured = true,
                LeadPersonName = "Ivan Petrov",
                Crew = new List<CrewMemberState>
                {
                    new CrewMemberState { SlotIndex = 0, Job = "commander", HumanUnitPath = "human/rus/tankman", FirstName = "Ivan", LastName = "Petrov", Alive = true }
                }
            };
            capSt.Roster.Add(pz3);
            AfterActionReport aar11 = BattleResultSync.ScanAndBuildReport(capSt, engine, realGameRoot, day11Ebs);
            UnitBattleOutcome uoPz = aar11.UnitOutcomes.Find(x => x.RosterId == "DC_U0046");
            Assert(uoPz != null && uoPz.Outcome == "Survived" && uoPz.CrewAfter == 5 &&
                   uoPz.MenLostDelta == 0 && uoPz.FallenCrew.Count == 0 && uoPz.SurvivingCrew.Count == 1,
                "Captured undamaged Pz III J with engine-stripped crew=0 reports Survived (5->5, 0 lost, crew preserved)");

            // Regression test: crew casualties on an undamaged domestic tank (e.g. T-34-85 5->4)
            // must NOT count as vehicle damage!
            RosterUnit t34 = new RosterUnit
            {
                Id = "DC_U0060_TEST",
                FullName = "tanks/rus/t_34_85",
                DisplayName = "T-34-85",
                Classification = "Tanks",
                Country = "rus",
                BaseCost = 350,
                MaxCrew = 5,
                CurrentCrew = 5,
                Deployed = true,
                Status = "Active"
            };
            capSt.Roster.Clear();
            capSt.Roster.Add(t34);
            AfterActionReport aarCrew = BattleResultSync.ScanAndBuildReport(capSt, engine, realGameRoot, day11Ebs);
            UnitBattleOutcome uoT34 = aarCrew.UnitOutcomes.Find(x => x.RosterId == "DC_U0060_TEST");
            // In day11Ebs there's a T-34-85 with 4 surviving crew and 0 broken parts
            Assert(uoT34 != null && uoT34.Outcome == "Survived" && uoT34.DamageSeverity == "完好" && uoT34.EstimatedRepairAp == 0,
                "Domestic tank with crew casualties but 0 broken parts reports Survived / 完好 / 0 AP");
        }
    }

    private static void TestLocalizationParityAndSwitching()
    {
        string appRoot = Loc.ResolveDefaultAppRoot();
        List<LanguageInfo> langs = Loc.GetAvailableLanguages(appRoot);
        Assert(langs.Count >= 2, "Loc discovered >= 2 language packs (found " + langs.Count + ")");

        Dictionary<string, string> zh = Loc.LoadRawDictionary(appRoot, "zh");
        Dictionary<string, string> en = Loc.LoadRawDictionary(appRoot, "en");
        List<string> missingInEn = new List<string>();
        foreach (string k in zh.Keys)
        {
            if (!en.ContainsKey(k)) missingInEn.Add(k);
        }
        List<string> missingInZh = new List<string>();
        foreach (string k in en.Keys)
        {
            if (!zh.ContainsKey(k)) missingInZh.Add(k);
        }
        Assert(missingInEn.Count == 0 && missingInZh.Count == 0,
            string.Format("zh.json ({0} keys) and en.json ({1} keys) have 100% key parity (missingEn={2}, missingZh={3})",
                zh.Count, en.Count, missingInEn.Count, missingInZh.Count));

        string prevLang = Loc.CurrentLanguage;
        try
        {
            Loc.Load(appRoot, "en");
            Assert(Loc.T("ui.main.btn_new") == "New Campaign" &&
                   Loc.GameLocale == "en" &&
                   Loc.SeverityLabel("重创") == "Heavy" &&
                   Loc.EventLabel("维修") == "Repair" &&
                   Loc.NormalizeDoctrineKey("Armored Spearhead") == "armor" &&
                   Loc.MapName("Kursk_Map_02_rus", "布托沃高地") == "Butovo Heights",
                "Live switch to EN translates UI, legacy Chinese severity/event codes, doctrine keys, and map names");

            Loc.Load(appRoot, "zh");
            Assert(Loc.T("ui.main.btn_new") == "新建战役" &&
                   Loc.GameLocale == "zh" &&
                   Loc.SeverityLabel("Heavy") == "重创" &&
                   Loc.EventLabel("Repair") == "维修" &&
                   Loc.NormalizeDoctrineKey("装甲突击群") == "armor" &&
                   Loc.MapName("Kursk_Map_02_rus", "布托沃高地") == "布托沃高地" &&
                   Loc.LocalizedDisplayName("[缴获] SdKfz 251 9 Ausf C") == "SdKfz 251 9 Ausf C" &&
                   Loc.LocalizedDisplayName("T-34-85 中型坦克") == "T-34-85 中型坦克",
                "Live switch back to ZH restores Chinese UI, severity/event labels, doctrine keys, map names, and strips [缴获] prefix");
        }
        finally
        {
            Loc.Load(appRoot, prevLang);
        }
    }

    private static void TestDefendingArmorPlacement(string gameRoot, string tmpWork, CampaignState st, CampaignEngine engine)
    {
        MapEntryDef map = engine.Theater.Maps.Find(m => string.Equals(m.Id, "Kursk_Map_01_rus", StringComparison.OrdinalIgnoreCase));
        if (map == null) { Assert(false, "Kursk_Map_01_rus present in theater"); return; }

        string fakeRoot = Path.Combine(tmpWork, "fake_armor_def");
        string fakeGen = Path.Combine(Path.Combine(fakeRoot, "Generator"), map.GeneratorFolder);
        string fakeCampGen = Path.Combine(Path.Combine(fakeRoot, "Generator"), "CAMPAIGNS");
        Directory.CreateDirectory(fakeGen);
        Directory.CreateDirectory(fakeCampGen);
        CopyDir(Path.Combine(Path.Combine(gameRoot, "Generator"), map.GeneratorFolder), fakeGen);
        File.Copy(Path.Combine(Path.Combine(Path.Combine(gameRoot, "Generator"), "CAMPAIGNS"), "trigger_attack.ini"), Path.Combine(fakeCampGen, "trigger_attack.ini"));
        File.Copy(Path.Combine(Path.Combine(Path.Combine(gameRoot, "Generator"), "CAMPAIGNS"), "trigger_defend.ini"), Path.Combine(fakeCampGen, "trigger_defend.ini"));

        // Force a heavy armor defending force (10 tanks + 4 infantry + 4 artillery = 18 units > 14 -> defend_large.xml)
        AiForcePlan plan = new AiForcePlan { DoctrineName = "Armor", TargetBudget = 3000 };
        for (int i = 0; i < 10; i++)
            plan.Units.Add(new AiUnitSpec { FullName = "tanks/ger/pz_iiij_l42", Classification = "TANKS", CrewLevel = "veteran", Cost = 200 });
        for (int i = 0; i < 4; i++)
            plan.Units.Add(new AiUnitSpec { FullName = "detachment/ger/infantry_detachment", Classification = "Detachment", CrewLevel = "regular", Cost = 25 });
        for (int i = 0; i < 4; i++)
            plan.Units.Add(new AiUnitSpec { FullName = "artillery/ger/7_5cm_pak40", Classification = "Artillery", CrewLevel = "regular", Cost = 80 });

        st.CurrentDay = 23;
        st.CurrentMode = "ATTACK";
        st.CurrentMapId = map.Id;
        MissionAssembler asm = new MissionAssembler(fakeRoot, Path.Combine(tmpWork, "backups_armor_def"));
        MissionBuildResult res = asm.BuildMission(st, engine, map, plan, false);

        XmlDocument mXml = new XmlDocument();
        mXml.Load(res.MissionXmlPath);
        XmlNode rectDef = mXml.SelectSingleNode("/mission/rects/rect[@name='RectDefend']");
        float ry = float.Parse(rectDef.Attributes["y"].Value, System.Globalization.CultureInfo.InvariantCulture);
        float rh = float.Parse(rectDef.Attributes["height"].Value, System.Globalization.CultureInfo.InvariantCulture);
        float midY = ry + rh * 0.5f; // Player attacks from Y~740; rear behind trenches is Y > midY!

        int tanksTotal = 0, tanksRear = 0, tanksFrontEdge = 0, facingOk = 0;
        XmlNodeList enemyUnits = mXml.SelectNodes("/mission/army[ArmyId='2']/groups/group/unit");
        foreach (XmlNode u in enemyUnits)
        {
            string fn = u["FullName"] != null ? u["FullName"].InnerText : "";
            if (!fn.StartsWith("tanks/", StringComparison.OrdinalIgnoreCase)) continue;
            tanksTotal++;
            string[] pt = u["Point"].InnerText.Trim().Split(' ');
            float y = float.Parse(pt[1], System.Globalization.CultureInfo.InvariantCulture);
            float az = float.Parse(u["Azimut"].InnerText, System.Globalization.CultureInfo.InvariantCulture);
            if (y >= midY) tanksRear++;
            if (y < ry + 40f) tanksFrontEdge++;
            if (az >= 220f && az <= 355f) facingOk++;
        }

        // Note: defend_large.xml itself places 2-3 vanilla armor slots near mid-line (y~1438-1505);
        // verify 0 tanks spawn at the exposed front edge (ry+40), >=5 overflow tanks sit strictly in rear half, and >=8 face attacker.
        Assert(tanksTotal == 10 && tanksRear >= 5 && tanksFrontEdge == 0 && facingOk >= 8,
            string.Format("Defending AI armor placed in rear echelon facing attacker (total={0}, rear={1}, frontEdge={2}, facingOk={3})",
                tanksTotal, tanksRear, tanksFrontEdge, facingOk));
    }

    private static void TestAllMapsSpawnSeparation(string gameRoot, string tmpWork, CampaignEngine engine)
    {
        float globalMinGap = float.MaxValue;
        string worstCase = "";
        int tested = 0;

        string fakeRoot = Path.Combine(tmpWork, "fake_all_sep");
        string fakeCampGen = Path.Combine(Path.Combine(fakeRoot, "Generator"), "CAMPAIGNS");
        Directory.CreateDirectory(fakeCampGen);
        File.Copy(Path.Combine(Path.Combine(Path.Combine(gameRoot, "Generator"), "CAMPAIGNS"), "trigger_attack.ini"), Path.Combine(fakeCampGen, "trigger_attack.ini"));
        File.Copy(Path.Combine(Path.Combine(Path.Combine(gameRoot, "Generator"), "CAMPAIGNS"), "trigger_defend.ini"), Path.Combine(fakeCampGen, "trigger_defend.ini"));
        MissionAssembler asm = new MissionAssembler(fakeRoot, Path.Combine(tmpWork, "backups_all_sep"));

        // Large late-game battle (21 player units vs 24 enemy units, matching Day 24 Kursk_Map_05_rus DEFENSE)
        CampaignState bigSt = new CampaignState
        {
            CampaignId = "TEST_SEP",
            CurrentDay = 24,
            PlayerFactionId = "RUS",
            EnemyFactionId = "GER",
            Difficulty = "Normal",
            RandomSeed = 42
        };
        for (int i = 0; i < 21; i++)
        {
            bigSt.Roster.Add(new RosterUnit
            {
                Id = "DC_U" + (i + 1).ToString("0000"),
                FullName = i < 6 ? "tanks/rus/t_34_85" : (i < 12 ? "detachment/rus/infantry_detachment" : "artillery/rus/45mm_m42"),
                Classification = i < 6 ? "Tanks" : (i < 12 ? "Detachment" : "Artillery"),
                Country = "rus",
                Status = "Active",
                Deployed = true,
                CurrentCrew = 4,
                MaxCrew = 4,
                BaseCost = 100
            });
        }
        AiForcePlan bigPlan = new AiForcePlan { DoctrineName = "Armor", TargetBudget = 3000 };
        for (int i = 0; i < 24; i++)
        {
            bigPlan.Units.Add(new AiUnitSpec
            {
                FullName = i < 8 ? "tanks/ger/pz_iiij_l42" : (i < 16 ? "detachment/ger/infantry_detachment" : "artillery/ger/7_5cm_pak40"),
                Classification = i < 8 ? "TANKS" : (i < 16 ? "Detachment" : "Artillery"),
                CrewLevel = "veteran",
                Cost = 100
            });
        }

        // Test every map from real on-disk Data\Theaters\eastern_front.json (27 maps) merged with default theater
        List<MapEntryDef> mapsToTest = new List<MapEntryDef>();
        HashSet<string> seenMapIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string realDataRoot = Path.Combine(Loc.ResolveDefaultAppRoot(), "Data");
        if (Directory.Exists(Path.Combine(realDataRoot, "Theaters")))
        {
            TheaterConfig realEast = FactionData.LoadTheater(realDataRoot, "eastern_front");
            if (realEast != null && realEast.Maps != null)
            {
                foreach (MapEntryDef m in realEast.Maps)
                {
                    if (seenMapIds.Add(m.Id)) mapsToTest.Add(m);
                }
            }
        }
        foreach (MapEntryDef m in engine.Theater.Maps)
        {
            if (seenMapIds.Add(m.Id)) mapsToTest.Add(m);
        }
        if (!mapsToTest.Exists(m => string.Equals(m.GeneratorFolder, "Kursk_Map_05_rus", StringComparison.OrdinalIgnoreCase)))
            mapsToTest.Add(new MapEntryDef { Id = "Kursk_Map_05_rus", NameZh = "亚科夫列沃反击战", GeneratorFolder = "Kursk_Map_05_rus", MapName = "Kursk_Map_05_rus" });

        foreach (MapEntryDef map in mapsToTest)
        {
            string srcGen = Path.Combine(Path.Combine(gameRoot, "Generator"), map.GeneratorFolder);
            if (!Directory.Exists(srcGen)) continue;
            string dstGen = Path.Combine(Path.Combine(fakeRoot, "Generator"), map.GeneratorFolder);
            if (!Directory.Exists(dstGen)) CopyDir(srcGen, dstGen);

            foreach (string mode in new[] { "ATTACK", "DEFENSE" })
            {
                bigSt.CurrentMode = mode;
                bigSt.CurrentMapId = map.Id;
                MissionBuildResult res = asm.BuildMission(bigSt, engine, map, bigPlan, false);
                XmlDocument mXml = new XmlDocument();
                mXml.Load(res.MissionXmlPath);

                List<float[]> pPts = new List<float[]>();
                foreach (XmlNode n in mXml.SelectNodes("/mission/army[ArmyId='1']/groups/group/unit/Point"))
                {
                    string[] sp = n.InnerText.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    pPts.Add(new[] { float.Parse(sp[0], System.Globalization.CultureInfo.InvariantCulture), float.Parse(sp[1], System.Globalization.CultureInfo.InvariantCulture) });
                }
                float minDist = float.MaxValue;
                foreach (XmlNode n in mXml.SelectNodes("/mission/army[ArmyId='2']/groups/group/unit/Point"))
                {
                    string[] sp = n.InnerText.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    float ex = float.Parse(sp[0], System.Globalization.CultureInfo.InvariantCulture);
                    float ey = float.Parse(sp[1], System.Globalization.CultureInfo.InvariantCulture);
                    foreach (float[] p in pPts)
                    {
                        float d = (float)Math.Sqrt((ex - p[0]) * (ex - p[0]) + (ey - p[1]) * (ey - p[1]));
                        if (d < minDist) minDist = d;
                    }
                }
                tested++;
                if (minDist < globalMinGap)
                {
                    globalMinGap = minDist;
                    worstCase = string.Format("{0} {1} ({2:0}m)", map.Id, mode, minDist);
                }
            }
        }
        Assert(tested >= 30 && globalMinGap >= 300f,
            string.Format("All {0} map/mode missions keep safe player-enemy gap >= 300m (worst: {1})", tested, worstCase));
    }

    private static void TestRealDiskDataValidation(string gameRoot, UnitCatalog catalog, SupportPresetCatalog supCat)
    {
        string appRoot = Loc.ResolveDefaultAppRoot();
        string realDataRoot = Path.Combine(appRoot, "Data");
        string realRusPath = Path.Combine(Path.Combine(realDataRoot, "Factions"), "rus.json");
        string realGerPath = Path.Combine(Path.Combine(realDataRoot, "Factions"), "ger.json");
        string realEastPath = Path.Combine(Path.Combine(realDataRoot, "Theaters"), "eastern_front.json");

        Assert(File.Exists(realRusPath) && File.Exists(realGerPath) && File.Exists(realEastPath),
            "Located real on-disk Data\\Factions\\{rus,ger}.json & Data\\Theaters\\eastern_front.json");

        FactionConfig realRus = FactionData.LoadFaction(realDataRoot, "RUS");
        FactionConfig realGer = FactionData.LoadFaction(realDataRoot, "GER");
        TheaterConfig realEast = FactionData.LoadTheater(realDataRoot, "eastern_front");

        List<string> rusErr = FactionData.ValidateFaction(realRus, catalog, supCat);
        if (rusErr.Count > 0) foreach (string e in rusErr) Console.WriteLine("  [REAL RUS ERR] " + e);
        Assert(rusErr.Count == 0 && realRus.TechTree.Count >= 60,
            "Real on-disk RUS tech tree (" + realRus.TechTree.Count + " nodes, starter roster matched) validated 0 errors");

        List<string> gerErr = FactionData.ValidateFaction(realGer, catalog, supCat);
        if (gerErr.Count > 0) foreach (string e in gerErr) Console.WriteLine("  [REAL GER ERR] " + e);
        Assert(gerErr.Count == 0 && realGer.TechTree.Count >= 80,
            "Real on-disk GER tech tree (" + realGer.TechTree.Count + " nodes, starter roster matched) validated 0 errors");

        List<MapEntryDef> availMaps = CampaignEngine.GetAvailableMaps(realEast, gameRoot);
        Assert(availMaps.Count == realEast.Maps.Count && realEast.Maps.Count >= 25,
            "Real on-disk Eastern Front theater verified all " + availMaps.Count + "/" + realEast.Maps.Count + " maps on disk");

        // Negative test: ValidateFaction catches a starter roster unit not unlocked by StarterTechIds
        FactionConfig badFac = FactionData.BuildDefaultRusFaction();
        badFac.StarterRosterUnits.Add("tanks/rus/is_2");
        List<string> badErrs = FactionData.ValidateFaction(badFac, catalog, supCat);
        Assert(badErrs.Exists(e => e.IndexOf("not unlocked by StarterTechIds", StringComparison.OrdinalIgnoreCase) >= 0),
            "ValidateFaction rejects StarterRosterUnits not unlocked by StarterTechIds");
    }

    private static void TestModAssetResolverAndOverlay(string tmpWork)
    {
        string fakeRoot = Path.Combine(tmpWork, "fake_overlay_root");
        string relParts = "Data/Units/tanks/rus/test_tank/parts.ini";
        string relSkins = "3dobj/Technic/Tanks/test_tank/skins.ini";

        string baseParts = Path.Combine(fakeRoot, relParts.Replace('/', Path.DirectorySeparatorChar));
        string loModParts = Path.Combine(Path.Combine(Path.Combine(fakeRoot, "mods"), "LoadOrderMod"), relParts.Replace('/', Path.DirectorySeparatorChar));
        string overlayParts = Path.Combine(Path.Combine(Path.Combine(fakeRoot, "mods"), "ExplicitOverlay"), relParts.Replace('/', Path.DirectorySeparatorChar));
        string dcModParts = Path.Combine(Path.Combine(Path.Combine(fakeRoot, "mods"), MissionAssembler.ModName), relParts.Replace('/', Path.DirectorySeparatorChar));
        string overlaySkins = Path.Combine(Path.Combine(Path.Combine(fakeRoot, "mods"), "ExplicitOverlay"), relSkins.Replace('/', Path.DirectorySeparatorChar));

        Directory.CreateDirectory(Path.GetDirectoryName(baseParts));
        Directory.CreateDirectory(Path.GetDirectoryName(loModParts));
        Directory.CreateDirectory(Path.GetDirectoryName(overlayParts));
        Directory.CreateDirectory(Path.GetDirectoryName(dcModParts));
        Directory.CreateDirectory(Path.GetDirectoryName(overlaySkins));

        File.WriteAllText(Path.Combine(Path.Combine(fakeRoot, "mods"), "loadorder.txt"), "ToW_DynamicConquest\r\nLoadOrderMod\r\n", Encoding.UTF8);
        File.WriteAllText(baseParts, "[Diesel]\r\nType Diesel\r\nName BaseEngine\r\n", Encoding.GetEncoding(1251));
        File.WriteAllText(loModParts, "[Diesel]\r\nType Diesel\r\nName LoadOrderEngine\r\n", Encoding.GetEncoding(1251));
        File.WriteAllText(overlayParts, "[Diesel]\r\nType Diesel\r\nName OverlayEngine\r\n[Track_L]\r\nType Track\r\nName LeftTrack\r\n", Encoding.GetEncoding(1251));
        File.WriteAllText(dcModParts, "[Diesel]\r\nType Diesel\r\nName ShouldBeSkipped\r\n", Encoding.GetEncoding(1251));
        File.WriteAllText(overlaySkins, "[Skin_Summer1]\r\nType Skin\r\nName Summer1\r\n", Encoding.GetEncoding(1251));

        string r1 = ModAssetResolver.ResolveReadPath(fakeRoot, "ExplicitOverlay", relParts);
        string r2 = ModAssetResolver.ResolveReadPath(fakeRoot, string.Empty, relParts);
        string r3 = ModAssetResolver.ResolveReadPath(fakeRoot, "ExplicitOverlay", relSkins);

        Assert(string.Equals(r1, overlayParts, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(r2, loModParts, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(r3, overlaySkins, StringComparison.OrdinalIgnoreCase),
            "ModAssetResolver follows priority ExplicitOverlay > loadorder.txt > vanilla and skips ToW_DynamicConquest");

        VehiclePartsCatalog vpcOverlay = VehiclePartsCatalog.Load(fakeRoot, "ExplicitOverlay");
        List<VehiclePartDef> partsOverlay = vpcOverlay.GetParts("tanks/rus/test_tank");
        VehiclePartsCatalog vpcLo = VehiclePartsCatalog.Load(fakeRoot, string.Empty);
        List<VehiclePartDef> partsLo = vpcLo.GetParts("tanks/rus/test_tank");

        Assert(partsOverlay.Count == 2 && partsOverlay[0].Name == "OverlayEngine" &&
               partsLo.Count == 1 && partsLo[0].Name == "LoadOrderEngine",
            "VehiclePartsCatalog respects OverlayModName and active loadorder.txt overrides");
    }

    private static void TestP1Enhancements(string gameRoot, string tmpWork, CampaignEngine engine)
    {
        // 16a. Semantic economy properties do not emit extra JSON fields
        CampaignState ecoSt = new CampaignState { ResourcePoints = 777, TechPoints = 12, Manpower = 88 };
        string ecoJson = DcJson.Serialize(ecoSt);
        Assert(ecoSt.Mp == 777 && ecoSt.Rp == 12 && ecoSt.Ap == 88 &&
               !ecoJson.Contains("\"ResourcePoints\"") && !ecoJson.Contains("\"TechPoints\"") && !ecoJson.Contains("\"Manpower\""),
            "Economy semantic properties map cleanly to Mp/Rp/Ap and remain [ScriptIgnore] in JSON");

        // 16b. Log telemetry [DC_SUP_REM] parsing & exact per-call charge deduction
        string fakeLog = Path.Combine(tmpWork, "p1_log.lst");
        File.WriteAllText(fakeLog,
            "INFO something\r\n" +
            "[DC_REPORT] DAY=3 RESULT=WIN MODE=ATTACK\r\n" +
            "[DC_SUP_REM] 2 1 0\r\n", Encoding.UTF8);
        LogReportInfo parsedLog = ReserveSavParser.ReadLatestLogReport(fakeLog);
        Assert(parsedLog != null && parsedLog.HasSupportTelemetry &&
               parsedLog.RemainingMortarCalls == 2 && parsedLog.RemainingArtilleryCalls == 1 && parsedLog.RemainingAirCalls == 0,
            "ReserveSavParser parses [DC_SUP_REM] remaining support call counts accurately");

        CampaignState supSt = new CampaignState { CurrentDay = 3, CurrentMode = "ATTACK", PlayerFactionId = "RUS", EnemyFactionId = "GER" };
        supSt.Supports.Add(new SupportSlot { TechId = "rus_sup_82m", Preset = "Art_82mm_mod_1941_HE", Charges = 2, MaxCharges = 3 });
        supSt.Supports.Add(new SupportSlot { TechId = "rus_sup_122h", Preset = "Art_Support_Rus_122mm_M_30_HE_8units_5calls", Charges = 2, MaxCharges = 3 });
        supSt.Supports.Add(new SupportSlot { TechId = "rus_sup_il2", Preset = "BattlePlane_Rus_Il_2_1941_late_8xRS_132_40xAO_10_2units", Charges = 2, MaxCharges = 3 });
        AfterActionReport supReport = new AfterActionReport
        {
            Day = 3, Mode = "ATTACK", Victory = true,
            HasSupportTelemetry = true,
            RemainingMortarCalls = 2,     // 0 used -> stays 2!
            RemainingArtilleryCalls = 1,  // 1 used -> drops to 1!
            RemainingAirCalls = 0         // 2 used -> drops to 0!
        };
        BattleResultSync.ApplyAfterAction(supSt, engine, supReport, gameRoot, false);
        Assert(supSt.Supports[0].Charges == 2 && supSt.Supports[1].Charges == 1 && supSt.Supports[2].Charges == 0,
            "Precise support telemetry deducts exact calls spent (unused mortar=2, used arty=1, spent air=0)");

        // 16c. TriggerScriptPatcher injects [DC_SUP_REM] & MissionAssembler cleans stale captured overrides + deduplicates backups
        string fakeRoot = Path.Combine(tmpWork, "fake_p1_clean");
        string mapFolder = "Kursk_Map_01_rus";
        string fakeGen = Path.Combine(Path.Combine(fakeRoot, "Generator"), mapFolder);
        string fakeCampGen = Path.Combine(Path.Combine(fakeRoot, "Generator"), "CAMPAIGNS");
        Directory.CreateDirectory(fakeGen);
        Directory.CreateDirectory(fakeCampGen);
        CopyDir(Path.Combine(Path.Combine(gameRoot, "Generator"), mapFolder), fakeGen);
        File.Copy(Path.Combine(Path.Combine(Path.Combine(gameRoot, "Generator"), "CAMPAIGNS"), "trigger_attack.ini"), Path.Combine(fakeCampGen, "trigger_attack.ini"));

        string staleUnitFile = Path.Combine(fakeRoot, Path.Combine("mods", Path.Combine(MissionAssembler.ModName, Path.Combine("Data", Path.Combine("Units", Path.Combine("tanks", "stale.ini"))))));
        string staleSkinFile = Path.Combine(fakeRoot, Path.Combine("mods", Path.Combine(MissionAssembler.ModName, Path.Combine("3dobj", "stale_skin.ini"))));
        Directory.CreateDirectory(Path.GetDirectoryName(staleUnitFile));
        Directory.CreateDirectory(Path.GetDirectoryName(staleSkinFile));
        File.WriteAllText(staleUnitFile, "stale");
        File.WriteAllText(staleSkinFile, "stale");

        string bkDir = Path.Combine(tmpWork, "p1_backups");
        MissionAssembler asm = new MissionAssembler(fakeRoot, bkDir);
        CampaignState mSt = new CampaignState { CurrentDay = 1, CurrentMode = "ATTACK", PlayerFactionId = "RUS", EnemyFactionId = "GER", CurrentMapId = mapFolder };
        mSt.Roster.Add(new RosterUnit { Id = "DC_U0001", FullName = "tanks/rus/t_34_85", Classification = "Tanks", Country = "rus", Deployed = true, Status = "Active", CurrentCrew = 4, MaxCrew = 4 });
        AiForcePlan mPlan = new AiForcePlan { DoctrineName = "Balanced" };
        mPlan.Units.Add(new AiUnitSpec { FullName = "detachment/ger/infantry_detachment", Classification = "Detachment", CrewLevel = "regular", Cost = 25 });
        MapEntryDef mDef = new MapEntryDef { Id = mapFolder, NameZh = "切尔卡斯科耶南郊", GeneratorFolder = mapFolder, MapName = mapFolder.ToLowerInvariant() };

        MissionBuildResult r1 = asm.BuildMission(mSt, engine, mDef, mPlan, true);
        string trigText = File.ReadAllText(Path.Combine(r1.MissionDir, "trigger.ini"), Encoding.GetEncoding(1251));
        Assert(trigText.Contains("[DC_SUP_REM]") && trigText.Contains("GetNumSupportCalls(ARMY, 1, MORTAR)"),
            "Generated trigger.ini includes [DC_SUP_REM] GetNumSupportCalls telemetry hook");
        Assert(!File.Exists(staleUnitFile) && !File.Exists(staleSkinFile),
            "MissionAssembler cleans stale captured-unit Data\\Units and 3dobj overrides before build");

        int bkBefore = Directory.Exists(bkDir) ? Directory.GetDirectories(bkDir).Length : 0;
        asm.BuildMission(mSt, engine, mDef, mPlan, true); // Identical second build should not create duplicate backups!
        int bkAfter = Directory.Exists(bkDir) ? Directory.GetDirectories(bkDir).Length : 0;
        Assert(bkAfter == bkBefore,
            string.Format("MissionAssembler deduplicates unchanged loadorder.txt & anchor campaign.xml backups (sessions: {0} -> {1})", bkBefore, bkAfter));

        // 16d. EN locale switches CrewReferenceData ranks/awards, OutcomeLabel, UnitClassLabel, and TechNodeDisplayName
        string appRoot = Loc.ResolveDefaultAppRoot();
        string prevLang = Loc.CurrentLanguage;
        try
        {
            Loc.Load(appRoot, "en");
            CrewReferenceData enCrew = CrewReferenceData.Load(gameRoot);
            UnitCatalog enCat = UnitCatalog.Load(gameRoot, string.Empty);
            TechNodeDef t34Node = engine.PlayerFaction.TechTree.Find(n => n.Id == "rus_mt_t34_41");
            string enAward = enCrew.FormatAwardZh(24);
            string enRank = enCrew.FormatRankZh("rus", "starshiy_leitenant", 8);
            string enNodeName = Loc.TechNodeDisplayName(t34Node, enCat);
            Assert(Loc.OutcomeLabel("Lost") == "Lost" &&
                   Loc.UnitClassLabel("Tanks") == "Tanks" &&
                   !string.IsNullOrEmpty(enAward) && enAward != "红星勋章" &&
                   !string.IsNullOrEmpty(enRank) && enRank != "中尉" &&
                   !string.IsNullOrEmpty(enNodeName) && enNodeName != t34Node.NameZh,
                string.Format("EN locale localizes ranks ({0}), awards ({1}), tech nodes ({2}), outcomes & shop filters", enRank, enAward, enNodeName));
        }
        finally
        {
            Loc.Load(appRoot, prevLang);
        }

        // 16e. ModManagerService (temp fake gameRoot only — never touches real game mods\)
        TestModManagerService(tmpWork);

        // 16f. AI Defense overflow infantry: MapCoverCatalog + cover/counterattack tactics + trigger hook
        TestAiDefenseOverflowTactics(gameRoot, tmpWork);

        // 16g. AI Tech-Tree Research Simulation (no year lock, strict DAG prereqs, no spoilers, legacy migration)
        TestAiTechResearchSimulation(gameRoot, tmpWork);
    }

    private static void TestAiTechResearchSimulation(string gameRoot, string tmpWork)
    {
        string appRoot = Loc.ResolveDefaultAppRoot();
        string realData = Path.Combine(appRoot, "Data");
        UnitCatalog cat = UnitCatalog.Load(gameRoot, string.Empty);
        FactionConfig ger = FactionData.LoadFaction(realData, "GER");
        Dictionary<string, TechNodeDef> gerById = new Dictionary<string, TechNodeDef>(StringComparer.OrdinalIgnoreCase);
        foreach (TechNodeDef n in ger.TechTree) gerById[n.Id] = n;

        // 1. Fresh Day 1 campaign starts from StarterTechIds and spawns ONLY unlocked units
        CampaignState st1 = new CampaignState
        {
            CurrentDay = 1, CurrentMode = "ATTACK", Difficulty = "Normal",
            PlayerFactionId = "RUS", EnemyFactionId = "GER", RandomSeed = 424242, CurrentEnemyDoctrine = "Balanced"
        };
        AiDirector.EnsureEnemyTechInitialized(st1, ger, cat);
        Assert(st1.EnemyUnlockedTechIds.Count >= ger.StarterTechIds.Count && st1.EnemyUnlockedTechIds.Count <= ger.StarterTechIds.Count + 3,
            string.Format("Day 1 AI initializes from starters + opening TP (unlocked={0}, focus={1})", st1.EnemyUnlockedTechIds.Count, st1.EnemyTechFocus));

        AiForcePlan day1Plan = AiDirector.BuildEnemyForce(st1, ger, cat, 800);
        HashSet<string> unlockedPaths1 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string tid in st1.EnemyUnlockedTechIds)
        {
            TechNodeDef n;
            if (gerById.TryGetValue(tid, out n) && !string.IsNullOrEmpty(n.UnitFullName))
                unlockedPaths1.Add(UnitCatalog.NormalizeFullName(n.UnitFullName));
        }
        bool allDay1Unlocked = day1Plan.Units.Count > 0;
        foreach (AiUnitSpec u in day1Plan.Units)
            if (!unlockedPaths1.Contains(u.FullName)) allDay1Unlocked = false;
        Assert(allDay1Unlocked, "Day 1 AI battlegroup strictly uses researched EnemyUnlockedTechIds only");

        // 2. Verify NO historical year lock: manually unlock a late-war node on Day 1 and confirm AI can field it
        TechNodeDef lateNode = null;
        foreach (TechNodeDef n in ger.TechTree)
        {
            if (!string.Equals(n.NodeKind, "Unit", StringComparison.OrdinalIgnoreCase)) continue;
            UnitCatalogEntry info = cat.Find(n.UnitFullName);
            if (info != null && info.StartYear >= 1944 && !st1.EnemyUnlockedTechIds.Contains(n.Id))
            {
                lateNode = n;
                break;
            }
        }
        if (lateNode != null)
        {
            CampaignState stNoYear = new CampaignState
            {
                CurrentDay = 1, CurrentMode = "ATTACK", Difficulty = "Normal",
                PlayerFactionId = "RUS", EnemyFactionId = "GER", RandomSeed = 1001, CurrentEnemyDoctrine = "Armor"
            };
            stNoYear.EnemyUnlockedTechIds.Add(lateNode.Id);
            AiForcePlan latePlan = AiDirector.BuildEnemyForce(stNoYear, ger, cat, 1200);
            string latePath = UnitCatalog.NormalizeFullName(lateNode.UnitFullName);
            bool fieldedLate = false;
            foreach (AiUnitSpec u in latePlan.Units)
                if (string.Equals(u.FullName, latePath, StringComparison.OrdinalIgnoreCase)) fieldedLate = true;
            Assert(fieldedLate, "AI has no historical year lock (Day 1 fields researched 1944+ unit: " + lateNode.Id + ")");
        }

        // 3. Simulate 25 battles and verify strict DAG prerequisite compliance + multi-tier climbing
        int maxTierReached = 0;
        bool dagValid = true;
        for (int day = 1; day <= 25; day++)
        {
            st1.CurrentDay = day;
            AiDirector.AdvanceEnemyResearchAfterBattle(st1, ger, cat, true);
            HashSet<string> curSet = new HashSet<string>(st1.EnemyUnlockedTechIds, StringComparer.OrdinalIgnoreCase);
            foreach (string tid in st1.EnemyUnlockedTechIds)
            {
                TechNodeDef n;
                if (!gerById.TryGetValue(tid, out n)) { dagValid = false; continue; }
                if (n.Tier > maxTierReached) maxTierReached = n.Tier;
                if (n.Prerequisites != null)
                {
                    foreach (string pre in n.Prerequisites)
                        if (!curSet.Contains(pre)) dagValid = false;
                }
            }
        }
        Assert(dagValid && st1.EnemyUnlockedTechIds.Count >= 22 && maxTierReached >= 5,
            string.Format("25-day AI research climbs DAG strictly (unlocked={0}/83, maxTier={1}, remTp={2}, pending={3})",
                st1.EnemyUnlockedTechIds.Count, maxTierReached, st1.EnemyTp, st1.EnemyPendingTechId));

        // 4. Legacy Day 27 save migration auto-simulates AI tech progress cleanly
        CampaignState legacy = new CampaignState
        {
            CurrentDay = 27, CurrentMode = "ATTACK", Difficulty = "Normal",
            PlayerFactionId = "RUS", EnemyFactionId = "GER", RandomSeed = 998877, CurrentEnemyDoctrine = "Balanced"
        };
        bool migrated = AiDirector.EnsureEnemyTechInitialized(legacy, ger, cat);
        Assert(migrated && legacy.EnemyUnlockedTechIds.Count >= 24,
            string.Format("Legacy Day 27 save auto-migrates AI tech tree (unlocked={0}, focus={1})",
                legacy.EnemyUnlockedTechIds.Count, legacy.EnemyTechFocus));
    }

    private static void TestAiDefenseOverflowTactics(string gameRoot, string tmpWork)
    {
        List<MapCoverPoint> covers = MapCoverCatalog.Load(gameRoot, "kursk_map_07");
        int fortCount = 0;
        int bldgCount = 0;
        foreach (MapCoverPoint c in covers)
        {
            if (c.Kind == CoverKind.Fortification) fortCount++;
            else bldgCount++;
        }
        Assert(fortCount > 50 && bldgCount > 20,
            string.Format("MapCoverCatalog loaded kursk_map_07 actors.static cover (forts={0}, bldgs={1})", fortCount, bldgCount));

        // Load real Kursk_Map_07 defend_large / attack_large templates
        string genDir = Path.Combine(Path.Combine(gameRoot, "Generator"), "Kursk_Map_07");
        XmlDocument pTpl = new XmlDocument { XmlResolver = null };
        pTpl.Load(Path.Combine(genDir, "attack_large.xml"));
        XmlDocument eTpl = new XmlDocument { XmlResolver = null };
        eTpl.Load(Path.Combine(genDir, "defend_large.xml"));

        RectBounds playerArea = SpawnLayoutSolver.ExtractRect(pTpl, "DispositionRect_01");
        RectBounds enemyArea = SpawnLayoutSolver.ExtractRect(eTpl, "DispositionRect_01");
        RectBounds territory = SpawnLayoutSolver.ParseTerritoryBounds(pTpl.SelectSingleNode("/mission/common/Territory").InnerText);
        List<PlaceholderSlot> enemySlots = SpawnLayoutSolver.ExtractPlaceholders(eTpl);
        SpawnLayoutSolver.FilterEnemyPlaceholders(enemySlots, territory, playerArea, 305f);

        // Build AI force with 9 infantry (6 overflow past Kursk_Map_07's 3 DETACHMENT slots) + 5 tanks + 2 guns
        List<AiUnitSpec> aiUnits = new List<AiUnitSpec>();
        for (int i = 0; i < 9; i++)
            aiUnits.Add(new AiUnitSpec { FullName = "detachment/ger/infantry_detachment", Classification = "Detachment", CrewLevel = "regular", Cost = 25 });
        for (int i = 0; i < 5; i++)
            aiUnits.Add(new AiUnitSpec { FullName = "tanks/ger/pz_ivh", Classification = "Tanks", CrewLevel = "regular", Cost = 250 });
        for (int i = 0; i < 2; i++)
            aiUnits.Add(new AiUnitSpec { FullName = "artillery/ger/pak_40", Classification = "Artillery", CrewLevel = "regular", Cost = 100 });

        EnemyDeploymentPlan plan = SpawnLayoutSolver.AssignEnemySlotsWithTactics(
            aiUnits, enemySlots, playerArea, enemyArea, territory, covers, true, 12345);

        Assert(plan.CoverAssignedInfantryCount >= 2 &&
               plan.CounterAttackInfantryIndices.Count >= 2 &&
               plan.CounterAttackArmorIndices.Count >= 1 &&
               plan.CounterAttackArmorIndices.Count < 5,
            string.Format("AI defense splits 6 overflow squads: cover={0}, counterattackInf={1}, counterattackArmor={2}/5",
                plan.CoverAssignedInfantryCount, plan.CounterAttackInfantryIndices.Count, plan.CounterAttackArmorIndices.Count));

        // Verify no gun placeholder was stolen by overflow infantry, all squads >= 305m from player,
        // and each counterattack infantry squad starts paired near one of the counterattack tanks.
        bool allSafeGap = true;
        bool caPairedNearArmor = true;
        for (int i = 0; i < aiUnits.Count; i++)
        {
            PlaceholderSlot s = plan.Slots[i];
            if (s == null || SpawnLayoutSolver.DistanceToRect(s.X, s.Y, playerArea) < 304f)
                allSafeGap = false;
        }
        foreach (int infIdx in plan.CounterAttackInfantryIndices)
        {
            PlaceholderSlot infS = plan.Slots[infIdx];
            float best = float.MaxValue;
            foreach (int aIdx in plan.CounterAttackArmorIndices)
            {
                PlaceholderSlot aS = plan.Slots[aIdx];
                float d = (float)Math.Sqrt((infS.X - aS.X) * (infS.X - aS.X) + (infS.Y - aS.Y) * (infS.Y - aS.Y));
                if (d < best) best = d;
            }
            if (best > 40f) caPairedNearArmor = false;
        }
        Assert(allSafeGap && caPairedNearArmor,
            "All defending AI units keep >=305m gap and counterattack infantry spawns paired beside escort armor");

        // Verify TriggerScriptPatcher emits [_DC_EarlyCounterAttack] referencing exact AI_GRP_XX names
        string trigOut = Path.Combine(tmpWork, "dc_ca_trigger.ini");
        CampaignState st = new CampaignState { CurrentDay = 27, CurrentMode = "ATTACK" };
        List<string> caInfGrps = new List<string> { "AI_GRP_07", "AI_GRP_08" };
        List<string> caArmGrps = new List<string> { "AI_GRP_10", "AI_GRP_12" };
        TriggerScriptPatcher.BuildTriggerIni(gameRoot, st, true, trigOut, null, caInfGrps, caArmGrps);
        string trigText = File.ReadAllText(trigOut, Encoding.GetEncoding(1251));
        Assert(trigText.Contains("RunTrigger(\"_DC_EarlyCounterAttack\")") &&
               trigText.Contains("[_DC_EarlyCounterAttack]") &&
               trigText.Contains("ActionMode(GROUP, \"AI_GRP_07\", SHORT_RUSH)") &&
               trigText.Contains("RunCommand(GROUP, \"AI_GRP_07\", ATTACK, RECT, @dc_ca_rect)") &&
               trigText.Contains("RunCommand(GROUP, \"AI_GRP_10\", ATTACK, RECT, @dc_ca_rect)") &&
               trigText.Contains("DispositionRect_01") &&
               trigText.Contains("IF(@@dc_battle_won = 1) THEN") &&
               trigText.Contains("SET @retreat_rect = \"DC_EnemyRetreatRect\"") &&
               trigText.Contains("ChangeFogOfWar(DISABLE)") &&
               trigText.Contains("RunTrigger(\"_DC_WinRout\")") &&
               trigText.Contains("[_DC_WinRout]") &&
               trigText.Contains("BROKEN_ENGINE, NOT_EMPTY, AND_TANK, AND_SPG, AND_ARMOREDCAR") &&
               trigText.Contains("RunCommand(GROUP, \"_dc_win_immob\", OUT_CREW, ALL)") &&
               trigText.Contains("RunCommand(GROUP, \"_dc_win_empl\", OUT_CREW, ALL)") &&
               trigText.Contains("RunCommand(GROUP, \"_dc_win_mob\", MOVE, RECT, \"DC_EnemyRetreatRect\")"),
            "TriggerScriptPatcher ATTACK emits MOVE vehicle retreat + BROKEN_ENGINE bailout + emplaced OUT_CREW + FogOfWar disable");

        // Verify DEFENSE trigger emits [_DC_WinRout] with reverse RETREAT, BROKEN_ENGINE bailout, motorized AA, and emplaced stay-in-place
        string defTrigPath = Path.Combine(tmpWork, "test_def_rout_trigger.ini");
        CampaignState defSt = new CampaignState { CurrentDay = 12, CurrentMode = "DEFENSE" };
        TriggerScriptPatcher.BuildTriggerIni(
            gameRoot, defSt, false, defTrigPath, null, null, null,
            new List<string> { "AI_GRP_09" },
            new List<string> { "AI_GRP_10" });
        string defTrigText = File.ReadAllText(defTrigPath, Encoding.GetEncoding(1251));
        Assert(defTrigText.Contains("SET @retreat_rect = \"DC_EnemyRetreatRect\"") &&
               defTrigText.Contains("RunTrigger(\"_DC_WinRout\")") &&
               defTrigText.Contains("[_DC_WinRout]") &&
               defTrigText.Contains("BROKEN_ENGINE, NOT_EMPTY, AND_TANK, AND_SPG, AND_ARMOREDCAR") &&
               defTrigText.Contains("GROUP, \"AI_GRP_09\", ALL, 10, BROKEN_ENGINE, NOT_EMPTY") &&
               defTrigText.Contains("GROUP, \"AI_GRP_09\", ALL, 10, OK_ENGINE, NOT_EMPTY") &&
               defTrigText.Contains("RunCommand(GROUP, \"_dc_win_mob\", RETREAT, RECT, \"DC_EnemyRetreatRect\")") &&
               !defTrigText.Contains("RunCommand(GROUP, \"_dc_win_mob\", MOVE,") &&
               !defTrigText.Contains("RunCommand(GROUP, \"_dc_win_empl\", OUT_CREW") &&
               !defTrigText.Contains("RunCommand(ARMY, 2, RETREAT, RECT, \"DC_EnemyRetreatRect\")"),
            "TriggerScriptPatcher DEFENSE emits reverse RETREAT + BROKEN_ENGINE bailout + motorized AA + emplaced stay-in-place");

        // Verify tow_AA_gun vs motorized_AA_gun split across CampaignEngine, BattleResultSync, and AiDirector
        Assert(CampaignEngine.InferTagFromPath("flak/ger/flak_1_38", 25) == "tow_AA_gun" &&
               CampaignEngine.InferTagFromPath("flak/rus/37mm_61_k", 30) == "tow_AA_gun" &&
               CampaignEngine.InferTagFromPath("flak/ger/sdkfz_7_1", 50) == "motorized_AA_gun" &&
               CampaignEngine.InferTagFromPath("flak/ger/flakpanzer_38t_l_(gepard)", 70) == "motorized_AA_gun" &&
               CampaignEngine.InferTagFromPath("flak/rus/zis_5_37mm_61_k", 35) == "motorized_AA_gun" &&
               BattleResultSync.IsVehicleUnit("Flak", "flak/ger/sdkfz_7_1") &&
               !BattleResultSync.IsEmplacedWeaponUnit("Flak", "flak/ger/sdkfz_7_1") &&
               BattleResultSync.IsEmplacedWeaponUnit("Flak", "flak/ger/flak_1_38") &&
               !BattleResultSync.IsVehicleUnit("Flak", "flak/ger/flak_1_38"),
            "AA split distinguishes tow_AA_gun (emplaced) vs motorized_AA_gun (vehicle)");

        // Verify MissionAssembler places DC_EnemyRetreatRect behind the enemy in BOTH Attack and Defense
        string fakeRoot = Path.Combine(tmpWork, "fake_retreat_rect");
        string fakeGen = Path.Combine(Path.Combine(fakeRoot, "Generator"), "Kursk_Map_07");
        string fakeCamp = Path.Combine(Path.Combine(fakeRoot, "Generator"), "CAMPAIGNS");
        Directory.CreateDirectory(fakeGen);
        Directory.CreateDirectory(fakeCamp);
        CopyDir(genDir, fakeGen);
        File.Copy(Path.Combine(Path.Combine(Path.Combine(gameRoot, "Generator"), "CAMPAIGNS"), "trigger_attack.ini"), Path.Combine(fakeCamp, "trigger_attack.ini"));
        File.Copy(Path.Combine(Path.Combine(Path.Combine(gameRoot, "Generator"), "CAMPAIGNS"), "trigger_defend.ini"), Path.Combine(fakeCamp, "trigger_defend.ini"));
        MissionAssembler rAsm = new MissionAssembler(fakeRoot, Path.Combine(tmpWork, "fake_retreat_bk"));
        UnitCatalog cat = UnitCatalog.Load(gameRoot, string.Empty);
        string dataDir = Path.Combine(tmpWork, "Data");
        FactionConfig rusF = FactionData.LoadFaction(dataDir, "RUS");
        FactionConfig gerF = FactionData.LoadFaction(dataDir, "GER");
        TheaterConfig thC = FactionData.LoadTheater(dataDir, "eastern_front");
        CampaignEngine eng = new CampaignEngine(cat, rusF, gerF, thC);
        CampaignState rSt = new CampaignState { CurrentDay = 27, CurrentMode = "ATTACK", PlayerFactionId = "RUS", EnemyFactionId = "GER", CurrentMapId = "Kursk_Map_07" };
        rSt.Roster.Add(new RosterUnit { Id = "DC_U0001", FullName = "tanks/rus/t_34_85", Classification = "Tanks", Country = "rus", Deployed = true, Status = "Active", CurrentCrew = 4, MaxCrew = 4 });
        AiForcePlan rPlan = new AiForcePlan { DoctrineName = "Balanced" };
        rPlan.Units.Add(new AiUnitSpec { FullName = "detachment/ger/infantry_detachment", Classification = "Detachment", CrewLevel = "regular", Cost = 25 });
        rPlan.Units.Add(new AiUnitSpec { FullName = "flak/ger/sdkfz_7_1", Classification = "Flak", CrewLevel = "regular", Cost = 50 });
        MapEntryDef rMap = new MapEntryDef { Id = "Kursk_Map_07", NameZh = "韦尔霍佩尼耶南", GeneratorFolder = "Kursk_Map_07", MapName = "kursk_map_07" };
        MissionBuildResult rRes = rAsm.BuildMission(rSt, eng, rMap, rPlan, false);
        XmlDocument outMission = new XmlDocument { XmlResolver = null };
        outMission.Load(rRes.MissionXmlPath);
        RectBounds outPlayer = SpawnLayoutSolver.ExtractRect(outMission, "DispositionRect_01");
        RectBounds outEnemyDef = SpawnLayoutSolver.ExtractRect(outMission, "RectDefend");
        RectBounds dcRet = SpawnLayoutSolver.ExtractRect(outMission, "DC_EnemyRetreatRect");
        float pcx = outPlayer.X + outPlayer.W * 0.5f;
        float pcy = outPlayer.Y + outPlayer.H * 0.5f;
        float ecx = outEnemyDef.X + outEnemyDef.W * 0.5f;
        float ecy = outEnemyDef.Y + outEnemyDef.H * 0.5f;
        float rcx = dcRet != null ? dcRet.X + dcRet.W * 0.5f : 0f;
        float rcy = dcRet != null ? dcRet.Y + dcRet.H * 0.5f : 0f;
        float dEnemy = (float)Math.Sqrt((ecx - pcx) * (ecx - pcx) + (ecy - pcy) * (ecy - pcy));
        float dRet = (float)Math.Sqrt((rcx - pcx) * (rcx - pcx) + (rcy - pcy) * (rcy - pcy));
        Assert(dcRet != null && dRet > dEnemy,
            string.Format("DC_EnemyRetreatRect placed behind defender line (player->enemy={0:0}m, player->retreat={1:0}m)", dEnemy, dRet));

        // Defense mode: DC_EnemyRetreatRect also emitted & motorized AA wired into trigger
        CampaignState rDefSt = new CampaignState { CurrentDay = 28, CurrentMode = "DEFENSE", PlayerFactionId = "RUS", EnemyFactionId = "GER", CurrentMapId = "Kursk_Map_07" };
        rDefSt.Roster.Add(new RosterUnit { Id = "DC_U0001", FullName = "tanks/rus/t_34_85", Classification = "Tanks", Country = "rus", Deployed = true, Status = "Active", CurrentCrew = 4, MaxCrew = 4 });
        MissionBuildResult rDefRes = rAsm.BuildMission(rDefSt, eng, rMap, rPlan, false);
        XmlDocument outDefMission = new XmlDocument { XmlResolver = null };
        outDefMission.Load(rDefRes.MissionXmlPath);
        RectBounds dcDefRet = SpawnLayoutSolver.ExtractRect(outDefMission, "DC_EnemyRetreatRect");
        string builtDefTrig = File.ReadAllText(Path.Combine(rDefRes.MissionDir, "trigger.ini"), Encoding.GetEncoding(1251));
        Assert(dcDefRet != null && builtDefTrig.Contains("[_DC_WinRout]") && builtDefTrig.Contains("AI_GRP_02"),
            "DEFENSE MissionAssembler emits DC_EnemyRetreatRect and routes motorized AA group AI_GRP_02 in [_DC_WinRout]");
    }

    private static void TestModManagerService(string tmpWork)
    {
        string mmRoot = Path.Combine(tmpWork, "fake_mod_mgr");
        string mmBk = Path.Combine(tmpWork, "fake_mod_mgr_backups");
        string modsDir = Path.Combine(mmRoot, "mods");
        string disabledDir = Path.Combine(mmRoot, "mods_disabled");
        string dcModDir = Path.Combine(modsDir, MissionAssembler.ModName);
        string dcModCampXml = Path.Combine(Path.Combine(Path.Combine(dcModDir, "Missions"), MissionAssembler.CampaignSid), "campaign.xml");
        string anchorDir = Path.Combine(Path.Combine(mmRoot, "Missions"), MissionAssembler.CampaignSid);
        string anchorXml = Path.Combine(anchorDir, "campaign.xml");
        string userModA = Path.Combine(modsDir, "AlphaMod");
        string userModB = Path.Combine(disabledDir, "BetaMod");
        string loadOrder = Path.Combine(modsDir, "loadorder.txt");

        Directory.CreateDirectory(Path.GetDirectoryName(dcModCampXml));
        Directory.CreateDirectory(anchorDir);
        Directory.CreateDirectory(userModA);
        Directory.CreateDirectory(userModB);
        File.WriteAllText(dcModCampXml, "<Campaign />", Encoding.UTF8);
        File.WriteAllText(anchorXml, "<Campaign />", Encoding.UTF8);
        File.WriteAllText(Path.Combine(userModA, "a.txt"), "A", Encoding.UTF8);
        File.WriteAllText(Path.Combine(userModB, "b.txt"), "B", Encoding.UTF8);
        File.WriteAllText(loadOrder, MissionAssembler.ModName + "\r\nAlphaMod\r\n", new UTF8Encoding(false));

        List<ModEntry> listed = ModManagerService.ListMods(mmRoot);
        Assert(listed.Count == 3 &&
               listed[0].Name == MissionAssembler.ModName && listed[0].Enabled &&
               listed[1].Name == "AlphaMod" && listed[1].Enabled &&
               listed[2].Name == "BetaMod" && !listed[2].Enabled,
            "ModManagerService.ListMods orders enabled mods by loadorder.txt and lists mods_disabled\\ unchecked");

        // Reorder AlphaMod above ToW_DynamicConquest, disable ToW_DynamicConquest, enable BetaMod
        List<ModEntry> plan = new List<ModEntry>
        {
            new ModEntry { Name = "AlphaMod", Enabled = true, WasEnabled = true },
            new ModEntry { Name = "BetaMod", Enabled = true, WasEnabled = false },
            new ModEntry { Name = MissionAssembler.ModName, Enabled = false, WasEnabled = true }
        };
        string msg;
        Assert(ModManagerService.ApplyModChanges(mmRoot, mmBk, plan, out msg), "ModManagerService.ApplyModChanges succeeds: " + msg);
        List<string> orderAfter = ModManagerService.ReadLoadOrderEntries(loadOrder);
        Assert(orderAfter.Count == 2 && orderAfter[0] == "AlphaMod" && orderAfter[1] == "BetaMod" &&
               Directory.Exists(Path.Combine(modsDir, "BetaMod")) &&
               Directory.Exists(Path.Combine(disabledDir, MissionAssembler.ModName)) &&
               !Directory.Exists(anchorDir),
            "ModManagerService moves disabled mod to mods_disabled\\, enables BetaMod, removes DC anchor, and writes exact loadorder.txt");

        // Re-enable ToW_DynamicConquest -> restores anchor campaign.xml and moves back to mods\
        List<ModEntry> plan2 = new List<ModEntry>
        {
            new ModEntry { Name = MissionAssembler.ModName, Enabled = true, WasEnabled = false },
            new ModEntry { Name = "AlphaMod", Enabled = true, WasEnabled = true },
            new ModEntry { Name = "BetaMod", Enabled = true, WasEnabled = true }
        };
        Assert(ModManagerService.ApplyModChanges(mmRoot, mmBk, plan2, out msg) &&
               Directory.Exists(dcModDir) &&
               File.Exists(anchorXml) &&
               ModManagerService.ReadLoadOrderEntries(loadOrder)[0] == MissionAssembler.ModName,
            "ModManagerService re-enabling ToW_DynamicConquest restores mods\\ folder, loadorder.txt top, and Missions\\DC_CONQUEST\\campaign.xml");
    }

    private static void TestPortabilityFeatures(string gameRoot, string tmpWork)
    {
        // 17a. Game root validation
        string emptyDir = Path.Combine(tmpWork, "not_a_game");
        Directory.CreateDirectory(emptyDir);
        Assert(AppEnvironment.IsValidGameRoot(gameRoot) && !AppEnvironment.IsValidGameRoot(emptyDir),
            "AppEnvironment.IsValidGameRoot accepts real game root and rejects empty folder");

        // 17b. Steam libraryfolders.vdf parsing (both modern "path" and legacy numeric formats)
        string sampleVdf =
            "\"libraryfolders\"\r\n{\r\n" +
            "  \"0\"\r\n  {\r\n    \"path\" \"C:\\\\Program Files (x86)\\\\Steam\"\r\n  }\r\n" +
            "  \"1\"\r\n  {\r\n    \"path\" \"F:\\\\SteamLibrary\"\r\n  }\r\n" +
            "  \"2\" \"G:\\\\Games\\\\Steam\"\r\n}\r\n";
        List<string> libs = AppEnvironment.ParseLibraryFoldersVdf(sampleVdf);
        Assert(libs.Count == 3 &&
               libs[0] == @"C:\Program Files (x86)\Steam" &&
               libs[1] == @"F:\SteamLibrary" &&
               libs[2] == @"G:\Games\Steam",
            "AppEnvironment.ParseLibraryFoldersVdf parses modern and legacy VDF formats accurately");

        // 17c. Writable user data root keeps portable appRoot
        string writableApp = Path.Combine(tmpWork, "portable_app");
        Directory.CreateDirectory(writableApp);
        string resolvedData = AppEnvironment.ResolveUserDataRoot(writableApp);
        Assert(string.Equals(resolvedData, writableApp, StringComparison.OrdinalIgnoreCase),
            "AppEnvironment.ResolveUserDataRoot keeps writable appRoot in portable mode");

        // 17d. Write permission check & Workshop mod discovery + Local > Workshop > Vanilla priority
        string steamApps = Path.Combine(tmpWork, "steamapps");
        string fakeGame = Path.Combine(Path.Combine(steamApps, "common"), "ToWTest");
        string fakeLocalMod = Path.Combine(Path.Combine(fakeGame, "mods"), "LocalOverride");
        string fakeWorkshopMod = Path.Combine(Path.Combine(Path.Combine(Path.Combine(steamApps, "workshop"), "content"), "2097940"), "3000001");
        string relParts = "Data/Units/tanks/rus/ws_tank/parts.ini";
        string relWsOnly = "Data/Units/tanks/rus/ws_only/parts.ini";

        Directory.CreateDirectory(Path.Combine(fakeGame, "Missions"));
        Directory.CreateDirectory(Path.Combine(fakeGame, "mods"));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(fakeGame, relParts.Replace('/', Path.DirectorySeparatorChar))));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(fakeLocalMod, relParts.Replace('/', Path.DirectorySeparatorChar))));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(fakeWorkshopMod, relParts.Replace('/', Path.DirectorySeparatorChar))));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(fakeWorkshopMod, relWsOnly.Replace('/', Path.DirectorySeparatorChar))));

        string writeErr;
        Assert(AppEnvironment.CanWriteToGameRoot(fakeGame, out writeErr),
            "AppEnvironment.CanWriteToGameRoot returns true for writable mods\\ and Missions\\");

        string vanillaFile = Path.Combine(fakeGame, relParts.Replace('/', Path.DirectorySeparatorChar));
        string localFile = Path.Combine(fakeLocalMod, relParts.Replace('/', Path.DirectorySeparatorChar));
        string wsFile = Path.Combine(fakeWorkshopMod, relParts.Replace('/', Path.DirectorySeparatorChar));
        string wsOnlyFile = Path.Combine(fakeWorkshopMod, relWsOnly.Replace('/', Path.DirectorySeparatorChar));
        File.WriteAllText(vanillaFile, "vanilla");
        File.WriteAllText(localFile, "local");
        File.WriteAllText(wsFile, "workshop");
        File.WriteAllText(wsOnlyFile, "workshop_only");

        List<string> wsRoots = AppEnvironment.DiscoverWorkshopModRoots(fakeGame);
        Assert(wsRoots.Exists(r => string.Equals(r, fakeWorkshopMod, StringComparison.OrdinalIgnoreCase)),
            "AppEnvironment.DiscoverWorkshopModRoots finds steamapps\\workshop\\content\\2097940\\3000001");

        string pickedShared = ModAssetResolver.ResolveReadPath(fakeGame, string.Empty, relParts);
        string pickedWsOnly = ModAssetResolver.ResolveReadPath(fakeGame, string.Empty, relWsOnly);
        string pickedExplicitWs = ModAssetResolver.ResolveReadPath(fakeGame, "workshop:3000001", relParts);
        Assert(string.Equals(pickedShared, localFile, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(pickedWsOnly, wsOnlyFile, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(pickedExplicitWs, wsFile, StringComparison.OrdinalIgnoreCase),
            "ModAssetResolver enforces Explicit workshop:<id> > Local Mod > Workshop Mod > Vanilla priority");

        // 17e. MapCoverCatalog overlay overload handles missing/mod paths cleanly
        List<MapCoverPoint> emptyCover = MapCoverCatalog.Load(fakeGame, "missing_map", "workshop:3000001");
        Assert(emptyCover != null && emptyCover.Count == 0,
            "MapCoverCatalog.Load(gameRoot, mapName, overlayModName) gracefully returns empty list when absent");

        // 17f. UiTheme.CreateFont returns valid Font instance
        using (System.Drawing.Font f = UiTheme.CreateFont(9f))
        {
            Assert(f != null && f.Size >= 8.9f && !string.IsNullOrEmpty(f.Name),
                "UiTheme.CreateFont returns valid fallback font (" + (f != null ? f.Name : "null") + ")");
        }
    }

    private static void TestBundledModAssets(string gameRoot, string tmpWork)
    {
        // Point BaseDirectory lookup via Loc appRoot? ModAssetResolver checks AppDomain.CurrentDomain.BaseDirectory
        // and Loc.ResolveDefaultAppRoot(); when running ToW_DcSelfTest.exe from %TEMP%, verify bundledRoot directly
        // and copy Data\ModAssets into a fake app dir next to the test runner or verify via UnitCatalog/MissionAssembler.
        string dcRoot = @"D:\AGY_WORKPLACE\ToW_Work\ToW_DynamicCampaign";
        string bundledSrc = Path.Combine(Path.Combine(dcRoot, "Data"), "ModAssets");
        Assert(Directory.Exists(bundledSrc), "Bundled Data\\ModAssets directory exists on disk");

        // Temporarily mirror Data\ModAssets next to test exe so ResolveBundledAssetsRoot() finds it automatically
        string testBaseModAssets = Path.Combine(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data"), "ModAssets");
        bool createdTempMirror = false;
        try
        {
            if (!Directory.Exists(testBaseModAssets))
            {
                CopyDirRecursive(bundledSrc, testBaseModAssets);
                createdTempMirror = true;
            }

            // Build a fake vanilla game root with ZERO external mods, real CP1251 human parts.ini & Local units.utf8
            string fakeGame = Path.Combine(tmpWork, "fake_bundled_game");
            string genSrc = Path.Combine(Path.Combine(gameRoot, "Generator"), "Kursk_Map_07");
            string fakeGen = Path.Combine(Path.Combine(fakeGame, "Generator"), "Kursk_Map_07");
            string fakeCamp = Path.Combine(Path.Combine(fakeGame, "Generator"), "CAMPAIGNS");
            Directory.CreateDirectory(fakeGen);
            Directory.CreateDirectory(fakeCamp);
            CopyDir(genSrc, fakeGen);
            File.Copy(Path.Combine(Path.Combine(Path.Combine(gameRoot, "Generator"), "CAMPAIGNS"), "trigger_attack.ini"), Path.Combine(fakeCamp, "trigger_attack.ini"));

            string[] humanRels = new[]
            {
                "Data/Units/Human/Rus/Infantry/parts.ini",
                "Data/Units/Human/Rus/Kursk1943_infantry/parts.ini",
                "Data/Units/Human/Ger/Infantry/parts.ini",
                "Data/Units/Human/Ger/Kursk1943_infantry/parts.ini",
                "Data/Units/Human/Ger/Norm_infantry/parts.ini"
            };
            foreach (string rel in humanRels)
            {
                string src = Path.Combine(gameRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                string dst = Path.Combine(fakeGame, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(src, dst, true);
            }
            foreach (string lang in new[] { "zh", "en" })
            {
                string rel = "Local/" + lang + "/units.utf8";
                string src = Path.Combine(gameRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                string dst = Path.Combine(fakeGame, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(src, dst, true);
            }

            // 1. UnitCatalog finds ALL 15 bundled squads + localized names on vanilla game root with zero external mods
            UnitCatalog cat = UnitCatalog.Load(fakeGame, string.Empty);
            string[] expectedSquads = new[]
            {
                "detachment/rus/rus_detachment_1941_04_01",
                "detachment/rus/rus_detachment_1941_12_01",
                "detachment/rus/rus_detachment_1942_12_01",
                "detachment/rus/rus_detachment_1943_05_01",
                "detachment/rus/rus_detachment_atr_1941_12",
                "detachment/rus/rus_detachment_smg_1942_02",
                "detachment/ger/ger_detachment_1941_02_01",
                "detachment/ger/ger_detachment_1941_02_02",
                "detachment/ger/ger_detachment_1943_05_01",
                "detachment/ger/ger_detachment_1943_07_02",
                "detachment/ger/ger_detachment_1944_05_01",
                "detachment/ger/ger_detachment_1944_11_01",
                "detachment/ger/ger_detachment_sturmpionier_1941",
                "detachment/ger/ger_detachment_stosstrupp_1941",
                "detachment/ger/ger_detachment_stalingrad_1942"
            };
            int foundCount = 0;
            foreach (string sq in expectedSquads)
            {
                UnitCatalogEntry e = cat.Find(sq);
                if (e != null) foundCount++;
            }
            UnitCatalogEntry atr = cat.Find("detachment/rus/rus_detachment_atr_1941_12");
            UnitCatalogEntry smg = cat.Find("detachment/rus/rus_detachment_smg_1942_02");
            Assert(foundCount == 15 && atr != null && atr.CrewSlots.Count == 7 && smg != null && smg.CrewSlots.Count == 10,
                string.Format("UnitCatalog loads all 15/15 bundled squads on clean vanilla install (found={0}, atr={1}m, smg={2}m)",
                    foundCount, atr != null ? atr.CrewSlots.Count : 0, smg != null ? smg.CrewSlots.Count : 0));

            // 2. MissionAssembler deploys all 15 detachments, merges all 5 Human parts.ini preserving CP1251 prefixes,
            //    merges Local\{zh,en}\units.utf8 preserving vanilla entries, and copies G41(W) & Rus_Solder_43_Winter fixes
            string dataDir = Path.Combine(dcRoot, "Data");
            FactionConfig rusF = FactionData.LoadFaction(dataDir, "RUS");
            FactionConfig gerF = FactionData.LoadFaction(dataDir, "GER");
            TheaterConfig thC = FactionData.LoadTheater(dataDir, "eastern_front");
            CampaignEngine eng = new CampaignEngine(cat, rusF, gerF, thC);
            MissionAssembler asm = new MissionAssembler(fakeGame, Path.Combine(tmpWork, "fake_bundled_bk"));
            CampaignState st = new CampaignState { CurrentDay = 1, CurrentMode = "ATTACK", PlayerFactionId = "RUS", EnemyFactionId = "GER", CurrentMapId = "Kursk_Map_07" };
            st.Roster.Add(new RosterUnit { Id = "DC_U0001", FullName = "detachment/rus/rus_detachment_atr_1941_12", Classification = "Detachment", Country = "rus", Deployed = true, Status = "Active", CurrentCrew = 7, MaxCrew = 7 });
            st.Roster.Add(new RosterUnit { Id = "DC_U0002", FullName = "detachment/rus/rus_detachment_smg_1942_02", Classification = "Detachment", Country = "rus", Deployed = true, Status = "Active", CurrentCrew = 10, MaxCrew = 10 });
            AiForcePlan plan = new AiForcePlan { DoctrineName = "Balanced" };
            plan.Units.Add(new AiUnitSpec { FullName = "detachment/ger/ger_detachment_1943_05_01", Classification = "Detachment", CrewLevel = "regular", Cost = 33 });
            MapEntryDef mapDef = new MapEntryDef { Id = "Kursk_Map_07", NameZh = "韦尔霍佩尼耶南", GeneratorFolder = "Kursk_Map_07", MapName = "kursk_map_07" };
            MissionBuildResult res = asm.BuildMission(st, eng, mapDef, plan, false);

            bool allPrefixesOk = true;
            foreach (string rel in humanRels)
            {
                byte[] vb = File.ReadAllBytes(Path.Combine(gameRoot, rel.Replace('/', Path.DirectorySeparatorChar)));
                byte[] mb = File.ReadAllBytes(Path.Combine(res.ModRoot, rel.Replace('/', Path.DirectorySeparatorChar)));
                if (mb.Length <= vb.Length) { allPrefixesOk = false; break; }
                for (int i = 0; i < vb.Length; i++) { if (vb[i] != mb[i]) { allPrefixesOk = false; break; } }
            }
            string rusInfMerged = File.ReadAllText(Path.Combine(res.ModRoot, @"Data\Units\Human\Rus\Infantry\parts.ini"), Encoding.GetEncoding(1251));
            string zhMerged = File.ReadAllText(Path.Combine(res.ModRoot, @"Local\zh\units.utf8"), Encoding.UTF8);
            string enMerged = File.ReadAllText(Path.Combine(res.ModRoot, @"Local\en\units.utf8"), Encoding.UTF8);
            bool g41Deployed = File.Exists(Path.Combine(res.ModRoot, @"Data\Items\Weapons\Ger\7_92mm_Walter_G41W\unit.ini"));
            bool winIconDeployed = File.Exists(Path.Combine(res.ModRoot, @"models\human\sk_0\rus\Rus_Solder_43_Winter\Rus_Solder_43_Winter.mat"));

            Assert(allPrefixesOk &&
                   rusInfMerged.Contains("[BackPackSet_R4112ATR_PTRS_Gunner]") &&
                   rusInfMerged.Contains("[BackPackSet_R4202SMG_DP27_TT]") &&
                   zhMerged.Contains("Detachment.Rus.rus_detachment_atr_1941_12") &&
                   zhMerged.Contains("Tanks.Rus.T_34_85") &&
                   enMerged.Contains("Detachment.Rus.rus_detachment_smg_1942_02") &&
                   g41Deployed && winIconDeployed,
                "MissionAssembler deploys all bundled squads, merges 5 CP1251 Human parts.ini + Local units.utf8, and includes G41(W)/winter fixes");
        }
        finally
        {
            if (createdTempMirror && Directory.Exists(testBaseModAssets))
            {
                try { Directory.Delete(testBaseModAssets, true); } catch { }
            }
        }
    }

    private static void CopyDirRecursive(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (string f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            string rel = f.Substring(src.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string target = Path.Combine(dst, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Copy(f, target, true);
        }
    }

    private static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (string f in Directory.GetFiles(src))
            File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
    }

    private static void Assert(bool cond, string label)
    {
        if (cond)
        {
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
        else
        {
            _failed++;
            Console.WriteLine("[FAIL] " + label);
        }
    }
}
