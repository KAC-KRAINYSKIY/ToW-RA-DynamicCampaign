using System;
using System.Drawing;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Post-battle settlement dialog showing auto-parsed results from header.xml + reservs.sav + log.lst,
    /// with manual fallback controls, unit status confirmation, and Captured Enemy Loot keep/sell picker.
    /// </summary>
    public sealed class AfterActionDialog : Form
    {
        private readonly CampaignState _state;
        private readonly CampaignEngine _engine;
        private readonly string _gameRoot;
        public AfterActionReport Report { get; private set; }
        public bool AdvanceToNextDay { get; private set; }

        private Panel _topPanel;
        private Panel _topRow2;
        private readonly Label _lblDiag = new Label();
        private readonly RadioButton _rbWin = new RadioButton();
        private readonly RadioButton _rbLose = new RadioButton();
        private readonly DataGridView _gridUnits = new DataGridView();
        private readonly DataGridView _gridLoot = new DataGridView();
        private readonly Label _lblRewards = new Label();
        private bool _bindingReport;

        public AfterActionDialog(CampaignState state, CampaignEngine engine, string gameRoot, AfterActionReport initialReport)
        {
            _state = state;
            _engine = engine;
            _gameRoot = gameRoot;
            Report = initialReport;
            AdvanceToNextDay = true;

            Text = Loc.F("ui.aar.title", state.CurrentDay, Loc.ModeLabel(state.CurrentMode));
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(960, 640);
            MinimumSize = new Size(840, 540);
            Font = new Font("Microsoft YaHei UI", 9f);

            BuildUi();
            BindReport();
        }

        private void BuildUi()
        {
            _topPanel = new Panel { Dock = DockStyle.Top, Height = 78, Padding = new Padding(12, 8, 12, 6), BackColor = Color.FromArgb(242, 245, 250) };

            Panel topRow1 = new Panel { Dock = DockStyle.Top, Height = 30 };
            Button btnBrowse = new Button { Text = Loc.T("ui.aar.btn_browse"), Dock = DockStyle.Right, Width = 148 };
            btnBrowse.Click += OnBrowseSaveDir;
            _lblDiag.Dock = DockStyle.Fill;
            _lblDiag.TextAlign = ContentAlignment.MiddleLeft;
            _lblDiag.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            topRow1.Controls.Add(_lblDiag);
            topRow1.Controls.Add(btnBrowse);
            _lblDiag.BringToFront();

            _topRow2 = new Panel { Dock = DockStyle.Top, Height = 30, Padding = new Padding(2, 4, 0, 0) };
            _rbWin.Text = Loc.T("ui.aar.rb_win");
            _rbWin.AutoSize = true;
            _rbWin.SetBounds(2, 5, 160, 24);
            _rbWin.CheckedChanged += OnResultToggled;
            _topRow2.Controls.Add(_rbWin);

            _rbLose.Text = Loc.T("ui.aar.rb_lose");
            _rbLose.AutoSize = true;
            _rbLose.SetBounds(178, 5, 200, 24);
            _topRow2.Controls.Add(_rbLose);

            _topPanel.Controls.Add(_topRow2);
            _topPanel.Controls.Add(topRow1);
            Controls.Add(_topPanel);

            SplitContainer split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterDistance = 285
            };

            // Upper: deployed unit outcomes
            GroupBox grpUnits = new GroupBox { Text = Loc.T("ui.aar.grp_units"), Dock = DockStyle.Fill, Padding = new Padding(6) };
            _gridUnits.Dock = DockStyle.Fill;
            _gridUnits.AllowUserToAddRows = false;
            _gridUnits.AllowUserToDeleteRows = false;
            _gridUnits.AllowUserToResizeRows = false;
            _gridUnits.RowHeadersVisible = false;
            _gridUnits.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _gridUnits.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;

            _gridUnits.Columns.Add(new DataGridViewTextBoxColumn { Name = "Id", HeaderText = Loc.T("ui.aar.col_id"), ReadOnly = true, FillWeight = 11 });
            _gridUnits.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = Loc.T("ui.aar.col_name"), ReadOnly = true, FillWeight = 22 });
            _gridUnits.Columns.Add(new DataGridViewTextBoxColumn { Name = "Outcome", HeaderText = Loc.T("ui.aar.col_outcome"), ReadOnly = true, FillWeight = 13 });
            _gridUnits.Columns.Add(new DataGridViewTextBoxColumn { Name = "Damage", HeaderText = Loc.T("ui.aar.col_damage"), ReadOnly = true, FillWeight = 24 });
            _gridUnits.Columns.Add(new DataGridViewTextBoxColumn { Name = "Crew", HeaderText = Loc.T("ui.aar.col_crew"), ReadOnly = true, FillWeight = 10 });
            _gridUnits.Columns.Add(new DataGridViewTextBoxColumn { Name = "Kills", HeaderText = Loc.T("ui.aar.col_kills"), ReadOnly = true, FillWeight = 7 });
            _gridUnits.Columns.Add(new DataGridViewTextBoxColumn { Name = "Vet", HeaderText = Loc.T("ui.aar.col_vet"), FillWeight = 13, ReadOnly = true });

            grpUnits.Controls.Add(_gridUnits);
            split.Panel1.Controls.Add(grpUnits);

            // Lower: captured enemy loot
            GroupBox grpLoot = new GroupBox { Text = Loc.T("ui.aar.grp_loot"), Dock = DockStyle.Fill, Padding = new Padding(6) };
            _gridLoot.Dock = DockStyle.Fill;
            _gridLoot.AllowUserToAddRows = false;
            _gridLoot.AllowUserToDeleteRows = false;
            _gridLoot.AllowUserToResizeRows = false;
            _gridLoot.RowHeadersVisible = false;
            _gridLoot.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _gridLoot.CurrentCellDirtyStateChanged += delegate
            {
                if (_gridLoot.IsCurrentCellDirty) _gridLoot.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            _gridLoot.CellValueChanged += delegate { SyncLootAndRefreshRewards(); };

            _gridLoot.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Keep", HeaderText = Loc.T("ui.aar.col_keep"), FillWeight = 10 });
            _gridLoot.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = Loc.T("ui.aar.col_loot_name"), ReadOnly = true, FillWeight = 24 });
            _gridLoot.Columns.Add(new DataGridViewTextBoxColumn { Name = "FullName", HeaderText = Loc.T("ui.aar.col_full_name"), ReadOnly = true, FillWeight = 24 });
            _gridLoot.Columns.Add(new DataGridViewTextBoxColumn { Name = "Parts", HeaderText = Loc.T("ui.aar.col_parts"), ReadOnly = true, FillWeight = 22 });
            _gridLoot.Columns.Add(new DataGridViewTextBoxColumn { Name = "Country", HeaderText = Loc.T("ui.aar.col_country"), ReadOnly = true, FillWeight = 8 });
            _gridLoot.Columns.Add(new DataGridViewTextBoxColumn { Name = "SellMp", HeaderText = Loc.T("ui.aar.col_sell_mp"), ReadOnly = true, FillWeight = 12 });

            grpLoot.Controls.Add(_gridLoot);
            split.Panel2.Controls.Add(grpLoot);
            Controls.Add(split);

            Panel botPanel = new Panel { Dock = DockStyle.Bottom, Height = 58, Padding = new Padding(12, 10, 12, 10), BackColor = Color.FromArgb(242, 245, 250) };

            FlowLayoutPanel botBtns = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 2, 0, 0)
            };

            Button btnOk = new Button { Text = Loc.T("ui.aar.btn_ok"), Width = 142, Height = 32, Margin = new Padding(0, 0, 8, 0), BackColor = Color.FromArgb(36, 126, 78), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            btnOk.Click += delegate
            {
                CommitGridEdits();
                AdvanceToNextDay = true;
                DialogResult = DialogResult.OK;
                Close();
            };

            Button btnCancel = new Button { Text = Loc.T("common.cancel"), DialogResult = DialogResult.Cancel, Width = 68, Height = 32, Margin = new Padding(0) };

            botBtns.Controls.Add(btnOk);
            botBtns.Controls.Add(btnCancel);

            _lblRewards.Dock = DockStyle.Fill;
            _lblRewards.TextAlign = ContentAlignment.MiddleLeft;
            _lblRewards.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            _lblRewards.ForeColor = Color.FromArgb(24, 98, 56);

            botPanel.Controls.Add(_lblRewards);
            botPanel.Controls.Add(botBtns);
            _lblRewards.BringToFront();

            AcceptButton = btnOk;
            CancelButton = btnCancel;

            Controls.Add(botPanel);
            // Fix docking Z-order: Fill must be brought to front so Top/Bottom don't overlap it
            split.BringToFront();
        }

        private void BindReport()
        {
            if (Report == null) return;
            _bindingReport = true;
            _lblDiag.Text = Report.DiagnosticsNote ?? string.Empty;
            _lblDiag.ForeColor = Report.AutoDetected ? Color.FromArgb(20, 100, 50) : Color.FromArgb(165, 92, 10);

            // Only show manual Victory/Defeat toggle when no readable save was found.
            _topRow2.Visible = !Report.AutoDetected;
            _topPanel.Height = Report.AutoDetected ? 46 : 78;

            _rbWin.Checked = Report.Victory;
            _rbLose.Checked = !Report.Victory;
            _bindingReport = false;

            _gridUnits.Rows.Clear();
            foreach (UnitBattleOutcome uo in Report.UnitOutcomes)
            {
                string vetText = uo.NewVetLevel > uo.OldVetLevel
                    ? (VetLabel(uo.OldVetLevel) + " → " + VetLabel(uo.NewVetLevel) + " ★")
                    : VetLabel(uo.NewVetLevel);
                string outcome = string.IsNullOrEmpty(uo.Outcome) ? "Survived" : uo.Outcome;
                RosterUnit matchedRoster = null;
                if (_state != null && _state.Roster != null && !string.IsNullOrEmpty(uo.RosterId))
                {
                    foreach (RosterUnit ru in _state.Roster)
                    {
                        if (string.Equals(ru.Id, uo.RosterId, StringComparison.OrdinalIgnoreCase))
                        {
                            matchedRoster = ru;
                            break;
                        }
                    }
                }
                bool isInf = UiTheme.IsInfantryUnit(matchedRoster) ||
                             (!string.IsNullOrEmpty(uo.FullName) && uo.FullName.StartsWith("detachment/", StringComparison.OrdinalIgnoreCase));

                string dmgText;
                if (isInf)
                {
                    dmgText = "-";
                }
                else if (outcome == "Survived")
                {
                    dmgText = Loc.T("common.severity.intact");
                }
                else if (outcome == "Damaged")
                {
                    string sum = (uo.DamageSummary ?? string.Empty).Trim();
                    dmgText = string.IsNullOrEmpty(sum) ? Loc.T("common.severity.damaged") : sum;
                }
                else
                {
                    string sev = (uo.DamageSeverity ?? string.Empty).Trim();
                    string sum = (uo.DamageSummary ?? string.Empty).Trim();
                    string sevDisp = Loc.SeverityLabel(sev);
                    if (string.IsNullOrEmpty(sev) && string.IsNullOrEmpty(sum))
                        dmgText = Loc.T("common.severity.destroyed");
                    else if (string.IsNullOrEmpty(sum) || string.Equals(sev, sum, StringComparison.OrdinalIgnoreCase))
                        dmgText = string.IsNullOrEmpty(sevDisp) ? sum : sevDisp;
                    else if (string.IsNullOrEmpty(sev) || sev == "完好")
                        dmgText = sum;
                    else
                        dmgText = sevDisp + " · " + sum;
                }

                int idx = _gridUnits.Rows.Add(
                    uo.RosterId ?? string.Empty,
                    Loc.LocalizedDisplayName(uo.DisplayName ?? string.Empty),
                    Loc.OutcomeLabel(outcome),
                    dmgText,
                    string.Format("{0}→{1}", uo.CrewBefore, uo.CrewAfter),
                    uo.KillsDelta,
                    vetText);
                DataGridViewRow uRow = _gridUnits.Rows[idx];
                uRow.Tag = uo;
                if (outcome == "Lost") uRow.DefaultCellStyle.BackColor = Color.FromArgb(255, 224, 224);
                else if (outcome == "Damaged" && uo.DamageRepairPct >= 45) uRow.DefaultCellStyle.BackColor = Color.FromArgb(255, 232, 226);
                else if (outcome == "Damaged" && uo.DamageRepairPct >= 20) uRow.DefaultCellStyle.BackColor = Color.FromArgb(255, 240, 214);
                else if (outcome == "Damaged") uRow.DefaultCellStyle.BackColor = Color.FromArgb(255, 250, 224);
            }

            _gridLoot.Rows.Clear();
            foreach (CapturedLootItem loot in Report.CapturedLoot)
            {
                string partsText = Loc.T("common.severity.intact");
                if (loot.BrokenParts != null && loot.BrokenParts.Count > 0)
                {
                    var pns = new System.Collections.Generic.List<string>();
                    foreach (DamagedPartState bp in loot.BrokenParts) pns.Add(bp.DisplayName);
                    partsText = string.Join("、", pns.ToArray());
                }
                int idx = _gridLoot.Rows.Add(
                    loot.KeepInRoster,
                    loot.DisplayName ?? string.Empty,
                    loot.FullName ?? string.Empty,
                    partsText,
                    (loot.Country ?? string.Empty).ToUpperInvariant(),
                    loot.SellMpValue);
                _gridLoot.Rows[idx].Tag = loot;
            }

            RefreshRewardLabel();
        }

        private void OnResultToggled(object sender, EventArgs e)
        {
            if (_bindingReport || Report == null || Report.AutoDetected) return;
            Report.Victory = _rbWin.Checked;
            BattleResultSync.ComputeRewards(_state, Report);
            RefreshRewardLabel();
        }

        private void OnBrowseSaveDir(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = Loc.T("ui.aar.browse_desc");
                dlg.SelectedPath = System.IO.Path.Combine(_gameRoot, "Users");
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    Report = BattleResultSync.ScanAndBuildReport(_state, _engine, _gameRoot, dlg.SelectedPath);
                    BindReport();
                }
            }
        }

        private void SyncLootAndRefreshRewards()
        {
            foreach (DataGridViewRow row in _gridLoot.Rows)
            {
                CapturedLootItem loot = row.Tag as CapturedLootItem;
                if (loot != null)
                {
                    object val = row.Cells["Keep"].Value;
                    loot.KeepInRoster = (val is bool) && (bool)val;
                }
            }
            RefreshRewardLabel();
        }

        private void CommitGridEdits()
        {
            _gridUnits.EndEdit();
            _gridLoot.EndEdit();
            SyncLootAndRefreshRewards();
        }

        private void RefreshRewardLabel()
        {
            int sellMp = 0;
            int keepCount = 0;
            foreach (CapturedLootItem l in Report.CapturedLoot)
            {
                if (l.KeepInRoster) keepCount++;
                else sellMp += l.SellMpValue;
            }
            _lblRewards.Text = Loc.F(
                "ui.aar.summary",
                Report.MpReward + sellMp,
                sellMp > 0 ? Loc.F("ui.aar.sell_suffix", sellMp) : "",
                Report.RpReward,
                Report.ApReward,
                Report.TotalEnemyKills,
                Report.TotalEnemyHumanKills,
                Report.TotalEnemyVehicleKills,
                Report.TotalEnemyEmplacedKills,
                Report.TotalPlayerMenLost,
                Report.TotalPlayerVehiclesLost,
                Report.TotalPlayerEmplacedLost,
                keepCount);
        }

        private static string VetLabel(int lvl)
        {
            return Loc.VetLabel(lvl);
        }
    }
}
