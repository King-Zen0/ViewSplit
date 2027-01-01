using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace ViewSplit
{
    sealed class Shell : Window
    {
        private readonly Grid Root;
        private readonly Board Canvas = new Board();
        private Job[] Jobs;
        private int Index;
        private string ParentFolder;
        private bool busy;
        private bool updatingCropBoxes;
        private readonly Geometry download;
        private string[] previousNames;

        public Shell()
        {
            Title = "ViewSplit";
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            MinWidth = 920.0;
            MinHeight = 580.0;
            Width = Math.Max(MinWidth, Math.Min(1180.0, SystemParameters.WorkArea.Width * 0.88));
            Height = Math.Max(MinHeight, Math.Min(850.0, SystemParameters.WorkArea.Height * 0.92));

            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml"))
            {
                Root = (Grid)XamlReader.Load(s);
            }
            Content = Root;

            Art.Welcome(Get<Canvas>("Illustration"));
            download = Get<System.Windows.Shapes.Path>("SaveIcon").Data;

            Canvas.Changed = delegate { InvalidateJob(); };
            Canvas.Info = delegate { Toolbar(); Footer(); };
            Get<Grid>("Workspace").Children.Add(Canvas);

            Click("Browse", Browse);
            Click("Open", Browse);
            Click("Smart", delegate { Reset(false); });
            Click("Equal", delegate { Reset(true); });
            Click("RowMinus", delegate { AdjustRows(-1); });
            Click("RowPlus", delegate { AdjustRows(1); });
            Click("ColMinus", delegate { AdjustCols(-1); });
            Click("ColPlus", delegate { AdjustCols(1); });
            Click("Presets", ShowGridMenu);
            Click("Manual", delegate { Canvas.CropMode(true); });
            Click("Done", delegate { Canvas.CropMode(false); });
            Click("PrevView", delegate { StepView(-1); });
            Click("NextView", delegate { StepView(1); });
            Click("FreeCrop", ToggleFreeCrop);
            Click("ResetOne", delegate
            {
                Canvas.State.ResetTrim(Canvas.State.Active);
                InvalidateJob();
                Canvas.Refresh();
                Canvas.Focus();
            });
            Click("ResetAll", delegate
            {
                Canvas.State.ResetAllTrims();
                InvalidateJob();
                Canvas.Refresh();
                Canvas.Focus();
            });
            Click("Change", ChooseParent);
            Click("Prev", delegate { Navigate(Index - 1); });
            Click("Next", delegate { Navigate(Index + 1); });
            Click("Export", SaveOrOpen);

            WireCropBox("CropX");
            WireCropBox("CropY");
            WireCropBox("CropW");
            WireCropBox("CropH");

            AllowDrop = true;
            PreviewDragOver += delegate(object sender, System.Windows.DragEventArgs e)
            {
                e.Effects = (!busy && e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
                    ? System.Windows.DragDropEffects.Copy
                    : System.Windows.DragDropEffects.None;
                e.Handled = true;
            };
            Drop += delegate(object sender, System.Windows.DragEventArgs e)
            {
                if (!busy && e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
                {
                    LoadFiles((string[])e.Data.GetData(System.Windows.DataFormats.FileDrop));
                }
            };
            PreviewKeyDown += OnShortcut;
            Closing += delegate(object sender, CancelEventArgs e)
            {
                if (busy) e.Cancel = true;
            };
        }

        private void WireCropBox(string name)
        {
            System.Windows.Controls.TextBox tb = Get<System.Windows.Controls.TextBox>(name);
            tb.KeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    ApplyCropBoxes();
                    Canvas.Focus();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    SyncCropBoxes();
                    Canvas.Focus();
                    e.Handled = true;
                }
            };
            tb.LostFocus += delegate
            {
                if (!updatingCropBoxes && Canvas.Editing)
                {
                    ApplyCropBoxes();
                }
            };
        }

        private void OnShortcut(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (busy)
            {
                e.Handled = true;
                return;
            }
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (ctrl && e.Key == Key.O)
            {
                Browse();
                e.Handled = true;
                return;
            }
            if (Jobs == null) return;

            if (ctrl && e.Key == Key.S)
            {
                SaveOrOpen();
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.R)
            {
                Reset(false);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && Canvas.Editing && !(Keyboard.FocusedElement is System.Windows.Controls.TextBox))
            {
                Canvas.CropMode(false);
                e.Handled = true;
            }
            else if (e.Key == Key.PageUp || e.Key == Key.PageDown)
            {
                Navigate(Index + ((e.Key == Key.PageUp) ? -1 : 1));
                e.Handled = true;
            }
        }

        private T Get<T>(string name) where T : class
        {
            return (T)Root.FindName(name);
        }

        private System.Windows.Controls.Button Btn(string name)
        {
            return Get<System.Windows.Controls.Button>(name);
        }

        private void ShowPart(string name, bool show)
        {
            Get<UIElement>(name).Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Label(string name, string value)
        {
            Get<TextBlock>(name).Text = value;
        }

        private void Click(string name, Action handler)
        {
            Btn(name).Click += delegate { handler(); };
        }

        private void Alert(string msg)
        {
            System.Windows.MessageBox.Show(this, msg, "ViewSplit", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void Wait(string what)
        {
            busy = (what != null);
            ShowPart("WaitPane", busy);
            if (busy) Label("Progress", what);
            Get<UIElement>("Editor").IsEnabled = !busy;
            Get<UIElement>("Welcome").IsEnabled = !busy;
            Btn("Open").IsEnabled = !busy;
        }

        private void Browse()
        {
            if (busy) return;
            Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
            dlg.Title = "Open image sheets";
            dlg.Multiselect = true;
            dlg.CheckFileExists = true;
            dlg.Filter = "Image sheets|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.tiff;*.tif|All files|*.*";
            if (dlg.ShowDialog(this) == true)
            {
                LoadFiles(dlg.FileNames);
            }
        }

        private void Present(Job[] jobs, int index, Sheet sheet)
        {
            Jobs = jobs;
            Index = index;
            ShowPart("Welcome", false);
            ShowPart("Editor", true);
            ShowPart("Open", true);
            ShowPart("Private", false);
            ShowPart("FileInfo", true);
            ShowPart("Pager", Jobs.Length > 1);
            Btn("Prev").IsEnabled = index > 0;
            Btn("Next").IsEnabled = index + 1 < Jobs.Length;
            Label("Page", (index + 1) + " / " + Jobs.Length);
            Label("Name", Path.GetFileName(sheet.FilePath));
            Get<TextBlock>("Name").ToolTip = sheet.FilePath;
            Label("Size", sheet.W + " × " + sheet.H + " px");

            Plan plan = Jobs[index].For(sheet);
            previousNames = (string[])plan.Labels.Clone();
            Canvas.Set(sheet, plan);
            Footer();
        }

        public async void LoadFiles(string[] paths)
        {
            if (busy || paths == null) return;
            Job[] jobs = paths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).Select(p => new Job(p)).ToArray();
            if (jobs.Length == 0)
            {
                Alert("Drop one or more image files here.");
                return;
            }
            Wait("Finding rows and gaps…");
            try
            {
                Sheet s = await Task.Run(() => new Sheet(jobs[0].File));
                Present(jobs, 0, s);
            }
            catch (Exception ex)
            {
                Alert("Could not open " + Path.GetFileName(jobs[0].File) + ".\n\n" + ex.Message);
            }
            finally
            {
                Wait(null);
            }
        }

        private async void Navigate(int index)
        {
            if (busy || Jobs == null || index < 0 || index >= Jobs.Length || index == Index) return;
            Wait("Reading sheet…");
            try
            {
                Sheet s = await Task.Run(() => new Sheet(Jobs[index].File));
                Present(Jobs, index, s);
            }
            catch (Exception ex)
            {
                Alert("Could not open " + Path.GetFileName(Jobs[index].File) + ".\n\n" + ex.Message);
            }
            finally
            {
                Wait(null);
            }
        }

        private void AdjustRows(int delta)
        {
            if (Canvas.State == null || Canvas.Source == null) return;
            int next = Plan.Limit(Canvas.State.RowCount + delta, 1, Plan.MaxRows);
            if (next == Canvas.State.RowCount) return;
            Canvas.State.SetRowCount(Canvas.Source, next);
            InvalidateJob();
            Canvas.Refresh();
            Canvas.Focus();
        }

        private void AdjustCols(int delta)
        {
            if (Canvas.State == null || Canvas.Source == null) return;
            int r = Canvas.ActiveRow;
            int next = Plan.Limit(Canvas.State.Rows[r].ColCount + delta, 1, Plan.MaxCols);
            if (next == Canvas.State.Rows[r].ColCount) return;
            Canvas.State.SetRowColCount(Canvas.Source, r, next);
            InvalidateJob();
            Canvas.Refresh();
            Canvas.Focus();
        }

        private void ShowGridMenu()
        {
            if (Canvas.State == null || Canvas.Source == null) return;
            ContextMenu menu = new ContextMenu();
            menu.PlacementTarget = Btn("Presets");
            menu.Placement = PlacementMode.Bottom;

            int[][] presets = new int[][]
            {
                new int[] { 1, 2 }, new int[] { 1, 3 }, new int[] { 1, 4 },
                new int[] { 2, 1 }, new int[] { 2, 2 }, new int[] { 2, 3 }, new int[] { 2, 4 },
                new int[] { 3, 2 }, new int[] { 3, 3 }, new int[] { 4, 4 }
            };

            for (int i = 0; i < presets.Length; i++)
            {
                int rows = presets[i][0];
                int cols = presets[i][1];
                MenuItem mi = new MenuItem();
                mi.Header = rows + " × " + cols + "  (" + (rows * cols) + " views)";
                mi.Padding = new Thickness(8, 4, 16, 4);
                mi.Click += delegate
                {
                    Canvas.State.SetGrid(Canvas.Source, rows, cols, false);
                    InvalidateJob();
                    Canvas.CropMode(false);
                };
                menu.Items.Add(mi);
            }

            if (Canvas.State.RowCount > 1)
            {
                menu.Items.Add(new Separator());
                int activeRow = Canvas.ActiveRow;
                int targetCols = Canvas.State.Rows[activeRow].ColCount;
                MenuItem sync = new MenuItem();
                sync.Header = "Set all rows to " + targetCols + " cols";
                sync.Padding = new Thickness(8, 4, 16, 4);
                sync.Click += delegate
                {
                    Canvas.State.SetGrid(Canvas.Source, Canvas.State.RowCount, targetCols, false);
                    InvalidateJob();
                    Canvas.Refresh();
                };
                menu.Items.Add(sync);
            }

            menu.IsOpen = true;
        }

        private void StepView(int delta)
        {
            if (Canvas.State == null) return;
            int n = Canvas.State.ViewCount;
            if (n <= 0) return;
            Canvas.State.Active = (Canvas.State.Active + delta + n) % n;
            Canvas.Refresh();
            Canvas.Focus();
        }

        private void ToggleFreeCrop()
        {
            if (Canvas.State == null) return;
            int i = Canvas.State.Active;
            bool nowFree = !Canvas.State.IsFreeTrim(i);
            Int32Rect box = Canvas.State.Box(i);
            Canvas.State.SetBox(i, box, nowFree);
            if (!nowFree) Canvas.State.FitTrims();
            InvalidateJob();
            Canvas.Refresh();
            Canvas.Focus();
        }

        private void SyncCropBoxes()
        {
            if (Canvas.State == null) return;
            updatingCropBoxes = true;
            try
            {
                Int32Rect b = Canvas.State.Box(Canvas.State.Active);
                Get<System.Windows.Controls.TextBox>("CropX").Text = b.X.ToString();
                Get<System.Windows.Controls.TextBox>("CropY").Text = b.Y.ToString();
                Get<System.Windows.Controls.TextBox>("CropW").Text = b.Width.ToString();
                Get<System.Windows.Controls.TextBox>("CropH").Text = b.Height.ToString();
            }
            finally
            {
                updatingCropBoxes = false;
            }
        }

        private void ApplyCropBoxes()
        {
            if (Canvas.State == null) return;
            int x, y, w, h;
            if (!int.TryParse(Get<System.Windows.Controls.TextBox>("CropX").Text, out x) ||
                !int.TryParse(Get<System.Windows.Controls.TextBox>("CropY").Text, out y) ||
                !int.TryParse(Get<System.Windows.Controls.TextBox>("CropW").Text, out w) ||
                !int.TryParse(Get<System.Windows.Controls.TextBox>("CropH").Text, out h))
            {
                SyncCropBoxes();
                return;
            }

            int idx = Canvas.State.Active;
            bool free = Canvas.State.IsFreeTrim(idx);
            Int32Rect bounds = free ? new Int32Rect(0, 0, Canvas.State.W, Canvas.State.H) : Canvas.State.Full(idx);

            x = Plan.Limit(x, bounds.X, bounds.X + bounds.Width - 1);
            y = Plan.Limit(y, bounds.Y, bounds.Y + bounds.Height - 1);
            w = Plan.Limit(w, 1, bounds.X + bounds.Width - x);
            h = Plan.Limit(h, 1, bounds.Y + bounds.Height - y);

            Canvas.State.SetBox(idx, new Int32Rect(x, y, w, h), free);
            InvalidateJob();
            Canvas.Refresh();
        }

        private void ChooseParent()
        {
            ContextMenu menu = new ContextMenu();
            menu.PlacementTarget = Btn("Change");
            menu.Placement = PlacementMode.Top;

            MenuItem beside = new MenuItem();
            beside.Header = "Beside each original";
            beside.IsChecked = (ParentFolder == null);
            beside.Click += delegate { SetParent(null); };

            MenuItem other = new MenuItem();
            other.Header = "Choose another location…";
            other.IsChecked = (ParentFolder != null);
            other.Click += delegate
            {
                using (System.Windows.Forms.FolderBrowserDialog fbd = new System.Windows.Forms.FolderBrowserDialog())
                {
                    fbd.Description = "Create a new subfolder for each sheet in this folder";
                    fbd.SelectedPath = ParentFolder ?? Path.GetDirectoryName(Canvas.Source.FilePath);
                    if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    {
                        SetParent(fbd.SelectedPath);
                    }
                }
            };

            menu.Items.Add(beside);
            menu.Items.Add(other);
            menu.IsOpen = true;
        }

        private void SetParent(string folder)
        {
            if (folder == ParentFolder) return;
            ParentFolder = folder;
            for (int i = 0; i < Jobs.Length; i++) Jobs[i].Output = null;
            Footer();
        }

        private void Reset(bool equal)
        {
            if (equal) Canvas.State.ResetEqual(Canvas.Source);
            else Canvas.State.ResetSmart(Canvas.Source);
            InvalidateJob();
            Canvas.CropMode(false);
        }

        private void InvalidateJob()
        {
            if (Jobs == null || Canvas.State == null) return;
            if (previousNames == null || !previousNames.SequenceEqual(Canvas.State.Labels))
            {
                Jobs[Index].Output = null;
                previousNames = (string[])Canvas.State.Labels.Clone();
            }
            else
            {
                Jobs[Index].Output = null;
            }
            Footer();
        }

        private void Active(string id, bool on)
        {
            System.Windows.Controls.Button b = Btn(id);
            b.BorderBrush = Art.Color(on ? "#A49BEC" : "#DADBEB");
            b.Background = Art.Color(on ? "#EAE8FF" : "#FFFFFF");
            b.Foreground = Art.Color(on ? "#4F3AC6" : "#38384D");
        }

        private void Toolbar()
        {
            Plan st = Canvas.State;
            if (st == null) return;

            bool edit = Canvas.Editing;
            bool warn = !edit && st.AnyWarning;
            ShowPart("Modes", !edit);
            ShowPart("CropTools", edit);
            Active("Smart", st.Mode == 0);
            Active("Equal", st.Mode == 1);

            int ar = Canvas.ActiveRow;
            Label("RowCountLabel", st.RowCount.ToString());
            Label("ColCountLabel", st.Rows[ar].ColCount.ToString());
            Label("ColRowPrefix", (st.RowCount > 1) ? ("R" + (ar + 1) + " cols") : "Cols");
            Btn("RowMinus").IsEnabled = st.RowCount > 1;
            Btn("RowPlus").IsEnabled = st.RowCount < Plan.MaxRows;
            Btn("ColMinus").IsEnabled = st.Rows[ar].ColCount > 1;
            Btn("ColPlus").IsEnabled = st.Rows[ar].ColCount < Plan.MaxCols;

            Int32Rect box = st.Box(st.Active);
            Label("TrimSize", st.Labels[st.Active] + "  (" + (st.Active + 1) + "/" + st.ViewCount + ")");

            if (edit)
            {
                bool free = st.IsFreeTrim(st.Active);
                Active("FreeCrop", free);
                System.Windows.Controls.Button fc = Btn("FreeCrop");
                if (free)
                {
                    fc.BorderBrush = Art.Color("#5EEAD4");
                    fc.Background = Art.Color("#CCFBF1");
                    fc.Foreground = Art.Color("#0F766E");
                }
                Btn("ResetOne").IsEnabled = !st.Trim[st.Active].IsEmpty;
                Btn("ResetAll").IsEnabled = st.HasAnyTrim();
                SyncCropBoxes();
            }

            GuideRef g = Canvas.SelectedGuide;
            string hint;
            if (edit)
            {
                hint = st.IsFreeTrim(st.Active)
                    ? "Free crop ON · Tab next"
                    : "Drag edges · Tab next";
            }
            else if (!g.IsNone)
            {
                if (g.Kind == GuideKind.Horizontal)
                {
                    hint = "Row " + (g.Index + 1) + " · " + st.HCenter(g.Index) + " px · ↑↓";
                }
                else
                {
                    hint = ((st.RowCount > 1) ? ("R" + (g.Row + 1) + " ") : "") +
                        "Div " + (g.Index + 1) + " · " + st.VCenter(g.Row, g.Index) + " px · ←→";
                }
            }
            else if (warn)
            {
                hint = "Check orange guides.";
            }
            else
            {
                hint = (st.RowCount > 1)
                    ? "Drag dividers · 2× click to crop"
                    : "Drag dividers · 2× click to crop";
            }

            Label("Hint", hint);
            Get<TextBlock>("Hint").ToolTip = hint;
            Get<TextBlock>("Hint").Foreground = Art.Color(warn ? "#A74604" : "#64677A");
        }

        private void Footer()
        {
            if (Jobs == null || Canvas.State == null) return;
            Job current = Jobs[Index];
            string outPath = current.Output;
            int unsaved = Jobs.Count(j => j.Output == null);
            bool allSaved = (unsaved == 0);
            bool multi = (Jobs.Length > 1);
            int viewCount = Canvas.State.ViewCount;

            string folder = ParentFolder ?? Path.GetDirectoryName(Canvas.Source.FilePath);
            string name = (outPath != null) ? Path.GetFileName(outPath) : Canvas.Source.Stem;

            Label("Target", allSaved
                ? (multi ? (Jobs.Length + " folders saved") : ("Saved " + viewCount + " PNGs in " + name))
                : (multi ? "One folder per sheet" : ("New folder  ·  " + name)));

            Label("Location", allSaved
                ? (outPath ?? folder)
                : (multi ? (ParentFolder ?? "Beside each original   ·   Each sheet detects its own rows & columns") : folder));

            Get<TextBlock>("Location").ToolTip = outPath ?? folder;

            Label("SaveLabel", allSaved
                ? "Open folder"
                : (multi ? ("Save " + unsaved + ((unsaved == 1) ? " sheet" : " sheets")) : ("Save " + viewCount + ((viewCount == 1) ? " PNG" : " PNGs"))));

            Get<System.Windows.Shapes.Path>("SaveIcon").Data = allSaved
                ? (Geometry)Root.FindResource("folder")
                : download;

            Btn("Export").Background = Art.Color(allSaved ? "#206650" : "#5946DD");
            Btn("Export").BorderBrush = Art.Color(allSaved ? "#18523F" : "#4838BD");
            Btn("Export").ToolTip = allSaved ? "Open the current sheet's output folder" : "Export as PNG (Ctrl+S)";
        }

        private async void SaveOrOpen()
        {
            if (busy || Jobs == null) return;

            if (Jobs.All(j => j.Output != null))
            {
                string outDir = Jobs[Index].Output;
                if (Directory.Exists(outDir))
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", "\"" + outDir + "\"");
                        psi.UseShellExecute = false;
                        Process.Start(psi);
                    }
                    catch
                    {
                        Alert("Your files are in\n" + outDir);
                    }
                    return;
                }
                InvalidateJob();
            }

            List<string> failures = new List<string>();
            Canvas.CropMode(false);
            Wait("Saving views…");
            try
            {
                for (int i = 0; i < Jobs.Length; i++)
                {
                    Job job = Jobs[i];
                    if (job.Output != null) continue;
                    Label("Progress", (Jobs.Length == 1)
                        ? ("Saving " + Canvas.State.ViewCount + " views…")
                        : ("Saving sheet " + (i + 1) + " of " + Jobs.Length + "…"));
                    Sheet cur = (i == Index) ? Canvas.Source : null;
                    string parent = ParentFolder;
                    try
                    {
                        job.Output = await Task.Run(() =>
                        {
                            Sheet sh = cur ?? new Sheet(job.File);
                            Plan pl = job.For(sh);
                            return sh.Export(pl, pl.Labels, parent);
                        });
                    }
                    catch (Exception ex)
                    {
                        failures.Add(Path.GetFileName(job.File) + "\n" + ex.Message);
                    }
                }
            }
            finally
            {
                Wait(null);
                Footer();
            }

            if (failures.Count > 0)
            {
                Alert("Could not save " + failures.Count + " sheet(s).\n\n" +
                    string.Join("\n\n", failures.Take(3)) +
                    "\n\nCheck the image and try another output folder.");
            }
        }
    }
}
