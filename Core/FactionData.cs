using System;
using System.Collections.Generic;
using System.IO;
using ToWRearmedEditor;

namespace ToWDynamicCampaign
{
    public static class FactionData
    {
        public static void EnsureDefaultDataFiles(string dataRoot)
        {
            if (string.IsNullOrEmpty(dataRoot)) return;
            string factionsDir = Path.Combine(dataRoot, "Factions");
            string theatersDir = Path.Combine(dataRoot, "Theaters");
            string rusPath = Path.Combine(factionsDir, "rus.json");
            string gerPath = Path.Combine(factionsDir, "ger.json");
            string eastPath = Path.Combine(theatersDir, "eastern_front.json");
            string allEuropePath = Path.Combine(theatersDir, "all_europe.json");

            if (File.Exists(rusPath) && File.Exists(gerPath) && File.Exists(eastPath) && File.Exists(allEuropePath))
                return;

            try
            {
                Directory.CreateDirectory(factionsDir);
                Directory.CreateDirectory(theatersDir);
                if (!File.Exists(rusPath)) DcJson.SaveFile(rusPath, BuildDefaultRusFaction());
                if (!File.Exists(gerPath)) DcJson.SaveFile(gerPath, BuildDefaultGerFaction());
                if (!File.Exists(eastPath)) DcJson.SaveFile(eastPath, BuildDefaultEasternFrontTheater());
                if (!File.Exists(allEuropePath)) DcJson.SaveFile(allEuropePath, BuildDefaultAllEuropeTheater());
            }
            catch
            {
                // Read-only app folder: LoadFaction/LoadTheater fall back to built-in defaults in memory.
            }
        }

        public static FactionConfig LoadFaction(string dataRoot, string factionId)
        {
            EnsureDefaultDataFiles(dataRoot);
            string path = Path.Combine(Path.Combine(dataRoot, "Factions"), factionId.ToLowerInvariant() + ".json");
            FactionConfig fac = File.Exists(path)
                ? DcJson.LoadFile<FactionConfig>(path)
                : (string.Equals(factionId, "GER", StringComparison.OrdinalIgnoreCase)
                    ? BuildDefaultGerFaction()
                    : BuildDefaultRusFaction());
            FlattenLanesIfNeeded(fac);
            return fac;
        }

        /// <summary>
        /// Migrates legacy lane-grouped tech trees (where Row is relative to Line) into a single
        /// category-free unified grid with unique global Row indices, preserving visual positions.
        /// </summary>
        public static bool FlattenLanesIfNeeded(FactionConfig faction)
        {
            if (faction == null || faction.TechTree == null || faction.TechTree.Count == 0) return false;
            bool hasAnyLine = false;
            foreach (TechNodeDef n in faction.TechTree)
            {
                if (!string.IsNullOrEmpty(n.Line)) { hasAnyLine = true; break; }
            }
            if (!hasAnyLine) return false;

            string[] order = new[] { "Infantry", "Artillery", "Recon", "MediumTank", "HeavyTank", "Support", "Command" };
            Dictionary<string, List<TechNodeDef>> buckets = new Dictionary<string, List<TechNodeDef>>(StringComparer.OrdinalIgnoreCase);
            List<string> bucketOrder = new List<string>();
            foreach (string l in order)
            {
                buckets[l] = new List<TechNodeDef>();
                bucketOrder.Add(l);
            }
            foreach (TechNodeDef n in faction.TechTree)
            {
                string key = string.IsNullOrEmpty(n.Line) ? "Infantry" : n.Line;
                if (!buckets.ContainsKey(key))
                {
                    buckets[key] = new List<TechNodeDef>();
                    bucketOrder.Add(key);
                }
                buckets[key].Add(n);
            }

            int globalRowOffset = 0;
            foreach (string key in bucketOrder)
            {
                List<TechNodeDef> nodes = buckets[key];
                if (nodes.Count == 0) continue;
                int maxLocalRow = 0;
                foreach (TechNodeDef n in nodes)
                {
                    if (n.Row > maxLocalRow) maxLocalRow = n.Row;
                }
                foreach (TechNodeDef n in nodes)
                {
                    n.Row = globalRowOffset + Math.Max(0, n.Row);
                    n.Line = string.Empty;
                }
                globalRowOffset += maxLocalRow + 1;
            }
            return true;
        }

        /// <summary>
        /// Syncs every Unit node's MpCost directly to its real Data\Units\...\unit.ini [Base] Cost.
        /// Returns the number of nodes whose cost was updated.
        /// </summary>
        public static int SyncCostsFromCatalog(FactionConfig faction, UnitCatalog catalog)
        {
            if (faction == null || catalog == null || faction.TechTree == null) return 0;
            int updated = 0;
            foreach (TechNodeDef n in faction.TechTree)
            {
                if (!string.Equals(n.NodeKind, "Unit", StringComparison.OrdinalIgnoreCase)) continue;
                if (n.UnlockedUnits != null && n.UnlockedUnits.Count > 0)
                {
                    foreach (TechUnitUnlockDef ue in n.UnlockedUnits)
                    {
                        if (ue == null || string.IsNullOrWhiteSpace(ue.UnitFullName)) continue;
                        UnitCatalogEntry u = catalog.Find(ue.UnitFullName);
                        if (u != null && u.Cost > 0 && ue.MpCost != u.Cost)
                        {
                            ue.MpCost = u.Cost;
                            updated++;
                        }
                    }
                    continue;
                }
                UnitCatalogEntry uSingle = catalog.Find(n.UnitFullName);
                if (uSingle != null && uSingle.Cost > 0)
                {
                    if (n.MpCost != uSingle.Cost)
                    {
                        n.MpCost = uSingle.Cost;
                        n.ApCost = Math.Max(5, uSingle.Cost / 8);
                        updated++;
                    }
                }
            }
            return updated;
        }

        public static List<string> ListFactionIds(string dataRoot)
        {
            EnsureDefaultDataFiles(dataRoot);
            List<string> ids = new List<string>();
            string factionsDir = Path.Combine(dataRoot, "Factions");
            foreach (string f in Directory.GetFiles(factionsDir, "*.json"))
            {
                string id = Path.GetFileNameWithoutExtension(f);
                if (!string.IsNullOrEmpty(id)) ids.Add(id.ToUpperInvariant());
            }
            ids.Sort(StringComparer.OrdinalIgnoreCase);
            return ids;
        }

        public static string GetFactionPath(string dataRoot, string factionId)
        {
            return Path.Combine(Path.Combine(dataRoot, "Factions"), factionId.ToLowerInvariant() + ".json");
        }

        public static string SaveFaction(string dataRoot, FactionConfig faction, BackupManager backups)
        {
            string factionsDir = Path.Combine(dataRoot, "Factions");
            Directory.CreateDirectory(factionsDir);
            string path = GetFactionPath(dataRoot, faction.Id);
            string backupPath = null;
            if (File.Exists(path) && backups != null)
            {
                string session = backups.NewSession();
                backupPath = backups.BackupFile(session, dataRoot, path);
            }
            DcJson.SaveFile(path, faction);
            return backupPath;
        }

        public static TheaterConfig LoadTheater(string dataRoot, string theaterId)
        {
            EnsureDefaultDataFiles(dataRoot);
            string normId = string.IsNullOrEmpty(theaterId) ? "eastern_front" : theaterId.Trim().ToLowerInvariant();
            string path = Path.Combine(Path.Combine(dataRoot, "Theaters"), normId + ".json");
            if (File.Exists(path)) return DcJson.LoadFile<TheaterConfig>(path);
            if (string.Equals(normId, "all_europe", StringComparison.OrdinalIgnoreCase))
                return BuildDefaultAllEuropeTheater();
            return BuildDefaultEasternFrontTheater();
        }

