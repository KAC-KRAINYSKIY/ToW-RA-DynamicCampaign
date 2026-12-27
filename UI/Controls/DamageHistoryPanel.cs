using System.Drawing;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Reusable unit damage and repair history log grid.
    /// </summary>
    public sealed class DamageHistoryPanel : UserControl
    {
        private readonly DataGridView _grid = UiTheme.CreateReadOnlyGrid();

        public DamageHistoryPanel()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(4);

            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Day", HeaderText = Loc.T("ui.damage_history.col_day"), FillWeight = 8 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Event", HeaderText = Loc.T("ui.damage_history.col_event"), FillWeight = 8 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Sev", HeaderText = Loc.T("ui.damage_history.col_sev"), FillWeight = 9 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Crew", HeaderText = Loc.T("ui.damage_history.col_crew"), FillWeight = 9 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Parts", HeaderText = Loc.T("ui.damage_history.col_parts"), FillWeight = 22 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Ap", HeaderText = Loc.T("ui.damage_history.col_ap"), FillWeight = 8 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Note", HeaderText = Loc.T("ui.damage_history.col_note"), FillWeight = 36 });

            Controls.Add(_grid);
        }

        public void Bind(RosterUnit unit)
        {
            _grid.Rows.Clear();
            if (unit == null || unit.DamageHistory == null || unit.DamageHistory.Count == 0)
            {
                _grid.Rows.Add("-", "-", Loc.T("common.severity.intact"), "-", "-", "-", Loc.T("ui.damage_history.empty_row"));
                return;
            }

            for (int i = unit.DamageHistory.Count - 1; i >= 0; i--)
            {
                VehicleDamageRecord dr = unit.DamageHistory[i];
                string parts = (dr.DamagedParts != null && dr.DamagedParts.Count > 0)
                    ? string.Join(", ", dr.DamagedParts.ToArray())
                    : "-";
                int rIdx = _grid.Rows.Add(
                    dr.Day > 0 ? ("Day " + dr.Day) : "-",
                    string.IsNullOrEmpty(dr.EventType) ? "-" : Loc.EventLabel(dr.EventType),
                    string.IsNullOrEmpty(dr.Severity) ? "-" : Loc.SeverityLabel(dr.Severity),
                    string.Format("{0}→{1}", dr.CrewBefore, dr.CrewAfter),
                    parts,
                    dr.RepairApCost > 0 ? dr.RepairApCost.ToString() : "-",
                    dr.Note ?? "");
                DataGridViewRow row = _grid.Rows[rIdx];
                int pct = ParsePercent(dr.Severity);
                if (dr.EventType == "维修" || dr.EventType == "部件维修")
                    row.DefaultCellStyle.BackColor = UiTheme.RowLightGreen;
                else if (dr.EventType == "缴获")
                    row.DefaultCellStyle.BackColor = Color.FromArgb(232, 244, 255);
                else if (dr.Severity == "重创" || dr.Severity == "击毁报废" || pct >= 45)
                    row.DefaultCellStyle.BackColor = UiTheme.RowAlertRed;
                else if (dr.Severity == "中伤" || pct >= 20)
                    row.DefaultCellStyle.BackColor = UiTheme.RowLightOrange;
                else if (dr.Severity == "轻伤" || pct > 0)
                    row.DefaultCellStyle.BackColor = Color.FromArgb(255, 250, 222);
            }
        }

        private static int ParsePercent(string sev)
        {
            if (string.IsNullOrEmpty(sev)) return 0;
            string t = sev.Trim();
            if (!t.EndsWith("%")) return 0;
            int val;
            return int.TryParse(t.Substring(0, t.Length - 1), out val) ? val : 0;
        }
    }
}
