using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using ToWRearmedEditor;

namespace ToWDynamicCampaign
{
    public sealed class TechUnitUnlockDef
    {
        public string UnitFullName;
        public string NameZh;
        public int MpCost;
        public int InitialVeteranLevel;
        public List<string> Tags = new List<string>();

        public TechUnitUnlockDef Clone()
        {
            return new TechUnitUnlockDef
            {
                UnitFullName = UnitFullName,
                NameZh = NameZh,
                MpCost = MpCost,
                InitialVeteranLevel = InitialVeteranLevel,
                Tags = Tags != null ? new List<string>(Tags) : new List<string>()
            };
        }
    }

    public sealed class TechSupportUnlockDef
    {
        public string SupportPreset;
        public string NameZh;
        public int ApCost;

        public TechSupportUnlockDef Clone()
        {
            return new TechSupportUnlockDef
            {
                SupportPreset = SupportPreset,
                NameZh = NameZh,
                ApCost = ApCost
            };
        }
    }

    public sealed class TechNodeDef
    {
        public string Id;
        public string NameZh;
        public string Line;           // Infantry, Artillery, Recon, MediumTank, HeavyTank, Support, Command
        public int Tier;              // 1..5 (X column)
        public int Row;               // Y lane within line
        public string NodeKind;       // Unit, Support, CommandCap
        public string UnitFullName;   // e.g. tanks/rus/t_34_mod_1941
        public string SupportPreset;  // e.g. Art_82mm_mod_1941_HE
        public List<TechUnitUnlockDef> UnlockedUnits = new List<TechUnitUnlockDef>();
        public List<TechSupportUnlockDef> UnlockedSupports = new List<TechSupportUnlockDef>();
        public int CommandCapBonus;   // Additional deploy points unlocked (Phase 2 T2.1.5)
        public int CommandUnitsBonus; // Additional max deploy unit slots unlocked
        public int RpCost;
        public int MpCost;
        public int ApCost;
        public int InitialVeteranLevel; // Optional: 0=default (1=regular); 2=veteran, 3=elite
        public List<string> Prerequisites = new List<string>();
        public List<string> Tags = new List<string>(); // Hidden unit classification tags (Infantry, Detachment, Light_Tank, Medium_Tank, Heavy_Tank, AT_gun, tow_AA_gun, motorized_AA_gun, MG, Artillery, ArmoredCar, SPG)
        public string Description;

        public List<TechUnitUnlockDef> GetEffectiveUnits()
        {
            List<TechUnitUnlockDef> result = new List<TechUnitUnlockDef>();
            if (UnlockedUnits != null && UnlockedUnits.Count > 0)
            {
                foreach (TechUnitUnlockDef u in UnlockedUnits)
                {
                    if (u == null || string.IsNullOrWhiteSpace(u.UnitFullName)) continue;
                    result.Add(new TechUnitUnlockDef
                    {
                        UnitFullName = u.UnitFullName.Trim(),
                        NameZh = !string.IsNullOrEmpty(u.NameZh) ? u.NameZh : NameZh,
                        MpCost = u.MpCost > 0 ? u.MpCost : MpCost,
                        InitialVeteranLevel = u.InitialVeteranLevel > 0 ? u.InitialVeteranLevel : InitialVeteranLevel,
                        Tags = (u.Tags != null && u.Tags.Count > 0)
                            ? new List<string>(u.Tags)
                            : (Tags != null ? new List<string>(Tags) : new List<string>())
                    });
                }
            }
            else if (!string.IsNullOrWhiteSpace(UnitFullName))
            {
                result.Add(new TechUnitUnlockDef
                {
                    UnitFullName = UnitFullName.Trim(),
                    NameZh = NameZh,
                    MpCost = MpCost,
                    InitialVeteranLevel = InitialVeteranLevel,
                    Tags = Tags != null ? new List<string>(Tags) : new List<string>()
                });
            }
            return result;
        }

