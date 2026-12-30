using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ToWDynamicCampaign
{
    public sealed class LanguageInfo
    {
        public string Code { get; set; }
        public string DisplayName { get; set; }
        public string GameLocale { get; set; }

        public override string ToString()
        {
            return string.IsNullOrEmpty(DisplayName) ? Code : DisplayName;
        }
    }

    /// <summary>
    /// Lightweight, zero-dependency JSON localization manager.
    /// Locale files live in Data\Locale\&lt;code&gt;.json with optional fallback to zh.json.
    /// Adding a new language only requires dropping another JSON file into Data\Locale\.
    /// </summary>
    public static class Loc
    {
        private static readonly object Sync = new object();
        private static Dictionary<string, string> _current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, string> _fallback = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static string _appRoot = string.Empty;
        private static string _currentLang = "zh";
        private static string _gameLocale = "zh";
        private static bool _loaded;

        public static string CurrentLanguage
        {
            get { EnsureLoaded(); return _currentLang; }
        }

        public static string GameLocale
        {
            get { EnsureLoaded(); return _gameLocale; }
        }

        public static void Load(string appRoot, string languageCode)
        {
            lock (Sync)
            {
                _appRoot = string.IsNullOrEmpty(appRoot) ? ResolveDefaultAppRoot() : appRoot;
                string localeDir = GetLocaleDir(_appRoot);
                _fallback = LoadDict(Path.Combine(localeDir, "zh.json"));

                string lang = string.IsNullOrEmpty(languageCode) ? "zh" : languageCode.Trim().ToLowerInvariant();
                string targetPath = Path.Combine(localeDir, lang + ".json");
                if (!File.Exists(targetPath))
                {
                    lang = "zh";
                    targetPath = Path.Combine(localeDir, "zh.json");
                }

                Dictionary<string, string> dict = string.Equals(lang, "zh", StringComparison.OrdinalIgnoreCase)
                    ? new Dictionary<string, string>(_fallback, StringComparer.OrdinalIgnoreCase)
                    : LoadDict(targetPath);

                _current = dict;
                _currentLang = lang;
                string gl;
                if (!dict.TryGetValue("_meta.gameLocale", out gl) || string.IsNullOrEmpty(gl))
                    gl = lang == "zh" ? "zh" : (lang == "ru" ? "ru" : "en");
                _gameLocale = gl;
                _loaded = true;
            }
        }

        public static void EnsureLoaded()
        {
            if (_loaded) return;
            lock (Sync)
            {
                if (_loaded) return;
                string root = ResolveDefaultAppRoot();
                string lang = ReadConfig(root, "Language");
                Load(root, string.IsNullOrEmpty(lang) ? "zh" : lang);
            }
        }

        public static string T(string key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            EnsureLoaded();
            string val;
            if (_current.TryGetValue(key, out val) && val != null) return val;
            if (_fallback.TryGetValue(key, out val) && val != null) return val;
            return key;
        }

        public static string TOr(string key, string defaultValue)
        {
            if (string.IsNullOrEmpty(key)) return defaultValue ?? string.Empty;
            EnsureLoaded();
            string val;
            if (_current.TryGetValue(key, out val) && !string.IsNullOrEmpty(val)) return val;
            if (_fallback.TryGetValue(key, out val) && !string.IsNullOrEmpty(val)) return val;
            return defaultValue ?? key;
        }

        /// <summary>
        /// Returns localized override for the ACTIVE language only (without falling back to zh.json),
        /// useful when data files (JSON) already hold the original Chinese text.
        /// </summary>
        public static string TData(string key, string dataDefault)
        {
            if (string.IsNullOrEmpty(key)) return dataDefault ?? string.Empty;
            EnsureLoaded();
            string val;
            if (_current.TryGetValue(key, out val) && !string.IsNullOrEmpty(val)) return val;
            if (!string.IsNullOrEmpty(dataDefault)) return dataDefault;
            if (_fallback.TryGetValue(key, out val) && !string.IsNullOrEmpty(val)) return val;
            return key;
        }

        public static string F(string key, params object[] args)
        {
            string fmt = T(key);
            if (args == null || args.Length == 0) return fmt;
            try
            {
                return string.Format(fmt, args);
            }
            catch
            {
                return fmt;
            }
        }

        public static bool HasKey(string langCode, string key)
        {
            EnsureLoaded();
            string path = Path.Combine(GetLocaleDir(_appRoot), langCode + ".json");
            Dictionary<string, string> d = LoadDict(path);
            return d.ContainsKey(key);
        }

        public static Dictionary<string, string> LoadRawDictionary(string appRoot, string langCode)
        {
            string root = string.IsNullOrEmpty(appRoot) ? ResolveDefaultAppRoot() : appRoot;
            return LoadDict(Path.Combine(GetLocaleDir(root), langCode + ".json"));
        }

        public static List<LanguageInfo> GetAvailableLanguages(string appRoot)
        {
            string root = string.IsNullOrEmpty(appRoot) ? ResolveDefaultAppRoot() : appRoot;
            string dir = GetLocaleDir(root);
            List<LanguageInfo> list = new List<LanguageInfo>();
            if (!Directory.Exists(dir)) return list;

            string[] files = Directory.GetFiles(dir, "*.json");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (string file in files)
            {
                string code = Path.GetFileNameWithoutExtension(file);
                Dictionary<string, string> dict = LoadDict(file);
                string disp;
                if (!dict.TryGetValue("_meta.displayName", out disp) || string.IsNullOrEmpty(disp))
                    disp = code;
                string gl;
                if (!dict.TryGetValue("_meta.gameLocale", out gl) || string.IsNullOrEmpty(gl))
                    gl = code;
                list.Add(new LanguageInfo { Code = code, DisplayName = disp, GameLocale = gl });
            }
            return list;
        }

        public static string GetLocaleDir(string appRoot)
        {
            return Path.Combine(Path.Combine(appRoot ?? string.Empty, "Data"), "Locale");
        }

        public static string ReadConfig(string appRoot, string key)
        {
            string path = Path.Combine(appRoot ?? string.Empty, "ToW_DynamicCampaign.ini");
            if (!File.Exists(path)) return string.Empty;
            try
            {
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string t = line.Trim();
                    if (t.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                        return t.Substring(key.Length + 1).Trim();
                }
            }
            catch
            {
            }
            return string.Empty;
        }

        public static void SaveConfig(string appRoot, string gameRoot, string languageCode)
        {
            try
            {
                string path = Path.Combine(appRoot ?? string.Empty, "ToW_DynamicCampaign.ini");
                string existingGame = gameRoot;
                string existingLang = languageCode;
                if (string.IsNullOrEmpty(existingGame)) existingGame = ReadConfig(appRoot, "GamePath");
                if (string.IsNullOrEmpty(existingLang)) existingLang = ReadConfig(appRoot, "Language");
                if (string.IsNullOrEmpty(existingLang)) existingLang = "zh";

                StringBuilder sb = new StringBuilder();
                sb.Append("GamePath=").Append(existingGame ?? string.Empty).Append("\r\n");
                sb.Append("Language=").Append(existingLang).Append("\r\n");
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch
            {
            }
        }

        public static string StatusLabel(string statusCode)
        {
            if (string.Equals(statusCode, "Damaged", StringComparison.OrdinalIgnoreCase))
                return T("common.status.damaged");
            if (string.Equals(statusCode, "Destroyed", StringComparison.OrdinalIgnoreCase))
                return T("common.status.destroyed");
            return T("common.status.active");
        }

        public static string ModeLabel(string modeCode)
        {
            if (string.Equals(modeCode, "DEFENSE", StringComparison.OrdinalIgnoreCase))
                return T("common.mode.defense");
            return T("common.mode.attack");
        }

        public static string VetLabel(int level)
        {
            if (level >= 3) return T("common.vet.3");
            if (level == 2) return T("common.vet.2");
            if (level == 1) return T("common.vet.1");
            return T("common.vet.0");
        }

        public static string RoleLabel(string roleCode)
        {
            if (string.IsNullOrEmpty(roleCode)) return T("common.role.member");
            string norm = roleCode.Trim().ToLowerInvariant();
            if (norm == "commander") return T("common.role.commander");
            if (norm == "driver") return T("common.role.driver");
            if (norm == "gunner") return T("common.role.gunner");
            if (norm == "loader") return T("common.role.loader");
            if (norm == "radioman") return T("common.role.radioman");
            return roleCode;
        }

        public static string SeverityLabel(string sevCode)
        {
            if (string.IsNullOrEmpty(sevCode)) return string.Empty;
            string s = sevCode.Trim();
            if (s == "-") return "-";
            if (string.Equals(s, "Heavy", StringComparison.OrdinalIgnoreCase) || s == "重创") return T("common.severity.heavy");
            if (string.Equals(s, "Medium", StringComparison.OrdinalIgnoreCase) || s == "中伤") return T("common.severity.medium");
            if (string.Equals(s, "Light", StringComparison.OrdinalIgnoreCase) || s == "轻伤") return T("common.severity.light");
            if (string.Equals(s, "Intact", StringComparison.OrdinalIgnoreCase) || s == "完好") return T("common.severity.intact");
            if (string.Equals(s, "Destroyed", StringComparison.OrdinalIgnoreCase) || s == "击毁报废") return T("common.severity.destroyed");
            if (string.Equals(s, "Damaged", StringComparison.OrdinalIgnoreCase) || s == "受损") return T("common.severity.damaged");
            if (string.Equals(s, "Abandoned", StringComparison.OrdinalIgnoreCase) || s == "遗弃") return T("common.severity.abandoned");
            if (string.Equals(s, "NeedsCrew", StringComparison.OrdinalIgnoreCase) || s == "待配员") return T("common.severity.needs_crew");
            return s;
        }

        public static string EventLabel(string eventCode)
        {
            if (string.IsNullOrEmpty(eventCode)) return string.Empty;
            string e = eventCode.Trim();
            if (e == "战损" || string.Equals(e, "Damage", StringComparison.OrdinalIgnoreCase)) return T("common.event.damage");
            if (e == "维修" || string.Equals(e, "Repair", StringComparison.OrdinalIgnoreCase)) return T("common.event.repair");
            if (e == "部件维修" || string.Equals(e, "PartRepair", StringComparison.OrdinalIgnoreCase)) return T("common.event.part_repair");
            if (e == "缴获" || string.Equals(e, "Capture", StringComparison.OrdinalIgnoreCase)) return T("common.event.capture");
            return e;
        }

        public static string NormalizeDoctrineKey(string doctrine)
        {
            if (string.IsNullOrEmpty(doctrine)) return "balanced";
            string d = doctrine.Trim().ToLowerInvariant();
            if (d == "infantry" || d.Contains("步兵") || d.Contains("infantry")) return "infantry";
            if (d == "armor" || d.Contains("装甲") || d.Contains("armor")) return "armor";
            if (d == "at" || d.Contains("反坦克") || d.Contains("anti-tank") || d.Contains("at &")) return "at";
            return "balanced";
        }

        public static string DoctrineLabel(string doctrine)
        {
            return T("doctrine." + NormalizeDoctrineKey(doctrine));
        }

        public static string ModeShortLabel(string modeCode)
        {
            if (string.Equals(modeCode, "DEFENSE", StringComparison.OrdinalIgnoreCase))
                return T("common.mode.defense_short");
            return T("common.mode.attack_short");
        }

        public static string MapName(string mapId, string fallback)
        {
            if (string.IsNullOrEmpty(mapId)) return fallback ?? string.Empty;
            return TData("map." + mapId, fallback);
        }

        public static string TerrainName(string terrainTag)
        {
            if (string.IsNullOrEmpty(terrainTag)) return string.Empty;
            return TData("terrain." + terrainTag, terrainTag);
        }

        public static string FactionName(string factionId, string fallback)
        {
            if (string.IsNullOrEmpty(factionId)) return fallback ?? string.Empty;
            return TData("faction." + factionId, fallback);
        }

        public static string TheaterName(string theaterId, string fallback)
        {
            if (string.IsNullOrEmpty(theaterId)) return fallback ?? string.Empty;
            return TData("theater." + theaterId, fallback);
        }

        public static string LocalizedDisplayName(string rawName)
        {
            if (string.IsNullOrEmpty(rawName)) return string.Empty;
            if (rawName.StartsWith("[缴获]", StringComparison.Ordinal))
                return T("common.captured_prefix") + rawName.Substring("[缴获]".Length).TrimStart();
            if (rawName.StartsWith("[Captured]", StringComparison.OrdinalIgnoreCase))
                return T("common.captured_prefix") + rawName.Substring("[Captured]".Length).TrimStart();
            return rawName;
        }

        public static string OutcomeLabel(string outcomeCode)
        {
            if (string.Equals(outcomeCode, "Lost", StringComparison.OrdinalIgnoreCase))
                return T("common.outcome.lost");
            if (string.Equals(outcomeCode, "Damaged", StringComparison.OrdinalIgnoreCase))
                return T("common.outcome.damaged");
            return T("common.outcome.survived");
        }

        public static string UnitClassLabel(string clsCode)
        {
            if (string.IsNullOrEmpty(clsCode)) return T("ui.roster.filter_all");
            return TOr("common.unit_class." + clsCode.Trim().ToLowerInvariant(), clsCode);
        }

        /// <summary>
        /// Returns a localized display name for a tech tree node:
        ///   - In zh locale: returns node.NameZh directly.
        ///   - In non-zh locales: checks locale override "tech.&lt;id&gt;.name", then falls back to
        ///     the game's native localized unit name from UnitCatalog (loaded using Loc.GameLocale),
        ///     and finally node.NameZh.
        /// </summary>
        public static string TechNodeDisplayName(TechNodeDef node, UnitCatalog catalog)
        {
            if (node == null) return string.Empty;
            if (string.Equals(CurrentLanguage, "zh", StringComparison.OrdinalIgnoreCase))
                return node.NameZh ?? node.Id ?? string.Empty;

            string locOverride;
            if (!string.IsNullOrEmpty(node.Id) &&
                _current.TryGetValue("tech." + node.Id + ".name", out locOverride) &&
                !string.IsNullOrEmpty(locOverride))
            {
                return locOverride;
            }

            if (catalog != null && !string.IsNullOrEmpty(node.UnitFullName))
            {
                UnitCatalogEntry u = catalog.Find(node.UnitFullName);
                if (u != null && !string.IsNullOrEmpty(u.DisplayName))
                    return u.DisplayName;
            }
            return node.NameZh ?? node.Id ?? string.Empty;
        }

        public static string TechUnitDisplayName(TechNodeDef node, TechUnitUnlockDef unitDef, UnitCatalog catalog)
        {
            if (unitDef == null)
                return TechNodeDisplayName(node, catalog);

            bool isSingleDefault = node != null &&
                (node.UnlockedUnits == null || node.UnlockedUnits.Count <= 1) &&
                string.Equals(unitDef.UnitFullName, node.UnitFullName, StringComparison.OrdinalIgnoreCase);

            if (isSingleDefault && string.IsNullOrEmpty(unitDef.NameZh))
                return TechNodeDisplayName(node, catalog);

            if (string.Equals(CurrentLanguage, "zh", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(unitDef.NameZh)) return unitDef.NameZh;
                if (catalog != null && !string.IsNullOrEmpty(unitDef.UnitFullName))
                {
                    UnitCatalogEntry u = catalog.Find(unitDef.UnitFullName);
                    if (u != null && !string.IsNullOrEmpty(u.DisplayName)) return u.DisplayName;
                }
                return node != null ? (node.NameZh ?? node.Id ?? string.Empty) : unitDef.UnitFullName;
            }

            if (catalog != null && !string.IsNullOrEmpty(unitDef.UnitFullName))
            {
                UnitCatalogEntry u = catalog.Find(unitDef.UnitFullName);
                if (u != null && !string.IsNullOrEmpty(u.DisplayName)) return u.DisplayName;
            }
            if (!string.IsNullOrEmpty(unitDef.NameZh)) return unitDef.NameZh;
            return TechNodeDisplayName(node, catalog);
        }

        public static string ResolveDefaultAppRoot()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            if (Directory.Exists(GetLocaleDir(baseDir))) return baseDir;
            string cwd = Directory.GetCurrentDirectory();
            if (Directory.Exists(GetLocaleDir(cwd))) return cwd;
            string cwdDc = Path.Combine(cwd, "ToW_DynamicCampaign");
            if (Directory.Exists(GetLocaleDir(cwdDc))) return cwdDc;
            string walk = baseDir;
            for (int i = 0; i < 4; i++)
            {
                if (string.IsNullOrEmpty(walk)) break;
                string candidate = Path.Combine(walk, "ToW_DynamicCampaign");
                if (Directory.Exists(GetLocaleDir(candidate))) return candidate;
                DirectoryInfo parent = Directory.GetParent(walk.TrimEnd('\\', '/'));
                walk = parent == null ? string.Empty : parent.FullName;
            }
            return baseDir;
        }

        private static Dictionary<string, string> LoadDict(string path)
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return result;
            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                object parsed = ser.DeserializeObject(json);
                Flatten(parsed, string.Empty, result);
            }
            catch
            {
            }
            return result;
        }

        private static void Flatten(object obj, string prefix, Dictionary<string, string> target)
        {
            Dictionary<string, object> map = obj as Dictionary<string, object>;
            if (map != null)
            {
                foreach (KeyValuePair<string, object> kv in map)
                {
                    string key = string.IsNullOrEmpty(prefix) ? kv.Key : (prefix + "." + kv.Key);
                    Flatten(kv.Value, key, target);
                }
                return;
            }
            if (!string.IsNullOrEmpty(prefix) && obj != null)
            {
                target[prefix] = obj.ToString();
            }
        }
    }
}
