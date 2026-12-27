using System;
using System.Drawing;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Reusable per-component vehicle damage and repair panel.
    /// Hidden automatically for infantry/detachment units by CrewDetailDialog.
    /// </summary>
    public sealed class DamagedPartsPanel : UserControl
    {
        private readonly DataGridView _grid = UiTheme.CreateReadOnlyGrid();
        private readonly Button _btnRepPart;
        private readonly Button _btnRepAll;
        private RosterUnit _unit;
        private CampaignState _state;
        private CampaignEngine _engine;

        public event EventHandler UnitRepaired;

        public DamagedPartsPanel()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(4);

            Panel tools = new Panel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(2, 2, 2, 4) };
            FlowLayoutPanel flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false };

            _btnRepPart = UiTheme.MakeFlatButton(Loc.T("ui.damaged_parts.btn_rep_part"), 112, 28, UiTheme.AccentBlue);
            _btnRepPart.Margin = new Padding(0, 0, 8, 0);
            _btnRepPart.Enabled = false;
            _btnRepPart.Click += OnRepairSelectedPart;

            _btnRepAll = UiTheme.MakeFlatButton(Loc.T("ui.damaged_parts.btn_rep_all"), 132, 28, UiTheme.AccentGreen);
            _btnRepAll.Margin = new Padding(0, 0, 8, 0);
            _btnRepAll.Enabled = false;
            _btnRepAll.Click += OnRepairAllParts;

            flow.Controls.Add(_btnRepPart);
            flow.Controls.Add(_btnRepAll);
            tools.Controls.Add(flow);

            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Idx", HeaderText = Loc.T("ui.damaged_parts.col_idx"), FillWeight = 7 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Type", HeaderText = Loc.T("ui.damaged_parts.col_type"), FillWeight = 9 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = Loc.T("ui.damaged_parts.col_name"), FillWeight = 24 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Sec", HeaderText = Loc.T("ui.damaged_parts.col_sec"), FillWeight = 24 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Crit", HeaderText = Loc.T("ui.damaged_parts.col_crit"), FillWeight = 8 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Pct", HeaderText = Loc.T("ui.damaged_parts.col_pct"), FillWeight = 8 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Ap", HeaderText = Loc.T("ui.damaged_parts.col_ap"), FillWeight = 10 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Day", HeaderText = Loc.T("ui.damaged_parts.col_day"), FillWeight = 10 });

            Controls.Add(_grid);
            Controls.Add(tools);
            _grid.BringToFront();
        }

        public void Bind(RosterUnit unit, CampaignState state, CampaignEngine engine)
        {
            _unit = unit;
            _state = state;
            _engine = engine;
            bool canRepair = (state != null && engine != null);
            _btnRepPart.Enabled = canRepair;
            _btnRepAll.Enabled = canRepair;
            RefreshRows();
        }

        public int BrokenCount
        {
            get { return (_unit != null && _unit.BrokenParts != null) ? _unit.BrokenParts.Count : 0; }
        }

        public void RefreshRows()
        {
            _grid.Rows.Clear();
            if (BrokenCount == 0)
            {
                _grid.Rows.Add("-", "-", Loc.T("ui.damaged_parts.empty_row"), "-", "-", "-", "-", "-");
                return;
            }

            foreach (DamagedPartState bp in _unit.BrokenParts)
            {
                int pct = bp.RepairCostPct > 0
                    ? bp.RepairCostPct
                    : VehiclePartsCatalog.GetPartRepairPercent(bp.PartType, bp.SectionName, bp.DisplayName, bp.IsCritical);
                int rpCost = _unit != null
                    ? VehiclePartsCatalog.ComputeRepairResourceCost(_unit.BaseCost, pct)
                    : bp.RepairApCost;
                int rIdx = _grid.Rows.Add(
                    "#" + bp.PartIndex,
                    VehiclePartsCatalog.PartTypeLabelZh(bp.PartType),
                    bp.DisplayName,
                    bp.SectionName,
                    bp.IsCritical ? Loc.T("ui.damaged_parts.crit_yes") : Loc.T("ui.damaged_parts.crit_no"),
                    pct + "%",
                    rpCost,
                    bp.DamagedOnDay > 0 ? ("Day " + bp.DamagedOnDay) : "-");
                DataGridViewRow row = _grid.Rows[rIdx];
                row.Tag = bp;
                row.DefaultCellStyle.BackColor = bp.IsCritical
                    ? UiTheme.RowAlertRed
                    : Color.FromArgb(255, 244, 218);
            }
        }

        private void OnRepairSelectedPart(object sender, EventArgs e)
        {
            if (_state == null || _engine == null || _unit == null || _grid.SelectedRows.Count == 0) return;
            DamagedPartState bp = _grid.SelectedRows[0].Tag as DamagedPartState;
            if (bp == null) return;
            string msg;
            if (_engine.RepairPart(_state, _unit, bp, out msg))
            {
                if (UnitRepaired != null) UnitRepaired(this, EventArgs.Empty);
            }
            else
            {
                MessageBox.Show(this, msg, Loc.T("msg.part_repair_title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void OnRepairAllParts(object sender, EventArgs e)
        {
            if (_state == null || _engine == null || _unit == null) return;
            string msg;
            if (_engine.RepairUnit(_state, _unit, out msg))
            {
                if (UnitRepaired != null) UnitRepaired(this, EventArgs.Empty);
            }
            else
            {
                MessageBox.Show(this, msg, Loc.T("msg.repair_title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }
}
