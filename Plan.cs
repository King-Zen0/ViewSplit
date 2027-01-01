using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace ViewSplit
{
    enum GuideKind
    {
        None = 0,
        Horizontal = 1,
        Vertical = 2
    }

    struct GuideRef : IEquatable<GuideRef>
    {
        public static readonly GuideRef None = new GuideRef(GuideKind.None, -1, -1);

        public GuideKind Kind;
        public int Row;   // Used for Vertical guides (row index)
        public int Index; // Divider index within horizontal cuts or row vertical cuts

        public GuideRef(GuideKind kind, int row, int index)
        {
            Kind = kind;
            Row = row;
            Index = index;
        }

        public bool IsNone
        {
            get { return Kind == GuideKind.None || Index < 0; }
        }

        public bool Equals(GuideRef other)
        {
            return Kind == other.Kind && Row == other.Row && Index == other.Index;
        }

        public override bool Equals(object obj)
        {
            return (obj is GuideRef) && Equals((GuideRef)obj);
        }

        public override int GetHashCode()
        {
            return ((int)Kind * 397) ^ (Row * 31) ^ Index;
        }
    }

    struct CellCoord
    {
        public int Row;
        public int Col;

        public CellCoord(int row, int col)
        {
            Row = row;
            Col = col;
        }
    }

    sealed class RowPlan
    {
        public int[][] VCuts;
        public bool[] VWarn;

        public RowPlan(int[][] vCuts, bool[] vWarn)
        {
            VCuts = vCuts ?? new int[0][];
            VWarn = vWarn ?? new bool[VCuts.Length];
        }

        public int ColCount
        {
            get { return VCuts.Length + 1; }
        }
    }

    sealed class Plan
    {
        public const int MaxRows = 12;
        public const int MaxCols = 12;
        public static readonly string[] ClassicNames = new string[] { "Front", "Left", "Back", "Right" };

        public int W;
        public int H;
        public int[][] HCuts = new int[0][];
        public bool[] HWarn = new bool[0];
        public RowPlan[] Rows = new RowPlan[0];
        public int Mode; // 0 = Smart, 1 = Equal, 2 = Manual
        public int Active;
        public Int32Rect[] Trim = new Int32Rect[0];
        public bool[] FreeTrim = new bool[0];
        public string[] Labels = new string[0];

        public Plan(Sheet sheet)
        {
            ResetSmart(sheet);
        }

        public int RowCount
        {
            get { return Rows.Length; }
        }

        public int ViewCount
        {
            get
            {
                int total = 0;
                for (int r = 0; r < Rows.Length; r++) total += Rows[r].ColCount;
                return total;
            }
        }

        public bool AnyWarning
        {
            get
            {
                for (int i = 0; i < HWarn.Length; i++)
                {
                    if (HWarn[i]) return true;
                }
                for (int r = 0; r < Rows.Length; r++)
                {
                    for (int c = 0; c < Rows[r].VWarn.Length; c++)
                    {
                        if (Rows[r].VWarn[c]) return true;
                    }
                }
                return false;
            }
        }

        public static int Limit(int v, int lo, int hi)
        {
            if (hi < lo) return lo;
            return Math.Max(lo, Math.Min(hi, v));
        }

        private static int[] CloneArr(int[] src)
        {
            int[] dst = new int[src.Length];
            Array.Copy(src, dst, src.Length);
            return dst;
        }

        public void ResetSmart(Sheet sheet)
        {
            W = sheet.W;
            H = sheet.H;
            Mode = 0;

            int rCount = Math.Max(1, sheet.AutoRowVCuts.Length);
            HCuts = new int[Math.Max(0, rCount - 1)][];
            HWarn = new bool[HCuts.Length];
            for (int i = 0; i < HCuts.Length; i++)
            {
                HCuts[i] = CloneArr(sheet.AutoHCuts[i]);
                HWarn[i] = sheet.AutoHWarn[i];
            }

            Rows = new RowPlan[rCount];
            for (int r = 0; r < rCount; r++)
            {
                int[][] srcV = sheet.AutoRowVCuts[r];
                bool[] srcW = sheet.AutoRowVWarn[r];
                int[][] vc = new int[srcV.Length][];
                bool[] vw = new bool[srcV.Length];
                for (int c = 0; c < srcV.Length; c++)
                {
                    vc[c] = CloneArr(srcV[c]);
                    vw[c] = srcW[c];
                }
                Rows[r] = new RowPlan(vc, vw);
            }

            RebuildCellArrays(true);
        }

        public void ResetEqual(Sheet sheet)
        {
            W = sheet.W;
            H = sheet.H;
            Mode = 1;

            int rCount = Math.Max(1, Rows.Length);
            HCuts = new int[rCount - 1][];
            HWarn = new bool[rCount - 1];
            for (int r = 0; r < rCount - 1; r++)
            {
                HCuts[r] = sheet.FlatH(sheet.EqualH(r, rCount));
                HWarn[r] = false;
            }

            for (int r = 0; r < rCount; r++)
            {
                int cCount = Math.Max(1, Rows[r].ColCount);
                int[][] vc = new int[cCount - 1][];
                bool[] vw = new bool[cCount - 1];
                for (int c = 0; c < cCount - 1; c++)
                {
                    vc[c] = sheet.FlatV(sheet.EqualV(c, cCount));
                    vw[c] = false;
                }
                Rows[r] = new RowPlan(vc, vw);
            }

            FitTrims();
        }

        public void SetGrid(Sheet sheet, int rows, int cols, bool equal)
        {
            rows = Limit(rows, 1, MaxRows);
            cols = Limit(cols, 1, MaxCols);
            W = sheet.W;
            H = sheet.H;
            Mode = equal ? 1 : 0;

            bool[] hWarn;
            if (equal)
            {
                HCuts = new int[rows - 1][];
                HWarn = new bool[rows - 1];
                for (int r = 0; r < rows - 1; r++)
                {
                    HCuts[r] = sheet.FlatH(sheet.EqualH(r, rows));
                    HWarn[r] = false;
                }
            }
            else
            {
                HCuts = sheet.SmartHorizontalCuts(rows, out hWarn);
                HWarn = hWarn;
            }

            Rows = new RowPlan[rows];
            for (int r = 0; r < rows; r++)
            {
                if (equal)
                {
                    int[][] vc = new int[cols - 1][];
                    bool[] vw = new bool[cols - 1];
                    for (int c = 0; c < cols - 1; c++)
                    {
                        vc[c] = sheet.FlatV(sheet.EqualV(c, cols));
                        vw[c] = false;
                    }
                    Rows[r] = new RowPlan(vc, vw);
                }
                else
                {
                    int y0, y1;
                    RowYBoundsRaw(r, rows, out y0, out y1);
                    bool[] vw;
                    int[][] vc = sheet.SmartVerticalCuts(cols, y0, y1, out vw);
                    Rows[r] = new RowPlan(vc, vw);
                }
            }

            RebuildCellArrays(true);
        }

        public void SetRowCount(Sheet sheet, int newRowCount)
        {
            newRowCount = Limit(newRowCount, 1, MaxRows);
            if (newRowCount == RowCount) return;

            int[] oldCols = new int[Rows.Length];
            for (int r = 0; r < Rows.Length; r++) oldCols[r] = Rows[r].ColCount;
            int defaultCols = oldCols.Length > 0 ? oldCols[oldCols.Length - 1] : 1;

            bool[] hWarn;
            HCuts = sheet.SmartHorizontalCuts(newRowCount, out hWarn);
            HWarn = hWarn;

            RowPlan[] newRows = new RowPlan[newRowCount];
            for (int r = 0; r < newRowCount; r++)
            {
                int targetCols = (r < oldCols.Length) ? oldCols[r] : defaultCols;
                int y0, y1;
                RowYBoundsRaw(r, newRowCount, out y0, out y1);
                bool[] vw;
                int[][] vc = sheet.SmartVerticalCuts(targetCols, y0, y1, out vw);
                newRows[r] = new RowPlan(vc, vw);
            }

            Rows = newRows;
            Mode = 2;
            RebuildCellArrays(true);
        }

        public void SetRowColCount(Sheet sheet, int rowIdx, int newColCount)
        {
            if (rowIdx < 0 || rowIdx >= RowCount) return;
            newColCount = Limit(newColCount, 1, MaxCols);
            if (newColCount == Rows[rowIdx].ColCount) return;

            int y0, y1;
            RowYBounds(rowIdx, out y0, out y1);
            bool[] vw;
            int[][] vc = sheet.SmartVerticalCuts(newColCount, y0, y1, out vw);
            Rows[rowIdx] = new RowPlan(vc, vw);
            Mode = 2;

            int oldActiveRow = (Active >= 0 && Active < ViewCount) ? CellAt(Active).Row : rowIdx;
            RebuildCellArrays(true);
            Active = CellIndex(Math.Min(oldActiveRow, RowCount - 1), 0);
        }

        public void RebuildCellArrays(bool resetLabels)
        {
            int count = ViewCount;
            Trim = new Int32Rect[count];
            FreeTrim = new bool[count];
            Active = Limit(Active, 0, Math.Max(0, count - 1));

            if (resetLabels || Labels == null || Labels.Length != count)
            {
                Labels = DefaultLabels();
            }
        }

        public string[] DefaultLabels()
        {
            int count = ViewCount;
            if (RowCount == 1 && count == 4)
            {
                return (string[])ClassicNames.Clone();
            }
            if (RowCount == 1)
            {
                string[] arr = new string[count];
                for (int i = 0; i < count; i++) arr[i] = "View_" + (i + 1);
                return arr;
            }
            string[] rc = new string[count];
            int idx = 0;
            for (int r = 0; r < RowCount; r++)
            {
                for (int c = 0; c < Rows[r].ColCount; c++)
                {
                    rc[idx++] = "R" + (r + 1) + "_C" + (c + 1);
                }
            }
            return rc;
        }

        public void ApplyNamePreset(string preset)
        {
            int count = ViewCount;
            if (preset == "flbr" && count == 4)
            {
                Labels = (string[])ClassicNames.Clone();
            }
            else if (preset == "rowcol")
            {
                string[] rc = new string[count];
                int idx = 0;
                for (int r = 0; r < RowCount; r++)
                {
                    for (int c = 0; c < Rows[r].ColCount; c++)
                    {
                        rc[idx++] = "R" + (r + 1) + "_C" + (c + 1);
                    }
                }
                Labels = rc;
            }
            else if (preset == "numbered")
            {
                string[] arr = new string[count];
                for (int i = 0; i < count; i++) arr[i] = "View_" + (i + 1);
                Labels = arr;
            }
        }

        public CellCoord CellAt(int index)
        {
            int rem = Limit(index, 0, Math.Max(0, ViewCount - 1));
            for (int r = 0; r < Rows.Length; r++)
            {
                int cc = Rows[r].ColCount;
                if (rem < cc) return new CellCoord(r, rem);
                rem -= cc;
            }
            return new CellCoord(0, 0);
        }

        public int CellIndex(int row, int col)
        {
            row = Limit(row, 0, Math.Max(0, Rows.Length - 1));
            int idx = 0;
            for (int r = 0; r < row; r++) idx += Rows[r].ColCount;
            col = Limit(col, 0, Math.Max(0, Rows[row].ColCount - 1));
            return idx + col;
        }

        public int HCenter(int gapIdx)
        {
            if (gapIdx < 0) return 0;
            if (gapIdx >= HCuts.Length) return H;
            return HCuts[gapIdx][W / 2];
        }

        public int VCenter(int rowIdx, int gapIdx)
        {
            if (rowIdx < 0 || rowIdx >= Rows.Length) return 0;
            RowPlan rp = Rows[rowIdx];
            if (gapIdx < 0) return 0;
            if (gapIdx >= rp.VCuts.Length) return W;
            int y0, y1;
            RowYBounds(rowIdx, out y0, out y1);
            int midY = Limit((y0 + y1) / 2, 0, H - 1);
            return rp.VCuts[gapIdx][midY];
        }

        public void RowYBounds(int rowIdx, out int y0, out int y1)
        {
            RowYBoundsRaw(rowIdx, RowCount, out y0, out y1);
        }

        private void RowYBoundsRaw(int rowIdx, int rCount, out int y0, out int y1)
        {
            y0 = (rowIdx <= 0) ? 0 : HCuts[rowIdx - 1].Min();
            y1 = (rowIdx >= rCount - 1) ? H : HCuts[rowIdx].Max();
            if (y1 <= y0) y1 = Math.Min(H, y0 + 1);
        }

        public int RowCenterY(int rowIdx)
        {
            int y0 = (rowIdx <= 0) ? 0 : HCenter(rowIdx - 1);
            int y1 = (rowIdx >= RowCount - 1) ? H : HCenter(rowIdx);
            return (y0 + y1) / 2;
        }

        public Int32Rect Full(int index)
        {
            CellCoord cc = CellAt(index);
            int y0 = (cc.Row == 0) ? 0 : HCuts[cc.Row - 1].Min();
            int y1 = (cc.Row == RowCount - 1) ? H : HCuts[cc.Row].Max();
            RowPlan rp = Rows[cc.Row];
            int x0 = (cc.Col == 0) ? 0 : rp.VCuts[cc.Col - 1].Min();
            int x1 = (cc.Col == rp.ColCount - 1) ? W : rp.VCuts[cc.Col].Max();

            x0 = Limit(x0, 0, W - 1);
            y0 = Limit(y0, 0, H - 1);
            x1 = Limit(x1, x0 + 1, W);
            y1 = Limit(y1, y0 + 1, H);
            return new Int32Rect(x0, y0, x1 - x0, y1 - y0);
        }

        public Int32Rect Box(int index)
        {
            if (index < 0 || index >= Trim.Length) return new Int32Rect(0, 0, W, H);
            return Trim[index].IsEmpty ? Full(index) : Trim[index];
        }

        public bool IsFreeTrim(int index)
        {
            return index >= 0 && index < FreeTrim.Length && FreeTrim[index] && !Trim[index].IsEmpty;
        }

        public void SetBox(int index, Int32Rect box, bool free)
        {
            if (index < 0 || index >= Trim.Length) return;
            Int32Rect full = Full(index);
            if (!free && box == full)
            {
                Trim[index] = Int32Rect.Empty;
                FreeTrim[index] = false;
            }
            else
            {
                Trim[index] = box;
                FreeTrim[index] = free;
            }
        }

        public void ResetTrim(int index)
        {
            if (index < 0 || index >= Trim.Length) return;
            Trim[index] = Int32Rect.Empty;
            FreeTrim[index] = false;
        }

        public void ResetAllTrims()
        {
            for (int i = 0; i < Trim.Length; i++)
            {
                Trim[i] = Int32Rect.Empty;
                FreeTrim[i] = false;
            }
        }

        public bool HasAnyTrim()
        {
            for (int i = 0; i < Trim.Length; i++)
            {
                if (!Trim[i].IsEmpty) return true;
            }
            return false;
        }

        public void FitTrims()
        {
            for (int i = 0; i < Trim.Length; i++)
            {
                if (Trim[i].IsEmpty) continue;
                Int32Rect t = Trim[i];
                if (FreeTrim[i])
                {
                    int fx0 = Limit(t.X, 0, W - 1);
                    int fy0 = Limit(t.Y, 0, H - 1);
                    int fx1 = Limit(t.X + t.Width, fx0 + 1, W);
                    int fy1 = Limit(t.Y + t.Height, fy0 + 1, H);
                    Trim[i] = new Int32Rect(fx0, fy0, fx1 - fx0, fy1 - fy0);
                    continue;
                }

                Int32Rect f = Full(i);
                int x0 = Math.Max(f.X, t.X);
                int y0 = Math.Max(f.Y, t.Y);
                int x1 = Math.Min(f.X + f.Width, t.X + t.Width);
                int y1 = Math.Min(f.Y + f.Height, t.Y + t.Height);
                if (x1 <= x0 || y1 <= y0)
                {
                    Trim[i] = Int32Rect.Empty;
                    FreeTrim[i] = false;
                }
                else
                {
                    SetBox(i, new Int32Rect(x0, y0, x1 - x0, y1 - y0), false);
                }
            }
        }

        public void MoveHGuide(int gapIdx, int y, bool preserve)
        {
            if (gapIdx < 0 || gapIdx >= HCuts.Length) return;
            int lo = (gapIdx == 0) ? 0 : HCuts[gapIdx - 1].Max();
            int hi = (gapIdx == HCuts.Length - 1) ? H : HCuts[gapIdx + 1].Min();
            if (hi - lo < 2) return;

            int pad = Math.Max(1, Math.Min(H / 45, (hi - lo) / 2));
            Int32Rect[] oldFull = Enumerable.Range(0, ViewCount).Select(i => Full(i)).ToArray();

            int[] cur = HCuts[gapIdx];
            int minCur = cur.Min();
            int maxCur = cur.Max();

            if (preserve)
            {
                int delta = y - HCenter(gapIdx);
                int minDelta = Math.Min(0, lo + pad - minCur);
                int maxDelta = Math.Max(0, hi - pad - maxCur);
                int clamped = Limit(delta, minDelta, maxDelta);
                HCuts[gapIdx] = Array.ConvertAll(cur, v => v + clamped);
            }
            else
            {
                int ny = Limit(y, lo + pad, hi - pad);
                HCuts[gapIdx] = Enumerable.Repeat(ny, W).ToArray();
            }

            Mode = 2;
            HWarn[gapIdx] = false;

            // Keep edges of trims snapped to moved row divider
            for (int r = gapIdx; r <= gapIdx + 1; r++)
            {
                for (int c = 0; c < Rows[r].ColCount; c++)
                {
                    int idx = CellIndex(r, c);
                    if (Trim[idx].IsEmpty || FreeTrim[idx]) continue;
                    Int32Rect t = Trim[idx];
                    Int32Rect nf = Full(idx);
                    int y0 = (t.Y == oldFull[idx].Y) ? nf.Y : t.Y;
                    int y1 = (t.Y + t.Height == oldFull[idx].Y + oldFull[idx].Height) ? (nf.Y + nf.Height) : (t.Y + t.Height);
                    Trim[idx] = (y0 >= y1) ? Int32Rect.Empty : new Int32Rect(t.X, y0, t.Width, y1 - y0);
                }
            }

            FitTrims();
        }

        public void MoveVGuide(int rowIdx, int gapIdx, int x, bool preserve)
        {
            if (rowIdx < 0 || rowIdx >= Rows.Length) return;
            RowPlan rp = Rows[rowIdx];
            if (gapIdx < 0 || gapIdx >= rp.VCuts.Length) return;

            int lo = (gapIdx == 0) ? 0 : rp.VCuts[gapIdx - 1].Max();
            int hi = (gapIdx == rp.VCuts.Length - 1) ? W : rp.VCuts[gapIdx + 1].Min();
            if (hi - lo < 2) return;

            int pad = Math.Max(1, Math.Min(W / 45, (hi - lo) / 2));
            Int32Rect[] oldFull = Enumerable.Range(0, ViewCount).Select(i => Full(i)).ToArray();

            int[] cur = rp.VCuts[gapIdx];
            int minCur = cur.Min();
            int maxCur = cur.Max();

            if (preserve)
            {
                int delta = x - VCenter(rowIdx, gapIdx);
                int minDelta = Math.Min(0, lo + pad - minCur);
                int maxDelta = Math.Max(0, hi - pad - maxCur);
                int clamped = Limit(delta, minDelta, maxDelta);
                rp.VCuts[gapIdx] = Array.ConvertAll(cur, v => v + clamped);
            }
            else
            {
                int nx = Limit(x, lo + pad, hi - pad);
                rp.VCuts[gapIdx] = Enumerable.Repeat(nx, H).ToArray();
            }

            Mode = 2;
            rp.VWarn[gapIdx] = false;

            for (int c = gapIdx; c <= gapIdx + 1; c++)
            {
                int idx = CellIndex(rowIdx, c);
                if (Trim[idx].IsEmpty || FreeTrim[idx]) continue;
                Int32Rect t = Trim[idx];
                Int32Rect nf = Full(idx);
                int x0 = (t.X == oldFull[idx].X) ? nf.X : t.X;
                int x1 = (t.X + t.Width == oldFull[idx].X + oldFull[idx].Width) ? (nf.X + nf.Width) : (t.X + t.Width);
                Trim[idx] = (x0 >= x1) ? Int32Rect.Empty : new Int32Rect(x0, t.Y, x1 - x0, t.Height);
            }

            FitTrims();
        }
    }
}
