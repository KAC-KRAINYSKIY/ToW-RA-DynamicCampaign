using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Tab 4: Campaign totals summary, battle history table, and aces/squad leaderboard.
    /// Uses double-buffered grids, batch Rows.AddRange, and proportional column weights for
    /// instant, flicker-free tab switching.
    /// </summary>
    public sealed class HistoryTab : UserControl
    {
        private readonly Label _lblCampaignTotals = new Label();
        private readonly Button _btnToggleDetails = new Button();
        private readonly DataGridView _gridHistory;
        private readonly DataGridView _gridAces;
        private readonly SplitContainer _split;
        private CampaignState _lastState;
        private CampaignStateStore _lastStore;
        private string _lastGameRoot = string.Empty;
        private bool _showSummaryDetails;
        private bool _splitterInitialized;

        public HistoryTab()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(8);
            BackColor = UiTheme.SurfaceLight;
            DoubleBuffered = true;

            Panel summaryBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 38,
                BackColor = UiTheme.CardDark,
                Padding = new Padding(12, 5, 10, 5)
            };
            _btnToggleDetails.Dock = DockStyle.Right;
            _btnToggleDetails.Width = 76;
            _btnToggleDetails.FlatStyle = FlatStyle.Flat;
            _btnToggleDetails.FlatAppearance.BorderColor = Color.FromArgb(88, 100, 118);
            _btnToggleDetails.BackColor = Color.FromArgb(52, 62, 76);
            _btnToggleDetails.ForeColor = Color.Gainsboro;
            _btnToggleDetails.Font = new Font("Microsoft YaHei UI", 8.5f);
            _btnToggleDetails.Cursor = Cursors.Hand;
            _btnToggleDetails.Text = Loc.T("ui.history.btn_expand");
            _btnToggleDetails.Click += delegate
            {
                _showSummaryDetails = !_showSummaryDetails;
                RefreshSummaryText();
            };

            _lblCampaignTotals.Dock = DockStyle.Fill;
            _lblCampaignTotals.ForeColor = UiTheme.GoldText;
            _lblCampaignTotals.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            _lblCampaignTotals.TextAlign = ContentAlignment.MiddleLeft;
            summaryBar.Controls.Add(_lblCampaignTotals);
            summaryBar.Controls.Add(_btnToggleDetails);
            _lblCampaignTotals.BringToFront();

            _split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                BackColor = UiTheme.SurfaceLight,
                SplitterWidth = 6,
                Panel1MinSize = 140,
                Panel2MinSize = 140
            };
            UiTheme.EnableDoubleBuffer(_split);
            UiTheme.EnableDoubleBuffer(_split.Panel1);
            UiTheme.EnableDoubleBuffer(_split.Panel2);

            GroupBox grpHist = new GroupBox
            {
                Text = Loc.T("ui.history.grp_hist"),
                Dock = DockStyle.Fill,
                Padding = new Padding(6),
                BackColor = UiTheme.SurfaceLight
            };
            _gridHistory = UiTheme.CreateReadOnlyGrid();
            _gridHistory.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 250, 253);
            _gridHistory.ColumnHeadersHeight = 26;
            _gridHistory.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            _gridHistory.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
            _gridHistory.Cursor = Cursors.Hand;
            _gridHistory.CellDoubleClick += OnHistoryDoubleClick;

            AddCol(_gridHistory, "Day", Loc.T("ui.history.col_day"), 67, DataGridViewContentAlignment.MiddleCenter);
            AddCol(_gridHistory, "Mode", Loc.T("ui.history.col_mode"), 56, DataGridViewContentAlignment.MiddleCenter);
            AddCol(_gridHistory, "Map", Loc.T("ui.history.col_map"), 184, DataGridViewContentAlignment.MiddleLeft);
            AddCol(_gridHistory, "Result", Loc.T("ui.history.col_result"), 61, DataGridViewContentAlignment.MiddleCenter);
            AddCol(_gridHistory, "Loss", Loc.T("ui.history.col_loss"), 106, DataGridViewContentAlignment.MiddleCenter);
            AddCol(_gridHistory, "Kills", Loc.T("ui.history.col_kills"), 59, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridHistory, "HumanKills", Loc.T("ui.history.col_human_kills"), 68, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridHistory, "VehKills", Loc.T("ui.history.col_veh_kills"), 69, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridHistory, "EmpKills", Loc.T("ui.history.col_emp_kills"), 68, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridHistory, "MenLost", Loc.T("ui.history.col_men_lost"), 69, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridHistory, "VehLost", Loc.T("ui.history.col_veh_lost"), 68, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridHistory, "EmpLost", Loc.T("ui.history.col_emp_lost"), 68, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridHistory, "Loot", Loc.T("ui.history.col_loot"), 66, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridHistory, "Rewards", Loc.T("ui.history.col_rewards"), 174, DataGridViewContentAlignment.MiddleRight);
            grpHist.Controls.Add(_gridHistory);

            GroupBox grpAces = new GroupBox
            {
                Text = Loc.T("ui.history.grp_aces"),
                Dock = DockStyle.Fill,
                Padding = new Padding(6),
                BackColor = UiTheme.SurfaceLight
            };
            _gridAces = UiTheme.CreateReadOnlyGrid();
            _gridAces.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 250, 253);
            _gridAces.ColumnHeadersHeight = 26;
            _gridAces.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            _gridAces.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;

            AddCol(_gridAces, "Id", Loc.T("ui.history.col_ace_id"), 99, DataGridViewContentAlignment.MiddleLeft);
            AddCol(_gridAces, "Name", Loc.T("ui.history.col_ace_name"), 130, DataGridViewContentAlignment.MiddleLeft);
            AddCol(_gridAces, "Vet", Loc.T("ui.history.col_ace_vet"), 108, DataGridViewContentAlignment.MiddleCenter);
            AddCol(_gridAces, "Battles", Loc.T("ui.history.col_ace_battles"), 113, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridAces, "Kills", Loc.T("ui.history.col_ace_kills"), 113, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridAces, "HumanKills", Loc.T("ui.history.col_ace_human_kills"), 116, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridAces, "VehKills", Loc.T("ui.history.col_ace_veh_kills"), 107, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridAces, "EmpKills", Loc.T("ui.history.col_ace_emp_kills"), 107, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridAces, "MenLost", Loc.T("ui.history.col_ace_men_lost"), 171, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridAces, "Lead", Loc.T("ui.history.col_ace_lead"), 119, DataGridViewContentAlignment.MiddleLeft);
            grpAces.Controls.Add(_gridAces);

            _split.Panel1.Controls.Add(grpHist);
            _split.Panel2.Controls.Add(grpAces);
            Controls.Add(_split);
            Controls.Add(summaryBar);
            _split.BringToFront();

            SizeChanged += delegate
            {
                if (!_splitterInitialized && _split.Height > 320)
                {
                    _splitterInitialized = true;
                    int target = (int)(_split.Height * 0.52);
                    int min = _split.Panel1MinSize;
                    int max = Math.Max(min, _split.Height - _split.Panel2MinSize - _split.SplitterWidth);
                    _split.SplitterDistance = Math.Max(min, Math.Min(max, target));
                }
            };
        }

        private static void AddCol(DataGridView grid, string name, string header, float fillWeight, DataGridViewContentAlignment align)
        {
            DataGridViewTextBoxColumn col = new DataGridViewTextBoxColumn
            {
                Name = name,
                HeaderText = header,
                ReadOnly = true,
                MinimumWidth = 20,
                FillWeight = fillWeight,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            col.DefaultCellStyle.Alignment = align;
            grid.Columns.Add(col);
        }

        public void Bind(CampaignState state)
        {
            Bind(state, null, string.Empty);
        }

        public void Bind(CampaignState state, CampaignStateStore store, string gameRoot)
        {
            if (state == null) return;
            _lastState = state;
            _lastStore = store;
            _lastGameRoot = gameRoot ?? string.Empty;
            RefreshSummaryText();

            // Batch-build history rows offline to avoid N layout passes
            List<DataGridViewRow> histRows = new List<DataGridViewRow>(state.History.Count);
            for (int i = state.History.Count - 1; i >= 0; i--)
            {
                BattleRecord r = state.History[i];
                DataGridViewRow row = new DataGridViewRow();
                row.Tag = r;
                row.CreateCells(_gridHistory,
                    "Day " + r.Day,
                    Loc.ModeShortLabel(r.Mode),
                    Loc.MapName(r.MapId, r.MapNameZh),
                    Loc.T(r.Victory ? "common.result.win" : "common.result.lose"),
                    string.Format("{0} / {1} / {2}", r.PlayerDeployed, r.PlayerLost, r.PlayerDamaged),
                    r.EnemyKills,
                    r.EnemyHumanKills,
                    r.EnemyVehicleKills,
                    r.EnemyEmplacedKills,
                    r.PlayerMenLost,
                    r.PlayerVehiclesLost,
                    r.PlayerEmplacedLost,
                    r.CapturedCount,
                    string.Format("+{0} / +{1} / +{2}", r.MpEarned, r.RpEarned, r.ApEarned));

                if (!r.Victory)
                {
                    row.DefaultCellStyle.BackColor = Color.FromArgb(255, 236, 236);
                }
                if (r.DamagedDetails != null && r.DamagedDetails.Count > 0)
                {
                    row.Cells[4].ToolTipText = Loc.F("ui.history.loss_tooltip", string.Join("\n", r.DamagedDetails.ToArray()));
                }
                histRows.Add(row);
            }

            _gridHistory.SuspendLayout();
            try
            {
                _gridHistory.Rows.Clear();
                if (histRows.Count > 0) _gridHistory.Rows.AddRange(histRows.ToArray());
            }
            finally
            {
                _gridHistory.ResumeLayout(true);
            }

            // Batch-build ace leaderboard rows offline
            List<RosterUnit> sorted = new List<RosterUnit>(state.Roster);
            sorted.Sort(delegate(RosterUnit a, RosterUnit b)
            {
                bool aHas = a.BattlesSurvived > 0;
                bool bHas = b.BattlesSurvived > 0;
                if (aHas != bHas) return bHas.CompareTo(aHas);

                double sa = ComputeSquadScore(a);
                double sb = ComputeSquadScore(b);
                int cmp = sb.CompareTo(sa);
                if (cmp != 0) return cmp;
                cmp = b.Kills.CompareTo(a.Kills);
                if (cmp != 0) return cmp;
                return b.BattlesSurvived.CompareTo(a.BattlesSurvived);
            });

            List<DataGridViewRow> aceRows = new List<DataGridViewRow>(sorted.Count);
            foreach (RosterUnit u in sorted)
            {
                DataGridViewRow row = new DataGridViewRow();
                row.CreateCells(_gridAces,
                    u.Id,
                    Loc.LocalizedDisplayName(u.DisplayName),
                    u.VeteranLabelZh,
                    u.BattlesSurvived,
                    u.Kills,
                    u.HumanKills,
                    u.VehicleKills,
                    u.EmplacedKills,
                    u.TotalLossesMen,
                    string.IsNullOrEmpty(u.LeadPersonName) ? "-" : u.LeadPersonName);
                aceRows.Add(row);
            }

            _gridAces.SuspendLayout();
            try
            {
                _gridAces.Rows.Clear();
                if (aceRows.Count > 0) _gridAces.Rows.AddRange(aceRows.ToArray());
            }
            finally
            {
                _gridAces.ResumeLayout(true);
            }
        }

        private void OnHistoryDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _gridHistory.Rows.Count) return;
            BattleRecord r = _gridHistory.Rows[e.RowIndex].Tag as BattleRecord;
            if (r == null || _lastState == null) return;
            using (BattleDetailDialog dlg = new BattleDetailDialog(_lastState, r, _lastStore, _lastGameRoot))
            {
                dlg.ShowDialog(FindForm());
            }
        }

        public static double ComputeSquadScore(RosterUnit u)
        {
            if (u == null || u.BattlesSurvived <= 0) return 0.0;
            double raw = u.Kills + (u.VehicleKills + u.EmplacedKills) * 3.0 - u.TotalLossesMen;
            return raw / u.BattlesSurvived;
        }

        private void RefreshSummaryText()
        {
            CampaignState state = _lastState;
            if (state == null) return;
            int sumKills = state.TotalKills;
            int sumHuman = state.TotalHumanKills;
            int sumVehKills = state.TotalVehicleKills;
            int sumEmpKills = state.TotalEmplacedKills;
            int sumLost = state.TotalMenLost;
            int sumVehLost = state.TotalVehiclesLost;
            int sumEmpLost = state.TotalEmplacedLost;
            if (sumKills == 0 && sumHuman == 0 && sumLost == 0 && state.History.Count > 0)
            {
                foreach (BattleRecord br in state.History)
                {
                    sumKills += br.EnemyKills;
                    sumHuman += br.EnemyHumanKills;
                    sumVehKills += br.EnemyVehicleKills;
                    sumEmpKills += br.EnemyEmplacedKills;
                    sumLost += br.PlayerMenLost;
                    sumVehLost += br.PlayerVehiclesLost;
                    sumEmpLost += br.PlayerEmplacedLost;
                }
            }

            if (_showSummaryDetails)
            {
                _btnToggleDetails.Text = Loc.T("ui.history.btn_collapse");
                _lblCampaignTotals.Text = Loc.F(
                    "ui.history.summary",
                    state.TotalWins, state.TotalLosses,
                    sumKills, sumHuman, sumVehKills, sumEmpKills,
                    sumLost, sumVehLost, sumEmpLost);
            }
            else
            {
                _btnToggleDetails.Text = Loc.T("ui.history.btn_expand");
                _lblCampaignTotals.Text = Loc.F(
                    "ui.history.summary_compact",
                    state.TotalWins, state.TotalLosses,
                    sumKills, sumLost);
            }
        }
    }
}
