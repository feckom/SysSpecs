using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SysSpecs
{
    internal static class Program
    {
        /// <summary>
        /// Normal start opens the window.
        /// Headless:  SysSpecs.exe --report  "C:\path\report.txt"
        ///            SysSpecs.exe --snapshot "C:\path\snapshot.png"
        /// </summary>
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length >= 2 && (args[0] == "--report" || args[0] == "--snapshot"))
                return RunHeadless(args[0], args[1]);

            // Start with administrator rights by default. If the user declines the UAC prompt,
            // continue as a standard user (admin-only temperatures are then simply not shown).
            if (!HardwareInfo.IsAdmin() && !args.Contains("--no-elevate"))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(Environment.ProcessPath)
                    {
                        UseShellExecute = true,
                        Verb = "runas",
                        Arguments = "--no-elevate " + string.Join(" ", args.Select(a => a.Contains(' ') ? "\"" + a + "\"" : a)),
                    });
                    return 0; // the elevated copy takes over
                }
                catch (Win32Exception)
                {
                    // UAC declined or unavailable: keep running as standard user.
                }
            }

            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        static int RunHeadless(string mode, string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var sections = HardwareInfo.Collect();
                using (var reader = new SensorReader())
                {
                    if (reader.Available)
                        HardwareInfo.ApplyTemperatures(sections, reader.Read());
                }

                if (mode == "--report")
                {
                    File.WriteAllText(path, ReportRenderer.ToText(sections));
                }
                else
                {
                    // Format follows the extension: .png, .jpg, or .pdf
                    using (var bmp = SnapshotExport.Render(sections))
                        SnapshotExport.Save(bmp, path);
                }
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(path + ".error.txt", ex.ToString());
                return 1;
            }
        }
    }
}
