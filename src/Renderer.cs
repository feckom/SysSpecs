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
        public static readonly Color Header = ColorTranslator.FromHtml("#9DD3F5");
        public static readonly Color Value = Color.White;
        public static readonly Color Temp = ColorTranslator.FromHtml("#F0A030");
        public static readonly Color Ok = ColorTranslator.FromHtml("#36C436");
        public static readonly Color Note = ColorTranslator.FromHtml("#B8C4CC");
        public static readonly Color Selected = ColorTranslator.FromHtml("#6F8FA8");
        public static readonly Font UiFont = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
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

        public static string TempText(double t) => Math.Round(t).ToString("0") + " °C";

        public static bool Visible(Item i) => !i.Hidden;

        /// <summary>Draws everything and returns the total height used.</summary>
        public static int Draw(Graphics g, IList<Section> sections, int width, List<Hit> hits, int top = Top, bool compact = false)
        {
            int y = top;
            // Summary uses the first release's spacing (16 / 14 / 10 px).
            int headerH = compact ? 16 : HeaderLineH;
            int lineH = compact ? 14 : LineH;
            int gap = compact ? 10 : SectionGap;
            foreach (var sec in sections)
            {
                var icon = IconCache.Get(sec.Icon);
                if (icon != null) g.DrawImage(icon, IconX, y, 16, 16);
                var titleSize = TextRenderer.MeasureText(sec.Title, Theme.UiFont, new Size(int.MaxValue, int.MaxValue), Flags);
                TextRenderer.DrawText(g, sec.Title, Theme.UiFont, new Point(TitleX, y), Theme.Header, Flags);
                hits?.Add(new Hit { Rect = new Rectangle(TitleX, y, titleSize.Width, headerH), Section = sec });
                y += headerH;

                foreach (var item in sec.Items.Where(Visible))
                {
                    var textSize = TextRenderer.MeasureText(item.Text, Theme.UiFont, new Size(int.MaxValue, int.MaxValue), Flags);
                    var color = item.NeedsAdmin ? Theme.Note : Theme.Value;
                    TextRenderer.DrawText(g, item.Text, Theme.UiFont, new Point(ItemX, y), color, Flags);
                    int right = ItemX + textSize.Width;

                    if (item.Temp.HasValue)
                    {
                        string tt = TempText(item.Temp.Value);
                        int tx = right + 12;
                        var tsize = TextRenderer.MeasureText(tt, Theme.UiFont, new Size(int.MaxValue, int.MaxValue), Flags);
                        TextRenderer.DrawText(g, tt, Theme.UiFont, new Point(tx, y), Theme.Temp, Flags);
                        // green status square, like Speccy
                        g.FillRectangle(OkBrush, tx + tsize.Width + 6, y + 3, 8, 8);
                        right = tx + tsize.Width + 15;
                    }

                    hits?.Add(new Hit
                    {
                        Rect = new Rectangle(ItemX, y, Math.Max(width - ItemX, right - ItemX), lineH),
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
                max = Math.Max(max, TitleX + TextRenderer.MeasureText(sec.Title, Theme.UiFont, new Size(int.MaxValue, int.MaxValue), Flags).Width);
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
