using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ToWRearmedEditor
{
    /// <summary>
    /// Represents the active editing target: either direct game root editing (ModName empty)
    /// or non-destructive Copy-on-Write Mod project mode under &lt;GameRoot&gt;\mods\&lt;ModName&gt;.
    /// </summary>
    public sealed class ModWorkspace
    {
        private static readonly HashSet<string> ForbiddenWorkshopExtensions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".exe", ".dll", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".msi", ".com", ".scr", ".jar"
            };

        private static readonly HashSet<string> AllowedPreviewExtensions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".jpg", ".jpeg", ".png", ".gif"
            };

        public readonly string GameRoot;
        public readonly string ModName;
        public readonly string ModRoot;

        public ModWorkspace(string gameRoot, string modName)
        {
            GameRoot = string.IsNullOrEmpty(gameRoot)
                ? string.Empty
                : Path.GetFullPath(gameRoot).TrimEnd('\\', '/');
            string clean = (modName ?? string.Empty).Trim();
            if (clean.Length > 0 && !string.IsNullOrEmpty(GameRoot))
            {
                ModName = clean;
                ModRoot = Path.GetFullPath(Path.Combine(Path.Combine(GameRoot, "mods"), clean)).TrimEnd('\\', '/');
            }
            else
            {
                ModName = string.Empty;
                ModRoot = string.Empty;
            }
        }

        public bool IsModMode
        {
            get { return ModRoot.Length > 0; }
        }

        public string ModsDirectory
        {
            get { return string.IsNullOrEmpty(GameRoot) ? string.Empty : Path.Combine(GameRoot, "mods"); }
        }

        public string GetRelativePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            string full = Path.GetFullPath(path);
            if (IsModMode && IsUnderRoot(full, ModRoot))
                return full.Substring(ModRoot.Length).TrimStart('\\', '/');
            if (!string.IsNullOrEmpty(GameRoot) && IsUnderRoot(full, GameRoot))
                return full.Substring(GameRoot.Length).TrimStart('\\', '/');
            return string.Empty;
        }

        public string ResolveReadPath(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath)) return string.Empty;
            string cleanRel = relativePath.Replace('/', Path.DirectorySeparatorChar).TrimStart('\\', '/');
            if (IsModMode)
            {
                string modCandidate = Path.Combine(ModRoot, cleanRel);
                if (File.Exists(modCandidate)) return modCandidate;
            }
            return string.IsNullOrEmpty(GameRoot) ? cleanRel : Path.Combine(GameRoot, cleanRel);
        }

        public string ResolveWritePath(string currentFilePath)
        {
            if (!IsModMode) return currentFilePath;
            string rel = GetRelativePath(currentFilePath);
            if (string.IsNullOrEmpty(rel)) return currentFilePath;
            return Path.Combine(ModRoot, rel);
        }

        public bool IsOverriddenPath(string filePath)
        {
            if (!IsModMode || string.IsNullOrEmpty(filePath)) return false;
            string rel = GetRelativePath(filePath);
            if (string.IsNullOrEmpty(rel)) return false;
            return File.Exists(Path.Combine(ModRoot, rel));
        }

        public bool IsOverriddenRelative(string relativePath)
        {
            if (!IsModMode || string.IsNullOrEmpty(relativePath)) return false;
            string cleanRel = relativePath.Replace('/', Path.DirectorySeparatorChar).TrimStart('\\', '/');
            return File.Exists(Path.Combine(ModRoot, cleanRel));
        }

        public bool RemoveOverride(string filePath, BackupManager backups, string sessionDir)
        {
            if (!IsModMode || string.IsNullOrEmpty(filePath)) return false;
            string rel = GetRelativePath(filePath);
            if (string.IsNullOrEmpty(rel)) return false;
            string modFile = Path.Combine(ModRoot, rel);
            if (!File.Exists(modFile)) return false;

            if (backups != null && !string.IsNullOrEmpty(sessionDir))
                backups.BackupFile(sessionDir, ModRoot, modFile);

            File.Delete(modFile);
            CleanupEmptyParents(Path.GetDirectoryName(modFile), ModRoot);
            return true;
        }

        public List<string> ListModFiles()
        {
            List<string> list = new List<string>();
            if (!IsModMode || !Directory.Exists(ModRoot)) return list;
            string[] files = Directory.GetFiles(ModRoot, "*", SearchOption.AllDirectories);
            for (int i = 0; i < files.Length; i++)
            {
                string rel = GetRelativePath(files[i]).Replace('\\', '/');
                if (rel.Length > 0) list.Add(rel);
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        public static List<string> ListLocalMods(string gameRoot)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrEmpty(gameRoot)) return list;
            string modsDir = Path.Combine(gameRoot, "mods");
            if (!Directory.Exists(modsDir)) return list;
            string[] dirs = Directory.GetDirectories(modsDir);
            for (int i = 0; i < dirs.Length; i++)
            {
                string name = Path.GetFileName(dirs[i]);
                if (!string.IsNullOrEmpty(name)) list.Add(name);
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        public static bool IsValidModName(string name, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(name) || name.Trim().Length == 0)
            {
                error = "Mod 名称不能为空。";
                return false;
            }
            string clean = name.Trim();
            if (clean == "." || clean == ".." || clean.EndsWith("."))
            {
                error = "Mod 名称不能为 . / .. 或以小数点结尾。";
                return false;
            }
            if (string.Equals(clean, "loadorder.txt", StringComparison.OrdinalIgnoreCase))
            {
                error = "Mod 名称不能与 loadorder.txt 同名。";
                return false;
            }
            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < clean.Length; i++)
            {
                char c = clean[i];
                if (c == '\\' || c == '/' || Array.IndexOf(invalid, c) >= 0)
                {
                    error = "Mod 名称包含非法路径字符。";
                    return false;
                }
            }
            return true;
        }

        public static void EnsureTopInLoadOrder(string gameRoot, string modName)
        {
            if (string.IsNullOrEmpty(gameRoot) || string.IsNullOrEmpty(modName)) return;
            string modsDir = Path.Combine(gameRoot, "mods");
            Directory.CreateDirectory(modsDir);
            string loadOrderPath = Path.Combine(modsDir, "loadorder.txt");

            List<string> lines = new List<string>();
            lines.Add(modName);
            if (File.Exists(loadOrderPath))
            {
                string[] existing = File.ReadAllLines(loadOrderPath, Encoding.UTF8);
                for (int i = 0; i < existing.Length; i++)
                {
                    string trimmed = existing[i].Trim();
                    if (trimmed.Length > 0 && !trimmed.StartsWith("#") &&
                        string.Equals(trimmed, modName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    lines.Add(existing[i]);
                }
            }
            byte[] data = new UTF8Encoding(false).GetBytes(string.Join("\r\n", lines.ToArray()) + "\r\n");
            TextFile.WriteBytesAtomic(loadOrderPath, data);
        }

        public static bool IsTopInLoadOrder(string gameRoot, string modName)
        {
            if (string.IsNullOrEmpty(gameRoot) || string.IsNullOrEmpty(modName)) return false;
            string loadOrderPath = Path.Combine(Path.Combine(gameRoot, "mods"), "loadorder.txt");
            if (!File.Exists(loadOrderPath)) return false;
            string[] lines = File.ReadAllLines(loadOrderPath, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("#")) continue;
                return string.Equals(trimmed, modName, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        public static List<string> ValidateForWorkshop(string modRoot, string previewImagePath, out List<string> warnings)
        {
            List<string> errors = new List<string>();
            warnings = new List<string>();

            if (string.IsNullOrEmpty(modRoot) || !Directory.Exists(modRoot))
            {
                errors.Add("Mod 目录不存在。");
                return errors;
            }

            string[] files = Directory.GetFiles(modRoot, "*", SearchOption.AllDirectories);
            if (files.Length == 0)
            {
                errors.Add("Mod 目录为空，还没有任何覆盖或新增文件。");
                return errors;
            }

            bool hasRecognizedRoot = false;
            for (int i = 0; i < files.Length; i++)
            {
                string ext = Path.GetExtension(files[i]);
                if (ForbiddenWorkshopExtensions.Contains(ext))
                    errors.Add("创意工坊禁止包含可执行或脚本文件: " + Path.GetFileName(files[i]));

                string rel = files[i].Substring(modRoot.Length).TrimStart('\\', '/');
                if (rel.StartsWith("Data\\", StringComparison.OrdinalIgnoreCase) ||
                    rel.StartsWith("Missions\\", StringComparison.OrdinalIgnoreCase) ||
                    rel.StartsWith("Maps\\", StringComparison.OrdinalIgnoreCase) ||
                    rel.StartsWith("Local\\", StringComparison.OrdinalIgnoreCase) ||
                    rel.StartsWith("Sounds\\", StringComparison.OrdinalIgnoreCase) ||
                    rel.StartsWith("Music\\", StringComparison.OrdinalIgnoreCase))
                {
                    hasRecognizedRoot = true;
                }
            }
            if (!hasRecognizedRoot)
                warnings.Add("未检测到常见的 Data\\ 或 Missions\\ 目录，请确认目录结构与游戏根目录一致。");

            if (!string.IsNullOrEmpty(previewImagePath))
            {
                if (!File.Exists(previewImagePath))
                {
                    errors.Add("预览图文件不存在: " + previewImagePath);
                }
                else
                {
                    string ext = Path.GetExtension(previewImagePath);
                    if (!AllowedPreviewExtensions.Contains(ext))
                        errors.Add("预览图格式必须是 JPG、PNG 或 GIF。");
                    FileInfo info = new FileInfo(previewImagePath);
                    if (info.Length > 1024 * 1024)
                        errors.Add("预览图大小超过 1 MB 上限。");
                }
            }
            return errors;
        }

        public static void ExportZip(string modRoot, string zipPath, bool includeChangelog, string modName)
        {
            if (string.IsNullOrEmpty(modRoot) || !Directory.Exists(modRoot))
                throw new DirectoryNotFoundException("Mod 目录不存在: " + modRoot);

            string tempZip = zipPath + ".towtmp." + Guid.NewGuid().ToString("N");
            try
            {
                using (ZipArchive archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
                {
                    string[] files = Directory.GetFiles(modRoot, "*", SearchOption.AllDirectories);
                    Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                    List<string> relList = new List<string>(files.Length);
                    for (int i = 0; i < files.Length; i++)
                    {
                        string rel = files[i].Substring(modRoot.Length).TrimStart('\\', '/').Replace('\\', '/');
                        relList.Add(rel);
                        archive.CreateEntryFromFile(files[i], rel, CompressionLevel.Optimal);
                    }
                    if (includeChangelog)
                    {
                        ZipArchiveEntry readme = archive.CreateEntry("MOD_INFO.txt", CompressionLevel.Optimal);
                        using (StreamWriter writer = new StreamWriter(readme.Open(), new UTF8Encoding(false)))
                        {
                            writer.WriteLine("Theatre of War: Rearmed Mod Package");
                            writer.WriteLine("Mod Name: " + (modName ?? Path.GetFileName(modRoot)));
                            writer.WriteLine("Generated: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                            writer.WriteLine("Install: Extract into <GameRoot>\\mods\\" + (modName ?? Path.GetFileName(modRoot)) + "\\");
                            writer.WriteLine();
                            writer.WriteLine("Modified / Added Files (" + relList.Count + "):");
                            for (int i = 0; i < relList.Count; i++)
                                writer.WriteLine("  " + relList[i]);
                        }
                    }
                }
                TextFile.ReplaceFile(tempZip, zipPath);
            }
            finally
            {
                try
                {
                    if (File.Exists(tempZip)) File.Delete(tempZip);
                }
                catch
                {
                }
            }
        }

        private static bool IsUnderRoot(string fullPath, string rootPath)
        {
            if (string.IsNullOrEmpty(rootPath)) return false;
            string prefix = rootPath.EndsWith("\\") ? rootPath : rootPath + "\\";
            return fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private static void CleanupEmptyParents(string dir, string stopRoot)
        {
            string fullStop = Path.GetFullPath(stopRoot).TrimEnd('\\', '/');
            while (!string.IsNullOrEmpty(dir))
            {
                string fullDir = Path.GetFullPath(dir).TrimEnd('\\', '/');
                if (string.Equals(fullDir, fullStop, StringComparison.OrdinalIgnoreCase)) break;
                if (!Directory.Exists(fullDir)) break;
                if (Directory.GetFileSystemEntries(fullDir).Length > 0) break;
                try { Directory.Delete(fullDir); } catch { break; }
                dir = Path.GetDirectoryName(fullDir);
            }
        }
    }
}
