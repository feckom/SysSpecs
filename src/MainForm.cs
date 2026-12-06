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
        readonly StatusPanel _status = new StatusPanel();
        readonly System.Windows.Forms.Timer _sensorTimer = new System.Windows.Forms.Timer { Interval = 2000 };

        List<Section> _detail = new List<Section>();
        SensorReader _reader;
        bool _sensorBusy;
        bool _loadingStatic;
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
            _nav.Selecting += key => SelectSection(key);

            _view.Dock = DockStyle.Fill;
            _view.Status += s => { _statusText = s; _status.Invalidate(); };
            _view.ElevateRequested += _ => RequestElevation("This information needs administrator rights.");
            _view.SectionClicked += key => SelectSection(key);

            BuildMenu();
            _menu.Renderer = new DarkMenuRenderer();
            _menu.BackColor = Theme.NavBackground;
            _menu.ForeColor = Theme.Value;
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

        void SelectSection(string key)
        {
            if (string.IsNullOrEmpty(key) || _current == key) return;
            _current = key;
            _nav.Selected = key;
            RefreshView();
        }

        void BuildMenu()
        {
            var file = new ToolStripMenuItem("&File");
            file.DropDownItems.Add(new ToolStripMenuItem("Save &Report as Text...", null, (s, e) => SaveReport()) { ShortcutKeys = Keys.Control | Keys.S });
            file.DropDownItems.Add(new ToolStripMenuItem("Save &Snapshot as Image...", null, (s, e) => SaveSnapshot()) { ShortcutKeys = Keys.Control | Keys.Shift | Keys.S });
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add("Restart as &Administrator...", null, (s, e) => RequestElevation("Restart with administrator rights to read protected sensors."));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add("E&xit", null, (s, e) => Close());

            var edit = new ToolStripMenuItem("&Edit");
            edit.DropDownItems.Add(new ToolStripMenuItem("Copy &Section", null, (s, e) => CopySection()) { ShortcutKeys = Keys.Control | Keys.C });
            edit.DropDownItems.Add(new ToolStripMenuItem("Copy &All", null, (s, e) => CopyAll()) { ShortcutKeys = Keys.Control | Keys.Shift | Keys.C });

            var view = new ToolStripMenuItem("&View");
            view.DropDownItems.Add(new ToolStripMenuItem("&Refresh", null, async (s, e) => { await LoadStaticAsync(true); await UpdateSensorsAsync(); }) { ShortcutKeys = Keys.F5 });
            view.DropDownItems.Add(new ToolStripMenuItem("&Fit Window to Summary", null, (s, e) => FitToSummary(true)) { ShortcutKeys = Keys.Control | Keys.D0 });

            _menu.Items.Add(file);
            _menu.Items.Add(edit);
            _menu.Items.Add(view);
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
                if (!_settings.HasBounds) FitToSummary();
                SetStatus("Loaded from cache (" + cached.Taken.ToString("yyyy-MM-dd HH:mm") + ")");
            }
            else
            {
                SetStatus("Reading hardware...");
            }

            await LoadStaticAsync(false);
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

        async Task LoadStaticAsync(bool manualRefresh)
        {
            if (_loadingStatic) return;
            _loadingStatic = true;
            if (manualRefresh) SetStatus("Refreshing hardware...");
            try
            {
                var (fingerprint, sections) = await Task.Run(() => (HardwareInfo.Fingerprint(), HardwareInfo.Collect()));
                if (IsDisposed) return;
                bool firstRun = !_hadCache;
                _detail = sections;
                _hadCache = true;
                AppCache.SaveHardware(new CacheFile { Fingerprint = fingerprint, Taken = DateTime.Now, Sections = sections });
                if (firstRun && !_settings.HasBounds) FitToSummary();
                RefreshView();
                SetStatus(_isAdmin ? "Running as administrator" : "Standard user - some sensors need administrator rights");
            }
            finally { _loadingStatic = false; }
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
            _view.RefreshContent();
            EnsureWidthFits(ViewFor(_current));
        }

        /// <summary>Summary shows the main lines of the 8 core sections; other views show full sections.</summary>
        List<Section> ViewFor(string key)
        {
            if (key == "about")
            {
                return new List<Section>
                {
                    new Section
                    {
                        Key = "about",
                        Title = "About SysSpecs",
                        Items = new List<Item>
                        {
                            new Item { Text = "SysSpecs v" + AppVersion },
                            new Item { Text = "Portable hardware information viewer." },
                            new Item { Text = "      Settings and cache are stored in the .cache folder next to the exe." },
                            new Item { Text = "Cache folder: " + AppCache.Dir },
                            new Item { Text = "Mode: " + (_isAdmin ? "Administrator" : "Standard user") },
                        }
                    }
                };
            }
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
            EnsureWidthFits(view);
            var title = _nav.TitleOf(_current);
            Text = _current == "summary" ? "SysSpecs" : "SysSpecs - " + title;
        }

        /// <summary>Expands the window sideways only if the current section has wider text.</summary>
        void EnsureWidthFits(List<Section> view)
        {
            if (WindowState == FormWindowState.Maximized || view == null || view.Count == 0) return;
            int neededClientW = _nav.Width + ReportRenderer.MeasureWidth(view) + 32;
            if (neededClientW <= ClientSize.Width) return;
            var screen = Screen.FromControl(this).WorkingArea;
            int maxClientW = screen.Width - (Width - ClientSize.Width) - 16;
            int newClientW = Math.Min(neededClientW, Math.Max(MinimumSize.Width, maxClientW));
            if (newClientW > ClientSize.Width)
            {
                ClientSize = new Size(newClientW, ClientSize.Height);
                if (Right > screen.Right)
                    Left = Math.Max(screen.Left, screen.Right - Width);
            }
        }

        void FitToSummary(bool force = false)
        {
            if (!force && WindowState == FormWindowState.Maximized) return;
            if (force && WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
            var summary = ViewFor("summary");
            int contentW = Math.Max(520, ReportRenderer.MeasureWidth(summary, true) + 60);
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

        static readonly Pen StatusBorderPen = new Pen(Theme.NavBorder);

        void DrawStatus(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Background);
            g.DrawLine(StatusBorderPen, 0, 0, _status.Width, 0);
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            var r = new Rectangle(8, 1, _status.Width - 16, _status.Height - 1);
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
                var exts = new[] { ".png", ".jpg", ".pdf" };
                int idx = Math.Max(0, Math.Min(exts.Length - 1, dlg.FilterIndex - 1));
                string path = Path.ChangeExtension(dlg.FileName, exts[idx]);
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

    sealed class StatusPanel : Panel
    {
        public StatusPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
    }

    sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable()) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.Value : Theme.Note;
            base.OnRenderItemText(e);
        }

        sealed class DarkColorTable : ProfessionalColorTable
        {
            public override Color MenuStripGradientBegin => Theme.NavBackground;
            public override Color MenuStripGradientEnd => Theme.NavBackground;
            public override Color MenuItemSelected => Theme.Selected;
            public override Color MenuItemSelectedGradientBegin => Theme.Selected;
            public override Color MenuItemSelectedGradientEnd => Theme.Selected;
            public override Color MenuItemPressedGradientBegin => Theme.Selected;
            public override Color MenuItemPressedGradientEnd => Theme.Selected;
            public override Color MenuItemBorder => Theme.Selected;
            public override Color MenuBorder => Theme.NavBorder;
            public override Color ToolStripDropDownBackground => Theme.NavBackground;
            public override Color ImageMarginGradientBegin => Theme.NavBackground;
            public override Color ImageMarginGradientMiddle => Theme.NavBackground;
            public override Color ImageMarginGradientEnd => Theme.NavBackground;
            public override Color SeparatorDark => Theme.NavBorder;
            public override Color SeparatorLight => Theme.SectionDivider;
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
            ("about", "About", "app_title"),
        };

        const int ListTop = 14, RowH = 25;
        static readonly SolidBrush SelectedBrush = new SolidBrush(Theme.Selected);
        static readonly SolidBrush HoverBrush = new SolidBrush(Theme.NavHover);
        static readonly SolidBrush AccentBrush = new SolidBrush(Theme.Accent);
        static readonly Pen BorderPen = new Pen(Theme.NavBorder);
        string _selected = "summary";
        int _hoverIndex = -1;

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
            ResizeRedraw = true;
            BackColor = Theme.NavBackground;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            int y = ListTop;
            for (int i = 0; i < Entries.Length; i++)
            {
                var entry = Entries[i];
                var row = new Rectangle(4, y, Width - 8, RowH - 1);
                bool sel = entry.Key == _selected;
                if (sel)
                {
                    g.FillRectangle(SelectedBrush, row);
                    g.FillRectangle(AccentBrush, 4, y + 2, 3, RowH - 5);
                }
                else if (i == _hoverIndex)
                {
                    g.FillRectangle(HoverBrush, row);
                }
                var icon = IconCache.Get(entry.Icon);
                if (icon != null) g.DrawImage(icon, 12, y + 4, 16, 16);
                TextRenderer.DrawText(g, entry.Text, Theme.UiFont, new Rectangle(38, y, Width - 40, RowH), sel ? Color.White : Theme.Header, flags);
                y += RowH;
            }
            g.DrawLine(BorderPen, Width - 1, 0, Width - 1, Height);
        }

        int IndexAt(int y)
        {
            if (y < ListTop) return -1;
            int index = (y - ListTop) / RowH;
            return index >= 0 && index < Entries.Length ? index : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = IndexAt(e.Y);
            if (idx != _hoverIndex)
            {
                _hoverIndex = idx;
                Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverIndex != -1)
            {
                _hoverIndex = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int index = IndexAt(e.Y);
            if (index < 0) return;
            _selected = Entries[index].Key;
            Invalidate();
            Selecting?.Invoke(_selected);
        }
    }

    /// <summary>Scrollable content panel with a subtle custom vertical scrollbar (no default Windows scrollbars).</summary>
    sealed class InfoView : Panel
    {
        readonly List<Hit> _hits = new List<Hit>();
        List<Section> _sections = new List<Section>();
        Hit _rightHit;
        Hit _hoverHit;
        readonly ContextMenuStrip _menu = new ContextMenuStrip();
        readonly ToolStripMenuItem _copyLine, _copySection, _copyAll;

        // Custom vertical scrollbar state
        static readonly SolidBrush ScrollNormalBrush = new SolidBrush(ColorTranslator.FromHtml("#636361"));
        static readonly SolidBrush ScrollHoverBrush = new SolidBrush(ColorTranslator.FromHtml("#7D7D7A"));
        static readonly SolidBrush ScrollDragBrush = new SolidBrush(ColorTranslator.FromHtml("#969693"));
        const int ScrollHitW = 14;
        const int ScrollMargin = 3;
        int _scrollY;
        int _contentH;
        bool _scrollHover;
        bool _scrollDragging;
        int _dragStartY;
        int _dragStartScroll;

        public event Action<string> Status;
        public event Action<Item> ElevateRequested;
        public event Action<string> SectionClicked;

        public InfoView()
        {
            DoubleBuffered = true;
            AutoScroll = false;
            BackColor = Theme.Background;
            _menu.Renderer = new DarkMenuRenderer();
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
                _copyLine.Enabled = _rightHit?.Item != null || _rightHit?.Row != null;
                _copySection.Enabled = _rightHit != null;
            };
        }

        bool _compact;
        int MaxScrollY => Math.Max(0, _contentH - ClientSize.Height);

        public void SetSections(List<Section> sections, bool compact = false)
        {
            _sections = sections;
            _compact = compact;
            _hoverHit = null;
            _scrollY = 0;
            UpdateScrollSize();
            Invalidate();
        }

        public void RefreshContent()
        {
            UpdateScrollSize();
            Invalidate();
        }

        void UpdateScrollSize()
        {
            _contentH = ReportRenderer.MeasureHeight(_sections, ClientSize.Width, _compact) + 8;
            if (_scrollY > MaxScrollY) _scrollY = MaxScrollY;
            if (_scrollY < 0) _scrollY = 0;
        }

        Rectangle ThumbRect()
        {
            int max = MaxScrollY;
            if (max <= 0 || ClientSize.Height <= 0) return Rectangle.Empty;
            int trackH = Math.Max(1, ClientSize.Height - ScrollMargin * 2);
            int thumbH = Math.Max(28, (int)((double)ClientSize.Height / _contentH * trackH));
            thumbH = Math.Min(thumbH, trackH);
            int range = Math.Max(1, trackH - thumbH);
            int thumbY = ScrollMargin + (int)((double)_scrollY / max * range);
            int barW = (_scrollHover || _scrollDragging) ? 8 : 6;
            return new Rectangle(ClientSize.Width - barW - ScrollMargin, thumbY, barW, thumbH);
        }

        bool InScrollZone(Point p) => MaxScrollY > 0 && p.X >= ClientSize.Width - ScrollHitW;

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateScrollSize();
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (MaxScrollY <= 0) return;
            int delta = -(int)Math.Round(e.Delta / 120.0 * 48);
            int next = Math.Max(0, Math.Min(MaxScrollY, _scrollY + delta));
            if (next != _scrollY)
            {
                _scrollY = next;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            _hits.Clear();
            int drawW = MaxScrollY > 0 ? ClientSize.Width - ScrollHitW : ClientSize.Width;
            ReportRenderer.Draw(g, _sections, drawW, _hits, ReportRenderer.Top - _scrollY, _compact, 0, _hoverHit);

            var thumb = ThumbRect();
            if (!thumb.IsEmpty)
            {
                var brush = _scrollDragging ? ScrollDragBrush : (_scrollHover ? ScrollHoverBrush : ScrollNormalBrush);
                g.FillRectangle(brush, thumb);
            }
        }

        Hit HitAt(Point p) => _hits.FirstOrDefault(h => h.Rect.Contains(p));

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_scrollDragging)
            {
                int max = MaxScrollY;
                if (max > 0)
                {
                    int trackH = Math.Max(1, ClientSize.Height - ScrollMargin * 2);
                    int thumbH = Math.Min(trackH, Math.Max(28, (int)((double)ClientSize.Height / _contentH * trackH)));
                    int range = Math.Max(1, trackH - thumbH);
                    int next = _dragStartScroll + (int)((double)(e.Y - _dragStartY) / range * max);
                    next = Math.Max(0, Math.Min(max, next));
                    if (next != _scrollY)
                    {
                        _scrollY = next;
                        Invalidate();
                    }
                }
                return;
            }

            bool overScroll = InScrollZone(e.Location);
            if (overScroll != _scrollHover)
            {
                _scrollHover = overScroll;
                if (overScroll)
                {
                    _hoverHit = null;
                    Cursor = Cursors.Default;
                }
                Invalidate();
            }
            if (overScroll) return;

            var hit = HitAt(e.Location);
            bool changed = hit?.Section != _hoverHit?.Section || hit?.Item != _hoverHit?.Item || hit?.Row != _hoverHit?.Row;
            if (changed)
            {
                _hoverHit = hit;
                bool clickable = (hit?.Item != null && hit.Item.NeedsAdmin) || (_compact && hit != null && hit.Item == null && hit.Row == null);
                Cursor = clickable ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            bool dirty = false;
            if (_hoverHit != null) { _hoverHit = null; dirty = true; }
            if (_scrollHover) { _scrollHover = false; dirty = true; }
            if (dirty)
            {
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button == MouseButtons.Left && InScrollZone(e.Location))
            {
                var thumb = ThumbRect();
                if (!thumb.IsEmpty)
                {
                    if (e.Y >= thumb.Top && e.Y <= thumb.Bottom)
                    {
                        _scrollDragging = true;
                        _dragStartY = e.Y;
                        _dragStartScroll = _scrollY;
                    }
                    else
                    {
                        // Jump to clicked position on track
                        int trackH = Math.Max(1, ClientSize.Height - ScrollMargin * 2);
                        int range = Math.Max(1, trackH - thumb.Height);
                        double ratio = (double)(e.Y - ScrollMargin - thumb.Height / 2) / range;
                        _scrollY = Math.Max(0, Math.Min(MaxScrollY, (int)(ratio * MaxScrollY)));
                        _scrollDragging = true;
                        _dragStartY = e.Y;
                        _dragStartScroll = _scrollY;
                    }
                    Capture = true;
                    Invalidate();
                }
                return;
            }

            var hit = HitAt(e.Location);
            if (e.Button == MouseButtons.Left && hit != null)
            {
                if (hit.Item != null && hit.Item.NeedsAdmin)
                    ElevateRequested?.Invoke(hit.Item);
                else if (_compact && hit.Item == null && !string.IsNullOrEmpty(hit.Section?.Key))
                    SectionClicked?.Invoke(hit.Section.Key);
            }
            if (e.Button == MouseButtons.Right)
            {
                _rightHit = hit;
                _menu.Show(this, e.Location);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_scrollDragging)
            {
                _scrollDragging = false;
                Capture = false;
                Invalidate();
            }
        }

        void CopyLine()
        {
            string txt = _rightHit?.Item != null ? ReportRenderer.LineText(_rightHit.Item) : _rightHit?.CopyText;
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