        public static List<string> ValidateFaction(FactionConfig faction, UnitCatalog catalog, SupportPresetCatalog supports)
        {
            List<string> errors = new List<string>();
            if (faction == null) { errors.Add("Faction is null."); return errors; }

            Dictionary<string, TechNodeDef> byId = new Dictionary<string, TechNodeDef>(StringComparer.OrdinalIgnoreCase);
            foreach (TechNodeDef n in faction.TechTree)
            {
                if (string.IsNullOrEmpty(n.Id)) { errors.Add("Tech node has empty Id."); continue; }
                if (byId.ContainsKey(n.Id)) errors.Add("Duplicate tech Id: " + n.Id);
                else byId[n.Id] = n;

                if (string.Equals(n.NodeKind, "Unit", StringComparison.OrdinalIgnoreCase))
                {
                    List<TechUnitUnlockDef> units = n.GetEffectiveUnits();
                    if (units.Count == 0)
                    {
                        errors.Add("Unit node has no unit entries: " + n.Id);
                    }
                    else
                    {
                        foreach (TechUnitUnlockDef u in units)
                        {
                            if (catalog != null && catalog.Find(u.UnitFullName) == null)
                                errors.Add("Missing unit in game Data\\Units: " + n.Id + " -> " + u.UnitFullName);
                        }
                    }
                }
                else if (string.Equals(n.NodeKind, "Support", StringComparison.OrdinalIgnoreCase))
                {
                    List<TechSupportUnlockDef> sups = n.GetEffectiveSupports();
                    if (sups.Count == 0)
                    {
                        errors.Add("Support node has no support presets: " + n.Id);
                    }
                    else
                    {
                        foreach (TechSupportUnlockDef s in sups)
                        {
                            if (supports != null && supports.Presets.Count > 0 && supports.Find(s.SupportPreset) == null)
                                errors.Add("Missing support preset in support.ini: " + n.Id + " -> " + s.SupportPreset);
                        }
                    }
                }
            }

            // DAG cycle check + prerequisite existence check
            Dictionary<string, int> color = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (TechNodeDef n in faction.TechTree)
            {
                if (n.Prerequisites != null)
                {
                    foreach (string pre in n.Prerequisites)
                    {
                        if (!byId.ContainsKey(pre))
                            errors.Add("Tech " + n.Id + " references unknown prerequisite: " + pre);
                    }
                }
                if (!color.ContainsKey(n.Id) && HasCycle(n.Id, byId, color))
                    errors.Add("Cycle detected in tech tree involving: " + n.Id);
            }

            HashSet<string> starterUnitPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string st in faction.StarterTechIds)
            {
                TechNodeDef stNode;
                if (!byId.TryGetValue(st, out stNode))
                {
                    errors.Add("StarterTechId not found: " + st);
                }
                else if (string.Equals(stNode.NodeKind, "Unit", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (TechUnitUnlockDef u in stNode.GetEffectiveUnits())
                    {
                        if (!string.IsNullOrEmpty(u.UnitFullName))
                            starterUnitPaths.Add(UnitCatalog.NormalizeFullName(u.UnitFullName));
                    }
                }
            }

            if (faction.StarterRosterUnits != null)
            {
                foreach (string su in faction.StarterRosterUnits)
                {
                    string norm = UnitCatalog.NormalizeFullName(su);
                    if (string.IsNullOrEmpty(norm))
                    {
                        errors.Add("StarterRosterUnits contains empty entry.");
                        continue;
                    }
                    if (catalog != null && catalog.Find(norm) == null)
                        errors.Add("StarterRosterUnit missing in Data\\Units: " + su);
                    if (!starterUnitPaths.Contains(norm))
                        errors.Add("StarterRosterUnit not unlocked by StarterTechIds: " + su);
                }
            }
            return errors;
        }

        private static bool HasCycle(string id, Dictionary<string, TechNodeDef> byId, Dictionary<string, int> color)
        {
            color[id] = 1;
            TechNodeDef node;
            if (byId.TryGetValue(id, out node) && node.Prerequisites != null)
            {
                foreach (string pre in node.Prerequisites)
                {
                    int c;
                    if (!color.TryGetValue(pre, out c)) c = 0;
                    if (c == 1) return true;
                    if (c == 0 && byId.ContainsKey(pre) && HasCycle(pre, byId, color)) return true;
                }
            }
            color[id] = 2;
            return false;
        }

        private static TechNodeDef UnitNode(string id, string nameZh, string line, int tier, int row, string fullName, int rp, int mp, string desc, params string[] prereqs)
        {
            TechNodeDef n = new TechNodeDef();
            n.Id = id;
            n.NameZh = nameZh;
            n.Line = line;
            n.Tier = tier;
            n.Row = row;
            n.NodeKind = "Unit";
            n.UnitFullName = fullName;
            n.RpCost = rp;
            n.MpCost = mp;
            n.ApCost = Math.Max(10, mp / 8);
            n.Description = desc;
            if (prereqs != null) n.Prerequisites.AddRange(prereqs);
            return n;
        }

        private static TechNodeDef SupportNode(string id, string nameZh, int tier, int row, string preset, int rp, int apCost, string desc, params string[] prereqs)
        {
            TechNodeDef n = new TechNodeDef();
            n.Id = id;
            n.NameZh = nameZh;
            n.Line = "Support";
            n.Tier = tier;
            n.Row = row;
            n.NodeKind = "Support";
            n.SupportPreset = preset;
            n.RpCost = rp;
            n.MpCost = 0;
            n.ApCost = apCost;
            n.Description = desc;
            if (prereqs != null) n.Prerequisites.AddRange(prereqs);
            return n;
        }

        private static TechNodeDef CommandNode(string id, string nameZh, int tier, int row, int rp, int capPtsBonus, int capUnitsBonus, string desc, params string[] prereqs)
        {
            TechNodeDef n = new TechNodeDef();
            n.Id = id;
            n.NameZh = nameZh;
            n.Line = "Command";
            n.Tier = tier;
            n.Row = row;
            n.NodeKind = "CommandCap";
            n.RpCost = rp;
            n.CommandCapBonus = capPtsBonus;
            n.CommandUnitsBonus = capUnitsBonus;
            n.Description = desc;
            if (prereqs != null) n.Prerequisites.AddRange(prereqs);
            return n;
        }

