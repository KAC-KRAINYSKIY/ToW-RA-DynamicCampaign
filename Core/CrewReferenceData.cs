using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Loads authentic rank IDs/names (Data\Settings\ranks.ini + Local\zh\ranks.utf8) and
    /// medal/award IDs/names (Data\Settings\awards.ini + Local\zh\awards.utf8) from the game root.
    /// Zero hardcoded guessing; gracefully falls back to raw keys if localized text is absent.
    /// </summary>
    public sealed class CrewReferenceData
    {
        private readonly Dictionary<string, List<string>> _ranksByCountry =
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _rankZh =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, string> _awardKeyById =
            new Dictionary<int, string>();
        private readonly Dictionary<string, string> _awardZh =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static CrewReferenceData Load(string gameRoot)
        {
            return Load(gameRoot, string.Empty);
        }

        public static CrewReferenceData Load(string gameRoot, string overlayModName)
        {
            CrewReferenceData data = new CrewReferenceData();
            if (string.IsNullOrEmpty(gameRoot) || !Directory.Exists(gameRoot)) return data;

            string bundledRoot = ModAssetResolver.ResolveBundledAssetsRoot();

            string ranksIni = ModAssetResolver.ResolveReadPath(gameRoot, overlayModName, "Data/Settings/ranks.ini");
            string awardsIni = ModAssetResolver.ResolveReadPath(gameRoot, overlayModName, "Data/Settings/awards.ini", false);
            if (!string.IsNullOrEmpty(ranksIni)) data.LoadRanksIni(ranksIni);
            if (!string.IsNullOrEmpty(awardsIni)) data.LoadAwardsIni(awardsIni);
            if (!string.IsNullOrEmpty(bundledRoot))
            {
                string bundledAwardsPatch = Path.Combine(bundledRoot, Path.Combine("SettingsPatches", "awards_rus.ini"));
                if (File.Exists(bundledAwardsPatch)) data.AppendAwardsIni(bundledAwardsPatch);
            }

            // Load fallback locales first, then overlay active Loc.GameLocale on top so
            // switching between ZH / EN / other languages displays matching ranks and medals.
            // IMPORTANT: resolve upstream awards.utf8 WITHOUT bundled assets first so the
            // partial bundled patch file never shadows vanilla/upstream award names!
            string activeLoc = string.IsNullOrEmpty(Loc.GameLocale) ? "zh" : Loc.GameLocale;
            List<string> localeOrder = new List<string> { "zh", "en" };
            localeOrder.RemoveAll(delegate(string s) { return string.Equals(s, activeLoc, StringComparison.OrdinalIgnoreCase); });
            localeOrder.Add(activeLoc);

            foreach (string loc in localeOrder)
            {
                string rPath = ModAssetResolver.ResolveReadPath(gameRoot, overlayModName, "Local/" + loc + "/ranks.utf8");
                if (!string.IsNullOrEmpty(rPath)) data.LoadUtf8Table(rPath, data._rankZh);
                string aPath = ModAssetResolver.ResolveReadPath(gameRoot, overlayModName, "Local/" + loc + "/awards.utf8", false);
                if (!string.IsNullOrEmpty(aPath)) data.LoadUtf8Table(aPath, data._awardZh);
                if (!string.IsNullOrEmpty(bundledRoot))
                {
                    string bAwardsLoc = Path.Combine(bundledRoot, Path.Combine("Local", Path.Combine(loc, "awards.utf8")));
                    if (File.Exists(bAwardsLoc)) data.LoadUtf8Table(bAwardsLoc, data._awardZh);
                }
            }
            return data;
        }

        private void LoadRanksIni(string path)
        {
            if (!File.Exists(path)) return;
            string currentCountry = string.Empty;
            string[] lines = File.ReadAllLines(path, Encoding.GetEncoding(1251));
            foreach (string raw in lines)
            {
                string line = StripComment(raw).Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    currentCountry = line.Substring(1, line.Length - 2).Trim();
                    if (!_ranksByCountry.ContainsKey(currentCountry))
                        _ranksByCountry[currentCountry] = new List<string>();
                    continue;
                }
                if (currentCountry.Length == 0) continue;
                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 &&
                    (string.Equals(parts[0], "Soldier", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(parts[0], "Officer", StringComparison.OrdinalIgnoreCase)))
                {
                    _ranksByCountry[currentCountry].Add(parts[1]);
                }
            }
        }

        private void LoadAwardsIni(string path)
        {
            if (!File.Exists(path)) return;
            string text = File.ReadAllText(path, Encoding.GetEncoding(1251));
            int id = 0;
            foreach (Match m in Regex.Matches(text, @"(?m)^\[([^\]]+)\]"))
            {
                string key = m.Groups[1].Value.Trim();
                if (key.Length > 0)
                {
                    _awardKeyById[id] = key;
                    id++;
                }
            }
        }

        private void AppendAwardsIni(string patchPath)
        {
            if (!File.Exists(patchPath)) return;
            HashSet<string> existing = new HashSet<string>(_awardKeyById.Values, StringComparer.OrdinalIgnoreCase);
            int nextId = 0;
            foreach (int k in _awardKeyById.Keys)
                if (k >= nextId) nextId = k + 1;

            string text = File.ReadAllText(patchPath, Encoding.ASCII);
            foreach (Match m in Regex.Matches(text, @"(?m)^\[([^\]]+)\]"))
            {
                string key = m.Groups[1].Value.Trim();
                if (key.Length > 0 && existing.Add(key))
                {
                    _awardKeyById[nextId] = key;
                    nextId++;
                }
            }
        }

        private void LoadUtf8Table(string path, Dictionary<string, string> target)
        {
            if (!File.Exists(path)) return;
            foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                int sep = raw.IndexOf('\t');
                if (sep <= 0) continue;
                string k = raw.Substring(0, sep).Trim();
                string v = raw.Substring(sep + 1).Trim();
                if (k.Length > 0 && v.Length > 0)
                    target[k] = v;
            }
        }

        private static string StripComment(string s)
        {
            int idx = s.IndexOf("//", StringComparison.Ordinal);
            if (idx >= 0) s = s.Substring(0, idx);
            idx = s.IndexOf(';');
            if (idx >= 0) s = s.Substring(0, idx);
            return s;
        }

        public string GetRankNameById(string country, int rankId)
        {
            if (string.IsNullOrEmpty(country) || rankId < 0) return string.Empty;
            List<string> list;
            if (!_ranksByCountry.TryGetValue(country, out list))
            {
                // Case-insensitive match
                foreach (KeyValuePair<string, List<string>> kv in _ranksByCountry)
                {
                    if (string.Equals(kv.Key, country, StringComparison.OrdinalIgnoreCase))
                    {
                        list = kv.Value;
                        break;
                    }
                }
            }
            if (list == null || list.Count == 0) return string.Empty;
            if (rankId >= list.Count) return list[list.Count - 1];
            return list[rankId];
        }

        public string FormatRankZh(string country, string rankName, int rankId)
        {
            string rName = !string.IsNullOrEmpty(rankName) ? rankName : GetRankNameById(country, rankId);
            if (string.IsNullOrEmpty(rName)) return "-";

            string cKey = NormalizeCountrySection(country);
            string val;
            if (_rankZh.TryGetValue(cKey + "." + rName, out val)) return val;
            foreach (KeyValuePair<string, string> kv in _rankZh)
            {
                if (kv.Key.EndsWith("." + rName, StringComparison.OrdinalIgnoreCase))
                    return kv.Value;
            }
            return rName.Replace('_', ' ');
        }

        public string FormatAwardZh(int awardId)
        {
            string key;
            if (!_awardKeyById.TryGetValue(awardId, out key)) return "#" + awardId;
            string val;
            if (_awardZh.TryGetValue("award." + key, out val)) return val;
            return key;
        }

        public string FormatAwardsListZh(List<int> awardIds)
        {
            if (awardIds == null || awardIds.Count == 0) return "-";
            List<string> names = new List<string>();
            foreach (int id in awardIds)
                names.Add(FormatAwardZh(id));
            return string.Join(", ", names.ToArray());
        }

        public static string LevelIntToName(int lvl)
        {
            if (lvl >= 3) return "elite";
            if (lvl == 2) return "veteran";
            if (lvl == 1) return "regular";
            return "novice";
        }

        public static string LevelIntToZh(int lvl)
        {
            return Loc.VetLabel(lvl);
        }

        public static string JobLabelZh(string job)
        {
            if (string.IsNullOrEmpty(job)) return Loc.T("common.role.member");
            string j = job.ToLowerInvariant();
            if (j == "commander" || j == "commander_engineer") return Loc.T("common.role.commander");
            if (j == "driver") return Loc.T("common.role.driver");
            if (j == "shooter") return Loc.T("common.role.shooter");
            if (j == "loader") return Loc.T("common.role.loader");
            if (j == "machinegunner") return Loc.T("common.role.machinegunner");
            if (j == "sniper") return Loc.T("common.role.sniper");
            if (j == "recon") return Loc.T("common.role.recon");
            if (j == "engineer") return Loc.T("common.role.engineer");
            if (j == "infantry") return Loc.T("common.role.infantry");
            if (j.StartsWith("passenger")) return Loc.T("common.role.member");
            return job;
        }

        private static string NormalizeCountrySection(string country)
        {
            if (string.IsNullOrEmpty(country)) return "Rus";
            if (string.Equals(country, "rus", StringComparison.OrdinalIgnoreCase)) return "Rus";
            if (string.Equals(country, "ger", StringComparison.OrdinalIgnoreCase)) return "Ger";
            if (string.Equals(country, "usa", StringComparison.OrdinalIgnoreCase)) return "USA";
            if (string.Equals(country, "uk", StringComparison.OrdinalIgnoreCase)) return "UK";
            if (string.Equals(country, "fr", StringComparison.OrdinalIgnoreCase)) return "Fr";
            if (string.Equals(country, "pol", StringComparison.OrdinalIgnoreCase)) return "Pol";
            return country;
        }
    }
}
