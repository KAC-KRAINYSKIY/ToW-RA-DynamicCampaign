using System;
using System.Drawing;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Detailed persistent squad/crew roster viewer and manager for a single RosterUnit.
    /// Composes reusable CrewRosterPanel, DamagedPartsPanel (vehicles/guns only — hidden for infantry),
    /// FallenCrewPanel, and DamageHistoryPanel.
    /// </summary>
    public sealed class CrewDetailDialog : Form
    {
        private readonly RosterUnit _unit;
        private readonly CampaignState _state;
        private readonly CampaignEngine _engine;
        private readonly string _gameRoot;
        private readonly CrewReferenceData _crewRef;
        private readonly bool _isInfantry;

        private readonly Label _lblHeader = new Label();
        private readonly CrewRosterPanel _rosterPanel = new CrewRosterPanel();
        private readonly DamagedPartsPanel _partsPanel = new DamagedPartsPanel();
        private readonly FallenCrewPanel _fallenPanel = new FallenCrewPanel();
        private readonly DamageHistoryPanel _historyPanel = new DamageHistoryPanel();
        private TabPage _tabParts;

        public bool Modified { get; private set; }

        public CrewDetailDialog(RosterUnit unit, string gameRoot)
            : this(unit, gameRoot, null, null)
        {
        }

        public CrewDetailDialog(RosterUnit unit, string gameRoot, CampaignState state, CampaignEngine engine)
        {
            _unit = unit;
            _gameRoot = gameRoot;
            _state = state;
            _engine = engine;
            _crewRef = CrewReferenceData.Load(gameRoot, state != null ? state.OverlayModName : string.Empty);
            _isInfantry = UiTheme.IsInfantryUnit(unit);

            Text = Loc.F("ui.crew_detail.title", Loc.LocalizedDisplayName(unit.DisplayName), unit.Id);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(1100, 650);
            MinimumSize = new Size(920, 500);
            Font = new Font("Microsoft YaHei UI", 9f);

            BuildUi();
            BindData();
        }

        private void BuildUi()
        {
            Panel top = new Panel
            {
                Dock = DockStyle.Top,
                Height = 54,
                BackColor = UiTheme.HeaderDark,
                Padding = new Padding(14, 10, 14, 10)
            };
            _lblHeader.Dock = DockStyle.Fill;
            _lblHeader.ForeColor = UiTheme.GoldText;
            _lblHeader.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            _lblHeader.TextAlign = ContentAlignment.MiddleLeft;
            top.Controls.Add(_lblHeader);
            Controls.Add(top);

            SplitContainer split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterDistance = 370
            };

            _rosterPanel.CrewModified += delegate { Modified = true; BindData(); };
            _rosterPanel.MemberDoubleClicked += OnRenameSelected;
            split.Panel1.Controls.Add(_rosterPanel);

            if (_isInfantry)
            {
                GroupBox grpFallen = new GroupBox
                {
                    Text = Loc.T("ui.crew_detail.grp_fallen"),
                    Dock = DockStyle.Fill,
                    Padding = new Padding(4)
                };
                grpFallen.Controls.Add(_fallenPanel);
                split.Panel2.Controls.Add(grpFallen);
            }
            else
            {
                TabControl lowerTabs = new TabControl { Dock = DockStyle.Fill };

                _tabParts = new TabPage(Loc.T("ui.crew_detail.tab_parts_default"));
                _partsPanel.UnitRepaired += delegate { Modified = true; BindData(); };
                _tabParts.Controls.Add(_partsPanel);
                lowerTabs.TabPages.Add(_tabParts);

                TabPage tabFallen = new TabPage(Loc.T("ui.crew_detail.tab_fallen"));
                tabFallen.Controls.Add(_fallenPanel);
                lowerTabs.TabPages.Add(tabFallen);

                TabPage tabDamage = new TabPage(Loc.T("ui.crew_detail.tab_damage"));
                tabDamage.Controls.Add(_historyPanel);
                lowerTabs.TabPages.Add(tabDamage);

                if (_unit.BrokenParts != null && _unit.BrokenParts.Count > 0)
                    lowerTabs.SelectedTab = _tabParts;
                else
                    lowerTabs.SelectedTab = tabFallen;

                split.Panel2.Controls.Add(lowerTabs);
            }
            Controls.Add(split);

            Panel bot = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 52,
                Padding = new Padding(12, 9, 12, 9),
                BackColor = UiTheme.BarLight
            };
            Label lblHint = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(72, 82, 96),
                Text = Loc.T("ui.crew_detail.hint")
            };

            FlowLayoutPanel btns = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                WrapContents = false
            };

            Button btnTransfer = UiTheme.MakeFlatButton(Loc.T("ui.crew_detail.btn_transfer"), 122, 32, UiTheme.AccentAmber);
            btnTransfer.Margin = new Padding(0, 0, 8, 0);
            btnTransfer.Enabled = (_state != null && _engine != null);
            btnTransfer.Click += OnOpenTransfer;

            Button btnLeader = new Button { Text = Loc.T("ui.crew_detail.btn_leader"), Width = 126, Height = 32, Margin = new Padding(0, 0, 8, 0) };
            btnLeader.Click += OnPromoteLeader;

            Button btnRename = new Button { Text = Loc.T("ui.crew_detail.btn_rename"), Width = 92, Height = 32, Margin = new Padding(0, 0, 8, 0) };
            btnRename.Click += OnRenameSelected;

            Button btnClose = UiTheme.MakeFlatButton(Loc.T("common.close"), 78, 32, UiTheme.AccentBlue);
            btnClose.DialogResult = DialogResult.OK;
            btnClose.Margin = new Padding(0);

            btns.Controls.Add(btnTransfer);
            btns.Controls.Add(btnLeader);
            btns.Controls.Add(btnRename);
            btns.Controls.Add(btnClose);

            bot.Controls.Add(lblHint);
            bot.Controls.Add(btns);
            lblHint.BringToFront();

            AcceptButton = btnClose;
            CancelButton = btnClose;
            Controls.Add(bot);
            split.BringToFront();
        }

        private void BindData()
        {
            string dmgTag = string.Empty;
            if (!_isInfantry && _unit.Status == "Damaged")
            {
                int pct = _engine != null ? _engine.GetRepairPercent(_unit) : (_unit.DamageRepairPct > 0 ? _unit.DamageRepairPct : 25);
                dmgTag = Loc.F("ui.crew_detail.header_dmg",
                    pct + "%",
                    string.IsNullOrEmpty(_unit.DamageSummary) ? "" : (" (" + _unit.DamageSummary + ")"));
            }
            _lblHeader.Text = Loc.F(
                "ui.crew_detail.header_fmt",
                _unit.Id, Loc.LocalizedDisplayName(_unit.DisplayName), _unit.CurrentCrew, _unit.MaxCrew,
                _unit.BattlesSurvived, _unit.Kills, _unit.HumanKills, _unit.TotalLossesMen, dmgTag);

            CrewTransferService.BackfillMissingCrewJobs(_unit, _engine != null ? _engine.Units : null);
            _rosterPanel.Bind(_unit, _crewRef, _engine);
            _fallenPanel.Bind(_unit, _crewRef);

            if (!_isInfantry)
            {
                _historyPanel.Bind(_unit);
                _partsPanel.Bind(_unit, _state, _engine);
                int bpCnt = _partsPanel.BrokenCount;
                if (_tabParts != null)
                    _tabParts.Text = bpCnt > 0 ? Loc.F("ui.crew_detail.tab_parts_cnt", bpCnt) : Loc.T("ui.crew_detail.tab_parts_ok");
            }
        }

        private void OnOpenTransfer(object sender, EventArgs e)
        {
            if (_state == null || _engine == null) return;
            using (CrewTransferDialog dlg = new CrewTransferDialog(_state, _engine, _gameRoot, _unit, null))
            {
                dlg.ShowDialog(this);
                if (dlg.Modified)
                {
                    Modified = true;
                    BindData();
                }
            }
        }

        private void OnPromoteLeader(object sender, EventArgs e)
        {
            CrewMemberState m = _rosterPanel.SelectedMember;
            if (m == null || _unit.Crew == null) return;
            int idx = _unit.Crew.IndexOf(m);
            if (idx <= 0) return;
            _unit.Crew.RemoveAt(idx);
            _unit.Crew.Insert(0, m);
            for (int i = 0; i < _unit.Crew.Count; i++) _unit.Crew[i].SlotIndex = i;
            if (!m.IsFreshRecruit && !string.IsNullOrEmpty(m.FirstName))
                _unit.LeadPersonName = m.FullNameDisplay;
            Modified = true;
            BindData();
        }

        private void OnRenameSelected(object sender, EventArgs e)
        {
            CrewMemberState m = _rosterPanel.SelectedMember;
            if (m == null) return;
            using (Form dlg = new Form())
            {
                dlg.Text = Loc.T("ui.crew_detail.rename_title");
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.ClientSize = new Size(340, 146);
                dlg.Font = Font;

                Label l1 = new Label { Text = Loc.T("ui.crew_detail.rename_first"), Left = 14, Top = 18, AutoSize = true };
                TextBox tFirst = new TextBox { Left = 132, Top = 14, Width = 190, Text = m.FirstName ?? "" };
                Label l2 = new Label { Text = Loc.T("ui.crew_detail.rename_last"), Left = 14, Top = 52, AutoSize = true };
                TextBox tLast = new TextBox { Left = 132, Top = 48, Width = 190, Text = m.LastName ?? "" };

                Button bOk = new Button { Text = Loc.T("common.ok"), DialogResult = DialogResult.OK, Left = 162, Top = 96, Width = 76, Height = 30 };
                Button bCancel = new Button { Text = Loc.T("common.cancel"), DialogResult = DialogResult.Cancel, Left = 246, Top = 96, Width = 76, Height = 30 };
                dlg.AcceptButton = bOk;
                dlg.CancelButton = bCancel;
                dlg.Controls.AddRange(new Control[] { l1, tFirst, l2, tLast, bOk, bCancel });

                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    string nf = tFirst.Text.Trim();
                    string nl = tLast.Text.Trim();
                    if (nf.Length > 0)
                    {
                        m.FirstName = nf;
                        m.LastName = nl;
                        m.NameKey = string.Empty;
                        m.LastNameKey = string.Empty;
                        m.IsFreshRecruit = false;
                        if (_unit.Crew.IndexOf(m) == 0)
                            _unit.LeadPersonName = m.FullNameDisplay;
                        Modified = true;
                        BindData();
                    }
                }
            }
        }
    }
}
