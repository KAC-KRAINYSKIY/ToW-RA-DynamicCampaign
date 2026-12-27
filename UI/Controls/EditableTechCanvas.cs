using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ToWDynamicCampaign
{
    public sealed class PrereqToggleEventArgs : EventArgs
    {
        public readonly TechNodeDef Source;
        public readonly TechNodeDef Target;
        public readonly bool Added;
        public PrereqToggleEventArgs(TechNodeDef src, TechNodeDef dst, bool added)
        {
            Source = src; Target = dst; Added = added;
        }
    }

    /// <summary>
    /// Editable GDI+ Tech Tree Canvas: single unified category-free grid that auto-expands
    /// dynamically in both width and height as you drag nodes.
    /// </summary>
    public sealed class EditableTechCanvas : Panel
    {
        private const int LeftMargin = 20;
        private const int TopMargin = 20;
        private const int ColWidth = 205;
        private const int CardWidth = 166;
        private const int CardHeight = 54;
        private const int RowPitch = 68;

        private FactionConfig _faction;
        private string _selectedId;
        private string _hoveredId;
        private string _linkSourceId;
        private string _dragNodeId;
        private Point _dragStartWorld;
        private Point _dragCurrentWorld;
        private bool _dragging;

        private int _colCount = 2;
        private int _rowCount = 2;

        private readonly Dictionary<string, Rectangle> _nodeRects = new Dictionary<string, Rectangle>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TechNodeDef> _nodeById = new Dictionary<string, TechNodeDef>(StringComparer.OrdinalIgnoreCase);

        public bool LinkMode { get; set; }

        public event EventHandler<TechNodeEventArgs> NodeSelected;
        public event EventHandler<TechNodeEventArgs> NodeMoved;
        public event EventHandler<PrereqToggleEventArgs> PrereqToggled;

        public EditableTechCanvas()
        {
            DoubleBuffered = true;
            AutoScroll = true;
            BackColor = Color.FromArgb(24, 28, 34);
        }

        public void Bind(FactionConfig faction, TechNodeDef selected)
        {
            _faction = faction;
            _selectedId = selected != null ? selected.Id : null;
            RebuildLayout();
            Invalidate();
        }

        public void EnsureNodeVisible(string nodeId)
        {
            Rectangle r;
            if (!string.IsNullOrEmpty(nodeId) && _nodeRects.TryGetValue(nodeId, out r))
            {
                AutoScrollPosition = new Point(Math.Max(0, r.X - 180), Math.Max(0, r.Y - 140));
                Invalidate();
            }
        }

        private void RebuildLayout()
        {
            _nodeRects.Clear();
            _nodeById.Clear();

            if (_faction == null || _faction.TechTree.Count == 0)
            {
                _colCount = 2;
                _rowCount = 2;
                AutoScrollMinSize = new Size(LeftMargin + _colCount * ColWidth, TopMargin + _rowCount * RowPitch);
                return;
            }

            int maxCol = 0;
            int maxRow = 0;
            foreach (TechNodeDef n in _faction.TechTree)
            {
                _nodeById[n.Id] = n;
                int col = Math.Max(0, n.Tier - 1);
                int row = Math.Max(0, n.Row);
                if (col > maxCol) maxCol = col;
                if (row > maxRow) maxRow = row;
            }

            // Always keep +1 spare column and +1 spare row so users can drag freely to expand in either direction
            _colCount = maxCol + 2;
            _rowCount = maxRow + 2;

            foreach (TechNodeDef n in _faction.TechTree)
            {
                int col = Math.Max(0, n.Tier - 1);
                int row = Math.Max(0, n.Row);
                int x = LeftMargin + col * ColWidth;
                int y = TopMargin + row * RowPitch;
                _nodeRects[n.Id] = new Rectangle(x, y, CardWidth, CardHeight);
            }

            AutoScrollMinSize = new Size(LeftMargin + _colCount * ColWidth + 24, TopMargin + _rowCount * RowPitch + 24);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);

            // Uniform subtle grid lines across the auto-sized canvas
            using (Pen gridPen = new Pen(Color.FromArgb(36, 42, 52), 1f))
            {
                int gridW = Math.Max(Width, AutoScrollMinSize.Width);
                int gridH = Math.Max(Height, AutoScrollMinSize.Height);
                for (int c = 0; c <= _colCount; c++)
                {
                    int x = LeftMargin + c * ColWidth - 12;
                    g.DrawLine(gridPen, x, 8, x, gridH);
                }
                for (int r = 0; r <= _rowCount; r++)
                {
                    int y = TopMargin + r * RowPitch - 6;
                    g.DrawLine(gridPen, 8, y, gridW, y);
                }
            }

            if (_faction == null) return;

            // Prerequisite arrows
            foreach (TechNodeDef node in _faction.TechTree)
            {
                Rectangle dst;
                if (!_nodeRects.TryGetValue(node.Id, out dst) || node.Prerequisites == null) continue;
                foreach (string preId in node.Prerequisites)
                {
                    Rectangle src;
                    if (!_nodeRects.TryGetValue(preId, out src)) continue;
                    bool highlight = string.Equals(_selectedId, node.Id, StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(_selectedId, preId, StringComparison.OrdinalIgnoreCase);
                    Color col = highlight ? Color.FromArgb(100, 224, 152) : Color.FromArgb(104, 122, 146);
                    Point p1 = new Point(src.Right, src.Top + src.Height / 2);
                    Point p2 = new Point(dst.Left, dst.Top + dst.Height / 2);
                    int midX = p1.X + Math.Max(14, (p2.X - p1.X) / 2);
                    using (Pen pen = new Pen(col, highlight ? 2.2f : 1.4f))
                    using (Brush arrowBrush = new SolidBrush(col))
                    {
                        g.DrawLines(pen, new[] { p1, new Point(midX, p1.Y), new Point(midX, p2.Y), p2 });
                        g.FillPolygon(arrowBrush, new[]
                        {
                            p2, new Point(p2.X - 6, p2.Y - 4), new Point(p2.X - 6, p2.Y + 4)
                        });
                    }
                }
            }

            // Cards
            using (Font titleFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold))
            using (Font subFont = new Font("Microsoft YaHei UI", 7.6f))
            {
                foreach (TechNodeDef node in _faction.TechTree)
                {
                    Rectangle r;
                    if (!_nodeRects.TryGetValue(node.Id, out r)) continue;
                    bool sel = string.Equals(_selectedId, node.Id, StringComparison.OrdinalIgnoreCase);
                    bool hov = string.Equals(_hoveredId, node.Id, StringComparison.OrdinalIgnoreCase);
                    bool linkSrc = LinkMode && string.Equals(_linkSourceId, node.Id, StringComparison.OrdinalIgnoreCase);
                    bool starter = _faction.StarterTechIds.Contains(node.Id);

                    Color fill = Color.FromArgb(44, 54, 68);
                    if (string.Equals(node.NodeKind, "Support", StringComparison.OrdinalIgnoreCase))
                        fill = Color.FromArgb(44, 58, 86);
                    else if (string.Equals(node.NodeKind, "CommandCap", StringComparison.OrdinalIgnoreCase))
                        fill = Color.FromArgb(68, 48, 88);
                    else if (starter)
                        fill = Color.FromArgb(36, 70, 56);

                    if (hov) fill = ControlPaint.Light(fill, 0.14f);
                    Color border = linkSrc ? Color.Gold : (sel ? Color.Cyan : Color.FromArgb(98, 114, 134));

                    using (Brush b = new SolidBrush(fill))
                    using (Pen pen = new Pen(border, (sel || linkSrc) ? 2.6f : 1.4f))
                    {
                        g.FillRectangle(b, r);
                        g.DrawRectangle(pen, r);
                    }

                    using (Brush tb = new SolidBrush(Color.White))
                        g.DrawString((starter ? "★ " : "") + node.NameZh, titleFont, tb, new RectangleF(r.X + 6, r.Y + 5, r.Width - 12, 20));

                    string sub = string.Equals(node.NodeKind, "CommandCap", StringComparison.OrdinalIgnoreCase)
                        ? Loc.F("ui.tech_canvas.cap_sub_short", node.RpCost, node.CommandCapBonus, node.CommandUnitsBonus)
                        : (string.Equals(node.NodeKind, "Support", StringComparison.OrdinalIgnoreCase)
                            ? string.Format("{0}TP | {1}RP", node.RpCost, node.ApCost)
                            : string.Format("{0}TP | {1}RP", node.RpCost, node.MpCost));
                    using (Brush sb = new SolidBrush(Color.FromArgb(196, 212, 230)))
                        g.DrawString(sub, subFont, sb, r.X + 6, r.Y + 30);
                }
            }

            // Drag preview ghost box
            if (_dragging && !string.IsNullOrEmpty(_dragNodeId))
            {
                int targetCol, targetRow;
                ComputeDropCell(_dragCurrentWorld, out targetCol, out targetRow);
                int gx = LeftMargin + (targetCol - 1) * ColWidth;
                int gy = TopMargin + targetRow * RowPitch;
                using (Pen dash = new Pen(Color.Gold, 2f) { DashStyle = DashStyle.Dash })
                using (Brush gb = new SolidBrush(Color.FromArgb(60, 255, 215, 0)))
                {
                    Rectangle gr = new Rectangle(gx, gy, CardWidth, CardHeight);
                    g.FillRectangle(gb, gr);
                    g.DrawRectangle(dash, gr);
                }
            }
        }

        private void ComputeDropCell(Point worldPt, out int col1Based, out int row0Based)
        {
            int col = (worldPt.X - LeftMargin + ColWidth / 2 - CardWidth / 2) / ColWidth;
            int row = (worldPt.Y - TopMargin + RowPitch / 2 - CardHeight / 2) / RowPitch;
            col1Based = Math.Max(1, Math.Min(99, col + 1));
            row0Based = Math.Max(0, Math.Min(99, row));
        }

        private Point ToWorld(Point clientPt)
        {
            return new Point(clientPt.X - AutoScrollPosition.X, clientPt.Y - AutoScrollPosition.Y);
        }

        private string HitTest(Point worldPt)
        {
            foreach (KeyValuePair<string, Rectangle> kv in _nodeRects)
            {
                if (kv.Value.Contains(worldPt)) return kv.Key;
            }
            return null;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Point w = ToWorld(e.Location);
            string hit = HitTest(w);
            if (hit == null || !_nodeById.ContainsKey(hit)) return;

            if (LinkMode)
            {
                if (string.IsNullOrEmpty(_linkSourceId))
                {
                    _linkSourceId = hit;
                    _selectedId = hit;
                    Invalidate();
                    if (NodeSelected != null) NodeSelected(this, new TechNodeEventArgs(_nodeById[hit]));
                }
                else if (string.Equals(_linkSourceId, hit, StringComparison.OrdinalIgnoreCase))
                {
                    _linkSourceId = null;
                    Invalidate();
                }
                else
                {
                    TechNodeDef src = _nodeById[_linkSourceId];
                    TechNodeDef dst = _nodeById[hit];
                    if (dst.Prerequisites == null) dst.Prerequisites = new List<string>();
                    bool added;
                    if (dst.Prerequisites.Contains(src.Id))
                    {
                        dst.Prerequisites.RemoveAll(delegate(string s) { return string.Equals(s, src.Id, StringComparison.OrdinalIgnoreCase); });
                        added = false;
                    }
                    else
                    {
                        dst.Prerequisites.Add(src.Id);
                        added = true;
                    }
                    _linkSourceId = null;
                    _selectedId = dst.Id;
                    Invalidate();
                    if (PrereqToggled != null) PrereqToggled(this, new PrereqToggleEventArgs(src, dst, added));
                }
                return;
            }

            _selectedId = hit;
            _dragNodeId = hit;
            _dragStartWorld = w;
            _dragCurrentWorld = w;
            _dragging = false;
            Invalidate();
            if (NodeSelected != null) NodeSelected(this, new TechNodeEventArgs(_nodeById[hit]));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point w = ToWorld(e.Location);
            if (!string.IsNullOrEmpty(_dragNodeId) && e.Button == MouseButtons.Left)
            {
                if (Math.Abs(w.X - _dragStartWorld.X) > 8 || Math.Abs(w.Y - _dragStartWorld.Y) > 8)
                    _dragging = true;
                _dragCurrentWorld = w;
                Invalidate();
                return;
            }
            string hit = HitTest(w);
            if (!string.Equals(hit, _hoveredId, StringComparison.OrdinalIgnoreCase))
            {
                _hoveredId = hit;
                Cursor = hit != null ? (LinkMode ? Cursors.Cross : Cursors.SizeAll) : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging && !string.IsNullOrEmpty(_dragNodeId) && _nodeById.ContainsKey(_dragNodeId))
            {
                TechNodeDef node = _nodeById[_dragNodeId];
                int newCol, newRow;
                ComputeDropCell(ToWorld(e.Location), out newCol, out newRow);
                if (node.Tier != newCol || node.Row != newRow)
                {
                    node.Tier = newCol;
                    node.Row = newRow;
                    node.Line = string.Empty;
                    RebuildLayout();
                    if (NodeMoved != null) NodeMoved(this, new TechNodeEventArgs(node));
                }
            }
            _dragging = false;
            _dragNodeId = null;
            Invalidate();
        }
    }
}
