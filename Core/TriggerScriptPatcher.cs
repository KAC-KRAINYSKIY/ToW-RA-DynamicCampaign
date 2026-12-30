using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ToWRearmedEditor;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Builds CP1251-encoded ToW:RA trigger scripts from vanilla Generator\CAMPAIGNS\trigger_attack/defend.ini,
    /// injecting [DC_REPORT] outcome telemetry, [DC_SUP_REM] remaining support call telemetry,
    /// attack victory bugfixes, in-game RECON retreat watcher, and Day_Next auto-exit stub.
    /// </summary>
    public static class TriggerScriptPatcher
    {
        private static readonly Encoding Cp1251 = Encoding.GetEncoding(1251);

        private const string SupportRemainingPrintBlock =
            "SET @dc_sup_m = GetNumSupportCalls(ARMY, 1, MORTAR)\r\n" +
            "SET @dc_sup_a = GetNumSupportCalls(ARMY, 1, ARTILLERY)\r\n" +
            "SET @dc_sup_air = GetNumSupportCalls(ARMY, 1, BATTLEPLANE, FIGHTER, BOMBER)\r\n" +
            "PRINT(\"[DC_SUP_REM]\", @dc_sup_m, @dc_sup_a, @dc_sup_air)";

        public static void BuildTriggerIni(string gameRoot, CampaignState state, bool playerAttack, string dstPath, MissionBuildResult res)
        {
            BuildTriggerIni(gameRoot, state, playerAttack, dstPath, res, null, null, null, null);
        }

        public static void BuildTriggerIni(
            string gameRoot,
            CampaignState state,
            bool playerAttack,
            string dstPath,
            MissionBuildResult res,
            List<string> counterAttackInfantryGroups,
            List<string> counterAttackArmorGroups)
        {
            BuildTriggerIni(gameRoot, state, playerAttack, dstPath, res, counterAttackInfantryGroups, counterAttackArmorGroups, null, null);
        }

        public static void BuildTriggerIni(
            string gameRoot,
            CampaignState state,
            bool playerAttack,
            string dstPath,
            MissionBuildResult res,
            List<string> counterAttackInfantryGroups,
            List<string> counterAttackArmorGroups,
            List<string> enemyMotorizedAaGroups)
        {
            BuildTriggerIni(gameRoot, state, playerAttack, dstPath, res, counterAttackInfantryGroups, counterAttackArmorGroups, enemyMotorizedAaGroups, null);
        }

        public static void BuildTriggerIni(
            string gameRoot,
            CampaignState state,
            bool playerAttack,
            string dstPath,
            MissionBuildResult res,
            List<string> counterAttackInfantryGroups,
            List<string> counterAttackArmorGroups,
            List<string> enemyMotorizedAaGroups,
            List<string> enemyTowedFlakGroups)
        {
            BuildTriggerIni(
                gameRoot, state, playerAttack, dstPath, res,
                counterAttackInfantryGroups, counterAttackArmorGroups,
                enemyMotorizedAaGroups, enemyTowedFlakGroups, null);
        }

        public static void BuildTriggerIni(
            string gameRoot,
            CampaignState state,
            bool playerAttack,
            string dstPath,
            MissionBuildResult res,
            List<string> counterAttackInfantryGroups,
            List<string> counterAttackArmorGroups,
            List<string> enemyMotorizedAaGroups,
            List<string> enemyTowedFlakGroups,
            List<string> enemyHeavyGroups)
        {
            string srcName = playerAttack ? "trigger_attack.ini" : "trigger_defend.ini";
            string srcPath = Path.Combine(Path.Combine(Path.Combine(gameRoot, "Generator"), "CAMPAIGNS"), srcName);
            string text;
            if (File.Exists(srcPath))
            {
                text = Cp1251.GetString(File.ReadAllBytes(srcPath));
            }
            else
            {
                if (res != null) res.Warnings.Add(Loc.F("msg.trigger_fallback", srcName));
                text = BuildMinimalFallbackTrigger();
            }

            bool hasHeavyTelemetry = enemyHeavyGroups != null && enemyHeavyGroups.Count > 0;

            // Inject structured [DC_REPORT] + [DC_SUP_REM] prints at LABEL _WIN and LABEL _FAIL.
            // On victory (both Attack and Defense), trigger enemy rout toward DC_EnemyRetreatRect:
            //   - Attack victory also reveals Fog of War
            //   - Movable vehicles reverse-retreat (RETREAT), immobilized vehicles bail out (OUT_CREW),
            //     foot infantry & dismounted crews flee, while emplaced weapons stay in place.
            string winPrint = string.Format(
                "LABEL _WIN\r\nPRINT(\"[DC_REPORT] DAY={0} RESULT=WIN MODE={1}\")\r\n{2}",
                state.CurrentDay, state.CurrentMode, SupportRemainingPrintBlock);
            if (hasHeavyTelemetry)
                winPrint += "\r\nRunTrigger(\"_DC_ReportEnemyHeavy\")";
            if (playerAttack)
                winPrint += "\r\nChangeFogOfWar(DISABLE)";
            winPrint += "\r\nRunTrigger(\"_DC_WinRout\")";

            string failPrint = string.Format(
                "LABEL _FAIL\r\nPRINT(\"[DC_REPORT] DAY={0} RESULT=LOSE MODE={1}\")\r\n{2}",
                state.CurrentDay, state.CurrentMode, SupportRemainingPrintBlock);
            if (hasHeavyTelemetry)
                failPrint += "\r\nRunTrigger(\"_DC_ReportEnemyHeavy\")";

            text = text.Replace("LABEL _WIN", winPrint);
            text = text.Replace("LABEL _FAIL", failPrint);

            // Redirect enemy retreat scripts in BOTH attack and defense to DC_EnemyRetreatRect
            // generated behind the enemy's rear (vanilla attack/defend RectRetreat can be misplaced).
            text = text.Replace(
                "SET @retreat_rect = \"RectRetreat\"",
                "SET @retreat_rect = \"DC_EnemyRetreatRect\"");

            // Patch vanilla [_Army_Retreat]:
            //   - Defense: emplaced stay in place, movable vehicles reverse (RETREAT), immobilized bail out (OUT_CREW)
            //   - Attack: emplaced abandon weapons (OUT_CREW), movable vehicles turn & flee (MOVE), immobilized bail out (OUT_CREW)
            text = PatchArmyRetreat(text, playerAttack, enemyMotorizedAaGroups, enemyTowedFlakGroups);

            // Remove the 60-second forced auto-win countdown so the player decides when to click Continue/Finish.
            text = Regex.Replace(
                text,
                @"(MissionWinButton\(""ACTIVATE""\))\s+Delay\(\d+\)\s+MissionWin\(\)",
                "$1",
                RegexOptions.IgnoreCase);

            // Fix vanilla trigger_attack.ini [_Mission_Win] defects
            if (playerAttack)
            {
                text = PatchAttackMissionWin(text);
            }

            bool hasEarlyCounterAttack = playerAttack &&
                counterAttackInfantryGroups != null && counterAttackInfantryGroups.Count > 0 &&
                counterAttackArmorGroups != null && counterAttackArmorGroups.Count > 0;

            // Start the in-game Retreat watcher (and optional combined-arms early counterattack) from [Init]
            string initHooks = "SET @@dc_battle_won = 0\r\nRunTrigger(\"InitMission\")\r\nRunTrigger(\"_DC_RetreatWatch\")";
            if (hasEarlyCounterAttack)
                initHooks += "\r\nRunTrigger(\"_DC_EarlyCounterAttack\")";

            if (text.Contains("RunTrigger(\"InitMission\")"))
            {
                text = text.Replace("RunTrigger(\"InitMission\")", initHooks);
            }
            else
            {
                string fallbackInit = "[Init]\r\nSET @@dc_battle_won = 0\r\nRunTrigger(\"_DC_RetreatWatch\")";
                if (hasEarlyCounterAttack)
                    fallbackInit += "\r\nRunTrigger(\"_DC_EarlyCounterAttack\")";
                text = text.Replace("[Init]", fallbackInit);
            }

            if (hasEarlyCounterAttack)
            {
                StringBuilder ca = new StringBuilder();
                ca.AppendLine();
                ca.AppendLine();
                ca.AppendLine("[_DC_EarlyCounterAttack]");
                ca.AppendLine("// Combined-arms preemptive counterattack: overflow AI infantry + detached armor");
                ca.AppendLine("Delay(20000)");
                ca.AppendLine("SET @dc_ca_loop = 0");
                ca.AppendLine("LABEL _DC_CA_RUN");
                ca.AppendLine("IF(@@dc_battle_won = 1) THEN");
                ca.AppendLine("   HALT");
                ca.AppendLine("ENDIF");
                ca.AppendLine("SetWorkArmy(ARMY, 2)");
                ca.AppendLine("CreateGroupObject(GROUP, \"_dc_ca_vis\", ARMY, 1, ALL, 40, VISIBLE)");
                ca.AppendLine("SET @dc_ca_vis_n = GetNUnits(GROUP, \"_dc_ca_vis\", ALL)");
                ca.AppendLine("IF(@dc_ca_vis_n > 0) THEN");
                ca.AppendLine("   SetWorkArmy(ARMY, 1)");
                ca.AppendLine("   CreateRectByObject(RECT, \"_dc_ca_tgt\", -1, GROUP, \"_dc_ca_vis\", ALL, 50)");
                ca.AppendLine("   SET @dc_ca_rect = \"_dc_ca_tgt\"");
                ca.AppendLine("ENDIF");
                ca.AppendLine("IF(@dc_ca_vis_n = 0) THEN");
                ca.AppendLine("   SET @dc_ca_rect = \"DispositionRect_01\"");
                ca.AppendLine("ENDIF");
                ca.AppendLine("SetWorkArmy(ARMY, 2)");
                for (int i = 0; i < counterAttackInfantryGroups.Count; i++)
                {
                    string grp = counterAttackInfantryGroups[i];
                    ca.AppendFormat("ActionMode(GROUP, \"{0}\", SHORT_RUSH)\r\n", grp);
                    ca.AppendFormat("RunCommand(GROUP, \"{0}\", ATTACK, RECT, @dc_ca_rect)\r\n", grp);
                }
                for (int i = 0; i < counterAttackArmorGroups.Count; i++)
                {
                    string grp = counterAttackArmorGroups[i];
                    ca.AppendFormat("RunCommand(GROUP, \"{0}\", ATTACK, RECT, @dc_ca_rect)\r\n", grp);
                }
                ca.AppendLine("ADD(@dc_ca_loop, 1)");
                ca.AppendLine("IF(@dc_ca_loop < 3) THEN");
                ca.AppendLine("   Delay(45000)");
                ca.AppendLine("   GOTO _DC_CA_RUN");
                ca.AppendLine("ENDIF");
                ca.AppendLine("HALT");
                text += ca.ToString();
            }

            // Append [_DC_WinRout] for BOTH Attack and Defense victory:
            //   - ATTACK victory: reveal Fog of War; movable vehicles turn & flee (MOVE); immobilized vehicles bail out (OUT_CREW);
            //                     emplaced weapons (AT/tow_AA/MG/Artillery) abandon weapons (OUT_CREW) & flee; foot infantry flees.
            //   - DEFENSE victory: movable vehicles reverse-retreat (RETREAT); immobilized vehicles bail out (OUT_CREW);
            //                      emplaced weapons stay in place without OUT_CREW or RETREAT; foot infantry & dismounted crews retreat rearward.
            text += BuildWinRoutSection(playerAttack, enemyMotorizedAaGroups, enemyTowedFlakGroups, hasHeavyTelemetry);

            if (hasHeavyTelemetry)
                text += BuildEnemyHeavyReportSection(state.CurrentDay, enemyHeavyGroups);

            // Append [_DC_RetreatWatch]: calling the dedicated RECON support icon immediately triggers retreat.
            // Uses MissionWin() instead of MissionFail() so ToW:RA writes autoend_ebs_* with full kills/damage stats;
            // [DC_REPORT] RESULT=LOSE forces BattleResultSync to settle the battle strictly as a Defeat (Retreat)!
            string retreatHeavyHook = hasHeavyTelemetry ? "   RunTrigger(\"_DC_ReportEnemyHeavy\")\r\n" : string.Empty;
            text += string.Format(
                "\r\n\r\n[_DC_RetreatWatch]\r\n" +
                "Delay(2000)\r\n" +
                "LABEL _DC_RET_LOOP\r\n" +
                "Delay(500)\r\n" +
                "SET @dc_ret = SupportIsCalled(ARMY, 1, RECON)\r\n" +
                "IF(@dc_ret = \"TRUE\") THEN\r\n" +
                "   PRINT(\"[DC_REPORT] DAY={0} RESULT=LOSE MODE={1} REASON=RETREAT\")\r\n" +
                "   SET @dc_sup_m = GetNumSupportCalls(ARMY, 1, MORTAR)\r\n" +
                "   SET @dc_sup_a = GetNumSupportCalls(ARMY, 1, ARTILLERY)\r\n" +
                "   SET @dc_sup_air = GetNumSupportCalls(ARMY, 1, BATTLEPLANE, FIGHTER, BOMBER)\r\n" +
                "   PRINT(\"[DC_SUP_REM]\", @dc_sup_m, @dc_sup_a, @dc_sup_air)\r\n" +
                "{2}" +
                "   MissionWin()\r\n" +
                "   HALT\r\n" +
                "ENDIF\r\n" +
                "GOTO _DC_RET_LOOP\r\n" +
                "HALT\r\n",
                state.CurrentDay, state.CurrentMode, retreatHeavyHook);

            TextFile.WriteBytesAtomic(dstPath, Cp1251.GetBytes(text));
        }

        public static void BuildAutoExitTriggerIni(CampaignState state, string dstPath)
        {
            string text = string.Format(
                "[Init]\r\n" +
                "SET @@DEBUG = DISABLE\r\n" +
                "PRINT(\"[DC_REPORT] DAY={0} RESULT=END MODE={1}\")\r\n" +
                "RunTrigger(\"AutoExit\")\r\n" +
                "HALT\r\n\r\n" +
                "[AutoExit]\r\n" +
                "Delay(500)\r\n" +
                "DebugApplicationClose()\r\n" +
                "HALT\r\n",
                state.CurrentDay, state.CurrentMode);
            TextFile.WriteBytesAtomic(dstPath, Cp1251.GetBytes(text));
        }

        private static string BuildWinRoutSection(
            bool playerAttack,
            List<string> enemyMotorizedAaGroups,
            List<string> enemyTowedFlakGroups,
            bool hasHeavyTelemetry)
        {
            string vehicleMoveVerb = playerAttack ? "MOVE" : "RETREAT";
            StringBuilder sb = new StringBuilder();
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("[_DC_WinRout]");
            if (playerAttack)
            {
                sb.AppendLine("// Attack victory rout:");
                sb.AppendLine("// - Reveal Fog of War");
                sb.AppendLine("// - Movable vehicles turn around & drive off (MOVE) toward DC_EnemyRetreatRect");
                sb.AppendLine("// - Immobilized vehicles (BROKEN_ENGINE) bail out (OUT_CREW) & flee on foot");
                sb.AppendLine("// - Emplaced weapons (AT/tow_AA/MG/Mortar/Howitzer) abandon weapons (OUT_CREW) & flee on foot");
            }
            else
            {
                sb.AppendLine("// Defense victory rout:");
                sb.AppendLine("// - Movable vehicles reverse-retreat (RETREAT) toward DC_EnemyRetreatRect");
                sb.AppendLine("// - Immobilized vehicles (BROKEN_ENGINE) bail out (OUT_CREW) & flee on foot");
                sb.AppendLine("// - Emplaced weapons stay in place without OUT_CREW or RETREAT");
            }
            sb.AppendLine("SET @@dc_battle_won = 1");
            if (playerAttack)
                sb.AppendLine("ChangeFogOfWar(DISABLE)");
            sb.AppendLine("SetWorkArmy(ARMY, 2)");
            sb.AppendLine("DestroyTriggerInstance(\"_Army_Defend\", 2)");
            sb.AppendLine("DestroyTriggerInstance(\"_Army_Attack\", 2)");
            sb.AppendLine("DestroyTriggerInstance(\"_Army_ContrAttack\", 2)");
            sb.AppendLine("DestroyTriggerInstance(\"_Army_Retreat\", 2)");
            sb.AppendLine("LABEL _DC_WIN_ROUT_LOOP");
            sb.AppendLine("SetWorkArmy(ARMY, 2)");
            // 1. Immobilized mobile vehicles bail out (both Attack and Defense victory)
            sb.AppendLine("CreateGroupObject(GROUP, \"_dc_win_immob\", ARMY, 2, ALL, 1000, BROKEN_ENGINE, NOT_EMPTY, AND_TANK, AND_SPG, AND_ARMOREDCAR)");
            sb.AppendLine("RunCommand(GROUP, \"_dc_win_immob\", OUT_CREW, ALL)");
            if (enemyMotorizedAaGroups != null && enemyMotorizedAaGroups.Count > 0)
            {
                for (int i = 0; i < enemyMotorizedAaGroups.Count; i++)
                {
                    string grp = enemyMotorizedAaGroups[i];
                    sb.AppendFormat("CreateGroupObject(GROUP, \"_dc_win_maa_im\", GROUP, \"{0}\", ALL, 10, BROKEN_ENGINE, NOT_EMPTY)\r\n", grp);
                    sb.AppendLine("RunCommand(GROUP, \"_dc_win_maa_im\", OUT_CREW, ALL)");
                }
            }
            // 2. Attack victory ONLY: emplaced weapons abandon their guns and flee (towed Flak handled explicitly so motorized AA is never dismounted while mobile)
            if (playerAttack)
            {
                sb.AppendLine("CreateGroupObject(GROUP, \"_dc_win_empl\", ARMY, 2, ALL, 1000, NOT_EMPTY, AND_ARTILLERY, AND_MORTAR, AND_HMG, AND_HOWITZER)");
                sb.AppendLine("RunCommand(GROUP, \"_dc_win_empl\", OUT_CREW, ALL)");
                if (enemyTowedFlakGroups != null && enemyTowedFlakGroups.Count > 0)
                {
                    for (int i = 0; i < enemyTowedFlakGroups.Count; i++)
                    {
                        string grp = enemyTowedFlakGroups[i];
                        sb.AppendFormat("CreateGroupObject(GROUP, \"_dc_win_tflak\", GROUP, \"{0}\", ALL, 10, NOT_EMPTY)\r\n", grp);
                        sb.AppendLine("RunCommand(GROUP, \"_dc_win_tflak\", OUT_CREW, ALL)");
                    }
                }
            }
            // 3. Movable mobile vehicles: MOVE (turn & drive off) on Attack victory, RETREAT (reverse) on Defense victory
            sb.AppendLine("CreateGroupObject(GROUP, \"_dc_win_mob\", ARMY, 2, ALL, 1000, OK_ENGINE, NOT_EMPTY, AND_TANK, AND_SPG, AND_ARMOREDCAR)");
            sb.AppendFormat("RunCommand(GROUP, \"_dc_win_mob\", {0}, RECT, \"DC_EnemyRetreatRect\")\r\n", vehicleMoveVerb);
            if (enemyMotorizedAaGroups != null && enemyMotorizedAaGroups.Count > 0)
            {
                for (int i = 0; i < enemyMotorizedAaGroups.Count; i++)
                {
                    string grp = enemyMotorizedAaGroups[i];
                    sb.AppendFormat("CreateGroupObject(GROUP, \"_dc_win_maa_ok\", GROUP, \"{0}\", ALL, 10, OK_ENGINE, NOT_EMPTY)\r\n", grp);
                    sb.AppendFormat("RunCommand(GROUP, \"_dc_win_maa_ok\", {0}, RECT, \"DC_EnemyRetreatRect\")\r\n", vehicleMoveVerb);
                }
            }
            // 4. Foot infantry (HUMAN without CREW -> never pulls emplaced gun crews in Defense) and dismounted crews (OLD_CREW) flee rearward
            sb.AppendLine("CreateGroupObject(GROUP, \"_dc_win_inf\", ARMY, 2, HUMAN, 1000)");
            sb.AppendLine("ActionMode(GROUP, \"_dc_win_inf\", SHORT_RUSH)");
            sb.AppendLine("RunCommand(GROUP, \"_dc_win_inf\", RETREAT, RECT, \"DC_EnemyRetreatRect\")");
            sb.AppendLine("CreateGroupObject(GROUP, \"_dc_win_oldcrew\", ARMY, 2, ALL, 1000, OLD_CREW)");
            sb.AppendLine("ActionMode(GROUP, \"_dc_win_oldcrew\", SHORT_RUSH)");
            sb.AppendLine("RunCommand(GROUP, \"_dc_win_oldcrew\", RETREAT, RECT, \"DC_EnemyRetreatRect\")");
            if (hasHeavyTelemetry)
                sb.AppendLine("RunTrigger(\"_DC_ReportEnemyHeavy\")");
            sb.AppendLine("SET @dc_win_rem = GetNUnits(ARMY, 2, HUMAN, CREW)");
            sb.AppendLine("IF(@dc_win_rem = 0) THEN");
            sb.AppendLine("   HALT");
            sb.AppendLine("ENDIF");
            sb.AppendLine("Delay(6000)");
            sb.AppendLine("GOTO _DC_WIN_ROUT_LOOP");
            sb.AppendLine("HALT");
            return sb.ToString();
        }

        private static string BuildEnemyHeavyReportSection(int day, List<string> enemyHeavyGroups)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("[_DC_ReportEnemyHeavy]");
            sb.AppendLine("// Report physically destroyed enemy heavy equipment groups (no NOT_EMPTY/OK_ENGINE so abandoned/immobilized hulls still count as alive)");
            sb.AppendLine("SetWorkArmy(ARMY, 2)");
            sb.AppendFormat("PRINT(\"[DC_HVY_BEGIN] DAY={0}\")\r\n", day);
            for (int i = 0; i < enemyHeavyGroups.Count; i++)
            {
                string grp = enemyHeavyGroups[i];
                sb.AppendFormat("SET @dc_hk = GetNUnits(GROUP, \"{0}\", ALL, AND_TANK, AND_SPG, AND_ARMOREDCAR, AND_CAR, AND_ARTILLERY, AND_HOWITZER, AND_MORTAR, AND_FLAK, AND_HMG)\r\n", grp);
                sb.AppendLine("IF(@dc_hk = 0) THEN");
                sb.AppendFormat("   PRINT(\"[DC_HVY_KILL] DAY={0} GRP={1}\")\r\n", day, grp);
                sb.AppendLine("ENDIF");
            }
            sb.AppendFormat("PRINT(\"[DC_HVY_END] DAY={0}\")\r\n", day);
            sb.AppendLine("HALT");
            return sb.ToString();
        }

        private static string PatchArmyRetreat(
            string text,
            bool playerAttack,
            List<string> enemyMotorizedAaGroups,
            List<string> enemyTowedFlakGroups)
        {
            int secStart = text.IndexOf("[_Army_Retreat]", StringComparison.OrdinalIgnoreCase);
            if (secStart < 0) return text;
            int secEnd = text.IndexOf("\r\n[", secStart + 15, StringComparison.OrdinalIgnoreCase);
            if (secEnd < 0) secEnd = text.IndexOf("\n[", secStart + 15, StringComparison.OrdinalIgnoreCase);
            if (secEnd < 0) secEnd = text.Length;

            string vehicleMoveVerb = playerAttack ? "MOVE" : "RETREAT";
            string sec = text.Substring(secStart, secEnd - secStart);
            StringBuilder repl = new StringBuilder();
            repl.AppendLine("// [DC_FIX] Mode-specific retreat: immobilized vehicles bail out; Defense keeps emplaced & reverses vehicles; Attack abandons emplaced & drives vehicles off");
            repl.AppendLine("CreateGroupObject(GROUP, @group_crew, ARMY, @current_army, ALL, 1000, BROKEN_ENGINE, NOT_EMPTY, AND_TANK, AND_SPG, AND_ARMOREDCAR)");
            repl.AppendLine("RunCommand(GROUP, @group_crew, OUT_CREW, ALL)");
            if (enemyMotorizedAaGroups != null && enemyMotorizedAaGroups.Count > 0)
            {
                for (int i = 0; i < enemyMotorizedAaGroups.Count; i++)
                {
                    string grp = enemyMotorizedAaGroups[i];
                    repl.AppendFormat("CreateGroupObject(GROUP, \"_dc_ar_maa_im\", GROUP, \"{0}\", ALL, 10, BROKEN_ENGINE, NOT_EMPTY)\r\n", grp);
                    repl.AppendLine("RunCommand(GROUP, \"_dc_ar_maa_im\", OUT_CREW, ALL)");
                }
            }
            if (playerAttack)
            {
                repl.AppendLine("CreateGroupObject(GROUP, \"_dc_ar_empl\", ARMY, @current_army, ALL, 1000, NOT_EMPTY, AND_ARTILLERY, AND_MORTAR, AND_HMG, AND_HOWITZER)");
                repl.AppendLine("RunCommand(GROUP, \"_dc_ar_empl\", OUT_CREW, ALL)");
                if (enemyTowedFlakGroups != null && enemyTowedFlakGroups.Count > 0)
                {
                    for (int i = 0; i < enemyTowedFlakGroups.Count; i++)
                    {
                        string grp = enemyTowedFlakGroups[i];
                        repl.AppendFormat("CreateGroupObject(GROUP, \"_dc_ar_tflak\", GROUP, \"{0}\", ALL, 10, NOT_EMPTY)\r\n", grp);
                        repl.AppendLine("RunCommand(GROUP, \"_dc_ar_tflak\", OUT_CREW, ALL)");
                    }
                }
            }
            repl.AppendLine("CreateGroupObject(GROUP, \"_dc_ar_mob\", ARMY, @current_army, ALL, 1000, OK_ENGINE, NOT_EMPTY, AND_TANK, AND_SPG, AND_ARMOREDCAR)");
            repl.AppendFormat("RunCommand(GROUP, \"_dc_ar_mob\", {0}, RECT, @retreat_rect)\r\n", vehicleMoveVerb);
            if (enemyMotorizedAaGroups != null && enemyMotorizedAaGroups.Count > 0)
            {
                for (int i = 0; i < enemyMotorizedAaGroups.Count; i++)
                {
                    string grp = enemyMotorizedAaGroups[i];
                    repl.AppendFormat("CreateGroupObject(GROUP, \"_dc_ar_maa_ok\", GROUP, \"{0}\", ALL, 10, OK_ENGINE, NOT_EMPTY)\r\n", grp);
                    repl.AppendFormat("RunCommand(GROUP, \"_dc_ar_maa_ok\", {0}, RECT, @retreat_rect)\r\n", vehicleMoveVerb);
                }
            }
            repl.AppendLine("CreateGroupObject(GROUP, \"_dc_ar_inf\", ARMY, @current_army, HUMAN, 1000)");
            repl.AppendLine("RunCommand(GROUP, \"_dc_ar_inf\", RETREAT, RECT, @retreat_rect)");
            repl.AppendLine("CreateGroupObject(GROUP, \"_dc_ar_old\", ARMY, @current_army, ALL, 1000, OLD_CREW)");
            repl.Append("RunCommand(GROUP, \"_dc_ar_old\", RETREAT, RECT, @retreat_rect)");

            string patchedSec = Regex.Replace(
                sec,
                @"CreateGroupObject\(GROUP,\s*@group_crew,\s*ARMY,\s*@current_army,\s*ALL,\s*1000,\s*NOT_EMPTY,\s*AND_ARTILLERY,\s*AND_MORTAR,\s*AND_HMG,\s*AND_FLAK,\s*AND_HOWITZER\)\s*RunCommand\(GROUP,\s*@group_crew,\s*OUT_CREW,\s*ALL\)\s*Delay\(\d+\)\s*RunCommand\(ARMY,\s*@current_army,\s*RETREAT,\s*RECT,\s*@retreat_rect\)",
                repl.ToString(),
                RegexOptions.IgnoreCase);

            return text.Substring(0, secStart) + patchedSec + text.Substring(secEnd);
        }

        private static string PatchAttackMissionWin(string text)
        {
            int secStart = text.IndexOf("[_Mission_Win]", StringComparison.OrdinalIgnoreCase);
            if (secStart < 0) return text;
            int secEnd = text.IndexOf("\r\n[", secStart + 13, StringComparison.OrdinalIgnoreCase);
            if (secEnd < 0) secEnd = text.IndexOf("\n[", secStart + 13, StringComparison.OrdinalIgnoreCase);
            if (secEnd < 0) secEnd = text.Length;

            string sec = text.Substring(secStart, secEnd - secStart);

            // Compute a flat flag @dc_has_player = 1 if player has either humans OR combat vehicles in RectDefend,
            // plus map-wide victory check: >=90% enemy active manpower eliminated AND all active heavy equipment destroyed.
            string labelBeginMarker = "LABEL _BEGIN";
            int beginIdx = sec.IndexOf(labelBeginMarker, StringComparison.OrdinalIgnoreCase);
            if (beginIdx >= 0)
            {
                string initInject =
                    "SET @dc_e_init_h = 0\r\n" +
                    "SET @dc_all_e_h = StringMerge(\"_DC_AllEnemyH\", @current_army)\r\n" +
                    "SET @dc_all_e_v = StringMerge(\"_DC_AllEnemyV\", @current_army)\r\n\r\n";
                sec = sec.Substring(0, beginIdx) + initInject + sec.Substring(beginIdx);
            }

            string injectMarker = "IF(@power_vehicles = 0 AND @power = 0) THEN";
            int markerIdx = sec.IndexOf(injectMarker, StringComparison.OrdinalIgnoreCase);
            if (markerIdx >= 0)
            {
                string injection =
                    "// [DC_FIX] Map-wide >=90% manpower loss + 0 heavy equipment victory check (flat vars, no nested parens)\r\n" +
                    "SET @dc_has_player = 0\r\n" +
                    "IF(@power > 0) THEN\r\n" +
                    "   SET @dc_has_player = 1\r\n" +
                    "ENDIF\r\n" +
                    "IF(@power_vehicles > 0) THEN\r\n" +
                    "   SET @dc_has_player = 1\r\n" +
                    "ENDIF\r\n" +
                    "CreateGroupObject(GROUP, @dc_all_e_h, ARMY, @enemy_army, HUMAN, 1000, CREW, NOT_OLD_CREW, NO_PANIC)\r\n" +
                    "CreateGroupObject(GROUP, @dc_all_e_v, ARMY, @enemy_army, ALL, 1000, OK_WEAPON, NOT_EMPTY, AND_TANK, AND_SPG, AND_ARMOREDCAR, AND_ARTILLERY, AND_MORTAR, AND_HMG, AND_FLAK, AND_HOWITZER)\r\n" +
                    "SET @dc_e_h_now = GetNUnits(GROUP, @dc_all_e_h, HUMAN)\r\n" +
                    "SET @dc_e_v_now = GetNUnits(GROUP, @dc_all_e_v, ALL)\r\n" +
                    "IF(@dc_e_init_h = 0 AND @dc_e_h_now > 0) THEN\r\n" +
                    "   SET @dc_e_init_h = @dc_e_h_now\r\n" +
                    "ENDIF\r\n" +
                    "SET @dc_e_h_x10 = @dc_e_h_now\r\n" +
                    "MUL(@dc_e_h_x10, 10)\r\n" +
                    "SET @dc_e_h_x100 = @dc_e_h_now\r\n" +
                    "MUL(@dc_e_h_x100, 100)\r\n" +
                    "SET @dc_e_h_3pct = @dc_e_init_h\r\n" +
                    "MUL(@dc_e_h_3pct, 3)\r\n" +
                    "SET @dc_p_alive = GetNUnits(ARMY, @current_army, HUMAN, CREW)\r\n" +
                    "IF(@dc_e_init_h > 0 AND @dc_e_h_x10 <= @dc_e_init_h AND @dc_e_v_now = 0 AND @dc_p_alive > 0) THEN\r\n" +
                    "   GOTO _WIN\r\n" +
                    "ENDIF\r\n" +
                    "// Immediate victory once >=97% of enemy active manpower is eliminated\r\n" +
                    "IF(@dc_e_init_h > 0 AND @dc_e_h_x100 <= @dc_e_h_3pct AND @dc_p_alive > 0) THEN\r\n" +
                    "   GOTO _WIN\r\n" +
                    "ENDIF\r\n\r\n";

                sec = sec.Substring(0, markerIdx) + injection + sec.Substring(markerIdx);

                // Replace the 5 strict `@power > 0` win guards inside [_Mission_Win] with `@dc_has_player = 1`
                sec = sec.Replace(
                    "IF(@humans_in_panic >= @humans AND @humans > 0 AND @power > 0) THEN",
                    "IF(@humans_in_panic >= @humans AND @humans > 0 AND @dc_has_player = 1) THEN");
                sec = sec.Replace(
                    "IF(@power > 0) THEN\r\n\r\n       GOTO _WIN",
                    "IF(@dc_has_player = 1) THEN\r\n\r\n       GOTO _WIN");
                sec = sec.Replace(
                    "IF(@power > 0) THEN\n\n       GOTO _WIN",
                    "IF(@dc_has_player = 1) THEN\n\n       GOTO _WIN");
                sec = sec.Replace(
                    "IF(@rate_h < 0 AND @rate_v < 0 AND @power > 0) THEN",
                    "IF(@rate_h < 0 AND @rate_v < 0 AND @dc_has_player = 1) THEN");
                sec = sec.Replace(
                    "IF(@rate_h < 0 AND @power_enemy_vehicles = 0 AND @power > 0) THEN",
                    "IF(@rate_h < 0 AND @power_enemy_vehicles = 0 AND @dc_has_player = 1) THEN");
                sec = sec.Replace(
                    "IF(@rate_v < 0 AND @power_enemy = 0 AND @power > 0) THEN",
                    "IF(@rate_v < 0 AND @power_enemy = 0 AND @dc_has_player = 1) THEN");
            }

            return text.Substring(0, secStart) + sec + text.Substring(secEnd);
        }

        private static string BuildMinimalFallbackTrigger()
        {
            return "[Init]\r\nSET @@DEBUG = DISABLE\r\nRunTrigger(\"InitMission\")\r\nHALT\r\n\r\n" +
                   "[InitMission]\r\n" +
                   "ActivateDispositionMode(\"DispositionRect_01\")\r\n" +
                   "LABEL _LOOP\r\nDelay(3000)\r\n" +
                   "SET @e = GetNUnits(ARMY, 2, HUMAN, CREW)\r\n" +
                   "SET @p = GetNUnits(ARMY, 1, HUMAN, CREW)\r\n" +
                   "IF(@e <= 0) THEN\r\n  LABEL _WIN\r\n  MissionComplete(WIN)\r\n  HALT\r\nENDIF\r\n" +
                   "IF(@p <= 0) THEN\r\n  LABEL _FAIL\r\n  MissionComplete(LOSE)\r\n  HALT\r\nENDIF\r\n" +
                   "GOTO _LOOP\r\nHALT\r\n";
        }
    }
}
