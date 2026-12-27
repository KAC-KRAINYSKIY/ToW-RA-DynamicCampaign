using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;
using ToWRearmedEditor;

namespace ToWDynamicCampaign
{
    public sealed class CrewSlotDef
    {
        public string SlotIndex;      // "01", "02", ...
        public string PlacementName;
        public string Job;            // commander / driver / loader / shooter / infantry / machinegunner
        public string HumanUnitPath;  // human/rus/tankman
        public string Rank;           // starshiy_leitenant / ryadovoy
        public string BackpackSet;    // Commander_Nagant / Rifle_Mosin...
    }

    public sealed class UnitCatalogEntry
    {
        public string FullName;          // normalized lowercase: tanks/rus/t_34_mod_1943
        public string RelativeFolder;    // actual casing relative to Data\Units
        public string Classification;
        public string Country;
        public string UnitName;          // [Base] Name
        public string DisplayName;       // localized Chinese/English fallback
        public int Cost;
        public string RatingType;
        public int StartYear;
        public int EndYear;
        public string CrewSetName;       // e.g. Main / Rus
        public string VehicleBackpackSet;
        public List<CrewSlotDef> CrewSlots = new List<CrewSlotDef>();
        public string ArmorSummary = string.Empty;
        public string UnitIniPath;
        public string PartsIniPath;

        public bool IsDetachment
        {
            get { return string.Equals(Classification, "detachment", StringComparison.OrdinalIgnoreCase); }
        }
    }

    /// <summary>
    /// Scans game Data\Units\ (respecting optional overlay Mod) and Generator\*\limits.xml
    /// to build a rich catalog including unit costs, service dates, crew slots, and armor summaries.
    /// </summary>
    public sealed class UnitCatalog
    {
        private readonly Dictionary<string, UnitCatalogEntry> _byFullName =
            new Dictionary<string, UnitCatalogEntry>(StringComparer.OrdinalIgnoreCase);
        public readonly List<UnitCatalogEntry> AllUnits = new List<UnitCatalogEntry>();
        private readonly Dictionary<string, string> _locMap =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public UnitCatalogEntry Find(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return null;
            string key = NormalizeFullName(fullName);
            UnitCatalogEntry entry;
            return _byFullName.TryGetValue(key, out entry) ? entry : null;
        }

        public static string NormalizeFullName(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return string.Empty;
            string s = fullName.Replace('\\', '/').Trim();
            if (s.StartsWith("data/units/", StringComparison.OrdinalIgnoreCase))
                s = s.Substring("data/units/".Length);
            return s.Trim('/').ToLowerInvariant();
        }

