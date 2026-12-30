using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using ToWRearmedEditor;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Visual DAG Tech Tree Editor on a unified category-free auto-sizing grid.
    /// Supports drag-and-drop repositioning (X/Y), click-to-link prerequisite arrows,
    /// quick unit/support insertion, Cost sync, validation, backup, and atomic JSON save.
    /// </summary>
    public sealed class TechTreeEditorForm : Form
    {
        private readonly string _gameRoot;
        private readonly string _appRoot;
        private readonly string _dataRoot;
        private readonly BackupManager _backups;
        private readonly UnitCatalog _catalog;
        private readonly SupportPresetCatalog _supportCatalog;

        private FactionConfig _faction;
        private TechNodeDef _selected;
        private bool _dirty;
        private bool _suppressInspector;

        public bool AnySavedChanges { get; private set; }

        // Top toolbar
        private readonly ComboBox _cmbFaction = new ComboBox();
        private readonly CheckBox _chkLinkMode = new CheckBox();
        private readonly Label _lblHint = new Label();

        // Canvas
        private readonly EditableTechCanvas _canvas = new EditableTechCanvas();

        // Right Inspector
        private readonly TextBox _txtId = new TextBox();
        private readonly TextBox _txtNameZh = new TextBox();
        private readonly NumericUpDown _numTier = new NumericUpDown();
        private readonly NumericUpDown _numRow = new NumericUpDown();
        private readonly ComboBox _cmbKind = new ComboBox();
        private readonly NumericUpDown _numRp = new NumericUpDown();
        private readonly NumericUpDown _numMp = new NumericUpDown();
        private readonly NumericUpDown _numAp = new NumericUpDown();
        private readonly NumericUpDown _numCmdPts = new NumericUpDown();
        private readonly NumericUpDown _numCmdUnits = new NumericUpDown();
        private readonly TextBox _txtUnitPath = new TextBox();
        private readonly Button _btnPickUnit = new Button();
        private readonly TextBox _txtSupportPreset = new TextBox();
        private readonly Button _btnPickSupport = new Button();
        private readonly CheckBox _chkStarter = new CheckBox();
        private readonly TextBox _txtDesc = new TextBox();
        private readonly CheckedListBox _chkPrereqs = new CheckedListBox();
        private readonly Label _lblStatus = new Label();

        public TechTreeEditorForm(string gameRoot, string appRoot, string initialFactionId, UnitCatalog existingCatalog)
        {
            _gameRoot = gameRoot;
            _appRoot = appRoot;
            _dataRoot = Path.Combine(appRoot, "Data");
            string userDataRoot = AppEnvironment.ResolveUserDataRoot(appRoot);
            _backups = new BackupManager(Path.Combine(userDataRoot, "backups"));
            _catalog = existingCatalog ?? UnitCatalog.Load(gameRoot, string.Empty);
            _supportCatalog = SupportPresetCatalog.Load(new ModWorkspace(gameRoot, string.Empty));

            FactionData.EnsureDefaultDataFiles(_dataRoot);

            Text = Loc.T("ui.tech_editor.title");
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(1340, 820);
            MinimumSize = new Size(1100, 680);
            Font = UiTheme.CreateFont(9f);

            BuildUi();
            LoadFactionCombo(initialFactionId);
            FormClosing += OnEditorClosing;
        }

        private void BuildUi()
        {
            // Top Toolbar
            Panel top = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Color.FromArgb(30, 36, 44) };

            Label lblF = new Label { Text = Loc.T("ui.tech_editor.lbl_faction"), ForeColor = Color.Gainsboro, AutoSize = true, Left = 12, Top = 18 };
            _cmbFaction.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbFaction.SetBounds(56, 14, 110, 24);
            _cmbFaction.SelectedIndexChanged += OnFactionChanged;

            Button btnAddUnit = MakeTopBtn(Loc.T("ui.tech_editor.btn_add_unit"), 180, 12, 98, Color.FromArgb(46, 125, 82));
            btnAddUnit.Click += OnQuickAddUnit;

            Button btnAddSup = MakeTopBtn(Loc.T("ui.tech_editor.btn_add_sup"), 284, 12, 98, Color.FromArgb(44, 102, 168));
            btnAddSup.Click += OnQuickAddSupport;

            Button btnAddCmd = MakeTopBtn(Loc.T("ui.tech_editor.btn_add_cmd"), 388, 12, 98, Color.FromArgb(120, 84, 164));
            btnAddCmd.Click += OnQuickAddCommand;

            Button btnDup = MakeTopBtn(Loc.T("ui.tech_editor.btn_dup"), 494, 12, 58, Color.FromArgb(72, 86, 106));
            btnDup.Click += OnDuplicateSelected;

            Button btnDel = MakeTopBtn(Loc.T("ui.tech_editor.btn_del"), 558, 12, 58, Color.FromArgb(152, 62, 58));
            btnDel.Click += OnDeleteSelected;

            _chkLinkMode.Text = Loc.T("ui.tech_editor.chk_link");
            _chkLinkMode.Appearance = Appearance.Button;
            _chkLinkMode.TextAlign = ContentAlignment.MiddleCenter;
            _chkLinkMode.SetBounds(626, 12, 186, 30);
            _chkLinkMode.BackColor = Color.FromArgb(56, 66, 82);
            _chkLinkMode.ForeColor = Color.White;
            _chkLinkMode.FlatStyle = FlatStyle.Flat;
            _chkLinkMode.CheckedChanged += delegate
            {
                _canvas.LinkMode = _chkLinkMode.Checked;
                _chkLinkMode.BackColor = _chkLinkMode.Checked ? Color.FromArgb(204, 138, 22) : Color.FromArgb(56, 66, 82);
                _lblHint.Text = Loc.T(_chkLinkMode.Checked ? "ui.tech_editor.hint_link" : "ui.tech_editor.hint_grid");
            };

            Button btnValidate = MakeTopBtn(Loc.T("ui.tech_editor.btn_validate"), 826, 12, 68, Color.FromArgb(72, 86, 106));
            btnValidate.Click += OnValidateOnly;

            Button btnSyncCost = MakeTopBtn(Loc.T("ui.tech_editor.btn_sync_cost"), 900, 12, 74, Color.FromArgb(56, 114, 122));
            btnSyncCost.Click += OnSyncGameCosts;

            Button btnReset = MakeTopBtn(Loc.T("ui.tech_editor.btn_reset"), 980, 12, 76, Color.FromArgb(128, 72, 52));
            btnReset.Click += OnResetDefault;

            Button btnSave = MakeTopBtn(Loc.T("ui.tech_editor.btn_save"), 1062, 12, 134, Color.FromArgb(36, 136, 84));
            btnSave.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            btnSave.Click += OnSaveFaction;

            top.Controls.AddRange(new Control[]
            {
                lblF, _cmbFaction, btnAddUnit, btnAddSup, btnAddCmd, btnDup, btnDel,
                _chkLinkMode, btnValidate, btnSyncCost, btnReset, btnSave
            });

            // Status bar
            Panel bot = new Panel { Dock = DockStyle.Bottom, Height = 28, BackColor = Color.FromArgb(236, 240, 246) };
            _lblHint.SetBounds(10, 5, 680, 18);
            _lblHint.Text = Loc.T("ui.tech_editor.hint_grid");
            _lblStatus.SetBounds(700, 5, 620, 18);
            _lblStatus.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _lblStatus.TextAlign = ContentAlignment.MiddleRight;
            _lblStatus.Text = Loc.F("ui.tech_editor.status_catalog", (_catalog != null ? _catalog.AllUnits.Count : 0));
            bot.Controls.Add(_lblHint);
            bot.Controls.Add(_lblStatus);

            // Right Inspector panel
            Panel inspectorHost = new Panel
            {
                Dock = DockStyle.Right,
                Width = 370,
                AutoScroll = true,
                Padding = new Padding(10),
                BackColor = Color.FromArgb(245, 247, 250),
                BorderStyle = BorderStyle.FixedSingle
            };
            BuildInspector(inspectorHost);

            // Canvas
            _canvas.Dock = DockStyle.Fill;
            _canvas.NodeSelected += delegate(object s, TechNodeEventArgs e) { SelectNode(e.Node); };
            _canvas.NodeMoved += delegate(object s, TechNodeEventArgs e)
            {
                MarkDirty(Loc.F("ui.tech_editor.status_moved", e.Node.NameZh, e.Node.Tier, e.Node.Row));
                BindInspector(e.Node);
            };
            _canvas.PrereqToggled += delegate(object s, PrereqToggleEventArgs e)
            {
                string act = Loc.T(e.Added ? "ui.tech_editor.status_link_added" : "ui.tech_editor.status_link_removed");
                MarkDirty(act + e.Source.NameZh + " → " + e.Target.NameZh);
                if (_selected != null && string.Equals(_selected.Id, e.Target.Id, StringComparison.OrdinalIgnoreCase))
                    BindInspector(_selected);
            };

            Controls.Add(_canvas);
            Controls.Add(inspectorHost);
            Controls.Add(top);
            Controls.Add(bot);
            _canvas.BringToFront();
        }

        private void BuildInspector(Panel host)
        {
            int y = 10;
            Label hdr = new Label { Text = Loc.T("ui.tech_editor.hdr_props"), Left = 10, Top = y, AutoSize = true, Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold) };
            host.Controls.Add(hdr);
            y += 30;

            AddRowLabel(host, Loc.T("ui.tech_editor.lbl_id"), 10, y);
            _txtId.SetBounds(96, y - 3, 244, 24);
            _txtId.Leave += OnIdEdited;
            host.Controls.Add(_txtId);
            y += 32;

            AddRowLabel(host, Loc.T("ui.tech_editor.lbl_name"), 10, y);
            _txtNameZh.SetBounds(96, y - 3, 244, 24);
            _txtNameZh.TextChanged += OnInspectorFieldChanged;
            host.Controls.Add(_txtNameZh);
            y += 32;

            AddRowLabel(host, Loc.T("ui.tech_editor.lbl_tier"), 10, y);
            _numTier.Minimum = 1; _numTier.Maximum = 99;
            _numTier.SetBounds(96, y - 3, 72, 24);
            _numTier.ValueChanged += OnInspectorFieldChanged;
            host.Controls.Add(_numTier);

            AddRowLabel(host, Loc.T("ui.tech_editor.lbl_row"), 180, y);
            _numRow.Minimum = 0; _numRow.Maximum = 99;
            _numRow.SetBounds(256, y - 3, 84, 24);
            _numRow.ValueChanged += OnInspectorFieldChanged;
            host.Controls.Add(_numRow);
            y += 32;

            AddRowLabel(host, Loc.T("ui.tech_editor.lbl_kind"), 10, y);
            _cmbKind.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbKind.SetBounds(96, y - 3, 244, 24);
            _cmbKind.Items.AddRange(new object[] { "Unit", "Support", "CommandCap" });
            _cmbKind.SelectedIndexChanged += OnInspectorFieldChanged;
            host.Controls.Add(_cmbKind);
            y += 32;

            AddRowLabel(host, "TP / RP：", 10, y);
            _numRp.Minimum = 0; _numRp.Maximum = 999;
            _numRp.SetBounds(96, y - 3, 72, 24);
            _numRp.ValueChanged += OnInspectorFieldChanged;
            host.Controls.Add(_numRp);

            _numMp.Minimum = 0; _numMp.Maximum = 9999; _numMp.Increment = 10;
            _numMp.SetBounds(176, y - 3, 82, 24);
            _numMp.ValueChanged += OnInspectorFieldChanged;
            host.Controls.Add(_numMp);

            _numAp.Minimum = 0; _numAp.Maximum = 999; _numAp.Increment = 5;
            _numAp.SetBounds(266, y - 3, 74, 24);
            _numAp.ValueChanged += OnInspectorFieldChanged;
            host.Controls.Add(_numAp);
            Label lblCostTip = new Label { Text = Loc.T("ui.tech_editor.tip_cost"), Left = 96, Top = y + 21, AutoSize = true, ForeColor = Color.DimGray, Font = new Font("Microsoft YaHei UI", 7.8f) };
            host.Controls.Add(lblCostTip);
            y += 40;

            AddRowLabel(host, Loc.T("ui.tech_editor.lbl_cmd_bonus"), 10, y);
            _numCmdPts.Minimum = 0; _numCmdPts.Maximum = 5000; _numCmdPts.Increment = 100;
            _numCmdPts.SetBounds(96, y - 3, 118, 24);
            _numCmdPts.ValueChanged += OnInspectorFieldChanged;
            host.Controls.Add(_numCmdPts);

            _numCmdUnits.Minimum = 0; _numCmdUnits.Maximum = 30;
            _numCmdUnits.SetBounds(222, y - 3, 118, 24);
            _numCmdUnits.ValueChanged += OnInspectorFieldChanged;
            host.Controls.Add(_numCmdUnits);
            Label lblCmdTip = new Label { Text = Loc.T("ui.tech_editor.tip_cmd"), Left = 96, Top = y + 21, AutoSize = true, ForeColor = Color.DimGray, Font = new Font("Microsoft YaHei UI", 7.8f) };
            host.Controls.Add(lblCmdTip);
            y += 40;

            AddRowLabel(host, Loc.T("ui.tech_editor.lbl_unit_path"), 10, y);
            _txtUnitPath.SetBounds(96, y - 3, 178, 24);
            _txtUnitPath.TextChanged += OnInspectorFieldChanged;
            host.Controls.Add(_txtUnitPath);
            _btnPickUnit.Text = Loc.T("ui.tech_editor.btn_browse");
            _btnPickUnit.SetBounds(280, y - 4, 60, 26);
            _btnPickUnit.Click += OnBrowseUnitForSelected;
            host.Controls.Add(_btnPickUnit);
            y += 32;

            AddRowLabel(host, Loc.T("ui.tech_editor.lbl_sup_preset"), 10, y);
            _txtSupportPreset.SetBounds(96, y - 3, 178, 24);
            _txtSupportPreset.TextChanged += OnInspectorFieldChanged;
            host.Controls.Add(_txtSupportPreset);
            _btnPickSupport.Text = Loc.T("ui.tech_editor.btn_browse");
            _btnPickSupport.SetBounds(280, y - 4, 60, 26);
            _btnPickSupport.Click += OnBrowseSupportForSelected;
            host.Controls.Add(_btnPickSupport);
            y += 30;

            _chkStarter.Text = Loc.T("ui.tech_editor.chk_starter");
            _chkStarter.AutoSize = true;
            _chkStarter.SetBounds(96, y, 250, 22);
            _chkStarter.CheckedChanged += OnStarterToggled;
            host.Controls.Add(_chkStarter);
            y += 28;

            AddRowLabel(host, Loc.T("ui.tech_editor.lbl_desc"), 10, y);
            _txtDesc.Multiline = true;
            _txtDesc.SetBounds(96, y - 2, 244, 54);
            _txtDesc.TextChanged += OnInspectorFieldChanged;
            host.Controls.Add(_txtDesc);
            y += 64;

            Label lblPre = new Label { Text = Loc.T("ui.tech_editor.lbl_prereqs"), Left = 10, Top = y, AutoSize = true, Font = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold) };
            host.Controls.Add(lblPre);
            y += 22;

            _chkPrereqs.SetBounds(10, y, 330, 210);
            _chkPrereqs.CheckOnClick = true;
            _chkPrereqs.ItemCheck += OnPrereqItemCheck;
            host.Controls.Add(_chkPrereqs);
            y += 220;

            Label lblTipBottom = new Label
            {
                Text = Loc.T("ui.tech_editor.save_tip"),
                Left = 10, Top = y, Width = 330, Height = 38, ForeColor = Color.DimGray, Font = new Font("Microsoft YaHei UI", 8f)
            };
            host.Controls.Add(lblTipBottom);
        }

        private static Button MakeTopBtn(string text, int x, int y, int w, Color bg)
        {
            return new Button
            {
                Text = text,
                Left = x,
                Top = y,
                Width = w,
                Height = 30,
                BackColor = bg,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
        }

        private static void AddRowLabel(Panel host, string text, int x, int y)
        {
            host.Controls.Add(new Label { Text = text, AutoSize = true, Left = x, Top = y });
        }

        private void LoadFactionCombo(string initialId)
        {
            _cmbFaction.Items.Clear();
            List<string> ids = FactionData.ListFactionIds(_dataRoot);
            int sel = 0;
            for (int i = 0; i < ids.Count; i++)
            {
                _cmbFaction.Items.Add(ids[i]);
                if (!string.IsNullOrEmpty(initialId) && string.Equals(ids[i], initialId, StringComparison.OrdinalIgnoreCase))
                    sel = i;
            }
            if (_cmbFaction.Items.Count > 0) _cmbFaction.SelectedIndex = sel;
        }

        private void OnFactionChanged(object sender, EventArgs e)
        {
            if (_dirty)
            {
                DialogResult r = MessageBox.Show(this, Loc.T("ui.tech_editor.unsaved_switch"), Loc.T("ui.tech_editor.unsaved_title"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes) return;
            }
            string fid = _cmbFaction.SelectedItem as string;
            if (string.IsNullOrEmpty(fid)) return;
            _faction = FactionData.LoadFaction(_dataRoot, fid);
            FactionData.SyncCostsFromCatalog(_faction, _catalog);
            _dirty = false;
            _selected = _faction.TechTree.Count > 0 ? _faction.TechTree[0] : null;
            _canvas.Bind(_faction, _selected);
            BindInspector(_selected);
            _lblStatus.Text = Loc.F("ui.tech_editor.status_loaded", _faction.Id, _faction.TechTree.Count);
        }

        private void SelectNode(TechNodeDef node)
        {
            _selected = node;
            BindInspector(node);
        }

        private void BindInspector(TechNodeDef n)
        {
            _suppressInspector = true;
            bool has = n != null;
            _txtId.Enabled = has;
            _txtNameZh.Enabled = has;
            _numTier.Enabled = has;
            _numRow.Enabled = has;
            _cmbKind.Enabled = has;
            _numRp.Enabled = has;
            _numMp.Enabled = has;
            _numAp.Enabled = has;
            _numCmdPts.Enabled = has;
            _numCmdUnits.Enabled = has;
            _txtUnitPath.Enabled = has;
            _btnPickUnit.Enabled = has;
            _txtSupportPreset.Enabled = has;
            _btnPickSupport.Enabled = has;
            _chkStarter.Enabled = has;
            _txtDesc.Enabled = has;
            _chkPrereqs.Enabled = has;

            if (!has)
            {
                _txtId.Text = "";
                _txtNameZh.Text = "";
                _txtUnitPath.Text = "";
                _txtSupportPreset.Text = "";
                _txtDesc.Text = "";
                _chkPrereqs.Items.Clear();
                _suppressInspector = false;
                return;
            }

            _txtId.Text = n.Id ?? "";
            _txtNameZh.Text = n.NameZh ?? "";
            _numTier.Value = Math.Max(1, Math.Min(99, n.Tier));
            _numRow.Value = Math.Max(0, Math.Min(99, n.Row));
            SetComboText(_cmbKind, n.NodeKind, "Unit");
            _numRp.Value = Math.Max(0, Math.Min(999, n.RpCost));
            _numMp.Value = Math.Max(0, Math.Min(9999, n.MpCost));
            _numAp.Value = Math.Max(0, Math.Min(999, n.ApCost));
            _numCmdPts.Value = Math.Max(0, Math.Min(5000, n.CommandCapBonus));
            _numCmdUnits.Value = Math.Max(0, Math.Min(30, n.CommandUnitsBonus));
            _txtUnitPath.Text = n.UnitFullName ?? "";
            _txtSupportPreset.Text = n.SupportPreset ?? "";
            _txtDesc.Text = n.Description ?? "";
            _chkStarter.Checked = _faction.StarterTechIds.Contains(n.Id);

            _chkPrereqs.Items.Clear();
            List<TechNodeDef> sortedOthers = new List<TechNodeDef>();
            foreach (TechNodeDef other in _faction.TechTree)
            {
                if (string.Equals(other.Id, n.Id, StringComparison.OrdinalIgnoreCase)) continue;
                sortedOthers.Add(other);
            }
            sortedOthers.Sort(delegate(TechNodeDef a, TechNodeDef b)
            {
                int oa = CampaignEngine.GetNodeCategorySortOrder(a, _catalog);
                int ob = CampaignEngine.GetNodeCategorySortOrder(b, _catalog);
                if (oa != ob) return oa.CompareTo(ob);
                int tc = a.Tier.CompareTo(b.Tier);
                if (tc != 0) return tc;
                int rc = a.Row.CompareTo(b.Row);
                if (rc != 0) return rc;
                return string.Compare(a.NameZh ?? string.Empty, b.NameZh ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            });
            foreach (TechNodeDef other in sortedOthers)
            {
                bool isPre = n.Prerequisites != null && n.Prerequisites.Contains(other.Id);
                _chkPrereqs.Items.Add(new NodeRefItem(other), isPre);
            }

            _suppressInspector = false;
        }

        private void OnInspectorFieldChanged(object sender, EventArgs e)
        {
            if (_suppressInspector || _selected == null) return;
            _selected.NameZh = _txtNameZh.Text.Trim();
            _selected.Line = string.Empty;
            _selected.Tier = (int)_numTier.Value;
            _selected.Row = (int)_numRow.Value;
            _selected.NodeKind = _cmbKind.SelectedItem as string ?? "Unit";
            _selected.RpCost = (int)_numRp.Value;
            _selected.MpCost = (int)_numMp.Value;
            _selected.ApCost = (int)_numAp.Value;
            _selected.CommandCapBonus = (int)_numCmdPts.Value;
            _selected.CommandUnitsBonus = (int)_numCmdUnits.Value;
            _selected.UnitFullName = _txtUnitPath.Text.Trim().ToLowerInvariant();
            _selected.SupportPreset = _txtSupportPreset.Text.Trim();
            _selected.Description = _txtDesc.Text.Trim();

            _canvas.Bind(_faction, _selected);
            MarkDirty(Loc.F("ui.tech_editor.status_modified", _selected.NameZh));
        }

        private void OnIdEdited(object sender, EventArgs e)
        {
            if (_suppressInspector || _selected == null) return;
            string newId = _txtId.Text.Trim();
            string oldId = _selected.Id;
            if (newId.Length == 0 || string.Equals(newId, oldId, StringComparison.Ordinal))
            {
                _txtId.Text = oldId;
                return;
            }
            foreach (TechNodeDef other in _faction.TechTree)
            {
                if (other != _selected && string.Equals(other.Id, newId, StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(this, Loc.F("ui.tech_editor.id_conflict", newId), Loc.T("ui.tech_editor.conflict_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    _txtId.Text = oldId;
                    return;
                }
            }
            _selected.Id = newId;
            foreach (TechNodeDef other in _faction.TechTree)
            {
                if (other.Prerequisites == null) continue;
                for (int i = 0; i < other.Prerequisites.Count; i++)
                {
                    if (string.Equals(other.Prerequisites[i], oldId, StringComparison.OrdinalIgnoreCase))
                        other.Prerequisites[i] = newId;
                }
            }
            for (int i = 0; i < _faction.StarterTechIds.Count; i++)
            {
                if (string.Equals(_faction.StarterTechIds[i], oldId, StringComparison.OrdinalIgnoreCase))
                    _faction.StarterTechIds[i] = newId;
            }
            _canvas.Bind(_faction, _selected);
            MarkDirty(Loc.F("ui.tech_editor.status_renamed", oldId, newId));
        }

        private void OnStarterToggled(object sender, EventArgs e)
        {
            if (_suppressInspector || _selected == null) return;
            if (_chkStarter.Checked)
            {
                if (!_faction.StarterTechIds.Contains(_selected.Id))
                    _faction.StarterTechIds.Add(_selected.Id);
            }
            else
            {
                _faction.StarterTechIds.RemoveAll(delegate(string s) { return string.Equals(s, _selected.Id, StringComparison.OrdinalIgnoreCase); });
            }
            MarkDirty(Loc.T("ui.tech_editor.status_starter"));
        }

        private void OnPrereqItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (_suppressInspector || _selected == null) return;
            NodeRefItem item = _chkPrereqs.Items[e.Index] as NodeRefItem;
            if (item == null) return;
            if (_selected.Prerequisites == null) _selected.Prerequisites = new List<string>();
            if (e.NewValue == CheckState.Checked)
            {
                if (!_selected.Prerequisites.Contains(item.Node.Id))
                    _selected.Prerequisites.Add(item.Node.Id);
            }
            else
            {
                _selected.Prerequisites.RemoveAll(delegate(string s) { return string.Equals(s, item.Node.Id, StringComparison.OrdinalIgnoreCase); });
            }
            _canvas.Bind(_faction, _selected);
            MarkDirty(Loc.F("ui.tech_editor.status_prereqs", _selected.NameZh));
        }

        private void OnQuickAddUnit(object sender, EventArgs e)
        {
            if (_faction == null) return;
            using (UnitPickerDialog dlg = new UnitPickerDialog(_catalog, _faction.CountryCode))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.SelectedUnit == null) return;
                UnitCatalogEntry u = dlg.SelectedUnit;
                int col = _selected != null ? Math.Min(99, _selected.Tier + 1) : GuessTierFromYear(u.StartYear, u.Cost);
                int row = _selected != null && IsCellFree(col, _selected.Row) ? _selected.Row : NextFreeRow(col);

                TechNodeDef n = new TechNodeDef();
                n.Id = GenerateUniqueId(_faction.CountryCode + "_" + SanitizeId(u.UnitName));
                n.NameZh = u.DisplayName;
                n.Line = string.Empty;
                n.Tier = col;
                n.Row = row;
                n.NodeKind = "Unit";
                n.UnitFullName = u.FullName;
                n.RpCost = Math.Max(2, col * 2);
                n.MpCost = Math.Max(1, u.Cost);
                n.ApCost = Math.Max(5, n.MpCost / 8);
                n.Description = string.IsNullOrEmpty(u.ArmorSummary) ? Loc.F("ui.tech_editor.desc_years", u.StartYear, u.EndYear) : (u.ArmorSummary + " | " + u.StartYear + "-" + u.EndYear);

                if (_selected != null) n.Prerequisites.Add(_selected.Id);

                _faction.TechTree.Add(n);
                _selected = n;
                _canvas.Bind(_faction, _selected);
                _canvas.EnsureNodeVisible(n.Id);
                BindInspector(_selected);
                MarkDirty(Loc.F("ui.tech_editor.status_added_unit", n.NameZh));
            }
        }

        private void OnQuickAddSupport(object sender, EventArgs e)
        {
            if (_faction == null) return;
            using (SupportPickerDialog dlg = new SupportPickerDialog(_supportCatalog))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.SelectedPreset == null) return;
                SupportPresetInfo p = dlg.SelectedPreset;
                int col = _selected != null ? _selected.Tier : 1;
                int row = NextFreeRow(col);

                TechNodeDef n = new TechNodeDef();
                n.Id = GenerateUniqueId(_faction.CountryCode + "_sup_" + SanitizeId(p.Name));
                n.NameZh = "[" + p.TypeLabelZh + "] " + ShortenPresetName(p.Name);
                n.Line = string.Empty;
                n.Tier = col;
                n.Row = row;
                n.NodeKind = "Support";
                n.SupportPreset = p.Name;
                n.RpCost = 6;
                n.ApCost = 50;
                n.Description = p.Name;

                _faction.TechTree.Add(n);
                _selected = n;
                _canvas.Bind(_faction, _selected);
                _canvas.EnsureNodeVisible(n.Id);
                BindInspector(_selected);
                MarkDirty(Loc.F("ui.tech_editor.status_added_sup", n.NameZh));
            }
        }

        private void OnQuickAddCommand(object sender, EventArgs e)
        {
            if (_faction == null) return;
            int col = _selected != null ? _selected.Tier : 1;
            int row = NextFreeRow(col);

            TechNodeDef n = new TechNodeDef();
            n.Id = GenerateUniqueId(_faction.CountryCode + "_cmd");
            n.NameZh = Loc.T("ui.tech_editor.default_cmd_name");
            n.Line = string.Empty;
            n.Tier = col;
            n.Row = row;
            n.NodeKind = "CommandCap";
            n.RpCost = 8;
            n.CommandCapBonus = 15;
            n.CommandUnitsBonus = 6;
            n.Description = Loc.T("ui.tech_editor.default_cmd_desc");

            _faction.TechTree.Add(n);
            _selected = n;
            _canvas.Bind(_faction, _selected);
            _canvas.EnsureNodeVisible(n.Id);
            BindInspector(_selected);
            MarkDirty(Loc.T("ui.tech_editor.status_added_cmd"));
        }

        private void OnDuplicateSelected(object sender, EventArgs e)
        {
            if (_selected == null || _faction == null) return;
            TechNodeDef copy = new TechNodeDef
            {
                Id = GenerateUniqueId(_selected.Id + "_copy"),
                NameZh = _selected.NameZh + Loc.T("ui.tech_editor.copy_suffix"),
                Line = string.Empty,
                Tier = _selected.Tier,
                Row = NextFreeRow(_selected.Tier),
                NodeKind = _selected.NodeKind,
                UnitFullName = _selected.UnitFullName,
                SupportPreset = _selected.SupportPreset,
                UnlockedUnits = CloneUnitUnlocks(_selected.UnlockedUnits),
                UnlockedSupports = CloneSupportUnlocks(_selected.UnlockedSupports),
                CommandCapBonus = _selected.CommandCapBonus,
                CommandUnitsBonus = _selected.CommandUnitsBonus,
                RpCost = _selected.RpCost,
                MpCost = _selected.MpCost,
                ApCost = _selected.ApCost,
                Description = _selected.Description,
                Prerequisites = new List<string>(_selected.Prerequisites ?? new List<string>())
            };
            _faction.TechTree.Add(copy);
            _selected = copy;
            _canvas.Bind(_faction, _selected);
            BindInspector(_selected);
            MarkDirty(Loc.F("ui.tech_editor.status_dup", copy.NameZh));
        }

        private void OnDeleteSelected(object sender, EventArgs e)
        {
            if (_selected == null || _faction == null) return;
            if (MessageBox.Show(this, Loc.F("ui.tech_editor.confirm_del", _selected.NameZh, _selected.Id), Loc.T("ui.tech_editor.confirm_del_title"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            string removedId = _selected.Id;
            _faction.TechTree.Remove(_selected);
            _faction.StarterTechIds.RemoveAll(delegate(string s) { return string.Equals(s, removedId, StringComparison.OrdinalIgnoreCase); });
            foreach (TechNodeDef other in _faction.TechTree)
            {
                if (other.Prerequisites != null)
                    other.Prerequisites.RemoveAll(delegate(string s) { return string.Equals(s, removedId, StringComparison.OrdinalIgnoreCase); });
            }
            _selected = _faction.TechTree.Count > 0 ? _faction.TechTree[0] : null;
            _canvas.Bind(_faction, _selected);
            BindInspector(_selected);
            MarkDirty(Loc.F("ui.tech_editor.status_del", removedId));
        }

        private void OnBrowseUnitForSelected(object sender, EventArgs e)
        {
            if (_selected == null) return;
            using (UnitPickerDialog dlg = new UnitPickerDialog(_catalog, _faction.CountryCode))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.SelectedUnit == null) return;
                UnitCatalogEntry u = dlg.SelectedUnit;
                _suppressInspector = true;
                _selected.UnitFullName = u.FullName;
                _txtUnitPath.Text = u.FullName;
                if (string.IsNullOrEmpty(_selected.NameZh) || _selected.NameZh.Contains("新"))
                {
                    _selected.NameZh = u.DisplayName;
                    _txtNameZh.Text = u.DisplayName;
                }
                _numMp.Value = Math.Max(0, Math.Min(9999, u.Cost));
                _selected.MpCost = (int)_numMp.Value;
                _suppressInspector = false;
                _canvas.Bind(_faction, _selected);
                MarkDirty(Loc.F("ui.tech_editor.status_bound_unit", u.FullName));
            }
        }

        private void OnBrowseSupportForSelected(object sender, EventArgs e)
        {
            if (_selected == null) return;
            using (SupportPickerDialog dlg = new SupportPickerDialog(_supportCatalog))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.SelectedPreset == null) return;
                _txtSupportPreset.Text = dlg.SelectedPreset.Name;
            }
        }

        private void OnSyncGameCosts(object sender, EventArgs e)
        {
            if (_faction == null) return;
            int updated = FactionData.SyncCostsFromCatalog(_faction, _catalog);
            _canvas.Bind(_faction, _selected);
            BindInspector(_selected);
            if (updated > 0) MarkDirty(Loc.F("ui.tech_editor.status_synced", updated));
            else _lblStatus.Text = Loc.T("ui.tech_editor.status_synced_none");
        }

        private void OnValidateOnly(object sender, EventArgs e)
        {
            if (_faction == null) return;
            List<string> errors = FactionData.ValidateFaction(_faction, _catalog, _supportCatalog);
            if (errors.Count == 0)
            {
                MessageBox.Show(this, Loc.F("ui.tech_editor.validate_ok", _faction.TechTree.Count), Loc.T("ui.tech_editor.validate_ok_title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show(this, Loc.F("ui.tech_editor.validate_err", errors.Count, string.Join("\n• ", errors.ToArray())), Loc.T("ui.tech_editor.validate_err_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnResetDefault(object sender, EventArgs e)
        {
            if (_faction == null) return;
            if (MessageBox.Show(this, Loc.F("ui.tech_editor.confirm_reset", _faction.Id), Loc.T("ui.tech_editor.reset_title"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            _faction = string.Equals(_faction.Id, "GER", StringComparison.OrdinalIgnoreCase)
                ? FactionData.BuildDefaultGerFaction()
                : FactionData.BuildDefaultRusFaction();
            _selected = _faction.TechTree.Count > 0 ? _faction.TechTree[0] : null;
            _canvas.Bind(_faction, _selected);
            BindInspector(_selected);
            MarkDirty(Loc.T("ui.tech_editor.status_reset"));
        }

        private void OnSaveFaction(object sender, EventArgs e)
        {
            if (_faction == null) return;
            List<string> errors = FactionData.ValidateFaction(_faction, _catalog, _supportCatalog);
            if (errors.Count > 0)
            {
                DialogResult dr = MessageBox.Show(
                    this,
                    Loc.F("ui.tech_editor.validate_warn_save", errors.Count, string.Join("\n• ", errors.ToArray())),
                    Loc.T("ui.tech_editor.validate_warn_title"),
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (dr != DialogResult.Yes) return;
            }

            string bak = FactionData.SaveFaction(_dataRoot, _faction, _backups);
            _dirty = false;
            AnySavedChanges = true;
            _lblStatus.Text = Loc.F("ui.tech_editor.status_saved", FactionData.GetFactionPath(_dataRoot, _faction.Id));
            MessageBox.Show(
                this,
                Loc.F("ui.tech_editor.saved_msg", FactionData.GetFactionPath(_dataRoot, _faction.Id)) +
                (string.IsNullOrEmpty(bak) ? "" : Loc.F("ui.tech_editor.saved_bak", bak)),
                Loc.T("ui.tech_editor.saved_title"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private void OnEditorClosing(object sender, FormClosingEventArgs e)
        {
            if (_dirty)
            {
                DialogResult dr = MessageBox.Show(this, Loc.T("ui.tech_editor.confirm_close"), Loc.T("ui.tech_editor.unsaved_title"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (dr != DialogResult.Yes) e.Cancel = true;
            }
        }

        private void MarkDirty(string status)
        {
            _dirty = true;
            _lblStatus.Text = Loc.F("ui.tech_editor.dirty_fmt", status);
        }

        private bool IsCellFree(int col, int row)
        {
            foreach (TechNodeDef n in _faction.TechTree)
            {
                if (n.Tier == col && n.Row == row) return false;
            }
            return true;
        }

        private int NextFreeRow(int col)
        {
            HashSet<int> used = new HashSet<int>();
            foreach (TechNodeDef n in _faction.TechTree)
            {
                if (n.Tier == col) used.Add(n.Row);
            }
            for (int r = 0; r <= 99; r++)
            {
                if (!used.Contains(r)) return r;
            }
            return used.Count;
        }

        private string GenerateUniqueId(string baseId)
        {
            string clean = SanitizeId(baseId);
            if (!IdExists(clean)) return clean;
            for (int i = 2; i < 999; i++)
            {
                string cand = clean + "_" + i;
                if (!IdExists(cand)) return cand;
            }
            return clean + "_" + Guid.NewGuid().ToString("N").Substring(0, 4);
        }

        private bool IdExists(string id)
        {
            foreach (TechNodeDef n in _faction.TechTree)
            {
                if (string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static string SanitizeId(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "node";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            foreach (char c in raw.ToLowerInvariant())
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_') sb.Append(c);
                else if (c == ' ' || c == '-' || c == '/' || c == '\\') sb.Append('_');
            }
            string s = sb.ToString().Trim('_');
            return s.Length > 28 ? s.Substring(0, 28) : (s.Length > 0 ? s : "node");
        }

        private static string ShortenPresetName(string name)
        {
            if (string.IsNullOrEmpty(name)) return Loc.T("ui.tech_editor.default_sup_name");
            return name.Length > 18 ? name.Substring(0, 18) : name;
        }

        private static int GuessTierFromYear(int startYear, int cost)
        {
            if (startYear >= 1945 || cost >= 550) return 5;
            if (startYear >= 1944 || cost >= 380) return 4;
            if (startYear >= 1943 || cost >= 260) return 3;
            if (startYear >= 1942 || cost >= 160) return 2;
            return 1;
        }

        private static void SetComboText(ComboBox cb, string value, string fallback)
        {
            string target = string.IsNullOrEmpty(value) ? fallback : value;
            for (int i = 0; i < cb.Items.Count; i++)
            {
                if (string.Equals(cb.Items[i].ToString(), target, StringComparison.OrdinalIgnoreCase))
                {
                    cb.SelectedIndex = i;
                    return;
                }
            }
            if (cb.Items.Count > 0) cb.SelectedIndex = 0;
        }

        private static List<TechUnitUnlockDef> CloneUnitUnlocks(List<TechUnitUnlockDef> src)
        {
            List<TechUnitUnlockDef> res = new List<TechUnitUnlockDef>();
            if (src == null) return res;
            foreach (TechUnitUnlockDef u in src)
                if (u != null) res.Add(u.Clone());
            return res;
        }

        private static List<TechSupportUnlockDef> CloneSupportUnlocks(List<TechSupportUnlockDef> src)
        {
            List<TechSupportUnlockDef> res = new List<TechSupportUnlockDef>();
            if (src == null) return res;
            foreach (TechSupportUnlockDef s in src)
                if (s != null) res.Add(s.Clone());
            return res;
        }

        private sealed class NodeRefItem
        {
            public readonly TechNodeDef Node;
            public NodeRefItem(TechNodeDef n) { Node = n; }
            public override string ToString()
            {
                return string.Format("[X{0},Y{1}] {2} ({3})", Node.Tier, Node.Row, Node.NameZh, Node.Id);
            }
        }
    }
}
