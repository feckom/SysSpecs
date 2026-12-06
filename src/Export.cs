using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;

namespace SysSpecs
{
    /// <summary>
    /// Snapshot export: PNG, JPEG, or a single-page PDF with the snapshot embedded.
    /// The format is chosen by the file extension.
    /// </summary>
    public static class SnapshotExport
    {
        public const int SnapshotWidth = 960;

        /// <summary>Renders all sections one below another into a bitmap.</summary>
        public static Bitmap Render(IList<Section> sections, int width = SnapshotWidth)
        {
            int actualWidth = Math.Max(width, ReportRenderer.MeasureWidth(sections) + 40);
            int height = ReportRenderer.MeasureHeight(sections, actualWidth) + 16;
            var bmp = new Bitmap(actualWidth, height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Theme.Background);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                ReportRenderer.Draw(g, sections, actualWidth, null);
            }
            return bmp;
        }

        public static void Save(Bitmap bmp, string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".jpg":
                case ".jpeg":
                    using (var fs = File.Create(path)) WriteJpeg(bmp, fs, 92);
                    break;
                case ".pdf":
                    SavePdf(bmp, path);
                    break;
                default:
                    bmp.Save(path, ImageFormat.Png);
                    break;
            }
        }

        static void WriteJpeg(Bitmap bmp, Stream stream, long quality)
        {
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
            using (var ep = new EncoderParameters(1))
            {
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                bmp.Save(stream, codec, ep);
            }
        }

        /// <summary>
        /// Writes a one-page PDF. The page size equals the image size in points (1 px = 1 pt),
        /// and the image is embedded as a JPEG (DCTDecode) stream, so no PDF library is needed.
        /// </summary>
        public static void SavePdf(Bitmap bmp, string path)
        {
            byte[] jpeg;
            using (var jpgStream = new MemoryStream())
            {
                WriteJpeg(bmp, jpgStream, 92);
                jpeg = jpgStream.ToArray();
            }

            int w = bmp.Width, h = bmp.Height;
            string content = "q " + w + " 0 0 " + h + " 0 0 cm /Im1 Do Q";

            using (var ms = new MemoryStream())
            {
                var offsets = new List<long>();

                void Text(string s)
                {
                    var b = Encoding.ASCII.GetBytes(s);
                    ms.Write(b, 0, b.Length);
                }

                void Obj(string dictAndBody, byte[] stream = null)
                {
                    offsets.Add(ms.Position);
                    int number = offsets.Count;
                    Text(number + " 0 obj\n");
                    if (stream == null)
                    {
                        Text(dictAndBody + "\nendobj\n");
                    }
                    else
                    {
                        Text(dictAndBody + "\nstream\n");
                        ms.Write(stream, 0, stream.Length);
                        Text("\nendstream\nendobj\n");
                    }
                }

                Text("%PDF-1.4\n");
                Obj("<< /Type /Catalog /Pages 2 0 R >>");
                Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
                Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + w + " " + h + "] /Resources << /XObject << /Im1 4 0 R >> >> /Contents 5 0 R >>");
                Obj("<< /Type /XObject /Subtype /Image /Width " + w + " /Height " + h + " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length " + jpeg.Length + " >>", jpeg);
                var contentBytes = Encoding.ASCII.GetBytes(content);
                Obj("<< /Length " + contentBytes.Length + " >>", contentBytes);

                long xrefOffset = ms.Position;
                var sb = new StringBuilder();
                sb.Append("xref\n0 " + (offsets.Count + 1) + "\n");
                sb.Append("0000000000 65535 f \n");
                foreach (var off in offsets) sb.Append(off.ToString("D10") + " 00000 n \n");
                sb.Append("trailer\n<< /Size " + (offsets.Count + 1) + " /Root 1 0 R >>\nstartxref\n" + xrefOffset + "\n%%EOF\n");
                Text(sb.ToString());

                File.WriteAllBytes(path, ms.ToArray());
            }
        }
    }
}