        public List<TechSupportUnlockDef> GetEffectiveSupports()
        {
            List<TechSupportUnlockDef> result = new List<TechSupportUnlockDef>();
            if (UnlockedSupports != null && UnlockedSupports.Count > 0)
            {
                foreach (TechSupportUnlockDef s in UnlockedSupports)
                {
                    if (s == null || string.IsNullOrWhiteSpace(s.SupportPreset)) continue;
                    result.Add(new TechSupportUnlockDef
                    {
                        SupportPreset = s.SupportPreset.Trim(),
                        NameZh = !string.IsNullOrEmpty(s.NameZh) ? s.NameZh : NameZh,
                        ApCost = s.ApCost > 0 ? s.ApCost : ApCost
                    });
                }
            }
            else if (!string.IsNullOrWhiteSpace(SupportPreset))
            {
                result.Add(new TechSupportUnlockDef
                {
                    SupportPreset = SupportPreset.Trim(),
                    NameZh = NameZh,
                    ApCost = ApCost
                });
            }
            return result;
        }
    }

    public sealed class FactionConfig
    {
        public string Id;               // RUS / GER
        public string NameZh;
        public string CountryCode;      // rus / ger
        public string HumanUnitTank;    // human/rus/tankman
        public string HumanUnitInf;     // human/rus/infantry
        public string NamePreset;       // Name.Rus.Male
        public string LastNamePreset;   // LastName.Rus.Male
        public string DefaultRankCmd;   // starshiy_leitenant / unteroffizier
        public string DefaultRankCrew;  // ryadovoy / schutze
        public List<string> StarterTechIds = new List<string>();
        public List<string> StarterRosterUnits = new List<string>();
        public List<TechNodeDef> TechTree = new List<TechNodeDef>();
    }

    public sealed class MapEntryDef
    {
        public string Id;               // e.g. Kursk_Map_01_rus
        public string NameZh;
        public string GeneratorFolder;  // folder name under <GameRoot>\Generator\
        public string MapName;          // <Map> inside XML
        public string TerrainTag;       // 平原 / 村镇 / 丘陵 / 河谷 / 林地
        public string WeatherDefault;
        public bool HasAttack;
        public bool HasDefend;
    }

    public sealed class TheaterConfig
    {
        public string Id;               // eastern_front
        public string NameZh;
        public List<string> Factions = new List<string>();
        public List<MapEntryDef> Maps = new List<MapEntryDef>();
    }

    public sealed class CrewMemberState
    {
        public int SlotIndex;
        public string Job = string.Empty;
        public string HumanUnitPath = string.Empty;

        // Identity (persisted across battles via Mission.xml <Person> + <HumanSkin>)
        public string PresetName = string.Empty;
        public string NameKey = string.Empty;
        public string FirstName = string.Empty;
        public string PresetLastName = string.Empty;
        public string LastNameKey = string.Empty;
        public string LastName = string.Empty;
        public string PresetFace = string.Empty;
        public string HeadSkinName = string.Empty;
        public string HumanSkin = string.Empty;

        // Rank, Level, Skills & Medals (persisted across battles via Mission.xml <Skills>)
        public string Rank = string.Empty;
        public int RankId;
        public int Level;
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
        public List<int> AwardIds = new List<int>();

        // Lifetime stats
        public int Kills;
        public int HumanKills;
        public int VehicleKills;
        public int LightVehicleKills;
        public int TankKills;
        public int SpgKills;
        public int EmplacedKills;
        public int Captures;
        public int MissionsCarried;
        public int Health = 100;
        public bool Alive = true;
        public bool IsFreshRecruit;
        public int FallenOnDay;

        public string FullNameDisplay
        {
            get
            {
                string n = ((FirstName ?? "") + " " + (LastName ?? "")).Trim();
                return n.Length > 0 ? n : Loc.T(IsFreshRecruit ? "common.fresh_recruit" : "common.unknown");
            }
        }

        public CrewMemberState Clone()
        {
            CrewMemberState c = new CrewMemberState();
            c.SlotIndex = SlotIndex;
            c.Job = Job;
            c.HumanUnitPath = HumanUnitPath;
            c.PresetName = PresetName;
            c.NameKey = NameKey;
            c.FirstName = FirstName;
            c.PresetLastName = PresetLastName;
            c.LastNameKey = LastNameKey;
            c.LastName = LastName;
            c.PresetFace = PresetFace;
            c.HeadSkinName = HeadSkinName;
            c.HumanSkin = HumanSkin;
            c.Rank = Rank;
            c.RankId = RankId;
            c.Level = Level;
            c.Accuracy = Accuracy;
            c.Driver = Driver;
            c.Gunlayer = Gunlayer;
            c.Leadership = Leadership;
            c.LeadershipStore = LeadershipStore;
            c.Scout = Scout;
            c.Intelligence = Intelligence;
            c.Experience = Experience;
            c.ExperienceBattle = ExperienceBattle;
            c.ExperienceBonus = ExperienceBonus;
            c.ExperiencePrevMission = ExperiencePrevMission;
            if (AwardIds != null) c.AwardIds = new List<int>(AwardIds);
            c.Kills = Kills;
            c.HumanKills = HumanKills;
            c.VehicleKills = VehicleKills;
            c.LightVehicleKills = LightVehicleKills;
            c.TankKills = TankKills;
            c.SpgKills = SpgKills;
            c.EmplacedKills = EmplacedKills;
            c.Captures = Captures;
            c.MissionsCarried = MissionsCarried;
            c.Health = Health;
            c.Alive = Alive;
            c.IsFreshRecruit = IsFreshRecruit;
            c.FallenOnDay = FallenOnDay;
            return c;
        }
    }

