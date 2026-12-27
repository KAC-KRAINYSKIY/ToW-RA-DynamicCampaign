using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Focused local mod manager dialog: strictly load/enable-disable and loadorder.txt sorting.
    /// </summary>
    public sealed class ModManagerDialog : Form
    {
        private readonly string _gameRoot;
        private readonly string _backupRoot;
        private readonly List<ModEntry> _mods;

        private readonly DataGridView _grid = new DataGridView();
        private readonly Button _btnUp = new Button();
        private readonly Button _btnDown = new Button();
        private readonly Button _btnApply = new Button();
        private readonly Label _lblSummary = new Label();
        private bool _updatingGrid;

        public string ResultMessage { get; private set; }

        public ModManagerDialog(string gameRoot, string backupRoot)
        {
            _gameRoot = gameRoot;
            _backupRoot = backupRoot;
            _mods = ModManagerService.ListMods(gameRoot);
            ResultMessage = string.Empty;

            Text = Loc.T("ui.mod_mgr.title");
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(580, 350);
            MinimumSize = new Size(480, 280);
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Font = new Font("Microsoft YaHei UI", 9f);

            BuildLayout();
            PopulateGrid(0);
        }

        private void BuildLayout()
        {
            Panel topPanel = null;
            if (_mods.Count == 0)
            {
                topPanel = new Panel
                {
                    Dock = DockStyle.Top,
                    Height = 40,
                    BackColor = UiTheme.BarLight,
                    Padding = new Padding(12, 8, 12, 6)
                };
                Label lblEmpty = new Label
                {
                    Dock = DockStyle.Fill,
                    Text = Loc.T("ui.mod_mgr.empty"),
                    ForeColor = Color.FromArgb(60, 70, 82),
                    TextAlign = ContentAlignment.MiddleLeft
                };
                topPanel.Controls.Add(lblEmpty);
            }

            Panel bottomPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 48,
                BackColor = UiTheme.StatusBarBg,
                Padding = new Padding(12, 9, 12, 9)
            };

            _lblSummary.AutoSize = true;
            _lblSummary.Left = 12;
            _lblSummary.Top = 15;
            _lblSummary.ForeColor = Color.FromArgb(48, 58, 70);

            _btnApply.Text = Loc.T("ui.mod_mgr.btn_apply");
            _btnApply.Width = 108;
            _btnApply.Height = 30;
            _btnApply.BackColor = UiTheme.AccentGreen;
            _btnApply.ForeColor = Color.White;
            _btnApply.FlatStyle = FlatStyle.Flat;
            _btnApply.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnApply.Left = bottomPanel.ClientSize.Width - 208;
            _btnApply.Top = 9;
            _btnApply.Enabled = _mods.Count > 0;
            _btnApply.Click += OnApplyClick;

            Button btnCancel = new Button
            {
                Text = Loc.T("common.cancel"),
                Width = 84,
                Height = 30,
                DialogResult = DialogResult.Cancel,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Left = bottomPanel.ClientSize.Width - 94,
                Top = 9
            };
            CancelButton = btnCancel;
            AcceptButton = _btnApply;

            bottomPanel.Controls.AddRange(new Control[] { _lblSummary, _btnApply, btnCancel });

            Panel rightPanel = new Panel
            {
                Dock = DockStyle.Right,
                Width = 106,
                Padding = new Padding(8, 10, 10, 10)
            };

            _btnUp.Text = Loc.T("ui.mod_mgr.btn_up");
            _btnUp.SetBounds(8, 10, 88, 32);
            _btnUp.BackColor = UiTheme.AccentSlate;
            _btnUp.ForeColor = Color.White;
            _btnUp.FlatStyle = FlatStyle.Flat;
            _btnUp.Click += delegate { MoveSelected(-1); };

            _btnDown.Text = Loc.T("ui.mod_mgr.btn_down");
            _btnDown.SetBounds(8, 50, 88, 32);
            _btnDown.BackColor = UiTheme.AccentSlate;
            _btnDown.ForeColor = Color.White;
            _btnDown.FlatStyle = FlatStyle.Flat;
            _btnDown.Click += delegate { MoveSelected(1); };

            rightPanel.Controls.AddRange(new Control[] { _btnUp, _btnDown });

            Panel centerPanel = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12, 10, 4, 10)
            };

            _grid.Dock = DockStyle.Fill;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersVisible = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = false;
            _grid.BackgroundColor = Color.White;
            _grid.BorderStyle = BorderStyle.FixedSingle;

            DataGridViewCheckBoxColumn colEnabled = new DataGridViewCheckBoxColumn
            {
                Name = "Enabled",
                HeaderText = Loc.T("ui.mod_mgr.col_enabled"),
                Width = 54,
                Resizable = DataGridViewTriState.False,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            DataGridViewTextBoxColumn colPriority = new DataGridViewTextBoxColumn
            {
                Name = "Priority",
                HeaderText = Loc.T("ui.mod_mgr.col_priority"),
                Width = 54,
                ReadOnly = true,
                Resizable = DataGridViewTriState.False,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter }
            };
            DataGridViewTextBoxColumn colName = new DataGridViewTextBoxColumn
            {
                Name = "Name",
                HeaderText = Loc.T("ui.mod_mgr.col_name"),
                ReadOnly = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            DataGridViewTextBoxColumn colState = new DataGridViewTextBoxColumn
            {
                Name = "State",
                HeaderText = Loc.T("ui.mod_mgr.col_state"),
                Width = 82,
                ReadOnly = true,
                Resizable = DataGridViewTriState.False,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter }
            };

            _grid.Columns.AddRange(new DataGridViewColumn[] { colEnabled, colPriority, colName, colState });
            _grid.CurrentCellDirtyStateChanged += OnGridDirtyStateChanged;
            _grid.CellValueChanged += OnGridCellValueChanged;
            _grid.SelectionChanged += delegate { UpdateMoveButtons(); };

            centerPanel.Controls.Add(_grid);

            Controls.Add(centerPanel);
            Controls.Add(rightPanel);
            Controls.Add(bottomPanel);
            if (topPanel != null) Controls.Add(topPanel);
        }

        private void PopulateGrid(int selectIndex)
        {
            _updatingGrid = true;
            _grid.Rows.Clear();
            int orderSeq = 0;
            int enabledCount = 0;
            for (int i = 0; i < _mods.Count; i++)
            {
                ModEntry m = _mods[i];
                if (m.Enabled)
                {
                    orderSeq++;
                    enabledCount++;
                }
                int rowIdx = _grid.Rows.Add(
                    m.Enabled,
                    m.Enabled ? orderSeq.ToString() : "-",
                    m.Name,
                    m.Enabled ? Loc.T("ui.mod_mgr.state_enabled") : Loc.T("ui.mod_mgr.state_disabled"));
                ApplyRowStyle(_grid.Rows[rowIdx], m.Enabled);
            }
            if (_grid.Rows.Count > 0)
            {
                int idx = Math.Max(0, Math.Min(selectIndex, _grid.Rows.Count - 1));
                _grid.ClearSelection();
                _grid.Rows[idx].Selected = true;
                _grid.CurrentCell = _grid.Rows[idx].Cells[2];
            }
            _lblSummary.Text = Loc.F("ui.mod_mgr.summary_fmt", enabledCount, _mods.Count);
            _updatingGrid = false;
            UpdateMoveButtons();
        }

        private void RefreshOrderAndStyles()
        {
            _updatingGrid = true;
            int orderSeq = 0;
            int enabledCount = 0;
            for (int i = 0; i < _mods.Count && i < _grid.Rows.Count; i++)
            {
                bool en = _mods[i].Enabled;
                if (en)
                {
                    orderSeq++;
                    enabledCount++;
                }
                _grid.Rows[i].Cells[1].Value = en ? orderSeq.ToString() : "-";
                _grid.Rows[i].Cells[3].Value = en ? Loc.T("ui.mod_mgr.state_enabled") : Loc.T("ui.mod_mgr.state_disabled");
                ApplyRowStyle(_grid.Rows[i], en);
            }
            _lblSummary.Text = Loc.F("ui.mod_mgr.summary_fmt", enabledCount, _mods.Count);
            _updatingGrid = false;
        }

        private static void ApplyRowStyle(DataGridViewRow row, bool enabled)
        {
            row.DefaultCellStyle.ForeColor = enabled ? Color.FromArgb(24, 34, 44) : Color.FromArgb(130, 138, 148);
            row.DefaultCellStyle.BackColor = enabled ? Color.White : Color.FromArgb(244, 246, 249);
        }

        private void OnGridDirtyStateChanged(object sender, EventArgs e)
        {
            if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell)
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }

        private void OnGridCellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (_updatingGrid || e.RowIndex < 0 || e.RowIndex >= _mods.Count || e.ColumnIndex != 0)
                return;
            object val = _grid.Rows[e.RowIndex].Cells[0].Value;
            _mods[e.RowIndex].Enabled = val is bool && (bool)val;
            RefreshOrderAndStyles();
        }

        private void MoveSelected(int delta)
        {
            if (_grid.SelectedRows.Count == 0) return;
            int idx = _grid.SelectedRows[0].Index;
            int target = idx + delta;
            if (target < 0 || target >= _mods.Count) return;

            ModEntry item = _mods[idx];
            _mods.RemoveAt(idx);
            _mods.Insert(target, item);
            PopulateGrid(target);
        }

        private void UpdateMoveButtons()
        {
            int idx = (_grid.SelectedRows.Count > 0) ? _grid.SelectedRows[0].Index : -1;
            _btnUp.Enabled = idx > 0;
            _btnDown.Enabled = idx >= 0 && idx < _mods.Count - 1;
        }

        private void OnApplyClick(object sender, EventArgs e)
        {
            string msg;
            if (!ModManagerService.ApplyModChanges(_gameRoot, _backupRoot, _mods, out msg))
            {
                MessageBox.Show(this, msg, Loc.T("ui.mod_mgr.apply_failed_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            ResultMessage = msg;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
