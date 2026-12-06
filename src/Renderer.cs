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
        public static readonly Font UiFont = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font HeaderFont = new Font("Segoe UI", 9f, FontStyle.Bold, GraphicsUnit.Point);
    }

    /// <summary>Clickable/copyable area produced while drawing.</summary>
    public sealed class Hit
    {
        public Rectangle Rect;
        public Section Section;
        public Item Item;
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
        static readonly Pen DividerPen = new Pen(Theme.SectionDivider);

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

                foreach (var item in sec.Items.Where(Visible))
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
                y += gap;
            }
            return y;
        }

        /// <summary>Widest line in pixels, used to size the window to fit everything.</summary>
        public static int MeasureWidth(IEnumerable<Section> sections)
        {
            int max = 0;
            foreach (var sec in sections)
            {
                max = Math.Max(max, TitleX + TextRenderer.MeasureText(sec.Title, Theme.HeaderFont, new Size(int.MaxValue, int.MaxValue), Flags).Width);
                foreach (var item in sec.Items.Where(Visible))
                {
                    int w = ItemX + TextRenderer.MeasureText(item.Text, Theme.UiFont, new Size(int.MaxValue, int.MaxValue), Flags).Width;
                    if (item.Temp.HasValue)
                        w += 12 + TextRenderer.MeasureText(TempText(item.Temp.Value), Theme.UiFont, new Size(int.MaxValue, int.MaxValue), Flags).Width + 15;
                    max = Math.Max(max, w);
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
                y += headerH + sec.Items.Count(Visible) * lineH + gap;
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
                sb.AppendLine(sec.Title);
                sb.AppendLine(new string('-', sec.Title.Length));
                foreach (var item in sec.Items.Where(Visible))
                    sb.AppendLine("    " + LineText(item));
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
            sb.AppendLine(sec.Title);
            sb.AppendLine(new string('-', sec.Title.Length));
            foreach (var item in sec.Items.Where(Visible))
                sb.AppendLine("    " + LineText(item));
            return sb.ToString().TrimEnd();
        }
    }
}