        public static UnitCatalog Load(string gameRoot, string overlayModName)
        {
            UnitCatalog catalog = new UnitCatalog();
            List<string> modRoots = ModAssetResolver.CollectActiveModRoots(gameRoot, overlayModName);
            catalog.LoadLocalization(gameRoot, modRoots);

            Dictionary<string, int[]> dateRanges = LoadAllowedUnitDates(gameRoot);
            HashSet<string> seenRel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            List<string> roots = new List<string>();
            foreach (string mr in modRoots)
            {
                string modUnits = Path.Combine(mr, Path.Combine("Data", "Units"));
                if (Directory.Exists(modUnits)) roots.Add(modUnits);
            }
            string baseUnits = Path.Combine(gameRoot, Path.Combine("Data", "Units"));
            if (Directory.Exists(baseUnits)) roots.Add(baseUnits);

            foreach (string unitsRoot in roots)
            {
                foreach (string clsDir in Directory.GetDirectories(unitsRoot))
                {
                    string clsName = Path.GetFileName(clsDir);
                    if (string.Equals(clsName, "Human", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(clsName, "Container", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(clsName, "Fortification", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(clsName, "Planes", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(clsName, "Helicopter", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    foreach (string countryDir in Directory.GetDirectories(clsDir))
                    {
                        string countryName = Path.GetFileName(countryDir);
                        foreach (string unitDir in Directory.GetDirectories(countryDir))
                        {
                            string unitFolder = Path.GetFileName(unitDir);
                            string unitIniPath = Path.Combine(unitDir, "unit.ini");
                            if (!File.Exists(unitIniPath)) continue;

                            string rel = clsName + "/" + countryName + "/" + unitFolder;
                            if (!seenRel.Add(rel)) continue;

                            UnitCatalogEntry entry = ParseUnitEntry(gameRoot, overlayModName, clsName, countryName, unitFolder, unitIniPath, dateRanges, catalog._locMap);
                            if (entry != null && !catalog._byFullName.ContainsKey(entry.FullName))
                            {
                                catalog._byFullName[entry.FullName] = entry;
                                catalog.AllUnits.Add(entry);
                            }
                        }
                    }
                }
            }

            return catalog;
        }

        private void LoadLocalization(string gameRoot, List<string> modRoots)
        {
            string gl = Loc.GameLocale;
            string[] relFiles = new[]
            {
                Path.Combine("Local", Path.Combine(gl, "units.utf8")),
                Path.Combine("Local", Path.Combine("zh", "units.utf8")),
                Path.Combine("Local", Path.Combine("en", "units.utf8")),
                Path.Combine("Data", Path.Combine("Local", Path.Combine(gl, "units.utf8"))),
                Path.Combine("Data", Path.Combine("Local", Path.Combine("zh", "units.utf8")))
            };
            List<string> searchRoots = new List<string>(modRoots);
            searchRoots.Add(gameRoot);

            foreach (string root in searchRoots)
            {
                foreach (string rel in relFiles)
                {
                    string p = Path.Combine(root, rel);
                    if (!File.Exists(p)) continue;
                    try
                    {
                        string[] lines = File.ReadAllLines(p, System.Text.Encoding.UTF8);
                        string curKey = null;
                        foreach (string raw in lines)
                        {
                            string s = raw.Trim();
                            if (s.Length == 0) continue;
                            int tab = s.IndexOf('\t');
                            if (tab > 0)
                            {
                                string k = s.Substring(0, tab).Trim();
                                string v = s.Substring(tab + 1).Trim();
                                if (k.Length > 0 && v.Length > 0 && !_locMap.ContainsKey(k))
                                    _locMap[k] = v;
                                curKey = null;
                            }
                            else if (s.StartsWith("[") && s.EndsWith("]"))
                            {
                                curKey = s.Substring(1, s.Length - 2).Trim();
                            }
                            else if (curKey != null && !_locMap.ContainsKey(curKey))
                            {
                                _locMap[curKey] = s;
                                curKey = null;
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }

        private static UnitCatalogEntry ParseUnitEntry(
            string gameRoot,
            string overlayModName,
            string clsName,
            string countryName,
            string unitFolder,
            string unitIniPath,
            Dictionary<string, int[]> dateRanges,
            Dictionary<string, string> locMap)
        {
            try
            {
                IniDocument ini = IniDocument.Load(unitIniPath);
                Dictionary<string, string> baseMap = ExtractSectionMap(ini, "Base");
                if (baseMap.Count == 0) return null;

                UnitCatalogEntry e = new UnitCatalogEntry();
                e.RelativeFolder = clsName + "/" + countryName + "/" + unitFolder;
                e.FullName = e.RelativeFolder.ToLowerInvariant();
                e.Classification = GetMapVal(baseMap, "Classification", clsName);
                e.Country = GetMapVal(baseMap, "Country", countryName);
                e.UnitName = GetMapVal(baseMap, "Name", unitFolder);
                e.RatingType = GetMapVal(baseMap, "RatingType", clsName);
                int cost;
                int.TryParse(GetMapVal(baseMap, "Cost", "50"), NumberStyles.Integer, CultureInfo.InvariantCulture, out cost);
                e.Cost = cost > 0 ? cost : 50;
                e.UnitIniPath = unitIniPath;

                // Resolve localized name if available (tab-separated Classification.Country.Name takes priority).
                string loc;
                string fullLocKey = clsName + "." + e.Country + "." + e.UnitName;
                string folderLocKey = clsName + "." + e.Country + "." + unitFolder;
                if (locMap.TryGetValue(fullLocKey, out loc) ||
                    locMap.TryGetValue(folderLocKey, out loc) ||
                    locMap.TryGetValue(e.UnitName + ".FullName", out loc) ||
                    locMap.TryGetValue(e.UnitName, out loc) ||
                    locMap.TryGetValue(unitFolder + ".FullName", out loc))
                {
                    e.DisplayName = loc;
                }
                else
                {
                    e.DisplayName = e.UnitName.Replace('_', ' ');
                }

                int[] dr;
                if (dateRanges.TryGetValue(e.FullName, out dr))
                {
                    e.StartYear = dr[0];
                    e.EndYear = dr[1];
                }
                else
                {
                    e.StartYear = 1941;
                    e.EndYear = 1945;
                }

                string partsPath = Path.Combine(Path.GetDirectoryName(unitIniPath), "parts.ini");
                if (!File.Exists(partsPath))
                {
                    string relParts = "Data/Units/" + clsName + "/" + countryName + "/" + unitFolder + "/parts.ini";
                    string resolved = ModAssetResolver.ResolveReadPath(gameRoot, overlayModName, relParts);
                    if (!string.IsNullOrEmpty(resolved) && File.Exists(resolved)) partsPath = resolved;
                }
                if (File.Exists(partsPath))
                {
                    e.PartsIniPath = partsPath;
                    ParsePartsMetadata(e, partsPath);
                }

                return e;
            }
            catch
            {
                return null;
            }
        }

        private static void ParsePartsMetadata(UnitCatalogEntry e, string partsPath)
        {
            try
            {
                IniDocument parts = IniDocument.Load(partsPath);
                Dictionary<string, Dictionary<string, string>> sections = GroupBySection(parts);
                Dictionary<string, string> chosenCrew = null;
                Dictionary<string, string> firstBackpack = null;
                int maxFrontArmor = 0;

                foreach (KeyValuePair<string, Dictionary<string, string>> kv in sections)
                {
                    string secName = kv.Key;
                    Dictionary<string, string> sec = kv.Value;
                    string type = GetMapVal(sec, "Type", string.Empty);

                    if (chosenCrew == null &&
                        (string.Equals(type, "CrewSet", StringComparison.OrdinalIgnoreCase) ||
                         secName.StartsWith("CrewSet_", StringComparison.OrdinalIgnoreCase)))
                    {
                        chosenCrew = sec;
                    }
                    else if (chosenCrew != null &&
                             secName.Equals("CrewSet_Main", StringComparison.OrdinalIgnoreCase))
                    {
                        chosenCrew = sec;
                    }

                    if (firstBackpack == null &&
                        (string.Equals(type, "BackPackSet", StringComparison.OrdinalIgnoreCase) ||
                         secName.StartsWith("BackpackSet_", StringComparison.OrdinalIgnoreCase) ||
                         secName.StartsWith("BackPackSet_", StringComparison.OrdinalIgnoreCase)))
                    {
                        firstBackpack = sec;
                    }

                    string armorVal = GetMapVal(sec, "Armor", string.Empty);
                    if (armorVal.Length > 0 &&
                        (secName.IndexOf("Hull", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         secName.IndexOf("Turret", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         secName.IndexOf("Front", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        string[] nums = armorVal.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        int front;
                        if (nums.Length > 0 && int.TryParse(nums[0], out front) && front > maxFrontArmor)
                            maxFrontArmor = front;
                    }
                }

                if (maxFrontArmor > 0)
                    e.ArmorSummary = Loc.F("msg.armor_front_max", maxFrontArmor);

                e.VehicleBackpackSet = firstBackpack != null ? GetMapVal(firstBackpack, "Name", "Mixed") : "Mixed";

                if (chosenCrew != null)
                {
                    e.CrewSetName = GetMapVal(chosenCrew, "Name", "Main");
                    for (int i = 1; i <= 20; i++)
                    {
                        string idx = i.ToString("00", CultureInfo.InvariantCulture);
                        string cp = GetMapVal(chosenCrew, "Crew" + idx + "_CP", string.Empty);
                        string job = GetMapVal(chosenCrew, "Crew" + idx + "_Job", string.Empty);
                        string unit = GetMapVal(chosenCrew, "Crew" + idx + "_Unit", string.Empty);
                        if (cp.Length == 0 && job.Length == 0 && unit.Length == 0) continue;

                        CrewSlotDef slot = new CrewSlotDef();
                        slot.SlotIndex = idx;
                        slot.PlacementName = cp;
                        slot.Job = (job.Length > 0 ? job : "infantry").ToLowerInvariant();
                        slot.HumanUnitPath = NormalizeFullName(unit);
                        slot.Rank = GetMapVal(chosenCrew, "Crew" + idx + "_Rank", "ryadovoy").ToLowerInvariant();
                        slot.BackpackSet = GetMapVal(chosenCrew, "Crew" + idx + "_BpSet1", string.Empty);
                        e.CrewSlots.Add(slot);
                    }
                }
            }
            catch
            {
            }
        }

        private static Dictionary<string, int[]> LoadAllowedUnitDates(string gameRoot)
        {
            Dictionary<string, int[]> map = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
            string limitsPath = Path.Combine(gameRoot, Path.Combine("Generator", Path.Combine("Kursk_Map_01_rus", "limits.xml")));
            if (!File.Exists(limitsPath)) return map;

            try
            {
                XmlDocument doc = new XmlDocument();
                doc.XmlResolver = null;
                doc.Load(limitsPath);
                XmlNodeList nodes = doc.SelectNodes("//AllowedUnitDates/Unit");
                if (nodes == null) return map;
                for (int i = 0; i < nodes.Count; i++)
                {
                    XmlElement el = nodes[i] as XmlElement;
                    if (el == null) continue;
                    string fn = NormalizeFullName(el.GetAttribute("fullName"));
                    if (fn.Length == 0) continue;
                    int sy = ParseYear(ChildInner(el, "RangeStart"), 1941);
                    int ey = ParseYear(ChildInner(el, "RangeEnd"), 1945);
                    map[fn] = new[] { sy, ey };
                }
            }
            catch
            {
            }
            return map;
        }

        private static int ParseYear(string mmYyyy, int fallback)
        {
            if (string.IsNullOrEmpty(mmYyyy)) return fallback;
            int dot = mmYyyy.LastIndexOf('.');
            string yStr = dot >= 0 ? mmYyyy.Substring(dot + 1) : mmYyyy;
            int y;
            return int.TryParse(yStr.Trim(), out y) ? y : fallback;
        }

        private static string ChildInner(XmlElement parent, string name)
        {
            foreach (XmlNode n in parent.ChildNodes)
            {
                XmlElement el = n as XmlElement;
                if (el != null && string.Equals(el.Name, name, StringComparison.OrdinalIgnoreCase))
                    return (el.InnerText ?? string.Empty).Trim();
            }
            return string.Empty;
        }

        private static Dictionary<string, string> ExtractSectionMap(IniDocument ini, string sectionName)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (ini == null) return map;
            foreach (IniEntry e in ini.Entries)
            {
                if (string.Equals(e.Section, sectionName, StringComparison.OrdinalIgnoreCase) && !map.ContainsKey(e.Key))
                    map[e.Key] = e.Value ?? string.Empty;
            }
            return map;
        }

        private static Dictionary<string, Dictionary<string, string>> GroupBySection(IniDocument ini)
        {
            Dictionary<string, Dictionary<string, string>> res = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            if (ini == null) return res;
            foreach (IniEntry e in ini.Entries)
            {
                string sec = e.Section ?? string.Empty;
                Dictionary<string, string> map;
                if (!res.TryGetValue(sec, out map))
                {
                    map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    res[sec] = map;
                }
                if (!map.ContainsKey(e.Key)) map[e.Key] = e.Value ?? string.Empty;
            }
            return res;
        }

        private static string GetMapVal(Dictionary<string, string> map, string key, string fallback)
        {
            string val;
            if (map != null && map.TryGetValue(key, out val) && !string.IsNullOrEmpty(val))
                return val.Trim();
            return fallback;
        }
    }
}
