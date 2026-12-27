using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Handles ToW:RA process detection, direct JVM mission launch (+campaign / +mission),
    /// and Steam AppID resolution for playtime tracking &amp; overlay integration.
    /// </summary>
    public static class MissionLauncher
    {
        public static bool IsGameRunning()
        {
            return IsGameRunning(string.Empty);
        }

        public static bool IsGameRunning(string gameRoot)
        {
            string normRoot = string.Empty;
            if (!string.IsNullOrWhiteSpace(gameRoot))
            {
                try
                {
                    normRoot = Path.GetFullPath(gameRoot.Trim())
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        + Path.DirectorySeparatorChar;
                }
                catch
                {
                    normRoot = string.Empty;
                }
            }

            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    string n = p.ProcessName;
                    if (n.IndexOf("Launch", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("tow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        string.Equals(n, "java", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "javaw", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            string path = p.MainModule != null ? p.MainModule.FileName : string.Empty;
                            if (!string.IsNullOrEmpty(normRoot) &&
                                path.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
                                return true;
                            if (path.IndexOf("Theatre of War", StringComparison.OrdinalIgnoreCase) >= 0)
                                return true;
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        /// <summary>
        /// Launches ToW:RA directly into the generated dynamic mission using the exact Launch.bat JVM args
        /// and GameWin3D +campaign / +mission command-line options.
        /// Deletes stale log.lst first (matching Launch.bat) so [DC_REPORT] belongs strictly to this run.
        /// </summary>
        public static Process LaunchMissionDirect(string gameRoot, string dayFolder)
        {
            if (string.IsNullOrEmpty(gameRoot)) throw new ArgumentNullException("gameRoot");
            if (string.IsNullOrEmpty(dayFolder)) throw new ArgumentNullException("dayFolder");

            string javaExe = Path.Combine(Path.Combine(Path.Combine(gameRoot, "jdk"), "bin"), "java.exe");
            if (!File.Exists(javaExe))
                throw new FileNotFoundException(Loc.F("msg.java_not_found", javaExe));

            string logPath = Path.Combine(gameRoot, "log.lst");
            if (File.Exists(logPath))
            {
                try { File.Delete(logPath); } catch { }
            }

            string args = string.Format(
                "--finalization=disabled --enable-native-access=ALL-UNNAMED " +
                "-Djava.net.preferIPv4Stack=true -Djava.util.Arrays.useLegacyMergeSort=true " +
                "-XX:MaxRAMPercentage=50 -Xss64m -cp coreJ.bin;*;jars\\*;lib\\* " +
                "com.ic.ww.game.GameWin3D +campaign {0} +mission {1}",
                MissionAssembler.CampaignSid, dayFolder);

            ProcessStartInfo psi = new ProcessStartInfo(javaExe, args);
            psi.WorkingDirectory = gameRoot;
            psi.UseShellExecute = false;

            // Connect directly-launched java.exe to the running Steam client (for playtime tracking,
            // Steam Cloud, Workshop & Overlay) without modifying any game files on disk.
            string appId = ResolveSteamAppId(gameRoot);
            if (!string.IsNullOrEmpty(appId))
            {
                psi.EnvironmentVariables["SteamAppId"] = appId;
                psi.EnvironmentVariables["SteamGameId"] = appId;
                psi.EnvironmentVariables["SteamOverlayGameId"] = appId;
            }
            return Process.Start(psi);
        }

        /// <summary>
        /// Resolves the Steam AppID for Theatre of War: Rearmed:
        ///   1) &lt;GameRoot&gt;\steam_appid.txt if present
        ///   2) Matching &lt;steamapps&gt;\appmanifest_*.acf where installdir matches GameRoot folder name
        ///   3) Known Steam AppID fallback ("2097940")
        /// </summary>
        public static string ResolveSteamAppId(string gameRoot)
        {
            if (!string.IsNullOrEmpty(gameRoot))
            {
                try
                {
                    string appIdTxt = Path.Combine(gameRoot, "steam_appid.txt");
                    if (File.Exists(appIdTxt))
                    {
                        string t = File.ReadAllText(appIdTxt, Encoding.UTF8).Trim();
                        if (t.Length > 0)
                        {
                            long n;
                            if (long.TryParse(t, out n) && n > 0) return t;
                        }
                    }

                    string trimmed = gameRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string installFolder = Path.GetFileName(trimmed);
                    DirectoryInfo commonDir = Directory.GetParent(trimmed);
                    DirectoryInfo steamAppsDir = commonDir != null ? commonDir.Parent : null;
                    if (steamAppsDir != null && steamAppsDir.Exists && !string.IsNullOrEmpty(installFolder))
                    {
                        foreach (string acf in Directory.GetFiles(steamAppsDir.FullName, "appmanifest_*.acf"))
                        {
                            string content = File.ReadAllText(acf, Encoding.UTF8);
                            if (content.IndexOf("\"" + installFolder + "\"", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                string baseName = Path.GetFileNameWithoutExtension(acf);
                                if (baseName.StartsWith("appmanifest_", StringComparison.OrdinalIgnoreCase))
                                {
                                    string id = baseName.Substring("appmanifest_".Length).Trim();
                                    long n;
                                    if (long.TryParse(id, out n) && n > 0) return id;
                                }
                            }
                        }
                    }
                }
                catch
                {
                }
            }
            return "2097940";
        }
    }
}
