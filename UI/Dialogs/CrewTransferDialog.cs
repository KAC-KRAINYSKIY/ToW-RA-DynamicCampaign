using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Dual-pane drag-and-drop individual crew/squad member transfer &amp; swap window modeled after
    /// ToW:RA's Order of Battle screen. Supports:
    ///   - Drag across grids onto a member  -> cross-unit swap (works even when both units are full)
    ///   - Drag across grids onto [空位]    -> transfer into open slot
    ///   - Drag within the same grid        -> intra-unit swap (positions &amp; jobs exchanged)
    /// Preserves exact name, skin, rank, medals, 6 skills, XP, battles, and kills.
    /// </summary>
    public sealed class CrewTransferDialog : Form
    {
        private readonly CampaignState _state;
        private readonly CampaignEngine _engine;
        private readonly CrewReferenceData _crewRef;

        private readonly ComboBox _cmbLeft = new ComboBox();
        private readonly ComboBox _cmbRight = new ComboBox();
        private readonly DataGridView _gridLeft = new DataGridView();
        private readonly DataGridView _gridRight = new DataGridView();
        private readonly Label _lblLeftInfo = new Label();
        private readonly Label _lblRightInfo = new Label();
        private readonly Label _lblStatus = new Label();

        private bool _suppress;
        private Point _dragStart;
        private DataGridView _dragSourceGrid;
        private int _dragSourceRow = -1;
        private DataGridView _hoverGrid;
        private int _hoverRow = -1;

        public bool Modified { get; private set; }

        public CrewTransferDialog(CampaignState state, CampaignEngine engine, string gameRoot, RosterUnit initialLeft, RosterUnit initialRight)
        {
            _state = state;
            _engine = engine;
            _crewRef = CrewReferenceData.Load(gameRoot, state != null ? state.OverlayModName : string.Empty);

            Text = Loc.T("ui.crew_transfer.title");
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(1240, 660);
            MinimumSize = new Size(980, 520);
            Font = new Font("Microsoft YaHei UI", 9f);

            BuildUi();
            PopulateUnitCombos(initialLeft, initialRight);
        }

        private void BuildUi()
        {
            Panel top = new Panel
            {
                Dock = DockStyle.Top,
                Height = 46,
                BackColor = Color.FromArgb(30, 36, 44),
                Padding = new Padding(14, 10, 14, 8)
            };
            Label title = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(255, 224, 130),
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = Loc.T("ui.crew_transfer.hint")
            };
            top.Controls.Add(title);
            Controls.Add(top);

            TableLayoutPanel main = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                Padding = new Padding(10)
            };
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48f));
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58f));
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48f));
            main.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            main.Controls.Add(BuildSidePane(Loc.T("ui.crew_transfer.side_left"), _cmbLeft, _lblLeftInfo, _gridLeft), 0, 0);
            main.Controls.Add(BuildCenterDivider(), 1, 0);
            main.Controls.Add(BuildSidePane(Loc.T("ui.crew_transfer.side_right"), _cmbRight, _lblRightInfo, _gridRight), 2, 0);

            _cmbLeft.SelectedIndexChanged += delegate { if (!_suppress) RefreshSide(_cmbLeft, _lblLeftInfo, _gridLeft); };
            _cmbRight.SelectedIndexChanged += delegate { if (!_suppress) RefreshSide(_cmbRight, _lblRightInfo, _gridRight); };

            Controls.Add(main);

            Panel bot = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 50,
                Padding = new Padding(12, 9, 12, 9),
                BackColor = Color.FromArgb(242, 245, 250)
            };
            _lblStatus.Dock = DockStyle.Fill;
            _lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            _lblStatus.ForeColor = Color.FromArgb(30, 88, 52);
            _lblStatus.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            _lblStatus.Text = Loc.T("ui.crew_transfer.status_hint");

            Button btnClose = new Button
            {
                Text = Loc.T("ui.crew_transfer.btn_close"),
                DialogResult = DialogResult.OK,
                Dock = DockStyle.Right,
                Width = 104,
                Height = 32,
                BackColor = Color.FromArgb(36, 126, 78),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };

            bot.Controls.Add(_lblStatus);
            bot.Controls.Add(btnClose);
            _lblStatus.BringToFront();

            AcceptButton = btnClose;
            CancelButton = btnClose;
            Controls.Add(bot);
            main.BringToFront();
        }

        private Panel BuildCenterDivider()
        {
            Panel p = new Panel { Dock = DockStyle.Fill };
            Label lbl = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold),
                ForeColor = Color.FromArgb(148, 158, 174),
                Text = "⇄"
            };
            Label sub = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 46,
                TextAlign = ContentAlignment.TopCenter,
                Font = new Font("Microsoft YaHei UI", 8f),
                ForeColor = Color.FromArgb(120, 130, 146),
                Text = Loc.T("ui.crew_transfer.arrow_label")
            };
            p.Controls.Add(lbl);
            p.Controls.Add(sub);
            return p;
        }

        private GroupBox BuildSidePane(string caption, ComboBox cmb, Label lblInfo, DataGridView grid)
        {
            GroupBox grp = new GroupBox { Text = caption, Dock = DockStyle.Fill, Padding = new Padding(8) };

            Panel head = new Panel { Dock = DockStyle.Top, Height = 56 };
            cmb.Dock = DockStyle.Top;
            cmb.DropDownStyle = ComboBoxStyle.DropDownList;
            lblInfo.Dock = DockStyle.Bottom;
            lblInfo.Height = 24;
            lblInfo.TextAlign = ContentAlignment.MiddleLeft;
            lblInfo.ForeColor = Color.FromArgb(62, 74, 92);
            head.Controls.Add(cmb);
            head.Controls.Add(lblInfo);

            grid.Dock = DockStyle.Fill;
            grid.ReadOnly = true;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.RowHeadersVisible = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.MultiSelect = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.AllowDrop = true;
            grid.Cursor = Cursors.Hand;

            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Slot", HeaderText = "#", FillWeight = 6 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Job", HeaderText = Loc.T("ui.crew_transfer.col_job"), FillWeight = 13 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = Loc.T("ui.crew_transfer.col_name"), FillWeight = 22 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rank", HeaderText = Loc.T("ui.crew_transfer.col_rank"), FillWeight = 14 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Lvl", HeaderText = Loc.T("ui.crew_transfer.col_lvl"), FillWeight = 8 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "KeySkills", HeaderText = Loc.T("ui.crew_transfer.col_skills"), FillWeight = 16 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Kills", HeaderText = Loc.T("ui.crew_transfer.col_kills"), FillWeight = 8 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Awards", HeaderText = Loc.T("ui.crew_transfer.col_awards"), FillWeight = 13 });
            UiTheme.AttachCrewKillsTooltip(grid, "Kills");

            grid.MouseDown += OnGridMouseDown;
            grid.MouseMove += OnGridMouseMove;
            grid.MouseUp += OnGridMouseUp;
            grid.DragOver += OnGridDragOver;
            grid.DragLeave += OnGridDragLeave;
            grid.DragDrop += OnGridDragDrop;

            grp.Controls.Add(grid);
            grp.Controls.Add(head);
            grid.BringToFront();
            return grp;
        }

        private void OnGridMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            DataGridView grid = sender as DataGridView;
            if (grid == null) return;
            DataGridView.HitTestInfo hit = grid.HitTest(e.X, e.Y);
            if (hit.Type == DataGridViewHitTestType.Cell && hit.RowIndex >= 0 && grid.Rows[hit.RowIndex].Tag is CrewMemberState)
            {
                _dragStart = e.Location;
                _dragSourceGrid = grid;
                _dragSourceRow = hit.RowIndex;
            }
            else
            {
                _dragSourceGrid = null;
                _dragSourceRow = -1;
            }
        }

        private void OnGridMouseMove(object sender, MouseEventArgs e)
        {
            if ((e.Button & MouseButtons.Left) == 0 || _dragSourceGrid == null || _dragSourceRow < 0) return;
            DataGridView grid = sender as DataGridView;
            if (grid != _dragSourceGrid) return;

            Size dragBox = SystemInformation.DragSize;
            Rectangle rect = new Rectangle(
                _dragStart.X - dragBox.Width / 2,
                _dragStart.Y - dragBox.Height / 2,
                dragBox.Width,
                dragBox.Height);
            if (rect.Contains(e.Location)) return;

            if (_dragSourceRow >= grid.Rows.Count) { _dragSourceGrid = null; _dragSourceRow = -1; return; }
            CrewMemberState member = grid.Rows[_dragSourceRow].Tag as CrewMemberState;
            RosterUnit unit = UnitForGrid(grid);
            if (member == null || unit == null) { _dragSourceGrid = null; _dragSourceRow = -1; return; }

            CrewDragPayload payload = new CrewDragPayload(grid, unit, member);
            _dragSourceGrid = null;
            _dragSourceRow = -1;
            try
            {
                grid.DoDragDrop(payload, DragDropEffects.Move);
            }
            finally
            {
                ClearHoverHighlight();
            }
        }

        private void OnGridMouseUp(object sender, MouseEventArgs e)
        {
            _dragSourceGrid = null;
            _dragSourceRow = -1;
        }

        private void OnGridDragOver(object sender, DragEventArgs e)
        {
            CrewDragPayload payload = e.Data.GetData(typeof(CrewDragPayload)) as CrewDragPayload;
            DataGridView targetGrid = sender as DataGridView;
            if (payload == null || targetGrid == null)
            {
                e.Effect = DragDropEffects.None;
                return;
            }

            Point clientPt = targetGrid.PointToClient(new Point(e.X, e.Y));
            DataGridView.HitTestInfo hit = targetGrid.HitTest(clientPt.X, clientPt.Y);
            int targetRow = (hit.Type == DataGridViewHitTestType.Cell && hit.RowIndex >= 0) ? hit.RowIndex : -1;

            RosterUnit dstUnit = UnitForGrid(targetGrid);
            if (dstUnit == null)
            {
                e.Effect = DragDropEffects.None;
                return;
            }

            bool sameUnit = (payload.Unit == dstUnit || string.Equals(payload.Unit.Id, dstUnit.Id, StringComparison.OrdinalIgnoreCase));
            CrewMemberState dstMember = (targetRow >= 0 && targetRow < targetGrid.Rows.Count)
                ? targetGrid.Rows[targetRow].Tag as CrewMemberState
                : null;

            if (sameUnit && (dstMember == null || dstMember == payload.Member))
            {
                e.Effect = DragDropEffects.None;
                ClearHoverHighlight();
                return;
            }

            e.Effect = DragDropEffects.Move;
            UpdateHoverHighlight(targetGrid, targetRow);
        }

        private void OnGridDragLeave(object sender, EventArgs e)
        {
            ClearHoverHighlight();
        }

        private void OnGridDragDrop(object sender, DragEventArgs e)
        {
            ClearHoverHighlight();
            CrewDragPayload payload = e.Data.GetData(typeof(CrewDragPayload)) as CrewDragPayload;
            DataGridView targetGrid = sender as DataGridView;
            if (payload == null || targetGrid == null) return;

            RosterUnit srcUnit = payload.Unit;
            RosterUnit dstUnit = UnitForGrid(targetGrid);
            if (srcUnit == null || dstUnit == null) return;

            Point clientPt = targetGrid.PointToClient(new Point(e.X, e.Y));
            DataGridView.HitTestInfo hit = targetGrid.HitTest(clientPt.X, clientPt.Y);
            CrewMemberState dstMember = (hit.Type == DataGridViewHitTestType.Cell && hit.RowIndex >= 0 && hit.RowIndex < targetGrid.Rows.Count)
                ? targetGrid.Rows[hit.RowIndex].Tag as CrewMemberState
                : null;

            bool sameUnit = (srcUnit == dstUnit || string.Equals(srcUnit.Id, dstUnit.Id, StringComparison.OrdinalIgnoreCase));
            string msg;
            bool ok;

            if (sameUnit)
            {
                if (dstMember == null || dstMember == payload.Member) return;
                ok = _engine.SwapCrewWithinUnit(srcUnit, payload.Member, dstMember, out msg);
            }
            else if (dstMember != null)
            {
                ok = _engine.SwapCrewMembers(srcUnit, payload.Member, dstUnit, dstMember, out msg);
            }
            else
            {
                ok = _engine.TransferCrewMember(srcUnit, payload.Member, dstUnit, out msg);
            }

            if (ok)
            {
                Modified = true;
                RefreshBoth();
                _lblStatus.ForeColor = Color.FromArgb(20, 108, 52);
            }
            else
            {
                _lblStatus.ForeColor = Color.FromArgb(168, 48, 36);
            }
            _lblStatus.Text = msg;
        }

        private void UpdateHoverHighlight(DataGridView grid, int rowIdx)
        {
            if (_hoverGrid == grid && _hoverRow == rowIdx) return;
            ClearHoverHighlight();
            if (grid != null && rowIdx >= 0 && rowIdx < grid.Rows.Count)
            {
                _hoverGrid = grid;
                _hoverRow = rowIdx;
                grid.Rows[rowIdx].DefaultCellStyle.BackColor = Color.FromArgb(196, 224, 255);
            }
        }

        private void ClearHoverHighlight()
        {
            if (_hoverGrid != null && _hoverRow >= 0 && _hoverRow < _hoverGrid.Rows.Count)
            {
                DataGridViewRow row = _hoverGrid.Rows[_hoverRow];
                ApplyRowColor(row, _hoverRow, row.Tag as CrewMemberState);
            }
            _hoverGrid = null;
            _hoverRow = -1;
        }

        private RosterUnit UnitForGrid(DataGridView grid)
        {
            if (grid == _gridLeft) return SelectedUnit(_cmbLeft);
            if (grid == _gridRight) return SelectedUnit(_cmbRight);
            return null;
        }

        private void PopulateUnitCombos(RosterUnit initialLeft, RosterUnit initialRight)
        {
            _suppress = true;
            _cmbLeft.Items.Clear();
            _cmbRight.Items.Clear();

            int leftIdx = 0;
            int rightIdx = _state.Roster.Count > 1 ? 1 : 0;

            for (int i = 0; i < _state.Roster.Count; i++)
            {
                RosterUnit u = _state.Roster[i];
                UnitItem item = new UnitItem(u);
                _cmbLeft.Items.Add(item);
                _cmbRight.Items.Add(new UnitItem(u));
                if (initialLeft != null && u == initialLeft) leftIdx = i;
                if (initialRight != null && u == initialRight) rightIdx = i;
            }

            if (_cmbLeft.Items.Count > 0)
            {
                if (rightIdx == leftIdx && _cmbRight.Items.Count > 1)
                    rightIdx = (leftIdx + 1) % _cmbRight.Items.Count;
                _cmbLeft.SelectedIndex = leftIdx;
                _cmbRight.SelectedIndex = rightIdx;
            }
            _suppress = false;
            RefreshBoth();
        }

        private void RefreshBoth()
        {
            ClearHoverHighlight();
            RefreshComboLabels();
            RefreshSide(_cmbLeft, _lblLeftInfo, _gridLeft);
            RefreshSide(_cmbRight, _lblRightInfo, _gridRight);
        }

        private void RefreshComboLabels()
        {
            _suppress = true;
            int l = _cmbLeft.SelectedIndex;
            int r = _cmbRight.SelectedIndex;
            _cmbLeft.Items.Clear();
            _cmbRight.Items.Clear();
            foreach (RosterUnit u in _state.Roster)
            {
                _cmbLeft.Items.Add(new UnitItem(u));
                _cmbRight.Items.Add(new UnitItem(u));
            }
            if (l >= 0 && l < _cmbLeft.Items.Count) _cmbLeft.SelectedIndex = l;
            if (r >= 0 && r < _cmbRight.Items.Count) _cmbRight.SelectedIndex = r;
            _suppress = false;
        }

        private void RefreshSide(ComboBox cmb, Label lblInfo, DataGridView grid)
        {
            grid.Rows.Clear();
            UnitItem ui = cmb.SelectedItem as UnitItem;
            if (ui == null) { lblInfo.Text = ""; return; }
            RosterUnit u = ui.Unit;
            CampaignEngine.EnsureCrewSlotsInitialized(u, _engine.Units, _engine.PlayerFaction);

            string stText;
            if (u.Status == "Damaged")
            {
                int pct = _engine != null ? _engine.GetRepairPercent(u) : u.DamageRepairPct;
                stText = pct > 0 ? (Loc.T("common.severity.damaged") + " " + pct + "%") : Loc.T("common.severity.damaged");
            }
            else
            {
                stText = u.CurrentCrew == 0 ? Loc.T("common.status.empty_crew") : Loc.T("common.status.active");
            }
            lblInfo.Text = Loc.F("ui.crew_transfer.info_fmt",
                u.CurrentCrew, u.MaxCrew, stText, u.Kills);

            for (int i = 0; i < u.Crew.Count; i++)
            {
                CrewMemberState m = u.Crew[i];
                string crewCtry = CountryFromHumanPath(m.HumanUnitPath, u.Country);
                string rankZh = m.IsFreshRecruit ? Loc.T("common.recruit_short") : _crewRef.FormatRankZh(crewCtry, m.Rank, m.RankId);
                string lvlZh = m.IsFreshRecruit ? Loc.T("common.pending_enlist") : CrewReferenceData.LevelIntToZh(m.Level);
                string sk = m.IsFreshRecruit ? "-" : string.Format("{0}/{1}/{2}/{3}", m.Leadership, m.Driver, m.Gunlayer, m.Accuracy);
                string awards = m.IsFreshRecruit ? "-" : _crewRef.FormatAwardsListZh(m.AwardIds);

                int idx = grid.Rows.Add(
                    i == 0 ? "★0" : i.ToString(),
                    CrewReferenceData.JobLabelZh(m.Job),
                    m.FullNameDisplay,
                    rankZh,
                    lvlZh,
                    sk,
                    m.Kills,
                    awards);
                DataGridViewRow row = grid.Rows[idx];
                row.Tag = m;
                UiTheme.SetCrewKillsCellTooltip(row, "Kills", m);
                ApplyRowColor(row, i, m);
            }

            // Show visible droppable [空位] placeholder rows up to MaxCrew
            for (int s = u.Crew.Count; s < u.MaxCrew; s++)
            {
                int idx = grid.Rows.Add(
                    s == 0 ? "☆0" : s.ToString(),
                    Loc.T("ui.crew_transfer.empty_slot_job"),
                    Loc.T("ui.crew_transfer.empty_slot_name"),
                    "-",
                    "-",
                    "-",
                    "-",
                    "-");
                DataGridViewRow row = grid.Rows[idx];
                row.Tag = null;
                ApplyRowColor(row, s, null);
            }
        }

        private static void ApplyRowColor(DataGridViewRow row, int slotIdx, CrewMemberState m)
        {
            if (m == null)
            {
                row.DefaultCellStyle.BackColor = Color.FromArgb(245, 247, 250);
                row.DefaultCellStyle.ForeColor = Color.FromArgb(135, 145, 158);
            }
            else if (m.IsFreshRecruit)
            {
                row.DefaultCellStyle.BackColor = Color.FromArgb(248, 250, 232);
                row.DefaultCellStyle.ForeColor = Color.Black;
            }
            else if (slotIdx == 0)
            {
                row.DefaultCellStyle.BackColor = Color.FromArgb(234, 245, 255);
                row.DefaultCellStyle.ForeColor = Color.Black;
            }
            else if (m.AwardIds != null && m.AwardIds.Count > 0)
            {
                row.DefaultCellStyle.BackColor = Color.FromArgb(255, 248, 224);
                row.DefaultCellStyle.ForeColor = Color.Black;
            }
            else
            {
                row.DefaultCellStyle.BackColor = Color.White;
                row.DefaultCellStyle.ForeColor = Color.Black;
            }
        }

        private RosterUnit SelectedUnit(ComboBox cmb)
        {
            UnitItem ui = cmb.SelectedItem as UnitItem;
            return ui != null ? ui.Unit : null;
        }

        private static string CountryFromHumanPath(string path, string fallback)
        {
            if (!string.IsNullOrEmpty(path))
            {
                string[] p = path.Replace('\\', '/').Trim('/').Split('/');
                if (p.Length >= 2 && !string.IsNullOrEmpty(p[1])) return p[1];
            }
            return fallback;
        }

        private sealed class CrewDragPayload
        {
            public readonly DataGridView SourceGrid;
            public readonly RosterUnit Unit;
            public readonly CrewMemberState Member;
            public CrewDragPayload(DataGridView g, RosterUnit u, CrewMemberState m)
            {
                SourceGrid = g;
                Unit = u;
                Member = m;
            }
        }

        private sealed class UnitItem
        {
            public readonly RosterUnit Unit;
            public UnitItem(RosterUnit u) { Unit = u; }
            public override string ToString()
            {
                return string.Format("{0}  {1}  [{2}/{3}]", Unit.Id, Unit.DisplayName, Unit.CurrentCrew, Unit.MaxCrew);
            }
        }
    }
}
