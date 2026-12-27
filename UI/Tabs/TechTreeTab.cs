using System;
using System.Drawing;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Tab 2: Interactive DAG Tech Tree research view hosting TechTreeCanvas.
    /// </summary>
    public sealed class TechTreeTab : UserControl
    {
        private readonly TechTreeCanvas _techCanvas = new TechTreeCanvas();
        private readonly Label _lblTechDetail = new Label();
        private readonly Button _btnUnlockTech = new Button();

        public event EventHandler EditTreeRequested;
        public event EventHandler<TechNodeEventArgs> UnlockNodeRequested;

        public TechNodeDef SelectedNode
        {
            get { return _techCanvas.SelectedNode; }
        }

        public TechTreeTab()
        {
            Dock = DockStyle.Fill;

            Panel bar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 48,
                BackColor = Color.FromArgb(240, 243, 248),
                Padding = new Padding(10, 8, 10, 8)
            };

            _lblTechDetail.SetBounds(12, 12, 795, 24);
            _lblTechDetail.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _lblTechDetail.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            _lblTechDetail.Text = Loc.T("ui.tech.hint_default");

            Button btnEditTree = UiTheme.MakeFlatButton(Loc.T("ui.tech.btn_edit"), 152, 32, UiTheme.AccentBlue);
            btnEditTree.Location = new Point(bar.Width - 388, 8);
            btnEditTree.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnEditTree.Click += delegate { if (EditTreeRequested != null) EditTreeRequested(this, EventArgs.Empty); };

            _btnUnlockTech.Text = Loc.T("ui.tech.btn_unlock_default");
            _btnUnlockTech.SetBounds(bar.Width - 228, 8, 220, 32);
            _btnUnlockTech.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnUnlockTech.BackColor = Color.FromArgb(196, 136, 26);
            _btnUnlockTech.ForeColor = Color.White;
            _btnUnlockTech.FlatStyle = FlatStyle.Flat;
            _btnUnlockTech.Enabled = false;
            _btnUnlockTech.Click += delegate
            {
                if (_techCanvas.SelectedNode != null && UnlockNodeRequested != null)
                    UnlockNodeRequested(this, new TechNodeEventArgs(_techCanvas.SelectedNode));
            };

            bar.Controls.Add(_lblTechDetail);
            bar.Controls.Add(btnEditTree);
            bar.Controls.Add(_btnUnlockTech);

            _techCanvas.Dock = DockStyle.Fill;
            _techCanvas.NodeSelected += delegate(object s, TechNodeEventArgs e)
            {
                UpdateSelectionBar(_lastState, _lastEngine, e.Node);
            };
            _techCanvas.NodeUnlockRequested += delegate(object s, TechNodeEventArgs e)
            {
                if (UnlockNodeRequested != null) UnlockNodeRequested(this, e);
            };

            Controls.Add(_techCanvas);
            Controls.Add(bar);
            _techCanvas.BringToFront();
        }

        private CampaignState _lastState;
        private CampaignEngine _lastEngine;

        public void Bind(CampaignState state, CampaignEngine engine)
        {
            _lastState = state;
            _lastEngine = engine;
            _techCanvas.Bind(state, engine);
            UpdateSelectionBar(state, engine, _techCanvas.SelectedNode);
        }

        private void UpdateSelectionBar(CampaignState state, CampaignEngine engine, TechNodeDef node)
        {
            if (node == null || state == null || engine == null)
            {
                _lblTechDetail.Text = Loc.T("ui.tech.hint_short");
                _btnUnlockTech.Enabled = false;
                return;
            }
            string reason;
            bool can = engine.CanUnlockTech(state, node, out reason);
            string nodeDisp = Loc.TechNodeDisplayName(node, engine.Units);
            _lblTechDetail.Text = Loc.F("ui.tech.detail_fmt",
                nodeDisp, node.Description ?? "", node.RpCost, can ? Loc.T("ui.tech.can_research") : reason);
            _btnUnlockTech.Enabled = can;
            _btnUnlockTech.Text = can ? Loc.F("ui.tech.btn_unlock_cost", node.RpCost) : reason;
        }
    }
}
