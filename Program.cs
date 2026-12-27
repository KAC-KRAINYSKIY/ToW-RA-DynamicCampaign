using System;
using System.IO;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string appRoot = AppDomain.CurrentDomain.BaseDirectory;
            string userDataRoot = AppEnvironment.ResolveUserDataRoot(appRoot);

            string savedLang = Loc.ReadConfig(userDataRoot, "Language");
            if (string.IsNullOrEmpty(savedLang) && !string.Equals(userDataRoot, appRoot, StringComparison.OrdinalIgnoreCase))
                savedLang = Loc.ReadConfig(appRoot, "Language");
            if (string.IsNullOrEmpty(savedLang))
                savedLang = AppEnvironment.DetectDefaultLanguage(appRoot);
            Loc.Load(appRoot, savedLang);

            if (DcProcessGuard.IsLowIntegrity())
            {
                MessageBox.Show(
                    Loc.T("msg.low_integrity"),
                    Loc.T("msg.permission_denied"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            string gameRoot = AppEnvironment.FindGameRoot(appRoot, userDataRoot);

            while (string.IsNullOrEmpty(gameRoot) || !Directory.Exists(gameRoot))
            {
                using (FolderBrowserDialog dlg = new FolderBrowserDialog())
                {
                    dlg.Description = Loc.T("msg.pick_game_root");
                    if (dlg.ShowDialog() != DialogResult.OK) return;
                    string picked = dlg.SelectedPath;
                    if (!AppEnvironment.IsValidGameRoot(picked))
                    {
                        DialogResult dr = MessageBox.Show(
                            Loc.T("msg.invalid_game_root"),
                            Loc.T("msg.pick_game_root"),
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Warning);
                        if (dr != DialogResult.Yes) continue;
                    }
                    gameRoot = picked;
                }
            }

            Loc.SaveConfig(userDataRoot, gameRoot, Loc.CurrentLanguage);
            if (args != null && args.Length > 0 && string.Equals(args[0], "--tech-editor", StringComparison.OrdinalIgnoreCase))
            {
                string fac = args.Length > 1 ? args[1] : "RUS";
                Application.Run(new TechTreeEditorForm(gameRoot, appRoot, fac, null));
            }
            else
            {
                Application.Run(new MainForm(gameRoot, appRoot, userDataRoot));
            }
        }
    }
}