    public sealed class DamagedPartState
    {
        public int PartIndex;
        public string SectionName = string.Empty;
        public string PartType = string.Empty;
        public string DisplayName = string.Empty;
        public bool IsCritical;
        public int RepairCostPct;
        public int RepairApCost; // RP repair cost (kept field name for JSON backward compatibility)
        public int DamagedOnDay;
    }

    public sealed class VehicleDamageRecord
    {
        public int Day;
        public string Mode = string.Empty;
        public string MapNameZh = string.Empty;
        public string EventType = string.Empty;   // 战损 / 维修 / 缴获 / 击毁
        public string Severity = string.Empty;    // 完好 / 轻伤 / 中伤 / 重创 / 击毁报废
        public int CrewBefore;
        public int CrewAfter;
        public int CrewLost;
        public List<string> DamagedParts = new List<string>();
        public int RepairApCost;
        public string Note = string.Empty;
        public string TimestampUtc = string.Empty;
    }

    public sealed class VehiclePaintNumber
    {
        public string Name = string.Empty;
        public int Number;
    }

    public sealed class RosterUnit
    {
        public string Id;               // DC_U0001
        public string FullName;         // tanks/rus/t_34_mod_1941
        public string DisplayName;
        public string Classification;
        public string Country;
        public int BaseCost;
        public int MaxCrew;
        public int CurrentCrew;
        public bool Deployed = true;
        public string Status = "Active"; // Active / Damaged / Reserve
        public int DamageRepairPct;      // Percentage of BaseCost (0..85)
        public string DamageSeverity = string.Empty; // "" / "25%" / legacy severity
        public string DamageSummary = string.Empty;
        public List<string> DamagedParts = new List<string>();
        public List<DamagedPartState> BrokenParts = new List<DamagedPartState>();
        public List<VehicleDamageRecord> DamageHistory = new List<VehicleDamageRecord>();
        public int VeteranLevel;         // 0=novice, 1=regular, 2=veteran, 3=elite
        public int Kills;
        public int HumanKills;
        public int VehicleKills;
        public int LightVehicleKills;
        public int TankKills;
        public int SpgKills;
        public int EmplacedKills;
        public int Captures;
        public int TotalLossesMen;
        public int BattlesSurvived;
        public bool IsCaptured;
        public string LeadPersonName = string.Empty;
        public string TacticalNumber = string.Empty;
        public List<VehiclePaintNumber> PaintNumbers = new List<VehiclePaintNumber>();
        public List<CrewMemberState> Crew = new List<CrewMemberState>();
        public List<CrewMemberState> FallenCrew = new List<CrewMemberState>();

        public string VeteranLabelZh
        {
            get { return Loc.VetLabel(VeteranLevel); }
        }

        public string EngineCrewLevel
        {
            get
            {
                if (VeteranLevel >= 3) return "elite";
                if (VeteranLevel == 2) return "veteran";
                if (VeteranLevel == 1) return "regular";
                return "novice";
            }
        }
    }

    public sealed class SupportSlot
    {
        public string TechId;
        public string Preset;
        public string DisplayName;
        public string Country;
        public int Charges;
        public int MaxCharges = 3;
        public int ApPerCharge = 35;
        public float Delay = 5f;
        public float Timeout = 60f;
        public float Calldown = 110f;
    }

    public sealed class MissionEnemyHeavyManifest
    {
        public string GroupName = string.Empty;
        public string FullName = string.Empty;
        public string DisplayName = string.Empty;
        public string Classification = string.Empty;
        public string Category = string.Empty; // Vehicle / Emplaced
    }

