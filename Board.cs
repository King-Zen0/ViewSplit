using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ViewSplit
{
    sealed class Board : Canvas
    {
        private const int L = 1;
        private const int T = 2;
        private const int R = 4;
        private const int B = 8;
        private const int Move = 16;

        public Sheet Source;
        public Plan State;
        public bool Editing;
        public Action Changed;
        public Action Info;
        public Rect Area;

        private Button[] buttons = new Button[0];
        private readonly Brush violet = Art.Color("#5946DD");
        private readonly Brush light = Art.Color("#E8E5FF");
        private readonly Brush ink = Art.Color("#292944");
        private readonly Brush fog = Art.Color("#8E17172C");
        private readonly Brush orange = Art.Color("#C55A08");
        private readonly Brush checker;

        private GuideRef sel = GuideRef.None;
        private GuideRef heldGuide = GuideRef.None;
        private int heldCell = -1;
        private int hoverCell = -1;
        private int edge;
        private Point origin;
        private Int32Rect initial;
        private bool slid;
        private double scale;

        public Board()
        {
            Focusable = true;
            ClipToBounds = true;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

            DrawingGroup group = new DrawingGroup();
            using (DrawingContext dc = group.Open())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 16, 16));
                Brush gray = Art.Color("#ECECF3");
                dc.DrawRectangle(gray, null, new Rect(0, 0, 8, 8));
                dc.DrawRectangle(gray, null, new Rect(8, 8, 8, 8));
            }
            DrawingBrush cb = new DrawingBrush(group);
            cb.Viewport = new Rect(0, 0, 16, 16);
            cb.ViewportUnits = BrushMappingMode.Absolute;
            cb.TileMode = TileMode.Tile;
            cb.Freeze();
            checker = cb;

            SizeChanged += delegate { LayoutViews(); InvalidateVisual(); };
            LostMouseCapture += delegate { heldGuide = GuideRef.None; heldCell = -1; };
        }

        public GuideRef SelectedGuide
        {
            get { return sel; }
        }

        public int ActiveRow
        {
            get
            {
                if (State == null) return 0;
                if (!sel.IsNone && sel.Kind == GuideKind.Vertical) return Plan.Limit(sel.Row, 0, State.RowCount - 1);
                return State.CellAt(State.Active).Row;
            }
        }

        public void Set(Sheet sheet, Plan plan)
        {
            Source = sheet;
            State = plan;
            Editing = false;
            sel = GuideRef.None;
            heldGuide = GuideRef.None;
            heldCell = -1;
            edge = 0;
            SyncButtons();
            Refresh();
        }

        public void CropMode(bool value)
        {
            Editing = value;
            edge = Move;
            sel = GuideRef.None;
            heldGuide = GuideRef.None;
            heldCell = -1;
            Refresh();
            Focus();
        }

        public void Updated()
        {
            if (Changed != null) Changed();
            Refresh();
        }

        private void SyncButtons()
        {
            int count = (State != null) ? State.ViewCount : 0;
            if (buttons.Length == count) return;

            for (int i = 0; i < buttons.Length; i++)
            {
                Children.Remove(buttons[i]);
            }
            buttons = new Button[count];
            for (int i = 0; i < count; i++)
            {
                int idx = i;
                Button btn = new Button();
                btn.Height = (State.RowCount == 1) ? 34.0 : 25.0;
                btn.Padding = new Thickness(5.0, 0.0, 5.0, 0.0);
                btn.FontSize = (State.RowCount == 1) ? 13.0 : 11.5;
                btn.Click += delegate
                {
                    if (Editing)
                    {
                        State.Active = idx;
                        edge = Move;
                        Focus();
                        Refresh();
                    }
                    else
                    {
                        State.Active = idx;
                        ShowNames(idx);
                    }
                };
                btn.MouseEnter += delegate { hoverCell = idx; InvalidateVisual(); };
                btn.MouseLeave += delegate { if (hoverCell == idx) { hoverCell = -1; InvalidateVisual(); } };
                buttons[i] = btn;
                Children.Add(btn);
            }
        }

        private void ShowNames(int index)
        {
            if (State == null || index < 0 || index >= State.Labels.Length) return;
            ContextMenu menu = new ContextMenu();
            menu.PlacementTarget = buttons[index];
            menu.Placement = PlacementMode.Bottom;

            string current = State.Labels[index];

            // Rename custom item
            MenuItem renameItem = new MenuItem();
            renameItem.Header = ("Rename \"" + current + "\"…").Replace("_", "__");
            renameItem.FontWeight = FontWeights.SemiBold;
            renameItem.Padding = new Thickness(6, 5, 14, 5);
            renameItem.Click += delegate { PromptRename(index); };
            menu.Items.Add(renameItem);
            menu.Items.Add(new Separator());

            // Swap options
            if (State.ViewCount == 4)
            {
                for (int i = 0; i < Plan.ClassicNames.Length; i++)
                {
                    string lbl = Plan.ClassicNames[i];
                    MenuItem mi = new MenuItem();
                    mi.Header = (lbl + ".png").Replace("_", "__");
                    mi.IsChecked = (current == lbl);
                    mi.Padding = new Thickness(6, 5, 14, 5);
                    mi.Click += delegate { RenameOrSwap(index, lbl); };
                    menu.Items.Add(mi);
                }
            }
            else
            {
                int limit = Math.Min(State.Labels.Length, 16);
                for (int i = 0; i < limit; i++)
                {
                    string lbl = State.Labels[i];
                    MenuItem mi = new MenuItem();
                    mi.Header = ((i == index) ? (lbl + ".png") : ("Swap with " + lbl + ".png")).Replace("_", "__");
                    mi.IsChecked = (i == index);
                    mi.Padding = new Thickness(6, 4, 14, 4);
                    mi.Click += delegate { RenameOrSwap(index, lbl); };
                    menu.Items.Add(mi);
                }
            }

            menu.Items.Add(new Separator());
            MenuItem presets = new MenuItem();
            presets.Header = "Rename all";
            presets.Padding = new Thickness(6, 5, 14, 5);

            if (State.ViewCount == 4)
            {
                MenuItem pFlbr = new MenuItem();
                pFlbr.Header = "Front, Left, Back, Right";
                pFlbr.Click += delegate { State.ApplyNamePreset("flbr"); Updated(); };
                presets.Items.Add(pFlbr);
            }
            MenuItem pRC = new MenuItem();
            pRC.Header = "Row & column (R1__C1…)";
            pRC.Click += delegate { State.ApplyNamePreset("rowcol"); Updated(); };
            presets.Items.Add(pRC);

            MenuItem pNum = new MenuItem();
            pNum.Header = "Numbered (View__1…)";
            pNum.Click += delegate { State.ApplyNamePreset("numbered"); Updated(); };
            presets.Items.Add(pNum);

            menu.Items.Add(presets);
            menu.IsOpen = true;
        }

        private void PromptRename(int index)
        {
            Window dlg = new Window();
            dlg.Title = "Rename view";
            dlg.Width = 340;
            dlg.Height = 165;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            dlg.Owner = Window.GetWindow(this);
            dlg.ResizeMode = ResizeMode.NoResize;
            dlg.Background = Art.Color("#F6F7FA");

            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(18, 14, 18, 14);

            TextBlock prompt = new TextBlock();
            prompt.Text = "File name (without .png):";
            prompt.FontSize = 13;
            prompt.Margin = new Thickness(0, 0, 0, 6);
            sp.Children.Add(prompt);

            TextBox box = new TextBox();
            box.Text = State.Labels[index];
            box.FontSize = 13;
            box.Padding = new Thickness(6, 4, 6, 4);
            box.SelectAll();
            sp.Children.Add(box);

            TextBlock err = new TextBlock();
            err.Foreground = Art.Color("#B42318");
            err.FontSize = 11.5;
            err.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(err);

            StackPanel row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.HorizontalAlignment = HorizontalAlignment.Right;
            row.Margin = new Thickness(0, 8, 0, 0);

            Button cancel = new Button();
            cancel.Content = "Cancel";
            cancel.Width = 76;
            cancel.Height = 30;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            cancel.IsCancel = true;

            Button ok = new Button();
            ok.Content = "Save";
            ok.Width = 76;
            ok.Height = 30;
            ok.IsDefault = true;
            ok.Background = violet;
            ok.Foreground = Brushes.White;
            ok.BorderBrush = Art.Color("#4838BD");
            ok.Click += delegate
            {
                string val = box.Text.Trim();
                string vErr = Sheet.ValidateName(val);
                if (vErr != null)
                {
                    err.Text = vErr;
                    return;
                }
                int existing = -1;
                for (int i = 0; i < State.Labels.Length; i++)
                {
                    if (i != index && string.Equals(State.Labels[i], val, StringComparison.OrdinalIgnoreCase))
                    {
                        existing = i;
                        break;
                    }
                }
                if (existing >= 0)
                {
                    State.Labels[existing] = State.Labels[index];
                }
                State.Labels[index] = val;
                dlg.DialogResult = true;
            };

            row.Children.Add(cancel);
            row.Children.Add(ok);
            sp.Children.Add(row);
            dlg.Content = sp;
            dlg.Loaded += delegate { box.Focus(); };

            if (dlg.ShowDialog() == true)
            {
                Updated();
            }
        }

        private void RenameOrSwap(int index, string name)
        {
            int other = Array.IndexOf(State.Labels, name);
            if (other >= 0 && other != index)
            {
                State.Labels[other] = State.Labels[index];
                State.Labels[index] = name;
                Updated();
            }
            else if (other < 0)
            {
                State.Labels[index] = name;
                Updated();
            }
        }

        public void Refresh()
        {
            if (State == null) return;
            SyncButtons();

            bool singleRow = (State.RowCount == 1);
            for (int i = 0; i < buttons.Length; i++)
            {
                bool active = Editing && State.Active == i;
                bool trimmed = !State.Trim[i].IsEmpty;
                bool free = State.IsFreeTrim(i);
                Button btn = buttons[i];
                btn.Height = singleRow ? 34.0 : 25.0;
                btn.FontSize = singleRow ? 13.0 : 11.5;

                string label = State.Labels[i];
                TextBlock tb = new TextBlock();
                tb.Text = label + (Editing ? (free ? " ★" : "") : " ⌄");
                tb.TextTrimming = TextTrimming.CharacterEllipsis;
                tb.VerticalAlignment = VerticalAlignment.Center;
                btn.Content = tb;
                btn.Foreground = active ? Brushes.White : (trimmed ? violet : ink);
                btn.Background = active ? violet : (trimmed ? light : Brushes.White);
                btn.BorderBrush = (active || trimmed) ? violet : Art.Color("#D9D9E5");

                Int32Rect b = State.Box(i);
                CellCoord cc = State.CellAt(i);
                btn.ToolTip = label + ".png   ·   Row " + (cc.Row + 1) + ", Col " + (cc.Col + 1) +
                    "   ·   " + b.Width + " × " + b.Height + " px" +
                    (free ? " (free crop)" : "") + "\n" +
                    (Editing ? "Select this view to crop" : "Click to rename or swap names.");
            }

            LayoutViews();
            InvalidateVisual();
            if (Info != null) Info();
        }

        private void LayoutViews()
        {
            if (State == null || ActualWidth < 38 || ActualHeight < 100) return;

            bool singleRow = (State.RowCount == 1);
            int rows = Math.Max(1, State.RowCount);
            double btnH = singleRow ? 34.0 : (rows <= 3 ? 24.0 : 21.0);
            double rowGap = 4.0;
            double stripHeight = singleRow ? 34.0 : (rows * btnH + (rows - 1) * rowGap);
            double bottomPad = singleRow ? 84.0 : Math.Min(ActualHeight * 0.42, stripHeight + 34.0);
            double sidePad = singleRow ? 34.0 : 42.0;

            scale = Math.Min((ActualWidth - sidePad) / State.W, (ActualHeight - bottomPad) / State.H);
            if (scale <= 0) return;

            double drawW = State.W * scale;
            double drawH = State.H * scale;
            double topOffset = 14.0 + (ActualHeight - bottomPad - drawH) * 0.5;
            Area = new Rect((ActualWidth - drawW) * 0.5, topOffset, drawW, drawH);

            if (singleRow)
            {
                int n = Math.Max(1, buttons.Length);
                double stripW = Math.Max(drawW, Math.Min(448.0, ActualWidth - 24.0));
                double btnW = Math.Min(114.0, Math.Max(46.0, stripW / n - 8.0));
                double stepW = btnW + 6.0;
                double leftBase = (ActualWidth - stripW) * 0.5;

                for (int i = 0; i < n; i++)
                {
                    Button btn = buttons[i];
                    btn.Height = btnH;
                    btn.Width = btnW;
                    double cx = Area.Left + 0.5 * scale * (State.VCenter(0, i - 1) + State.VCenter(0, i));
                    double minC = leftBase + btnW * 0.5 + i * stepW;
                    double maxC = leftBase + stripW - btnW * 0.5 - (n - 1 - i) * stepW;
                    if (maxC < minC) maxC = minC;
                    cx = Math.Max(minC, Math.Min(maxC, cx));
                    if (i > 0)
                    {
                        double prevC = Canvas.GetLeft(buttons[i - 1]) + btnW * 0.5;
                        cx = Math.Max(cx, prevC + stepW);
                    }
                    Canvas.SetLeft(btn, cx - btnW * 0.5);
                    Canvas.SetTop(btn, Area.Bottom + 17.0);
                    btn.Visibility = Visibility.Visible;
                }
            }
            else
            {
                // Place all multi-row label pills cleanly BELOW the image (1 row per grid row)
                // so zero pixels of any card, caption, or artwork are ever covered.
                double startY = Area.Bottom + 12.0;
                double maxAvailW = Math.Max(200.0, ActualWidth - 36.0);
                double baseStripW = Math.Max(Math.Min(maxAvailW, drawW), Math.Min(maxAvailW, 640.0));
                double stripLeft = (ActualWidth - baseStripW) * 0.5;

                for (int r = 0; r < rows; r++)
                {
                    int cols = State.Rows[r].ColCount;
                    double topY = startY + r * (btnH + rowGap);
                    bool fits = (topY + btnH <= ActualHeight - 2.0);
                    double gapX = 5.0;
                    double btnW = Math.Min(108.0, Math.Max(42.0, (baseStripW - gapX * (cols - 1)) / cols));
                    double totalRowW = cols * btnW + Math.Max(0, cols - 1) * gapX;
                    double rowLeft = stripLeft + (baseStripW - totalRowW) * 0.5;

                    for (int c = 0; c < cols; c++)
                    {
                        int idx = State.CellIndex(r, c);
                        Button btn = buttons[idx];
                        btn.Height = btnH;
                        btn.Width = btnW;
                        btn.FontSize = (rows <= 3) ? 11.5 : 10.5;
                        Canvas.SetLeft(btn, rowLeft + c * (btnW + gapX));
                        Canvas.SetTop(btn, topY);
                        btn.Visibility = fits ? Visibility.Visible : Visibility.Collapsed;
                    }
                }
            }
        }

        private Point XY(double x, double y)
        {
            return new Point(Area.Left + x * scale, Area.Top + y * scale);
        }

        private Rect CanvasBox(Int32Rect b)
        {
            return new Rect(XY(b.X, b.Y), XY(b.X + b.Width, b.Y + b.Height));
        }

        private StreamGeometry VBoundary(int rowIdx, int gapIdx, bool fillRight, int yStart, int yEnd)
        {
            int[] cut = State.Rows[rowIdx].VCuts[gapIdx];
            StreamGeometry geo = new StreamGeometry();
            using (StreamGeometryContext ctx = geo.Open())
            {
                int ys = Plan.Limit(yStart, 0, State.H - 1);
                int ye = Plan.Limit(yEnd, ys + 1, State.H);
                ctx.BeginFigure(XY(cut[ys], ys), fillRight, fillRight);
                int stride = Math.Max(1, (int)(0.7 / scale));
                for (int y = ys + stride; y < ye; y += stride)
                {
                    ctx.LineTo(XY(cut[y], y), true, false);
                }
                ctx.LineTo(XY(cut[ye - 1], ye), true, false);
                if (fillRight)
                {
                    ctx.LineTo(new Point(Area.Right, XY(0, ye).Y), true, false);
                    ctx.LineTo(new Point(Area.Right, XY(0, ys).Y), true, false);
                }
            }
            geo.Freeze();
            return geo;
        }

        private StreamGeometry HBoundary(int gapIdx, bool fillBottom)
        {
            int[] cut = State.HCuts[gapIdx];
            StreamGeometry geo = new StreamGeometry();
            using (StreamGeometryContext ctx = geo.Open())
            {
                ctx.BeginFigure(XY(0, cut[0]), fillBottom, fillBottom);
                int stride = Math.Max(1, (int)(0.7 / scale));
                for (int x = stride; x < State.W; x += stride)
                {
                    ctx.LineTo(XY(x, cut[x]), true, false);
                }
                ctx.LineTo(XY(State.W, cut[State.W - 1]), true, false);
                if (fillBottom)
                {
                    ctx.LineTo(new Point(Area.Right, Area.Bottom), true, false);
                    ctx.LineTo(new Point(Area.Left, Area.Bottom), true, false);
                }
            }
            geo.Freeze();
            return geo;
        }

        private Geometry CellGeometry(int cellIndex)
        {
            CellCoord cc = State.CellAt(cellIndex);
            Geometry g = new RectangleGeometry(CanvasBox(State.Box(cellIndex)));
            if (State.IsFreeTrim(cellIndex)) return g;

            int y0, y1;
            State.RowYBounds(cc.Row, out y0, out y1);

            if (cc.Row > 0)
            {
                g = new CombinedGeometry(GeometryCombineMode.Intersect, g, HBoundary(cc.Row - 1, true));
            }
            if (cc.Row < State.RowCount - 1)
            {
                g = new CombinedGeometry(GeometryCombineMode.Exclude, g, HBoundary(cc.Row, true));
            }
            if (cc.Col > 0)
            {
                g = new CombinedGeometry(GeometryCombineMode.Intersect, g, VBoundary(cc.Row, cc.Col - 1, true, y0, y1));
            }
            if (cc.Col < State.Rows[cc.Row].ColCount - 1)
            {
                g = new CombinedGeometry(GeometryCombineMode.Exclude, g, VBoundary(cc.Row, cc.Col, true, y0, y1));
            }
            return g;
        }

        protected override void OnRender(DrawingContext d)
        {
            base.OnRender(d);
            if (State == null || scale <= 0) return;

            d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));

            Rect frame = Area;
            frame.Inflate(1.0, 1.0);
            d.DrawRectangle(Art.Color("#C9CAD9"), null, frame);
            d.DrawRectangle(checker, null, Area);
            d.DrawImage(Source.Image, Area);

            bool anyTrim = State.HasAnyTrim();
            if (Editing || anyTrim)
            {
                Geometry mask = new RectangleGeometry(Area);
                for (int i = 0; i < State.ViewCount; i++)
                {
                    if (!Editing || State.Active == i)
                    {
                        mask = new CombinedGeometry(GeometryCombineMode.Exclude, mask, CellGeometry(i));
                    }
                }
                d.DrawGeometry(fog, null, mask);
            }

            if (Editing)
            {
                // Draw subtle dashed divider reference lines in edit mode
                Pen dash = new Pen(Art.Color("#90FFFFFF"), 1.0);
                dash.DashStyle = new DashStyle(new double[] { 4, 4 }, 0);
                dash.Freeze();
                for (int r = 0; r < State.HCuts.Length; r++)
                {
                    d.DrawGeometry(null, dash, HBoundary(r, false));
                }
                for (int r = 0; r < State.RowCount; r++)
                {
                    int y0, y1;
                    State.RowYBounds(r, out y0, out y1);
                    for (int c = 0; c < State.Rows[r].VCuts.Length; c++)
                    {
                        d.DrawGeometry(null, dash, VBoundary(r, c, false, y0, y1));
                    }
                }

                // Draw active crop rectangle + 8 handles
                Rect box = CanvasBox(State.Box(State.Active));
                bool free = State.IsFreeTrim(State.Active);
                Brush accent = free ? Art.Color("#0D9488") : violet;

                d.DrawRectangle(null, new Pen(Brushes.White, 3.5), box);
                d.DrawRectangle(null, new Pen(accent, 1.7), box);

                for (int ix = 0; ix < 3; ix++)
                {
                    for (int iy = 0; iy < 3; iy++)
                    {
                        if (ix == 1 && iy == 1) continue;
                        double hx = box.Left + 0.5 * ix * box.Width;
                        double hy = box.Top + 0.5 * iy * box.Height;
                        int bit = ((ix == 0) ? L : ((ix == 2) ? R : 0)) | ((iy == 0) ? T : ((iy == 2) ? B : 0));
                        bool on = (bit == edge);
                        d.DrawRoundedRectangle(on ? accent : Brushes.White, new Pen(on ? Brushes.White : accent, 1.6),
                            new Rect(hx - 4.5, hy - 4.5, 9.0, 9.0), 2.0, 2.0);
                    }
                }
                return;
            }

            // Subtle highlight when hovering a label pill below the image
            if (!Editing && hoverCell >= 0 && hoverCell < State.ViewCount)
            {
                Rect hRect = CanvasBox(State.Box(hoverCell));
                d.DrawRectangle(Art.Color("#225946DD"), new Pen(violet, 2.0), hRect);
            }

            // Active row highlight bar on left margin when multi-row
            if (State.RowCount > 1)
            {
                int ar = ActiveRow;
                int ry0, ry1;
                State.RowYBounds(ar, out ry0, out ry1);
                double topY = XY(0, ry0).Y + 4.0;
                double botY = XY(0, ry1).Y - 4.0;
                if (botY > topY)
                {
                    d.DrawRoundedRectangle(Art.Color("#5946DD"), null,
                        new Rect(Area.Left - 8.0, topY, 3.5, botY - topY), 2.0, 2.0);
                }
            }

            // Draw per-row vertical dividers first
            for (int r = 0; r < State.RowCount; r++)
            {
                int y0, y1;
                State.RowYBounds(r, out y0, out y1);
                RowPlan rp = State.Rows[r];
                for (int c = 0; c < rp.VCuts.Length; c++)
                {
                    GuideRef gr = new GuideRef(GuideKind.Vertical, r, c);
                    bool isSel = sel.Equals(gr);
                    Brush col = rp.VWarn[c] ? orange : violet;
                    StreamGeometry geo = VBoundary(r, c, false, y0, y1);

                    d.DrawGeometry(null, new Pen(Brushes.White, 3.8), geo);
                    d.DrawGeometry(null, new Pen(col, isSel ? 2.7 : 1.7), geo);

                    int hxPx = rp.VCuts[c][Plan.Limit(y0, 0, State.H - 1)];
                    double hx = Area.Left + hxPx * scale;
                    double hy = (r == 0) ? Area.Top : (XY(0, y0).Y + 12.0);
                    if (isSel)
                    {
                        d.DrawRoundedRectangle(Art.Color("#4A7563FC"), null, new Rect(hx - 14, hy - 14, 28, 28), 8, 8);
                    }
                    double pillW = (State.RowCount == 1) ? 22.0 : 18.0;
                    double pillH = (State.RowCount == 1) ? 22.0 : 18.0;
                    d.DrawRoundedRectangle(col, new Pen(Brushes.White, 1.2), new Rect(hx - pillW / 2, hy - pillH / 2, pillW, pillH), 6, 6);
                    for (int g = -2; g <= 2; g += 4)
                    {
                        d.DrawLine(new Pen(Brushes.White, 1.4), new Point(hx + g, hy - 4.0), new Point(hx + g, hy + 4.0));
                    }
                }
            }

            // Draw horizontal row dividers on top
            for (int r = 0; r < State.HCuts.Length; r++)
            {
                GuideRef gr = new GuideRef(GuideKind.Horizontal, r, r);
                bool isSel = sel.Equals(gr);
                Brush col = State.HWarn[r] ? orange : violet;
                StreamGeometry geo = HBoundary(r, false);

                d.DrawGeometry(null, new Pen(Brushes.White, 3.8), geo);
                d.DrawGeometry(null, new Pen(col, isSel ? 2.7 : 1.7), geo);

                double hx = Area.Left;
                double hy = Area.Top + State.HCuts[r][0] * scale;
                if (isSel)
                {
                    d.DrawRoundedRectangle(Art.Color("#4A7563FC"), null, new Rect(hx - 14, hy - 14, 28, 28), 8, 8);
                }
                d.DrawRoundedRectangle(col, new Pen(Brushes.White, 1.2), new Rect(hx - 11, hy - 11, 22, 22), 6, 6);
                for (int g = -2; g <= 2; g += 4)
                {
                    d.DrawLine(new Pen(Brushes.White, 1.4), new Point(hx - 4.5, hy + g), new Point(hx + 4.5, hy + g));
                }
            }
        }

        private GuideRef GuideAt(Point p)
        {
            GuideRef best = GuideRef.None;
            double bestDist = 12.0;

            // Check horizontal row dividers
            if (p.X >= Area.Left - 14.0 && p.X <= Area.Right + 6.0)
            {
                int px = Plan.Limit((int)((p.X - Area.Left) / scale), 0, State.W - 1);
                for (int r = 0; r < State.HCuts.Length; r++)
                {
                    double gy = Area.Top + State.HCuts[r][px] * scale;
                    double dist = Math.Abs(gy - p.Y);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        best = new GuideRef(GuideKind.Horizontal, r, r);
                    }
                }
            }

            // Check vertical dividers inside the row at point p
            if (p.Y >= Area.Top - 14.0 && p.Y <= Area.Bottom + 6.0)
            {
                int py = Plan.Limit((int)((p.Y - Area.Top) / scale), 0, State.H - 1);
                int px = Plan.Limit((int)((p.X - Area.Left) / scale), 0, State.W - 1);
                int row = RowAtPixel(px, py);
                RowPlan rp = State.Rows[row];
                for (int c = 0; c < rp.VCuts.Length; c++)
                {
                    double gx = Area.Left + rp.VCuts[c][py] * scale;
                    double dist = Math.Abs(gx - p.X);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        best = new GuideRef(GuideKind.Vertical, row, c);
                    }
                }
            }

            return best;
        }

        private int RowAtPixel(int px, int py)
        {
            px = Plan.Limit(px, 0, State.W - 1);
            int r = 0;
            while (r < State.HCuts.Length && py >= State.HCuts[r][px])
            {
                r++;
            }
            return r;
        }

        private int ViewAt(Point p)
        {
            if (!Area.Contains(p)) return -1;
            int px = Plan.Limit((int)((p.X - Area.Left) / scale), 0, State.W - 1);
            int py = Plan.Limit((int)((p.Y - Area.Top) / scale), 0, State.H - 1);
            int row = RowAtPixel(px, py);
            RowPlan rp = State.Rows[row];
            int col = 0;
            while (col < rp.VCuts.Length && px >= rp.VCuts[col][py])
            {
                col++;
            }
            return State.CellIndex(row, col);
        }

        private int CropAt(Point p)
        {
            Rect box = CanvasBox(State.Box(State.Active));
            Rect outer = box;
            outer.Inflate(10.0, 10.0);
            if (!outer.Contains(p)) return 0;

            int side = 0;
            double mx = Math.Min(10.0, box.Width * 0.4);
            double my = Math.Min(10.0, box.Height * 0.4);
            if (p.X < box.Left + mx) side |= L;
            else if (p.X > box.Right - mx) side |= R;

            if (p.Y < box.Top + my) side |= T;
            else if (p.Y > box.Bottom - my) side |= B;

            return (side == 0 && box.Contains(p)) ? Move : side;
        }

        private Cursor Pointer(Point p)
        {
            if (!Editing)
            {
                GuideRef g = GuideAt(p);
                if (g.IsNone) return Cursors.Arrow;
                return (g.Kind == GuideKind.Horizontal) ? Cursors.SizeNS : Cursors.SizeWE;
            }
            int s = CropAt(p);
            switch (s)
            {
                case L:
                case R:
                    return Cursors.SizeWE;
                case T:
                case B:
                    return Cursors.SizeNS;
                case L | T:
                case R | B:
                    return Cursors.SizeNWSE;
                case R | T:
                case L | B:
                    return Cursors.SizeNESW;
                case Move:
                    return Cursors.SizeAll;
                default:
                    return (ViewAt(p) >= 0) ? Cursors.Hand : Cursors.Arrow;
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (e.Handled || State == null || scale <= 0) return;
            Point p = e.GetPosition(this);
            Focus();
            origin = p;
            slid = false;

            if (Editing)
            {
                edge = CropAt(p);
                if (edge == 0)
                {
                    int v = ViewAt(p);
                    if (v >= 0) State.Active = v;
                    edge = Move;
                    Refresh();
                    return;
                }
                heldCell = State.Active;
                initial = State.Box(heldCell);
                InvalidateVisual();
                CaptureMouse();
                e.Handled = true;
                return;
            }

            sel = GuideAt(p);
            heldGuide = sel;
            if (!heldGuide.IsNone)
            {
                if (heldGuide.Kind == GuideKind.Vertical)
                {
                    State.Active = State.CellIndex(heldGuide.Row, 0);
                }
                if (Info != null) Info();
                InvalidateVisual();
                CaptureMouse();
                e.Handled = true;
                return;
            }

            int view = ViewAt(p);
            if (view >= 0)
            {
                State.Active = view;
            }
            if (e.ClickCount == 2 && view >= 0)
            {
                CropMode(true);
            }
            else
            {
                if (Info != null) Info();
                InvalidateVisual();
            }
        }

        private void Adjust(Int32Rect b, int side, int dx, int dy)
        {
            bool free = State.IsFreeTrim(State.Active);
            Int32Rect bounds = free ? new Int32Rect(0, 0, State.W, State.H) : State.Full(State.Active);

            int x0 = b.X;
            int x1 = b.X + b.Width;
            int y0 = b.Y;
            int y1 = b.Y + b.Height;
            int minW = Math.Min(4, bounds.Width);
            int minH = Math.Min(4, bounds.Height);

            if (side == Move)
            {
                dx = Plan.Limit(dx, bounds.X - x0, bounds.X + bounds.Width - x1);
                dy = Plan.Limit(dy, bounds.Y - y0, bounds.Y + bounds.Height - y1);
                x0 += dx; x1 += dx;
                y0 += dy; y1 += dy;
            }
            else
            {
                if ((side & L) != 0) x0 = Plan.Limit(x0 + dx, bounds.X, x1 - minW);
                if ((side & R) != 0) x1 = Plan.Limit(x1 + dx, x0 + minW, bounds.X + bounds.Width);
                if ((side & T) != 0) y0 = Plan.Limit(y0 + dy, bounds.Y, y1 - minH);
                if ((side & B) != 0) y1 = Plan.Limit(y1 + dy, y0 + minH, bounds.Y + bounds.Height);
            }

            State.SetBox(State.Active, new Int32Rect(x0, y0, x1 - x0, y1 - y0), free);
            Updated();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (State == null || scale <= 0) return;
            Point p = e.GetPosition(this);

            if (heldGuide.IsNone && heldCell < 0)
            {
                Cursor = Pointer(p);
                return;
            }

            if (!slid)
            {
                double dist = Math.Abs(p.X - origin.X) + Math.Abs(p.Y - origin.Y);
                if (dist < 1.2) return;
            }
            slid = true;

            if (Editing && heldCell >= 0)
            {
                int dx = (int)Math.Round((p.X - origin.X) / scale);
                int dy = (int)Math.Round((p.Y - origin.Y) / scale);
                Adjust(initial, edge, dx, dy);
                return;
            }

            if (!heldGuide.IsNone)
            {
                if (heldGuide.Kind == GuideKind.Horizontal)
                {
                    int py = (int)Math.Round((p.Y - Area.Top) / scale);
                    State.MoveHGuide(heldGuide.Index, py, false);
                }
                else
                {
                    int px = (int)Math.Round((p.X - Area.Left) / scale);
                    State.MoveVGuide(heldGuide.Row, heldGuide.Index, px, false);
                }
                Updated();
            }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (heldGuide.IsNone && heldCell < 0) return;
            heldGuide = GuideRef.None;
            heldCell = -1;
            ReleaseMouseCapture();
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (State == null) return;
            int step = ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) ? 10 : 1;

            if (Editing)
            {
                if (e.Key == Key.Escape || e.Key == Key.Enter)
                {
                    CropMode(false);
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.Tab)
                {
                    int dir = ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) ? -1 : 1;
                    int n = State.ViewCount;
                    State.Active = (State.Active + dir + n) % n;
                    edge = Move;
                    Refresh();
                    e.Handled = true;
                    return;
                }
            }

            if (e.Key >= Key.D1 && e.Key <= Key.D9)
            {
                int idx = e.Key - Key.D1;
                if (Editing && idx < State.ViewCount)
                {
                    State.Active = idx;
                    edge = Move;
                    Refresh();
                    e.Handled = true;
                    return;
                }
                else if (!Editing && idx < State.Rows[ActiveRow].VCuts.Length)
                {
                    sel = new GuideRef(GuideKind.Vertical, ActiveRow, idx);
                    Refresh();
                    e.Handled = true;
                    return;
                }
            }

            int dx = (e.Key == Key.Left) ? -1 : ((e.Key == Key.Right) ? 1 : 0);
            int dy = (e.Key == Key.Up) ? -1 : ((e.Key == Key.Down) ? 1 : 0);
            if (dx == 0 && dy == 0) return;

            if (Editing)
            {
                Adjust(State.Box(State.Active), edge, dx * step, dy * step);
                e.Handled = true;
            }
            else if (!sel.IsNone)
            {
                if (sel.Kind == GuideKind.Horizontal && dy != 0)
                {
                    State.MoveHGuide(sel.Index, State.HCenter(sel.Index) + dy * step, true);
                    Updated();
                    e.Handled = true;
                }
                else if (sel.Kind == GuideKind.Vertical && dx != 0)
                {
                    State.MoveVGuide(sel.Row, sel.Index, State.VCenter(sel.Row, sel.Index) + dx * step, true);
                    Updated();
                    e.Handled = true;
                }
            }
        }
    }
}
