using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Tab 1: Daily random battle briefing, launch game, and reroll map controls.
    /// </summary>
    public sealed class DailyBattleTab : UserControl
    {
        private readonly Label _lblMapTitle = new Label();
        private readonly TextBox _txtBattleBrief = new TextBox();
        private readonly Button _btnMainAction = new Button();
        private readonly Button _btnRerollMap = new Button();

        public event EventHandler MainActionRequested;
        public event EventHandler RerollRequested;

        public DailyBattleTab()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(16);
            BackColor = UiTheme.SurfaceLight;

            Panel card = new Panel
            {
                Dock = DockStyle.Top,
                Height = 68,
                BackColor = UiTheme.CardDark,
                Padding = new Padding(16, 12, 16, 12)
            };
            _lblMapTitle.Dock = DockStyle.Fill;
            _lblMapTitle.ForeColor = Color.White;
            _lblMapTitle.Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold);
            _lblMapTitle.TextAlign = ContentAlignment.MiddleLeft;
            card.Controls.Add(_lblMapTitle);

            Panel actions = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(0, 12, 0, 0) };

            _btnMainAction.Text = Loc.T("ui.daily.btn_launch");
            _btnMainAction.SetBounds(0, 12, 280, 42);
            _btnMainAction.BackColor = UiTheme.AccentGreen;
            _btnMainAction.ForeColor = Color.White;
            _btnMainAction.FlatStyle = FlatStyle.Flat;
            _btnMainAction.Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
            _btnMainAction.Click += delegate { if (MainActionRequested != null) MainActionRequested(this, EventArgs.Empty); };

            _btnRerollMap.Text = Loc.T("ui.daily.btn_reroll");
            _btnRerollMap.SetBounds(292, 12, 155, 42);
            _btnRerollMap.Click += delegate { if (RerollRequested != null) RerollRequested(this, EventArgs.Empty); };

            actions.Controls.AddRange(new Control[] { _btnMainAction, _btnRerollMap });

            _txtBattleBrief.Dock = DockStyle.Fill;
            _txtBattleBrief.Multiline = true;
            _txtBattleBrief.ReadOnly = true;
            _txtBattleBrief.ScrollBars = ScrollBars.Vertical;
            _txtBattleBrief.BackColor = Color.White;
            _txtBattleBrief.Font = new Font("Consolas", 10f);

            Controls.Add(_txtBattleBrief);
            Controls.Add(card);
            Controls.Add(actions);
            _txtBattleBrief.BringToFront();
        }

        public void Bind(
            CampaignState state,
            CampaignEngine engine,
            AiForcePlan enemyPlan,
            int usedCp,
            int capCp,
            int usedUnits,
            int capUnits,
            bool isGameRunning)
        {
            if (state == null || engine == null) return;
            bool overCap = usedCp > capCp || usedUnits > capUnits;
            bool isAttack = string.Equals(state.CurrentMode, "ATTACK", StringComparison.OrdinalIgnoreCase);
            string modeDisp = Loc.ModeLabel(state.CurrentMode);
            MapEntryDef map = engine.GetCurrentMap(state);
            string mapName = map != null ? Loc.MapName(map.Id, map.NameZh) : "-";
            string mapTerrain = map != null ? Loc.TerrainName(map.TerrainTag) : "-";

            _lblMapTitle.Text = map != null
                ? string.Format("Day {0} [{1}] — {2} ({3} · {4})", state.CurrentDay, modeDisp, mapName, mapTerrain, map.Id)
                : Loc.T("ui.daily.no_map");

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("══════════════════════════════════════════════════════════════");
            sb.AppendLine(Loc.F("ui.daily.line_campaign", state.CampaignName));
            if (engine.Theater != null)
                sb.AppendLine(Loc.F("ui.daily.line_theater", Loc.TheaterName(engine.Theater.Id, engine.Theater.NameZh)));
            sb.AppendLine(Loc.F("ui.daily.line_factions",
                Loc.FactionName(engine.PlayerFaction.Id, engine.PlayerFaction.NameZh),
                Loc.FactionName(engine.EnemyFaction.Id, engine.EnemyFaction.NameZh),
                state.Difficulty));
            sb.AppendLine("══════════════════════════════════════════════════════════════");
            sb.AppendLine();
            sb.AppendLine(Loc.F("ui.daily.line_map", mapName, map != null ? map.Id : "-", mapTerrain));
            sb.AppendLine(Loc.T(isAttack ? "ui.daily.line_mode_attack" : "ui.daily.line_mode_defense"));
            sb.AppendLine(Loc.F("ui.daily.line_enemy",
                enemyPlan != null ? Loc.DoctrineLabel(enemyPlan.DoctrineName) : "-",
                enemyPlan != null ? enemyPlan.Units.Count : 0));
            sb.AppendLine();
            sb.AppendLine(Loc.F("ui.daily.line_player",
                usedUnits, capUnits, usedCp, capCp, Loc.T(overCap ? "ui.daily.over_cap_warn" : "ui.daily.cap_ok")));

            int armedSup = 0;
            foreach (SupportSlot s in state.Supports) if (s.Charges > 0) armedSup++;
            sb.AppendLine(Loc.F("ui.daily.line_support", armedSup));

            if (isGameRunning)
            {
                sb.AppendLine(Loc.F("ui.daily.state_running", state.CurrentDay));
                _btnMainAction.Text = Loc.F("ui.daily.btn_running", state.CurrentDay);
                _btnMainAction.BackColor = UiTheme.AccentSlate;
                _btnMainAction.Enabled = false;
                _btnRerollMap.Enabled = false;
            }
            else if (state.CurrentMissionGenerated)
            {
                sb.AppendLine(Loc.F("ui.daily.state_ready_settle", state.CurrentDay));
                _btnMainAction.Text = Loc.T("ui.daily.btn_settle");
                _btnMainAction.BackColor = UiTheme.AccentAmber;
                _btnMainAction.Enabled = true;
                _btnRerollMap.Enabled = true;
            }
            else
            {
                _btnMainAction.Text = Loc.T("ui.daily.btn_launch");
                _btnMainAction.BackColor = UiTheme.AccentGreen;
                _btnMainAction.Enabled = true;
                _btnRerollMap.Enabled = true;
            }

            _txtBattleBrief.Text = sb.ToString();
        }
    }
}