    public sealed class BattleUnitLossRecord
    {
        public string UnitId = string.Empty;
        public string DisplayName = string.Empty;
        public string FullName = string.Empty;
        public string Classification = string.Empty;
        public string Outcome = string.Empty; // Lost / Damaged
        public int CrewBefore;
        public int CrewAfter;
        public int VeteranLevel;
        public int BattlesSurvived;
        public int Kills;
        public string LeadPersonName = string.Empty;
        public string DamageSeverity = string.Empty;
        public string DamageSummary = string.Empty;
    }

    public sealed class BattleFallenSoldierRecord
    {
        public string UnitId = string.Empty;
        public string UnitDisplayName = string.Empty;
        public string HumanUnitPath = string.Empty;
        public string Country = string.Empty;
        public string FullName = string.Empty;
        public string Job = string.Empty;
        public string Rank = string.Empty;
        public int RankId;
        public int Level;
        public int MissionsCarried;
        public int Kills;
        public int HumanKills;
        public int VehicleKills;
        public int LightVehicleKills;
        public int TankKills;
        public int SpgKills;
        public int EmplacedKills;
        public int Captures;
        public List<int> AwardIds = new List<int>();
        public bool UnitLost;
    }

    public sealed class BattleDestroyedEquipmentRecord
    {
        public string FullName = string.Empty;
        public string DisplayName = string.Empty;
        public string Classification = string.Empty;
        public string Category = string.Empty; // Vehicle / Emplaced
        public int Count;
    }

    public sealed class BattleRecord
    {
        public int Day;
        public string Mode;          // ATTACK / DEFENSE
        public string MapId;
        public string MapNameZh;
        public bool Victory;
        public int PlayerDeployed;
        public int PlayerLost;
        public int PlayerDamaged;
        public List<string> DamagedDetails = new List<string>();
        public List<BattleUnitLossRecord> LostUnits = new List<BattleUnitLossRecord>();
        public List<BattleUnitLossRecord> DamagedUnits = new List<BattleUnitLossRecord>();
        public List<BattleFallenSoldierRecord> FallenSoldiers = new List<BattleFallenSoldierRecord>();
        public List<BattleDestroyedEquipmentRecord> DestroyedEnemyEquipment = new List<BattleDestroyedEquipmentRecord>();
        public int EnemyKills;
        public int EnemyHumanKills;
        public int EnemyVehicleKills;
        public int EnemyEmplacedKills;
        public int PlayerMenLost;
        public int PlayerVehiclesLost;
        public int PlayerEmplacedLost;
        public int CapturedCount;
        public int MpEarned;
        public int RpEarned;
        public int ApEarned;
        public string TimestampUtc;
    }

    public sealed class CampaignState
    {
        public string CampaignId;
        public string CampaignName;
        public string TheaterId = "eastern_front";
        public string PlayerFactionId = "RUS";
        public string EnemyFactionId = "GER";
        public string Difficulty = "Normal"; // Easy / Normal / Hard
        public string OverlayModName = string.Empty;
        public int RandomSeed;

        public int CurrentDay = 1;
        public string CurrentMode = "ATTACK"; // ATTACK / DEFENSE
        public string CurrentMapId = string.Empty;
        public string CurrentEnemyDoctrine = "综合战斗群";
        public bool CurrentMissionGenerated;
        public string LastMissionSaveWatermark = string.Empty;

        public int TotalWins;
        public int TotalLosses;
        public int TotalKills;
        public int TotalHumanKills;
        public int TotalVehicleKills;
        public int TotalEmplacedKills;
        public int TotalMenLost;
        public int TotalVehiclesLost;
        public int TotalEmplacedLost;

        public int EconomyVersion; // 0=legacy (MP/RP/AP), 2=RP(Resources)/TP(Tech)/MP(Manpower)
        public int Mp = 300;       // Resource Points (RP) — JSON field kept for save compatibility
        public int Rp = 6;         // Tech Points (TP)
        public int Ap = 70;        // Manpower (MP)

        [ScriptIgnore]
        public int ResourcePoints { get { return Mp; } set { Mp = value; } }

        [ScriptIgnore]
        public int TechPoints { get { return Rp; } set { Rp = value; } }

        [ScriptIgnore]
        public int Manpower { get { return Ap; } set { Ap = value; } }

        public int BaseDeployCapCp = 30;
        public int BaseDeployCapPoints = 900; // legacy field kept for old JSON compatibility (unused for deployment cap)
        public int BaseDeployCapUnits = 16;

