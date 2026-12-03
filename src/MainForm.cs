using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SysSpecs
{
    public sealed class MainForm : Form
    {
        const string AppVersion = "1.0.0";
        static readonly string[] SummaryKeys = { "os", "cpu", "ram", "mb", "gpu", "storage", "optical", "audio" };

        readonly MenuStrip _menu = new MenuStrip();
        readonly NavPanel _nav = new NavPanel();
        readonly InfoView _view = new InfoView();
        readonly Panel _status = new Panel();
        readonly System.Windows.Forms.Timer _sensorTimer = new System.Windows.Forms.Timer { Interval = 2000 };

        List<Section> _detail = new List<Section>();
        SensorReader _reader;
        bool _sensorBusy;
        bool _isAdmin;
        bool _hadCache;
        string _current = "summary";
        string _statusText = "";
        Settings _settings = new Settings();

        public MainForm()
        {
            Text = "SysSpecs";
            Icon = LoadAppIcon();
            Font = Theme.UiFont;
            BackColor = Theme.Background;
            MinimumSize = new Size(560, 380);

            _status.Dock = DockStyle.Bottom;
            _status.Height = 22;
            _status.BackColor = Theme.Background;
            _status.Paint += DrawStatus;

            _nav.Dock = DockStyle.Left;
            _nav.Width = 186;
            _nav.Selecting += key =>
            {
                _current = key;
                RefreshView();
                if (key == "summary") FitToSummary(); // size the window to the summary, no scrollbar
            };

            _view.Dock = DockStyle.Fill;
            _view.Status += s => { _statusText = s; _status.Invalidate(); };
            _view.ElevateRequested += _ => RequestElevation("This information needs administrator rights.");

            BuildMenu();
            MainMenuStrip = _menu;

            // Docking: the Fill control first, then the edges, then the menu on top.
            Controls.Add(_view);
            Controls.Add(_status);
            Controls.Add(_nav);
            Controls.Add(_menu);

            _sensorTimer.Tick += async (s, e) => await UpdateSensorsAsync();
            FormClosing += (s, e) =>
            {
                _sensorTimer.Stop();
                _reader?.Dispose();
                _reader = null;
                SaveSettings();
            };
        }

        /// <summary>Same app.ico as the exe file icon, so the title bar and the exe match.</summary>
        static Icon LoadAppIcon()
        {
            try
            {
                using (var s = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico"))
                    return s == null ? null : new Icon(s, new Size(16, 16));
            }
            catch { return null; }
        }

        void BuildMenu()
        {
            var file = new ToolStripMenuItem("&File");
            file.DropDownItems.Add("Save &Report as Text...", null, (s, e) => SaveReport());
            file.DropDownItems.Add("Save &Snapshot as Image...", null, (s, e) => SaveSnapshot());
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add("E&xit", null, (s, e) => Close());

            var edit = new ToolStripMenuItem("&Edit");
            edit.DropDownItems.Add("Copy &All", null, (s, e) => CopyAll());
            edit.DropDownItems.Add("Copy &Section", null, (s, e) => CopySection());

            var view = new ToolStripMenuItem("&View");
            view.DropDownItems.Add("&Refresh", null, async (s, e) => { await LoadStaticAsync(); await UpdateSensorsAsync(); });

            var help = new ToolStripMenuItem("&Help");
            help.DropDownItems.Add("Restart as &Administrator...", null, (s, e) => RequestElevation("Restart with administrator rights to read protected sensors."));
            help.DropDownItems.Add(new ToolStripSeparator());
            help.DropDownItems.Add("&About SysSpecs", null, (s, e) => MessageBox.Show(this,
                "SysSpecs " + AppVersion + "\r\n\r\nPortable hardware information viewer.\r\nSettings and cache are stored in the .cache folder next to the exe.",
                "About SysSpecs", MessageBoxButtons.OK, MessageBoxIcon.Information));

            _menu.Items.Add(file);
            _menu.Items.Add(edit);
            _menu.Items.Add(view);
            _menu.Items.Add(help);
        }

        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            _settings = AppCache.LoadSettings();
            _current = string.IsNullOrEmpty(_settings.Section) ? "summary" : _settings.Section;
            _nav.Selected = _current;
            _isAdmin = HardwareInfo.IsAdmin();

            ApplyWindowSettings();

            // Preload: show the cached data immediately, then refresh in the background.
            var cached = AppCache.LoadHardware();
            if (cached != null && cached.Sections.Count > 0 && cached.Fingerprint == HardwareInfo.Fingerprint())
            {
                _detail = cached.Sections;
                _hadCache = true;
                RefreshView();
                if (_current == "summary") FitToSummary(); // Summary always opens without a scrollbar
                SetStatus("Loaded from cache (" + cached.Taken.ToString("yyyy-MM-dd HH:mm") + ")");
            }
            else
            {
                SetStatus("Reading hardware...");
            }

            await LoadStaticAsync();
            if (IsDisposed) return;
            await LoadSensorsAsync();
        }

        void ApplyWindowSettings()
        {
            if (!_settings.HasBounds) return;
            var rect = new Rectangle(_settings.X, _settings.Y, _settings.Width, _settings.Height);
            if (rect.Width < MinimumSize.Width || rect.Height < MinimumSize.Height) return;
            if (!Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(rect))) return;
            StartPosition = FormStartPosition.Manual;
            Bounds = rect;
            if (_settings.Maximized) WindowState = FormWindowState.Maximized;
        }

        async Task LoadStaticAsync()
        {
            var (fingerprint, sections) = await Task.Run(() => (HardwareInfo.Fingerprint(), HardwareInfo.Collect()));
            if (IsDisposed) return;
            bool firstRun = !_hadCache;
            _detail = sections;
            _hadCache = true;
            AppCache.SaveHardware(new CacheFile { Fingerprint = fingerprint, Taken = DateTime.Now, Sections = sections });
            if (firstRun) FitToSummary();
            RefreshView();
            SetStatus(_isAdmin ? "Running as administrator" : "Standard user - some sensors need administrator rights");
        }

        async Task LoadSensorsAsync()
        {
            var reader = await Task.Run(() => new SensorReader());
            if (IsDisposed)
            {
                reader.Dispose();
                return;
            }
            _reader = reader;
            _sensorTimer.Start();
            await UpdateSensorsAsync();
        }

        async Task UpdateSensorsAsync()
        {
            if (_sensorBusy || _reader == null || IsDisposed) return;
            _sensorBusy = true;
            try
            {
                var reader = _reader;
                var values = await Task.Run(() => reader.Read());
                if (IsDisposed) return;
                ApplyTemperatures(values);
            }
            finally { _sensorBusy = false; }
        }

        void ApplyTemperatures(Dictionary<string, double> values)
        {
            HardwareInfo.ApplyTemperatures(_detail, values);
            _view.Invalidate();
        }

        /// <summary>Summary shows the main lines of the 8 core sections; other views show full sections.</summary>
        List<Section> ViewFor(string key)
        {
            if (key == "summary")
            {
                return SummaryKeys
                    .Select(k => _detail.FirstOrDefault(s => s.Key == k))
                    .Where(s => s != null)
                    .Select(s => new Section { Key = s.Key, Title = s.Title, Items = s.Items.Where(i => i.InSummary).ToList() })
                    .ToList();
            }
            return _detail.Where(s => s.Key == key).ToList();
        }

        void RefreshView()
        {
            var view = ViewFor(_current);
            _view.SetSections(view, _current == "summary");
            var title = _nav.TitleOf(_current);
            Text = _current == "summary" ? "SysSpecs" : "SysSpecs - " + title;
        }

        void FitToSummary()
        {
            var summary = ViewFor("summary");
            int contentW = Math.Max(520, ReportRenderer.MeasureWidth(summary) + 60);
            int contentH = ReportRenderer.MeasureHeight(summary, contentW, true) + 16;
            var screen = Screen.FromControl(this).WorkingArea;
            int w = Math.Min(_nav.Width + contentW, screen.Width - 40);
            int h = Math.Min(contentH + _menu.Height + _status.Height, screen.Height - 60);
            ClientSize = new Size(Math.Max(w, MinimumSize.Width), Math.Max(h, MinimumSize.Height));
            CenterToScreen();
        }

        void SetStatus(string text)
        {
            _statusText = text;
            _status.Invalidate();
        }

        void DrawStatus(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Background);
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            var r = new Rectangle(8, 0, _status.Width - 16, _status.Height);
            TextRenderer.DrawText(g, "v" + AppVersion, Theme.UiFont, r, Color.FromArgb(0xB2, 0xB6, 0xB9), flags);
            TextRenderer.DrawText(g, _statusText, Theme.UiFont, r, Color.FromArgb(0xB2, 0xB6, 0xB9), flags | TextFormatFlags.Right);
        }

        // ---------- actions ----------

        void TryCopy(string text, string okStatus)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                Clipboard.SetText(text);
                SetStatus(okStatus);
            }
            catch
            {
                SetStatus("Clipboard is busy, could not copy");
            }
        }

        void CopyAll() => TryCopy(ReportRenderer.ToText(_detail), "Copied full report to clipboard");

        void CopySection()
        {
            var view = ViewFor(_current);
            TryCopy(string.Join(Environment.NewLine + Environment.NewLine, view.Select(ReportRenderer.SectionText)), "Copied section to clipboard");
        }

        void SaveReport()
        {
            using (var dlg = new SaveFileDialog
            {
                Title = "Save report",
                Filter = "Text file (*.txt)|*.txt",
                FileName = "SysSpecs-" + Environment.MachineName + "-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".txt",
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    File.WriteAllText(dlg.FileName, ReportRenderer.ToText(_detail));
                    SetStatus("Report saved: " + dlg.FileName);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Could not save report:\r\n" + ex.Message, "SysSpecs", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        void SaveSnapshot()
        {
            using (var dlg = new SaveFileDialog
            {
                Title = "Save snapshot",
                Filter = "PNG image (*.png)|*.png|JPEG image (*.jpg)|*.jpg|PDF document (*.pdf)|*.pdf",
                FileName = "SysSpecs-" + Environment.MachineName + "-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".png",
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                // The chosen filter decides the format, so fix the extension to match it.
                string ext = new[] { ".png", ".jpg", ".pdf" }[dlg.FilterIndex - 1];
                string path = Path.ChangeExtension(dlg.FileName, ext);
                try
                {
                    using (var bmp = SnapshotExport.Render(_detail))
                        SnapshotExport.Save(bmp, path);
                    SetStatus("Snapshot saved: " + path);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Could not save snapshot:\r\n" + ex.Message, "SysSpecs", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        void RequestElevation(string reason)
        {
            if (_isAdmin)
            {
                MessageBox.Show(this, "SysSpecs is already running as administrator.", "SysSpecs", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var answer = MessageBox.Show(this,
                reason + "\r\n\r\nRestart SysSpecs as administrator now?\r\nThe cached data is reused, so it opens instantly.",
                "SysSpecs - administrator rights", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes) return;
            try
            {
                SaveSettings();
                Process.Start(new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = true, Verb = "runas" });
                Application.Exit();
            }
            catch (Win32Exception)
            {
                SetStatus("Administrator request was cancelled");
            }
        }

        void SaveSettings()
        {
            var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            AppCache.SaveSettings(new Settings
            {
                HasBounds = true,
                X = bounds.X,
                Y = bounds.Y,
                Width = bounds.Width,
                Height = bounds.Height,
                Maximized = WindowState == FormWindowState.Maximized,
                Section = _current,
            });
        }
    }

    /// <summary>Left navigation list with icons, drawn like Speccy's.</summary>
    sealed class NavPanel : Panel
    {
        static readonly (string Key, string Text, string Icon)[] Entries =
        {
            ("summary", "Summary", "nav_summary"),
            ("os", "Operating System", "nav_os"),
            ("cpu", "CPU", "nav_cpu"),
            ("ram", "RAM", "nav_ram"),
            ("mb", "Motherboard", "nav_motherboard"),
            ("gpu", "Graphics", "nav_graphics"),
            ("storage", "Storage", "nav_storage"),
            ("optical", "Optical Drives", "nav_optical"),
            ("audio", "Audio", "nav_audio"),
            ("peripherals", "Peripherals", "nav_peripherals"),
            ("network", "Network", "nav_network"),
        };

        const int ListTop = 14, RowH = 25;
        static readonly SolidBrush SelectedBrush = new SolidBrush(Theme.Selected);
        static readonly Pen BorderPen = new Pen(Theme.NavBorder);
        string _selected = "summary";

        public event Action<string> Selecting;

        public string Selected
        {
            get => _selected;
            set { _selected = value; Invalidate(); }
        }

        public string TitleOf(string key)
        {
            foreach (var e in Entries) if (e.Key == key) return e.Text;
            return key;
        }

        public NavPanel()
        {
            DoubleBuffered = true;
            BackColor = Theme.NavBackground;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            int y = ListTop;
            foreach (var entry in Entries)
            {
                var row = new Rectangle(4, y, Width - 8, RowH - 1);
                bool sel = entry.Key == _selected;
                if (sel) g.FillRectangle(SelectedBrush, row);
                var icon = IconCache.Get(entry.Icon);
                if (icon != null) g.DrawImage(icon, 12, y + 4, 16, 16);
                TextRenderer.DrawText(g, entry.Text, Theme.UiFont, new Rectangle(38, y, Width - 40, RowH), sel ? Color.White : Theme.Header, flags);
                y += RowH;
            }
            g.DrawLine(BorderPen, Width - 1, 0, Width - 1, Height);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int index = (e.Y - ListTop) / RowH;
            if (e.Y < ListTop || index < 0 || index >= Entries.Length) return;
            _selected = Entries[index].Key;
            Invalidate();
            Selecting?.Invoke(_selected);
        }
    }

    /// <summary>Scrollable content panel. Draws sections and handles copy and admin hints.</summary>
    sealed class InfoView : Panel
    {
        readonly List<Hit> _hits = new List<Hit>();
        List<Section> _sections = new List<Section>();
        Hit _rightHit;
        readonly ContextMenuStrip _menu = new ContextMenuStrip();
        readonly ToolStripMenuItem _copyLine, _copySection, _copyAll;

        public event Action<string> Status;
        public event Action<Item> ElevateRequested;

        public InfoView()
        {
            DoubleBuffered = true;
            AutoScroll = true;
            BackColor = Theme.Background;
            _copyLine = new ToolStripMenuItem("Copy line", null, (s, e) => CopyLine());
            _copySection = new ToolStripMenuItem("Copy section", null, (s, e) => CopySectionOfHit());
            _copyAll = new ToolStripMenuItem("Copy all", null, (s, e) =>
            {
                var txt = ReportRenderer.ToText(_sections);
                if (string.IsNullOrEmpty(txt)) return;
                try { Clipboard.SetText(txt); Status?.Invoke("Copied to clipboard"); }
                catch { Status?.Invoke("Clipboard is busy, could not copy"); }
            });
            _menu.Items.AddRange(new ToolStripItem[] { _copyLine, _copySection, new ToolStripSeparator(), _copyAll });
            _menu.Opening += (s, e) =>
            {
                _copyLine.Enabled = _rightHit?.Item != null;
                _copySection.Enabled = _rightHit != null;
            };
        }

        bool _compact;

        public void SetSections(List<Section> sections, bool compact = false)
        {
            _sections = sections;
            _compact = compact;
            UpdateScrollSize();
            Invalidate();
        }

        void UpdateScrollSize()
        {
            int h = ReportRenderer.MeasureHeight(_sections, ClientSize.Width, _compact);
            AutoScrollMinSize = new Size(0, h);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateScrollSize();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            _hits.Clear();
            ReportRenderer.Draw(g, _sections, ClientSize.Width, _hits, ReportRenderer.Top + AutoScrollPosition.Y, _compact);
        }

        Hit HitAt(Point p) => _hits.FirstOrDefault(h => h.Rect.Contains(p));

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var hit = HitAt(e.Location);
            if (e.Button == MouseButtons.Left && hit?.Item != null && hit.Item.NeedsAdmin)
                ElevateRequested?.Invoke(hit.Item);
            if (e.Button == MouseButtons.Right)
            {
                _rightHit = hit;
                _menu.Show(this, e.Location);
            }
        }

        void CopyLine()
        {
            if (_rightHit?.Item == null) return;
            var txt = ReportRenderer.LineText(_rightHit.Item);
            if (string.IsNullOrEmpty(txt)) return;
            try { Clipboard.SetText(txt); Status?.Invoke("Copied line to clipboard"); }
            catch { Status?.Invoke("Clipboard is busy, could not copy"); }
        }

        void CopySectionOfHit()
        {
            if (_rightHit == null) return;
            var txt = ReportRenderer.SectionText(_rightHit.Section);
            if (string.IsNullOrEmpty(txt)) return;
            try { Clipboard.SetText(txt); Status?.Invoke("Copied section to clipboard"); }
            catch { Status?.Invoke("Clipboard is busy, could not copy"); }
        }
    }
}
