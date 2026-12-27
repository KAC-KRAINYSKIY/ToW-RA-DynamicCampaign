using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ToWRearmedEditor
{
    public sealed class SupportPresetInfo
    {
        public string Name;
        public string SupportType;
        public string BackpackSet;
        public string UnitName;
        public int NumberOfUnits;
        public int NumberOfCalls;
        public float Delay;
        public float Timeout;
        public float Calldown;

        public bool IsArtilleryType
        {
            get
            {
                return string.Equals(SupportType, "Artillery", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(SupportType, "Mortar", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(SupportType, "JetMortar", StringComparison.OrdinalIgnoreCase);
            }
        }

        public bool IsAviationType
        {
            get
            {
                return string.Equals(SupportType, "Recon", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(SupportType, "Bomber", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(SupportType, "Fighter", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(SupportType, "Attack", StringComparison.OrdinalIgnoreCase);
            }
        }

        public string TypeLabelZh
        {
            get
            {
                if (string.Equals(SupportType, "Artillery", StringComparison.OrdinalIgnoreCase)) return "榴弹炮";
                if (string.Equals(SupportType, "Mortar", StringComparison.OrdinalIgnoreCase)) return "迫击炮";
                if (string.Equals(SupportType, "JetMortar", StringComparison.OrdinalIgnoreCase)) return "火箭炮";
                if (string.Equals(SupportType, "Bomber", StringComparison.OrdinalIgnoreCase)) return "轰炸机";
                if (string.Equals(SupportType, "Attack", StringComparison.OrdinalIgnoreCase)) return "强击机";
                if (string.Equals(SupportType, "Fighter", StringComparison.OrdinalIgnoreCase)) return "战斗机";
                if (string.Equals(SupportType, "Recon", StringComparison.OrdinalIgnoreCase)) return "侦察机";
                return string.IsNullOrEmpty(SupportType) ? "未知" : SupportType;
            }
        }

        public string DisplayLabel
        {
            get
            {
                return string.Format("[{0}] {1}", TypeLabelZh, Name);
            }
        }
    }

    /// <summary>
    /// Reads Data\Settings\support.ini (respecting active Mod override) so the mission editor
    /// can show preset types, default values, and provide a searchable preset picker.
    /// </summary>
    public sealed class SupportPresetCatalog
    {
        public readonly List<SupportPresetInfo> Presets = new List<SupportPresetInfo>();
        private readonly Dictionary<string, SupportPresetInfo> byName =
            new Dictionary<string, SupportPresetInfo>(StringComparer.OrdinalIgnoreCase);

        public SupportPresetInfo Find(string presetName)
        {
            if (string.IsNullOrEmpty(presetName)) return null;
            SupportPresetInfo info;
            return byName.TryGetValue(presetName.Trim(), out info) ? info : null;
        }

        public static SupportPresetCatalog Load(ModWorkspace workspace)
        {
            SupportPresetCatalog catalog = new SupportPresetCatalog();
            if (workspace == null) return catalog;
            string path = workspace.ResolveReadPath(Path.Combine("Data", Path.Combine("Settings", "support.ini")));
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return catalog;
            return LoadFromFile(path);
        }

        public static SupportPresetCatalog LoadFromFile(string path)
        {
            SupportPresetCatalog catalog = new SupportPresetCatalog();
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return catalog;

            TextFileData data = TextFile.Read(path);
            string[] lines = data.Text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            SupportPresetInfo current = null;

            for (int i = 0; i < lines.Length; i++)
            {
                string s = lines[i].Trim();
                if (s.Length == 0 || s.StartsWith("//") || s.StartsWith(";")) continue;

                // Strip inline // comments if present.
                int slash = s.IndexOf("//", StringComparison.Ordinal);
                if (slash >= 0) s = s.Substring(0, slash).Trim();
                if (s.Length == 0) continue;

                if (s.StartsWith("[") && s.EndsWith("]"))
                {
                    string name = s.Substring(1, s.Length - 2).Trim();
                    if (name.Length == 0) { current = null; continue; }
                    current = new SupportPresetInfo();
                    current.Name = name;
                    if (!catalog.byName.ContainsKey(name))
                    {
                        catalog.byName[name] = current;
                        catalog.Presets.Add(current);
                    }
                    else
                    {
                        // Duplicate section name: keep updating the registered entry.
                        current = catalog.byName[name];
                    }
                    continue;
                }

                if (current == null) continue;
                int split = -1;
                for (int k = 0; k < s.Length; k++)
                {
                    if (s[k] == ' ' || s[k] == '\t') { split = k; break; }
                }
                if (split < 0) continue;
                string key = s.Substring(0, split).Trim();
                string val = s.Substring(split + 1).Trim();

                if (string.Equals(key, "SupportType", StringComparison.OrdinalIgnoreCase))
                    current.SupportType = val;
                else if (string.Equals(key, "BackpackSet", StringComparison.OrdinalIgnoreCase))
                    current.BackpackSet = val;
                else if (string.Equals(key, "UnitName", StringComparison.OrdinalIgnoreCase))
                    current.UnitName = val;
                else if (string.Equals(key, "NumberOfUnits", StringComparison.OrdinalIgnoreCase))
                    int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out current.NumberOfUnits);
                else if (string.Equals(key, "NumberOfCalls", StringComparison.OrdinalIgnoreCase))
                    int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out current.NumberOfCalls);
                else if (string.Equals(key, "Delay", StringComparison.OrdinalIgnoreCase))
                    float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out current.Delay);
                else if (string.Equals(key, "Timeout", StringComparison.OrdinalIgnoreCase))
                    float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out current.Timeout);
                else if (string.Equals(key, "Calldown", StringComparison.OrdinalIgnoreCase))
                    float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out current.Calldown);
            }

            catalog.Presets.Sort(delegate(SupportPresetInfo a, SupportPresetInfo b)
            {
                int typeCmp = string.Compare(a.TypeLabelZh, b.TypeLabelZh, StringComparison.CurrentCultureIgnoreCase);
                if (typeCmp != 0) return typeCmp;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return catalog;
        }
    }
}