        public int NextUnitSeq = 1;
        public List<string> RecentMapIds = new List<string>();
        public List<string> UnlockedTechIds = new List<string>();
        public int EnemyTp = 0;
        public string EnemyTechFocus = string.Empty;
        public string EnemyPendingTechId = string.Empty;
        public List<string> EnemyUnlockedTechIds = new List<string>();
        public List<RosterUnit> Roster = new List<RosterUnit>();
        public List<SupportSlot> Supports = new List<SupportSlot>();
        public List<BattleRecord> History = new List<BattleRecord>();
        public List<MissionEnemyHeavyManifest> CurrentMissionEnemyHeavy = new List<MissionEnemyHeavyManifest>();

        public string NextRosterId()
        {
            string id = string.Format("DC_U{0:0000}", NextUnitSeq);
            NextUnitSeq++;
            return id;
        }
    }

    public sealed class CapturedLootItem
    {
        public string FullName;
        public string DisplayName;
        public string Classification;
        public string Country;
        public int EstimatedCost;
        public int CrewCount;
        public int SellMpValue;
        public bool KeepInRoster = true;
        public string TacticalNumber = string.Empty;
        public List<VehiclePaintNumber> PaintNumbers = new List<VehiclePaintNumber>();
        public List<CrewMemberState> CapturedCrew = new List<CrewMemberState>();
        public List<DamagedPartState> BrokenParts = new List<DamagedPartState>();
    }

    public sealed class UnitBattleOutcome
    {
        public string RosterId;
        public string DisplayName;
        public string FullName;
        public string Outcome; // Survived / Damaged / Lost
        public int DamageRepairPct;
        public string DamageSeverity = string.Empty; // 完好 / "25%" / 击毁报废
        public string DamageSummary = string.Empty;
        public List<string> DamagedParts = new List<string>();
        public List<DamagedPartState> BrokenParts = new List<DamagedPartState>();
        public int EstimatedRepairAp;
        public int CrewBefore;
        public int CrewAfter;
        public int KillsDelta;
        public int HumanKillsDelta;
        public int VehicleKillsDelta;
        public int LightVehicleKillsDelta;
        public int TankKillsDelta;
        public int SpgKillsDelta;
        public int EmplacedKillsDelta;
        public int CapturesDelta;
        public int MenLostDelta;
        public int OldVetLevel;
        public int NewVetLevel;
        public string LeadPersonName;
        public string TacticalNumber = string.Empty;
        public List<VehiclePaintNumber> PaintNumbers = new List<VehiclePaintNumber>();
        public List<CrewMemberState> SurvivingCrew = new List<CrewMemberState>();
        public List<CrewMemberState> FallenCrew = new List<CrewMemberState>();
    }

    public sealed class AfterActionReport
    {
        public int Day;
        public string Mode;
        public string MapId;
        public string SourceSaveDir;
        public bool AutoDetected;
        public bool Victory;
        public int TotalEnemyKills;
        public int TotalEnemyHumanKills;
        public int TotalEnemyVehicleKills;
        public int TotalEnemyEmplacedKills;
        public int TotalPlayerMenLost;
        public int TotalPlayerVehiclesLost;
        public int TotalPlayerEmplacedLost;
        public int MpReward;
        public int RpReward;
        public int ApReward;
        public List<UnitBattleOutcome> UnitOutcomes = new List<UnitBattleOutcome>();
        public List<CapturedLootItem> CapturedLoot = new List<CapturedLootItem>();
        public List<BattleDestroyedEquipmentRecord> DestroyedEnemyEquipment = new List<BattleDestroyedEquipmentRecord>();
        public bool HasSupportTelemetry;
        public int RemainingMortarCalls;
        public int RemainingArtilleryCalls;
        public int RemainingAirCalls;
        public string DiagnosticsNote = string.Empty;
    }

    public static class DcJson
    {
        private static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            return ser;
        }

        public static string Serialize<T>(T obj)
        {
            return PrettyPrint(CreateSerializer().Serialize(obj));
        }

        public static T Deserialize<T>(string json)
        {
            return CreateSerializer().Deserialize<T>(json);
        }

