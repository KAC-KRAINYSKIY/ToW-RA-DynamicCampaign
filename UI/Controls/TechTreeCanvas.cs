using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Double-buffered GDI+ interactive DAG Tech Tree Canvas (unified category-free grid,
    /// automatically sized to the actual node positions).
    /// </summary>
    public sealed class TechTreeCanvas : Panel
    {
        private const int LeftMargin = 20;
        private const int TopMargin = 20;
        private const int ColWidth = 212;
        private const int CardWidth = 174;
        private const int CardHeight = 56;
        private const int RowPitch = 70;

        private CampaignState _state;
        private CampaignEngine _engine;
        private readonly Dictionary<string, Rectangle> _nodeRects = new Dictionary<string, Rectangle>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TechNodeDef> _nodeById = new Dictionary<string, TechNodeDef>(StringComparer.OrdinalIgnoreCase);

        private int _colCount = 1;
        private int _rowCount = 1;
        private string _selectedId;
        private string _hoveredId;
        private readonly ToolTip _tooltip = new ToolTip();

        public event EventHandler<TechNodeEventArgs> NodeSelected;
        public event EventHandler<TechNodeEventArgs> NodeUnlockRequested;

        public TechTreeCanvas()
        {
            DoubleBuffered = true;
            AutoScroll = true;
            BackColor = Color.FromArgb(26, 30, 36);
            _tooltip.InitialDelay = 250;
            _tooltip.AutoPopDelay = 12000;
        }

        public TechNodeDef SelectedNode
        {
            get
            {
                TechNodeDef n;
                return !string.IsNullOrEmpty(_selectedId) && _nodeById.TryGetValue(_selectedId, out n) ? n : null;
            }
        }

        public void Bind(CampaignState state, CampaignEngine engine)
        {
            _state = state;
            _engine = engine;
            RebuildLayout();
            Invalidate();
        }

        private void RebuildLayout()
        {
            _nodeRects.Clear();
            _nodeById.Clear();

            if (_engine == null || _engine.PlayerFaction == null || _engine.PlayerFaction.TechTree.Count == 0)
            {
                _colCount = 1;
                _rowCount = 1;
                AutoScrollMinSize = new Size(LeftMargin + ColWidth, TopMargin + RowPitch);
                return;
            }

            int minCol = int.MaxValue, maxCol = 0;
            int minRow = int.MaxValue, maxRow = 0;

            foreach (TechNodeDef n in _engine.PlayerFaction.TechTree)
            {
                _nodeById[n.Id] = n;
                int col = Math.Max(0, n.Tier - 1);
                int row = Math.Max(0, n.Row);
                if (col < minCol) minCol = col;
                if (col > maxCol) maxCol = col;
                if (row < minRow) minRow = row;
                if (row > maxRow) maxRow = row;
            }

            _colCount = Math.Max(1, maxCol - minCol + 1);
            _rowCount = Math.Max(1, maxRow - minRow + 1);

            foreach (TechNodeDef n in _engine.PlayerFaction.TechTree)
            {
                int col = Math.Max(0, n.Tier - 1) - minCol;
                int row = Math.Max(0, n.Row) - minRow;
                int x = LeftMargin + col * ColWidth;
                int y = TopMargin + row * RowPitch;
                _nodeRects[n.Id] = new Rectangle(x, y, CardWidth, CardHeight);
            }

            int totalW = LeftMargin + _colCount * ColWidth + 16;
            int totalH = TopMargin + _rowCount * RowPitch + 16;
            AutoScrollMinSize = new Size(totalW, totalH);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);

            // Subtle uniform grid guides auto-fitted to actual layout size
            using (Pen gridPen = new Pen(Color.FromArgb(36, 42, 52), 1f))
            {
                int gridW = Math.Max(Width, AutoScrollMinSize.Width);
                int gridH = Math.Max(Height, AutoScrollMinSize.Height);
                for (int c = 0; c < _colCount; c++)
                {
                    int x = LeftMargin + c * ColWidth;
                    g.DrawLine(gridPen, x - 12, 8, x - 12, gridH);
                }
                for (int r = 0; r < _rowCount; r++)
                {
                    int y = TopMargin + r * RowPitch;
                    g.DrawLine(gridPen, 8, y - 6, gridW, y - 6);
                }
            }

            if (_state == null || _engine == null) return;

            // Prerequisite connecting arrows
            foreach (KeyValuePair<string, TechNodeDef> kv in _nodeById)
            {
                TechNodeDef node = kv.Value;
                Rectangle dst;
                if (!_nodeRects.TryGetValue(node.Id, out dst) || node.Prerequisites == null) continue;
                bool dstUnlocked = _engine.IsTechUnlocked(_state, node.Id);

                foreach (string preId in node.Prerequisites)
                {
                    Rectangle src;
                    if (!_nodeRects.TryGetValue(preId, out src)) continue;
                    bool srcUnlocked = _engine.IsTechUnlocked(_state, preId);
                    Color lineColor = (srcUnlocked && dstUnlocked)
                        ? Color.FromArgb(80, 196, 130)
                        : (srcUnlocked ? Color.FromArgb(215, 175, 70) : Color.FromArgb(78, 88, 104));

                    Point p1 = new Point(src.Right, src.Top + src.Height / 2);
                    Point p2 = new Point(dst.Left, dst.Top + dst.Height / 2);
                    int midX = p1.X + Math.Max(14, (p2.X - p1.X) / 2);

                    using (Pen p = new Pen(lineColor, srcUnlocked ? 2f : 1.4f))
                    using (Brush arrowBrush = new SolidBrush(lineColor))
                    {
                        g.DrawLines(p, new[] { p1, new Point(midX, p1.Y), new Point(midX, p2.Y), p2 });
                        g.FillPolygon(arrowBrush, new[]
                        {
                            p2,
                            new Point(p2.X - 6, p2.Y - 4),
                            new Point(p2.X - 6, p2.Y + 4)
                        });
                    }
                }
            }

            // Node cards
            using (Font titleFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold))
            using (Font subFont = new Font("Microsoft YaHei UI", 7.8f, FontStyle.Regular))
            {
                foreach (KeyValuePair<string, Rectangle> kv in _nodeRects)
                {
                    TechNodeDef node = _nodeById[kv.Key];
                    Rectangle r = kv.Value;
                    bool unlocked = _engine.IsTechUnlocked(_state, node.Id);
                    string reason;
                    bool canUnlock = _engine.CanUnlockTech(_state, node, out reason);
                    bool selected = string.Equals(_selectedId, node.Id, StringComparison.OrdinalIgnoreCase);
                    bool hovered = string.Equals(_hoveredId, node.Id, StringComparison.OrdinalIgnoreCase);

                    Color fill;
                    Color border;
                    Color textColor = Color.White;
                    if (unlocked)
                    {
                        fill = Color.FromArgb(34, 72, 54);
                        border = Color.FromArgb(82, 206, 136);
                    }
                    else if (canUnlock)
                    {
                        fill = Color.FromArgb(68, 58, 30);
                        border = Color.FromArgb(240, 196, 72);
                    }
                    else
                    {
                        fill = Color.FromArgb(40, 45, 55);
                        border = Color.FromArgb(82, 92, 108);
                        textColor = Color.FromArgb(182, 190, 204);
                    }

                    if (hovered) fill = ControlPaint.Light(fill, 0.14f);

                    using (Brush b = new SolidBrush(fill))
                    using (Pen pen = new Pen(selected ? Color.Cyan : border, selected ? 2.5f : 1.5f))
                    {
                        g.FillRectangle(b, r);
                        g.DrawRectangle(pen, r);
                    }

                    string nodeDisp = Loc.TechNodeDisplayName(node, _engine != null ? _engine.Units : null);
                    string title = (unlocked ? "✓ " : "") + nodeDisp;
                    RectangleF titleRect = new RectangleF(r.X + 6, r.Y + 5, r.Width - 12, 20);
                    using (Brush tb = new SolidBrush(textColor))
                        g.DrawString(title, titleFont, tb, titleRect);

                    string sub;
                    if (string.Equals(node.NodeKind, "CommandCap", StringComparison.OrdinalIgnoreCase))
                        sub = Loc.F("ui.tech_canvas.cap_sub", node.RpCost, node.CommandCapBonus, node.CommandUnitsBonus);
                    else if (string.Equals(node.NodeKind, "Support", StringComparison.OrdinalIgnoreCase))
                    {
                        int sc = node.GetEffectiveSupports().Count;
                        sub = sc > 1
                            ? Loc.F("ui.tech_canvas.sup_multi_sub", node.RpCost, sc)
                            : Loc.F("ui.tech_canvas.sup_sub", node.RpCost, node.ApCost);
                    }
                    else
                    {
                        int uc = node.GetEffectiveUnits().Count;
                        sub = uc > 1
                            ? Loc.F("ui.tech_canvas.unit_multi_sub", node.RpCost, uc)
                            : Loc.F("ui.tech_canvas.unit_sub", node.RpCost, node.MpCost);
                    }

                    Color subCol = unlocked ? Color.FromArgb(156, 232, 186) : (canUnlock ? Color.FromArgb(255, 224, 128) : Color.FromArgb(148, 158, 174));
                    using (Brush sb = new SolidBrush(subCol))
                        g.DrawString(sub, subFont, sb, r.X + 6, r.Y + 32);
                }
            }
        }

        private string HitTest(Point clientPt)
        {
            Point world = new Point(clientPt.X - AutoScrollPosition.X, clientPt.Y - AutoScrollPosition.Y);
            foreach (KeyValuePair<string, Rectangle> kv in _nodeRects)
            {
                if (kv.Value.Contains(world)) return kv.Key;
            }
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string hit = HitTest(e.Location);
            if (!string.Equals(hit, _hoveredId, StringComparison.OrdinalIgnoreCase))
            {
                _hoveredId = hit;
                Cursor = hit != null ? Cursors.Hand : Cursors.Default;
                Invalidate();

                if (hit != null && _nodeById.ContainsKey(hit))
                {
                    TechNodeDef n = _nodeById[hit];
                    string desc = n.Description ?? string.Empty;
                    string title = Loc.TechNodeDisplayName(n, _engine != null ? _engine.Units : null);
                    System.Text.StringBuilder tipSb = new System.Text.StringBuilder();
                    tipSb.Append(title);
                    if (!string.IsNullOrEmpty(desc))
                        tipSb.Append('\n').Append(desc);

                    if (string.Equals(n.NodeKind, "Unit", StringComparison.OrdinalIgnoreCase))
                    {
                        List<TechUnitUnlockDef> uList = n.GetEffectiveUnits();
                        if (uList.Count > 1)
                        {
                            foreach (TechUnitUnlockDef ud in uList)
                            {
                                string uName = Loc.TechUnitDisplayName(n, ud, _engine != null ? _engine.Units : null);
                                tipSb.AppendFormat("\n• {0} ({1} RP)", uName, ud.MpCost);
                            }
                        }
                    }
                    else if (string.Equals(n.NodeKind, "Support", StringComparison.OrdinalIgnoreCase))
                    {
                        List<TechSupportUnlockDef> sList = n.GetEffectiveSupports();
                        if (sList.Count > 1)
                        {
                            foreach (TechSupportUnlockDef sd in sList)
                            {
                                string sName = !string.IsNullOrEmpty(sd.NameZh) ? sd.NameZh : sd.SupportPreset;
                                tipSb.AppendFormat("\n• {0} ({1} RP)", sName, sd.ApCost);
                            }
                        }
                    }
                    _tooltip.SetToolTip(this, tipSb.ToString());
                }
                else
                {
                    _tooltip.SetToolTip(this, string.Empty);
                }
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            string hit = HitTest(e.Location);
            if (hit == null || !_nodeById.ContainsKey(hit)) return;
            _selectedId = hit;
            Invalidate();
            EventHandler<TechNodeEventArgs> handler = NodeSelected;
            if (handler != null) handler(this, new TechNodeEventArgs(_nodeById[hit]));
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            string hit = HitTest(e.Location);
            if (hit == null || !_nodeById.ContainsKey(hit)) return;
            _selectedId = hit;
            Invalidate();
            EventHandler<TechNodeEventArgs> handler = NodeUnlockRequested;
            if (handler != null) handler(this, new TechNodeEventArgs(_nodeById[hit]));
        }
    }

    public sealed class TechNodeEventArgs : EventArgs
    {
        public readonly TechNodeDef Node;
        public readonly TechUnitUnlockDef UnitEntry;
        public TechNodeEventArgs(TechNodeDef node) : this(node, null) { }
        public TechNodeEventArgs(TechNodeDef node, TechUnitUnlockDef unitEntry)
        {
            Node = node;
            UnitEntry = unitEntry;
        }
    }
}
