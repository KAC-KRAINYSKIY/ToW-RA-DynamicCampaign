using System;
using System.Drawing;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Reusable active crew/squad roster grid supporting intra-unit drag-and-drop swap,
    /// double-click rename, and leader promotion.
    /// </summary>
    public sealed class CrewRosterPanel : UserControl
    {
        private readonly DataGridView _grid = UiTheme.CreateReadOnlyGrid();
        private RosterUnit _unit;
        private CrewReferenceData _crewRef;
        private CampaignEngine _engine;
        private Point _dragStart;
        private int _dragRow = -1;
        private int _hoverRow = -1;

        public event EventHandler CrewModified;
        public event EventHandler MemberDoubleClicked;

        public CrewRosterPanel()
        {
            Dock = DockStyle.Fill;
            GroupBox grp = new GroupBox
            {
                Text = Loc.T("ui.crew_roster.title"),
                Dock = DockStyle.Fill,
                Padding = new Padding(6)
            };

            _grid.AllowDrop = true;
            _grid.Cursor = Cursors.Hand;
            _grid.DoubleClick += delegate
            {
                if (MemberDoubleClicked != null) MemberDoubleClicked(this, EventArgs.Empty);
            };
            _grid.MouseDown += OnMouseDown;
            _grid.MouseMove += OnMouseMove;
            _grid.MouseUp += delegate { _dragRow = -1; };
            _grid.DragOver += OnDragOver;
            _grid.DragLeave += delegate { ClearHover(); };
            _grid.DragDrop += OnDragDrop;

            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Slot", HeaderText = "#", FillWeight = 4 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Job", HeaderText = Loc.T("ui.crew_roster.col_job"), FillWeight = 8 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = Loc.T("ui.crew_roster.col_name"), FillWeight = 14 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rank", HeaderText = Loc.T("ui.crew_roster.col_rank"), FillWeight = 10 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Lvl", HeaderText = Loc.T("ui.crew_roster.col_lvl"), FillWeight = 6 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Ldr", HeaderText = Loc.T("ui.crew_roster.col_ldr"), FillWeight = 5 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Drv", HeaderText = Loc.T("ui.crew_roster.col_drv"), FillWeight = 5 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Gun", HeaderText = Loc.T("ui.crew_roster.col_gun"), FillWeight = 5 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Acc", HeaderText = Loc.T("ui.crew_roster.col_acc"), FillWeight = 5 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Sct", HeaderText = Loc.T("ui.crew_roster.col_sct"), FillWeight = 5 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Int", HeaderText = Loc.T("ui.crew_roster.col_int"), FillWeight = 5 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Exp", HeaderText = Loc.T("ui.crew_roster.col_exp"), FillWeight = 6 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Mis", HeaderText = Loc.T("ui.crew_roster.col_mis"), FillWeight = 5 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Kills", HeaderText = Loc.T("ui.crew_roster.col_kills"), FillWeight = 6 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Awards", HeaderText = Loc.T("ui.crew_roster.col_awards"), FillWeight = 17 });
            UiTheme.AttachCrewKillsTooltip(_grid, "Kills");

            grp.Controls.Add(_grid);
            Controls.Add(grp);
        }

        public CrewMemberState SelectedMember
        {
            get
            {
                if (_grid.SelectedRows.Count == 0) return null;
                return _grid.SelectedRows[0].Tag as CrewMemberState;
            }
        }

        public void Bind(RosterUnit unit, CrewReferenceData crewRef, CampaignEngine engine)
        {
            _unit = unit;
            _crewRef = crewRef;
            _engine = engine;
            RefreshRows();
        }

        public void RefreshRows()
        {
            _grid.Rows.Clear();
            if (_unit == null || _unit.Crew == null || _unit.Crew.Count == 0)
            {
                _grid.Rows.Add("-", "-", Loc.T("ui.crew_roster.empty_row"), "-", "-", "-", "-", "-", "-", "-", "-", "-", "-", "-", "-");
                return;
            }

            UnitCatalogEntry unitInfo = (_engine != null && _engine.Units != null) ? _engine.Units.Find(_unit.FullName) : null;
            for (int i = 0; i < _unit.Crew.Count; i++)
            {
                CrewMemberState m = _unit.Crew[i];
                string crewCountry = UiTheme.CountryFromHumanPath(m.HumanUnitPath, _unit.Country);
                string jobKey = m.Job;
                if (string.IsNullOrEmpty(jobKey) && unitInfo != null && unitInfo.CrewSlots != null && i < unitInfo.CrewSlots.Count)
                    jobKey = unitInfo.CrewSlots[i].Job;
                string rankZh = m.IsFreshRecruit ? Loc.T("common.recruit_short") : (_crewRef != null ? _crewRef.FormatRankZh(crewCountry, m.Rank, m.RankId) : m.Rank);
                string lvlZh = m.IsFreshRecruit ? Loc.T("common.pending_enlist") : CrewReferenceData.LevelIntToZh(m.Level);
                string awardsZh = m.IsFreshRecruit ? "-" : (_crewRef != null ? _crewRef.FormatAwardsListZh(m.AwardIds) : "-");
                int idx = _grid.Rows.Add(
                    i == 0 ? "★0" : i.ToString(),
                    CrewReferenceData.JobLabelZh(jobKey),
                    m.FullNameDisplay,
                    rankZh,
                    lvlZh,
                    m.IsFreshRecruit ? "-" : m.Leadership.ToString(),
                    m.IsFreshRecruit ? "-" : m.Driver.ToString(),
                    m.IsFreshRecruit ? "-" : m.Gunlayer.ToString(),
                    m.IsFreshRecruit ? "-" : m.Accuracy.ToString(),
                    m.IsFreshRecruit ? "-" : m.Scout.ToString(),
                    m.IsFreshRecruit ? "-" : m.Intelligence.ToString(),
                    m.IsFreshRecruit ? "-" : m.Experience.ToString(),
                    m.MissionsCarried,
                    m.Kills,
                    awardsZh);
                DataGridViewRow row = _grid.Rows[idx];
                row.Tag = m;
                UiTheme.SetCrewKillsCellTooltip(row, "Kills", m);
                ApplyRowColor(row, m, i);
            }
        }

        private static void ApplyRowColor(DataGridViewRow row, CrewMemberState m, int rowIndex)
        {
            if (m != null && m.IsFreshRecruit)
                row.DefaultCellStyle.BackColor = UiTheme.RowLightOlive;
            else if (rowIndex == 0)
                row.DefaultCellStyle.BackColor = UiTheme.RowLightBlue;
            else if (m != null && m.AwardIds != null && m.AwardIds.Count > 0)
                row.DefaultCellStyle.BackColor = UiTheme.RowLightYellow;
            else
                row.DefaultCellStyle.BackColor = Color.White;
        }

        private void OnMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            DataGridView.HitTestInfo hit = _grid.HitTest(e.X, e.Y);
            if (hit.Type == DataGridViewHitTestType.Cell && hit.RowIndex >= 0 && _grid.Rows[hit.RowIndex].Tag is CrewMemberState)
            {
                _dragStart = e.Location;
                _dragRow = hit.RowIndex;
            }
            else
            {
                _dragRow = -1;
            }
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if ((e.Button & MouseButtons.Left) == 0 || _dragRow < 0) return;
            Size db = SystemInformation.DragSize;
            Rectangle r = new Rectangle(_dragStart.X - db.Width / 2, _dragStart.Y - db.Height / 2, db.Width, db.Height);
            if (r.Contains(e.Location)) return;

            if (_dragRow >= _grid.Rows.Count) { _dragRow = -1; return; }
            CrewMemberState m = _grid.Rows[_dragRow].Tag as CrewMemberState;
            _dragRow = -1;
            if (m == null) return;
            try
            {
                _grid.DoDragDrop(m, DragDropEffects.Move);
            }
            finally
            {
                ClearHover();
            }
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            CrewMemberState src = e.Data.GetData(typeof(CrewMemberState)) as CrewMemberState;
            if (src == null) { e.Effect = DragDropEffects.None; return; }
            Point pt = _grid.PointToClient(new Point(e.X, e.Y));
            DataGridView.HitTestInfo hit = _grid.HitTest(pt.X, pt.Y);
            if (hit.Type != DataGridViewHitTestType.Cell || hit.RowIndex < 0)
            {
                e.Effect = DragDropEffects.None;
                ClearHover();
                return;
            }
            CrewMemberState dst = _grid.Rows[hit.RowIndex].Tag as CrewMemberState;
            if (dst == null || dst == src)
            {
                e.Effect = DragDropEffects.None;
                ClearHover();
                return;
            }
            e.Effect = DragDropEffects.Move;
            if (_hoverRow != hit.RowIndex)
            {
                ClearHover();
                _hoverRow = hit.RowIndex;
                _grid.Rows[_hoverRow].DefaultCellStyle.BackColor = Color.FromArgb(196, 224, 255);
            }
        }

        private void OnDragDrop(object sender, DragEventArgs e)
        {
            ClearHover();
            CrewMemberState src = e.Data.GetData(typeof(CrewMemberState)) as CrewMemberState;
            if (src == null || _unit == null || _unit.Crew == null) return;
            Point pt = _grid.PointToClient(new Point(e.X, e.Y));
            DataGridView.HitTestInfo hit = _grid.HitTest(pt.X, pt.Y);
            if (hit.Type != DataGridViewHitTestType.Cell || hit.RowIndex < 0) return;
            CrewMemberState dst = _grid.Rows[hit.RowIndex].Tag as CrewMemberState;
            if (dst == null || dst == src) return;

            int idxA = _unit.Crew.IndexOf(src);
            int idxB = _unit.Crew.IndexOf(dst);
            if (idxA < 0 || idxB < 0) return;
            if (_engine != null)
            {
                string msg;
                _engine.SwapCrewWithinUnit(_unit, src, dst, out msg);
            }
            else
            {
                string jA = src.Job;
                src.Job = dst.Job;
                dst.Job = jA;
                _unit.Crew[idxA] = dst;
                _unit.Crew[idxB] = src;
                for (int i = 0; i < _unit.Crew.Count; i++) _unit.Crew[i].SlotIndex = i;
                if (_unit.Crew.Count > 0 && !_unit.Crew[0].IsFreshRecruit && !string.IsNullOrEmpty(_unit.Crew[0].FirstName))
                    _unit.LeadPersonName = _unit.Crew[0].FullNameDisplay;
            }
            RefreshRows();
            if (CrewModified != null) CrewModified(this, EventArgs.Empty);
        }

        private void ClearHover()
        {
            if (_hoverRow >= 0 && _hoverRow < _grid.Rows.Count)
            {
                DataGridViewRow row = _grid.Rows[_hoverRow];
                ApplyRowColor(row, row.Tag as CrewMemberState, _hoverRow);
            }
            _hoverRow = -1;
        }
    }
}