        public static void SaveFile<T>(string path, T obj)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            byte[] bytes = new UTF8Encoding(false).GetBytes(Serialize(obj));
            TextFile.WriteBytesAtomic(path, bytes);
        }

        public static T LoadFile<T>(string path)
        {
            string text = File.ReadAllText(path, Encoding.UTF8);
            return Deserialize<T>(text);
        }

        private static string PrettyPrint(string json)
        {
            if (string.IsNullOrEmpty(json)) return json;
            StringBuilder sb = new StringBuilder(json.Length * 2);
            bool inString = false;
            bool escaped = false;
            int indent = 0;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    sb.Append(c);
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    sb.Append(c);
                }
                else if (c == '{' || c == '[')
                {
                    sb.Append(c);
                    sb.Append("\r\n");
                    indent++;
                    sb.Append(' ', indent * 2);
                }
                else if (c == '}' || c == ']')
                {
                    sb.Append("\r\n");
                    indent = Math.Max(0, indent - 1);
                    sb.Append(' ', indent * 2);
                    sb.Append(c);
                }
                else if (c == ',')
                {
                    sb.Append(c);
                    sb.Append("\r\n");
                    sb.Append(' ', indent * 2);
                }
                else if (c == ':')
                {
                    sb.Append(": ");
                }
                else if (!char.IsWhiteSpace(c))
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }
    }

    public sealed class CampaignStateStore
    {
        public readonly string SavesRoot;

        public CampaignStateStore(string savesRoot)
        {
            SavesRoot = savesRoot;
            Directory.CreateDirectory(SavesRoot);
        }

        public string GetCampaignDir(string campaignId)
        {
            return Path.Combine(SavesRoot, SanitizeName(campaignId));
        }

        public string GetStatePath(string campaignId)
        {
            return Path.Combine(GetCampaignDir(campaignId), "state.json");
        }

        public void Save(CampaignState state, bool createDaySnapshot)
        {
            string dir = GetCampaignDir(state.CampaignId);
            Directory.CreateDirectory(dir);
            DcJson.SaveFile(GetStatePath(state.CampaignId), state);

            if (createDaySnapshot)
            {
                string snapDir = Path.Combine(dir, "snapshots");
                Directory.CreateDirectory(snapDir);
                string snapPath = Path.Combine(snapDir, string.Format("day_{0:000}.json", state.CurrentDay));
                DcJson.SaveFile(snapPath, state);
            }
        }

        public CampaignState Load(string campaignId)
        {
            string path = GetStatePath(campaignId);
            if (!File.Exists(path)) return null;
            CampaignState st = DcJson.LoadFile<CampaignState>(path);
            CampaignEngine.MigrateEconomyIfNeeded(st);
            return st;
        }

        public List<CampaignState> ListAll()
        {
            List<CampaignState> list = new List<CampaignState>();
            if (!Directory.Exists(SavesRoot)) return list;
            foreach (string dir in Directory.GetDirectories(SavesRoot))
            {
                string path = Path.Combine(dir, "state.json");
                if (!File.Exists(path)) continue;
                try
                {
                    CampaignState st = DcJson.LoadFile<CampaignState>(path);
                    if (st != null)
                    {
                        CampaignEngine.MigrateEconomyIfNeeded(st);
                        list.Add(st);
                    }
                }
                catch
                {
                }
            }
            return list;
        }

        public List<int> ListSnapshotDays(string campaignId)
        {
            List<int> days = new List<int>();
            string snapDir = Path.Combine(GetCampaignDir(campaignId), "snapshots");
            if (!Directory.Exists(snapDir)) return days;
            foreach (string f in Directory.GetFiles(snapDir, "day_*.json"))
            {
                string name = Path.GetFileNameWithoutExtension(f);
                int d;
                if (name.StartsWith("day_") && int.TryParse(name.Substring(4), out d))
                    days.Add(d);
            }
            days.Sort();
            return days;
        }

        public CampaignState LoadSnapshot(string campaignId, int day)
        {
            string snapPath = Path.Combine(
                Path.Combine(GetCampaignDir(campaignId), "snapshots"),
                string.Format("day_{0:000}.json", day));
            if (!File.Exists(snapPath)) return null;
            CampaignState st = DcJson.LoadFile<CampaignState>(snapPath);
            CampaignEngine.MigrateEconomyIfNeeded(st);
            return st;
        }

        public void DeleteCampaign(string campaignId)
        {
            string dir = GetCampaignDir(campaignId);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private static string SanitizeName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "campaign";
            StringBuilder sb = new StringBuilder();
            foreach (char c in raw)
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(c);
                else sb.Append('_');
            }
            return sb.Length > 0 ? sb.ToString() : "campaign";
        }
    }
}
