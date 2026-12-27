using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using ToWRearmedEditor;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Searchable & filterable game unit browser (reads all 687+ units from UnitCatalog).
    /// </summary>
    public sealed class UnitPickerDialog : Form
    {
        private readonly UnitCatalog _catalog;
        private readonly TextBox _txtSearch = new TextBox();
        private readonly ComboBox _cmbCountry = new ComboBox();
        private readonly ComboBox _cmbClass = new ComboBox();
        private readonly DataGridView _grid = new DataGridView();
        private readonly Label _lblCount = new Label();

        public UnitCatalogEntry SelectedUnit { get; private set; }

        public UnitPickerDialog(UnitCatalog catalog, string defaultCountry)
        {
            _catalog = catalog;

            Text = Loc.T("ui.unit_picker.title_unit");
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(900, 580);
            MinimumSize = new Size(720, 440);
            Font = new Font("Microsoft YaHei UI", 9f);

            BuildUi(defaultCountry);
            RefreshList();
        }

        private void BuildUi(string defaultCountry)
        {
            Panel top = new Panel { Dock = DockStyle.Top, Height = 50, BackColor = Color.FromArgb(240, 243, 248), Padding = new Padding(10) };

            Label lblC = new Label { Text = Loc.T("ui.unit_picker.lbl_country"), AutoSize = true, Left = 10, Top = 16 };
            _cmbCountry.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbCountry.SetBounds(64, 12, 90, 24);
            _cmbCountry.Items.Add(Loc.T("common.all"));
            HashSet<string> countries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> classes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_catalog != null)
            {
                foreach (UnitCatalogEntry u in _catalog.AllUnits)
                {
                    if (!string.IsNullOrEmpty(u.Country)) countries.Add(u.Country.ToUpperInvariant());
                    if (!string.IsNullOrEmpty(u.Classification)) classes.Add(u.Classification);
                }
            }
            List<string> cList = new List<string>(countries);
            cList.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string c in cList) _cmbCountry.Items.Add(c);
            int defIdx = 0;
            if (!string.IsNullOrEmpty(defaultCountry))
            {
                for (int i = 1; i < _cmbCountry.Items.Count; i++)
                {
                    if (string.Equals(_cmbCountry.Items[i].ToString(), defaultCountry, StringComparison.OrdinalIgnoreCase))
                    {
                        defIdx = i;
                        break;
                    }
                }
            }
            _cmbCountry.SelectedIndex = defIdx;
            _cmbCountry.SelectedIndexChanged += delegate { RefreshList(); };

            Label lblT = new Label { Text = Loc.T("ui.unit_picker.lbl_class"), AutoSize = true, Left = 162, Top = 16 };
            _cmbClass.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbClass.SetBounds(206, 12, 130, 24);
            _cmbClass.Items.Add(Loc.T("common.all"));
            List<string> tList = new List<string>(classes);
            tList.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string t in tList) _cmbClass.Items.Add(t);
            _cmbClass.SelectedIndex = 0;
            _cmbClass.SelectedIndexChanged += delegate { RefreshList(); };

            Label lblS = new Label { Text = Loc.T("ui.unit_picker.lbl_search"), AutoSize = true, Left = 350, Top = 16 };
            _txtSearch.SetBounds(394, 12, 340, 24);
            _txtSearch.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _txtSearch.TextChanged += delegate { RefreshList(); };

            _lblCount.SetBounds(748, 16, 140, 20);
            _lblCount.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _lblCount.TextAlign = ContentAlignment.MiddleRight;

            top.Controls.AddRange(new Control[] { lblC, _cmbCountry, lblT, _cmbClass, lblS, _txtSearch, _lblCount });

            _grid.Dock = DockStyle.Fill;
            _grid.ReadOnly = true;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersVisible = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = false;
            _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _grid.DoubleClick += OnConfirm;

            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "DisplayName", HeaderText = Loc.T("ui.unit_picker.col_name"), FillWeight = 24 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "FullName", HeaderText = Loc.T("ui.unit_picker.col_full_name"), FillWeight = 30 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Class", HeaderText = Loc.T("ui.unit_picker.col_class"), FillWeight = 11 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Cost", HeaderText = Loc.T("ui.unit_picker.col_cost"), FillWeight = 7 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Years", HeaderText = Loc.T("ui.unit_picker.col_years"), FillWeight = 10 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Armor", HeaderText = Loc.T("ui.unit_picker.col_armor"), FillWeight = 12 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Crew", HeaderText = Loc.T("ui.unit_picker.col_crew"), FillWeight = 6 });

            Panel bot = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(10, 9, 10, 9), BackColor = Color.FromArgb(240, 243, 248) };
            FlowLayoutPanel botBtns = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false };
            Button btnOk = new Button { Text = Loc.T("ui.unit_picker.btn_pick_unit"), Width = 112, Height = 30, Margin = new Padding(0, 0, 8, 0), BackColor = Color.FromArgb(36, 126, 78), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            btnOk.Click += OnConfirm;
            Button btnCancel = new Button { Text = Loc.T("common.cancel"), DialogResult = DialogResult.Cancel, Width = 86, Height = 30, Margin = new Padding(0) };
            botBtns.Controls.Add(btnOk);
            botBtns.Controls.Add(btnCancel);
            bot.Controls.Add(botBtns);
            AcceptButton = btnOk;
            CancelButton = btnCancel;

            Controls.Add(_grid);
            Controls.Add(top);
            Controls.Add(bot);
            _grid.BringToFront();
        }

        private void RefreshList()
        {
            _grid.Rows.Clear();
            if (_catalog == null) return;
            string country = _cmbCountry.SelectedIndex > 0 ? _cmbCountry.SelectedItem.ToString() : string.Empty;
            string cls = _cmbClass.SelectedIndex > 0 ? _cmbClass.SelectedItem.ToString() : string.Empty;
            string q = (_txtSearch.Text ?? string.Empty).Trim();

            int shown = 0;
            foreach (UnitCatalogEntry u in _catalog.AllUnits)
            {
                if (country.Length > 0 && !string.Equals(u.Country, country, StringComparison.OrdinalIgnoreCase)) continue;
                if (cls.Length > 0 && !string.Equals(u.Classification, cls, StringComparison.OrdinalIgnoreCase)) continue;
                if (q.Length > 0 &&
                    u.DisplayName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    u.FullName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    u.UnitName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                int idx = _grid.Rows.Add(
                    u.DisplayName,
                    u.FullName,
                    u.Classification,
                    u.Cost,
                    string.Format("{0}-{1}", u.StartYear, u.EndYear),
                    u.ArmorSummary,
                    Math.Max(1, u.CrewSlots.Count));
                _grid.Rows[idx].Tag = u;
                shown++;
            }
            _lblCount.Text = Loc.F("ui.unit_picker.count_fmt", shown);
        }

        private void OnConfirm(object sender, EventArgs e)
        {
            if (_grid.SelectedRows.Count == 0) return;
            SelectedUnit = _grid.SelectedRows[0].Tag as UnitCatalogEntry;
            if (SelectedUnit != null)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        }
    }

    /// <summary>
    /// Searchable browser over Data\Settings\support.ini presets.
    /// </summary>
    public sealed class SupportPickerDialog : Form
    {
        private readonly SupportPresetCatalog _catalog;
        private readonly TextBox _txtSearch = new TextBox();
        private readonly DataGridView _grid = new DataGridView();
        private readonly Label _lblCount = new Label();

        public SupportPresetInfo SelectedPreset { get; private set; }

        public SupportPickerDialog(SupportPresetCatalog catalog)
        {
            _catalog = catalog;

            Text = Loc.T("ui.unit_picker.title_support");
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(760, 500);
            MinimumSize = new Size(620, 380);
            Font = new Font("Microsoft YaHei UI", 9f);

            Panel top = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Color.FromArgb(240, 243, 248) };
            Label lblS = new Label { Text = Loc.T("ui.unit_picker.lbl_search_sup"), AutoSize = true, Left = 10, Top = 14 };
            _txtSearch.SetBounds(132, 10, 480, 24);
            _txtSearch.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _txtSearch.TextChanged += delegate { RefreshList(); };
            _lblCount.SetBounds(624, 14, 120, 20);
            _lblCount.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _lblCount.TextAlign = ContentAlignment.MiddleRight;
            top.Controls.AddRange(new Control[] { lblS, _txtSearch, _lblCount });

            _grid.Dock = DockStyle.Fill;
            _grid.ReadOnly = true;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersVisible = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = false;
            _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _grid.DoubleClick += OnConfirm;
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Type", HeaderText = Loc.T("ui.unit_picker.col_sup_type"), FillWeight = 16 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = Loc.T("ui.unit_picker.col_sup_name"), FillWeight = 58 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Units", HeaderText = Loc.T("ui.unit_picker.col_sup_units"), FillWeight = 13 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Calls", HeaderText = Loc.T("ui.unit_picker.col_sup_calls"), FillWeight = 13 });

            Panel bot = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(10, 9, 10, 9), BackColor = Color.FromArgb(240, 243, 248) };
            FlowLayoutPanel botBtns = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false };
            Button btnOk = new Button { Text = Loc.T("ui.unit_picker.btn_pick_sup"), Width = 112, Height = 30, Margin = new Padding(0, 0, 8, 0), BackColor = Color.FromArgb(44, 102, 168), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            btnOk.Click += OnConfirm;
            Button btnCancel = new Button { Text = Loc.T("common.cancel"), DialogResult = DialogResult.Cancel, Width = 86, Height = 30, Margin = new Padding(0) };
            botBtns.Controls.Add(btnOk);
            botBtns.Controls.Add(btnCancel);
            bot.Controls.Add(botBtns);
            AcceptButton = btnOk;
            CancelButton = btnCancel;

            Controls.Add(_grid);
            Controls.Add(top);
            Controls.Add(bot);
            _grid.BringToFront();

            RefreshList();
        }

        private void RefreshList()
        {
            _grid.Rows.Clear();
            if (_catalog == null) return;
            string q = (_txtSearch.Text ?? string.Empty).Trim();
            int shown = 0;
            foreach (SupportPresetInfo p in _catalog.Presets)
            {
                if (q.Length > 0 &&
                    p.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    p.TypeLabelZh.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                int idx = _grid.Rows.Add(p.TypeLabelZh, p.Name, p.NumberOfUnits, p.NumberOfCalls);
                _grid.Rows[idx].Tag = p;
                shown++;
            }
            _lblCount.Text = Loc.F("ui.unit_picker.count_fmt", shown);
        }

        private void OnConfirm(object sender, EventArgs e)
        {
            if (_grid.SelectedRows.Count == 0) return;
            SelectedPreset = _grid.SelectedRows[0].Tag as SupportPresetInfo;
            if (SelectedPreset != null)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        }
    }
}