        public static FactionConfig BuildDefaultRusFaction()
        {
            FactionConfig f = new FactionConfig();
            f.Id = "RUS";
            f.NameZh = "苏联工农红军 (USSR 1941-1945)";
            f.CountryCode = "rus";
            f.HumanUnitTank = "human/rus/tankman";
            f.HumanUnitInf = "human/rus/infantry";
            f.NamePreset = "Name.Rus.Male";
            f.LastNamePreset = "LastName.Rus.Male";
            f.DefaultRankCmd = "starshiy_leitenant";
            f.DefaultRankCrew = "ryadovoy";

            f.StarterTechIds.AddRange(new[] { "rus_inf_rifle", "rus_at_45_38", "rus_recon_ba64", "rus_lt_t60", "rus_hmg_maxim" });
            f.StarterRosterUnits.AddRange(new[]
            {
                "detachment/rus/infantry_detachment",
                "detachment/rus/infantry_detachment",
                "artillery/rus/45mm_at_gun_mod_1938",
                "tanks/rus/t_60",
                "armoredcar/rus/ba_64"
            });

            List<TechNodeDef> t = f.TechTree;
            // Line 1: Infantry (MpCost = real unit.ini Cost, auto-synced at runtime)
            t.Add(UnitNode("rus_inf_rifle", "红军步枪班", "Infantry", 1, 0, "detachment/rus/infantry_detachment", 0, 29, "基础步兵班组，用于占点与阵地防御"));
            t.Add(UnitNode("rus_inf_atr", "反坦克枪班", "Infantry", 1, 1, "detachment/rus/infantry_antitank_rifle_detachment", 2, 31, "配备 PTRD/PTRS 反坦克步枪，专克轻甲", "rus_inf_rifle"));
            t.Add(UnitNode("rus_inf_smg", "冲锋枪突击班", "Infantry", 2, 0, "detachment/rus/assault_group_41_43", 4, 44, "全员波波沙近战突击，清点利器", "rus_inf_rifle"));
            t.Add(UnitNode("rus_inf_scout", "近卫侦察班", "Infantry", 2, 1, "detachment/rus/kursk1943_infantry_scout_detachment", 4, 82, "高视野与隐蔽侦察，适合前出点亮反坦克炮", "rus_inf_rifle"));
            t.Add(UnitNode("rus_inf_sniper", "红军狙击小组", "Infantry", 3, 1, "detachment/rus/sniper_detachment", 5, 7, "远距离点杀敌方炮手与军官", "rus_inf_scout"));
            t.Add(UnitNode("rus_inf_eng", "突击工兵班", "Infantry", 3, 0, "detachment/rus/combat_engineer_detachment", 5, 31, "携带反坦克手雷与爆破装备", "rus_inf_smg"));
            t.Add(UnitNode("rus_inf_guard44", "近卫突击班 (44)", "Infantry", 4, 0, "detachment/rus/assault_group_44_45", 8, 48, "后期精锐突击步兵，火力与士气俱佳", "rus_inf_eng"));
            t.Add(UnitNode("rus_inf_para44", "精锐空降突击班", "Infantry", 5, 0, "detachment/rus/assault_group_para_44_45", 10, 50, "全自动火力的终极步兵班", "rus_inf_guard44"));

            // Line 2: Artillery / Support Weapons
            t.Add(UnitNode("rus_hmg_maxim", "马克沁重机枪", "Artillery", 1, 1, "hmg/rus/7_62mm_maxim", 0, 8, "压制步兵冲锋的可靠重机枪"));
            t.Add(UnitNode("rus_at_45_38", "45mm 反坦克炮 (1938)", "Artillery", 1, 0, "artillery/rus/45mm_at_gun_mod_1938", 0, 30, "轻便易隐蔽，早期反装甲主力"));
            t.Add(UnitNode("rus_mortar_82", "82mm 迫击炮", "Artillery", 2, 1, "mortar/rus/82mm_mortar_obr1941", 3, 50, "曲射压制敌军炮兵与战壕步兵", "rus_hmg_maxim"));
            t.Add(UnitNode("rus_at_45_42", "45mm 长管反坦克炮 M-42", "Artillery", 2, 0, "artillery/rus/45mm_at_gun_mod_1942", 3, 40, "高初速穿深升级型 45 炮", "rus_at_45_38"));
            t.Add(UnitNode("rus_at_zis3", "76.2mm ZiS-3 师属炮", "Artillery", 3, 0, "artillery/rus/76_2mm_zis_3", 6, 80, "反坦克与高爆直瞄双绝的传奇火炮", "rus_at_45_42"));
            t.Add(UnitNode("rus_at_zis2", "57mm ZiS-2 穿甲神炮", "Artillery", 3, 1, "artillery/rus/57mm_zis_2", 7, 90, "超高穿深，正面击穿豹式与虎式装甲", "rus_at_45_42"));
            t.Add(UnitNode("rus_how_122", "122mm M-30 榴弹炮", "Artillery", 4, 1, "howitzer/rus/122mm_m30", 8, 160, "大口径重型榴弹，拆毁掩体与重炮阵地", "rus_mortar_82"));
            t.Add(UnitNode("rus_flak_85", "85mm 52-K 高射/反坦克炮", "Artillery", 4, 0, "artillery/rus/85mm_52_k_pto_kursk1943", 9, 130, "强力 85mm 炮，远程猎杀重坦", "rus_at_zis3"));
            t.Add(UnitNode("rus_at_bs3", "100mm BS-3 野战反坦克炮", "Artillery", 5, 0, "artillery/rus/100mm_bs_3", 12, 150, "终极反重坦巨炮，撕裂虎王正面", "rus_flak_85", "rus_at_zis2"));

            // Line 3: Recon & Light Armor
            t.Add(UnitNode("rus_recon_ba64", "BA-64 装甲侦察车", "Recon", 1, 0, "armoredcar/rus/ba_64", 0, 18, "高速机枪侦察车，开视野与侧翼骚扰"));
            t.Add(UnitNode("rus_lt_t60", "T-60 轻型坦克", "Recon", 1, 1, "tanks/rus/t_60", 0, 55, "20mm 机炮轻坦，反步兵与轻甲"));
            t.Add(UnitNode("rus_recon_ba10", "BA-10M 重型装甲车", "Recon", 2, 0, "armoredcar/rus/ba_10m_kursk1943", 3, 45, "搭载 45mm 炮的轮式火力侦察车", "rus_recon_ba64"));
            t.Add(UnitNode("rus_lt_t70", "T-70M 轻型坦克", "Recon", 2, 1, "tanks/rus/t_70m", 4, 100, "倾斜装甲 45mm 炮轻坦，性价比极高", "rus_lt_t60"));
            t.Add(UnitNode("rus_apc_m3a1", "M3A1 租借半履带车", "Recon", 3, 0, "armoredcar/rus/m3a1_halftrack_rus", 5, 25, "机动运兵与重机枪火力支援", "rus_recon_ba10"));
            t.Add(UnitNode("rus_flak_37", "37mm 61-K 高炮卡车", "Recon", 3, 1, "flak/rus/zis_5_37mm_61_k", 5, 35, "自行 37mm 机关炮，防空兼横扫步兵", "rus_lt_t70"));

            // Line 4: Medium Tanks
            t.Add(UnitNode("rus_mt_bt7", "BT-7 快速坦克", "MediumTank", 1, 0, "tanks/rus/bt_7_mod_1935", 2, 90, "极速机动绕后，侧袭神器"));
            t.Add(UnitNode("rus_mt_t34_41", "T-34/76 (1941)", "MediumTank", 2, 0, "tanks/rus/t_34_mod_1941", 6, 280, "大倾角装甲与 76mm F-34 主炮，早中期霸主", "rus_mt_bt7", "rus_lt_t60"));
            t.Add(UnitNode("rus_mt_t34_57", "T-34-57 坦克歼击型", "MediumTank", 3, 1, "tanks/rus/t_34_57", 7, 300, "搭载 57mm 长管炮，专打中远距离德军装甲", "rus_mt_t34_41"));
            t.Add(UnitNode("rus_mt_t34_43", "T-34/76 (1943 六角炮塔)", "MediumTank", 3, 0, "tanks/rus/t_34_mod_1943", 7, 310, "强化炮塔装甲与车长视野", "rus_mt_t34_41"));
            t.Add(UnitNode("rus_mt_m4a2", "M4A2 (76W) 谢尔曼", "MediumTank", 4, 1, "tanks/rus/m4a2_76_w_(sherman)_rus", 9, 440, "租借法案高精度 76mm 炮中坦", "rus_mt_t34_43"));
            t.Add(UnitNode("rus_mt_t34_85", "T-34-85 中型坦克", "MediumTank", 4, 0, "tanks/rus/t_34_85", 10, 430, "换装 85mm 主炮与三人炮塔，全面对抗豹式", "rus_mt_t34_43"));
            t.Add(UnitNode("rus_spg_su100", "SU-100 自行反坦克炮", "MediumTank", 5, 0, "spg/rus/su_100", 14, 600, "100mm D-10S 坦克杀手，正面击穿一切德军重甲", "rus_mt_t34_85"));

            // Line 5: Heavy Tanks & Assault Guns
            t.Add(UnitNode("rus_spg_su76", "SU-76M 轻型自行火炮", "HeavyTank", 2, 1, "spg/rus/su_76m", 4, 170, "廉价机动 76mm 火力支援车", "rus_lt_t70"));
            t.Add(UnitNode("rus_ht_kv1", "KV-1 重型坦克", "HeavyTank", 2, 0, "tanks/rus/kv_1", 7, 380, "早中期钢铁堡垒，无视常规 37/50mm 炮火", "rus_mt_t34_41"));
            t.Add(UnitNode("rus_spg_su85", "SU-85 自行反坦克炮", "HeavyTank", 3, 1, "spg/rus/su_85", 8, 360, "低矮轮廓 85mm 伏击坦歼", "rus_spg_su76", "rus_mt_t34_41"));
            t.Add(UnitNode("rus_ht_kv85", "KV-85 重型坦克", "HeavyTank", 3, 0, "tanks/rus/kv_85", 9, 620, "KV 车体搭载 85mm 炮的过渡重坦", "rus_ht_kv1"));
            t.Add(UnitNode("rus_ht_is2", "IS-2 重型坦克", "HeavyTank", 4, 0, "tanks/rus/is_2", 13, 740, "122mm 巨炮一发入魂，兼具强悍正面防护", "rus_ht_kv85"));
            t.Add(UnitNode("rus_spg_isu152", "ISU-152 猛兽杀手", "HeavyTank", 4, 1, "spg/rus/isu_152", 13, 500, "152mm 重榴弹摧毁一切工事与重坦", "rus_spg_su85", "rus_ht_kv85"));
            t.Add(UnitNode("rus_ht_is3", "IS-3 终极重型坦克", "HeavyTank", 5, 0, "tanks/rus/is_3", 18, 900, "箭簇式装甲的终极钢铁巨兽", "rus_ht_is2"));

            // Line 6: Off-map Support (Phase 2 T2.1.4)
            t.Add(SupportNode("rus_sup_82m", "战外 82mm 迫击炮连", 1, 0, "Art_82mm_mod_1941_HE", 3, 25, "快速响应轻型炮火覆盖"));
            t.Add(SupportNode("rus_sup_120m", "战外 120mm 重迫击炮", 2, 0, "Art_120mm_mod_1941_HE_6units", 5, 40, "高威力曲射压制敌军阵地", "rus_sup_82m"));
            t.Add(SupportNode("rus_sup_122h", "122mm 师属炮群齐射", 3, 0, "Art_Support_Rus_122mm_M_30_HE_8units_5calls", 7, 55, "大范围毁灭性炮火准备", "rus_sup_120m"));
            t.Add(SupportNode("rus_sup_bm13", "BM-13 喀秋莎火箭炮齐射", 4, 0, "Art_Support_132mm_BM_13", 10, 70, "饱和面积轰炸，瓦解敌军冲锋集群", "rus_sup_122h"));
            TechNodeDef il2Node = SupportNode("rus_sup_il2", "IL-2 强击机对地支援", 4, 1, "BattlePlane_Rus_Il_2_1943_6xFAB_100_2units", 12, 95, "2架 IL-2（6×FAB-100 / AO-2.5 / PTAB-2.5 / NS-37）。", "rus_sup_122h");
            il2Node.UnlockedSupports.Add(new TechSupportUnlockDef { SupportPreset = "BattlePlane_Rus_Il_2_1943_6xFAB_100_2units", NameZh = "IL-2 (1943) 6×FAB-100", ApCost = 95 });
            il2Node.UnlockedSupports.Add(new TechSupportUnlockDef { SupportPreset = "BattlePlane_Rus_Il_2_1943_4xRS_132_160xAO_2_5_2units", NameZh = "IL-2 (1943) AO-2.5 杀伤集束", ApCost = 90 });
            il2Node.UnlockedSupports.Add(new TechSupportUnlockDef { SupportPreset = "BattlePlane_Rus_Il_2_1943_4xRS_132_192xPTAB_2_5_2units", NameZh = "IL-2 (1943) PTAB 反坦集束", ApCost = 115 });
            il2Node.UnlockedSupports.Add(new TechSupportUnlockDef { SupportPreset = "BattlePlane_Rus_Il_2_NS_37_4xFAB_50_2units", NameZh = "IL-2 (NS-37) 37mm 反坦炮", ApCost = 120 });
            t.Add(il2Node);

            TechNodeDef pe2Node = SupportNode("rus_sup_pe2", "Pe-2 轰炸机支援", 5, 1, "Bomber_Rus_Pe_2_10xFAB_100_4units", 14, 110, "4架 Pe-2（水平轰炸 10×FAB-100 / 俯冲轰炸 4×FAB-250）。", "rus_sup_il2");
            pe2Node.UnlockedSupports.Add(new TechSupportUnlockDef { SupportPreset = "Bomber_Rus_Pe_2_10xFAB_100_4units", NameZh = "Pe-2 水平轰炸 (10×FAB-100)", ApCost = 110 });
            pe2Node.UnlockedSupports.Add(new TechSupportUnlockDef { SupportPreset = "DiveBomber_Rus_Pe_2_4xFAB_250_4units", NameZh = "Pe-2 俯冲轰炸 (4×FAB-250)", ApCost = 140 });
            t.Add(pe2Node);

            // Line 7: Command Structure / Deployment Cap Upgrades (Phase 2 T2.1.5)
            t.Add(CommandNode("rus_cmd_1", "指挥编制 I：加强连", 2, 0, 5, 15, 6, "单场指挥点 +15 CP，最大出战单位 +6"));
            t.Add(CommandNode("rus_cmd_2", "指挥编制 II：合成营", 3, 0, 9, 20, 8, "单场指挥点 +20 CP，最大出战单位 +8", "rus_cmd_1"));
            t.Add(CommandNode("rus_cmd_3", "指挥编制 III：近卫加强营", 4, 0, 14, 30, 10, "单场指挥点 +30 CP，最大出战单位 +10", "rus_cmd_2"));

            FlattenLanesIfNeeded(f);
            return f;
        }

