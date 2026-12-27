using System;
using System.IO;

namespace ToWRearmedEditor
{
    /// <summary>
    /// Before a game file is changed, a copy is placed under backups\yyyyMMdd_HHmmss_fff\.
    /// </summary>
    public sealed class BackupManager
    {
        public readonly string Root;

        public BackupManager(string root)
        {
            Root = root;
        }

        public string NewSession()
        {
            Directory.CreateDirectory(Root);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
            string dir = Path.Combine(Root, stamp);
            int suffix = 1;
            while (Directory.Exists(dir))
            {
                dir = Path.Combine(Root, stamp + "_" + suffix);
                suffix++;
            }
            Directory.CreateDirectory(dir);
            return dir;
        }

        public string BackupFile(string sessionDir, string gameRoot, string filePath)
        {
            string full = Path.GetFullPath(filePath);
            string rootFull = Path.GetFullPath(gameRoot);
            if (!rootFull.EndsWith("\\") && !rootFull.EndsWith("/")) rootFull += Path.DirectorySeparatorChar;

            string relative;
            if (full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            {
                relative = full.Substring(rootFull.Length);
            }
            else
            {
                relative = Path.GetFileName(full);
            }

            string destination = Path.Combine(sessionDir, relative);
            string destinationDir = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(destinationDir)) Directory.CreateDirectory(destinationDir);
            File.Copy(full, destination, true);
            return destination;
        }
    }
}
