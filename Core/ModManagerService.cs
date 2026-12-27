using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ToWRearmedEditor;

namespace ToWDynamicCampaign
{
    public sealed class ModEntry
    {
        public string Name { get; set; }
        public bool Enabled { get; set; }
        public bool WasEnabled { get; set; }
    }

    /// <summary>
    /// Minimal local mod manager service: strictly supports enabling/disabling mods
    /// (moving folders between mods\ and mods_disabled\) and sorting loadorder.txt priority.
    /// </summary>
    public static class ModManagerService
    {
        public static List<ModEntry> ListMods(string gameRoot)
        {
            List<ModEntry> result = new List<ModEntry>();
            if (string.IsNullOrEmpty(gameRoot)) return result;

            string modsDir = Path.Combine(gameRoot, "mods");
            string disabledDir = Path.Combine(gameRoot, "mods_disabled");
            string loadOrderPath = Path.Combine(modsDir, "loadorder.txt");

            HashSet<string> enabledSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> enabledNames = new List<string>();
            if (Directory.Exists(modsDir))
            {
                string[] dirs = Directory.GetDirectories(modsDir);
                for (int i = 0; i < dirs.Length; i++)
                {
                    string name = Path.GetFileName(dirs[i]);
                    if (!string.IsNullOrEmpty(name) && enabledSet.Add(name))
                        enabledNames.Add(name);
                }
            }

            List<string> orderFromFile = ReadLoadOrderEntries(loadOrderPath);
            HashSet<string> added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Enabled mods present in loadorder.txt, in exact top-to-bottom priority order.
            for (int i = 0; i < orderFromFile.Count; i++)
            {
                string name = orderFromFile[i];
                if (enabledSet.Contains(name) && added.Add(name))
                    result.Add(new ModEntry { Name = FindCanonicalName(enabledNames, name), Enabled = true, WasEnabled = true });
            }

            // 2. Remaining enabled mods not listed in loadorder.txt (engine still loads every dir in mods\).
            enabledNames.Sort(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < enabledNames.Count; i++)
            {
                string name = enabledNames[i];
                if (added.Add(name))
                    result.Add(new ModEntry { Name = name, Enabled = true, WasEnabled = true });
            }

            // 3. Disabled mods under mods_disabled\ (skip duplicates already active in mods\).
            if (Directory.Exists(disabledDir))
            {
                List<string> disabledNames = new List<string>();
                string[] dirs = Directory.GetDirectories(disabledDir);
                for (int i = 0; i < dirs.Length; i++)
                {
                    string name = Path.GetFileName(dirs[i]);
                    if (!string.IsNullOrEmpty(name) && !added.Contains(name))
                        disabledNames.Add(name);
                }
                disabledNames.Sort(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < disabledNames.Count; i++)
                {
                    string name = disabledNames[i];
                    if (added.Add(name))
                        result.Add(new ModEntry { Name = name, Enabled = false, WasEnabled = false });
                }
            }

            return result;
        }