        public static FactionConfig BuildDefaultGerFaction()
        {
            FactionConfig f = new FactionConfig();
            f.Id = "GER";
            f.NameZh = "德国国防军 (Wehrmacht 1941-1945)";
            f.CountryCode = "ger";
            f.HumanUnitTank = "human/ger/tankman";
            f.HumanUnitInf = "human/ger/infantry";
            f.NamePreset = "Name.Ger.Male";
            f.LastNamePreset = "LastName.Ger.Male";
            f.DefaultRankCmd = "unteroffizier";
            f.DefaultRankCrew = "schutze";

            // Mirrors user's RUS starter philosophy: rifle + 37mm AT + MG-34 + Sd.Kfz.222 + early Pz.IIC
            f.StarterTechIds.AddRange(new[] { "ger_inf_rifle", "ger_at_pak36", "ger_hmg_mg34", "ger_recon_222", "ger_lt_pz2c" });
            f.StarterRosterUnits.AddRange(new[]
            {
                "detachment/ger/infantry_detachment",
                "detachment/ger/infantry_detachment",
                "artillery/ger/37mm_pak_35_36",
                "tanks/ger/pz_iic",
                "armoredcar/ger/sdkfz_222"
            });

            List<TechNodeDef> t = f.TechTree;

            // Y0-Y1: 步兵与反坦克/狙击/侦察线
            t.Add(UnitNode("ger_inf_rifle", "国防军步兵班", "", 1, 0, "detachment/ger/infantry_detachment", 0, 29, "标准德军步兵班，配属轻机枪核心"));
            t.Add(UnitNode("ger_inf_assault41", "突击步兵班 (41)", "", 2, 0, "detachment/ger/assault_squad_41_43", 4, 35, "冲锋枪与手雷近战突击班", "ger_inf_rifle"));
            t.Add(UnitNode("ger_inf_eng", "突击工兵班", "", 3, 0, "detachment/ger/combat_engineer_detachment", 5, 30, "携带反坦克炸药与爆破装备", "ger_inf_assault41"));
            t.Add(UnitNode("ger_inf_assault44", "装甲掷弹突击班 (44)", "", 4, 0, "detachment/ger/assault_squad_44_45", 8, 44, "StG44 与 MG42 火力核心", "ger_inf_eng"));
            t.Add(UnitNode("ger_inf_ss_assault44", "党卫军突击班 (44)", "", 5, 0, "detachment/ger/assault_ss_squad_44_45", 10, 44, "精锐党卫军全自动突击班", "ger_inf_assault44"));
            t.Add(UnitNode("ger_inf_fj", "精锐空降猎兵班", "", 6, 0, "detachment/ger/kursk1943_fallschirmjager_detachment", 12, 80, "顶尖士气与全自动火力的终极步兵", "ger_inf_ss_assault44"));

            t.Add(UnitNode("ger_inf_sniper", "狙击小组", "", 1, 1, "detachment/ger/sniper_detachment", 2, 7, "远距离点杀敌方炮手与军官"));
            t.Add(UnitNode("ger_inf_atr", "反坦克班 (1941)", "", 2, 1, "detachment/ger/at_squad_1941", 1, 31, "早期反坦克步枪班", "ger_inf_rifle"));
            t.Add(UnitNode("ger_inf_ps", "坦克杀手火箭筒班", "", 3, 1, "detachment/ger/infantry_antitank_panzerschreck_detachment", 4, 28, "配备 Panzerschreck 88mm 反坦克火箭筒", "ger_inf_atr"));
            t.Add(UnitNode("ger_inf_pf", "铁拳反坦克猎手班", "", 4, 1, "detachment/ger/infantry_antitank_panzerfaust_detachment", 6, 29, "配备铁拳反坦克火箭筒，巷战林战噩梦", "ger_inf_ps"));
            t.Add(UnitNode("ger_inf_scout", "库尔斯克侦察班", "", 5, 1, "detachment/ger/kursk1943_scout_detachment_1", 4, 17, "高视野前沿侦察小组", "ger_inf_rifle"));

            // Y2-Y3: 反坦克炮与 88 炮线
            t.Add(UnitNode("ger_at_pak36", "37mm PaK 35/36", "", 1, 2, "artillery/ger/37mm_pak_35_36", 0, 20, "早期轻型反坦克炮，轻便易隐蔽"));
            t.Add(UnitNode("ger_at_pak38", "50mm PaK 38", "", 2, 2, "artillery/ger/50mm_pak_38", 3, 50, "中距离有效对抗早期 T-34", "ger_at_pak36"));
            t.Add(UnitNode("ger_at_pak40", "75mm PaK 40", "", 3, 2, "artillery/ger/75mm_pak_40", 6, 110, "东线反装甲中坚，击穿绝大多数中坦", "ger_at_pak38"));
            t.Add(UnitNode("ger_at_pak43", "88mm PaK 43/41", "", 5, 2, "artillery/ger/88mm_pak_43_41", 12, 150, "长 88 反坦克巨炮，正面贯穿 IS-2/IS-3", "ger_at_pak40", "ger_flak_88"));

            t.Add(UnitNode("ger_at_spzb41", "20/28mm sPzB 41", "", 1, 3, "artillery/ger/20_28mm_s_pz_b_41_kursk1943", 2, 15, "超轻型锥膛反坦克炮，近距伏击利器"));
            t.Add(UnitNode("ger_at_pak9738", "75mm PaK 97/38", "", 2, 3, "artillery/ger/75mm_pak_97_38", 4, 75, "改装法制 75 炮的反坦克炮", "ger_at_pak36"));
            t.Add(UnitNode("ger_flak_88", "88mm FlaK 36/37", "", 4, 3, "flak/ger/88mm_flak_36_37", 9, 130, "传奇 88 炮，超远射程点杀重坦", "ger_at_pak40"));

            // Y4: 重机枪线
            t.Add(UnitNode("ger_hmg_mg34", "MG-34 重机枪", "", 1, 4, "hmg/ger/7_92mm_mg_34", 0, 8, "高射速通用机枪阵地"));
            t.Add(UnitNode("ger_hmg_mg42", "MG-42 重机枪", "", 3, 4, "hmg/ger/7_92mm_mg_42", 3, 8, "恐怖射速瞬间压垮冲锋步兵", "ger_hmg_mg34"));

            // Y5-Y6: 迫击炮、步兵炮、榴弹炮与自行火炮
            t.Add(UnitNode("ger_mortar_81", "81mm sGrW34 迫击炮", "", 1, 5, "mortar/ger/81mm_sgrw34", 2, 50, "精准步兵支援迫击炮"));
            t.Add(UnitNode("ger_how_leig18", "75mm LeIG 18 步兵炮", "", 2, 5, "howitzer/ger/75mm_leig_18_kursk1943", 4, 110, "直曲射两用的轻型步兵炮", "ger_mortar_81"));
            t.Add(UnitNode("ger_how_150", "150mm sFH18 榴弹炮", "", 4, 5, "howitzer/ger/150mm_sfh18", 8, 200, "大口径重榴弹炮，摧毁坚固掩体", "ger_how_leig18"));

            t.Add(UnitNode("ger_spg_wespe", "黄蜂 105mm 自行火炮", "", 3, 6, "spg/ger/wespe", 6, 200, "高机动 105mm 自行榴弹炮", "ger_how_leig18"));
            t.Add(UnitNode("ger_spg_hummel", "野蜂 150mm 自行火炮", "", 4, 6, "spg/ger/hummel", 9, 220, "150mm 重型自行榴弹炮", "ger_spg_wespe"));

            // Y7: 防空炮与自行高炮线
            t.Add(UnitNode("ger_flak_38", "20mm FlaK 38 高炮", "", 1, 7, "flak/ger/flak_1_38", 2, 20, "轻型防空兼平射反步兵机关炮"));
            t.Add(UnitNode("ger_flak_62", "Sd.Kfz.6/2 (37mm)", "", 2, 7, "flak/ger/sdkfz_6_2", 4, 40, "37mm 自行高射炮半履带车", "ger_flak_38"));
            t.Add(UnitNode("ger_flak_71", "Sd.Kfz.7/1 四联高炮车", "", 3, 7, "flak/ger/sdkfz_7_1", 5, 50, "四联 20mm 步兵与低空战机收割机", "ger_flak_62"));
            t.Add(UnitNode("ger_flak_gepard", "38(t) 自行高炮 Gepard", "", 4, 7, "flak/ger/flakpanzer_38t_l_(gepard)", 7, 70, "装甲底盘 20mm 自行防空车", "ger_flak_71"));

            // Y8-Y9: 轮式侦察车与半履带装甲车线
            t.Add(UnitNode("ger_recon_222", "Sd.Kfz.222 侦察车", "", 1, 8, "armoredcar/ger/sdkfz_222", 0, 40, "20mm 机炮高速侦察车"));
            t.Add(UnitNode("ger_recon_231", "Sd.Kfz.231 六轮装甲车", "", 2, 8, "armoredcar/ger/sdkfz_231", 2, 50, "强化防护与越野能力侦察车", "ger_recon_222"));
            t.Add(UnitNode("ger_recon_232", "Sd.Kfz.232 八轮装甲车", "", 3, 8, "armoredcar/ger/sdkfz_232_8rad", 4, 50, "高机动八轮电台侦察车", "ger_recon_231"));

            t.Add(UnitNode("ger_apc_250", "Sd.Kfz.250/1 轻半履带", "", 1, 9, "armoredcar/ger/sdkfz_250_1_alt", 2, 20, "轻型侦察半履带输送车"));
            t.Add(UnitNode("ger_apc_251c", "Sd.Kfz.251/1C 半履带", "", 2, 9, "armoredcar/ger/sdkfz_251_1_ausf_c", 3, 25, "装甲掷弹兵核心运兵车", "ger_apc_250"));
            t.Add(UnitNode("ger_apc_251_9", "Sd.Kfz.251/9 短75炮车", "", 3, 9, "armoredcar/ger/sdkfz_251_9_ausf_c", 5, 50, "搭载 75mm 短管炮的步兵支援车", "ger_apc_251c"));
            t.Add(UnitNode("ger_apc_251_17", "Sd.Kfz.251/17 (20mm)", "", 4, 9, "armoredcar/ger/sdkfz_251_17_ausf_c", 6, 60, "20mm 机炮装甲火力支援半履带", "ger_apc_251_9"));
            t.Add(UnitNode("ger_apc_251_22", "Sd.Kfz.251/22 (长75)", "", 5, 9, "armoredcar/ger/sdkfz_251_22_ausf_d", 10, 150, "搭载 PaK 40 反坦克炮的机动猎车", "ger_apc_251_17"));

            // Y10: 轻坦与追猎者线
            t.Add(UnitNode("ger_lt_pz2c", "二号坦克 C 型", "", 1, 10, "tanks/ger/pz_iic", 0, 55, "20mm 机炮轻坦，开局主力侦察坦克"));
            t.Add(UnitNode("ger_lt_pz2f", "二号坦克 F 型", "", 2, 10, "tanks/ger/pz_iif", 2, 70, "强化前甲的二号坦克后期型", "ger_lt_pz2c"));
            t.Add(UnitNode("ger_lt_pz35t", "35(t) 轻型坦克", "", 2, 11, "tanks/ger/pz_35t", 2, 70, "捷克制 37mm 炮轻坦", "ger_lt_pz2c"));
            t.Add(UnitNode("ger_lt_pz38t", "38(t) F 轻型坦克", "", 3, 10, "tanks/ger/pz_38t_f", 4, 100, "可靠的 37mm 主炮轻坦", "ger_lt_pz2f", "ger_lt_pz35t"));
            t.Add(UnitNode("ger_spg_hetzer", "追猎者 38(t) 坦歼", "", 5, 10, "spg/ger/jagdpanzer_38t_(hetzer)", 7, 240, "大倾角前甲 + 75mm L/48 低矮伏击杀手", "ger_lt_pz38t"));

            // Y12-Y14: 三号中坦、三突、StuH/灰熊与敞篷坦歼线
            t.Add(UnitNode("ger_mt_pz3e", "三号坦克 E 型", "", 1, 12, "tanks/ger/pz_iiie", 2, 120, "早期主力 37mm 炮三号坦克"));
            t.Add(UnitNode("ger_mt_pz3f", "三号坦克 F 型", "", 2, 12, "tanks/ger/pz_iiif", 3, 125, "强化机动与火力三号坦克", "ger_mt_pz3e"));
            t.Add(UnitNode("ger_mt_pz3j", "三号坦克 J 型 (L/42)", "", 3, 12, "tanks/ger/pz_iiij_l42", 5, 180, "50mm 炮均衡中坦，射速优异", "ger_mt_pz3f"));
            t.Add(UnitNode("ger_mt_pz3l", "三号坦克 L 型 (长50)", "", 4, 12, "tanks/ger/pz_iiil", 6, 230, "50mm L/60 长管炮与附加装甲", "ger_mt_pz3j"));
            t.Add(UnitNode("ger_mt_pz3m", "三号坦克 M 型", "", 5, 12, "tanks/ger/pz_iiim", 7, 240, "加装裙甲与涉水装备的成熟型", "ger_mt_pz3l"));
            t.Add(UnitNode("ger_mt_pz3n", "三号坦克 N 型 (短75)", "", 5, 13, "tanks/ger/pz_iiin", 6, 240, "75mm 短管支援炮，反步兵与反炮利器", "ger_mt_pz3l"));

            t.Add(UnitNode("ger_spg_stug_cd", "三号突击炮 C/D 型", "", 2, 14, "spg/ger/stug_iii_cd", 4, 145, "早期短管 75mm 步兵伴随突击炮", "ger_mt_pz3e"));
            t.Add(UnitNode("ger_spg_stug_e", "三号突击炮 E 型", "", 3, 14, "spg/ger/stug_iii_e", 5, 150, "强化备弹与指挥设备的三突", "ger_spg_stug_cd"));
            t.Add(UnitNode("ger_spg_stug_f", "三号突击炮 F 型", "", 4, 14, "spg/ger/stug_iii_f", 6, 190, "换装长管 75mm StuK 40 蜕变为坦克杀手", "ger_spg_stug_e"));
            t.Add(UnitNode("ger_spg_stug_f8", "三号突击炮 40 F/8", "", 5, 14, "spg/ger/stug_40_f8", 7, 270, "80mm 正面装甲强化型", "ger_spg_stug_f"));
            t.Add(UnitNode("ger_spg_stug_g", "三号突击炮 40 G 型", "", 6, 14, "spg/ger/stug_40_g", 8, 290, "德军产量最高的王牌低矮突击炮", "ger_spg_stug_f8"));
            t.Add(UnitNode("ger_spg_stug4", "四号突击炮 StuG IV", "", 7, 14, "spg/ger/stug_iv", 9, 285, "四号底盘结合 G 型战斗室", "ger_spg_stug_g"));

            t.Add(UnitNode("ger_spg_stuh42", "StuH 42 (105mm)", "", 6, 13, "spg/ger/stuh_42", 7, 260, "搭载 105mm 榴弹炮的重火力突击炮", "ger_spg_stug_f8"));
            t.Add(UnitNode("ger_spg_brummbar", "灰熊 150mm 突击炮", "", 7, 13, "spg/ger/brummbar", 11, 550, "150mm 重炮拆楼与正面铁壁", "ger_spg_stuh42"));

            t.Add(UnitNode("ger_spg_marder2", "黄鼠狼 II 坦歼", "", 2, 15, "spg/ger/marder_ii", 4, 190, "早期敞篷 75mm 机动反坦克车", "ger_at_pak38"));
            t.Add(UnitNode("ger_spg_marder3", "黄鼠狼 III H 坦歼", "", 3, 15, "spg/ger/marder_iiih", 6, 190, "38(t) 底盘 75mm 高穿深伏击车", "ger_spg_marder2"));
            t.Add(UnitNode("ger_spg_nashorn", "犀牛 88mm 坦歼", "", 5, 15, "spg/ger/nashorn", 9, 390, "敞篷长 88 狙击神车，超远距点名", "ger_spg_marder3"));

            // Y16-Y17: 四号主力中坦、黑豹、四歼与猎豹线
            t.Add(UnitNode("ger_mt_pz4c", "四号坦克 C 型", "", 1, 16, "tanks/ger/pz_ivc", 3, 160, "早期短管 75mm 火力支援中坦"));
            t.Add(UnitNode("ger_mt_pz4f1", "四号坦克 F1 型", "", 2, 16, "tanks/ger/pz_ivf1", 4, 210, "50mm 前甲强化型短管四号", "ger_mt_pz4c"));
            t.Add(UnitNode("ger_mt_pz4f2", "四号坦克 F2 型 (长75)", "", 3, 16, "tanks/ger/pz_ivf2", 7, 270, "换装 75mm L/43 长管炮，正面抗衡 T-34", "ger_mt_pz4f1"));
            t.Add(UnitNode("ger_mt_pz4g", "四号坦克 G 型", "", 4, 16, "tanks/ger/pz_ivg", 8, 330, "附加装甲与优化炮口制退器", "ger_mt_pz4f2"));
            t.Add(UnitNode("ger_mt_pz4h", "四号坦克 H 型", "", 5, 16, "tanks/ger/pz_ivh", 9, 340, "全裙甲 + 75mm L/48 德军绝对主力", "ger_mt_pz4g"));
            t.Add(UnitNode("ger_mt_panther_d", "黑豹 D 型", "", 6, 16, "tanks/ger/pz_vd_panther_kursk1943", 12, 640, "倾斜重甲 + 75mm L/70 狙击主炮", "ger_mt_pz4h"));
            t.Add(UnitNode("ger_mt_panther_a", "黑豹 A 型", "", 7, 16, "tanks/ger/pz_va_panther", 13, 650, "升级炮塔与可靠性的成熟型黑豹", "ger_mt_panther_d"));
            t.Add(UnitNode("ger_mt_panther_g", "黑豹 G 型", "", 8, 16, "tanks/ger/pz_vg_panther", 15, 660, "强化车长防护与侧甲的终极黑豹", "ger_mt_panther_a"));

            t.Add(UnitNode("ger_spg_jpz4", "四号坦克歼击车", "", 6, 17, "spg/ger/jagdpanzer_iv", 9, 360, "低矮大倾角 75mm L/48 坦歼", "ger_mt_pz4h", "ger_spg_stug_g"));
            t.Add(UnitNode("ger_spg_jpz4_70", "四号歼击车 L/70", "", 7, 17, "spg/ger/jagdpanzer_iv_70", 11, 570, "黑豹长 75 主炮加持的终极四歼", "ger_spg_jpz4"));
            t.Add(UnitNode("ger_spg_jagdpanther", "猎豹重型坦歼", "", 8, 17, "spg/ger/jagdpanther", 14, 700, "长 88 炮 + 黑豹机动与倾斜重甲", "ger_spg_jpz4_70", "ger_mt_panther_a"));

            // Y18-Y19: 虎式、虎王、费迪南德、象式与猎虎超重装线
            t.Add(UnitNode("ger_ht_tiger1", "虎式重型坦克 (Pz.VI E)", "", 5, 18, "tanks/ger/pz_vie_tiger", 13, 700, "100mm 全向厚甲 + 88mm KwK36 威慑核心", "ger_mt_pz4h"));
            t.Add(UnitNode("ger_ht_tiger2_p", "虎王 (保时捷炮塔)", "", 7, 18, "tanks/ger/pz_vib_(tiger_ii_porsche)", 16, 950, "长 88 主炮与大倾角首上", "ger_ht_tiger1"));
            t.Add(UnitNode("ger_ht_tiger2", "虎王 (亨舍尔炮塔)", "", 8, 18, "tanks/ger/pz_vib_(tiger_ii)", 18, 1100, "185mm 垂直炮塔前甲的终极堡垒", "ger_ht_tiger2_p"));

            t.Add(UnitNode("ger_spg_ferdinand", "费迪南德重型坦歼", "", 6, 19, "spg/ger/ferdinand", 14, 880, "200mm 前甲 + 长 88 巨炮", "ger_ht_tiger1"));
            t.Add(UnitNode("ger_spg_elefant", "象式重型坦歼", "", 7, 19, "spg/ger/elefant", 15, 900, "加装航向机枪与车长塔的改进型", "ger_spg_ferdinand"));
            t.Add(UnitNode("ger_spg_jagdtiger", "猎虎 128mm 超重坦歼", "", 8, 19, "spg/ger/jagdtiger", 20, 1000, "128mm 巨炮与 250mm 正面战斗室", "ger_spg_elefant", "ger_ht_tiger2_p"));

            // Y20-Y21: 缴获外援装备线（对应苏军租借线）
            t.Add(UnitNode("ger_cap_ba64", "BA-64 (缴获)", "", 1, 20, "armoredcar/ger/ba_64_ger", 1, 18, "缴获自苏军的轻型侦察装甲车"));
            t.Add(UnitNode("ger_cap_zis3", "76.2mm ZiS-3 (缴获)", "", 2, 20, "artillery/ger/76_2mm_zis_3_ger", 4, 80, "德军大量缴获使用的苏制神炮", "ger_cap_ba64"));
            t.Add(UnitNode("ger_cap_t34", "Pz.Kpfw.T-34 (缴获)", "", 3, 20, "tanks/ger/pzkpfw_t_34", 7, 310, "德军换装电台与车长塔的缴获 T-34", "ger_cap_zis3"));
            t.Add(UnitNode("ger_cap_m4", "Pz.Kpfw.M4 (缴获)", "", 4, 20, "tanks/ger/pzkpfw_m_4", 8, 310, "缴获谢尔曼中型坦克", "ger_cap_t34"));

            t.Add(UnitNode("ger_cap_panhard", "Panhard 178 (法制)", "", 1, 21, "armoredcar/ger/panhard_178_(25mm_gun)", 2, 50, "缴获法制四轮 25mm 装甲车"));
            t.Add(UnitNode("ger_cap_b1bis", "B1 bis 重坦 (法制)", "", 2, 21, "tanks/ger/bataille_b1_bis", 4, 150, "厚甲双炮法国缴获重坦", "ger_cap_panhard"));

            // Y22-Y23: 战外炮兵与航空支援
            t.Add(SupportNode("ger_sup_81m", "战外 81mm 迫击炮连", 1, 22, "Art_Mortar_Ger_81mm_GrW_34", 3, 25, "快速响应步兵支援迫击炮"));
            t.Add(SupportNode("ger_sup_105h", "105mm leFH18 炮群", 2, 22, "Art_Support_Ger_105mm_leFH18M_L28_HE_8units_5calls", 6, 45, "高精度德军师属炮兵齐射", "ger_sup_81m"));
            t.Add(SupportNode("ger_sup_150h", "150mm sFH18 重炮群", 3, 22, "Art_Support_Ger_150mm_sFH18_1_L30_HE_8units_5calls", 8, 60, "摧毁重型防线的大口径炮击", "ger_sup_105h"));
            t.Add(SupportNode("ger_sup_nebel", "15cm 喷烟者火箭炮", 4, 22, "Art_Support_15cm_Nebelwerfer_41", 10, 70, "骇人呼啸的面积火箭弹覆盖", "ger_sup_150h"));
            t.Add(SupportNode("ger_sup_hs129", "Hs-129 37mm 强击机", 4, 23, "BattlePlane_Ger_Hs_129B_2_BK_37_3units", 11, 80, "专猎敌方重坦集群的空中开罐器", "ger_sup_150h"));

            // Y24: 指挥编制升级
            t.Add(CommandNode("ger_cmd_1", "指挥编制 I：班排协同训练", 2, 24, 5, 15, 6, "单场指挥点 +15 CP，最大出战单位 +6"));
            t.Add(CommandNode("ger_cmd_2", "指挥编制 II：连队指挥战术", 3, 24, 9, 20, 8, "单场指挥点 +20 CP，最大出战单位 +8", "ger_cmd_1"));
            t.Add(CommandNode("ger_cmd_3", "指挥编制 III：加强装甲营", 4, 24, 14, 30, 10, "单场指挥点 +30 CP，最大出战单位 +10", "ger_cmd_2"));

            return f;
        }

