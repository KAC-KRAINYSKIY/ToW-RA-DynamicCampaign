using System;
using System.Drawing;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Shared UI palette, typography, control factories, and lightweight display helpers
    /// used across all Dynamic Campaign forms, tabs, and reusable panels.
    /// </summary>
    public static class UiTheme
    {
        public static readonly Color HeaderDark = Color.FromArgb(30, 36, 44);
        public static readonly Color CardDark = Color.FromArgb(38, 46, 58);
        public static readonly Color SurfaceLight = Color.FromArgb(245, 247, 250);
        public static readonly Color BarLight = Color.FromArgb(242, 245, 250);
        public static readonly Color StatusBarBg = Color.FromArgb(236, 240, 246);

        public static readonly Color AccentGreen = Color.FromArgb(36, 126, 78);
        public static readonly Color AccentBlue = Color.FromArgb(44, 102, 168);
        public static readonly Color AccentAmber = Color.FromArgb(196, 126, 28);
        public static readonly Color AccentRed = Color.FromArgb(148, 66, 60);
        public static readonly Color AccentSlate = Color.FromArgb(72, 86, 106);

        public static readonly Color GoldText = Color.FromArgb(255, 224, 130);
        public static readonly Color MintText = Color.FromArgb(156, 238, 186);
        public static readonly Color SkyText = Color.FromArgb(146, 210, 255);
        public static readonly Color WarnText = Color.FromArgb(255, 115, 115);

        public static readonly Color RowLightBlue = Color.FromArgb(234, 245, 255);
        public static readonly Color RowLightYellow = Color.FromArgb(255, 248, 224);
        public static readonly Color RowLightOlive = Color.FromArgb(248, 250, 232);
        public static readonly Color RowLightRed = Color.FromArgb(252, 238, 238);
        public static readonly Color RowLightOrange = Color.FromArgb(255, 238, 214);
        public static readonly Color RowLightGreen = Color.FromArgb(230, 248, 234);
        public static readonly Color RowAlertRed = Color.FromArgb(255, 224, 224);

        public static bool IsInfantryUnit(RosterUnit unit)
        {
            if (unit == null) return false;
            string cls = unit.Classification ?? string.Empty;
            return string.Equals(cls, "detachment", StringComparison.OrdinalIgnoreCase)
                || string.Equals(cls, "human", StringComparison.OrdinalIgnoreCase);
        }

        public static string CountryFromHumanPath(string path, string fallback)
        {
            if (!string.IsNullOrEmpty(path))
            {
                string[] parts = path.Replace('\\', '/').Trim('/').Split('/');
                if (parts.Length >= 2 && !string.IsNullOrEmpty(parts[1]))
                    return parts[1];
            }
            return fallback;
        }

        private static string _uiFontFamily;

        public static string UiFontFamily
        {
            get
            {
                if (_uiFontFamily != null) return _uiFontFamily;
                try
                {
                    using (System.Drawing.Text.InstalledFontCollection ifc = new System.Drawing.Text.InstalledFontCollection())
                    {
                        bool hasYaHei = false;
                        bool hasSegoe = false;
                        foreach (FontFamily ff in ifc.Families)
                        {
                            if (string.Equals(ff.Name, "Microsoft YaHei UI", StringComparison.OrdinalIgnoreCase))
                                hasYaHei = true;
                            else if (string.Equals(ff.Name, "Segoe UI", StringComparison.OrdinalIgnoreCase))
                                hasSegoe = true;
                        }
                        if (hasYaHei) _uiFontFamily = "Microsoft YaHei UI";
                        else if (hasSegoe) _uiFontFamily = "Segoe UI";
                        else _uiFontFamily = SystemFonts.MessageBoxFont.FontFamily.Name;
                    }
                }
                catch
                {
                    _uiFontFamily = SystemFonts.MessageBoxFont.FontFamily.Name;
                }
                return _uiFontFamily;
            }
        }

        public static Font CreateFont(float size, FontStyle style = FontStyle.Regular)
        {
            try { return new Font(UiFontFamily, size, style); }
            catch { return new Font(SystemFonts.MessageBoxFont.FontFamily, size, style); }
        }

        public static string VetLabel(int lvl)
        {
            return Loc.VetLabel(lvl);
        }

        public static Button MakeFlatButton(string text, int width, int height, Color backColor)
        {
            return new Button
            {
                Text = text,
                Width = width,
                Height = height,
                BackColor = backColor,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
        }

        public static void EnableDoubleBuffer(Control ctrl)
        {
            if (ctrl == null) return;
            try
            {
                System.Reflection.PropertyInfo pi = typeof(Control).GetProperty(
                    "DoubleBuffered",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (pi != null) pi.SetValue(ctrl, true, null);
            }
            catch
            {
            }
        }

        public static DataGridView CreateReadOnlyGrid()
        {
            DataGridView grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                RowHeadersWidthSizeMode = DataGridViewRowHeadersWidthSizeMode.DisableResizing,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                GridColor = Color.FromArgb(228, 232, 238),
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            };
            grid.RowTemplate.Height = 24;
            EnableDoubleBuffer(grid);
            return grid;
        }
    }
}
