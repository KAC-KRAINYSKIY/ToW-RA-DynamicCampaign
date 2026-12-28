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
                Padding = new Padding(12, 8, 12, 8)
            };

            _lblTechDetail.Dock = DockStyle.Fill;
            _lblTechDetail.TextAlign = ContentAlignment.MiddleLeft;
            _lblTechDetail.AutoEllipsis = true;
            _lblTechDetail.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            _lblTechDetail.Text = Loc.T("ui.tech.hint_default");

            bar.Controls.Add(_lblTechDetail);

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
                return;
            }
            string reason;
            bool can = engine.CanUnlockTech(state, node, out reason);
            string nodeDisp = Loc.TechNodeDisplayName(node, engine.Units);
            _lblTechDetail.Text = Loc.F("ui.tech.detail_fmt",
                nodeDisp, node.Description ?? "", node.RpCost, can ? Loc.T("ui.tech.can_research") : reason);
        }
    }
}
