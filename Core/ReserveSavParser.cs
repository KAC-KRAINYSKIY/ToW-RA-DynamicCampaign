using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace ToWDynamicCampaign
{
    public sealed class ParsedCrewMember
    {
        public string FullName;
        public string Job;
        public string PresetName;
        public string NameKey;
        public string FirstName;
        public string PresetLastName;
        public string LastNameKey;
        public string LastName;
        public string PresetFace;
        public string HeadSkinName;
        public string HumanSkin;
        public int RankId;
        public int SkillLevel;
        public int Accuracy;
        public int Driver;
        public int Gunlayer;
        public int Leadership;
        public int LeadershipStore;
        public int Scout;
        public int Intelligence;
        public int Experience;
        public int ExperienceBattle;
        public int ExperienceBonus;
        public int ExperiencePrevMission;
        public int MissionsCarried;
        public List<int> AwardIds = new List<int>();
        public int Health;
        public int Kills;
        public int HumanKills;
        public int VehicleKills;
        public int EmplacedKills;

        public string DisplayFullName
        {
            get { return ((FirstName ?? "") + " " + (LastName ?? "")).Trim(); }
        }
    }

    public sealed class ParsedReserveUnit
    {
        public string GroupName;
        public string UnitPath;       // e.g. tanks/rus/t_34_mod_1943
        public string Classification; // e.g. tanks, artillery, detachment
        public string Country;        // e.g. rus, ger
        public string XmlName;
        public string UserName;
        public string RegimentName;
        public int Cost;
        public int CrewSetLevel;
        public int MissionsCarried;
        public bool WasKilled;
        public bool WasSeriousWounded;
        public bool WasDamaged;
        public int CrewKilled;
        public List<int> DamagedFlagIndices = new List<int>();
        public List<int> DamagedVisibleFlagIndices = new List<int>();
        public List<int> DamagedPartIndices = new List<int>(); // Exact ACUnitPartList indices from ACUnit.ann[15]
        public int TotalKills;
        public int HumanKills;
        public int VehicleKills;
        public int EmplacedKills;
        public List<ParsedCrewMember> Crew = new List<ParsedCrewMember>();

        public string DisplayPersonLead
        {
            get
            {
                if (Crew.Count == 0) return string.Empty;
                ParsedCrewMember c = Crew[0];
                string n = ((c.FirstName ?? "") + " " + (c.LastName ?? "")).Trim();
                return n;
            }
        }
    }

    public sealed class SaveHeaderInfo
    {
        public string SaveDir;
        public string SaveFolderName;
        public long SaveTime;
        public long PlayTimeMs;
        public string Country;
        public bool SingleMission;
        public string CampaignPath;
        public string CampaignId;
        public string MissionId;
        public string CampaignName;
        public string MissionName;
        public string MapName;
        public bool MissionSuccess;
        public bool MissionJustEnded;
        public bool HasReservesSav;
        public DateTime LastWriteUtc;
    }

    public sealed class LogReportInfo
    {
        public int Day;
        public string Result; // WIN / LOSE / RETREAT
        public int EnemyKills;
        public int PlayerAlive;
        public bool HasSupportTelemetry;
        public int RemainingMortarCalls;
        public int RemainingArtilleryCalls;
        public int RemainingAirCalls;
        public string RawLine;
    }

    public sealed class ReserveSaveReport
    {
        public SaveHeaderInfo Header;
        public List<ParsedReserveUnit> SurvivingUnits = new List<ParsedReserveUnit>();
        public LogReportInfo LogReport;
    }

    /// <summary>
    /// Reads ToW:RA save folders (header.xml + reservs.sav) and log.lst [DC_REPORT] telemetry.
    /// 100% pure C#, read-only, zero JDK/DLL dependency.
    /// </summary>
    public static class ReserveSavParser
    {
        public static SaveHeaderInfo ReadHeader(string saveDir)
        {
            string headerPath = Path.Combine(saveDir, "header.xml");
            if (!File.Exists(headerPath)) return null;

            XmlDocument doc = new XmlDocument();
            doc.XmlResolver = null;
            doc.Load(headerPath);
            XmlElement root = doc.DocumentElement;
            if (root == null) return null;

            SaveHeaderInfo info = new SaveHeaderInfo();
            info.SaveDir = saveDir;
            info.SaveFolderName = Path.GetFileName(saveDir);
            info.SaveTime = ParseLong(ChildText(root, "saveTime"));
            info.PlayTimeMs = ParseLong(ChildText(root, "playTime"));
            info.Country = ChildText(root, "country");
            info.SingleMission = ParseBool(ChildText(root, "singleMission"));
            info.CampaignPath = ChildText(root, "campaignPath");
            info.CampaignId = ChildText(root, "campaignID");
            info.MissionId = ChildText(root, "missionID");
            info.CampaignName = ChildText(root, "campaignName");
            info.MissionName = ChildText(root, "missionName");
            info.MapName = ChildText(root, "mapName");
            info.MissionSuccess = ParseBool(ChildText(root, "missionSuccess"));
            info.MissionJustEnded = ParseBool(ChildText(root, "missionJustEnded"));
            string resPath = Path.Combine(saveDir, "reservs.sav");
            info.HasReservesSav = File.Exists(resPath);
            info.LastWriteUtc = File.GetLastWriteTimeUtc(headerPath);
            return info;
        }

        public static List<SaveHeaderInfo> ScanSaves(string gameRoot, string campaignIdFilter)
        {
            List<SaveHeaderInfo> list = new List<SaveHeaderInfo>();
            string usersDir = Path.Combine(gameRoot, "Users");
            if (!Directory.Exists(usersDir)) return list;

            foreach (string profileDir in Directory.GetDirectories(usersDir))
            {
                foreach (string saveDir in Directory.GetDirectories(profileDir))
                {
                    try
                    {
                        SaveHeaderInfo h = ReadHeader(saveDir);
                        if (h == null) continue;
                        if (!string.IsNullOrEmpty(campaignIdFilter) &&
                            !string.Equals(h.CampaignId, campaignIdFilter, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        list.Add(h);
                    }
                    catch
                    {
                        // Ignore malformed or unrelated folders.
                    }
                }
            }

            list.Sort(delegate(SaveHeaderInfo a, SaveHeaderInfo b)
            {
                int cmp = b.SaveTime.CompareTo(a.SaveTime);
                if (cmp != 0) return cmp;
                return b.LastWriteUtc.CompareTo(a.LastWriteUtc);
            });
            return list;
        }

        public static List<ParsedReserveUnit> ParseReservesFile(string reservsSavPath)
        {
            List<ParsedReserveUnit> result = new List<ParsedReserveUnit>();
            if (string.IsNullOrEmpty(reservsSavPath) || !File.Exists(reservsSavPath))
                return result;

            List<object> roots = JavaObjectStreamReader.ReadFile(reservsSavPath);
            if (roots == null || roots.Count == 0) return result;

            // ToW:RA writes multiple ACArmy roots; root[1] is the player's surviving reserve army.
            // If root[1] has no units, fall back to scanning all ACArmy roots with non-empty units.
            JavaObject primaryArmy = roots.Count > 1 ? roots[1] as JavaObject : roots[0] as JavaObject;
            ExtractUnitsFromArmy(primaryArmy, result);
            if (result.Count == 0)
            {
                for (int i = 0; i < roots.Count; i++)
                {
                    JavaObject army = roots[i] as JavaObject;
                    if (army != null && army != primaryArmy &&
                        army.ClassName.EndsWith(".ACArmy", StringComparison.Ordinal))
                    {
                        ExtractUnitsFromArmy(army, result);
                        if (result.Count > 0) break;
                    }
                }
            }
            return result;
        }

        public static ReserveSaveReport ReadSaveReport(string saveDir, string gameRoot)
        {
            ReserveSaveReport report = new ReserveSaveReport();
            report.Header = ReadHeader(saveDir);
            string resPath = Path.Combine(saveDir, "reservs.sav");
            if (File.Exists(resPath))
            {
                report.SurvivingUnits = ParseReservesFile(resPath);
            }
            if (!string.IsNullOrEmpty(gameRoot))
            {
                string logPath = Path.Combine(gameRoot, "log.lst");
                report.LogReport = ReadLatestLogReport(logPath);
            }
            return report;
        }

        public static LogReportInfo ReadLatestLogReport(string logPath)
        {
            if (string.IsNullOrEmpty(logPath) || !File.Exists(logPath)) return null;
            try
            {
                string[] lines;
                using (FileStream fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                {
                    List<string> tmp = new List<string>();
                    string line;
                    while ((line = sr.ReadLine()) != null) tmp.Add(line);
                    lines = tmp.ToArray();
                }

                LogReportInfo foundReport = null;
                int foundReportLine = -1;
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    string l = lines[i];
                    int idx = l.IndexOf("[DC_REPORT]", StringComparison.OrdinalIgnoreCase);
                    if (idx < 0) continue;
                    string payload = l.Substring(idx + "[DC_REPORT]".Length).Trim();
                    string resToken = ParseStringToken(payload, "RESULT");
                    if (string.Equals(resToken, "END", StringComparison.OrdinalIgnoreCase)) continue;
                    LogReportInfo info = new LogReportInfo();
                    info.RawLine = l.Trim();
                    info.Day = ParseIntToken(payload, "DAY");
                    info.Result = resToken;
                    info.EnemyKills = ParseIntToken(payload, "KILLS");
                    info.PlayerAlive = ParseIntToken(payload, "ALIVE");
                    foundReport = info;
                    foundReportLine = i;
                    break;
                }

                if (foundReport != null)
                {
                    // Search nearby lines after (or shortly before) [DC_REPORT] for [DC_SUP_REM] <mortar> <artillery> <air>
                    int start = Math.Max(0, foundReportLine - 6);
                    int end = Math.Min(lines.Length - 1, foundReportLine + 12);
                    for (int j = end; j >= start; j--)
                    {
                        int sIdx = lines[j].IndexOf("[DC_SUP_REM]", StringComparison.OrdinalIgnoreCase);
                        if (sIdx < 0) continue;
                        string tail = lines[j].Substring(sIdx + "[DC_SUP_REM]".Length);
                        MatchCollection nums = Regex.Matches(tail, @"\d+");
                        if (nums.Count >= 3)
                        {
                            int rm, ra, rair;
                            if (int.TryParse(nums[0].Value, out rm) &&
                                int.TryParse(nums[1].Value, out ra) &&
                                int.TryParse(nums[2].Value, out rair))
                            {
                                foundReport.HasSupportTelemetry = true;
                                foundReport.RemainingMortarCalls = Math.Max(0, rm);
                                foundReport.RemainingArtilleryCalls = Math.Max(0, ra);
                                foundReport.RemainingAirCalls = Math.Max(0, rair);
                                break;
                            }
                        }
                    }
                    return foundReport;
                }
            }
            catch
            {
                // Non-fatal if log is inaccessible.
            }
            return null;
        }

        private static void ExtractUnitsFromArmy(JavaObject army, List<ParsedReserveUnit> output)
        {
            if (army == null) return;
            JavaObject groupList = army.GetField("groupList") as JavaObject;
            if (groupList == null) return;

            foreach (object ann in groupList.Annotations)
            {
                JavaObject grp = ann as JavaObject;
                if (grp == null || !grp.ClassName.EndsWith(".ACGroup", StringComparison.Ordinal))
                    continue;
                string grpName = grp.GetStringField("name") ?? string.Empty;

                foreach (object ua in grp.Annotations)
                {
                    JavaObject u = ua as JavaObject;
                    if (u == null || !u.ClassName.EndsWith(".ACUnit", StringComparison.Ordinal))
                        continue;

                    ParsedReserveUnit parsed = ParseAcUnit(u, grpName);
                    if (parsed != null)
                        output.Add(parsed);
                }
            }
        }

        private static ParsedReserveUnit ParseAcUnit(JavaObject u, string groupName)
        {
            string rawPath = u.Annotations.Count > 0 ? u.Annotations[0] as string : null;
            if (string.IsNullOrEmpty(rawPath)) return null;

            string norm = rawPath.Replace('\\', '/').Trim();
            if (norm.StartsWith("data/units/", StringComparison.OrdinalIgnoreCase))
                norm = norm.Substring("data/units/".Length);
            norm = norm.Trim('/');

            ParsedReserveUnit item = new ParsedReserveUnit();
            item.GroupName = groupName;
            item.UnitPath = norm;
            string[] parts = norm.Split('/');
            if (parts.Length >= 2)
            {
                item.Classification = parts[0];
                item.Country = parts[1];
            }
            item.XmlName = u.GetStringField("xmlName") ?? string.Empty;
            item.UserName = u.GetStringField("userName") ?? string.Empty;
            item.RegimentName = u.GetStringField("regimentName") ?? string.Empty;
            item.Cost = u.GetIntField("cost", 0);
            item.CrewSetLevel = u.GetIntField("crewSetLevel", 0);

            JavaObject stat = u.GetField("unitStat") as JavaObject;
            int[,] mergedKills = null;
            if (stat != null)
            {
                item.MissionsCarried = stat.GetIntField("MissionsCarried", 0);
                item.WasKilled = stat.GetBoolField("bWasKilled", false);
                item.WasSeriousWounded = stat.GetBoolField("bWasSeriousWounded", false);
                item.CrewKilled = stat.GetIntField("crewKilled", 0);
                CollectTrueIndices(stat.GetField("bWasDamaged") as JavaArray, item.DamagedFlagIndices);
                CollectTrueIndices(stat.GetField("bWasDamagedVisible") as JavaArray, item.DamagedVisibleFlagIndices);
                item.WasDamaged = item.DamagedFlagIndices.Count > 0 || item.DamagedVisibleFlagIndices.Count > 0;
                mergedKills = ExtractKillMatrix(stat.GetField("damageStat") as JavaArray);
            }

            bool isDetachment = string.Equals(item.Classification, "detachment", StringComparison.OrdinalIgnoreCase);

            // ACUnit.writeObject tail (ann[15]): 1 byte bSupplyIssuingBlocked + writeDamagedParts()
            //   [0]      = bSupplyIssuingBlocked (bool byte)
            //   [1..4]   = int32 BE damagedPartCount
            //   [5..]    = damagedPartCount * int32 BE ACUnitPartIndex (into ACUnitPartList.allParts)
            if (u.Annotations.Count > 15 && u.Annotations[15] is JavaBlockData)
            {
                byte[] blk = ((JavaBlockData)u.Annotations[15]).Data;
                if (blk != null && blk.Length >= 5)
                {
                    int partCnt = ReadInt32BE(blk, 1);
                    if (partCnt > 0 && partCnt < 512)
                    {
                        for (int pi = 0; pi < partCnt; pi++)
                        {
                            int off = 5 + pi * 4;
                            if (off + 4 > blk.Length) break;
                            int pIdx = ReadInt32BE(blk, off);
                            if (pIdx >= 0) item.DamagedPartIndices.Add(pIdx);
                        }
                    }
                    if (item.DamagedPartIndices.Count > 0) item.WasDamaged = true;
                }
            }

            // Crew / detachment members live in Annotation[6] (an ACGroup of ACUnit humans).
            // NOTE: For vehicles/guns (non-detachment), ToW:RA mirrors the EXACT same damageStat
            // onto every crew member — take element-wise MAX to avoid 2x/4x double counting!
            // For infantry detachments, each soldier records their own kills — SUM them.
            int sumKills = SumKillMatrix(mergedKills);
            int sumHumanKills = HumanKillsFromMatrix(mergedKills);
            int sumVehicleKills = VehicleKillsFromMatrix(mergedKills);
            int sumEmplacedKills = EmplacedKillsFromMatrix(mergedKills);

            JavaObject crewGroup = FindCrewGroup(u);
            if (crewGroup != null)
            {
                foreach (object ca in crewGroup.Annotations)
                {
                    JavaObject cu = ca as JavaObject;
                    if (cu == null || !cu.ClassName.EndsWith(".ACUnit", StringComparison.Ordinal))
                        continue;
                    ParsedCrewMember cm = ParseCrewMember(cu);
                    if (cm != null)
                    {
                        item.Crew.Add(cm);
                        if (isDetachment)
                        {
                            sumKills += cm.Kills;
                            sumHumanKills += cm.HumanKills;
                            sumVehicleKills += cm.VehicleKills;
                            sumEmplacedKills += cm.EmplacedKills;
                        }
                        else
                        {
                            JavaObject cstat = cu.GetField("unitStat") as JavaObject;
                            if (cstat != null)
                            {
                                int[,] cmMat = ExtractKillMatrix(cstat.GetField("damageStat") as JavaArray);
                                mergedKills = MaxKillMatrix(mergedKills, cmMat);
                            }
                        }
                    }
                }
            }

            if (isDetachment)
            {
                item.TotalKills = sumKills;
                item.HumanKills = sumHumanKills;
                item.VehicleKills = sumVehicleKills;
                item.EmplacedKills = sumEmplacedKills;
            }
            else
            {
                item.TotalKills = SumKillMatrix(mergedKills);
                item.HumanKills = HumanKillsFromMatrix(mergedKills);
                item.VehicleKills = VehicleKillsFromMatrix(mergedKills);
                item.EmplacedKills = EmplacedKillsFromMatrix(mergedKills);
            }

            return item;
        }

        private static JavaObject FindCrewGroup(JavaObject unit)
        {
            if (unit.Annotations.Count > 6)
            {
                JavaObject g = unit.Annotations[6] as JavaObject;
                if (g != null && g.ClassName.EndsWith(".ACGroup", StringComparison.Ordinal))
                    return g;
            }
            for (int i = 4; i < unit.Annotations.Count; i++)
            {
                JavaObject g = unit.Annotations[i] as JavaObject;
                if (g != null && g.ClassName.EndsWith(".ACGroup", StringComparison.Ordinal))
                {
                    string n = g.GetStringField("name") ?? string.Empty;
                    if (n.IndexOf("CREW", StringComparison.OrdinalIgnoreCase) >= 0)
                        return g;
                }
            }
            return null;
        }

        private static ParsedCrewMember ParseCrewMember(JavaObject cu)
        {
            ParsedCrewMember cm = new ParsedCrewMember();
            string rawPath = cu.Annotations.Count > 0 ? cu.Annotations[0] as string : string.Empty;
            if (!string.IsNullOrEmpty(rawPath))
            {
                string norm = rawPath.Replace('\\', '/');
                if (norm.StartsWith("data/units/", StringComparison.OrdinalIgnoreCase))
                    norm = norm.Substring("data/units/".Length);
                cm.FullName = norm.Trim('/');
            }
            cm.Job = cu.GetStringField("job") ?? string.Empty;
            cm.Health = cu.GetIntField("guiNonGameHealth", 100);
            if (cu.Annotations.Count > 8 && cu.Annotations[8] is string)
                cm.HumanSkin = (string)cu.Annotations[8];

            JavaObject stat = cu.GetField("unitStat") as JavaObject;
            if (stat != null)
            {
                cm.MissionsCarried = stat.GetIntField("MissionsCarried", 0);
                int[,] km = ExtractKillMatrix(stat.GetField("damageStat") as JavaArray);
                cm.Kills = SumKillMatrix(km);
                cm.HumanKills = HumanKillsFromMatrix(km);
                cm.VehicleKills = VehicleKillsFromMatrix(km);
                cm.EmplacedKills = EmplacedKillsFromMatrix(km);
            }

            for (int i = 1; i < cu.Annotations.Count; i++)
            {
                JavaObject ao = cu.Annotations[i] as JavaObject;
                if (ao == null) continue;
                if (ao.ClassName.EndsWith(".ACPersonName", StringComparison.Ordinal))
                {
                    cm.PresetName = ao.GetStringField("presetName") ?? string.Empty;
                    cm.NameKey = ao.GetStringField("nameLocalKey") ?? string.Empty;
                    cm.FirstName = ao.GetStringField("nameLocalDef") ?? string.Empty;
                    cm.PresetLastName = ao.GetStringField("presetLastName") ?? string.Empty;
                    cm.LastNameKey = ao.GetStringField("lastNameLocalKey") ?? string.Empty;
                    cm.LastName = ao.GetStringField("lastNameLocalDef") ?? string.Empty;
                    cm.PresetFace = ao.GetStringField("presetFace") ?? string.Empty;
                    cm.HeadSkinName = ao.GetStringField("headSkinName") ?? string.Empty;
                }
                else if (ao.ClassName.EndsWith(".UnitSkills", StringComparison.Ordinal))
                {
                    cm.SkillLevel = ao.GetIntField("level", 0);
                    cm.Accuracy = ao.GetIntField("Accuracy", 0);
                    cm.Driver = ao.GetIntField("Driver", 0);
                    cm.Gunlayer = ao.GetIntField("Gunlayer", 0);
                    cm.Leadership = ao.GetIntField("Leadership", 0);
                    cm.LeadershipStore = ao.GetIntField("LeadershipStore", 0);
                    cm.Scout = ao.GetIntField("Scout", 0);
                    cm.Intelligence = ao.GetIntField("Intelligence", 0);
                    cm.Experience = ao.GetIntField("Experience", 0);
                    cm.ExperienceBattle = ao.GetIntField("ExperienceBattle", 0);
                    cm.ExperienceBonus = ao.GetIntField("ExperienceBonus", 0);
                    cm.ExperiencePrevMission = ao.GetIntField("ExperiencePrevMission", 0);

                    // UnitSkills.writeObject writes two JavaBlockData blobs:
                    //   ann[1] = current rank.ID    (int32 BE) + awardCount    (int32 BE) + awardIDs[]
                    //   ann[2] = prev    oldRank.ID (int32 BE) + oldAwardCount (int32 BE) + oldAwardIDs[]
                    byte[] block = null;
                    if (ao.Annotations.Count > 1 && ao.Annotations[1] is JavaBlockData)
                        block = ((JavaBlockData)ao.Annotations[1]).Data;
                    else if (ao.Annotations.Count > 2 && ao.Annotations[2] is JavaBlockData)
                        block = ((JavaBlockData)ao.Annotations[2]).Data;

                    int rankId;
                    List<int> awardIds;
                    if (TryParseRankAndAwards(block, out rankId, out awardIds))
                    {
                        cm.RankId = rankId;
                        cm.AwardIds = awardIds;
                    }
                }
            }
            return cm;
        }

        private static bool TryParseRankAndAwards(byte[] block, out int rankId, out List<int> awardIds)
        {
            rankId = 0;
            awardIds = new List<int>();
            if (block == null || block.Length < 8) return false;
            rankId = ReadInt32BE(block, 0);
            int count = ReadInt32BE(block, 4);
            if (count < 0 || count > 64) count = 0;
            for (int i = 0; i < count; i++)
            {
                int off = 8 + i * 4;
                if (off + 4 > block.Length) break;
                awardIds.Add(ReadInt32BE(block, off));
            }
            return true;
        }

        private static int ReadInt32BE(byte[] b, int o)
        {
            return (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3];
        }

        private static void CollectTrueIndices(JavaArray arr, List<int> target)
        {
            if (arr == null || arr.Elements == null || target == null) return;
            for (int i = 0; i < arr.Elements.Length; i++)
            {
                if (arr.Elements[i] is bool && (bool)arr.Elements[i])
                    target.Add(i);
            }
        }

        // ClassificationTypes row indices (from coreJ.bin ClassificationTypes.<clinit>):
        //   0=artillery, 1=tanks, 2=car, 3=detachment, 4=armoredcar, 5=spg,
        //   6=hmg, 7=flak, 8=mortar, 9=fortification, 10=human, 11=planes,
        //   12=container, 13=howitzer, 14=helicopter.
        // DAMAGE_STAT cols: 0 = KILLED, 1 = CRUSHED.
        private const int RowHuman = 10;
        private static readonly int[] VehicleRows = new[] { 1, 2, 4, 5 };
        private static readonly int[] EmplacedRows = new[] { 0, 6, 7, 8, 13 };

        private static int[,] ExtractKillMatrix(JavaArray arr)
        {
            if (arr == null || arr.Elements == null) return null;
            int rows = arr.Elements.Length;
            int[,] mat = new int[rows, 2];
            for (int r = 0; r < rows; r++)
            {
                JavaArray row = arr.Elements[r] as JavaArray;
                if (row == null || row.Elements == null) continue;
                if (row.Elements.Length > 0 && row.Elements[0] is int) mat[r, 0] = (int)row.Elements[0];
                if (row.Elements.Length > 1 && row.Elements[1] is int) mat[r, 1] = (int)row.Elements[1];
            }
            return mat;
        }

        private static int[,] MaxKillMatrix(int[,] a, int[,] b)
        {
            if (b == null) return a;
            if (a == null) return b;
            int rows = Math.Max(a.GetLength(0), b.GetLength(0));
            int[,] res = new int[rows, 2];
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < 2; c++)
                {
                    int va = r < a.GetLength(0) ? a[r, c] : 0;
                    int vb = r < b.GetLength(0) ? b[r, c] : 0;
                    res[r, c] = Math.Max(va, vb);
                }
            }
            return res;
        }

        private static int SumKillMatrix(int[,] mat)
        {
            if (mat == null) return 0;
            int sum = 0;
            for (int r = 0; r < mat.GetLength(0); r++)
                sum += mat[r, 0] + mat[r, 1];
            return sum;
        }

        private static int HumanKillsFromMatrix(int[,] mat)
        {
            if (mat == null || mat.GetLength(0) <= RowHuman) return 0;
            return mat[RowHuman, 0] + mat[RowHuman, 1];
        }

        private static int VehicleKillsFromMatrix(int[,] mat)
        {
            return SumMatrixRows(mat, VehicleRows);
        }

        private static int EmplacedKillsFromMatrix(int[,] mat)
        {
            return SumMatrixRows(mat, EmplacedRows);
        }

        private static int SumMatrixRows(int[,] mat, int[] rows)
        {
            if (mat == null || rows == null) return 0;
            int maxR = mat.GetLength(0);
            int sum = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                int r = rows[i];
                if (r >= 0 && r < maxR) sum += mat[r, 0] + mat[r, 1];
            }
            return sum;
        }

        private static string ChildText(XmlElement parent, string name)
        {
            if (parent == null) return string.Empty;
            foreach (XmlNode n in parent.ChildNodes)
            {
                XmlElement el = n as XmlElement;
                if (el != null && string.Equals(el.Name, name, StringComparison.OrdinalIgnoreCase))
                    return (el.InnerText ?? string.Empty).Trim();
            }
            return string.Empty;
        }

        private static long ParseLong(string s)
        {
            long v;
            return long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0L;
        }

        private static bool ParseBool(string s)
        {
            bool v;
            return bool.TryParse(s, out v) && v;
        }

        private static int ParseIntToken(string text, string key)
        {
            Match m = Regex.Match(text, @"\b" + Regex.Escape(key) + @"=([\-]?\d+)", RegexOptions.IgnoreCase);
            int v;
            return m.Success && int.TryParse(m.Groups[1].Value, out v) ? v : 0;
        }

        private static string ParseStringToken(string text, string key)
        {
            Match m = Regex.Match(text, @"\b" + Regex.Escape(key) + @"=([A-Za-z0-9_]+)", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : string.Empty;
        }
    }
}
