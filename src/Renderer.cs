using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace SysSpecs
{
    public static class Theme
    {
        public static readonly Color Background = ColorTranslator.FromHtml("#515151");
        public static readonly Color NavBackground = ColorTranslator.FromHtml("#4B4B49");
        public static readonly Color NavBorder = ColorTranslator.FromHtml("#3F3F3D");
        public static readonly Color NavHover = ColorTranslator.FromHtml("#585856");
        public static readonly Color RowHover = ColorTranslator.FromHtml("#5A5A58");
        public static readonly Color SectionDivider = ColorTranslator.FromHtml("#626260");
        public static readonly Color Header = ColorTranslator.FromHtml("#9DD3F5");
        public static readonly Color Value = Color.White;
        public static readonly Color SubValue = ColorTranslator.FromHtml("#D8D8D8");
        public static readonly Color Temp = ColorTranslator.FromHtml("#F0A030");
        public static readonly Color Ok = ColorTranslator.FromHtml("#36C436");
        public static readonly Color TempWarn = ColorTranslator.FromHtml("#F0A030");
        public static readonly Color TempHot = ColorTranslator.FromHtml("#E04848");
        public static readonly Color Note = ColorTranslator.FromHtml("#B8C4CC");
        public static readonly Color Selected = ColorTranslator.FromHtml("#6F8FA8");
        public static readonly Color Accent = ColorTranslator.FromHtml("#9DD3F5");
        public static readonly Color TableHeaderBg = ColorTranslator.FromHtml("#444442");
        public static readonly Color TableRowAlt = ColorTranslator.FromHtml("#4B4B49");
        public static readonly Color TableBorder = ColorTranslator.FromHtml("#626260");
        public static readonly Color TableKey = ColorTranslator.FromHtml("#C8D4DC");
        public static readonly Font UiFont = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font HeaderFont = new Font("Segoe UI", 9f, FontStyle.Bold, GraphicsUnit.Point);
    }

    /// <summary>Clickable/copyable area produced while drawing.</summary>
    public sealed class Hit
    {
        public Rectangle Rect;
        public Section Section;
        public Item Item;
        public TableRow Row;
        public string CopyText;
    }

    public static class IconCache
    {
        static readonly Dictionary<string, Image> Cache = new Dictionary<string, Image>();

        public static Image Get(string name)
        {
            if (Cache.TryGetValue(name, out var img)) return img;
            try
            {
                using (var s = typeof(IconCache).Assembly.GetManifestResourceStream("icon." + name))
                {
                    img = s == null ? null : new Bitmap(s);
                }
            }
            catch { img = null; }
            Cache[name] = img;
            return img;
        }
    }

    /// <summary>
    /// Draws sections one below another. Used by the window AND by the PNG snapshot,
    /// so both look identical.
    /// </summary>
    public static class ReportRenderer
    {
        public const int IconX = 17, TitleX = 42, ItemX = 62;
        public const int Top = 16, HeaderLineH = 24, LineH = 19, SectionGap = 14;
        const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        static readonly SolidBrush OkBrush = new SolidBrush(Theme.Ok);
        static readonly SolidBrush WarnBrush = new SolidBrush(Theme.TempWarn);
        static readonly SolidBrush HotBrush = new SolidBrush(Theme.TempHot);
        static readonly SolidBrush HoverBrush = new SolidBrush(Theme.RowHover);
        static readonly SolidBrush TableHeaderBrush = new SolidBrush(Theme.TableHeaderBg);
        static readonly SolidBrush TableAltBrush = new SolidBrush(Theme.TableRowAlt);
        static readonly Pen DividerPen = new Pen(Theme.SectionDivider);
        static readonly Pen TableBorderPen = new Pen(Theme.TableBorder);
        const int TablePadX = 8, TableRowH = 22, TableHeaderH = 24, TableTitleH = 20, TableGap = 10;

        public static string TempText(double t) => Math.Round(t).ToString("0") + " °C";

        public static bool Visible(Item i) => !i.Hidden;

        static SolidBrush TempStatusBrush(double t)
        {
            if (t >= 80) return HotBrush;
            if (t >= 65) return WarnBrush;
            return OkBrush;
        }

        /// <summary>Draws everything and returns the total height used.</summary>
        public static int Draw(Graphics g, IList<Section> sections, int width, List<Hit> hits, int top = Top, bool compact = false, int offsetX = 0, Hit hover = null)
        {
            int y = top;
            // Summary uses the first release's spacing (16 / 14 / 10 px).
            int headerH = compact ? 16 : HeaderLineH;
            int lineH = compact ? 14 : LineH;
            int gap = compact ? 10 : SectionGap;
            int contentRight = Math.Max(width - 16, 200);

            foreach (var sec in sections)
            {
                bool headerHovered = hover != null && hover.Item == null && hover.Section == sec;
                if (headerHovered)
                    g.FillRectangle(HoverBrush, Math.Max(0, IconX + offsetX - 4), y - 1, Math.Max(width - 24, 100), headerH + 1);

                var icon = IconCache.Get(sec.Icon);
                if (icon != null) g.DrawImage(icon, IconX + offsetX, y, 16, 16);
                var titleSize = TextRenderer.MeasureText(sec.Title, Theme.HeaderFont, new Size(int.MaxValue, int.MaxValue), Flags);
                TextRenderer.DrawText(g, sec.Title, Theme.HeaderFont, new Point(TitleX + offsetX, y), Theme.Header, Flags);

                // Subtle divider line to the right of the section title for visual clarity without extra height
                int divStart = TitleX + offsetX + titleSize.Width + 10;
                if (divStart < contentRight)
                    g.DrawLine(DividerPen, divStart, y + 8, contentRight, y + 8);

                hits?.Add(new Hit { Rect = new Rectangle(IconX + offsetX, y, Math.Max(titleSize.Width + TitleX - IconX, width - IconX - 16), headerH), Section = sec });
                y += headerH;

                var itemsToDraw = compact
                    ? sec.Items.Where(Visible)
                    : sec.Items.Where(i => Visible(i) && !i.SummaryOnly);

                foreach (var item in itemsToDraw)
                {
                    bool itemHovered = hover != null && hover.Item == item;
                    var textSize = TextRenderer.MeasureText(item.Text, Theme.UiFont, new Size(int.MaxValue, int.MaxValue), Flags);
                    int right = ItemX + offsetX + textSize.Width;

                    int rowRight = right;
                    if (item.Temp.HasValue)
                    {
                        string tt = TempText(item.Temp.Value);
                        var tsize = TextRenderer.MeasureText(tt, Theme.UiFont, new Size(int.MaxValue, int.MaxValue), Flags);
                        rowRight = right + 12 + tsize.Width + 15;
                    }

                    var hitRect = new Rectangle(ItemX + offsetX - 4, y, Math.Max(width - ItemX - 12, rowRight - ItemX + 8), lineH);
                    if (itemHovered)
                        g.FillRectangle(HoverBrush, hitRect);

                    bool isSub = item.Text.StartsWith("      ");
                    var color = item.NeedsAdmin ? Theme.Note : (isSub ? Theme.SubValue : Theme.Value);
                    TextRenderer.DrawText(g, item.Text, Theme.UiFont, new Point(ItemX + offsetX, y), color, Flags);

                    if (item.Temp.HasValue)
                    {
                        string tt = TempText(item.Temp.Value);
                        int tx = right + 12;
                        var tsize = TextRenderer.MeasureText(tt, Theme.UiFont, new Size(int.MaxValue, int.MaxValue), Flags);
                        var tempColor = item.Temp.Value >= 80 ? Theme.TempHot : Theme.Temp;
                        TextRenderer.DrawText(g, tt, Theme.UiFont, new Point(tx, y), tempColor, Flags);
                        // status square: green < 65°C, amber 65–79°C, red >= 80°C
                        g.FillRectangle(TempStatusBrush(item.Temp.Value), tx + tsize.Width + 6, y + 3, 8, 8);
                    }

                    hits?.Add(new Hit
                    {
                        Rect = hitRect,
                        Section = sec,
                        Item = item
                    });
                    y += lineH;
                }

                if (!compact && sec.Tables != null && sec.Tables.Count > 0)
                {
                    if (itemsToDraw.Any()) y += 4;
                    int tableX = ItemX + offsetX;
                    int availW = Math.Max(200, contentRight - tableX);
                    foreach (var tbl in sec.Tables)
                    {
                        if (tbl.Rows == null || tbl.Rows.Count == 0) continue;
                        y = DrawTable(g, sec, tbl, tableX, y, availW, hits, hover);
                        y += TableGap;
                    }
                }

                y += gap;
            }
            return y;
        }

        static int[] MeasureTableColumns(TableBlock tbl)
        {
            int colCount = tbl.Columns != null && tbl.Columns.Count > 0
                ? tbl.Columns.Count
                : tbl.Rows.Max(r => r.Cells?.Count ?? 0);
            if (colCount <= 0) return Array.Empty<int>();

            var widths = new int[colCount];
            if (tbl.Columns != null)
            {
                for (int c = 0; c < Math.Min(colCount, tbl.Columns.Count); c++)
                {
                    int w = TextRenderer.MeasureText(tbl.Columns[c] ?? "", Theme.HeaderFont, new Size(int.MaxValue, int.MaxValue), Flags).Width;
                    widths[c] = Math.Max(widths[c], w + TablePadX * 2);
                }
            }
            foreach (var row in tbl.Rows)
            {
                if (row.Cells == null) continue;
                for (int c = 0; c < Math.Min(colCount, row.Cells.Count); c++)
                {
                    string txt = row.Cells[c] ?? "";
                    int w = TextRenderer.MeasureText(txt, Theme.UiFont, new Size(int.MaxValue, int.MaxValue), Flags).Width;
                    if (row.Temp.HasValue && row.TempCol == c)
                    {
                        int tw = TextRenderer.MeasureText(TempText(row.Temp.Value), Theme.UiFont, new Size(int.MaxValue, int.MaxValue), Flags).Width + 16;
                        w = string.IsNullOrEmpty(txt) ? tw : w + 12 + tw;
                    }
                    widths[c] = Math.Max(widths[c], w + TablePadX * 2);
                }
            }
            // Key-value tables: give key column a comfortable minimum width
            if ((tbl.Columns == null || tbl.Columns.Count == 0) && colCount == 2)
                widths[0] = Math.Max(widths[0], 160);
            return widths;
        }

        static int DrawTable(Graphics g, Section sec, TableBlock tbl, int x, int y, int availW, List<Hit> hits, Hit hover)
        {
            if (!string.IsNullOrEmpty(tbl.Title))
            {
                TextRenderer.DrawText(g, tbl.Title, Theme.HeaderFont, new Point(x, y + 1), Theme.SubValue, Flags);
                y += TableTitleH;
            }

            var widths = MeasureTableColumns(tbl);
            if (widths.Length == 0) return y;

            int totalW = widths.Sum();
            if (totalW < availW)
            {
                widths[widths.Length - 1] += availW - totalW;
                totalW = availW;
            }

            bool hasHeader = tbl.Columns != null && tbl.Columns.Count > 0;
            bool isKv = !hasHeader && widths.Length == 2;
            int tableTop = y;

            if (hasHeader)
            {
                g.FillRectangle(TableHeaderBrush, x, y, totalW, TableHeaderH);
                int cx = x;
                for (int c = 0; c < widths.Length; c++)
                {
                    string h = c < tbl.Columns.Count ? (tbl.Columns[c] ?? "") : "";
                    TextRenderer.DrawText(g, h, Theme.HeaderFont, new Point(cx + TablePadX, y + 4), Theme.Header, Flags);
                    cx += widths[c];
                }
                y += TableHeaderH;
                g.DrawLine(TableBorderPen, x, y, x + totalW, y);
            }

            for (int r = 0; r < tbl.Rows.Count; r++)
            {
                var row = tbl.Rows[r];
                var rowRect = new Rectangle(x, y, totalW, TableRowH);
                bool rowHovered = hover != null && hover.Row == row;

                if (rowHovered)
                    g.FillRectangle(HoverBrush, rowRect);
                else if (r % 2 == 1)
                    g.FillRectangle(TableAltBrush, rowRect);

                int cx = x;
                for (int c = 0; c < widths.Length; c++)
                {
                    string val = (row.Cells != null && c < row.Cells.Count) ? (row.Cells[c] ?? "") : "";
                    var color = (isKv && c == 0) ? Theme.TableKey : Theme.Value;
                    int tx = cx + TablePadX;
                    int ty = y + 3;

                    if (row.Temp.HasValue && row.TempCol == c)
                    {
                        if (!string.IsNullOrEmpty(val))
                        {
                            TextRenderer.DrawText(g, val, Theme.UiFont, new Point(tx, ty), color, Flags);
                            tx += TextRenderer.MeasureText(val, Theme.UiFont, new Size(int.MaxValue, int.MaxValue), Flags).Width + 12;
                        }
                        string tt = TempText(row.Temp.Value);
                        var tsize = TextRenderer.MeasureText(tt, Theme.UiFont, new Size(int.MaxValue, int.MaxValue), Flags);
                        var tempColor = row.Temp.Value >= 80 ? Theme.TempHot : Theme.Temp;
                        TextRenderer.DrawText(g, tt, Theme.UiFont, new Point(tx, ty), tempColor, Flags);
                        g.FillRectangle(TempStatusBrush(row.Temp.Value), tx + tsize.Width + 6, ty + 3, 8, 8);
                    }
                    else if (!string.IsNullOrEmpty(val))
                    {
                        TextRenderer.DrawText(g, val, Theme.UiFont, new Point(tx, ty), color, Flags);
                    }
                    cx += widths[c];
                }

                hits?.Add(new Hit
                {
                    Rect = rowRect,
                    Section = sec,
                    Row = row,
                    CopyText = FormatRowCopy(row)
                });

                y += TableRowH;
                if (r < tbl.Rows.Count - 1)
                    g.DrawLine(TableBorderPen, x, y, x + totalW, y);
            }

            // Outer border & subtle vertical column dividers
            g.DrawRectangle(TableBorderPen, x, tableTop, totalW, y - tableTop);
            int vx = x;
            for (int c = 0; c < widths.Length - 1; c++)
            {
                vx += widths[c];
                g.DrawLine(TableBorderPen, vx, tableTop, vx, y);
            }

            return y;
        }

        static string FormatRowCopy(TableRow row)
        {
            var parts = new List<string>();
            if (row.Cells != null)
            {
                for (int c = 0; c < row.Cells.Count; c++)
                {
                    string v = row.Cells[c] ?? "";
                    if (row.Temp.HasValue && row.TempCol == c)
                        v = string.IsNullOrEmpty(v) ? TempText(row.Temp.Value) : v + " (" + TempText(row.Temp.Value) + ")";
                    parts.Add(v);
                }
            }
            return string.Join(" | ", parts.Where(p => !string.IsNullOrEmpty(p)));
        }

        /// <summary>Widest line in pixels, used to size the window to fit everything.</summary>
        public static int MeasureWidth(IEnumerable<Section> sections, bool compact = false)
        {
            int max = 0;
            foreach (var sec in sections)
            {
                max = Math.Max(max, TitleX + TextRenderer.MeasureText(sec.Title, Theme.HeaderFont, new Size(int.MaxValue, int.MaxValue), Flags).Width);
                var itemsToDraw = compact
                    ? sec.Items.Where(Visible)
                    : sec.Items.Where(i => Visible(i) && !i.SummaryOnly);

                foreach (var item in itemsToDraw)
                {
                    int w = ItemX + TextRenderer.MeasureText(item.Text, Theme.UiFont, new Size(int.MaxValue, int.MaxValue), Flags).Width;
                    if (item.Temp.HasValue)
                        w += 12 + TextRenderer.MeasureText(TempText(item.Temp.Value), Theme.UiFont, new Size(int.MaxValue, int.MaxValue), Flags).Width + 15;
                    max = Math.Max(max, w);
                }
                if (!compact && sec.Tables != null)
                {
                    foreach (var tbl in sec.Tables)
                    {
                        if (tbl.Rows == null || tbl.Rows.Count == 0) continue;
                        var cols = MeasureTableColumns(tbl);
                        max = Math.Max(max, ItemX + cols.Sum());
                    }
                }
            }
            return max;
        }

        public static int MeasureHeight(IEnumerable<Section> sections, int width, bool compact = false)
        {
            int headerH = compact ? 16 : HeaderLineH;
            int lineH = compact ? 14 : LineH;
            int gap = compact ? 10 : SectionGap;
            int y = Top;
            foreach (var sec in sections)
            {
                var itemsToDraw = compact
                    ? sec.Items.Where(Visible)
                    : sec.Items.Where(i => Visible(i) && !i.SummaryOnly);
                int itemCount = itemsToDraw.Count();
                y += headerH + itemCount * lineH;

                if (!compact && sec.Tables != null && sec.Tables.Count > 0)
                {
                    if (itemCount > 0) y += 4;
                    foreach (var tbl in sec.Tables)
                    {
                        if (tbl.Rows == null || tbl.Rows.Count == 0) continue;
                        if (!string.IsNullOrEmpty(tbl.Title)) y += TableTitleH;
                        if (tbl.Columns != null && tbl.Columns.Count > 0) y += TableHeaderH;
                        y += tbl.Rows.Count * TableRowH + TableGap;
                    }
                }
                y += gap;
            }
            return y;
        }

        /// <summary>Plain-text version of the report (for "Save report" and "Copy").</summary>
        public static string ToText(IEnumerable<Section> sections)
        {
            var sb = new StringBuilder();
            sb.AppendLine("SysSpecs report - " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            sb.AppendLine(new string('=', 60));
            foreach (var sec in sections)
            {
                sb.AppendLine();
                AppendSectionText(sb, sec);
            }
            return sb.ToString();
        }

        public static string LineText(Item item)
        {
            return item.Temp.HasValue ? item.Text + "    " + TempText(item.Temp.Value) : item.Text;
        }

        public static string SectionText(Section sec)
        {
            var sb = new StringBuilder();
            AppendSectionText(sb, sec);
            return sb.ToString().TrimEnd();
        }

        static void AppendSectionText(StringBuilder sb, Section sec)
        {
            sb.AppendLine(sec.Title);
            sb.AppendLine(new string('-', sec.Title.Length));
            bool hasTables = sec.Tables != null && sec.Tables.Count > 0;
            foreach (var item in sec.Items.Where(i => Visible(i) && (!hasTables || !i.SummaryOnly)))
                sb.AppendLine("    " + LineText(item));
            if (!hasTables) return;

            foreach (var tbl in sec.Tables)
            {
                if (tbl.Rows == null || tbl.Rows.Count == 0) continue;
                if (!string.IsNullOrEmpty(tbl.Title))
                    sb.AppendLine("    [" + tbl.Title + "]");

                int colCount = tbl.Columns != null && tbl.Columns.Count > 0
                    ? tbl.Columns.Count
                    : tbl.Rows.Max(r => r.Cells?.Count ?? 0);
                if (colCount <= 0) continue;

                var cellGrid = new List<string[]>();
                if (tbl.Columns != null && tbl.Columns.Count > 0)
                    cellGrid.Add(tbl.Columns.ToArray());
                foreach (var row in tbl.Rows)
                {
                    var arr = new string[colCount];
                    for (int c = 0; c < colCount; c++)
                    {
                        string v = (row.Cells != null && c < row.Cells.Count) ? (row.Cells[c] ?? "") : "";
                        if (row.Temp.HasValue && row.TempCol == c)
                            v = string.IsNullOrEmpty(v) ? TempText(row.Temp.Value) : v + " (" + TempText(row.Temp.Value) + ")";
                        arr[c] = v;
                    }
                    cellGrid.Add(arr);
                }

                var colW = new int[colCount];
                foreach (var r in cellGrid)
                    for (int c = 0; c < colCount; c++)
                        colW[c] = Math.Max(colW[c], (r[c] ?? "").Length);

                for (int i = 0; i < cellGrid.Count; i++)
                {
                    var r = cellGrid[i];
                    var line = new StringBuilder("    ");
                    for (int c = 0; c < colCount; c++)
                    {
                        string val = r[c] ?? "";
                        line.Append(c < colCount - 1 ? val.PadRight(colW[c] + 3) : val);
                    }
                    sb.AppendLine(line.ToString().TrimEnd());
                    if (i == 0 && tbl.Columns != null && tbl.Columns.Count > 0)
                        sb.AppendLine("    " + new string('-', colW.Sum() + (colCount - 1) * 3));
                }
                sb.AppendLine();
            }
        }
    }
}
