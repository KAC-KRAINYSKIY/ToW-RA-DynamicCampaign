using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ToWDynamicCampaign
{
    public sealed class VehiclePartDef
    {
        public int Index;               // Exact ACUnitPartList.allParts index (matches reservs.sav ann[15] & Mission.xml <DamagedPartDataIdx>)
        public string SectionName;      // e.g. WeaponStatic_88mm_KwK_36_L56, Diesel, Armored_Mask
        public string PartType;         // lower-case Registry type name, e.g. diesel, track, turret, weaponstatic, armored
        public string Name;             // Raw Name= value from parts.ini
        public string DisplayNameZh;    // Human-readable Chinese label
        public bool IsCritical;
    }

    /// <summary>
    /// Reproduces ToW:RA's exact ACUnitPartList.allParts ordering from coreJ.bin Registry.class
    /// (grouping parts.ini sections by Registry typeId 0..30 while preserving in-bucket order).
    /// Maps ACUnit.ann[15] damaged part indices to real vehicle components &amp; repair costs.
    /// </summary>
    public sealed class VehiclePartsCatalog
    {
        // Exact typeId mapping from com.ic.bc.game.composition.Registry.<clinit>() in coreJ.bin
        private static readonly Dictionary<string, int> TypeIds =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                { "aerocontrols", 0 },
                { "armored", 1 },
                { "backpack", 2 },
                { "backpackset", 3 },
                { "crewplacement", 4 },
                { "crewset", 5 },
                { "decorator", 6 },
                { "diesel", 7 },
                { "dotsection", 8 },
                { "hatch", 9 },
                { "hull", 11 },
                { "human", 12 },
                { "humanbody", 13 },
                { "humanhead", 14 },
                { "humanhands", 15 },
                { "humanlegs", 16 },
                { "humanskin", 17 },
                { "propeller", 18 },
                { "properties", 19 },
                { "simpleabilities", 20 },
                { "weaponthrow", 22 },
                { "track", 23 },
                { "turret", 24 },
                { "weaponstatic", 25 },
                { "wheel", 26 },
                { "wreckagepart", 27 },
                { "vehicleskin", 28 },
                { "rotor", 29 },
                { "optics", 30 }
            };

        private readonly string _gameRoot;
        private readonly string _overlayModName;
        private readonly Dictionary<string, List<VehiclePartDef>> _cache =
            new Dictionary<string, List<VehiclePartDef>>(StringComparer.OrdinalIgnoreCase);

        public VehiclePartsCatalog(string gameRoot)
            : this(gameRoot, string.Empty)
        {
        }

        public VehiclePartsCatalog(string gameRoot, string overlayModName)
        {
            _gameRoot = gameRoot ?? string.Empty;
            _overlayModName = overlayModName ?? string.Empty;
        }

        public static VehiclePartsCatalog Load(string gameRoot)
        {
            return new VehiclePartsCatalog(gameRoot, string.Empty);
        }

        public static VehiclePartsCatalog Load(string gameRoot, string overlayModName)
        {
            return new VehiclePartsCatalog(gameRoot, overlayModName);
        }

        public List<VehiclePartDef> GetParts(string unitFullName)
        {
            if (string.IsNullOrEmpty(unitFullName)) return new List<VehiclePartDef>();
            string norm = unitFullName.Replace('\\', '/').Trim();
            if (norm.StartsWith("data/units/", StringComparison.OrdinalIgnoreCase))
                norm = norm.Substring("data/units/".Length);
            norm = norm.Trim('/');

            List<VehiclePartDef> cached;
            if (_cache.TryGetValue(norm, out cached)) return cached;

            List<VehiclePartDef> ordered = new List<VehiclePartDef>();
            string iniPath = ResolvePartsIniPath(norm);
            if (!string.IsNullOrEmpty(iniPath) && File.Exists(iniPath))
            {
                ordered = ParseAndOrderPartsIni(iniPath);
            }
            _cache[norm] = ordered;
            return ordered;
        }

        public VehiclePartDef GetPartByIndex(string unitFullName, int partIndex)
        {
            if (partIndex < 0) return null;
            List<VehiclePartDef> parts = GetParts(unitFullName);
            if (partIndex < parts.Count) return parts[partIndex];
            return null;
        }

        public List<DamagedPartState> ResolveParts(string unitFullName, List<int> indices, int unitBaseCost, int currentDay)
        {
            List<DamagedPartState> list = new List<DamagedPartState>();
            if (indices == null || indices.Count == 0) return list;

            HashSet<int> seen = new HashSet<int>();
            foreach (int idx in indices)
            {
                if (idx < 0 || !seen.Add(idx)) continue;
                VehiclePartDef def = GetPartByIndex(unitFullName, idx);
                string sec = def != null ? def.SectionName : ("Part#" + idx);
                string pType = def != null ? def.PartType : "unknown";
                string rawName = def != null ? def.Name : sec;
                string disp = def != null ? def.DisplayNameZh : Loc.F("part.unknown", idx);
                bool crit = def != null && def.IsCritical;
                int pct = GetPartRepairPercent(pType, sec, rawName, crit);
                int rpCost = ComputeRepairResourceCost(unitBaseCost, pct);

                list.Add(new DamagedPartState
                {
                    PartIndex = idx,
                    SectionName = sec,
                    PartType = pType,
                    DisplayName = disp,
                    IsCritical = crit,
                    RepairCostPct = pct,
                    RepairApCost = rpCost,
                    DamagedOnDay = currentDay
                });
            }
            return list;
        }

        /// <summary>
        /// WWII industrial/ordnance component cost breakdown (Soviet Factory No. 183 T-34,
        /// German Pz.IV &amp; US M4 Sherman production ledgers):
        ///   Hull ~35%, Engine ~25%, Turret ~15%, Main Gun ~15%, Track ~8%, Primary Armor ~8%,
        ///   Transmission/MTO Armor ~10%, Side/Rear Armor ~6%, Wheel ~5%, Optics ~4%,
        ///   Minor Armor ~4%, Vehicle MG/Smoke ~3%, Hatch ~2%, Exterior Decorator ~1%.
        /// </summary>
        public static int GetPartRepairPercent(string partType, string sectionName, string rawName, bool isCritical)
        {
            string t = (partType ?? string.Empty).ToLowerInvariant();
            string low = ((rawName ?? string.Empty) + " " + (sectionName ?? string.Empty)).ToLowerInvariant();

            if (t == "hull") return 35;
            if (t == "diesel") return 25;
            if (t == "turret") return 15;
            if (t == "weaponstatic")
            {
                if (low.Contains("bow") || low.Contains("twin") || low.Contains("smoke") ||
                    low.Contains("mg") || low.Contains("dt") || low.Contains("dp") || low.Contains("browning"))
                    return 3;
                return 15;
            }
            if (t == "track") return 8;
            if (t == "wheel") return 5;
            if (t == "optics") return 4;
            if (t == "hatch") return 2;
            if (t == "armored")
            {
                if (low.Contains("transm") || low.Contains("mto") || low.Contains("engine")) return 10;
                if (low.Contains("mask") || low.Contains("shield") || low.Contains("turret") ||
                    low.Contains("front") || low.Contains("cabin") || isCritical) return 8;
                if (low.Contains("bort") || low.Contains("side") || low.Contains("back") || low.Contains("rear")) return 6;
                return 4;
            }
            if (t == "decorator") return 1;
            return 5;
        }

        /// <summary>
        /// Sums broken-part repair percentages, capped at 85% (WWII depot write-off / major overhaul ceiling).
        /// </summary>
        public static int ComputeTotalRepairPercent(List<DamagedPartState> parts)
        {
            if (parts == null || parts.Count == 0) return 0;
            int sum = 0;
            foreach (DamagedPartState p in parts)
            {
                int pct = p.RepairCostPct > 0
                    ? p.RepairCostPct
                    : GetPartRepairPercent(p.PartType, p.SectionName, p.DisplayName, p.IsCritical);
                sum += pct;
            }
            return Math.Min(85, sum);
        }

        public static int ComputeRepairResourceCost(int unitBaseCost, int repairPct)
        {
            if (repairPct <= 0) return 0;
            int bc = Math.Max(10, unitBaseCost);
            int clamped = Math.Min(85, repairPct);
            return Math.Max(1, (int)Math.Ceiling(bc * (clamped / 100.0)));
        }

        public static string ClassifySeverityFromParts(List<DamagedPartState> parts)
        {
            if (parts == null || parts.Count == 0) return "完好";
            int pct = ComputeTotalRepairPercent(parts);
            return string.Format("{0}%", pct);
        }

        public static int ComputePartRepairAp(string partType, bool isCritical, int unitBaseCost)
        {
            int pct = GetPartRepairPercent(partType, string.Empty, string.Empty, isCritical);
            return ComputeRepairResourceCost(unitBaseCost, pct);
        }

        private string ResolvePartsIniPath(string normFullName)
        {
            if (string.IsNullOrEmpty(_gameRoot)) return string.Empty;
            string rel = "Data/Units/" + normFullName + "/parts.ini";
            return ModAssetResolver.ResolveReadPath(_gameRoot, _overlayModName, rel);
        }

        private static List<VehiclePartDef> ParseAndOrderPartsIni(string iniPath)
        {
            List<VehiclePartDef>[] buckets = new List<VehiclePartDef>[32];
            for (int i = 0; i < buckets.Length; i++) buckets[i] = new List<VehiclePartDef>();

            string[] lines = File.ReadAllLines(iniPath, Encoding.GetEncoding(1251));
            VehiclePartDef cur = null;
            int curTypeId = -1;

            for (int i = 0; i < lines.Length; i++)
            {
                string line = StripComment(lines[i]).Trim();
                if (line.Length == 0) continue;

                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    if (cur != null && curTypeId >= 0 && curTypeId < buckets.Length)
                        buckets[curTypeId].Add(cur);

                    string secName = line.Substring(1, line.Length - 2).Trim();
                    cur = new VehiclePartDef
                    {
                        SectionName = secName,
                        PartType = string.Empty,
                        Name = secName
                    };
                    curTypeId = -1;
                    continue;
                }

                if (cur == null) continue;
                Match m = Regex.Match(line, @"^(\S+)\s+(.*)$");
                if (!m.Success) continue;
                string k = m.Groups[1].Value.Trim().ToLowerInvariant();
                string v = m.Groups[2].Value.Trim();

                if (k == "type")
                {
                    cur.PartType = v.ToLowerInvariant();
                    int tid;
                    curTypeId = TypeIds.TryGetValue(cur.PartType, out tid) ? tid : -1;
                }
                else if (k == "name" && v.Length > 0)
                {
                    cur.Name = v;
                }
                else if (k == "iscritical")
                {
                    cur.IsCritical = string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
                }
            }
            if (cur != null && curTypeId >= 0 && curTypeId < buckets.Length)
                buckets[curTypeId].Add(cur);

            List<VehiclePartDef> ordered = new List<VehiclePartDef>();
            for (int tid = 0; tid < buckets.Length; tid++)
            {
                foreach (VehiclePartDef p in buckets[tid])
                {
                    p.Index = ordered.Count;
                    p.DisplayNameZh = FormatPartNameZh(p.PartType, p.SectionName, p.Name);
                    ordered.Add(p);
                }
            }
            return ordered;
        }

        public static string FormatPartNameZh(string partType, string sectionName, string rawName)
        {
            string t = (partType ?? string.Empty).ToLowerInvariant();
            string nm = !string.IsNullOrEmpty(rawName) ? rawName : sectionName;
            string low = (nm + " " + sectionName).ToLowerInvariant();

            if (t == "diesel") return Loc.T("part.diesel");
            if (t == "turret") return Loc.T("part.turret");
            if (t == "hull") return Loc.T("part.hull");
            if (t == "track")
            {
                if (low.Contains("left")) return Loc.T("part.track_left");
                if (low.Contains("right")) return Loc.T("part.track_right");
                return Loc.T("part.track");
            }
            if (t == "wheel")
            {
                if (low.Contains("left")) return Loc.T("part.wheel_left");
                if (low.Contains("right")) return Loc.T("part.wheel_right");
                return Loc.T("part.wheel");
            }
            if (t == "weaponstatic")
            {
                string pretty = nm.Replace('_', ' ').Trim();
                if (low.Contains("bow")) return Loc.F("part.mg_bow", pretty.Replace("Bow", "").Trim());
                if (low.Contains("twin")) return Loc.F("part.mg_twin", pretty.Replace("Twin", "").Trim());
                if (low.Contains("smoke")) return Loc.T("part.smoke_launcher");
                if (low.Contains("mg") || low.Contains("dt") || low.Contains("dp") || low.Contains("browning"))
                    return Loc.F("part.mg_vehicle", pretty);
                return Loc.F("part.main_gun", pretty);
            }
            if (t == "optics") return Loc.T("part.optics");
            if (t == "hatch")
            {
                if (low.Contains("commander")) return Loc.T("part.hatch_commander");
                if (low.Contains("driver")) return Loc.T("part.hatch_driver");
                if (low.Contains("shooter") || low.Contains("gunner")) return Loc.T("part.hatch_gunner");
                if (low.Contains("loader")) return Loc.T("part.hatch_loader");
                return Loc.F("part.hatch", nm);
            }
            if (t == "armored")
            {
                if (low.Contains("mask") || low.Contains("shield")) return Loc.F("part.armor_mask", nm);
                if (low.Contains("transm")) return Loc.F("part.armor_transm", nm);
                if (low.Contains("mto") || low.Contains("engine")) return Loc.F("part.armor_engine", nm);
                if (low.Contains("fender")) return Loc.F("part.armor_fender", nm);
                if (low.Contains("wheelsleft")) return Loc.T("part.armor_wheels_left");
                if (low.Contains("wheelsright")) return Loc.T("part.armor_wheels_right");
                if (low.Contains("turret")) return Loc.F("part.armor_turret", nm);
                if (low.Contains("cabin")) return Loc.F("part.armor_cabin", nm);
                if (low.Contains("bort") || low.Contains("side")) return Loc.F("part.armor_side", nm);
                if (low.Contains("front")) return Loc.F("part.armor_front", nm);
                if (low.Contains("back") || low.Contains("rear")) return Loc.F("part.armor_rear", nm);
                if (low.Contains("mgbow")) return Loc.T("part.armor_mg_bow");
                if (low.Contains("pipe")) return Loc.T("part.armor_pipe");
                return Loc.F("part.armor_part", nm);
            }
            if (t == "decorator")
            {
                if (low.Contains("antenna")) return Loc.T("part.deco_antenna");
                if (low.Contains("shield")) return Loc.T("part.deco_skirt");
                if (low.Contains("zip")) return Loc.T("part.deco_toolbox");
                return Loc.F("part.deco_other", nm);
            }
            return string.IsNullOrEmpty(nm) ? sectionName : nm;
        }

        public static string PartTypeLabelZh(string partType)
        {
            string t = (partType ?? string.Empty).ToLowerInvariant();
            if (t == "diesel") return Loc.T("part.cat_diesel");
            if (t == "turret") return Loc.T("part.cat_turret");
            if (t == "hull") return Loc.T("part.cat_hull");
            if (t == "track") return Loc.T("part.cat_track");
            if (t == "wheel") return Loc.T("part.cat_wheel");
            if (t == "weaponstatic") return Loc.T("part.cat_weapon");
            if (t == "optics") return Loc.T("part.cat_optics");
            if (t == "hatch") return Loc.T("part.cat_hatch");
            if (t == "armored") return Loc.T("part.cat_armored");
            if (t == "decorator") return Loc.T("part.cat_decorator");
            return partType ?? Loc.T("part.cat_default");
        }

        private static string StripComment(string s)
        {
            int idx = s.IndexOf("//", StringComparison.Ordinal);
            if (idx >= 0) s = s.Substring(0, idx);
            idx = s.IndexOf(';');
            if (idx >= 0) s = s.Substring(0, idx);
            idx = s.IndexOf('#');
            if (idx >= 0) s = s.Substring(0, idx);
            return s;
        }
    }
}