        public static TheaterConfig BuildDefaultEasternFrontTheater()
        {
            TheaterConfig th = new TheaterConfig();
            th.Id = "eastern_front";
            th.NameZh = "东线战场：库尔斯克与草原会战 (1941-1945)";
            th.Factions.AddRange(new[] { "RUS", "GER" });

            string[,] rawMaps = new string[,]
            {
                { "Kursk_Map_01_rus", "切尔卡斯科耶南郊", "丘陵村镇", "map_01" },
                { "Kursk_Map_01_ger", "切尔卡斯科耶防线", "丘陵村镇", "map_01" },
                { "Kursk_Map_02_rus", "布托沃高地", "开阔草原", "map_02" },
                { "Kursk_Map_02_ger", "布托沃突出部", "开阔草原", "map_02" },
                { "Kursk_Map_03",     "杜布罗瓦河谷", "河谷林地", "map_03" },
                { "kursk_map_04_rus", "希尔采沃农庄", "田野农庄", "map_04" },
                { "kursk_map_04_ger", "希尔采沃反斜面", "田野农庄", "map_04" },
                { "Kursk_Map_05",     "亚科夫列沃公路", "公路枢纽", "map_05" },
                { "kursk_map_06",     "奥博扬走廊", "坦克平原", "map_06" },
                { "Kursk_Map_07",     "韦尔霍佩尼耶南", "丘陵林带", "map_07" },
                { "kursk_map_08_rus", "韦尔霍佩尼耶北", "村镇防线", "map_08" },
                { "Kursk_Map_09",     "诺沃谢洛夫卡", "交叉路口", "map_09" },
                { "kursk_map_10_rus", "卡利诺夫卡高地", "河谷高地", "map_10" },
                { "Kursk_MP_MAP_01",  "普罗霍罗夫卡东原", "装甲决战", "map_01" },
                { "Kursk_MP_MAP_02",  "别尔哥罗德前哨", "林地村落", "map_02" },
                { "Kursk_MP_MAP_03",  "普肖尔河渡口", "渡口争夺", "map_03" },
                { "Kursk_Map_05_rus", "亚科夫列沃反击战", "公路", "clear" },
                { "Kursk_Map_07_Rus", "韦尔霍佩尼耶高地", "丘陵", "clear" },
                { "kursk_map_08_ger", "韦尔霍佩尼耶西线", "村镇", "clear" },
                { "Kursk_MP_MAP_04",  "奥博扬外围田野", "平原", "clear" },
                { "Kursk_MP_MAP_05",  "普肖尔河畔林地", "林地", "clear" },
                { "WinterMap_01",     "冬战：雪原村庄", "雪原", "snow" },
                { "WinterMap_02",     "冬战：冰封河谷", "雪地河谷", "snow" },
                { "WinterMap_03",     "冬战：针叶林线", "雪林", "snow" },
                { "WinterMap_04",     "冬战：风雪高地", "雪地丘陵", "snow" },
                { "WinterMap_05",     "冬战：雪域铁路", "雪原村镇", "snow" },
                { "WW2_Mokra",        "莫克拉森林", "林地", "clear" }
            };

            for (int i = 0; i < rawMaps.GetLength(0); i++)
            {
                string id = rawMaps[i, 0];
                bool preserveCase = id.StartsWith("WinterMap_", StringComparison.OrdinalIgnoreCase) ||
                                    id.StartsWith("WW2_", StringComparison.OrdinalIgnoreCase);
                MapEntryDef m = new MapEntryDef();
                m.Id = id;
                m.GeneratorFolder = id;
                m.MapName = preserveCase ? id : id.ToLowerInvariant();
                m.NameZh = rawMaps[i, 1];
                m.TerrainTag = rawMaps[i, 2];
                m.WeatherDefault = rawMaps[i, 3];
                m.HasAttack = true;
                m.HasDefend = true;
                th.Maps.Add(m);
            }
            return th;
        }

