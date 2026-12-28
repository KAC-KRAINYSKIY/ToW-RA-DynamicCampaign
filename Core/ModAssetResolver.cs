using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Unified read-only asset resolver that mirrors ToW:RA's ModResolver priority order:
    ///   1. Explicit campaign OverlayModName (if set)
    ///   2. Active mods listed in &lt;GameRoot&gt;\mods\loadorder.txt
    ///   3. Any remaining mod subdirectories under &lt;GameRoot&gt;\mods\
    ///   4. Base game &lt;GameRoot&gt;
    /// Always excludes the generated dynamic campaign mod (ToW_DynamicConquest) so content
    /// loaders read clean upstream mod/vanilla assets.
    /// </summary>
    public static class ModAssetResolver
    {
        public static string ResolveBundledAssetsRoot()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDir))
            {
                string c1 = Path.Combine(Path.Combine(baseDir, "Data"), "ModAssets");
                if (Directory.Exists(c1)) return c1;
            }
            string appRoot = Loc.ResolveDefaultAppRoot();
            if (!string.IsNullOrEmpty(appRoot))
            {
                string c2 = Path.Combine(Path.Combine(appRoot, "Data"), "ModAssets");
                if (Directory.Exists(c2)) return c2;
            }
            return string.Empty;
        }

        public static List<string> CollectActiveModRoots(string gameRoot, string overlayModName)
        {
            return CollectActiveModRoots(gameRoot, overlayModName, true);
        }

        public static List<string> CollectActiveModRoots(string gameRoot, string overlayModName, bool includeBundledAssets)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(gameRoot)) return result;

            HashSet<string> added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string modsDir = Path.Combine(gameRoot, "mods");
            List<string> workshopRoots = AppEnvironment.DiscoverWorkshopModRoots(gameRoot);

            Action<string> tryAddDir = delegate(string dirPath)
            {
                if (string.IsNullOrWhiteSpace(dirPath)) return;
                string full;
                try { full = Path.GetFullPath(dirPath.Trim()); }
                catch { return; }
                string folderName = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.Equals(folderName, MissionAssembler.ModName, StringComparison.OrdinalIgnoreCase)) return;
                if (!Directory.Exists(full)) return;
                if (added.Add(full)) result.Add(full);
            };

            Action<string> tryAddLocalName = delegate(string modName)
            {
                if (string.IsNullOrWhiteSpace(modName)) return;
                string name = modName.Trim();
                if (name.StartsWith("#")) return;
                if (string.Equals(name, MissionAssembler.ModName, StringComparison.OrdinalIgnoreCase)) return;
                string dir = Path.Combine(modsDir, name);
                tryAddDir(dir);
            };

            // 1. Explicit campaign overlayModName has highest priority
            if (!string.IsNullOrWhiteSpace(overlayModName))
            {
                string ov = overlayModName.Trim();
                if (ov.StartsWith("workshop:", StringComparison.OrdinalIgnoreCase))
                {
                    string wsId = ov.Substring("workshop:".Length).Trim();
                    foreach (string wr in workshopRoots)
                    {
                        string wrName = Path.GetFileName(wr.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                        if (string.Equals(wrName, wsId, StringComparison.OrdinalIgnoreCase))
                        {
                            tryAddDir(wr);
                            break;
                        }
                    }
                }
                else if (Directory.Exists(ov))
                {
                    tryAddDir(ov);
                }
                else
                {
                    tryAddLocalName(ov);
                }
            }

            // 2. Active local mods ordered by mods\loadorder.txt
            if (Directory.Exists(modsDir))
            {
                string loPath = Path.Combine(modsDir, "loadorder.txt");
                if (File.Exists(loPath))
                {
                    try
                    {
                        foreach (string raw in File.ReadAllLines(loPath, Encoding.UTF8))
                            tryAddLocalName(raw);
                    }
                    catch
                    {
                    }
                }

                // 3. Remaining local mod subdirectories under mods\ (ToW:RA auto-loads all of them)
                foreach (string d in Directory.GetDirectories(modsDir))
                    tryAddDir(d);
            }

            // 4. Steam Workshop subscribed mods (engine priority: lower than all local mods\)
            foreach (string wr in workshopRoots)
                tryAddDir(wr);

            // 5. Bundled Dynamic Campaign mod assets (after upstream user mods so user overrides win,
            //    while ensuring all built-in custom squads & localizations are visible even on vanilla installs).
            if (includeBundledAssets)
            {
                string bundled = ResolveBundledAssetsRoot();
                if (!string.IsNullOrEmpty(bundled))
                    tryAddDir(bundled);
            }

            return result;
        }

        public static List<string> GetSearchRoots(string gameRoot, string overlayModName)
        {
            return GetSearchRoots(gameRoot, overlayModName, true);
        }

        public static List<string> GetSearchRoots(string gameRoot, string overlayModName, bool includeBundledAssets)
        {
            List<string> roots = CollectActiveModRoots(gameRoot, overlayModName, includeBundledAssets);
            if (!string.IsNullOrEmpty(gameRoot))
                roots.Add(gameRoot);
            return roots;
        }

        /// <summary>
        /// Resolves a game-relative asset path (e.g. "Data/Units/tanks/rus/t_34/parts.ini" or
        /// "3dobj/Technic/Tanks/pz_iiij/skins.ini") across active overlay mods and base game root.
        /// Supports case-insensitive directory walk fallback. Returns empty string if not found.
        /// </summary>
        public static string ResolveReadPath(string gameRoot, string overlayModName, string relativePath)
        {
            return ResolveReadPath(gameRoot, overlayModName, relativePath, true);
        }

        public static string ResolveReadPath(string gameRoot, string overlayModName, string relativePath, bool includeBundledAssets)
        {
            if (string.IsNullOrEmpty(gameRoot) || string.IsNullOrEmpty(relativePath))
                return string.Empty;

            string norm = relativePath.Replace('\\', '/').Trim().TrimStart('/');
            if (norm.Length == 0) return string.Empty;
            string osRel = norm.Replace('/', Path.DirectorySeparatorChar);

            List<string> roots = GetSearchRoots(gameRoot, overlayModName, includeBundledAssets);
            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;

                string direct = Path.Combine(root, osRel);
                if (File.Exists(direct)) return direct;

                string walked = FindCaseInsensitiveFile(root, norm);
                if (!string.IsNullOrEmpty(walked)) return walked;
            }
            return string.Empty;
        }

        private static string FindCaseInsensitiveFile(string rootDir, string slashRelPath)
        {
            string[] segs = slashRelPath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (segs.Length == 0) return string.Empty;

            string cur = rootDir;
            for (int i = 0; i < segs.Length - 1; i++)
            {
                if (!Directory.Exists(cur)) return string.Empty;
                string next = null;
                foreach (string d in Directory.GetDirectories(cur))
                {
                    if (string.Equals(Path.GetFileName(d), segs[i], StringComparison.OrdinalIgnoreCase))
                    {
                        next = d;
                        break;
                    }
                }
                if (next == null) return string.Empty;
                cur = next;
            }

            if (!Directory.Exists(cur)) return string.Empty;
            string fileName = segs[segs.Length - 1];
            string exact = Path.Combine(cur, fileName);
            if (File.Exists(exact)) return exact;

            foreach (string f in Directory.GetFiles(cur))
            {
                if (string.Equals(Path.GetFileName(f), fileName, StringComparison.OrdinalIgnoreCase))
                    return f;
            }
            return string.Empty;
        }
    }
}
