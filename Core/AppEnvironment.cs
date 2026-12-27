using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Cross-machine portability helper:
    ///   - Discovers ToW:RA across any Steam library via Windows Registry + libraryfolders.vdf + appmanifest_2097940.acf
    ///   - Discovers Steam Workshop subscribed mod roots (&lt;steamapps&gt;\workshop\content\&lt;appId&gt;\*)
    ///   - Resolves writable user data root (portable appRoot if writable, otherwise %LocalAppData%\ToW_DynamicCampaign)
    ///   - Detects default UI language from OS UI culture when no config exists
    ///   - Verifies write permissions on &lt;GameRoot&gt;\mods and &lt;GameRoot&gt;\Missions before mission generation
    /// </summary>
    public static class AppEnvironment
    {
        public const string DefaultAppId = "2097940";
        public const string DefaultGameFolderName = "Theatre of War Rearmed";

        public static bool IsValidGameRoot(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            bool hasCore = File.Exists(Path.Combine(dir, "coreJ.bin"));
            bool hasUnits = Directory.Exists(Path.Combine(Path.Combine(dir, "Data"), "Units"));
            bool hasGen = Directory.Exists(Path.Combine(dir, "Generator"));
            return (hasCore && hasUnits) || (hasUnits && hasGen);
        }

        /// <summary>
        /// Uses portable appRoot when writable; transparently falls back to %LocalAppData%\ToW_DynamicCampaign
        /// when installed under a read-only or UAC-protected folder (e.g. C:\Program Files).
        /// </summary>
        public static string ResolveUserDataRoot(string appRoot)
        {
            if (!string.IsNullOrEmpty(appRoot) && IsDirectoryWritable(appRoot))
                return appRoot;

            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string fallback = Path.Combine(localApp, "ToW_DynamicCampaign");
            try { Directory.CreateDirectory(fallback); } catch { }
            return fallback;
        }

        public static bool IsDirectoryWritable(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".dc_write_probe_" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok", Encoding.ASCII);
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool CanWriteToGameRoot(string gameRoot, out string errorDetail)
        {
            errorDetail = string.Empty;
            if (string.IsNullOrEmpty(gameRoot) || !Directory.Exists(gameRoot))
            {
                errorDetail = "Game directory does not exist: " + (gameRoot ?? string.Empty);
                return false;
            }

            string modsDir = Path.Combine(gameRoot, "mods");
            if (!IsDirectoryWritable(modsDir))
            {
                errorDetail = modsDir;
                return false;
            }

            string missionsDir = Path.Combine(gameRoot, "Missions");
            if (!IsDirectoryWritable(missionsDir))
            {
                errorDetail = missionsDir;
                return false;
            }

            return true;
        }

        public static string DetectDefaultLanguage(string appRoot)
        {
            try
            {
                string uiLang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                if (string.Equals(uiLang, "zh", StringComparison.OrdinalIgnoreCase))
                    return "zh";

                string localeDir = Loc.GetLocaleDir(appRoot);
                if (!string.IsNullOrEmpty(uiLang) && File.Exists(Path.Combine(localeDir, uiLang + ".json")))
                    return uiLang.ToLowerInvariant();
                if (File.Exists(Path.Combine(localeDir, "en.json")))
                    return "en";
            }
            catch
            {
            }
            return "zh";
        }

        public static string FindGameRoot(string appRoot, string userDataRoot)
        {
            // 1. Saved config in userDataRoot, then appRoot
            string p = Loc.ReadConfig(userDataRoot, "GamePath");
            if (IsValidGameRoot(p)) return p;

            if (!string.Equals(userDataRoot, appRoot, StringComparison.OrdinalIgnoreCase))
            {
                p = Loc.ReadConfig(appRoot, "GamePath");
                if (IsValidGameRoot(p)) return p;
            }

            // 2. Check if the tool is placed directly inside or under the game directory
            string walk = appRoot;
            for (int i = 0; i < 4 && !string.IsNullOrEmpty(walk); i++)
            {
                if (IsValidGameRoot(walk)) return walk;
                DirectoryInfo parent = Directory.GetParent(walk.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                walk = parent != null ? parent.FullName : string.Empty;
            }

            // 3. Sibling ToW_Rearmed_Editor config (dev workspace convenience)
            if (!string.IsNullOrEmpty(appRoot))
            {
                try
                {
                    string siblingDir = Path.GetFullPath(Path.Combine(appRoot, @"..\ToW_Rearmed_Editor"));
                    string siblingIni = Path.Combine(siblingDir, "ToW_Rearmed_Editor.ini");
                    p = ReadIniValue(siblingIni, "GamePath");
                    if (IsValidGameRoot(p)) return p;
                }
                catch
                {
                }
            }

            // 4. Steam Registry + libraryfolders.vdf + appmanifest_2097940.acf
            List<string> steamLibs = DiscoverSteamLibraries();
            foreach (string libRoot in steamLibs)
            {
                string found = ResolveGameInSteamLibrary(libRoot, DefaultAppId);
                if (IsValidGameRoot(found)) return found;
            }

            // 5. Fallback scan across all fixed drives' common Steam library paths
            try
            {
                foreach (DriveInfo drive in DriveInfo.GetDrives())
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                    string root = drive.RootDirectory.FullName;
                    string[] candidates = new[]
                    {
                        Path.Combine(root, @"Steam\steamapps\common\" + DefaultGameFolderName),
                        Path.Combine(root, @"SteamLibrary\steamapps\common\" + DefaultGameFolderName),
                        Path.Combine(root, @"Program Files (x86)\Steam\steamapps\common\" + DefaultGameFolderName),
                        Path.Combine(root, @"Program Files\Steam\steamapps\common\" + DefaultGameFolderName),
                        Path.Combine(root, @"Games\Steam\steamapps\common\" + DefaultGameFolderName)
                    };
                    foreach (string c in candidates)
                    {
                        if (IsValidGameRoot(c)) return c;
                    }
                }
            }
            catch
            {
            }

            return string.Empty;
        }

        public static List<string> DiscoverSteamLibraries()
        {
            List<string> libs = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Action<string> addLib = delegate(string path)
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                string norm = path.Replace('/', Path.DirectorySeparatorChar).Trim().TrimEnd(Path.DirectorySeparatorChar);
                if (norm.Length == 0 || !Directory.Exists(norm)) return;
                if (seen.Add(norm)) libs.Add(norm);
            };

            string steamPath = ReadSteamInstallPathFromRegistry();
            if (!string.IsNullOrEmpty(steamPath))
            {
                addLib(steamPath);
                string vdf = Path.Combine(Path.Combine(steamPath, "steamapps"), "libraryfolders.vdf");
                if (File.Exists(vdf))
                {
                    foreach (string lib in ParseLibraryFoldersVdf(File.ReadAllText(vdf, Encoding.UTF8)))
                        addLib(lib);
                }
            }

            return libs;
        }

        /// <summary>
        /// Parses both modern Steam libraryfolders.vdf ("path" "D:\\SteamLibrary") and legacy
        /// numeric entries ("1" "D:\\SteamLibrary").
        /// </summary>
        public static List<string> ParseLibraryFoldersVdf(string vdfContent)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(vdfContent)) return result;

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Modern format: "path"    "D:\\SteamLibrary"
            foreach (Match m in Regex.Matches(vdfContent, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase))
            {
                string raw = m.Groups[1].Value.Replace("\\\\", "\\").Trim();
                if (raw.Length > 0 && seen.Add(raw)) result.Add(raw);
            }

            // Legacy format: "1"    "D:\\SteamLibrary" (value looks like a drive path X:\...)
            foreach (Match m in Regex.Matches(vdfContent, "\"\\d+\"\\s+\"([A-Za-z]:[^\"]+)\""))
            {
                string raw = m.Groups[1].Value.Replace("\\\\", "\\").Trim();
                if (raw.Length > 0 && seen.Add(raw)) result.Add(raw);
            }

            return result;
        }

        /// <summary>
        /// Discovers installed Steam Workshop mod folders (&lt;steamapps&gt;\workshop\content\&lt;appId&gt;\&lt;itemId&gt;)
        /// matching the ToW:RA Steam library and any other Steam libraries on the machine.
        /// </summary>
        public static List<string> DiscoverWorkshopModRoots(string gameRoot)
        {
            List<string> roots = new List<string>();
            if (string.IsNullOrEmpty(gameRoot)) return roots;

            string appId = MissionLauncher.ResolveSteamAppId(gameRoot);
            if (string.IsNullOrEmpty(appId)) appId = DefaultAppId;

            HashSet<string> seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> steamAppsDirs = new List<string>();

            try
            {
                string trimmed = gameRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                DirectoryInfo commonDir = Directory.GetParent(trimmed);
                DirectoryInfo parentSteamApps = commonDir != null ? commonDir.Parent : null;
                if (parentSteamApps != null && parentSteamApps.Exists &&
                    string.Equals(parentSteamApps.Name, "steamapps", StringComparison.OrdinalIgnoreCase))
                {
                    steamAppsDirs.Add(parentSteamApps.FullName);
                }
            }
            catch
            {
            }

            foreach (string lib in DiscoverSteamLibraries())
            {
                string sa = Path.Combine(lib, "steamapps");
                if (Directory.Exists(sa)) steamAppsDirs.Add(sa);
            }

            foreach (string sa in steamAppsDirs)
            {
                string contentDir = Path.Combine(Path.Combine(Path.Combine(sa, "workshop"), "content"), appId);
                if (!Directory.Exists(contentDir)) continue;
                try
                {
                    string[] itemDirs = Directory.GetDirectories(contentDir);
                    Array.Sort(itemDirs, StringComparer.OrdinalIgnoreCase);
                    foreach (string item in itemDirs)
                    {
                        if (seenDirs.Add(item)) roots.Add(item);
                    }
                }
                catch
                {
                }
            }

            return roots;
        }

        private static string ResolveGameInSteamLibrary(string libraryRoot, string appId)
        {
            string steamApps = Path.Combine(libraryRoot, "steamapps");
            string acf = Path.Combine(steamApps, "appmanifest_" + appId + ".acf");
            if (File.Exists(acf))
            {
                try
                {
                    string content = File.ReadAllText(acf, Encoding.UTF8);
                    Match m = Regex.Match(content, "\"installdir\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        string installDir = m.Groups[1].Value.Trim();
                        string candidate = Path.Combine(Path.Combine(steamApps, "common"), installDir);
                        if (Directory.Exists(candidate)) return candidate;
                    }
                }
                catch
                {
                }
            }

            string direct = Path.Combine(Path.Combine(steamApps, "common"), DefaultGameFolderName);
            return Directory.Exists(direct) ? direct : string.Empty;
        }

        private static string ReadSteamInstallPathFromRegistry()
        {
            string[][] keys = new[]
            {
                new[] { "HKCU", @"Software\Valve\Steam", "SteamPath" },
                new[] { "HKCU", @"Software\Valve\Steam", "SteamExe" },
                new[] { "HKLM", @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath" },
                new[] { "HKLM", @"SOFTWARE\Valve\Steam", "InstallPath" }
            };

            foreach (string[] spec in keys)
            {
                try
                {
                    RegistryKey root = spec[0] == "HKCU" ? Registry.CurrentUser : Registry.LocalMachine;
                    using (RegistryKey sub = root.OpenSubKey(spec[1]))
                    {
                        if (sub == null) continue;
                        string val = sub.GetValue(spec[2]) as string;
                        if (string.IsNullOrWhiteSpace(val)) continue;
                        if (spec[2].Equals("SteamExe", StringComparison.OrdinalIgnoreCase))
                            val = Path.GetDirectoryName(val);
                        if (!string.IsNullOrEmpty(val) && Directory.Exists(val))
                            return val;
                    }
                }
                catch
                {
                }
            }
            return string.Empty;
        }

        private static string ReadIniValue(string path, string key)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return string.Empty;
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
    }
}
