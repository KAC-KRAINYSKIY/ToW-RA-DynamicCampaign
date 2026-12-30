using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    public sealed class RosterDeployToggleEventArgs : EventArgs
    {
        public readonly RosterUnit Unit;
        public readonly bool Deployed;
        public RosterDeployToggleEventArgs(RosterUnit unit, bool deployed)
        {
            Unit = unit;
            Deployed = deployed;
        }
    }

    /// <summary>
    /// Tab 3: Core Roster management, unlocked unit shop, CP deploy meter, and off-map support armory.
    /// </summary>
    public sealed class RosterTab : UserControl
    {
        private readonly ComboBox _cmbShopFilter = new ComboBox();
        private readonly ListBox _lstShop = new ListBox();
        private readonly Button _btnBuyUnit = new Button();
        private readonly DataGridView _gridRoster = new DataGridView();
        private readonly ListBox _lstSupports = new ListBox();
        private readonly Button _btnLoadSupport = new Button();
        private readonly ProgressBar _prgDeployPts = new ProgressBar();
        private readonly Label _lblRosterCap = new Label();

        private CampaignState _state;
        private CampaignEngine _engine;
        private UnitCatalog _catalog;
        private bool _suppressEvents;

        public event EventHandler<TechNodeEventArgs> BuyUnitRequested;
        public event EventHandler<RosterDeployToggleEventArgs> DeployToggled;
        public event EventHandler ReinforceAllRequested;
        public event EventHandler RepairAllRequested;
        public event EventHandler ReinforceSelectedRequested;
        public event EventHandler RepairSelectedRequested;
        public event EventHandler DismissSelectedRequested;
        public event EventHandler OpenCrewDetailRequested;
        public event EventHandler OpenCrewTransferRequested;
        public event EventHandler EditVehicleNumberRequested;
        public event EventHandler<SupportSlotEventArgs> LoadSupportRequested;

        public sealed class SupportSlotEventArgs : EventArgs
        {
            public readonly SupportSlot Slot;
            public SupportSlotEventArgs(SupportSlot slot) { Slot = slot; }
        }

        public RosterUnit SelectedUnit
        {
            get
            {
                if (_gridRoster.SelectedRows.Count == 0) return null;
                return _gridRoster.SelectedRows[0].Tag as RosterUnit;
            }
        }

        public RosterTab()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(8);

            // Left: Unlocked Unit Shop
            GroupBox grpShop = new GroupBox { Text = Loc.T("ui.roster.grp_shop"), Dock = DockStyle.Left, Width = 305, Padding = new Padding(8) };
            _cmbShopFilter.Dock = DockStyle.Top;
            _cmbShopFilter.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbShopFilter.Items.Add(new ShopFilterItem(string.Empty, Loc.T("ui.roster.filter_all")));
            foreach (string clsCode in new[] { "Tanks", "SPG", "Artillery", "Howitzer", "Mortar", "HMG", "Flak", "ArmoredCar", "Detachment" })
                _cmbShopFilter.Items.Add(new ShopFilterItem(clsCode, Loc.UnitClassLabel(clsCode)));
            _cmbShopFilter.SelectedIndex = 0;
            _cmbShopFilter.SelectedIndexChanged += delegate { RefreshShopList(); };

            _btnBuyUnit.Text = Loc.T("ui.roster.btn_buy");
            _btnBuyUnit.Dock = DockStyle.Bottom;
            _btnBuyUnit.Height = 36;
            _btnBuyUnit.BackColor = UiTheme.AccentGreen;
            _btnBuyUnit.ForeColor = Color.White;
            _btnBuyUnit.FlatStyle = FlatStyle.Flat;
            _btnBuyUnit.Click += RaiseBuyUnit;

            _lstShop.Dock = DockStyle.Fill;
            _lstShop.DoubleClick += RaiseBuyUnit;

            grpShop.Controls.Add(_lstShop);
            grpShop.Controls.Add(_cmbShopFilter);
            grpShop.Controls.Add(_btnBuyUnit);
            _lstShop.BringToFront();

            // Right: Off-map Support Armory + Deploy Cap Meter
            Panel rightCol = new Panel { Dock = DockStyle.Right, Width = 270, Padding = new Padding(8, 0, 0, 0) };

            GroupBox grpCap = new GroupBox { Text = Loc.T("ui.roster.grp_cap"), Dock = DockStyle.Top, Height = 86, Padding = new Padding(8) };
            _lblRosterCap.Dock = DockStyle.Top;
            _lblRosterCap.Height = 28;
            _lblRosterCap.Font = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold);
            _prgDeployPts.Dock = DockStyle.Bottom;
            _prgDeployPts.Height = 20;
            grpCap.Controls.Add(_lblRosterCap);
            grpCap.Controls.Add(_prgDeployPts);

            GroupBox grpSup = new GroupBox { Text = Loc.T("ui.roster.grp_sup"), Dock = DockStyle.Fill, Padding = new Padding(8) };
            _btnLoadSupport.Text = Loc.T("ui.roster.btn_load_sup");
            _btnLoadSupport.Dock = DockStyle.Bottom;
            _btnLoadSupport.Height = 36;
            _btnLoadSupport.BackColor = UiTheme.AccentBlue;
            _btnLoadSupport.ForeColor = Color.White;
            _btnLoadSupport.FlatStyle = FlatStyle.Flat;
            _btnLoadSupport.Click += RaiseLoadSupport;

            _lstSupports.Dock = DockStyle.Fill;
            _lstSupports.DoubleClick += RaiseLoadSupport;

            grpSup.Controls.Add(_lstSupports);
            grpSup.Controls.Add(_btnLoadSupport);
            _lstSupports.BringToFront();

            rightCol.Controls.Add(grpSup);
            rightCol.Controls.Add(grpCap);
            grpSup.BringToFront();

            // Center: Core Roster DataGridView + Action buttons
            GroupBox grpRoster = new GroupBox { Text = Loc.T("ui.roster.grp_roster"), Dock = DockStyle.Fill, Padding = new Padding(8) };

            FlowLayoutPanel rosterTools = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 40,
                WrapContents = true,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(0, 6, 0, 2)
            };

            Button btnRefAll = new Button { Text = Loc.T("ui.roster.btn_ref_all"), Width = 80, Height = 30, Margin = new Padding(0, 0, 5, 4) };
            btnRefAll.Click += delegate { if (ReinforceAllRequested != null) ReinforceAllRequested(this, EventArgs.Empty); };
            Button btnRepAll = new Button { Text = Loc.T("ui.roster.btn_rep_all"), Width = 80, Height = 30, Margin = new Padding(0, 0, 5, 4) };
            btnRepAll.Click += delegate { if (RepairAllRequested != null) RepairAllRequested(this, EventArgs.Empty); };
            Button btnRefOne = new Button { Text = Loc.T("ui.roster.btn_ref_one"), Width = 78, Height = 30, Margin = new Padding(0, 0, 5, 4) };
            btnRefOne.Click += delegate { if (ReinforceSelectedRequested != null) ReinforceSelectedRequested(this, EventArgs.Empty); };
            Button btnRepOne = new Button { Text = Loc.T("ui.roster.btn_rep_one"), Width = 78, Height = 30, Margin = new Padding(0, 0, 5, 4) };
            btnRepOne.Click += delegate { if (RepairSelectedRequested != null) RepairSelectedRequested(this, EventArgs.Empty); };
            Button btnDismiss = new Button { Text = Loc.T("ui.roster.btn_dismiss"), Width = 88, Height = 30, Margin = new Padding(0, 0, 5, 4), ForeColor = Color.DarkRed };
            btnDismiss.Click += delegate { if (DismissSelectedRequested != null) DismissSelectedRequested(this, EventArgs.Empty); };
            Button btnCrew = UiTheme.MakeFlatButton(Loc.T("ui.roster.btn_crew"), 84, 30, UiTheme.AccentBlue);
            btnCrew.Margin = new Padding(0, 0, 5, 4);
            btnCrew.Click += delegate { if (OpenCrewDetailRequested != null) OpenCrewDetailRequested(this, EventArgs.Empty); };
            Button btnTransfer = UiTheme.MakeFlatButton(Loc.T("ui.roster.btn_transfer"), 84, 30, UiTheme.AccentAmber);
            btnTransfer.Margin = new Padding(0, 0, 0, 4);
            btnTransfer.Click += delegate { if (OpenCrewTransferRequested != null) OpenCrewTransferRequested(this, EventArgs.Empty); };

            rosterTools.Controls.AddRange(new Control[] { btnRefAll, btnRepAll, btnRefOne, btnRepOne, btnDismiss, btnCrew, btnTransfer });

            _gridRoster.Dock = DockStyle.Fill;
            _gridRoster.AllowUserToAddRows = false;
            _gridRoster.AllowUserToDeleteRows = false;
            _gridRoster.AllowUserToResizeRows = false;
            _gridRoster.RowHeadersVisible = false;
            _gridRoster.ShowCellToolTips = true;
            _gridRoster.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _gridRoster.MultiSelect = false;
            _gridRoster.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            EnableDoubleBuffer(_gridRoster);
            _gridRoster.CurrentCellDirtyStateChanged += delegate
            {
                if (_gridRoster.IsCurrentCellDirty) _gridRoster.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            _gridRoster.CellValueChanged += OnRosterCellValueChanged;
            _gridRoster.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex <= 0) return;
                RosterUnit clicked = _gridRoster.Rows[e.RowIndex].Tag as RosterUnit;
                DataGridViewColumn nameCol = _gridRoster.Columns["Name"];
                if (nameCol != null && e.ColumnIndex == nameCol.Index && clicked != null &&
                    BattleResultSync.IsVehicleUnit(clicked.Classification, clicked.FullName) &&
                    EditVehicleNumberRequested != null)
                {
                    EditVehicleNumberRequested(this, EventArgs.Empty);
                    return;
                }
                if (OpenCrewDetailRequested != null)
                    OpenCrewDetailRequested(this, EventArgs.Empty);
            };

            _gridRoster.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Deploy", HeaderText = Loc.T("ui.roster.col_deploy"), FillWeight = 8 });
            _gridRoster.Columns.Add(new DataGridViewTextBoxColumn { Name = "Id", HeaderText = Loc.T("ui.roster.col_id"), ReadOnly = true, FillWeight = 13 });
            _gridRoster.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = Loc.T("ui.roster.col_name"), ReadOnly = true, FillWeight = 24 });
            _gridRoster.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = Loc.T("ui.roster.col_status"), ReadOnly = true, FillWeight = 17 });
            _gridRoster.Columns.Add(new DataGridViewTextBoxColumn { Name = "Crew", HeaderText = Loc.T("ui.roster.col_crew"), ReadOnly = true, FillWeight = 10 });
            _gridRoster.Columns.Add(new DataGridViewTextBoxColumn { Name = "Vet", HeaderText = Loc.T("ui.roster.col_vet"), ReadOnly = true, FillWeight = 10 });
            _gridRoster.Columns.Add(new DataGridViewTextBoxColumn { Name = "Kills", HeaderText = Loc.T("ui.roster.col_kills"), ReadOnly = true, FillWeight = 9 });
            _gridRoster.Columns.Add(new DataGridViewTextBoxColumn { Name = "Cost", HeaderText = "CP", ReadOnly = true, FillWeight = 9 });

            grpRoster.Controls.Add(_gridRoster);
            grpRoster.Controls.Add(rosterTools);
            _gridRoster.BringToFront();

            Controls.Add(grpRoster);
            Controls.Add(grpShop);
            Controls.Add(rightCol);
            grpRoster.BringToFront();
        }

        public void Bind(CampaignState state, CampaignEngine engine, UnitCatalog catalog, int usedCp, int capCp, int usedUnits, int capUnits)
        {
            _state = state;
            _engine = engine;
            _catalog = catalog;
            RefreshShopList();
            RefreshRosterGrid(usedCp, capCp, usedUnits, capUnits);
            RefreshSupportsList();
        }

        public void UpdateDeployCapMeter(int usedCp, int capCp, int usedUnits, int capUnits)
        {
            _lblRosterCap.Text = Loc.F("ui.roster.cap_meter", usedCp, capCp, usedUnits, capUnits);
            _prgDeployPts.Maximum = Math.Max(1, capCp);
            _prgDeployPts.Value = Math.Min(capCp, Math.Max(0, usedCp));
        }

        public void UpdateSingleUnitRow(RosterUnit target)
        {
            if (target == null) return;
            _suppressEvents = true;
            try
            {
                foreach (DataGridViewRow row in _gridRoster.Rows)
                {
                    if (row.Tag == target)
                    {
                        FillRosterRow(row, target);
                        break;
                    }
                }
            }
            finally
            {
                _suppressEvents = false;
            }
        }

        private static void EnableDoubleBuffer(Control ctrl)
        {
            try
            {
                System.Reflection.PropertyInfo pi = typeof(Control).GetProperty(
                    "DoubleBuffered",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (pi != null) pi.SetValue(ctrl, true, null);
            }
            catch { }
        }

        private void RefreshShopList()
        {
            ShopItem prevSel = _lstShop.SelectedItem as ShopItem;
            string prevKey = prevSel != null ? prevSel.SelectionKey : null;
            int prevTop = _lstShop.TopIndex;

            _lstShop.BeginUpdate();
            try
            {
                _lstShop.Items.Clear();
                if (_state == null || _engine == null) return;
                ShopFilterItem filterItem = _cmbShopFilter.SelectedItem as ShopFilterItem;
                string filter = filterItem != null ? filterItem.Code : string.Empty;
                bool isAll = string.IsNullOrEmpty(filter);

                int restoreIdx = -1;
                List<ShopItem> shopItems = new List<ShopItem>();
                foreach (TechNodeDef n in _engine.PlayerFaction.TechTree)
                {
                    if (!string.Equals(n.NodeKind, "Unit", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!_engine.IsTechUnlocked(_state, n.Id)) continue;
                    foreach (TechUnitUnlockDef ud in n.GetEffectiveUnits())
                    {
                        if (!isAll)
                        {
                            UnitCatalogEntry uInfo = _catalog != null ? _catalog.Find(ud.UnitFullName) : null;
                            if (uInfo == null || !string.Equals(uInfo.Classification, filter, StringComparison.OrdinalIgnoreCase))
                                continue;
                        }
                        int rpCost = ud.MpCost > 0 ? ud.MpCost : n.MpCost;
                        int mpCost = _engine.GetRecruitManpowerCost(n, ud);
                        string disp = Loc.TechUnitDisplayName(n, ud, _catalog);
                        shopItems.Add(new ShopItem(n, ud, rpCost, mpCost, disp));
                    }
                }
                shopItems.Sort(delegate(ShopItem a, ShopItem b)
                {
                    int oa = CampaignEngine.GetUnitEntryCategorySortOrder(a.Node, a.UnitEntry, _catalog);
                    int ob = CampaignEngine.GetUnitEntryCategorySortOrder(b.Node, b.UnitEntry, _catalog);
                    if (oa != ob) return oa.CompareTo(ob);
                    int costCmp = a.RpCost.CompareTo(b.RpCost);
                    if (costCmp != 0) return costCmp;
                    return string.Compare(a.DisplayName ?? string.Empty, b.DisplayName ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                });
                foreach (ShopItem si in shopItems)
                {
                    int addedIdx = _lstShop.Items.Add(si);
                    if (prevKey != null && string.Equals(si.SelectionKey, prevKey, StringComparison.OrdinalIgnoreCase))
                        restoreIdx = addedIdx;
                }
                if (restoreIdx >= 0) _lstShop.SelectedIndex = restoreIdx;
                if (prevTop >= 0 && prevTop < _lstShop.Items.Count) _lstShop.TopIndex = prevTop;
            }
            finally
            {
                _lstShop.EndUpdate();
            }
        }

        private void RefreshRosterGrid(int usedCp, int capCp, int usedUnits, int capUnits)
        {
            int prevFirstRow = -1;
            int prevHScroll = _gridRoster.HorizontalScrollingOffset;
            try
            {
                if (_gridRoster.RowCount > 0)
                    prevFirstRow = _gridRoster.FirstDisplayedScrollingRowIndex;
            }
            catch { }
            RosterUnit prevSel = SelectedUnit;
            string prevSelId = prevSel != null ? prevSel.Id : null;

            _suppressEvents = true;
            _gridRoster.SuspendLayout();
            try
            {
                List<RosterUnit> ordered = new List<RosterUnit>();
                if (_state != null && _state.Roster != null)
                {
                    ordered.AddRange(_state.Roster);
                    ordered.Sort(CompareUnitsByTypeThenId);
                }

                // In-place fast path when the sorted roster list (IDs & count) hasn't changed!
                bool sameList = _gridRoster.Rows.Count == ordered.Count;
                if (sameList)
                {
                    for (int i = 0; i < ordered.Count; i++)
                    {
                        RosterUnit rowUnit = _gridRoster.Rows[i].Tag as RosterUnit;
                        if (rowUnit == null || !string.Equals(rowUnit.Id, ordered[i].Id, StringComparison.OrdinalIgnoreCase))
                        {
                            sameList = false;
                            break;
                        }
                    }
                }

                if (sameList)
                {
                    for (int i = 0; i < ordered.Count; i++)
                    {
                        DataGridViewRow row = _gridRoster.Rows[i];
                        row.Tag = ordered[i];
                        FillRosterRow(row, ordered[i]);
                    }
                }
                else
                {
                    _gridRoster.Rows.Clear();
                    int restoreSelIdx = -1;
                    foreach (RosterUnit u in ordered)
                    {
                        int idx = _gridRoster.Rows.Add();
                        DataGridViewRow row = _gridRoster.Rows[idx];
                        row.Tag = u;
                        FillRosterRow(row, u);
                        if (prevSelId != null && string.Equals(u.Id, prevSelId, StringComparison.OrdinalIgnoreCase))
                            restoreSelIdx = idx;
                    }

                    if (restoreSelIdx >= 0 && restoreSelIdx < _gridRoster.Rows.Count)
                    {
                        _gridRoster.ClearSelection();
                        _gridRoster.Rows[restoreSelIdx].Selected = true;
                        _gridRoster.CurrentCell = _gridRoster.Rows[restoreSelIdx].Cells[0];
                    }
                    if (prevFirstRow >= 0 && _gridRoster.Rows.Count > 0)
                    {
                        int clamped = Math.Min(prevFirstRow, _gridRoster.Rows.Count - 1);
                        try { _gridRoster.FirstDisplayedScrollingRowIndex = clamped; } catch { }
                    }
                    try { _gridRoster.HorizontalScrollingOffset = prevHScroll; } catch { }
                }
            }
            finally
            {
                _gridRoster.ResumeLayout();
                _suppressEvents = false;
            }

            UpdateDeployCapMeter(usedCp, capCp, usedUnits, capUnits);
        }

        private static int CompareUnitsByTypeThenId(RosterUnit a, RosterUnit b)
        {
            if (ReferenceEquals(a, b)) return 0;
            if (a == null) return 1;
            if (b == null) return -1;

            int oa = CampaignEngine.GetUnitTypeSortOrder(a.Classification);
            int ob = CampaignEngine.GetUnitTypeSortOrder(b.Classification);
            if (oa != ob) return oa.CompareTo(ob);

            int clsCmp = string.Compare(a.Classification ?? string.Empty, b.Classification ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            if (clsCmp != 0) return clsCmp;

            int na = ExtractTrailingNumber(a.Id);
            int nb = ExtractTrailingNumber(b.Id);
            if (na >= 0 && nb >= 0 && na != nb) return na.CompareTo(nb);

            return string.Compare(a.Id ?? string.Empty, b.Id ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        private static int ExtractTrailingNumber(string id)
        {
            if (string.IsNullOrEmpty(id)) return -1;
            int end = id.Length - 1;
            while (end >= 0 && !char.IsDigit(id[end])) end--;
            if (end < 0) return -1;
            int start = end;
            while (start > 0 && char.IsDigit(id[start - 1])) start--;
            int val;
            return int.TryParse(id.Substring(start, end - start + 1), out val) ? val : -1;
        }

        private void FillRosterRow(DataGridViewRow row, RosterUnit u)
        {
            string statusText = Loc.T("common.status.active");
            int dmgPct = 0;
            if (u.Status == "Damaged")
            {
                dmgPct = _engine != null ? _engine.GetRepairPercent(u) : (u.DamageRepairPct > 0 ? u.DamageRepairPct : 25);
                int rpCost = _engine != null ? _engine.GetRepairApCost(u) : 0;
                if (u.BrokenParts != null && u.BrokenParts.Count > 0)
                    statusText = Loc.F("ui.roster.status_parts", u.BrokenParts.Count, dmgPct, rpCost);
                else
                    statusText = rpCost > 0
                        ? Loc.F("ui.roster.status_sev_ap", dmgPct, rpCost)
                        : Loc.F("ui.roster.status_sev_need", dmgPct);
            }

            int unitCp = _engine != null ? _engine.GetUnitCpCost(u) : 2;
            row.Cells["Deploy"].Value = u.Deployed && u.Status == "Active";
            row.Cells["Id"].Value = u.Id;
            row.Cells["Name"].Value = Loc.LocalizedDisplayName(u.DisplayName);
            if (BattleResultSync.IsVehicleUnit(u.Classification, u.FullName))
            {
                row.Cells["Name"].ToolTipText = !string.IsNullOrEmpty(u.TacticalNumber)
                    ? Loc.F("ui.roster.veh_number_tooltip", u.TacticalNumber)
                    : Loc.T("ui.roster.veh_number_unset_tooltip");
            }
            else
            {
                row.Cells["Name"].ToolTipText = string.Empty;
            }
            row.Cells["Status"].Value = statusText;
            row.Cells["Crew"].Value = string.Format("{0}/{1}", u.CurrentCrew, u.MaxCrew);
            if (_engine != null && u.CurrentCrew < u.MaxCrew)
            {
                int refRp = _engine.GetReinforceMpCost(u);
                int refMp = _engine.GetReinforceManpowerCost(u);
                row.Cells["Crew"].ToolTipText = Loc.F("ui.roster.crew_refill_tooltip", refRp, refMp);
            }
            else
            {
                row.Cells["Crew"].ToolTipText = string.Empty;
            }
            row.Cells["Vet"].Value = u.VeteranLabelZh;
            row.Cells["Kills"].Value = u.Kills;
            row.Cells["Cost"].Value = unitCp;
            row.Cells["Cost"].ToolTipText = Loc.F("ui.roster.cost_tooltip", unitCp, u.BaseCost);

            if (u.Status == "Damaged")
            {
                int rpCost = _engine != null ? _engine.GetRepairApCost(u) : 0;
                row.DefaultCellStyle.BackColor = dmgPct >= 45
                    ? Color.FromArgb(255, 222, 222)
                    : Color.FromArgb(255, 238, 218);
                row.Cells["Status"].ToolTipText = !string.IsNullOrEmpty(u.DamageSummary)
                    ? Loc.F("ui.roster.repair_price_tooltip", dmgPct, rpCost, u.DamageSummary)
                    : Loc.T("ui.roster.repair_tooltip");
            }
            else if (u.IsCaptured)
            {
                row.DefaultCellStyle.BackColor = Color.FromArgb(236, 246, 255);
                row.Cells["Status"].ToolTipText = string.Empty;
            }
            else if (u.CurrentCrew < u.MaxCrew)
            {
                row.DefaultCellStyle.BackColor = UiTheme.RowLightYellow;
                row.Cells["Status"].ToolTipText = string.Empty;
            }
            else
            {
                row.DefaultCellStyle.BackColor = Color.White;
                row.Cells["Status"].ToolTipText = string.Empty;
            }
        }

        private void RefreshSupportsList()
        {
            int prevIdx = _lstSupports.SelectedIndex;
            _lstSupports.BeginUpdate();
            try
            {
                _lstSupports.Items.Clear();
                if (_state == null) return;
                foreach (SupportSlot s in _state.Supports)
                    _lstSupports.Items.Add(new SupportListItem(s));
                if (prevIdx >= 0 && prevIdx < _lstSupports.Items.Count)
                    _lstSupports.SelectedIndex = prevIdx;
                _btnLoadSupport.Enabled = _state.Supports.Count > 0;
            }
            finally
            {
                _lstSupports.EndUpdate();
            }
        }

        private void RaiseBuyUnit(object sender, EventArgs e)
        {
            ShopItem item = _lstShop.SelectedItem as ShopItem;
            if (item != null && BuyUnitRequested != null)
                BuyUnitRequested(this, new TechNodeEventArgs(item.Node, item.UnitEntry));
        }

        private void RaiseLoadSupport(object sender, EventArgs e)
        {
            SupportListItem item = _lstSupports.SelectedItem as SupportListItem;
            if (item != null && LoadSupportRequested != null)
                LoadSupportRequested(this, new SupportSlotEventArgs(item.Slot));
        }

        private void OnRosterCellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (_suppressEvents || e.RowIndex < 0 || e.ColumnIndex != 0) return;
            RosterUnit u = _gridRoster.Rows[e.RowIndex].Tag as RosterUnit;
            if (u == null) return;
            bool want = _gridRoster.Rows[e.RowIndex].Cells[0].Value is bool && (bool)_gridRoster.Rows[e.RowIndex].Cells[0].Value;
            if (DeployToggled != null)
                DeployToggled(this, new RosterDeployToggleEventArgs(u, want));
        }

        private sealed class ShopFilterItem
        {
            public readonly string Code;
            public readonly string Label;
            public ShopFilterItem(string code, string label) { Code = code; Label = label; }
            public override string ToString() { return Label; }
        }

        private sealed class ShopItem
        {
            public readonly TechNodeDef Node;
            public readonly TechUnitUnlockDef UnitEntry;
            public readonly int RpCost;
            public readonly int MpCost;
            public readonly string DisplayName;
            public string SelectionKey
            {
                get { return (Node != null ? Node.Id : "") + "|" + (UnitEntry != null ? UnitEntry.UnitFullName : ""); }
            }
            public ShopItem(TechNodeDef node, TechUnitUnlockDef unitEntry, int rpCost, int mpCost, string displayName)
            {
                Node = node;
                UnitEntry = unitEntry;
                RpCost = rpCost;
                MpCost = mpCost;
                DisplayName = displayName;
            }
            public override string ToString()
            {
                return string.Format("[{0} RP · {1} MP] {2}", RpCost, MpCost, DisplayName);
            }
        }

        private sealed class SupportListItem
        {
            public readonly SupportSlot Slot;
            public SupportListItem(SupportSlot slot) { Slot = slot; }
            public override string ToString()
            {
                return Loc.F("ui.roster.sup_item", Slot.DisplayName, Slot.Charges, Slot.MaxCharges, Slot.ApPerCharge);
            }
        }
    }
}