        public static bool ApplyModChanges(
            string gameRoot,
            string backupRoot,
            IList<ModEntry> orderedMods,
            out string message)
        {
            if (MissionAssembler.IsGameRunning(gameRoot))
            {
                message = Loc.T("ui.mod_mgr.game_running");
                return false;
            }
            if (string.IsNullOrEmpty(gameRoot))
            {
                message = Loc.T("ui.mod_mgr.empty");
                return false;
            }

            string modsDir = Path.Combine(gameRoot, "mods");
            string disabledDir = Path.Combine(gameRoot, "mods_disabled");
            string loadOrderPath = Path.Combine(modsDir, "loadorder.txt");
            string anchorDir = Path.Combine(Path.Combine(gameRoot, "Missions"), MissionAssembler.CampaignSid);

            List<ModEntry> entries = orderedMods != null ? new List<ModEntry>(orderedMods) : new List<ModEntry>();
            List<string> desiredOrder = new List<string>();
            int enabledCount = 0;
            int disabledCount = 0;

            for (int i = 0; i < entries.Count; i++)
            {
                ModEntry e = entries[i];
                if (e == null) continue;
                string err;
                if (!ModWorkspace.IsValidModName(e.Name, out err))
                {
                    message = Loc.F("ui.mod_mgr.invalid_name", e.Name ?? string.Empty);
                    return false;
                }
                if (e.Enabled)
                {
                    enabledCount++;
                    desiredOrder.Add(e.Name);
                }
                else
                {
                    disabledCount++;
                }
            }

            // Pre-flight check for move collisions before touching disk.
            for (int i = 0; i < entries.Count; i++)
            {
                ModEntry e = entries[i];
                if (e == null) continue;
                string activePath = Path.Combine(modsDir, e.Name);
                string disabledPath = Path.Combine(disabledDir, e.Name);
                bool isDynamic = string.Equals(e.Name, MissionAssembler.ModName, StringComparison.OrdinalIgnoreCase);

                if (e.Enabled && !Directory.Exists(activePath) && Directory.Exists(disabledPath))
                {
                    // Moving disabled -> active is clear since activePath does not exist.
                }
                else if (!e.Enabled && Directory.Exists(activePath) && Directory.Exists(disabledPath) && !isDynamic)
                {
                    message = Loc.F("ui.mod_mgr.conflict_move", e.Name, disabledPath);
                    return false;
                }
            }

            BackupManager backups = string.IsNullOrEmpty(backupRoot) ? null : new BackupManager(backupRoot);
            string sessionDir = null;
            int movedCount = 0;

            // 1. Move newly-disabled mods from mods\ -> mods_disabled\
            for (int i = 0; i < entries.Count; i++)
            {
                ModEntry e = entries[i];
                if (e == null || e.Enabled) continue;

                string activePath = Path.Combine(modsDir, e.Name);
                string disabledPath = Path.Combine(disabledDir, e.Name);
                bool isDynamic = string.Equals(e.Name, MissionAssembler.ModName, StringComparison.OrdinalIgnoreCase);

                if (Directory.Exists(activePath))
                {
                    Directory.CreateDirectory(disabledDir);
                    if (isDynamic && Directory.Exists(disabledPath))
                        Directory.Delete(disabledPath, true);
                    Directory.Move(activePath, disabledPath);
                    movedCount++;
                }

                if (isDynamic && Directory.Exists(anchorDir))
                {
                    string anchorCampaignXml = Path.Combine(anchorDir, "campaign.xml");
                    if (File.Exists(anchorCampaignXml) && backups != null)
                    {
                        if (sessionDir == null) sessionDir = backups.NewSession();
                        backups.BackupFile(sessionDir, gameRoot, anchorCampaignXml);
                    }
                    Directory.Delete(anchorDir, true);
                }

                e.WasEnabled = false;
            }

            // 2. Move newly-enabled mods from mods_disabled\ -> mods\
            for (int i = 0; i < entries.Count; i++)
            {
                ModEntry e = entries[i];
                if (e == null || !e.Enabled) continue;

                string activePath = Path.Combine(modsDir, e.Name);
                string disabledPath = Path.Combine(disabledDir, e.Name);
                bool isDynamic = string.Equals(e.Name, MissionAssembler.ModName, StringComparison.OrdinalIgnoreCase);

                if (!Directory.Exists(activePath) && Directory.Exists(disabledPath))
                {
                    Directory.CreateDirectory(modsDir);
                    Directory.Move(disabledPath, activePath);
                    movedCount++;
                }

                if (isDynamic)
                {
                    string modCampaignXml = Path.Combine(Path.Combine(Path.Combine(activePath, "Missions"), MissionAssembler.CampaignSid), "campaign.xml");
                    string anchorCampaignXml = Path.Combine(anchorDir, "campaign.xml");
                    if (File.Exists(modCampaignXml) && !File.Exists(anchorCampaignXml))
                    {
                        Directory.CreateDirectory(anchorDir);
                        TextFile.WriteBytesAtomic(anchorCampaignXml, File.ReadAllBytes(modCampaignXml));
                    }
                }

                e.WasEnabled = true;
            }

            // 3. Rewrite mods\loadorder.txt only when normalized content changed.
            List<string> currentOrder = ReadLoadOrderEntries(loadOrderPath);
            bool orderChanged = !ListsEqualOrdinalIgnoreCase(currentOrder, desiredOrder);
            if (orderChanged || (desiredOrder.Count > 0 && !File.Exists(loadOrderPath)))
            {
                Directory.CreateDirectory(modsDir);
                if (File.Exists(loadOrderPath) && backups != null)
                {
                    if (sessionDir == null) sessionDir = backups.NewSession();
                    backups.BackupFile(sessionDir, gameRoot, loadOrderPath);
                }
                string content = desiredOrder.Count > 0
                    ? string.Join("\r\n", desiredOrder.ToArray()) + "\r\n"
                    : string.Empty;
                TextFile.WriteBytesAtomic(loadOrderPath, new UTF8Encoding(false).GetBytes(content));
            }

            if (movedCount == 0 && !orderChanged)
                message = Loc.T("ui.mod_mgr.applied_noop");
            else
                message = Loc.F("ui.mod_mgr.applied_msg", enabledCount, disabledCount, movedCount);

            return true;
        }

        public static List<string> ReadLoadOrderEntries(string loadOrderPath)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrEmpty(loadOrderPath) || !File.Exists(loadOrderPath))
                return list;

            string[] lines = File.ReadAllLines(loadOrderPath, Encoding.UTF8);
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = (lines[i] ?? string.Empty).Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("#")) continue;
                if (seen.Add(trimmed))
                    list.Add(trimmed);
            }
            return list;
        }

        private static string FindCanonicalName(List<string> names, string target)
        {
            for (int i = 0; i < names.Count; i++)
            {
                if (string.Equals(names[i], target, StringComparison.OrdinalIgnoreCase))
                    return names[i];
            }
            return target;
        }

        private static bool ListsEqualOrdinalIgnoreCase(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }
    }
}