        public static List<MapEntryDef> BuildDefaultWesternFrontMaps()
        {
            string[,] rawMaps = new string[,]
            {
                { "Caen_01_Cheux",         "卡昂：舍村",         "诺曼底村镇", "map_06" },
                { "Caen_02_Mondrainville", "卡昂：蒙德兰维尔",   "诺曼底农田", "map_04" },
                { "Caen_04_Tourmauville",  "卡昂：图尔莫维尔",   "河谷渡口",   "map_04" },
                { "Caen_05_Hill112",       "卡昂：112高地",      "高地丘陵",   "default" },
                { "Caen_06_Cuv",           "卡昂：屈韦尔维尔",   "诺曼底村镇", "map_04" },
                { "Caen_07_Cagny",         "卡昂：卡尼",         "开阔田野",   "map_04" },
                { "Caen_08_Four",          "卡昂：富尔",         "丘陵村镇",   "map_04" },
                { "Caen_09_Brass",         "卡昂：布拉",         "诺曼底农田", "map_04" },
                { "L001_VillersBocage",    "诺曼底：维莱博卡日", "树篱城镇",   "map_01" },
                { "L002_Tilly",            "诺曼底：蒂利",       "树篱村镇",   "map_01" },
                { "L003_Otto",             "诺曼底：奥托高地",   "树篱丘陵",   "map_05" },
                { "L004_TillySurSer",      "诺曼底：蒂利叙尔瑟勒", "树篱村镇", "map_01" },
                { "L005_Odon",             "诺曼底：奥东河",     "河谷树篱",   "map_01" },
                { "L006_LeDesert",         "诺曼底：勒德塞尔",   "雨夜树篱",   "rain" },
                { "L007_TotVir",           "诺曼底：图瓦维尔",   "树篱林地",   "map_10" },
                { "L008_Perie",            "诺曼底：佩里耶",     "雨战村镇",   "rain" },
                { "WW2_Falaise",           "诺曼底：法莱斯",     "丘陵农田",   "map_01" },
                { "WW2_Montherme",         "法国：蒙泰尔梅",     "河谷山地",   "map_01" }
            };

            List<MapEntryDef> list = new List<MapEntryDef>();
            for (int i = 0; i < rawMaps.GetLength(0); i++)
            {
                MapEntryDef m = new MapEntryDef();
                m.Id = rawMaps[i, 0];
                m.GeneratorFolder = rawMaps[i, 0];
                m.MapName = rawMaps[i, 0];
                m.NameZh = rawMaps[i, 1];
                m.TerrainTag = rawMaps[i, 2];
                m.WeatherDefault = rawMaps[i, 3];
                m.HasAttack = true;
                m.HasDefend = true;
                list.Add(m);
            }
            return list;
        }

        public static TheaterConfig BuildDefaultAllEuropeTheater()
        {
            TheaterConfig th = BuildDefaultEasternFrontTheater();
            th.Id = "all_europe";
            th.NameZh = "全欧战场：东线与西线会战 (1941-1945)";
            th.Maps.AddRange(BuildDefaultWesternFrontMaps());
            return th;
        }
    }
}
