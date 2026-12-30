using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Reusable Fallen Veterans memorial grid.
    /// </summary>
    public sealed class FallenCrewPanel : UserControl
    {
        private readonly DataGridView _grid = UiTheme.CreateReadOnlyGrid();

        public FallenCrewPanel()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(4);

            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Day", HeaderText = Loc.T("ui.fallen.col_day"), FillWeight = 8 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = Loc.T("ui.fallen.col_name"), FillWeight = 18 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rank", HeaderText = Loc.T("ui.fallen.col_rank"), FillWeight = 12 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Lvl", HeaderText = Loc.T("ui.fallen.col_lvl"), FillWeight = 8 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Mis", HeaderText = Loc.T("ui.fallen.col_mis"), FillWeight = 7 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Kills", HeaderText = Loc.T("ui.fallen.col_kills"), FillWeight = 7 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Awards", HeaderText = Loc.T("ui.fallen.col_awards"), FillWeight = 40 });
            UiTheme.AttachCrewKillsTooltip(_grid, "Kills");

            Controls.Add(_grid);
        }

        public void Bind(RosterUnit unit, CrewReferenceData crewRef)
        {
            _grid.Rows.Clear();
            if (unit == null || unit.FallenCrew == null) return;

            for (int i = unit.FallenCrew.Count - 1; i >= 0; i--)
            {
                CrewMemberState f = unit.FallenCrew[i];
                string country = UiTheme.CountryFromHumanPath(f.HumanUnitPath, unit.Country);
                string rankZh = crewRef != null ? crewRef.FormatRankZh(country, f.Rank, f.RankId) : f.Rank;
                string awardsZh = crewRef != null ? crewRef.FormatAwardsListZh(f.AwardIds) : "-";
                int rIdx = _grid.Rows.Add(
                    f.FallenOnDay > 0 ? ("Day " + f.FallenOnDay) : "-",
                    f.FullNameDisplay,
                    rankZh,
                    CrewReferenceData.LevelIntToZh(f.Level),
                    f.MissionsCarried,
                    f.Kills,
                    awardsZh);
                _grid.Rows[rIdx].Tag = f;
                UiTheme.SetCrewKillsCellTooltip(_grid.Rows[rIdx], "Kills", f);
                _grid.Rows[rIdx].DefaultCellStyle.BackColor = UiTheme.RowLightRed;
            }
        }
    }
}
