using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Top-level coordinator window for Dynamic Conquest.
    /// Hosts the header/resource bar, status bar, game process watcher, and 4 modular Tab UserControls:
    /// DailyBattleTab, TechTreeTab, RosterTab, and HistoryTab.
    /// </summary>
    public sealed class MainForm : Form
    {
        private readonly string _gameRoot;
        private readonly string _appRoot;
        private readonly string _userDataRoot;
        private readonly string _dataRoot;
        private readonly CampaignStateStore _store;
        private readonly MissionAssembler _assembler;

        private CampaignState _state;
        private CampaignEngine _engine;
        private UnitCatalog _catalog;
        private AiForcePlan _previewEnemy;

        // Header & status bar
        private readonly ComboBox _cmbCampaigns = new ComboBox();
        private readonly Label _lblDayMode = new Label();
        private readonly Label _lblResources = new Label();
        private readonly Label _lblDeployCap = new Label();
        private readonly Label _lblStatus = new Label();

        // Modular tab controls
        private readonly DailyBattleTab _dailyTab = new DailyBattleTab();
        private readonly TechTreeTab _techTab = new TechTreeTab();
        private readonly RosterTab _rosterTab = new RosterTab();
        private readonly HistoryTab _historyTab = new HistoryTab();

        private readonly Timer _gameWatchTimer = new Timer();
        private Process _gameProcess;
        private int _postSkillsFlushTicks;
        private int _restartAbortTicks;
        private bool _restartedMidBattle;
        private bool _suppressEvents;

        public MainForm(string gameRoot, string appRoot)
            : this(gameRoot, appRoot, AppEnvironment.ResolveUserDataRoot(appRoot))
        {
        }

        public MainForm(string gameRoot, string appRoot, string userDataRoot)
        {
            _gameRoot = gameRoot;
            _appRoot = appRoot;
            _userDataRoot = string.IsNullOrEmpty(userDataRoot) ? AppEnvironment.ResolveUserDataRoot(appRoot) : userDataRoot;
            _dataRoot = Path.Combine(appRoot, "Data");
            _store = new CampaignStateStore(Path.Combine(_userDataRoot, "saves"));
            _assembler = new MissionAssembler(gameRoot, Path.Combine(_userDataRoot, "backups"));

            FactionData.EnsureDefaultDataFiles(_dataRoot);

            Text = Loc.T("ui.main.title");
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1240, 780);
            MinimumSize = new Size(1060, 680);
            Font = UiTheme.CreateFont(9f);

            BuildLayout();
            WireTabEvents();

            _gameWatchTimer.Interval = 1200;
            _gameWatchTimer.Tick += OnGameWatchTick;
            FormClosing += delegate { _gameWatchTimer.Stop(); };
            LoadCampaignListAndActivate(null);
        }

        private void BuildLayout()
        {
            Panel header = new Panel { Dock = DockStyle.Top, Width = ClientSize.Width, Height = 82, BackColor = UiTheme.HeaderDark };

            Label lblC = new Label { Text = Loc.T("ui.main.lbl_campaign"), ForeColor = Color.Gainsboro, AutoSize = true, Left = 14, Top = 14 };
            _cmbCampaigns.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbCampaigns.SetBounds(84, 10, 240, 24);
            _cmbCampaigns.SelectedIndexChanged += OnCampaignComboChanged;

            Button btnNew = MakeHeaderButton(Loc.T("ui.main.btn_new"), 332, 9, 98, Color.FromArgb(46, 125, 82));
            btnNew.Click += OnNewCampaign;

            Button btnRollback = MakeHeaderButton(Loc.T("ui.main.btn_rollback"), 436, 9, 86, UiTheme.AccentSlate);
            btnRollback.Click += OnRollbackSnapshot;

            Button btnModManager = MakeHeaderButton(Loc.T("ui.main.btn_mod_manager"), 528, 9, 104, UiTheme.AccentBlue);
            btnModManager.Click += OnOpenModManager;

            Button btnDelete = MakeHeaderButton(Loc.T("ui.main.btn_delete"), 638, 9, 68, Color.FromArgb(100, 56, 56));
            btnDelete.Click += OnDeleteCampaign;

            Label lblLang = new Label { Text = Loc.T("ui.main.lbl_lang"), ForeColor = Color.Gainsboro, AutoSize = true, Left = 1070, Top = 14, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            ComboBox cmbLang = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            cmbLang.SetBounds(1118, 10, 108, 24);
            List<LanguageInfo> langs = Loc.GetAvailableLanguages(_appRoot);
            int curLangIdx = 0;
            for (int i = 0; i < langs.Count; i++)
            {
                cmbLang.Items.Add(langs[i]);
                if (string.Equals(langs[i].Code, Loc.CurrentLanguage, StringComparison.OrdinalIgnoreCase))
                    curLangIdx = i;
            }
            if (cmbLang.Items.Count > 0) cmbLang.SelectedIndex = curLangIdx;
            cmbLang.SelectedIndexChanged += delegate
            {
                LanguageInfo sel = cmbLang.SelectedItem as LanguageInfo;
                if (sel == null || string.Equals(sel.Code, Loc.CurrentLanguage, StringComparison.OrdinalIgnoreCase)) return;
                Loc.SaveConfig(_userDataRoot, _gameRoot, sel.Code);
                if (MessageBox.Show(this, Loc.F("msg.lang_switched_body", sel.DisplayName), Loc.T("msg.lang_switched_title"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    Application.Restart();
                }
            };

            _lblDayMode.SetBounds(14, 46, 290, 26);
            _lblDayMode.ForeColor = Color.FromArgb(255, 214, 102);
            _lblDayMode.Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);

            _lblResources.SetBounds(316, 46, 480, 26);
            _lblResources.ForeColor = UiTheme.MintText;
            _lblResources.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);

            _lblDeployCap.SetBounds(805, 46, 420, 26);
            _lblDeployCap.ForeColor = UiTheme.SkyText;
            _lblDeployCap.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            _lblDeployCap.TextAlign = ContentAlignment.MiddleRight;
            _lblDeployCap.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            header.Controls.AddRange(new Control[] { lblC, _cmbCampaigns, btnNew, btnRollback, btnModManager, btnDelete, lblLang, cmbLang, _lblDayMode, _lblResources, _lblDeployCap });
            Controls.Add(header);

            Panel statusBar = new Panel { Dock = DockStyle.Bottom, Height = 28, BackColor = UiTheme.StatusBarBg };
            _lblStatus.Dock = DockStyle.Fill;
            _lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            _lblStatus.Padding = new Padding(10, 0, 10, 0);
            string statusText = Loc.F("ui.main.status_ready", _gameRoot);
            if (!string.Equals(_userDataRoot, _appRoot, StringComparison.OrdinalIgnoreCase))
                statusText += Loc.F("msg.fallback_userdata_status", _userDataRoot);
            _lblStatus.Text = statusText;
            statusBar.Controls.Add(_lblStatus);
            Controls.Add(statusBar);

            TabControl tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(WrapTab(Loc.T("ui.main.tab_daily"), _dailyTab));
            tabs.TabPages.Add(WrapTab(Loc.T("ui.main.tab_tech"), _techTab));
            tabs.TabPages.Add(WrapTab(Loc.T("ui.main.tab_roster"), _rosterTab));
            tabs.TabPages.Add(WrapTab(Loc.T("ui.main.tab_history"), _historyTab));
            Controls.Add(tabs);
            tabs.BringToFront();
        }

        private static TabPage WrapTab(string title, Control content)
        {
            TabPage page = new TabPage(title);
            page.UseVisualStyleBackColor = false;
            page.BackColor = UiTheme.SurfaceLight;
            page.Controls.Add(content);
            return page;
        }

        private static Button MakeHeaderButton(string text, int x, int y, int w, Color bg)
        {
            Button btn = UiTheme.MakeFlatButton(text, w, 27, bg);
            btn.Left = x;
            btn.Top = y;
            return btn;
        }

        private void WireTabEvents()
        {
            _dailyTab.MainActionRequested += OnMainActionClick;
            _dailyTab.RerollRequested += OnRerollMap;

            _techTab.UnlockNodeRequested += delegate(object s, TechNodeEventArgs e) { TryUnlockNode(e.Node); };

            _rosterTab.BuyUnitRequested += OnBuyUnit;
            _rosterTab.DeployToggled += OnDeployToggled;
            _rosterTab.ReinforceAllRequested += OnReinforceAll;
            _rosterTab.RepairAllRequested += OnRepairAll;
            _rosterTab.ReinforceSelectedRequested += OnReinforceSelected;
            _rosterTab.RepairSelectedRequested += OnRepairSelected;
            _rosterTab.DismissSelectedRequested += OnDismissSelected;
            _rosterTab.OpenCrewDetailRequested += OnOpenCrewDetail;
            _rosterTab.OpenCrewTransferRequested += OnOpenCrewTransfer;
            _rosterTab.EditVehicleNumberRequested += OnEditVehicleNumber;
            _rosterTab.LoadSupportRequested += OnLoadSupportCharge;
        }

        private void LoadCampaignListAndActivate(string selectCampaignId)
        {
            _suppressEvents = true;
            _cmbCampaigns.Items.Clear();
            List<CampaignState> all = _store.ListAll();
            int selIdx = -1;
            for (int i = 0; i < all.Count; i++)
            {
                _cmbCampaigns.Items.Add(new ComboItem(all[i].CampaignId, Loc.F("ui.main.campaign_item", all[i].CampaignName, all[i].CurrentDay, all[i].PlayerFactionId)));
                if (selectCampaignId != null && string.Equals(all[i].CampaignId, selectCampaignId, StringComparison.OrdinalIgnoreCase))
                    selIdx = i;
            }
            if (all.Count > 0)
            {
                if (selIdx < 0) selIdx = 0;
                _cmbCampaigns.SelectedIndex = selIdx;
                _suppressEvents = false;
                ActivateCampaign(all[selIdx]);
            }
            else
            {
                _suppressEvents = false;
                _catalog = UnitCatalog.Load(_gameRoot, string.Empty);
                FactionConfig rus = FactionData.LoadFaction(_dataRoot, "RUS");
                TheaterConfig east = FactionData.LoadTheater(_dataRoot, "eastern_front");
                CampaignState first = CampaignEngine.CreateNewCampaign(Loc.T("msg.default_campaign_rus"), "eastern_front", "RUS", "GER", "Normal", "", _catalog, rus, east, _gameRoot);
                _store.Save(first, true);
                LoadCampaignListAndActivate(first.CampaignId);
            }
        }

        private void ActivateCampaign(CampaignState st)
        {
            _state = st;
            _catalog = UnitCatalog.Load(_gameRoot, st.OverlayModName);
            FactionConfig pFac = FactionData.LoadFaction(_dataRoot, st.PlayerFactionId);
            FactionConfig eFac = FactionData.LoadFaction(_dataRoot, st.EnemyFactionId);
            TheaterConfig th = FactionData.LoadTheater(_dataRoot, st.TheaterId);
            _engine = new CampaignEngine(_catalog, pFac, eFac, th);
            _engine.SyncRosterCosts(_state);
            bool jobsFixed = false;
            if (_state.Roster != null)
            {
                foreach (RosterUnit u in _state.Roster)
                {
                    if (CrewTransferService.BackfillMissingCrewJobs(u, _catalog))
                        jobsFixed = true;
                }
            }
            bool supSynced = _engine.SyncUnlockedSupportSlots(_state);
            if (AiDirector.EnsureEnemyTechInitialized(_state, _engine.EnemyFaction, _catalog) || jobsFixed || supSynced)
                _store.Save(_state, false);
            _previewEnemy = _engine.BuildEnemyForce(_state);
            RefreshAllUi();
        }

        private void RefreshAllUi()
        {
            if (_state == null || _engine == null) return;
            _previewEnemy = _engine.BuildEnemyForce(_state);

            string modeDisp = Loc.ModeLabel(_state.CurrentMode);
            _lblDayMode.Text = Loc.F("ui.main.day_mode", _state.CurrentDay, modeDisp, _state.TotalWins, _state.TotalLosses);
            _lblResources.Text = Loc.F("ui.main.resources", _state.Mp, _state.Rp, _state.Ap);

            int usedCp, usedUnits;
            _engine.GetCurrentDeployedUsage(_state, out usedCp, out usedUnits);
            int capCp = _engine.GetDeployCapPoints(_state);
            int capUnits = _engine.GetDeployCapUnits(_state);
            bool overCap = usedCp > capCp || usedUnits > capUnits;

            _lblDeployCap.Text = Loc.F("ui.main.deploy_cap", usedCp, capCp, usedUnits, capUnits, overCap ? Loc.T("ui.main.over_cap_tag") : "");
            _lblDeployCap.ForeColor = overCap ? UiTheme.WarnText : UiTheme.SkyText;

            bool isGameRunning = _gameProcess != null && !_gameProcess.HasExited;
            _dailyTab.Bind(_state, _engine, _previewEnemy, usedCp, capCp, usedUnits, capUnits, isGameRunning);
            _techTab.Bind(_state, _engine);
            _rosterTab.Bind(_state, _engine, _catalog, usedCp, capCp, usedUnits, capUnits);
            _historyTab.Bind(_state, _store, _gameRoot);
        }

        // --- Campaign Header Handlers ---

        private void OnCampaignComboChanged(object sender, EventArgs e)
        {
            if (_suppressEvents) return;
            ComboItem item = _cmbCampaigns.SelectedItem as ComboItem;
            if (item == null) return;
            CampaignState loaded = _store.Load(item.Key);
            if (loaded != null) ActivateCampaign(loaded);
        }

        private void OnNewCampaign(object sender, EventArgs e)
        {
            using (NewCampaignDialog dlg = new NewCampaignDialog(_gameRoot))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                UnitCatalog cat = UnitCatalog.Load(_gameRoot, dlg.OverlayModName);
                FactionConfig pFac = FactionData.LoadFaction(_dataRoot, dlg.PlayerFactionId);
                string theaterId = dlg.TheaterId;
                TheaterConfig th = FactionData.LoadTheater(_dataRoot, theaterId);
                CampaignState st = CampaignEngine.CreateNewCampaign(
                    dlg.CampaignName, theaterId, dlg.PlayerFactionId, dlg.EnemyFactionId,
                    dlg.Difficulty, dlg.OverlayModName, cat, pFac, th, _gameRoot);
                _store.Save(st, true);
                LoadCampaignListAndActivate(st.CampaignId);
                SetStatus(Loc.F("ui.main.status_new_campaign", st.CampaignName));
            }
        }

        private void OnRollbackSnapshot(object sender, EventArgs e)
        {
            if (_state == null) return;
            List<int> days = _store.ListSnapshotDays(_state.CampaignId);
            if (days.Count == 0) { MessageBox.Show(this, Loc.T("msg.no_snapshot"), Loc.T("msg.tip")); return; }
            int targetDay = days[days.Count - 1];
            if (targetDay == _state.CurrentDay && days.Count >= 2) targetDay = days[days.Count - 2];

            if (MessageBox.Show(this, Loc.F("msg.confirm_rollback", targetDay), Loc.T("msg.confirm_rollback_title"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            CampaignState snap = _store.LoadSnapshot(_state.CampaignId, targetDay);
            if (snap != null)
            {
                _store.Save(snap, false);
                ActivateCampaign(snap);
                SetStatus(Loc.F("ui.main.status_rollback", targetDay));
            }
        }

        private void OnOpenModManager(object sender, EventArgs e)
        {
            using (ModManagerDialog dlg = new ModManagerDialog(_gameRoot, Path.Combine(_userDataRoot, "backups")))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    SetStatus(dlg.ResultMessage);
                    if (_state != null)
                        ActivateCampaign(_state);
                }
            }
        }

        private void OnDeleteCampaign(object sender, EventArgs e)
        {
            if (_state == null) return;
            if (MessageBox.Show(this, Loc.F("msg.confirm_delete_campaign", _state.CampaignName), Loc.T("msg.confirm_delete_title"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            _store.DeleteCampaign(_state.CampaignId);
            LoadCampaignListAndActivate(null);
        }

        // --- Tab 1: Battle Launch & Watch ---

        private void OnRerollMap(object sender, EventArgs e)
        {
            if (_state == null) return;
            CampaignEngine.RollDailyBattle(_state, _engine.Theater, _gameRoot, true);
            _store.Save(_state, false);
            RefreshAllUi();
            SetStatus(Loc.F("ui.main.status_reroll", _state.CurrentMapId));
        }

        private void OnMainActionClick(object sender, EventArgs e)
        {
            if (_state == null || _engine == null) return;
            if (_state.CurrentMissionGenerated) OnSyncBattleResult(sender, e);
            else RunGenerateMission(true);
        }

        private void RunGenerateMission(bool launchAfter)
        {
            if (_state == null || _engine == null) return;

            int usedCp, usedUnits;
            _engine.GetCurrentDeployedUsage(_state, out usedCp, out usedUnits);
            if (usedUnits == 0)
            {
                MessageBox.Show(this, Loc.T("msg.no_deploy_units"), Loc.T("msg.cannot_launch_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (usedCp > _engine.GetDeployCapPoints(_state) || usedUnits > _engine.GetDeployCapUnits(_state))
            {
                MessageBox.Show(this, Loc.T("msg.over_deploy_cap"), Loc.T("msg.over_deploy_cap_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string writeErr;
            if (!AppEnvironment.CanWriteToGameRoot(_gameRoot, out writeErr))
            {
                MessageBox.Show(
                    this,
                    Loc.F("msg.game_root_not_writable", writeErr),
                    Loc.T("msg.game_root_not_writable_title"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }
            if (MissionAssembler.IsGameRunning(_gameRoot))
            {
                if (MessageBox.Show(this, Loc.T("msg.game_running_launch"), Loc.T("msg.game_running_title"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    return;
            }

            try
            {
                MapEntryDef map = _engine.GetCurrentMap(_state);
                _state.LastMissionSaveWatermark = BattleResultSync.CaptureSaveWatermark(_gameRoot, MissionAssembler.CampaignSid);
                MissionBuildResult res = _assembler.BuildMission(_state, _engine, map, _previewEnemy, true);
                _state.CurrentMissionGenerated = true;
                _store.Save(_state, true);

                if (launchAfter) LaunchDirectAndWatch(res.DayFolder);
                else
                {
                    RefreshAllUi();
                    SetStatus(Loc.F("ui.main.status_generated", res.DayDisplayName, res.MissionXmlPath));
                }
            }
            catch (Exception ex)
            {
                RefreshAllUi();
                MessageBox.Show(this, Loc.F("msg.launch_failed", ex.Message), Loc.T("msg.error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void LaunchDirectAndWatch(string dayFolder)
        {
            _postSkillsFlushTicks = 0;
            _restartAbortTicks = 0;
            _restartedMidBattle = false;
            _gameProcess = MissionAssembler.LaunchMissionDirect(_gameRoot, dayFolder);
            _gameWatchTimer.Start();
            RefreshAllUi();
            SetStatus(Loc.F("ui.main.status_launched",
                _state.CurrentDay, MissionAssembler.CampaignSid, dayFolder));
        }

        private void CloseGameProcessCleanly(bool allowForceKill)
        {
            try
            {
                bool sentClose = _gameProcess.CloseMainWindow();
                if ((!sentClose || !_gameProcess.WaitForExit(1800)) && allowForceKill)
                {
                    _gameProcess.Kill();
                    _gameProcess.WaitForExit(2000);
                }
            }
            catch { }
        }

        private void OnGameWatchTick(object sender, EventArgs e)
        {
            if (_gameProcess == null)
            {
                _gameWatchTimer.Stop();
                return;
            }
            bool exited = false;
            try { exited = _gameProcess.HasExited; }
            catch { exited = true; }

            if (!exited && _state != null)
            {
                if (BattleResultSync.HasPostSkillsSaveSinceWatermark(_gameRoot, MissionAssembler.CampaignSid, _state.LastMissionSaveWatermark))
                {
                    _restartAbortTicks = 0;
                    _postSkillsFlushTicks++;
                    if (_postSkillsFlushTicks >= 2)
                    {
                        CloseGameProcessCleanly(true);
                        exited = true;
                    }
                }
                else
                {
                    // Detect in-game Restart / exit to briefing:
                    //   - startCount >= 2 is a definitive mid-battle Restart -> close cleanly immediately.
                    //   - destroyCount >= 1 with no new post-battle save means Mission.destroy() ran
                    //     (on Restart ToW:RA returns to the briefing screen and never emits a 2nd START MISSION).
                    //     Wait 3 ticks (~3.6s) to allow any async autoend_ebs_* flush, then force-close if needed
                    //     because java.exe often ignores CloseMainWindow() (WM_CLOSE) on the briefing screen.
                    int destroyCount, startCount;
                    BattleResultSync.ReadMissionLogLifecycle(_gameRoot, out destroyCount, out startCount);
                    bool hasNewSave = BattleResultSync.HasNewSaveSinceWatermark(_gameRoot, MissionAssembler.CampaignSid, _state.LastMissionSaveWatermark);
                    if (!hasNewSave && startCount >= 2)
                    {
                        _restartedMidBattle = true;
                        CloseGameProcessCleanly(true);
                        exited = true;
                    }
                    else if (!hasNewSave && destroyCount >= 1)
                    {
                        _restartAbortTicks++;
                        if (_restartAbortTicks >= 3)
                        {
                            _restartedMidBattle = true;
                            CloseGameProcessCleanly(true);
                            try { exited = _gameProcess.HasExited; } catch { exited = true; }
                        }
                    }
                    else
                    {
                        _restartAbortTicks = 0;
                    }
                }
            }

            if (!exited) return;

            _gameWatchTimer.Stop();
            _postSkillsFlushTicks = 0;
            _restartAbortTicks = 0;
            bool wasRestart = _restartedMidBattle;
            _restartedMidBattle = false;
            try { _gameProcess.Dispose(); } catch { }
            _gameProcess = null;

            bool newSaveAfterExit = _state != null && BattleResultSync.HasNewSaveSinceWatermark(_gameRoot, MissionAssembler.CampaignSid, _state.LastMissionSaveWatermark);
            if (_state != null && wasRestart && !newSaveAfterExit)
            {
                _state.CurrentMissionGenerated = false;
                _store.Save(_state, false);
                RefreshAllUi();
                Activate();
                BringToFront();
                SetStatus(Loc.F("ui.main.status_restarted", _state.CurrentDay));
                return;
            }

            RefreshAllUi();
            Activate();
            BringToFront();

            if (newSaveAfterExit)
            {
                SetStatus(Loc.F("ui.main.status_auto_settle", _state.CurrentDay));
                OnSyncBattleResult(this, EventArgs.Empty);
            }
            else if (_state != null)
            {
                SetStatus(Loc.T("ui.main.status_exited_no_save"));
            }
        }

        private void OnSyncBattleResult(object sender, EventArgs e)
        {
            if (_state == null || _engine == null) return;
            AfterActionReport report = BattleResultSync.ScanAndBuildReport(_state, _engine, _gameRoot, null);
            using (AfterActionDialog dlg = new AfterActionDialog(_state, _engine, _gameRoot, report))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                BattleResultSync.ApplyAfterAction(_state, _engine, dlg.Report, _gameRoot, dlg.AdvanceToNextDay);
                _store.Save(_state, true);
                RefreshAllUi();
                SetStatus(dlg.AdvanceToNextDay
                    ? Loc.F("ui.main.status_settled_next", _state.CurrentDay)
                    : Loc.T("ui.main.status_settled_stay"));
            }
        }

        // --- Tab 2: Tech Tree ---

        private void TryUnlockNode(TechNodeDef node)
        {
            if (node == null || _state == null || _engine == null) return;
            string msg;
            if (_engine.UnlockTech(_state, node.Id, out msg))
            {
                _store.Save(_state, false);
                RefreshAllUi();
                SetStatus(msg);
            }
            else
            {
                SetStatus(msg);
                MessageBox.Show(this, msg, Loc.T("msg.cannot_research_title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        // --- Tab 3: Roster & Supports ---

        private void OnBuyUnit(object sender, TechNodeEventArgs e)
        {
            if (e == null || e.Node == null || _state == null || _engine == null) return;
            string msg;
            if (_engine.BuyUnit(_state, e.Node, e.UnitEntry, out msg))
            {
                _store.Save(_state, false);
                RefreshAllUi();
                SetStatus(msg);
            }
            else
            {
                MessageBox.Show(this, msg, Loc.T("msg.cannot_recruit_title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void RefreshDeployStatusOnly()
        {
            if (_state == null || _engine == null) return;
            int usedCp, usedUnits;
            _engine.GetCurrentDeployedUsage(_state, out usedCp, out usedUnits);
            int capCp = _engine.GetDeployCapPoints(_state);
            int capUnits = _engine.GetDeployCapUnits(_state);
            bool overCap = usedCp > capCp || usedUnits > capUnits;

            _lblDeployCap.Text = Loc.F("ui.main.deploy_cap", usedCp, capCp, usedUnits, capUnits, overCap ? Loc.T("ui.main.over_cap_tag") : "");
            _lblDeployCap.ForeColor = overCap ? UiTheme.WarnText : UiTheme.SkyText;
            _rosterTab.UpdateDeployCapMeter(usedCp, capCp, usedUnits, capUnits);

            _previewEnemy = _engine.BuildEnemyForce(_state);
            bool isGameRunning = _gameProcess != null && !_gameProcess.HasExited;
            _dailyTab.Bind(_state, _engine, _previewEnemy, usedCp, capCp, usedUnits, capUnits, isGameRunning);
        }

        private void OnDeployToggled(object sender, RosterDeployToggleEventArgs e)
        {
            if (e == null || e.Unit == null || _state == null) return;
            if (e.Deployed && e.Unit.Status == "Damaged")
            {
                MessageBox.Show(this, Loc.T("msg.deploy_blocked_damaged"), Loc.T("msg.tip"));
                _rosterTab.UpdateSingleUnitRow(e.Unit);
                return;
            }
            if (e.Deployed && e.Unit.CurrentCrew <= 0)
            {
                MessageBox.Show(this, Loc.F("msg.deploy_blocked_empty", e.Unit.MaxCrew), Loc.T("msg.tip"));
                _rosterTab.UpdateSingleUnitRow(e.Unit);
                return;
            }
            e.Unit.Deployed = e.Deployed;
            _store.Save(_state, false);
            _rosterTab.UpdateSingleUnitRow(e.Unit);
            RefreshDeployStatusOnly();
        }

        private void OnReinforceSelected(object sender, EventArgs e)
        {
            RosterUnit u = _rosterTab.SelectedUnit;
            if (u == null) return;
            string msg;
            if (_engine.ReinforceCrew(_state, u, out msg)) { _store.Save(_state, false); RefreshAllUi(); SetStatus(msg); }
            else MessageBox.Show(this, msg, Loc.T("msg.reinforce_title"));
        }

        private void OnRepairSelected(object sender, EventArgs e)
        {
            RosterUnit u = _rosterTab.SelectedUnit;
            if (u == null) return;
            string msg;
            if (_engine.RepairUnit(_state, u, out msg)) { _store.Save(_state, false); RefreshAllUi(); SetStatus(msg); }
            else MessageBox.Show(this, msg, Loc.T("msg.repair_title"));
        }

        private void OnReinforceAll(object sender, EventArgs e)
        {
            int count = 0;
            foreach (RosterUnit u in _state.Roster)
            {
                string msg;
                if (_engine.ReinforceCrew(_state, u, out msg)) count++;
            }
            _store.Save(_state, false);
            RefreshAllUi();
            SetStatus(Loc.F("ui.main.status_refill_all", count));
        }

        private void OnRepairAll(object sender, EventArgs e)
        {
            int count = 0;
            foreach (RosterUnit u in _state.Roster)
            {
                string msg;
                if (_engine.RepairUnit(_state, u, out msg)) count++;
            }
            _store.Save(_state, false);
            RefreshAllUi();
            SetStatus(Loc.F("ui.main.status_repair_all", count));
        }

        private void OnDismissSelected(object sender, EventArgs e)
        {
            RosterUnit u = _rosterTab.SelectedUnit;
            if (u == null) return;
            if (MessageBox.Show(this, Loc.F("msg.confirm_dismiss", u.DisplayName, u.Id), Loc.T("msg.confirm_dismiss_title"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            int refundRp, refundMp;
            if (_engine.DismissUnit(_state, u.Id, out refundRp, out refundMp))
            {
                _store.Save(_state, false);
                RefreshAllUi();
                SetStatus(Loc.F("ui.main.status_dismissed", u.DisplayName, refundRp, refundMp));
            }
        }

        private void OnEditVehicleNumber(object sender, EventArgs e)
        {
            RosterUnit u = _rosterTab.SelectedUnit;
            if (u == null || !BattleResultSync.IsVehicleUnit(u.Classification, u.FullName)) return;

            string dispName = Loc.LocalizedDisplayName(u.DisplayName);
            using (Form dlg = new Form())
            {
                dlg.Text = Loc.F("ui.roster.veh_num_dlg_title", dispName, u.Id);
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.ClientSize = new Size(400, 146);
                dlg.Font = UiTheme.CreateFont(9f);

                Label lbl = new Label
                {
                    Text = Loc.T("ui.roster.veh_num_dlg_prompt"),
                    Left = 14,
                    Top = 14,
                    Width = 372,
                    Height = 36
                };
                TextBox txt = new TextBox
                {
                    Left = 14,
                    Top = 54,
                    Width = 372,
                    MaxLength = 7,
                    Text = u.TacticalNumber ?? string.Empty
                };

                Button btnOk = UiTheme.MakeFlatButton(Loc.T("common.ok"), 84, 30, UiTheme.AccentGreen);
                btnOk.Left = 114;
                btnOk.Top = 98;
                Button btnClear = UiTheme.MakeFlatButton(Loc.T("ui.roster.veh_num_dlg_clear"), 96, 30, UiTheme.AccentAmber);
                btnClear.Left = 204;
                btnClear.Top = 98;
                Button btnCancel = UiTheme.MakeFlatButton(Loc.T("common.cancel"), 80, 30, UiTheme.AccentSlate);
                btnCancel.Left = 306;
                btnCancel.Top = 98;
                btnCancel.DialogResult = DialogResult.Cancel;

                bool cleared = false;
                btnClear.Click += delegate
                {
                    cleared = true;
                    dlg.DialogResult = DialogResult.OK;
                    dlg.Close();
                };
                btnOk.Click += delegate
                {
                    string raw = txt.Text.Trim();
                    if (raw.Length > 0)
                    {
                        bool allDigits = true;
                        for (int ci = 0; ci < raw.Length; ci++)
                        {
                            if (raw[ci] < '0' || raw[ci] > '9') { allDigits = false; break; }
                        }
                        int parsed;
                        if (!allDigits || !int.TryParse(raw, out parsed) || parsed < 0 || parsed > 9999999)
                        {
                            MessageBox.Show(dlg, Loc.T("ui.roster.veh_num_dlg_invalid"), dlg.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            txt.Focus();
                            txt.SelectAll();
                            return;
                        }
                    }
                    dlg.DialogResult = DialogResult.OK;
                    dlg.Close();
                };

                dlg.Controls.AddRange(new Control[] { lbl, txt, btnOk, btnClear, btnCancel });
                dlg.AcceptButton = btnOk;
                dlg.CancelButton = btnCancel;
                dlg.Shown += delegate { txt.Focus(); txt.SelectAll(); };

                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string nextRaw = cleared ? string.Empty : txt.Text.Trim();
                if (nextRaw.Length == 0)
                {
                    u.TacticalNumber = string.Empty;
                    u.PaintNumbers = new List<VehiclePaintNumber>();
                    _store.Save(_state, false);
                    _rosterTab.UpdateSingleUnitRow(u);
                    SetStatus(Loc.F("ui.main.status_veh_number_cleared", dispName, u.Id));
                }
                else
                {
                    int numVal = int.Parse(nextRaw);
                    u.TacticalNumber = nextRaw;
                    if (u.PaintNumbers == null) u.PaintNumbers = new List<VehiclePaintNumber>();
                    int idx = -1;
                    for (int i = 0; i < u.PaintNumbers.Count; i++)
                    {
                        if (string.Equals(u.PaintNumbers[i].Name, "big", StringComparison.OrdinalIgnoreCase))
                        {
                            idx = i;
                            break;
                        }
                    }
                    if (idx < 0 && u.PaintNumbers.Count > 0) idx = 0;
                    if (idx >= 0)
                    {
                        u.PaintNumbers[idx].Number = numVal;
                    }
                    else
                    {
                        string slotName = MissionAssembler.ResolvePrimaryDigitsSlotName(_gameRoot, _state.OverlayModName, u.FullName);
                        u.PaintNumbers.Add(new VehiclePaintNumber { Name = slotName, Number = numVal });
                    }
                    _store.Save(_state, false);
                    _rosterTab.UpdateSingleUnitRow(u);
                    SetStatus(Loc.F("ui.main.status_veh_number_set", dispName, u.Id, nextRaw));
                }
            }
        }

        private void OnOpenCrewDetail(object sender, EventArgs e)
        {
            RosterUnit u = _rosterTab.SelectedUnit;
            if (u == null) { MessageBox.Show(this, Loc.T("msg.select_unit_first"), Loc.T("msg.tip")); return; }
            using (CrewDetailDialog dlg = new CrewDetailDialog(u, _gameRoot, _state, _engine))
            {
                dlg.ShowDialog(this);
                if (dlg.Modified)
                {
                    _store.Save(_state, false);
                    RefreshAllUi();
                    SetStatus(Loc.F("ui.main.status_crew_updated", u.DisplayName));
                }
            }
        }

        private void OnOpenCrewTransfer(object sender, EventArgs e)
        {
            if (_state == null || _state.Roster.Count < 2)
            {
                MessageBox.Show(this, Loc.T("msg.need_two_units_transfer"), Loc.T("msg.tip"));
                return;
            }
            RosterUnit left = _rosterTab.SelectedUnit ?? _state.Roster[0];
            using (CrewTransferDialog dlg = new CrewTransferDialog(_state, _engine, _gameRoot, left, null))
            {
                dlg.ShowDialog(this);
                if (dlg.Modified)
                {
                    _store.Save(_state, false);
                    RefreshAllUi();
                    SetStatus(Loc.T("ui.main.status_crew_transferred"));
                }
            }
        }

        private void OnLoadSupportCharge(object sender, RosterTab.SupportSlotEventArgs e)
        {
            if (e == null || e.Slot == null) return;
            string msg;
            if (_engine.BuySupportCharge(_state, e.Slot, out msg))
            {
                _store.Save(_state, false);
                RefreshAllUi();
                SetStatus(msg);
            }
            else
            {
                MessageBox.Show(this, msg, Loc.T("msg.load_support_title"));
            }
        }

        private void SetStatus(string text)
        {
            _lblStatus.Text = text;
        }

        private sealed class ComboItem
        {
            public readonly string Key;
            public readonly string Text;
            public ComboItem(string key, string text) { Key = key; Text = text; }
            public override string ToString() { return Text; }
        }
    }
}
