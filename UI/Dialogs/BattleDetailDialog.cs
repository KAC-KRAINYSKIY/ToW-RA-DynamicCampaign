using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Modal dialog opened by double-clicking any row in Tab 4's Battle History grid.
    /// Shows: (1) Lost &amp; Damaged player units, (2) Destroyed enemy heavy equipment,
    /// and (3) Fallen player personnel (including crews of completely destroyed units).
    /// </summary>
    public sealed class BattleDetailDialog : Form
    {
        private readonly CampaignState _state;
        private readonly BattleRecord _record;
        private readonly ResolvedBattleDetail _detail;
        private readonly CrewReferenceData _crewRef;

        private readonly DataGridView _gridUnits = UiTheme.CreateReadOnlyGrid();
        private readonly DataGridView _gridEnemy = UiTheme.CreateReadOnlyGrid();
        private readonly DataGridView _gridFallen = UiTheme.CreateReadOnlyGrid();

        public BattleDetailDialog(CampaignState state, BattleRecord record, CampaignStateStore store, string gameRoot)
        {
            _state = state;
            _record = record;
            _detail = BattleDetailResolver.Resolve(state, record, store);
            _crewRef = !string.IsNullOrEmpty(gameRoot)
                ? CrewReferenceData.Load(gameRoot, state != null ? state.OverlayModName : string.Empty)
                : null;

            string mapTitle = Loc.MapName(record.MapId, record.MapNameZh);
            Text = Loc.F("ui.battle_detail.title", record.Day, Loc.ModeShortLabel(record.Mode), mapTitle);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(1060, 700);
            MinimumSize = new Size(860, 560);
            Font = UiTheme.CreateFont(9f);
            BackColor = UiTheme.SurfaceLight;

            BuildUi(mapTitle);
            Populate();
        }

        private void BuildUi(string mapTitle)
        {
            // Dark Header Banner
            Panel top = new Panel
            {
                Dock = DockStyle.Top,
                Height = 62,
                BackColor = UiTheme.CardDark,
                Padding = new Padding(14, 8, 14, 8)
            };
            Label lblTitle = new Label
            {
                Dock = DockStyle.Top,
                Height = 24,
                ForeColor = _record.Victory ? UiTheme.GoldText : UiTheme.WarnText,
                Font = UiTheme.CreateFont(10.5f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = Loc.F(
                    "ui.battle_detail.header_title",
                    _record.Day,
                    Loc.ModeShortLabel(_record.Mode),
                    mapTitle,
                    Loc.T(_record.Victory ? "common.result.win" : "common.result.lose"))
            };
            Label lblSub = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Color.Gainsboro,
                Font = UiTheme.CreateFont(8.8f),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = Loc.F(
                    "ui.battle_detail.header_sub",
                    _record.PlayerDeployed, _record.PlayerLost, _record.PlayerDamaged,
                    _record.EnemyKills, _record.EnemyHumanKills, _record.EnemyVehicleKills, _record.EnemyEmplacedKills,
                    _record.PlayerMenLost, _record.PlayerVehiclesLost, _record.PlayerEmplacedLost,
                    _record.CapturedCount,
                    _record.MpEarned, _record.RpEarned, _record.ApEarned)
            };
            top.Controls.Add(lblSub);
            top.Controls.Add(lblTitle);

            // Bottom Footer Bar
            Panel bot = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 46,
                BackColor = UiTheme.BarLight,
                Padding = new Padding(12, 8, 12, 8)
            };
            Label lblNote = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(62, 74, 92),
                Font = UiTheme.CreateFont(8.6f),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = BuildFooterNote()
            };
            Button btnClose = UiTheme.MakeFlatButton(Loc.T("ui.battle_detail.btn_close"), 96, 30, UiTheme.AccentBlue);
            btnClose.Dock = DockStyle.Right;
            btnClose.DialogResult = DialogResult.OK;
            bot.Controls.Add(lblNote);
            bot.Controls.Add(btnClose);
            lblNote.BringToFront();

            // Main Split: Top (Units | Enemy Equipment) / Bottom (Fallen Personnel)
            SplitContainer splitMain = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                BackColor = UiTheme.SurfaceLight,
                SplitterWidth = 6
            };
            UiTheme.EnableDoubleBuffer(splitMain);

            SplitContainer splitTop = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                BackColor = UiTheme.SurfaceLight,
                SplitterWidth = 6
            };
            UiTheme.EnableDoubleBuffer(splitTop);

            // Top-Left: Lost & Damaged Player Units
            GroupBox grpUnits = new GroupBox
            {
                Text = Loc.F("ui.battle_detail.grp_units", _detail.LostUnits.Count, _detail.DamagedUnits.Count),
                Dock = DockStyle.Fill,
                Padding = new Padding(6),
                BackColor = UiTheme.SurfaceLight
            };
            ConfigureGrid(_gridUnits);
            AddCol(_gridUnits, "Outcome", Loc.T("ui.battle_detail.col_u_state"), 58, DataGridViewContentAlignment.MiddleCenter);
            AddCol(_gridUnits, "Id", Loc.T("ui.battle_detail.col_u_id"), 76, DataGridViewContentAlignment.MiddleLeft);
            AddCol(_gridUnits, "Name", Loc.T("ui.battle_detail.col_u_name"), 148, DataGridViewContentAlignment.MiddleLeft);
            AddCol(_gridUnits, "Vet", Loc.T("ui.battle_detail.col_u_vet"), 56, DataGridViewContentAlignment.MiddleCenter);
            AddCol(_gridUnits, "Crew", Loc.T("ui.battle_detail.col_u_crew"), 56, DataGridViewContentAlignment.MiddleCenter);
            AddCol(_gridUnits, "Detail", Loc.T("ui.battle_detail.col_u_detail"), 190, DataGridViewContentAlignment.MiddleLeft);
            grpUnits.Controls.Add(_gridUnits);

            // Top-Right: Destroyed Enemy Heavy Equipment
            GroupBox grpEnemy = new GroupBox
            {
                Text = Loc.T("ui.battle_detail.grp_enemy"),
                Dock = DockStyle.Fill,
                Padding = new Padding(6),
                BackColor = UiTheme.SurfaceLight
            };
            ConfigureGrid(_gridEnemy);
            AddCol(_gridEnemy, "Cat", Loc.T("ui.battle_detail.col_e_cat"), 82, DataGridViewContentAlignment.MiddleCenter);
            AddCol(_gridEnemy, "Model", Loc.T("ui.battle_detail.col_e_model"), 210, DataGridViewContentAlignment.MiddleLeft);
            AddCol(_gridEnemy, "Count", Loc.T("ui.battle_detail.col_e_count"), 58, DataGridViewContentAlignment.MiddleRight);
            grpEnemy.Controls.Add(_gridEnemy);

            splitTop.Panel1.Controls.Add(grpUnits);
            splitTop.Panel2.Controls.Add(grpEnemy);

            // Bottom: Fallen Personnel List
            GroupBox grpFallen = new GroupBox
            {
                Text = Loc.F("ui.battle_detail.grp_fallen", _detail.FallenSoldiers.Count),
                Dock = DockStyle.Fill,
                Padding = new Padding(6),
                BackColor = UiTheme.SurfaceLight
            };
            ConfigureGrid(_gridFallen);
            AddCol(_gridFallen, "Unit", Loc.T("ui.battle_detail.col_f_unit"), 170, DataGridViewContentAlignment.MiddleLeft);
            AddCol(_gridFallen, "Name", Loc.T("ui.battle_detail.col_f_name"), 145, DataGridViewContentAlignment.MiddleLeft);
            AddCol(_gridFallen, "Job", Loc.T("ui.battle_detail.col_f_job"), 76, DataGridViewContentAlignment.MiddleCenter);
            AddCol(_gridFallen, "Rank", Loc.T("ui.battle_detail.col_f_rank"), 86, DataGridViewContentAlignment.MiddleLeft);
            AddCol(_gridFallen, "Vet", Loc.T("ui.battle_detail.col_f_vet"), 56, DataGridViewContentAlignment.MiddleCenter);
            AddCol(_gridFallen, "Mis", Loc.T("ui.battle_detail.col_f_mis"), 62, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridFallen, "Kills", Loc.T("ui.battle_detail.col_f_kills"), 64, DataGridViewContentAlignment.MiddleRight);
            AddCol(_gridFallen, "Awards", Loc.T("ui.battle_detail.col_f_awards"), 210, DataGridViewContentAlignment.MiddleLeft);
            AddCol(_gridFallen, "Cause", Loc.T("ui.battle_detail.col_f_cause"), 98, DataGridViewContentAlignment.MiddleCenter);
            UiTheme.AttachCrewKillsTooltip(_gridFallen, "Kills");
            grpFallen.Controls.Add(_gridFallen);

            splitMain.Panel1.Controls.Add(splitTop);
            splitMain.Panel2.Controls.Add(grpFallen);

            Padding padWrap = new Padding(8);
            Panel body = new Panel { Dock = DockStyle.Fill, Padding = padWrap, BackColor = UiTheme.SurfaceLight };
            body.Controls.Add(splitMain);

            Controls.Add(body);
            Controls.Add(bot);
            Controls.Add(top);
            body.BringToFront();

            AcceptButton = btnClose;
            CancelButton = btnClose;

            bool initSplit = false;
            Shown += delegate
            {
                if (initSplit) return;
                initSplit = true;
                if (splitMain.Height > 120)
                {
                    int hMin1 = Math.Min(180, Math.Max(25, splitMain.Height / 4));
                    int hMin2 = Math.Min(180, Math.Max(25, splitMain.Height / 4));
                    int hMax = Math.Max(hMin1, splitMain.Height - hMin2 - splitMain.SplitterWidth);
                    int hTarget = Math.Max(hMin1, Math.Min(hMax, (int)(splitMain.Height * 0.46)));
                    splitMain.SplitterDistance = hTarget;
                    splitMain.Panel1MinSize = hMin1;
                    splitMain.Panel2MinSize = hMin2;
                }
                if (splitTop.Width > 160)
                {
                    int wMin1 = Math.Min(320, Math.Max(25, splitTop.Width / 3));
                    int wMin2 = Math.Min(240, Math.Max(25, splitTop.Width / 4));
                    int wMax = Math.Max(wMin1, splitTop.Width - wMin2 - splitTop.SplitterWidth);
                    int wTarget = Math.Max(wMin1, Math.Min(wMax, (int)(splitTop.Width * 0.62)));
                    splitTop.SplitterDistance = wTarget;
                    splitTop.Panel1MinSize = wMin1;
                    splitTop.Panel2MinSize = wMin2;
                }
            };
        }

        private string BuildFooterNote()
        {
            List<string> notes = new List<string>();
            if (_detail.FallenSoldiers.Count > 0 || _record.PlayerMenLost > 0)
            {
                if (_detail.UnnamedRecruitsLost > 0)
                    notes.Add(Loc.F("ui.battle_detail.note_unnamed_fallen", _detail.FallenSoldiers.Count, _detail.UnnamedRecruitsLost, _record.PlayerMenLost));
                else
                    notes.Add(Loc.F("ui.battle_detail.note_named_fallen", _detail.FallenSoldiers.Count));
            }
            if (!_detail.HasDetailedEnemyEquipment && (_record.EnemyVehicleKills > 0 || _record.EnemyEmplacedKills > 0))
            {
                notes.Add(Loc.T("ui.battle_detail.note_legacy_enemy"));
            }
            if (_detail.ReconstructedFromSnapshots)
            {
                notes.Add(Loc.T("ui.battle_detail.note_reconstructed"));
            }
            return notes.Count > 0 ? string.Join("   |   ", notes.ToArray()) : Loc.T("ui.battle_detail.note_clean");
        }

        private void Populate()
        {
            // 1. Units (Lost first, then Damaged)
            _gridUnits.Rows.Clear();
            foreach (BattleUnitLossRecord lu in _detail.LostUnits)
            {
                string crewStr = lu.CrewBefore > 0 ? string.Format("{0}→0", lu.CrewBefore) : "-";
                string detailStr = lu.BattlesSurvived > 0 || lu.Kills > 0
                    ? Loc.F("ui.battle_detail.lost_service_fmt", lu.BattlesSurvived, lu.Kills)
                    : Loc.T("ui.battle_detail.state_lost");
                if (!string.IsNullOrEmpty(lu.LeadPersonName))
                    detailStr = detailStr + " · " + lu.LeadPersonName;
                int idx = _gridUnits.Rows.Add(
                    Loc.T("ui.battle_detail.state_lost"),
                    string.IsNullOrEmpty(lu.UnitId) ? "-" : lu.UnitId,
                    Loc.LocalizedDisplayName(lu.DisplayName),
                    CrewReferenceData.LevelIntToZh(lu.VeteranLevel),
                    crewStr,
                    detailStr);
                _gridUnits.Rows[idx].DefaultCellStyle.BackColor = UiTheme.RowLightRed;
            }
            foreach (BattleUnitLossRecord du in _detail.DamagedUnits)
            {
                string crewStr = du.CrewBefore > 0 ? string.Format("{0}→{1}", du.CrewBefore, du.CrewAfter) : "-";
                string detailStr = string.IsNullOrEmpty(du.DamageSeverity)
                    ? du.DamageSummary
                    : (string.IsNullOrEmpty(du.DamageSummary) ? du.DamageSeverity : (du.DamageSeverity + ": " + du.DamageSummary));
                int idx = _gridUnits.Rows.Add(
                    Loc.T("ui.battle_detail.state_damaged"),
                    string.IsNullOrEmpty(du.UnitId) ? "-" : du.UnitId,
                    Loc.LocalizedDisplayName(du.DisplayName),
                    CrewReferenceData.LevelIntToZh(du.VeteranLevel),
                    crewStr,
                    string.IsNullOrEmpty(detailStr) ? "-" : detailStr);
                _gridUnits.Rows[idx].DefaultCellStyle.BackColor = UiTheme.RowLightOrange;
            }
            if (_gridUnits.Rows.Count == 0)
            {
                int idx = _gridUnits.Rows.Add("-", "-", Loc.T("ui.battle_detail.empty_units"), "-", "-", "-");
                _gridUnits.Rows[idx].DefaultCellStyle.ForeColor = Color.Gray;
            }

            // 2. Destroyed Enemy Heavy Equipment
            _gridEnemy.Rows.Clear();
            if (_detail.HasDetailedEnemyEquipment && _detail.DestroyedEnemyEquipment.Count > 0)
            {
                foreach (BattleDestroyedEquipmentRecord eq in _detail.DestroyedEnemyEquipment)
                {
                    _gridEnemy.Rows.Add(
                        LocalizeEquipmentCategory(eq.Classification, eq.Category),
                        Loc.LocalizedDisplayName(eq.DisplayName),
                        "×" + eq.Count);
                }
            }
            else if (_record.EnemyVehicleKills > 0 || _record.EnemyEmplacedKills > 0)
            {
                if (_record.EnemyVehicleKills > 0)
                {
                    int idx = _gridEnemy.Rows.Add(
                        Loc.T("ui.battle_detail.cat_vehicle"),
                        Loc.T("ui.battle_detail.legacy_model_veh"),
                        "×" + _record.EnemyVehicleKills);
                    _gridEnemy.Rows[idx].DefaultCellStyle.BackColor = UiTheme.RowLightYellow;
                }
                if (_record.EnemyEmplacedKills > 0)
                {
                    int idx = _gridEnemy.Rows.Add(
                        Loc.T("ui.battle_detail.cat_emplaced"),
                        Loc.T("ui.battle_detail.legacy_model_emp"),
                        "×" + _record.EnemyEmplacedKills);
                    _gridEnemy.Rows[idx].DefaultCellStyle.BackColor = UiTheme.RowLightYellow;
                }
            }
            else
            {
                int idx = _gridEnemy.Rows.Add("-", Loc.T("ui.battle_detail.empty_enemy"), "-");
                _gridEnemy.Rows[idx].DefaultCellStyle.ForeColor = Color.Gray;
            }

            // 3. Fallen Soldiers
            _gridFallen.Rows.Clear();
            foreach (BattleFallenSoldierRecord f in _detail.FallenSoldiers)
            {
                string country = !string.IsNullOrEmpty(f.Country) ? f.Country : (_state != null ? _state.PlayerFactionId : "rus");
                string rankDisp = _crewRef != null ? _crewRef.FormatRankZh(country, f.Rank, f.RankId) : (string.IsNullOrEmpty(f.Rank) ? "-" : f.Rank);
                string awardsDisp = _crewRef != null ? _crewRef.FormatAwardsListZh(f.AwardIds) : "-";
                string unitLabel = string.IsNullOrEmpty(f.UnitId)
                    ? Loc.LocalizedDisplayName(f.UnitDisplayName)
                    : string.Format("{0} ({1})", Loc.LocalizedDisplayName(f.UnitDisplayName), f.UnitId);

                int idx = _gridFallen.Rows.Add(
                    unitLabel,
                    string.IsNullOrEmpty(f.FullName) ? "-" : f.FullName,
                    string.IsNullOrEmpty(f.Job) ? "-" : CrewReferenceData.JobLabelZh(f.Job),
                    rankDisp,
                    CrewReferenceData.LevelIntToZh(f.Level),
                    f.MissionsCarried,
                    f.Kills,
                    awardsDisp,
                    Loc.T(f.UnitLost ? "ui.battle_detail.cause_unit_lost" : "ui.battle_detail.cause_kia"));

                DataGridViewRow row = _gridFallen.Rows[idx];
                CrewMemberState proxy = new CrewMemberState
                {
                    Kills = f.Kills,
                    HumanKills = f.HumanKills,
                    VehicleKills = f.VehicleKills,
                    LightVehicleKills = f.LightVehicleKills,
                    TankKills = f.TankKills,
                    SpgKills = f.SpgKills,
                    EmplacedKills = f.EmplacedKills,
                    Captures = f.Captures,
                    IsFreshRecruit = false
                };
                row.Tag = proxy;
                UiTheme.SetCrewKillsCellTooltip(row, "Kills", proxy);
                row.DefaultCellStyle.BackColor = f.UnitLost ? UiTheme.RowAlertRed : UiTheme.RowLightRed;
            }
            if (_gridFallen.Rows.Count == 0)
            {
                string emptyMsg = _record.PlayerMenLost > 0
                    ? Loc.F("ui.battle_detail.empty_fallen_unnamed", _record.PlayerMenLost)
                    : Loc.T("ui.battle_detail.empty_fallen");
                int idx = _gridFallen.Rows.Add("-", emptyMsg, "-", "-", "-", "-", "-", "-", "-");
                _gridFallen.Rows[idx].DefaultCellStyle.ForeColor = Color.Gray;
            }
        }

        private static string LocalizeEquipmentCategory(string classification, string fallbackCategory)
        {
            string c = (classification ?? string.Empty).Trim().ToLowerInvariant();
            if (c == "tanks" || c == "tank") return Loc.T("ui.battle_detail.cat_tank");
            if (c == "spg") return Loc.T("ui.battle_detail.cat_spg");
            if (c == "armoredcar" || c == "apc") return Loc.T("ui.battle_detail.cat_armoredcar");
            if (c == "car" || c == "truck") return Loc.T("ui.battle_detail.cat_car");
            if (c == "artillery") return Loc.T("ui.battle_detail.cat_artillery");
            if (c == "howitzer") return Loc.T("ui.battle_detail.cat_howitzer");
            if (c == "flak") return Loc.T("ui.battle_detail.cat_flak");
            if (c == "mortar") return Loc.T("ui.battle_detail.cat_mortar");
            if (c == "hmg" || c == "mg") return Loc.T("ui.battle_detail.cat_hmg");
            if (string.Equals(fallbackCategory, "Vehicle", StringComparison.OrdinalIgnoreCase))
                return Loc.T("ui.battle_detail.cat_vehicle");
            return Loc.T("ui.battle_detail.cat_emplaced");
        }

        private static void ConfigureGrid(DataGridView grid)
        {
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 250, 253);
            grid.ColumnHeadersHeight = 26;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
            grid.ShowCellToolTips = true;
        }

        private static void AddCol(DataGridView grid, string name, string header, float fillWeight, DataGridViewContentAlignment align)
        {
            DataGridViewTextBoxColumn col = new DataGridViewTextBoxColumn
            {
                Name = name,
                HeaderText = header,
                ReadOnly = true,
                MinimumWidth = 24,
                FillWeight = fillWeight,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            col.DefaultCellStyle.Alignment = align;
            grid.Columns.Add(col);
        }
    }
}
