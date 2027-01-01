using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ViewSplit
{
    struct SeamResult
    {
        public int[] Cut;
        public bool Clear;
        public bool Warn;
    }

    struct Span
    {
        public int Start;
        public int End; // inclusive
        public long Ink;

        public Span(int start, int end, long ink)
        {
            Start = start;
            End = end;
            Ink = ink;
        }

        public int Length
        {
            get { return End - Start + 1; }
        }
    }

    sealed class Sheet
    {
        private const long MaxArea = 50000000L;
        private const int MaxSide = 32768;
        private const long MaxFileBytes = 314572800L;

        private static readonly HashSet<string> ReservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        public string FilePath;
        public BitmapSource Image;
        public int W;
        public int H;
        public byte[] Background = new byte[4];
        public bool HasBackground;

        // Auto-detected multi-row & per-row variable column layout
        public int[][] AutoHCuts = new int[0][];
        public bool[] AutoHWarn = new bool[0];
        public int[][][] AutoRowVCuts = new int[0][][];
        public bool[][] AutoRowVWarn = new bool[0][];

        private byte[] pixels;

        // Cached downsampled distance map relative to Background
        private byte[] grid;
        private int gw;
        private int gh;
        private int step = 1;

        public Sheet(string path)
        {
            FilePath = Path.GetFullPath(path);
            BitmapSource loaded = Load(FilePath);
            W = loaded.PixelWidth;
            H = loaded.PixelHeight;
            pixels = new byte[W * H * 4];
            loaded.CopyPixels(pixels, W * 4, 0);
            Image = BitmapSource.Create(W, H, 96.0, 96.0, PixelFormats.Bgra32, null, pixels, W * 4);
            Image.Freeze();
            Analyze();
        }

        // Constructor for unit tests / in-memory images
        internal Sheet(string virtualPath, int w, int h, byte[] bgraPixels)
        {
            SizeCheck(w, h);
            FilePath = Path.GetFullPath(virtualPath);
            W = w;
            H = h;
            pixels = bgraPixels;
            Image = BitmapSource.Create(W, H, 96.0, 96.0, PixelFormats.Bgra32, null, pixels, W * 4);
            Image.Freeze();
            Analyze();
        }

        private static void SizeCheck(int w, int h)
        {
            if (w < 2 || h < 2)
            {
                throw new InvalidDataException("The sheet needs at least 2 × 2 pixels.");
            }
            if ((long)w * h > MaxArea || w > MaxSide || h > MaxSide)
            {
                throw new InvalidDataException("Choose a sheet under 50 megapixels and 32,768 pixels per side.");
            }
        }

        private static BitmapSource Load(string path)
        {
            using (FileStream fs = File.OpenRead(path))
            {
                if (fs.Length > MaxFileBytes)
                {
                    throw new InvalidDataException("This file is over 300 MB. Choose a smaller sheet.");
                }
                byte[] header = new byte[12];
                fs.Read(header, 0, header.Length);
                fs.Position = 0L;
                bool isWebp = Encoding.ASCII.GetString(header, 0, 4) == "RIFF" &&
                              Encoding.ASCII.GetString(header, 8, 4) == "WEBP";

                BitmapFrame frame;
                try
                {
                    BitmapDecoder decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                    ReadOnlyCollection<BitmapFrame> frames = decoder.Frames;
                    frame = frames[0];
                }
                catch
                {
                    throw new InvalidDataException(isWebp
                        ? "This computer needs the Windows WebP Image Extensions for WebP files. You can also open a PNG."
                        : "Unable to read this image. Try a PNG, JPEG, WebP, BMP or TIFF.");
                }

                SizeCheck(frame.PixelWidth, frame.PixelHeight);

                int orientation = 1;
                try
                {
                    BitmapMetadata meta = frame.Metadata as BitmapMetadata;
                    if (meta != null)
                    {
                        object q = meta.GetQuery("/app1/ifd/{ushort=274}") ?? meta.GetQuery("/ifd/{ushort=274}");
                        if (q != null)
                        {
                            orientation = Convert.ToInt32(q);
                        }
                    }
                }
                catch
                {
                }

                BitmapSource converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0.0);
                if (orientation >= 2 && orientation <= 8)
                {
                    Matrix m = Matrix.Identity;
                    if (orientation == 2 || orientation == 5 || orientation == 7)
                    {
                        m.Scale(-1.0, 1.0);
                    }
                    if (orientation == 4)
                    {
                        m.Scale(1.0, -1.0);
                    }
                    if (orientation == 3)
                    {
                        m.Rotate(180.0);
                    }
                    if (orientation == 5 || orientation == 8)
                    {
                        m.Rotate(270.0);
                    }
                    if (orientation == 6 || orientation == 7)
                    {
                        m.Rotate(90.0);
                    }
                    converted = new TransformedBitmap(converted, new MatrixTransform(m));
                }

                return new CachedBitmap(converted, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            }
        }

        public int[] FlatV(int x)
        {
            x = Plan.Limit(x, 0, W);
            int[] arr = new int[H];
            for (int y = 0; y < H; y++) arr[y] = x;
            return arr;
        }

        public int[] FlatH(int y)
        {
            y = Plan.Limit(y, 0, H);
            int[] arr = new int[W];
            for (int x = 0; x < W; x++) arr[x] = y;
            return arr;
        }

        public int EqualV(int index, int count)
        {
            return ((index + 1) * W + count / 2) / count;
        }

        public int EqualH(int index, int count)
        {
            return ((index + 1) * H + count / 2) / count;
        }

        private int Distance(int offset)
        {
            return DistanceTo(offset, Background);
        }

        private int DistanceTo(int offset, byte[] target)
        {
            int a = pixels[offset + 3];
            int ba = target[3];
            int d = Math.Abs(a - ba);
            for (int c = 0; c < 3; c++)
            {
                int cd = Math.Abs(pixels[offset + c] * a - target[c] * ba) / 255;
                if (cd > d) d = cd;
            }
            return d;
        }

        private bool SampleRingBackground(int inset, out byte[] color, out double dominantFrac)
        {
            color = new byte[4];
            dominantFrac = 0.0;
            if (inset < 0 || inset * 2 >= W || inset * 2 >= H) return false;

            Dictionary<int, List<int>> buckets = new Dictionary<int, List<int>>();
            List<int> best = null;
            int total = 0;

            int x0 = inset;
            int x1 = W - 1 - inset;
            int y0 = inset;
            int y1 = H - 1 - inset;
            int wSpan = x1 - x0 + 1;
            int hSpan = y1 - y0 + 1;

            for (int side = 0; side < 4; side++)
            {
                int len = (side < 2) ? wSpan : hSpan;
                int stride = Math.Max(1, len / 900);
                for (int i = 0; i < len; i += stride)
                {
                    int px, py;
                    if (side == 0) { px = x0 + i; py = y0; }
                    else if (side == 1) { px = x0 + i; py = y1; }
                    else if (side == 2) { px = x0; py = y0 + i; }
                    else { px = x1; py = y0 + i; }

                    int offset = (py * W + px) * 4;
                    int key = (pixels[offset + 3] < 12)
                        ? -1
                        : (pixels[offset] >> 4)
                          + ((pixels[offset + 1] >> 4) << 4)
                          + ((pixels[offset + 2] >> 4) << 8)
                          + ((pixels[offset + 3] >> 4) << 12);

                    List<int> list;
                    if (!buckets.TryGetValue(key, out list))
                    {
                        list = new List<int>();
                        buckets[key] = list;
                    }
                    list.Add(offset);
                    total++;
                    if (best == null || list.Count > best.Count)
                    {
                        best = list;
                    }
                }
            }

            if (best == null || total == 0) return false;

            for (int c = 0; c < 4; c++)
            {
                int[] hist = new int[256];
                for (int k = 0; k < best.Count; k++)
                {
                    hist[pixels[best[k] + c]]++;
                }
                int mode = 0;
                for (int v = 1; v < 256; v++)
                {
                    if (hist[v] > hist[mode]) mode = v;
                }
                color[c] = (byte)mode;
            }

            if (color[3] < 12) Array.Clear(color, 0, 4);
            dominantFrac = best.Count / (double)total;
            return dominantFrac > 0.3;
        }

        private bool FindBackground()
        {
            byte[] edgeColor;
            double edgeFrac;
            bool edgeOk = SampleRingBackground(0, out edgeColor, out edgeFrac);

            // Check a slightly inset ring in case the image has a thin printed outer frame/border
            int inset = Math.Max(4, Math.Min(W, H) / 60);
            byte[] insetColor;
            double insetFrac;
            bool insetOk = SampleRingBackground(inset, out insetColor, out insetFrac);

            byte[] chosen = edgeColor;
            bool ok = edgeOk;

            if (insetOk && edgeOk)
            {
                int diff = Math.Abs(edgeColor[3] - insetColor[3]);
                for (int c = 0; c < 3; c++)
                {
                    int cd = Math.Abs(edgeColor[c] - insetColor[c]);
                    if (cd > diff) diff = cd;
                }
                if (diff > 16)
                {
                    // Sample interior pixels sparsely to see which color is the true canvas background
                    int edgeHits = 0;
                    int insetHits = 0;
                    int sx = Math.Max(1, W / 80);
                    int sy = Math.Max(1, H / 80);
                    for (int y = inset; y < H - inset; y += sy)
                    {
                        int rowBase = y * W;
                        for (int x = inset; x < W - inset; x += sx)
                        {
                            int off = (rowBase + x) * 4;
                            if (DistanceTo(off, edgeColor) <= 20) edgeHits++;
                            if (DistanceTo(off, insetColor) <= 20) insetHits++;
                        }
                    }
                    if (insetHits > edgeHits * 1.35)
                    {
                        chosen = insetColor;
                        ok = true;
                    }
                }
            }
            else if (insetOk && !edgeOk)
            {
                chosen = insetColor;
                ok = true;
            }

            Array.Copy(chosen, Background, 4);
            return ok;
        }

        private void BuildGrid()
        {
            step = Math.Max(1, (Math.Max(W, H) + 2199) / 2200);
            gw = (W - 1) / step + 1;
            gh = (H - 1) / step + 1;
            grid = new byte[gw * gh];
            for (int gy = 0; gy < gh; gy++)
            {
                int py = gy * step;
                int rowBase = py * W;
                int gRow = gy * gw;
                for (int gx = 0; gx < gw; gx++)
                {
                    int offset = (rowBase + gx * step) * 4;
                    grid[gRow + gx] = (byte)Distance(offset);
                }
            }
        }

        private void Analyze()
        {
            HasBackground = FindBackground();
            if (!HasBackground || W < 16 || H < 16)
            {
                // Fallback to classic 1x4 equal layout when no clear background exists
                AutoHCuts = new int[0][];
                AutoHWarn = new bool[0];
                int[][] vc = new int[3][];
                bool[] vw = new bool[3];
                for (int i = 0; i < 3; i++)
                {
                    vc[i] = FlatV(EqualV(i, 4));
                    vw[i] = true;
                }
                AutoRowVCuts = new int[][][] { vc };
                AutoRowVWarn = new bool[][] { vw };
                return;
            }

            BuildGrid();

            // Step 1: Detect outer border frame thickness (so thin printed frames don't block gap detection)
            int padTop, padBot, padLeft, padRight;
            DetectOuterBorder(out padTop, out padBot, out padLeft, out padRight);

            int innerY0 = padTop;
            int innerY1 = H - 1 - padBot;
            int innerX0 = padLeft;
            int innerX1 = W - 1 - padRight;
            if (innerY1 <= innerY0 + 8) { innerY0 = 0; innerY1 = H - 1; }
            if (innerX1 <= innerX0 + 8) { innerX0 = 0; innerX1 = W - 1; }

            // Step 2: Try detecting thin printed horizontal grid lines at full Y resolution first
            List<int> rowCutY = FindThinLinesHorizontal(innerY0, innerY1, innerX0, innerX1);
            List<bool> rowWarnList = new List<bool>();
            bool rowsFromGridLines = (rowCutY.Count > 0);
            if (rowsFromGridLines)
            {
                for (int r = 0; r < rowCutY.Count; r++) rowWarnList.Add(false);
            }
            else
            {
                // Step 2b: Fall back to whitespace row gaps (using inner frame bounds)
                int gy0 = Plan.Limit(innerY0 / step, 0, gh - 1);
                int gy1 = Plan.Limit(innerY1 / step, gy0, gh - 1);
                int gx0 = Plan.Limit(innerX0 / step, 0, gw - 1);
                int gx1 = Plan.Limit(innerX1 / step, gx0, gw - 1);

                List<Span> rowSpans = DetectSpansHorizontal(gy0, gy1, gx0, gx1, true);
                bool rowsHadNoise = false;

                if (rowSpans.Count <= 1)
                {
                    List<Span> softRows = DetectSpansHorizontal(gy0, gy1, gx0, gx1, false);
                    if (softRows.Count >= 2)
                    {
                        rowSpans = softRows;
                        rowsHadNoise = true;
                    }
                }

                if (rowSpans.Count >= 2)
                {
                    for (int r = 0; r < rowSpans.Count - 1; r++)
                    {
                        int gStart = rowSpans[r].End + 1;
                        int gEnd = rowSpans[r + 1].Start - 1;
                        if (gEnd < gStart)
                        {
                            int mid = (rowSpans[r].End + rowSpans[r + 1].Start) / 2;
                            rowCutY.Add(Plan.Limit(mid * step, 1, H - 1));
                            rowWarnList.Add(true);
                        }
                        else
                        {
                            int bestGy = BestGapSliceHorizontal(gStart, gEnd, gx0, gx1);
                            int py = Plan.Limit(bestGy * step, 1, H - 1);
                            rowCutY.Add(py);
                            rowWarnList.Add(rowsHadNoise && GapHasStrongInkHorizontal(bestGy, gx0, gx1));
                        }
                    }
                }
            }

            int rowCount = Math.Max(1, rowCutY.Count + 1);
            AutoHCuts = new int[rowCount - 1][];
            AutoHWarn = new bool[rowCount - 1];
            for (int r = 0; r < rowCount - 1; r++)
            {
                AutoHCuts[r] = FlatH(rowCutY[r]);
                AutoHWarn[r] = rowWarnList[r];
            }

            // Step 3: Independently analyze columns inside EACH row band!
            // (Checks thin printed vertical grid lines FIRST, then falls back to whitespace gap detection!)
            AutoRowVCuts = new int[rowCount][][];
            AutoRowVWarn = new bool[rowCount][];

            for (int r = 0; r < rowCount; r++)
            {
                int yStart = (r == 0) ? innerY0 : (rowCutY[r - 1] + 2);
                int yEnd = (r == rowCount - 1) ? (innerY1 + 1) : (rowCutY[r] - 2);
                if (yEnd <= yStart + 4)
                {
                    yStart = (r == 0) ? 0 : rowCutY[r - 1];
                    yEnd = (r == rowCount - 1) ? H : rowCutY[r];
                }

                List<int> vLines = FindThinLinesVertical(yStart, yEnd - 1, innerX0, innerX1);
                if (vLines.Count > 0)
                {
                    int[][] vc = new int[vLines.Count][];
                    bool[] vw = new bool[vLines.Count];
                    for (int c = 0; c < vLines.Count; c++)
                    {
                        vc[c] = FlatV(vLines[c]);
                        vw[c] = false;
                    }
                    AutoRowVCuts[r] = vc;
                    AutoRowVWarn[r] = vw;
                }
                else
                {
                    bool[] vWarn;
                    AutoRowVCuts[r] = DetectRowColumns(yStart, yEnd, innerX0, innerX1, rowCount == 1, out vWarn);
                    AutoRowVWarn[r] = vWarn;
                }
            }
        }

        private void DetectOuterBorder(out int padTop, out int padBot, out int padLeft, out int padRight)
        {
            padTop = 0; padBot = 0; padLeft = 0; padRight = 0;
            int maxPadY = Math.Min(12, H / 40);
            int maxPadX = Math.Min(12, W / 40);
            int xs = Math.Max(1, W / 500);
            int ys = Math.Max(1, H / 500);

            for (int y = 0; y < maxPadY; y++)
            {
                if (RowCoverage(y, 0, W - 1, xs, 20) >= 0.70) padTop = y + 1;
                else break;
            }
            for (int y = H - 1; y >= H - maxPadY; y--)
            {
                if (RowCoverage(y, 0, W - 1, xs, 20) >= 0.70) padBot = H - y;
                else break;
            }
            for (int x = 0; x < maxPadX; x++)
            {
                if (ColCoverage(x, 0, H - 1, ys, 20) >= 0.70) padLeft = x + 1;
                else break;
            }
            for (int x = W - 1; x >= W - maxPadX; x--)
            {
                if (ColCoverage(x, 0, H - 1, ys, 20) >= 0.70) padRight = W - x;
                else break;
            }
        }

        private double RowCoverage(int y, int x0, int x1, int xStride, int threshold)
        {
            int hits = 0, total = 0;
            int rowBase = y * W;
            for (int x = x0; x <= x1; x += xStride)
            {
                if (Distance((rowBase + x) * 4) > threshold) hits++;
                total++;
            }
            return (total > 0) ? (hits / (double)total) : 0.0;
        }

        private double ColCoverage(int x, int y0, int y1, int yStride, int threshold)
        {
            int hits = 0, total = 0;
            for (int y = y0; y <= y1; y += yStride)
            {
                if (Distance((y * W + x) * 4) > threshold) hits++;
                total++;
            }
            return (total > 0) ? (hits / (double)total) : 0.0;
        }

        private List<int> FindThinLinesHorizontal(int y0, int y1, int x0, int x1)
        {
            int len = y1 - y0 + 1;
            if (len < 32) return new List<int>();
            int xStride = Math.Max(1, (x1 - x0 + 1) / 700);
            double[] cov = new double[len];
            for (int i = 0; i < len; i++)
            {
                cov[i] = RowCoverage(y0 + i, x0, x1, xStride, 24);
            }
            return ExtractThinLines(cov, y0, len);
        }

        private List<int> FindThinLinesVertical(int y0, int y1, int x0, int x1)
        {
            int len = x1 - x0 + 1;
            if (len < 32 || y1 - y0 < 16) return new List<int>();
            int yStride = Math.Max(1, (y1 - y0 + 1) / 700);
            double[] cov = new double[len];
            for (int i = 0; i < len; i++)
            {
                cov[i] = ColCoverage(x0 + i, y0, y1, yStride, 24);
            }
            return ExtractThinLines(cov, x0, len);
        }

        private static List<int> ExtractThinLines(double[] cov, int offset, int len)
        {
            List<int> result = new List<int>();
            int maxThick = Math.Max(8, len / 100);
            int minPos = Math.Max(4, (int)(len * 0.05));
            int maxPos = Math.Min(len - 5, (int)(len * 0.95));
            int flankWin = Math.Max(6, Math.Min(22, len / 40));

            int i = 0;
            while (i < len)
            {
                if (cov[i] < 0.65) { i++; continue; }
                int s = i;
                while (i < len && cov[i] >= 0.65) i++;
                int e = i - 1;
                int thick = e - s + 1;
                if (thick > maxThick) continue;

                int center = (s + e) / 2;
                if (center < minPos || center > maxPos) continue;

                double peak = 0.0;
                int best = s;
                for (int k = s; k <= e; k++)
                {
                    if (cov[k] > peak) { peak = cov[k]; best = k; }
                }
                if (peak < 0.72) continue;

                int leftLo = Math.Max(0, s - flankWin);
                int rightHi = Math.Min(len - 1, e + flankWin);
                double leftMin = 1.0;
                for (int k = leftLo; k < s; k++) { if (cov[k] < leftMin) leftMin = cov[k]; }
                double rightMin = 1.0;
                for (int k = e + 1; k <= rightHi; k++) { if (cov[k] < rightMin) rightMin = cov[k]; }

                if (leftMin < 0.18 && rightMin < 0.18)
                {
                    result.Add(offset + best);
                }
            }
            return result;
        }

        private bool GapHasStrongInkHorizontal(int gy, int gx0, int gx1)
        {
            int gRow = gy * gw;
            for (int gx = gx0; gx <= gx1; gx++)
            {
                if (grid[gRow + gx] > 32) return true;
            }
            return false;
        }

        private List<Span> DetectSpansHorizontal(int gy0, int gy1, int gx0, int gx1, bool strict)
        {
            int len = gy1 - gy0 + 1;
            int cross = gx1 - gx0 + 1;
            if (len < 6 || cross < 4) return new List<Span>();

            int[] strong = new int[len];
            long totalInk = 0;
            for (int i = 0; i < len; i++)
            {
                int gRow = (gy0 + i) * gw;
                int c = 0;
                for (int gx = gx0; gx <= gx1; gx++)
                {
                    if (grid[gRow + gx] > 32) c++;
                }
                strong[i] = c;
                totalInk += c;
            }
            if (totalInk == 0) return new List<Span>();

            // When strict: require 0 strong foreground pixels across entire row.
            // When soft: allow tiny stray pixels (<= 0.35% of width, capped at 3) and require gap height >= 2.
            int noiseTol = strict ? 0 : Math.Min(3, Math.Max(1, (int)(cross * 0.0035)));
            int minGap = strict ? 1 : Math.Max(2, (int)Math.Round(len * 0.006));

            List<Span> raw = ExtractSpans(strong, gy0, noiseTol);
            if (raw.Count <= 1) return raw;

            // Merge spans separated by tiny gaps in soft mode
            if (minGap > 1)
            {
                List<Span> mergedGap = new List<Span>();
                mergedGap.Add(raw[0]);
                for (int i = 1; i < raw.Count; i++)
                {
                    Span prev = mergedGap[mergedGap.Count - 1];
                    int gap = raw[i].Start - prev.End - 1;
                    if (gap < minGap)
                    {
                        mergedGap[mergedGap.Count - 1] = new Span(prev.Start, raw[i].End, prev.Ink + raw[i].Ink);
                    }
                    else
                    {
                        mergedGap.Add(raw[i]);
                    }
                }
                raw = mergedGap;
            }

            if (raw.Count <= 1) return raw;

            int contentSpan = raw[raw.Count - 1].End - raw[0].Start + 1;
            int minBand = Math.Max(4, (int)(contentSpan * (strict ? 0.05 : 0.12)));
            long minInk = Math.Max(8, (long)(totalInk * (strict ? 0.02 : 0.05)));

            return MergeSmallSpans(raw, minBand, minInk);
        }

        private List<Span> DetectSpansVertical(int gy0, int gy1, int gx0, int gx1, bool strict)
        {
            int len = gx1 - gx0 + 1;
            int cross = gy1 - gy0 + 1;
            if (len < 6 || cross < 4) return new List<Span>();

            int[] strong = new int[len];
            long totalInk = 0;
            for (int i = 0; i < len; i++)
            {
                int gx = gx0 + i;
                int c = 0;
                for (int gy = gy0; gy <= gy1; gy++)
                {
                    if (grid[gy * gw + gx] > 32) c++;
                }
                strong[i] = c;
                totalInk += c;
            }
            if (totalInk == 0) return new List<Span>();

            int noiseTol = strict ? 0 : Math.Min(3, Math.Max(1, (int)(cross * 0.004)));
            int minGap = strict ? 1 : Math.Max(2, (int)Math.Round(len * 0.005));

            List<Span> raw = ExtractSpans(strong, gx0, noiseTol);
            if (raw.Count <= 1) return raw;

            if (minGap > 1)
            {
                List<Span> mergedGap = new List<Span>();
                mergedGap.Add(raw[0]);
                for (int i = 1; i < raw.Count; i++)
                {
                    Span prev = mergedGap[mergedGap.Count - 1];
                    int gap = raw[i].Start - prev.End - 1;
                    if (gap < minGap)
                    {
                        mergedGap[mergedGap.Count - 1] = new Span(prev.Start, raw[i].End, prev.Ink + raw[i].Ink);
                    }
                    else
                    {
                        mergedGap.Add(raw[i]);
                    }
                }
                raw = mergedGap;
            }

            if (raw.Count <= 1) return raw;

            int contentSpan = raw[raw.Count - 1].End - raw[0].Start + 1;
            int minBand = Math.Max(4, (int)(contentSpan * 0.045));
            long minInk = Math.Max(8, (long)(totalInk * 0.02));

            return MergeSmallSpans(raw, minBand, minInk);
        }

        private static List<Span> ExtractSpans(int[] strong, int offset, int noiseTol)
        {
            List<Span> list = new List<Span>();
            bool inSpan = false;
            int start = 0;
            long ink = 0;
            for (int i = 0; i < strong.Length; i++)
            {
                bool active = strong[i] > noiseTol;
                if (active)
                {
                    if (!inSpan)
                    {
                        inSpan = true;
                        start = i;
                        ink = 0;
                    }
                    ink += strong[i];
                }
                else if (inSpan)
                {
                    list.Add(new Span(offset + start, offset + i - 1, ink));
                    inSpan = false;
                }
            }
            if (inSpan)
            {
                list.Add(new Span(offset + start, offset + strong.Length - 1, ink));
            }
            return list;
        }

        private static List<Span> MergeSmallSpans(List<Span> spans, int minBand, long minInk)
        {
            List<Span> work = new List<Span>(spans);
            bool changed = true;
            while (changed && work.Count > 1)
            {
                changed = false;
                int weakest = -1;
                double weakestScore = double.MaxValue;
                for (int i = 0; i < work.Count; i++)
                {
                    if (work[i].Length < minBand || work[i].Ink < minInk)
                    {
                        double score = work[i].Ink + work[i].Length * 0.01;
                        if (score < weakestScore)
                        {
                            weakestScore = score;
                            weakest = i;
                        }
                    }
                }
                if (weakest >= 0)
                {
                    Span s = work[weakest];
                    int target;
                    if (weakest == 0) target = 1;
                    else if (weakest == work.Count - 1) target = weakest - 1;
                    else
                    {
                        int gapLeft = s.Start - work[weakest - 1].End;
                        int gapRight = work[weakest + 1].Start - s.End;
                        target = (gapLeft <= gapRight) ? weakest - 1 : weakest + 1;
                    }
                    Span other = work[target];
                    work[target] = new Span(Math.Min(s.Start, other.Start), Math.Max(s.End, other.End), s.Ink + other.Ink);
                    work.RemoveAt(weakest);
                    changed = true;
                }
            }
            return work;
        }

        private int BestGapSliceHorizontal(int gStart, int gEnd, int gx0, int gx1)
        {
            double mid = 0.5 * (gStart + gEnd);
            double half = Math.Max(1.0, 0.5 * (gEnd - gStart));
            int best = (gStart + gEnd) / 2;
            double bestScore = double.MaxValue;
            for (int gy = gStart; gy <= gEnd; gy++)
            {
                int weak = 0;
                int gRow = gy * gw;
                for (int gx = gx0; gx <= gx1; gx++)
                {
                    if (grid[gRow + gx] > 16) weak++;
                }
                double d = (gy - mid) / half;
                double score = weak * 6.0 + d * d * 0.4;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = gy;
                }
            }
            return best;
        }

        private int BestGapSliceVertical(int gStart, int gEnd, int gy0, int gy1)
        {
            double mid = 0.5 * (gStart + gEnd);
            double half = Math.Max(1.0, 0.5 * (gEnd - gStart));
            int best = (gStart + gEnd) / 2;
            double bestScore = double.MaxValue;
            for (int gx = gStart; gx <= gEnd; gx++)
            {
                int weak = 0;
                for (int gy = gy0; gy <= gy1; gy++)
                {
                    if (grid[gy * gw + gx] > 16) weak++;
                }
                double d = (gx - mid) / half;
                double score = weak * 6.0 + d * d * 0.4;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = gx;
                }
            }
            return best;
        }

        private int[][] DetectRowColumns(int yStart, int yEnd, int xStart, int xEnd, bool singleRow, out bool[] warn)
        {
            int gy0 = Plan.Limit(yStart / step, 0, gh - 1);
            int gy1 = Plan.Limit((yEnd - 1) / step, gy0, gh - 1);
            int gx0 = Plan.Limit(xStart / step, 0, gw - 1);
            int gx1 = Plan.Limit(xEnd / step, gx0, gw - 1);

            List<Span> colSpans = DetectSpansVertical(gy0, gy1, gx0, gx1, true);
            bool softUsed = false;

            if (colSpans.Count <= 1)
            {
                List<Span> softCols = DetectSpansVertical(gy0, gy1, gx0, gx1, false);
                if (softCols.Count >= 2)
                {
                    colSpans = softCols;
                    softUsed = true;
                }
            }

            // Backwards-compatibility safeguard for classic 1x4 wide sheets where views touch slightly
            if (singleRow && W >= 32 && H >= 8 && (double)W / H >= 1.8)
            {
                if (colSpans.Count <= 1)
                {
                    return SmartVerticalCuts(4, yStart, yEnd, out warn);
                }
                if (colSpans.Count < 4)
                {
                    int totalSpan = colSpans[colSpans.Count - 1].End - colSpans[0].Start + 1;
                    double expected = totalSpan / 4.0;
                    int widest = 0;
                    for (int i = 0; i < colSpans.Count; i++)
                    {
                        if (colSpans[i].Length > widest) widest = colSpans[i].Length;
                    }
                    // If one cluster is much wider than a quarter (e.g. 2 touching characters in a 1x4 sheet),
                    // fall back to v1's 4-view DP quarter seam finder.
                    if (expected > 8 && widest > expected * 1.75)
                    {
                        // Verify the quarter splits look reasonable before committing
                        bool[] qWarn;
                        int[][] qCuts = SmartVerticalCuts(4, yStart, yEnd, out qWarn);
                        // Prefer 4-view DP only if the original clean gaps weren't simply a clean 1x2 or 1x3 sheet
                        bool clearlyBalanced = true;
                        double avg = 0;
                        for (int i = 0; i < colSpans.Count; i++) avg += colSpans[i].Length;
                        avg /= colSpans.Count;
                        for (int i = 0; i < colSpans.Count; i++)
                        {
                            if (colSpans[i].Length > avg * 1.45) clearlyBalanced = false;
                        }
                        if (!clearlyBalanced)
                        {
                            warn = qWarn;
                            return qCuts;
                        }
                    }
                }
            }

            if (colSpans.Count <= 1)
            {
                warn = new bool[0];
                return new int[0][];
            }

            int cutCount = colSpans.Count - 1;
            int[][] cuts = new int[cutCount][];
            warn = new bool[cutCount];
            for (int c = 0; c < cutCount; c++)
            {
                int gStart = colSpans[c].End + 1;
                int gEnd = colSpans[c + 1].Start - 1;
                if (gEnd < gStart)
                {
                    int mid = (colSpans[c].End + colSpans[c + 1].Start) / 2;
                    cuts[c] = FlatV(Plan.Limit(mid * step, 1, W - 1));
                    warn[c] = true;
                }
                else
                {
                    int bestGx = BestGapSliceVertical(gStart, gEnd, gy0, gy1);
                    cuts[c] = FlatV(Plan.Limit(bestGx * step, 1, W - 1));
                    bool hasInk = false;
                    if (softUsed)
                    {
                        for (int gy = gy0; gy <= gy1; gy++)
                        {
                            if (grid[gy * gw + bestGx] > 32) { hasInk = true; break; }
                        }
                    }
                    warn[c] = hasInk;
                }
            }
            return cuts;
        }

        public int[][] SmartHorizontalCuts(int rowCount, out bool[] warn)
        {
            if (rowCount <= 1)
            {
                warn = new bool[0];
                return new int[0][];
            }
            int cutCount = rowCount - 1;
            int[][] cuts = new int[cutCount][];
            warn = new bool[cutCount];

            if (!HasBackground || grid == null || H < 16 || W < 8)
            {
                for (int i = 0; i < cutCount; i++)
                {
                    cuts[i] = FlatH(EqualH(i, rowCount));
                    warn[i] = true;
                }
                return cuts;
            }

            int radius = Math.Max(4, (int)(0.42 * H / rowCount));
            for (int i = 0; i < cutCount; i++)
            {
                int targetY = EqualH(i, rowCount);
                SeamResult sr = FindHorizontalSeam(targetY, radius, 0, W);
                cuts[i] = sr.Cut;
                warn[i] = sr.Warn;
            }
            return cuts;
        }

        public int[][] SmartVerticalCuts(int colCount, int yStart, int yEnd, out bool[] warn)
        {
            if (colCount <= 1)
            {
                warn = new bool[0];
                return new int[0][];
            }
            int cutCount = colCount - 1;
            int[][] cuts = new int[cutCount][];
            warn = new bool[cutCount];

            if (!HasBackground || grid == null || W < 16 || (yEnd - yStart) < 4)
            {
                for (int i = 0; i < cutCount; i++)
                {
                    cuts[i] = FlatV(EqualV(i, colCount));
                    warn[i] = true;
                }
                return cuts;
            }

            int radius = Math.Max(4, (int)(0.432 * W / colCount));
            for (int i = 0; i < cutCount; i++)
            {
                int targetX = EqualV(i, colCount);
                SeamResult sr = FindVerticalSeam(targetX, radius, yStart, yEnd);
                cuts[i] = sr.Cut;
                warn[i] = sr.Warn;
            }
            return cuts;
        }

        public SeamResult FindVerticalSeam(int targetX, int radius, int yStart, int yEnd)
        {
            SeamResult res = new SeamResult();
            res.Cut = FlatV(targetX);
            res.Clear = false;
            res.Warn = true;

            if (!HasBackground || grid == null || W < 16 || (yEnd - yStart) < 4)
            {
                return res;
            }

            int x0 = Math.Max(1, targetX - radius);
            int x1 = Math.Min(W - 1, targetX + radius);
            if (x1 <= x0) return res;

            int gx0 = Plan.Limit(x0 / step, 0, gw - 1);
            int gx1 = Plan.Limit(x1 / step, gx0, gw - 1);
            int gy0 = Plan.Limit(yStart / step, 0, gh - 1);
            int gy1 = Plan.Limit((yEnd - 1) / step, gy0, gh - 1);

            int sw = gx1 - gx0 + 1;
            int sh = gy1 - gy0 + 1;
            if (sw < 3 || sh < 2) return res;

            byte[] patch = new byte[sw * sh];
            int strongCount = 0;
            for (int ly = 0; ly < sh; ly++)
            {
                int gRow = (gy0 + ly) * gw + gx0;
                int pRow = ly * sw;
                for (int lx = 0; lx < sw; lx++)
                {
                    byte d = grid[gRow + lx];
                    patch[pRow + lx] = d;
                    if (d >= 32) strongCount++;
                }
            }

            if (strongCount == 0)
            {
                res.Clear = true;
                res.Warn = false;
                return res;
            }

            int margin = Math.Max(2, (int)Math.Round(0.0055 * W / step));
            margin = Math.Min(margin, (sw - 1) / 2);
            int bestLx = sw / 2;
            double bestFlatScore = double.MaxValue;
            int[] colWeak = new int[sw];
            int[] prefix = new int[sw + 1];

            for (int lx = 0; lx < sw; lx++)
            {
                int w = 0;
                for (int ly = 0; ly < sh; ly++)
                {
                    if (patch[ly * sw + lx] > 16) w++;
                }
                colWeak[lx] = w;
                prefix[lx + 1] = prefix[lx] + w;
            }

            double radF = Math.Max(1.0, (double)radius);
            for (int lx = margin; lx < sw - margin; lx++)
            {
                double off = ((gx0 + lx) * step - targetX) / radF;
                double avg = (prefix[lx + margin] - prefix[lx - margin]) / (double)Math.Max(1, margin);
                double score = colWeak[lx] * 6.0 + avg + off * off * 0.4;
                if (score < bestFlatScore)
                {
                    bestFlatScore = score;
                    bestLx = lx;
                }
            }

            if (bestFlatScore < 0.5)
            {
                res.Cut = FlatV(Plan.Limit((gx0 + bestLx) * step, 1, W - 1));
                res.Clear = true;
                res.Warn = false;
                return res;
            }

            // DP curved seam pathfinder
            double[] dpPrev = new double[sw];
            double[] dpCurr = new double[sw];
            sbyte[] back = new sbyte[sw * sh];
            double[] runLeft = new double[sw];
            int clearNeed = Math.Max(1, margin / 3);

            for (int ly = 0; ly < sh; ly++)
            {
                int pRow = ly * sw;
                int run = 100000;
                for (int lx = 0; lx < sw; lx++)
                {
                    run = (patch[pRow + lx] <= 16) ? run + 1 : 0;
                    runLeft[lx] = run;
                }
                run = 100000;
                for (int lx = sw - 1; lx >= 0; lx--)
                {
                    byte d = patch[pRow + lx];
                    run = (d <= 16) ? run + 1 : 0;
                    double clearSpan = Math.Min((double)run, runLeft[lx]);
                    double off = (lx - bestLx) / (double)sw;
                    int pCost = (d > 32) ? 120 : ((d > 16) ? 12 : 0);
                    pCost += (clearSpan > clearNeed) ? 0 : 4;
                    double cost = pCost
                        + Math.Max(0.0, (margin - clearSpan) / Math.Max(1.0, (double)margin)) * 0.32
                        + off * off * 1.75;

                    double bestPrev = dpPrev[lx];
                    int dir = 0;
                    if (lx > 0 && dpPrev[lx - 1] + 0.14 < bestPrev)
                    {
                        bestPrev = dpPrev[lx - 1] + 0.14;
                        dir = -1;
                    }
                    if (lx + 1 < sw && dpPrev[lx + 1] + 0.14 < bestPrev)
                    {
                        bestPrev = dpPrev[lx + 1] + 0.14;
                        dir = 1;
                    }
                    dpCurr[lx] = cost + bestPrev;
                    back[pRow + lx] = (sbyte)dir;
                }
                double[] tmp = dpPrev;
                dpPrev = dpCurr;
                dpCurr = tmp;
            }

            int endLx = 0;
            for (int lx = 1; lx < sw; lx++)
            {
                if (dpPrev[lx] < dpPrev[endLx]) endLx = lx;
            }

            int[] samplePath = new int[sh];
            int hitCount = 0;
            int cur = endLx;
            for (int ly = sh - 1; ly >= 0; ly--)
            {
                if (patch[ly * sw + cur] > 32) hitCount++;
                samplePath[ly] = Plan.Limit((gx0 + cur) * step, 1, W - 1);
                cur = Plan.Limit(cur + back[ly * sw + cur], 0, sw - 1);
            }

            if (hitCount <= sh * 0.015)
            {
                int[] full = new int[H];
                int topX = samplePath[0];
                int botX = samplePath[sh - 1];
                for (int y = 0; y < H; y++)
                {
                    int localY = y - gy0 * step;
                    if (localY <= 0) full[y] = topX;
                    else if (localY >= (sh - 1) * step) full[y] = botX;
                    else
                    {
                        int idx = localY / step;
                        int rem = localY % step;
                        int nextIdx = Math.Min(sh - 1, idx + 1);
                        full[y] = samplePath[idx] + (samplePath[nextIdx] - samplePath[idx]) * rem / step;
                    }
                }
                res.Cut = full;
                res.Clear = (hitCount == 0);
                res.Warn = (hitCount > 0);
            }
            return res;
        }

        public SeamResult FindHorizontalSeam(int targetY, int radius, int xStart, int xEnd)
        {
            SeamResult res = new SeamResult();
            res.Cut = FlatH(targetY);
            res.Clear = false;
            res.Warn = true;

            if (!HasBackground || grid == null || H < 16 || (xEnd - xStart) < 4)
            {
                return res;
            }

            int y0 = Math.Max(1, targetY - radius);
            int y1 = Math.Min(H - 1, targetY + radius);
            if (y1 <= y0) return res;

            int gy0 = Plan.Limit(y0 / step, 0, gh - 1);
            int gy1 = Plan.Limit(y1 / step, gy0, gh - 1);
            int gx0 = Plan.Limit(xStart / step, 0, gw - 1);
            int gx1 = Plan.Limit((xEnd - 1) / step, gx0, gw - 1);

            int sh = gy1 - gy0 + 1;
            int sw = gx1 - gx0 + 1;
            if (sh < 3 || sw < 2) return res;

            // Transpose into [sw rows x sh cols] so we run the exact same DP seam logic horizontally
            byte[] patch = new byte[sw * sh];
            int strongCount = 0;
            for (int lx = 0; lx < sw; lx++)
            {
                int gx = gx0 + lx;
                int pRow = lx * sh;
                for (int ly = 0; ly < sh; ly++)
                {
                    byte d = grid[(gy0 + ly) * gw + gx];
                    patch[pRow + ly] = d;
                    if (d >= 32) strongCount++;
                }
            }

            if (strongCount == 0)
            {
                res.Clear = true;
                res.Warn = false;
                return res;
            }

            int margin = Math.Max(2, (int)Math.Round(0.0055 * H / step));
            margin = Math.Min(margin, (sh - 1) / 2);
            int bestLy = sh / 2;
            double bestFlatScore = double.MaxValue;
            int[] rowWeak = new int[sh];
            int[] prefix = new int[sh + 1];

            for (int ly = 0; ly < sh; ly++)
            {
                int w = 0;
                for (int lx = 0; lx < sw; lx++)
                {
                    if (patch[lx * sh + ly] > 16) w++;
                }
                rowWeak[ly] = w;
                prefix[ly + 1] = prefix[ly] + w;
            }

            double radF = Math.Max(1.0, (double)radius);
            for (int ly = margin; ly < sh - margin; ly++)
            {
                double off = ((gy0 + ly) * step - targetY) / radF;
                double avg = (prefix[ly + margin] - prefix[ly - margin]) / (double)Math.Max(1, margin);
                double score = rowWeak[ly] * 6.0 + avg + off * off * 0.4;
                if (score < bestFlatScore)
                {
                    bestFlatScore = score;
                    bestLy = ly;
                }
            }

            if (bestFlatScore < 0.5)
            {
                res.Cut = FlatH(Plan.Limit((gy0 + bestLy) * step, 1, H - 1));
                res.Clear = true;
                res.Warn = false;
                return res;
            }

            double[] dpPrev = new double[sh];
            double[] dpCurr = new double[sh];
            sbyte[] back = new sbyte[sw * sh];
            double[] runLeft = new double[sh];
            int clearNeed = Math.Max(1, margin / 3);

            for (int lx = 0; lx < sw; lx++)
            {
                int pRow = lx * sh;
                int run = 100000;
                for (int ly = 0; ly < sh; ly++)
                {
                    run = (patch[pRow + ly] <= 16) ? run + 1 : 0;
                    runLeft[ly] = run;
                }
                run = 100000;
                for (int ly = sh - 1; ly >= 0; ly--)
                {
                    byte d = patch[pRow + ly];
                    run = (d <= 16) ? run + 1 : 0;
                    double clearSpan = Math.Min((double)run, runLeft[ly]);
                    double off = (ly - bestLy) / (double)sh;
                    int pCost = (d > 32) ? 120 : ((d > 16) ? 12 : 0);
                    pCost += (clearSpan > clearNeed) ? 0 : 4;
                    double cost = pCost
                        + Math.Max(0.0, (margin - clearSpan) / Math.Max(1.0, (double)margin)) * 0.32
                        + off * off * 1.75;

                    double bestPrev = dpPrev[ly];
                    int dir = 0;
                    if (ly > 0 && dpPrev[ly - 1] + 0.14 < bestPrev)
                    {
                        bestPrev = dpPrev[ly - 1] + 0.14;
                        dir = -1;
                    }
                    if (ly + 1 < sh && dpPrev[ly + 1] + 0.14 < bestPrev)
                    {
                        bestPrev = dpPrev[ly + 1] + 0.14;
                        dir = 1;
                    }
                    dpCurr[ly] = cost + bestPrev;
                    back[pRow + ly] = (sbyte)dir;
                }
                double[] tmp = dpPrev;
                dpPrev = dpCurr;
                dpCurr = tmp;
            }

            int endLy = 0;
            for (int ly = 1; ly < sh; ly++)
            {
                if (dpPrev[ly] < dpPrev[endLy]) endLy = ly;
            }

            int[] samplePath = new int[sw];
            int hitCount = 0;
            int cur = endLy;
            for (int lx = sw - 1; lx >= 0; lx--)
            {
                if (patch[lx * sh + cur] > 32) hitCount++;
                samplePath[lx] = Plan.Limit((gy0 + cur) * step, 1, H - 1);
                cur = Plan.Limit(cur + back[lx * sh + cur], 0, sh - 1);
            }

            if (hitCount <= sw * 0.015)
            {
                int[] full = new int[W];
                int leftY = samplePath[0];
                int rightY = samplePath[sw - 1];
                for (int x = 0; x < W; x++)
                {
                    int localX = x - gx0 * step;
                    if (localX <= 0) full[x] = leftY;
                    else if (localX >= (sw - 1) * step) full[x] = rightY;
                    else
                    {
                        int idx = localX / step;
                        int rem = localX % step;
                        int nextIdx = Math.Min(sw - 1, idx + 1);
                        full[x] = samplePath[idx] + (samplePath[nextIdx] - samplePath[idx]) * rem / step;
                    }
                }
                res.Cut = full;
                res.Clear = (hitCount == 0);
                res.Warn = (hitCount > 0);
            }
            return res;
        }

        public BitmapSource CropCell(Plan plan, int cellIndex)
        {
            Int32Rect rect = plan.Box(cellIndex);
            if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0)
            {
                throw new InvalidDataException("A view crop box is empty. Reset the view or cuts.");
            }

            int x0 = Plan.Limit(rect.X, 0, W - 1);
            int y0 = Plan.Limit(rect.Y, 0, H - 1);
            int x1 = Plan.Limit(rect.X + rect.Width, x0 + 1, W);
            int y1 = Plan.Limit(rect.Y + rect.Height, y0 + 1, H);
            int rw = x1 - x0;
            int rh = y1 - y0;
            byte[] buf = new byte[rw * rh * 4];

            bool freeCrop = plan.IsFreeTrim(cellIndex);
            CellCoord coord = plan.CellAt(cellIndex);
            int[] topCut = (coord.Row > 0) ? plan.HCuts[coord.Row - 1] : null;
            int[] botCut = (coord.Row < plan.RowCount - 1) ? plan.HCuts[coord.Row] : null;
            RowPlan rp = plan.Rows[coord.Row];
            int[] leftCut = (coord.Col > 0) ? rp.VCuts[coord.Col - 1] : null;
            int[] rightCut = (coord.Col < rp.ColCount - 1) ? rp.VCuts[coord.Col] : null;
            bool fillBg = !freeCrop && Background[3] != 0;

            for (int row = 0; row < rh; row++)
            {
                int py = y0 + row;
                int dstRow = row * rw * 4;

                if (freeCrop)
                {
                    Buffer.BlockCopy(pixels, (py * W + x0) * 4, buf, dstRow, rw * 4);
                    continue;
                }

                int xl = Math.Min(x1, Math.Max(x0, (leftCut != null) ? leftCut[py] : 0));
                int xr = Math.Max(x0, Math.Min(x1, (rightCut != null) ? rightCut[py] : W));
                if (xl > xr)
                {
                    throw new InvalidDataException("Two guides overlap. Reset the cuts.");
                }

                if (xr > xl)
                {
                    Buffer.BlockCopy(pixels, (py * W + xl) * 4, buf, dstRow + (xl - x0) * 4, (xr - xl) * 4);
                }

                // Mask outside left/right curved vertical cuts
                if (fillBg)
                {
                    for (int x = x0; x < xl; x++)
                    {
                        int p = dstRow + (x - x0) * 4;
                        buf[p] = Background[0];
                        buf[p + 1] = Background[1];
                        buf[p + 2] = Background[2];
                        buf[p + 3] = Background[3];
                    }
                    for (int x = xr; x < x1; x++)
                    {
                        int p = dstRow + (x - x0) * 4;
                        buf[p] = Background[0];
                        buf[p + 1] = Background[1];
                        buf[p + 2] = Background[2];
                        buf[p + 3] = Background[3];
                    }
                }

                // Mask outside top/bottom curved horizontal cuts
                if (topCut != null || botCut != null)
                {
                    for (int x = xl; x < xr; x++)
                    {
                        int yt = (topCut != null) ? topCut[x] : 0;
                        int yb = (botCut != null) ? botCut[x] : H;
                        if (yt > yb)
                        {
                            throw new InvalidDataException("Two row guides overlap. Reset the cuts.");
                        }
                        if (py < yt || py >= yb)
                        {
                            int p = dstRow + (x - x0) * 4;
                            if (fillBg)
                            {
                                buf[p] = Background[0];
                                buf[p + 1] = Background[1];
                                buf[p + 2] = Background[2];
                                buf[p + 3] = Background[3];
                            }
                            else
                            {
                                buf[p] = 0;
                                buf[p + 1] = 0;
                                buf[p + 2] = 0;
                                buf[p + 3] = 0;
                            }
                        }
                    }
                }
            }

            BitmapSource result = BitmapSource.Create(rw, rh, 96.0, 96.0, PixelFormats.Bgra32, null, buf, rw * 4);
            result.Freeze();
            return result;
        }

        public string Stem
        {
            get
            {
                string s = Path.GetFileNameWithoutExtension(FilePath).TrimEnd(new char[] { ' ', '.' });
                return string.IsNullOrWhiteSpace(s) ? "Views" : s;
            }
        }

        public static string ValidateName(string name)
        {
            if (name == null) return "Name cannot be empty.";
            string trimmed = name.Trim();
            if (trimmed.Length == 0) return "Name cannot be empty.";
            if (trimmed.EndsWith(".") || trimmed.EndsWith(" ")) return "Name cannot end with a dot or space.";
            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < trimmed.Length; i++)
            {
                if (Array.IndexOf(invalid, trimmed[i]) >= 0)
                {
                    return "Name contains an invalid character.";
                }
            }
            if (ReservedNames.Contains(trimmed))
            {
                return "That name is reserved by Windows.";
            }
            return null;
        }

        public string Export(Plan plan, string[] names, string parent)
        {
            int count = plan.ViewCount;
            if (names == null || names.Length != count)
            {
                throw new InvalidDataException("Choose a unique name for every view (" + count + ").");
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < names.Length; i++)
            {
                string err = ValidateName(names[i]);
                if (err != null)
                {
                    throw new InvalidDataException("Invalid view name \"" + names[i] + "\": " + err);
                }
                if (!seen.Add(names[i].Trim()))
                {
                    throw new InvalidDataException("Choose different names for every view.");
                }
            }

            if (parent == null)
            {
                parent = Path.GetDirectoryName(FilePath);
            }

            string targetBase = Path.Combine(parent, Stem);
            string tempDir = Path.Combine(parent, ".ViewSplit-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            Directory.CreateDirectory(tempDir);

            try
            {
                for (int i = 0; i < count; i++)
                {
                    PngBitmapEncoder encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(CropCell(plan, i)));
                    string outFile = Path.Combine(tempDir, names[i].Trim() + ".png");
                    using (FileStream fs = new FileStream(outFile, FileMode.CreateNew, FileAccess.Write))
                    {
                        encoder.Save(fs);
                    }
                }

                for (int attempt = 1; attempt <= 10000; attempt++)
                {
                    string finalDir = (attempt == 1) ? targetBase : (targetBase + " (" + attempt + ")");
                    if (File.Exists(finalDir) || Directory.Exists(finalDir)) continue;
                    try
                    {
                        Directory.Move(tempDir, finalDir);
                        return finalDir;
                    }
                    catch
                    {
                        if (!Directory.Exists(finalDir) && !File.Exists(finalDir)) throw;
                    }
                }
                throw new IOException("Choose another output folder.");
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    try
                    {
                        for (int i = 0; i < names.Length; i++)
                        {
                            try { File.Delete(Path.Combine(tempDir, names[i].Trim() + ".png")); } catch { }
                        }
                        Directory.Delete(tempDir, false);
                    }
                    catch
                    {
                    }
                }
            }
        }
    }
}
