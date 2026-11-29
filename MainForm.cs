using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Cirrus
{
    public sealed class MainForm : Form
    {
        private readonly WeatherService _weatherService = new WeatherService();
        private readonly WeatherSceneRenderer _renderer = new WeatherSceneRenderer();
        private readonly WeatherSoundEngine _sound = new WeatherSoundEngine();
        private AppSettings _settings;
        private WeatherData _weather;

        private readonly System.Windows.Forms.Timer _frameTimer;
        private readonly System.Windows.Forms.Timer _refreshTimer;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private double _lastFrameSec = 0;

        private string _previewLabel = null;
        private WeatherData _liveWeatherBackup = null;

        private bool _isLoading = false;
        private string _statusMessage = null;
        private float _hourlyScrollX = 0f;
        private float _hourlyMaxScroll = 0f;
        private bool _draggingHourly = false;
        private int _dragHourlyStartX = 0;
        private float _dragHourlyStartScroll = 0f;
        private bool _draggingVolume = false;
        private Point _mousePos = new Point(-999, -999);
        private bool _isFullscreen = false;
        private FormWindowState _prevWindowState = FormWindowState.Normal;
        private Rectangle _prevBounds;

        private RectangleF _rcLocationBtn;
        private RectangleF _rcLocateBtn;
        private RectangleF _rcRefreshBtn;
        private RectangleF _rcSearchBar;
        private RectangleF _rcSearchClearBtn;
        private RectangleF _rcSearchDropdown;
        private RectangleF _rcSoundPlayBtn;
        private RectangleF _rcSoundLabel;
        private RectangleF _rcVolumeSlider;
        private RectangleF _rcUnitBtn;
        private RectangleF _rcMenuBtn;
        private RectangleF _rcMinBtn;
        private RectangleF _rcMaxBtn;
        private RectangleF _rcCloseBtn;
        private RectangleF _rcHourlyStrip;
        private RectangleF _rcPreviewClearBtn;

        // Inline Translucent Search State (zero clunky WinForms TextBox/ListBox chrome!)
        private bool _searchActive = false;
        private string _searchQuery = "";
        private string _searchStatus = "Type a city, state, or ZIP";
        private readonly List<GeoLocation> _searchItems = new List<GeoLocation>();
        private readonly List<string> _searchLabels = new List<string>();
        private readonly List<string> _searchSubLabels = new List<string>();
        private int _searchSelectedIndex = 0;
        private int _searchHoverIndex = -1;
        private CancellationTokenSource _searchCts;
        private readonly System.Windows.Forms.Timer _searchDebounce;

        private ContextMenuStrip _menu;

        private readonly string _fontFamilyName;
        private readonly string _fontLightName;
        private Font _fHeroTemp;
        private Font _fCity;
        private Font _fCondition;
        private Font _fSub;
        private Font _fSectionHdr;
        private Font _fBody;
        private Font _fBodyBold;
        private Font _fSmall;
        private Font _fMetricVal;
        private Font _fTiny;

        public MainForm(bool headlessVerify = false)
        {
            _settings = SettingsStore.Load();

            _fontFamilyName = FontExists("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
            _fontLightName = FontExists("Segoe UI Light") ? "Segoe UI Light" : _fontFamilyName;
            CreateFonts();

            Text = "Cirrus — Weather";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(540, 620);
            ClientSize = new Size(_settings.WindowWidth, _settings.WindowHeight);
            BackColor = Color.FromArgb(14, 22, 36);
            DoubleBuffered = true;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildContextMenu();

            _searchDebounce = new System.Windows.Forms.Timer { Interval = 260 };
            _searchDebounce.Tick += async (s, e) =>
            {
                _searchDebounce.Stop();
                await RunLocationSearchAsync(_searchQuery);
            };

            _weather = WeatherService.CreateOfflineDemoWeather(_settings.SelectedLocation);
            _renderer.ApplyWeather(_weather, true);
            _renderer.LightningStruck += pan => _sound.TriggerThunder(pan);

            _sound.Volume = _settings.MusicVolume;
            _sound.ApplyWeather(_weather);

            _frameTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _frameTimer.Tick += OnFrameTick;

            _refreshTimer = new System.Windows.Forms.Timer { Interval = 15 * 60 * 1000 };
            _refreshTimer.Tick += async (s, e) =>
            {
                if (_previewLabel == null && _weather != null && _weather.Location != null)
                    await LoadWeatherForLocationAsync(_weather.Location, false);
            };

            if (!headlessVerify)
            {
                _frameTimer.Start();
                _refreshTimer.Start();
                if (_settings.MusicEnabled)
                    _sound.Start();
                Shown += async (s, e) => await InitializeWeatherAsync();
            }
        }

        private void CreateFonts()
        {
            _fHeroTemp = new Font(_fontLightName, 82f, FontStyle.Regular, GraphicsUnit.Point);
            _fCity = new Font(_fontLightName, 17f, FontStyle.Regular, GraphicsUnit.Point);
            _fCondition = new Font(_fontLightName, 19f, FontStyle.Regular, GraphicsUnit.Point);
            _fSub = new Font(_fontFamilyName, 10.5f, FontStyle.Regular, GraphicsUnit.Point);
            _fSectionHdr = new Font(_fontFamilyName, 8f, FontStyle.Bold, GraphicsUnit.Point);
            _fBody = new Font(_fontFamilyName, 10f, FontStyle.Regular, GraphicsUnit.Point);
            _fBodyBold = new Font(_fontFamilyName, 10f, FontStyle.Bold, GraphicsUnit.Point);
            _fSmall = new Font(_fontFamilyName, 8.8f, FontStyle.Regular, GraphicsUnit.Point);
            _fMetricVal = new Font(_fontLightName, 18.5f, FontStyle.Regular, GraphicsUnit.Point);
            _fTiny = new Font(_fontFamilyName, 7.8f, FontStyle.Regular, GraphicsUnit.Point);
        }

        private static bool FontExists(string name)
        {
            using (var col = new InstalledFontCollection())
                return col.Families.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyWindows11FramePolish();
        }

        private void ApplyWindows11FramePolish()
        {
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                int roundPref = 2;
                DwmSetWindowAttribute(Handle, 33, ref roundPref, sizeof(int));
            }
            catch { }
        }

        private async Task InitializeWeatherAsync()
        {
            _isLoading = true;
            _statusMessage = "Locating...";
            Invalidate();

            GeoLocation loc = null;
            bool cachedIsTownship = _settings.SelectedLocation != null &&
                WeatherService.IsAdministrativeSubdivisionName(_settings.SelectedLocation.Name);
            if (_settings.AutoLocation || _settings.SelectedLocation == null || cachedIsTownship)
            {
                loc = await _weatherService.DetectCurrentLocationAsync();
            }

            if (loc == null && _settings.SelectedLocation != null && !cachedIsTownship)
            {
                loc = _settings.SelectedLocation;
            }

            if (loc == null)
            {
                loc = WeatherService.BuiltInCities()[0];
                _statusMessage = "Location unavailable — click city to set";
            }

            await LoadWeatherForLocationAsync(loc, true);
        }

        private async Task LoadWeatherForLocationAsync(GeoLocation loc, bool updateAudio)
        {
            if (loc == null) return;
            _previewLabel = null;
            _liveWeatherBackup = null;
            _isLoading = true;
            _statusMessage = "Updating forecast...";
            Invalidate();

            try
            {
                var data = await _weatherService.FetchWeatherAsync(loc);
                _weather = data;
                _statusMessage = null;
                _settings.SelectedLocation = loc;
                SettingsStore.Save(_settings);

                _renderer.ApplyWeather(data, false);
                _sound.ApplyWeather(data);
            }
            catch
            {
                _weather = WeatherService.CreateOfflineDemoWeather(loc);
                _renderer.ApplyWeather(_weather, false);
                _sound.ApplyWeather(_weather);
                _statusMessage = "Offline preview — click refresh when online";
            }
            finally
            {
                _isLoading = false;
                Invalidate();
            }
        }

        private async Task DetectAndLoadMyLocationAsync()
        {
            HideSearchOverlay();
            _settings.AutoLocation = true;
            _isLoading = true;
            _statusMessage = "Detecting current location...";
            Invalidate();

            var loc = await _weatherService.DetectCurrentLocationAsync();
            if (loc != null)
            {
                await LoadWeatherForLocationAsync(loc, true);
            }
            else
            {
                _isLoading = false;
                _statusMessage = "Could not detect location — search manually";
                Invalidate();
            }
        }

        public void ApplyPreviewScene(string label, WeatherSceneKind kind, float solarElevation, bool triggerLightning = false, float aurora = 0f, float heatHaze = 0f, float? azimuth = null, double? windOverrideKmh = null, double? tempOverrideC = null)
        {
            if (_previewLabel == null && _weather != null)
                _liveWeatherBackup = _weather;

            _previewLabel = label;
            var loc = _weather != null ? _weather.Location : WeatherService.BuiltInCities()[0];
            var demo = WeatherService.CreateOfflineDemoWeather(loc, kind);
            demo.IsDay = solarElevation > -0.02f;
            if (windOverrideKmh.HasValue) { demo.WindSpeedKmh = windOverrideKmh.Value; demo.WindGustsKmh = windOverrideKmh.Value * 1.4; }
            if (tempOverrideC.HasValue)
            {
                double delta = tempOverrideC.Value - demo.TemperatureC;
                demo.TemperatureC = tempOverrideC.Value;
                demo.FeelsLikeC = tempOverrideC.Value;
                foreach (var hr in demo.Hourly) hr.TempC += delta;
                foreach (var dy in demo.Daily) { dy.MaxTempC += delta; dy.MinTempC += delta; }
            }
            if (demo.Hourly.Count > 0)
            {
                demo.Hourly[0].IsDay = demo.IsDay;
                demo.Hourly[0].TempC = demo.TemperatureC;
            }
            demo.IsOfflineFallback = false;
            _weather = demo;
            _statusMessage = null;
            _renderer.ApplyWeather(demo, true, solarElevation, aurora, heatHaze, azimuth);
            _sound.ApplyWeather(demo);
            if (triggerLightning)
                _renderer.ForceLightningForPreview();
            Invalidate();
        }

        private void ExitPreviewScene()
        {
            _previewLabel = null;
            if (_liveWeatherBackup != null)
            {
                _weather = _liveWeatherBackup;
                _liveWeatherBackup = null;
                _renderer.ApplyWeather(_weather, false);
                _sound.ApplyWeather(_weather);
            }
            Invalidate();
        }

        public Bitmap RenderSnapshotToBitmap(int width, int height)
        {
            var bmp = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            _renderer.Update(0.05f);
            using (var g = Graphics.FromImage(bmp))
                PaintSceneAndUi(g, width, height);
            return bmp;
        }

        private void OnFrameTick(object sender, EventArgs e)
        {
            double now = _clock.Elapsed.TotalSeconds;
            float dt = (float)(now - _lastFrameSec);
            _lastFrameSec = now;
            if (dt <= 0f || dt > 0.1f) dt = 0.016f;

            _renderer.Update(dt);
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            PaintSceneAndUi(e.Graphics, ClientSize.Width, ClientSize.Height);
        }

        private void PaintSceneAndUi(Graphics g, int w, int h)
        {
            if (w < 100 || h < 100) return;

            _renderer.Render(g, w, h);

            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            bool compact = w < 780;
            float padX = compact ? 24f : 42f;
            float topY = 18f;

            DrawTopBar(g, w, padX, topY, compact);

            if (_weather == null) return;

            float heroTop = compact ? 74f : 86f;
            DrawHeroSection(g, w, padX, heroTop, compact);

            float bottomMargin = 22f;
            float detailsHeight = compact ? 214f : 226f;
            float hourlyHeight = 142f;
            float lowerTop = Math.Max(heroTop + 158f, h - bottomMargin - detailsHeight - hourlyHeight - 18f);

            float fadeStart = Math.Max(0, lowerTop - 58f);
            using (var veil = new LinearGradientBrush(
                new RectangleF(0, fadeStart, w, h - fadeStart + 2),
                Color.FromArgb(0, 8, 14, 24),
                Color.FromArgb(128, 8, 14, 24),
                LinearGradientMode.Vertical))
            {
                g.FillRectangle(veil, 0, fadeStart, w, h - fadeStart + 2);
            }

            _rcHourlyStrip = new RectangleF(padX, lowerTop, w - padX * 2, hourlyHeight);
            DrawHourlyForecast(g, _rcHourlyStrip);

            float splitTop = lowerTop + hourlyHeight + 18f;
            float splitH = Math.Max(160f, h - splitTop - bottomMargin);

            if (compact)
            {
                DrawDailyForecast(g, new RectangleF(padX, splitTop, w - padX * 2, splitH));
            }
            else
            {
                float colGap = 44f;
                float leftW = (w - padX * 2 - colGap) * 0.52f;
                float rightW = (w - padX * 2 - colGap) - leftW;
                DrawDailyForecast(g, new RectangleF(padX, splitTop, leftW, splitH));
                DrawAtmosphericDetails(g, new RectangleF(padX + leftW + colGap, splitTop, rightW, splitH));
            }

            // 5. Translucent Rounded Search Dropdown (rendered on top of everything when search is active)
            if (_searchActive)
            {
                DrawSearchDropdown(g, w, h);
            }
            else
            {
                _rcSearchDropdown = RectangleF.Empty;
            }
        }

        private void DrawTopBar(Graphics g, int w, float padX, float topY, bool compact)
        {
            string locName = _weather != null && _weather.Location != null ? _weather.Location.DisplayName : "Select Location";
            SizeF locSz = g.MeasureString(locName, _fCity);
            float locX = padX;
            _rcLocationBtn = new RectangleF(locX - 6, topY - 2, locSz.Width + 42, 34);

            bool hovLoc = _rcLocationBtn.Contains(_mousePos);
            if (hovLoc) FillRoundedRect(g, _rcLocationBtn, 8, Color.FromArgb(30, 255, 255, 255));

            WeatherIcons.DrawPinIcon(g, locX, topY + 7, 15, Color.FromArgb(225, 255, 255, 255));
            DrawTextGlow(g, locName, _fCity, locX + 20, topY + 1, Color.FromArgb(245, 255, 255, 255));

            float chevX = locX + 22 + locSz.Width;
            float chevY = topY + 14;
            using (var pen = new Pen(Color.FromArgb(165, 255, 255, 255), 1.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(pen, chevX, chevY, chevX + 4, chevY + 4);
                g.DrawLine(pen, chevX + 4, chevY + 4, chevX + 8, chevY);
            }

            float btnX = _rcLocationBtn.Right + 8;
            _rcLocateBtn = new RectangleF(btnX, topY + 2, 28, 28);
            if (_rcLocateBtn.Contains(_mousePos)) FillRoundedRect(g, _rcLocateBtn, 6, Color.FromArgb(32, 255, 255, 255));
            WeatherIcons.DrawLocateIcon(g, _rcLocateBtn.X + 6, _rcLocateBtn.Y + 6, 16, Color.FromArgb(200, 255, 255, 255));

            _rcRefreshBtn = new RectangleF(_rcLocateBtn.Right + 4, topY + 2, 28, 28);
            if (_rcRefreshBtn.Contains(_mousePos)) FillRoundedRect(g, _rcRefreshBtn, 6, Color.FromArgb(32, 255, 255, 255));
            var rfState = g.Save();
            if (_isLoading)
            {
                float rcx = _rcRefreshBtn.X + 14;
                float rcy = _rcRefreshBtn.Y + 14;
                g.TranslateTransform(rcx, rcy);
                g.RotateTransform((float)(_clock.Elapsed.TotalSeconds * 260.0 % 360.0));
                g.TranslateTransform(-rcx, -rcy);
            }
            DrawRefreshGlyph(g, _rcRefreshBtn.X + 7, _rcRefreshBtn.Y + 7, 14, Color.FromArgb(_isLoading ? 255 : 200, 255, 255, 255));
            g.Restore(rfState);

            float rightCursor = w - 16;
            _rcCloseBtn = new RectangleF(rightCursor - 28, topY + 1, 28, 28); rightCursor -= 30;
            _rcMaxBtn = new RectangleF(rightCursor - 28, topY + 1, 28, 28); rightCursor -= 30;
            _rcMinBtn = new RectangleF(rightCursor - 28, topY + 1, 28, 28); rightCursor -= 38;

            DrawWinControlBtn(g, _rcCloseBtn, 2);
            DrawWinControlBtn(g, _rcMaxBtn, 1);
            DrawWinControlBtn(g, _rcMinBtn, 0);

            _rcMenuBtn = new RectangleF(rightCursor - 28, topY + 1, 28, 28); rightCursor -= 34;
            if (_rcMenuBtn.Contains(_mousePos)) FillRoundedRect(g, _rcMenuBtn, 6, Color.FromArgb(32, 255, 255, 255));
            using (var br = new SolidBrush(Color.FromArgb(215, 255, 255, 255)))
            {
                for (int i = -1; i <= 1; i++)
                    g.FillEllipse(br, _rcMenuBtn.X + 12.5f + i * 5f, _rcMenuBtn.Y + 12.5f, 3f, 3f);
            }

            string unitStr = _settings.UseFahrenheit ? "°F" : "°C";
            _rcUnitBtn = new RectangleF(rightCursor - 30, topY + 1, 30, 28); rightCursor -= 40;
            if (_rcUnitBtn.Contains(_mousePos)) FillRoundedRect(g, _rcUnitBtn, 6, Color.FromArgb(32, 255, 255, 255));
            DrawTextCentered(g, unitStr, _fBody, _rcUnitBtn, Color.FromArgb(220, 255, 255, 255));

            float volW = compact ? 46f : 60f;
            _rcVolumeSlider = new RectangleF(rightCursor - volW, topY + 5, volW, 20); rightCursor -= (volW + 10);
            _rcSoundPlayBtn = new RectangleF(rightCursor - 24, topY + 2, 24, 26); rightCursor -= 28;

            string soundLabel = compact ? "" : _sound.SoundscapeLabel;
            if (!compact)
            {
                SizeF trSz = g.MeasureString(soundLabel, _fSmall);
                _rcSoundLabel = new RectangleF(rightCursor - trSz.Width - 20, topY + 3, trSz.Width + 18, 24);
                if (_rcSoundLabel.Contains(_mousePos))
                    FillRoundedRect(g, _rcSoundLabel, 6, Color.FromArgb(24, 255, 255, 255));

                float eqX = _rcSoundLabel.X + 4;
                float eqBaseY = topY + 20;
                double t = _clock.Elapsed.TotalSeconds;
                using (var eqPen = new Pen(Color.FromArgb(_sound.IsPlaying ? 215 : 115, 255, 255, 255), 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    for (int i = 0; i < 3; i++)
                    {
                        float barH = _sound.IsPlaying ? (3.0f + 5.0f * (float)(0.5 + 0.5 * Math.Sin(t * (2.6 + i * 1.1) + i * 1.4))) : 3f;
                        g.DrawLine(eqPen, eqX + i * 3.8f, eqBaseY, eqX + i * 3.8f, eqBaseY - barH);
                    }
                }
                DrawTextGlow(g, soundLabel, _fSmall, eqX + 14, topY + 7, Color.FromArgb(_sound.IsPlaying ? 220 : 140, 255, 255, 255));
            }
            else
            {
                _rcSoundLabel = RectangleF.Empty;
            }

            if (_rcSoundPlayBtn.Contains(_mousePos)) FillRoundedRect(g, _rcSoundPlayBtn, 6, Color.FromArgb(30, 255, 255, 255));
            DrawSpeakerGlyph(g, _rcSoundPlayBtn.X + 5, _rcSoundPlayBtn.Y + 6, 14, _sound.IsPlaying, Color.FromArgb(225, 255, 255, 255));

            float slY = _rcVolumeSlider.Y + _rcVolumeSlider.Height * 0.5f;
            using (var trackPen = new Pen(Color.FromArgb(75, 255, 255, 255), 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var fillPen = new Pen(Color.FromArgb(225, 255, 255, 255), 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(trackPen, _rcVolumeSlider.Left, slY, _rcVolumeSlider.Right, slY);
                float fillX = _rcVolumeSlider.Left + _rcVolumeSlider.Width * _sound.Volume;
                g.DrawLine(fillPen, _rcVolumeSlider.Left, slY, fillX, slY);
                using (var dotBr = new SolidBrush(Color.FromArgb(245, 255, 255, 255)))
                    g.FillEllipse(dotBr, fillX - 3.5f, slY - 3.5f, 7f, 7f);
            }

            // Centered rounded "Search a place..." direct-input pill bar
            float leftBound = _rcRefreshBtn.Right + 14f;
            float rightBound = (_rcSoundLabel.IsEmpty ? _rcSoundPlayBtn.Left : _rcSoundLabel.Left) - 14f;
            float availW = rightBound - leftBound;
            if (availW >= 150f)
            {
                float pillW = Math.Min(_searchActive ? 310f : 280f, Math.Max(150f, availW));
                float idealX = (w - pillW) * 0.5f;
                float pillX = Math.Max(leftBound, Math.Min(rightBound - pillW, idealX));
                _rcSearchBar = new RectangleF(pillX, topY, pillW, 30f);

                bool hovSearch = _rcSearchBar.Contains(_mousePos) || _searchActive;
                FillRoundedRect(g, _rcSearchBar, 15f,
                    _searchActive ? Color.FromArgb(175, 14, 22, 36) : Color.FromArgb(hovSearch ? 46 : 28, 255, 255, 255));
                using (var bPen = new Pen(Color.FromArgb(_searchActive ? 135 : (hovSearch ? 105 : 62), 255, 255, 255), 1f))
                using (var bPath = RoundedPath(_rcSearchBar, 15f))
                    g.DrawPath(bPen, bPath);

                DrawSearchGlyph(g, _rcSearchBar.X + 12f, _rcSearchBar.Y + 8.5f, 12.5f, Color.FromArgb(hovSearch ? 235 : 180, 255, 255, 255));

                float textLeft = _rcSearchBar.X + 31f;
                float textMaxW = _rcSearchBar.Width - (_searchQuery.Length > 0 ? 58f : 42f);
                var oldClip = g.Clip;
                g.SetClip(new RectangleF(textLeft, _rcSearchBar.Y + 2f, Math.Max(10f, textMaxW), _rcSearchBar.Height - 4f));

                if (string.IsNullOrEmpty(_searchQuery))
                {
                    DrawTextGlow(g, "Search a place...", _fSmall, textLeft, _rcSearchBar.Y + 6.5f,
                        Color.FromArgb(_searchActive ? 145 : (hovSearch ? 230 : 175), 255, 255, 255));
                    if (_searchActive && ((int)(_clock.Elapsed.TotalSeconds * 2.0) % 2 == 0))
                    {
                        using (var cPen = new Pen(Color.FromArgb(235, 255, 255, 255), 1.3f))
                            g.DrawLine(cPen, textLeft + 1f, _rcSearchBar.Y + 7f, textLeft + 1f, _rcSearchBar.Bottom - 7f);
                    }
                }
                else
                {
                    SizeF qSz = g.MeasureString(_searchQuery, _fSmall, 1000, StringFormat.GenericTypographic);
                    float offsetX = qSz.Width > textMaxW - 6f ? (textMaxW - 6f - qSz.Width) : 0f;
                    using (var fgBr = new SolidBrush(Color.FromArgb(250, 255, 255, 255)))
                        g.DrawString(_searchQuery, _fSmall, fgBr, textLeft + offsetX, _rcSearchBar.Y + 6.5f, StringFormat.GenericTypographic);

                    if (_searchActive && ((int)(_clock.Elapsed.TotalSeconds * 2.0) % 2 == 0))
                    {
                        float caretX = textLeft + offsetX + qSz.Width + 1.5f;
                        using (var cPen = new Pen(Color.FromArgb(245, 255, 255, 255), 1.3f))
                            g.DrawLine(cPen, caretX, _rcSearchBar.Y + 7f, caretX, _rcSearchBar.Bottom - 7f);
                    }
                }
                g.Clip = oldClip;

                // Subtle inline clear (×) button when query is non-empty
                if (_searchActive && _searchQuery.Length > 0)
                {
                    _rcSearchClearBtn = new RectangleF(_rcSearchBar.Right - 24f, _rcSearchBar.Y + 4f, 20f, 22f);
                    float cx = _rcSearchClearBtn.X + _rcSearchClearBtn.Width * 0.5f;
                    float cy = _rcSearchClearBtn.Y + _rcSearchClearBtn.Height * 0.5f;
                    using (var xPen = new Pen(Color.FromArgb(_rcSearchClearBtn.Contains(_mousePos) ? 245 : 165, 255, 255, 255), 1.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawLine(xPen, cx - 3.5f, cy - 3.5f, cx + 3.5f, cy + 3.5f);
                        g.DrawLine(xPen, cx + 3.5f, cy - 3.5f, cx - 3.5f, cy + 3.5f);
                    }
                }
                else
                {
                    _rcSearchClearBtn = RectangleF.Empty;
                }
            }
            else
            {
                _rcSearchBar = RectangleF.Empty;
                _rcSearchClearBtn = RectangleF.Empty;
            }
        }

        private void DrawSearchDropdown(Graphics g, int w, int h)
        {
            float dropW = !_rcSearchBar.IsEmpty ? Math.Max(310f, _rcSearchBar.Width) : 310f;
            float dropX = !_rcSearchBar.IsEmpty
                ? Math.Max(16f, Math.Min(w - dropW - 16f, _rcSearchBar.X + (_rcSearchBar.Width - dropW) * 0.5f))
                : Math.Max(16f, _rcLocationBtn.X);
            float dropY = !_rcSearchBar.IsEmpty ? _rcSearchBar.Bottom + 8f : _rcLocationBtn.Bottom + 8f;

            int visibleCount = Math.Min(8, _searchLabels.Count);
            float rowH = 34f;
            float headerH = 26f;
            float pad = 8f;
            float dropH = headerH + Math.Max(1, visibleCount) * rowH + pad * 2f;
            _rcSearchDropdown = new RectangleF(dropX, dropY, dropW, dropH);

            // Soft drop shadow
            FillRoundedRect(g, new RectangleF(dropX + 2f, dropY + 5f, dropW, dropH), 14f, Color.FromArgb(85, 4, 8, 16));
            // Slightly opaque translucent rounded glass card
            FillRoundedRect(g, _rcSearchDropdown, 14f, Color.FromArgb(204, 14, 22, 36));
            using (var borderPen = new Pen(Color.FromArgb(68, 255, 255, 255), 1f))
            using (var borderPath = RoundedPath(_rcSearchDropdown, 14f))
                g.DrawPath(borderPen, borderPath);

            // Status / section whisper
            using (var hdrBr = new SolidBrush(Color.FromArgb(150, 210, 225, 245)))
                g.DrawString(_searchStatus, _fTiny, hdrBr, dropX + 16f, dropY + 10f);

            if (visibleCount == 0)
            {
                using (var emptyBr = new SolidBrush(Color.FromArgb(165, 220, 232, 246)))
                    g.DrawString("No matching places found", _fSmall, emptyBr, dropX + 16f, dropY + headerH + 10f);
                return;
            }

            for (int i = 0; i < visibleCount; i++)
            {
                RectangleF rowRc = new RectangleF(dropX + pad, dropY + headerH + pad * 0.5f + i * rowH, dropW - pad * 2f, rowH - 2f);
                bool active = (i == _searchHoverIndex) || (_searchHoverIndex < 0 && i == _searchSelectedIndex);
                if (active)
                {
                    FillRoundedRect(g, rowRc, 9f, Color.FromArgb(46, 255, 255, 255));
                }

                string mainTxt = _searchLabels[i];
                string subTxt = i < _searchSubLabels.Count ? _searchSubLabels[i] : "";
                float textX = rowRc.X + 10f;

                if (i == 0 && _searchItems.Count > 0 && _searchItems[0] == null)
                {
                    WeatherIcons.DrawLocateIcon(g, rowRc.X + 8f, rowRc.Y + 9f, 14f, Color.FromArgb(220, 150, 216, 255));
                    textX = rowRc.X + 28f;
                }

                using (var fgBr = new SolidBrush(Color.FromArgb(active ? 252 : 228, 255, 255, 255)))
                    g.DrawString(mainTxt, _fSmall, fgBr, textX, rowRc.Y + 8f);

                if (!string.IsNullOrEmpty(subTxt))
                {
                    SizeF subSz = g.MeasureString(subTxt, _fTiny);
                    using (var subBr = new SolidBrush(Color.FromArgb(145, 215, 228, 245)))
                        g.DrawString(subTxt, _fTiny, subBr, rowRc.Right - subSz.Width - 8f, rowRc.Y + 9.5f);
                }
            }
        }

        private void DrawHeroSection(Graphics g, int w, float padX, float topY, bool compact)
        {
            DateTime locNow = _weather.LocationLocalNow;
            string timeLine = locNow.ToString("dddd, MMM d  ·  h:mm tt");
            if (!string.IsNullOrWhiteSpace(_weather.TimezoneAbbreviation) && _weather.TimezoneAbbreviation != "LOCAL")
                timeLine += " " + _weather.TimezoneAbbreviation;
            DrawTextGlow(g, timeLine, _fSmall, padX + 2, topY - 18, Color.FromArgb(185, 255, 255, 255));

            string tempStr = FormatTemp(_weather.TemperatureC) + "°";
            DrawTextGlow(g, tempStr, _fHeroTemp, padX - 8, topY - 4, Color.FromArgb(250, 255, 255, 255), 1.6f);
            SizeF tempSz = g.MeasureString(tempStr, _fHeroTemp);

            float infoX = compact ? padX + 2 : padX + tempSz.Width + 10;
            float infoY = compact ? topY + tempSz.Height - 10 : topY + 26;

            DrawTextGlow(g, _weather.ConditionLabel, _fCondition, infoX, infoY, Color.FromArgb(242, 255, 255, 255));

            string hiLo = _weather.Daily.Count > 0
                ? string.Format("H {0}°   L {1}°   ·   Feels like {2}°",
                    FormatTemp(_weather.Daily[0].MaxTempC),
                    FormatTemp(_weather.Daily[0].MinTempC),
                    FormatTemp(_weather.FeelsLikeC))
                : string.Format("Feels like {0}°", FormatTemp(_weather.FeelsLikeC));
            DrawTextGlow(g, hiLo, _fSub, infoX + 1, infoY + 34, Color.FromArgb(205, 255, 255, 255));

            _rcPreviewClearBtn = RectangleF.Empty;
            if (!string.IsNullOrEmpty(_previewLabel))
            {
                string tag = "Preview: " + _previewLabel + "   ·   Return to Live";
                SizeF sz = g.MeasureString(tag, _fSmall);
                _rcPreviewClearBtn = new RectangleF(infoX, infoY + 62, sz.Width + 18, 24);
                FillRoundedRect(g, _rcPreviewClearBtn, 12, Color.FromArgb(_rcPreviewClearBtn.Contains(_mousePos) ? 62 : 38, 255, 255, 255));
                DrawTextGlow(g, tag, _fSmall, infoX + 9, infoY + 66, Color.FromArgb(240, 255, 255, 255));
            }
            else if (!string.IsNullOrEmpty(_statusMessage))
            {
                DrawTextGlow(g, _statusMessage, _fSmall, infoX + 1, infoY + 62, Color.FromArgb(175, 255, 255, 255));
            }
        }

        private void DrawHourlyForecast(Graphics g, RectangleF area)
        {
            using (var linePen = new Pen(Color.FromArgb(42, 255, 255, 255), 1f))
                g.DrawLine(linePen, area.Left, area.Top, area.Right, area.Top);

            DrawTextGlow(g, "HOURLY FORECAST", _fSectionHdr, area.Left, area.Top + 10, Color.FromArgb(165, 255, 255, 255));

            if (_weather.Hourly == null || _weather.Hourly.Count == 0) return;

            int count = _weather.Hourly.Count;
            int visibleCols = Math.Max(6, Math.Min(count, (int)Math.Floor(area.Width / 76f)));
            float colW = area.Width / visibleCols;
            float totalW = count * colW;
            _hourlyMaxScroll = Math.Max(0f, totalW - area.Width);
            _hourlyScrollX = Math.Max(0f, Math.Min(_hourlyMaxScroll, _hourlyScrollX));

            if (_hourlyMaxScroll > 4f)
            {
                string scrollHint = _hourlyScrollX < 4f ? "Scroll →" : (_hourlyScrollX > _hourlyMaxScroll - 4f ? "← Scroll" : "← Scroll →");
                DrawTextRight(g, scrollHint, _fTiny, area.Right, area.Top + 10, Color.FromArgb(135, 255, 255, 255));
            }

            double minT = _weather.Hourly.Min(x => x.TempC);
            double maxT = _weather.Hourly.Max(x => x.TempC);
            double spanT = Math.Max(2.0, maxT - minT);

            var oldClip = g.Clip;
            g.SetClip(new RectangleF(area.Left, area.Top + 26, area.Width, area.Height - 22));

            float curveTop = area.Top + 92f;
            float curveH = 20f;
            var pts = new PointF[count];

            for (int i = 0; i < count; i++)
            {
                var hItem = _weather.Hourly[i];
                float cx = area.Left + i * colW + colW * 0.5f - _hourlyScrollX;
                float norm = (float)((hItem.TempC - minT) / spanT);
                pts[i] = new PointF(cx, curveTop + curveH * (1f - norm));
            }

            if (pts.Length >= 2)
            {
                using (var curvePen = new Pen(Color.FromArgb(88, 255, 255, 255), 1.4f))
                    g.DrawCurve(curvePen, pts, 0.35f);
            }

            for (int i = 0; i < count; i++)
            {
                var hItem = _weather.Hourly[i];
                float cx = pts[i].X;
                if (cx < area.Left - colW || cx > area.Right + colW) continue;

                string lbl = i == 0 ? "Now" : hItem.LocalTime.ToString("h tt");
                DrawTextCentered(g, lbl, i == 0 ? _fBodyBold : _fSmall, new RectangleF(cx - 34, area.Top + 28, 68, 18),
                    Color.FromArgb(i == 0 ? 245 : 192, 255, 255, 255));

                WeatherIcons.DrawWeatherGlyph(g, hItem.WeatherCode, hItem.IsDay, new RectangleF(cx - 11, area.Top + 48, 22, 22), 0.92f);

                if (hItem.PrecipProbability >= 15)
                {
                    DrawTextCentered(g, hItem.PrecipProbability + "%", _fTiny, new RectangleF(cx - 24, area.Top + 72, 48, 14),
                        Color.FromArgb(228, 152, 218, 255));
                }

                using (var dotBr = new SolidBrush(Color.FromArgb(i == 0 ? 248 : 180, 255, 255, 255)))
                    g.FillEllipse(dotBr, pts[i].X - 2.3f, pts[i].Y - 2.3f, 4.6f, 4.6f);

                string tStr = FormatTemp(hItem.TempC) + "°";
                DrawTextCentered(g, tStr, i == 0 ? _fBodyBold : _fBody, new RectangleF(cx - 28, area.Top + 118, 56, 20),
                    Color.FromArgb(i == 0 ? 250 : 228, 255, 255, 255));
            }

            g.Clip = oldClip;
        }

        private void DrawDailyForecast(Graphics g, RectangleF area)
        {
            using (var linePen = new Pen(Color.FromArgb(42, 255, 255, 255), 1f))
                g.DrawLine(linePen, area.Left, area.Top, area.Right, area.Top);

            DrawTextGlow(g, "7-DAY FORECAST", _fSectionHdr, area.Left, area.Top + 10, Color.FromArgb(165, 255, 255, 255));

            if (_weather.Daily == null || _weather.Daily.Count == 0) return;

            int rows = Math.Min(7, _weather.Daily.Count);
            double weekMin = _weather.Daily.Min(d => d.MinTempC);
            double weekMax = _weather.Daily.Max(d => d.MaxTempC);
            double weekSpan = Math.Max(2.0, weekMax - weekMin);

            float rowTop = area.Top + 32f;
            float rowH = Math.Min(30f, (area.Height - 34f) / rows);

            for (int i = 0; i < rows; i++)
            {
                var d = _weather.Daily[i];
                float y = rowTop + i * rowH;

                if (i > 0)
                {
                    using (var sep = new Pen(Color.FromArgb(20, 255, 255, 255), 1f))
                        g.DrawLine(sep, area.Left, y, area.Right, y);
                }

                string dayStr = i == 0 ? "Today" : d.Date.ToString("ddd");
                DrawTextGlow(g, dayStr, i == 0 ? _fBodyBold : _fBody, area.Left, y + (rowH - 18) * 0.5f,
                    Color.FromArgb(i == 0 ? 250 : 222, 255, 255, 255));

                float iconX = area.Left + 68f;
                WeatherIcons.DrawWeatherGlyph(g, d.WeatherCode, true, new RectangleF(iconX, y + (rowH - 20) * 0.5f, 20, 20), 0.90f);

                if (d.PrecipProbabilityMax >= 20)
                {
                    DrawTextGlow(g, d.PrecipProbabilityMax + "%", _fTiny, iconX + 24, y + (rowH - 13) * 0.5f,
                        Color.FromArgb(220, 150, 214, 255));
                }

                float loLabelX = area.Right - 178f;
                float barX = area.Right - 138f;
                float barW = 94f;
                float hiLabelX = area.Right - 36f;

                DrawTextRight(g, FormatTemp(d.MinTempC) + "°", _fBody, loLabelX + 32f, y + (rowH - 18) * 0.5f,
                    Color.FromArgb(165, 255, 255, 255));

                float barY = y + rowH * 0.5f - 2f;
                FillRoundedRect(g, new RectangleF(barX, barY, barW, 4f), 2f, Color.FromArgb(44, 255, 255, 255));

                float f0 = (float)((d.MinTempC - weekMin) / weekSpan);
                float f1 = (float)((d.MaxTempC - weekMin) / weekSpan);
                float segX = barX + f0 * barW;
                float segW = Math.Max(6f, (f1 - f0) * barW);

                using (var grad = new LinearGradientBrush(new PointF(barX, barY), new PointF(barX + barW, barY),
                    Color.FromArgb(225, 130, 206, 255), Color.FromArgb(235, 255, 198, 118)))
                using (var path = RoundedPath(new RectangleF(segX, barY, segW, 4f), 2f))
                {
                    g.FillPath(grad, path);
                }

                if (i == 0)
                {
                    float curF = (float)Math.Max(0, Math.Min(1, (_weather.TemperatureC - weekMin) / weekSpan));
                    float dotX = barX + curF * barW;
                    using (var dotBr = new SolidBrush(Color.White))
                        g.FillEllipse(dotBr, dotX - 3.2f, barY - 1.2f, 6.4f, 6.4f);
                }

                DrawTextRight(g, FormatTemp(d.MaxTempC) + "°", i == 0 ? _fBodyBold : _fBody, hiLabelX + 34f, y + (rowH - 18) * 0.5f,
                    Color.FromArgb(245, 255, 255, 255));
            }
        }

        private void DrawAtmosphericDetails(Graphics g, RectangleF area)
        {
            using (var linePen = new Pen(Color.FromArgb(42, 255, 255, 255), 1f))
                g.DrawLine(linePen, area.Left, area.Top, area.Right, area.Top);

            DrawTextGlow(g, "CONDITIONS", _fSectionHdr, area.Left, area.Top + 10, Color.FromArgb(165, 255, 255, 255));

            float gridTop = area.Top + 34f;
            float cellW = (area.Width - 24f) * 0.5f;
            float cellH = Math.Min(64f, (area.Height - 36f) / 3f);

            string windVal = _settings.UseFahrenheit
                ? Math.Round(_weather.WindSpeedKmh * 0.621371) + " mph"
                : Math.Round(_weather.WindSpeedKmh) + " km/h";
            string windSub = WeatherCodeHelper.WindDirectionCompass(_weather.WindDirectionDeg) + " · Gusts " +
                (_settings.UseFahrenheit ? Math.Round(_weather.WindGustsKmh * 0.621371) + " mph" : Math.Round(_weather.WindGustsKmh) + " km/h");
            DrawMetricCell(g, area.Left, gridTop, cellW, cellH, "WIND", windVal, windSub, true);

            DrawMetricCell(g, area.Left + cellW + 24f, gridTop, cellW, cellH, "HUMIDITY",
                _weather.HumidityPercent + "%", "Dew point " + FormatTemp(_weather.DewPointC) + "°", false);

            float r2Y = gridTop + cellH;
            DrawMetricCell(g, area.Left, r2Y, cellW, cellH, "UV INDEX",
                Math.Round(_weather.UvIndex, 1).ToString("0.#"), WeatherCodeHelper.UvDescription(_weather.UvIndex), false);

            string pressVal = _settings.UseFahrenheit
                ? (_weather.PressureHpa * 0.02953).ToString("0.00") + " inHg"
                : Math.Round(_weather.PressureHpa) + " hPa";
            string pressSub = _weather.PressureHpa > 1018 ? "High pressure" : (_weather.PressureHpa < 1008 ? "Low pressure" : "Steady");
            DrawMetricCell(g, area.Left + cellW + 24f, r2Y, cellW, cellH, "PRESSURE", pressVal, pressSub, false);

            float r3Y = gridTop + cellH * 2f;
            string visVal = _settings.UseFahrenheit
                ? Math.Min(15, Math.Round(_weather.VisibilityMeters / 1609.34, 1)).ToString("0.#") + " mi"
                : Math.Min(25, Math.Round(_weather.VisibilityMeters / 1000.0, 1)).ToString("0.#") + " km";
            string visSub = _weather.VisibilityMeters >= 10000 ? "Clear view" : (_weather.VisibilityMeters >= 4000 ? "Light haze" : "Reduced");
            DrawMetricCell(g, area.Left, r3Y, cellW, cellH, "VISIBILITY", visVal, visSub, false);

            float sx = area.Left + cellW + 24f;
            string sr = _weather.Sunrise != default(DateTime) ? _weather.Sunrise.ToString("h:mm tt") : "6:45 AM";
            string ss = _weather.Sunset != default(DateTime) ? _weather.Sunset.ToString("h:mm tt") : "5:30 PM";
            bool beforeSunset = _weather.LocationLocalNow.TimeOfDay < _weather.Sunset.TimeOfDay && _weather.LocationLocalNow.TimeOfDay >= _weather.Sunrise.TimeOfDay;
            DrawMetricCell(g, sx, r3Y, cellW, cellH, beforeSunset ? "SUNSET" : "SUNRISE",
                beforeSunset ? ss : sr, beforeSunset ? "Sunrise " + sr : "Sunset " + ss, false);
        }

        private void DrawMetricCell(Graphics g, float x, float y, float w, float h, string label, string val, string sub, bool showWindArrow)
        {
            DrawTextGlow(g, label, _fTiny, x, y, Color.FromArgb(148, 255, 255, 255));
            DrawTextGlow(g, val, _fMetricVal, x - 1, y + 13, Color.FromArgb(245, 255, 255, 255));
            if (showWindArrow)
            {
                SizeF vsz = g.MeasureString(val, _fMetricVal);
                WeatherIcons.DrawCompassArrow(g, x + vsz.Width + 10, y + 29, 13, _weather.WindDirectionDeg, Color.FromArgb(215, 255, 255, 255));
            }
            DrawTextGlow(g, sub, _fTiny, x, y + 44, Color.FromArgb(172, 255, 255, 255));
        }

        private void DrawWinControlBtn(Graphics g, RectangleF rc, int kind)
        {
            bool hov = rc.Contains(_mousePos);
            if (hov)
            {
                Color bg = kind == 2 ? Color.FromArgb(185, 215, 45, 55) : Color.FromArgb(38, 255, 255, 255);
                FillRoundedRect(g, rc, 6, bg);
            }
            float cx = rc.X + rc.Width * 0.5f;
            float cy = rc.Y + rc.Height * 0.5f;
            using (var pen = new Pen(Color.FromArgb(hov ? 255 : 195, 255, 255, 255), 1.25f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (kind == 0)
                    g.DrawLine(pen, cx - 5, cy + 1, cx + 5, cy + 1);
                else if (kind == 1)
                    g.DrawRectangle(pen, cx - 4.5f, cy - 4.5f, 9f, 9f);
                else
                {
                    g.DrawLine(pen, cx - 4.5f, cy - 4.5f, cx + 4.5f, cy + 4.5f);
                    g.DrawLine(pen, cx + 4.5f, cy - 4.5f, cx - 4.5f, cy + 4.5f);
                }
            }
        }

        private static void DrawRefreshGlyph(Graphics g, float x, float y, float s, Color c)
        {
            using (var pen = new Pen(c, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawArc(pen, x, y, s, s, -55, 290);
                g.DrawLine(pen, x + s * 0.72f, y + s * 0.06f, x + s * 0.94f, y + s * 0.24f);
                g.DrawLine(pen, x + s * 0.94f, y + s * 0.24f, x + s * 0.66f, y + s * 0.34f);
            }
        }

        private static void DrawSearchGlyph(Graphics g, float x, float y, float s, Color c)
        {
            using (var pen = new Pen(c, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                float r = s * 0.36f;
                g.DrawEllipse(pen, x, y, r * 2f, r * 2f);
                g.DrawLine(pen, x + r * 1.72f, y + r * 1.72f, x + s, y + s);
            }
        }

        private static void DrawSpeakerGlyph(Graphics g, float x, float y, float s, bool active, Color c)
        {
            using (var pen = new Pen(Color.FromArgb(active ? c.A : 135, c), 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                var body = new[]
                {
                    new PointF(x + s * 0.08f, y + s * 0.36f),
                    new PointF(x + s * 0.30f, y + s * 0.36f),
                    new PointF(x + s * 0.56f, y + s * 0.14f),
                    new PointF(x + s * 0.56f, y + s * 0.86f),
                    new PointF(x + s * 0.30f, y + s * 0.64f),
                    new PointF(x + s * 0.08f, y + s * 0.64f)
                };
                g.DrawPolygon(pen, body);
                if (active)
                {
                    g.DrawArc(pen, x + s * 0.52f, y + s * 0.26f, s * 0.30f, s * 0.48f, -55, 110);
                    g.DrawArc(pen, x + s * 0.60f, y + s * 0.12f, s * 0.42f, s * 0.76f, -55, 110);
                }
                else
                {
                    g.DrawLine(pen, x + s * 0.70f, y + s * 0.32f, x + s * 0.96f, y + s * 0.68f);
                    g.DrawLine(pen, x + s * 0.96f, y + s * 0.32f, x + s * 0.70f, y + s * 0.68f);
                }
            }
        }

        private void DrawTextGlow(Graphics g, string text, Font font, float x, float y, Color color, float shadowOffset = 1.1f)
        {
            if (string.IsNullOrEmpty(text)) return;
            int shAlpha = (int)(55 + _renderer.CurrentSkyLuminance * 85);
            using (var shBr = new SolidBrush(Color.FromArgb(Math.Min(150, shAlpha), 8, 14, 24)))
            using (var fgBr = new SolidBrush(color))
            {
                g.DrawString(text, font, shBr, x, y + shadowOffset);
                g.DrawString(text, font, fgBr, x, y);
            }
        }

        private void DrawTextCentered(Graphics g, string text, Font font, RectangleF rc, Color color)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                int shAlpha = (int)(50 + _renderer.CurrentSkyLuminance * 75);
                var shRc = new RectangleF(rc.X, rc.Y + 1f, rc.Width, rc.Height);
                using (var shBr = new SolidBrush(Color.FromArgb(Math.Min(140, shAlpha), 8, 14, 24)))
                using (var fgBr = new SolidBrush(color))
                {
                    g.DrawString(text, font, shBr, shRc, sf);
                    g.DrawString(text, font, fgBr, rc, sf);
                }
            }
        }

        private void DrawTextRight(Graphics g, string text, Font font, float rightX, float y, Color color)
        {
            SizeF sz = g.MeasureString(text, font);
            DrawTextGlow(g, text, font, rightX - sz.Width, y, color);
        }

        private static GraphicsPath RoundedPath(RectangleF rc, float r)
        {
            float d = r * 2f;
            var p = new GraphicsPath();
            p.AddArc(rc.X, rc.Y, d, d, 180, 90);
            p.AddArc(rc.Right - d, rc.Y, d, d, 270, 90);
            p.AddArc(rc.Right - d, rc.Bottom - d, d, d, 0, 90);
            p.AddArc(rc.X, rc.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static void FillRoundedRect(Graphics g, RectangleF rc, float r, Color c)
        {
            using (var p = RoundedPath(rc, r))
            using (var br = new SolidBrush(c))
                g.FillPath(br, p);
        }

        private string FormatTemp(double tempC)
        {
            double val = _settings.UseFahrenheit ? (tempC * 9.0 / 5.0 + 32.0) : tempC;
            return Math.Round(val).ToString("0");
        }

        public void ShowSearchForPreview(string query = "")
        {
            ShowSearchOverlay();
            if (!string.IsNullOrEmpty(query))
                _searchQuery = query;
            Invalidate();
        }

        private void ToggleSearchOverlay()
        {
            if (_searchActive) HideSearchOverlay();
            else ShowSearchOverlay();
        }

        private void ShowSearchOverlay()
        {
            _searchActive = true;
            _searchQuery = "";
            _searchHoverIndex = -1;
            ShowDefaultSearchItems();
            Invalidate();
        }

        private void HideSearchOverlay()
        {
            _searchActive = false;
            _searchQuery = "";
            _searchHoverIndex = -1;
            _searchDebounce.Stop();
            Invalidate();
        }

        private void ShowDefaultSearchItems()
        {
            _searchItems.Clear();
            _searchLabels.Clear();
            _searchSubLabels.Clear();
            _searchStatus = "SUGGESTED PLACES";

            _searchItems.Add(null);
            _searchLabels.Add("Use My Current Location");
            _searchSubLabels.Add("Auto");

            foreach (var saved in _settings.SavedLocations)
            {
                _searchItems.Add(saved);
                _searchLabels.Add("★  " + saved.DisplayName);
                _searchSubLabels.Add("Saved");
            }

            foreach (var city in WeatherService.BuiltInCities())
            {
                if (_settings.SavedLocations.Any(x => x.DisplayName == city.DisplayName)) continue;
                _searchItems.Add(city);
                _searchLabels.Add(city.DisplayName);
                _searchSubLabels.Add(city.CountryCode ?? "");
                if (_searchItems.Count >= 8) break;
            }

            _searchSelectedIndex = 0;
        }

        private async Task RunLocationSearchAsync(string query)
        {
            if (_searchCts != null) _searchCts.Cancel();
            _searchCts = new CancellationTokenSource();
            var ct = _searchCts.Token;

            _searchStatus = "SEARCHING...";
            Invalidate();

            var results = await _weatherService.SearchLocationsAsync(query, ct);
            if (ct.IsCancellationRequested || IsDisposed || !_searchActive) return;

            _searchItems.Clear();
            _searchLabels.Clear();
            _searchSubLabels.Clear();
            foreach (var loc in results)
            {
                _searchItems.Add(loc);
                _searchLabels.Add(loc.DisplayName);
                _searchSubLabels.Add(loc.Country ?? "");
            }
            _searchStatus = results.Count > 0 ? "RESULTS" : "NO RESULTS";
            _searchSelectedIndex = 0;
            _searchHoverIndex = -1;
            Invalidate();
        }

        private async void SelectSearchIndex(int idx)
        {
            if (idx < 0 || idx >= _searchItems.Count) return;
            var chosen = _searchItems[idx];
            HideSearchOverlay();

            if (chosen == null)
            {
                await DetectAndLoadMyLocationAsync();
                return;
            }

            _settings.AutoLocation = false;
            if (!_settings.SavedLocations.Any(x => x.DisplayName == chosen.DisplayName))
            {
                _settings.SavedLocations.Insert(0, chosen);
                if (_settings.SavedLocations.Count > 6)
                    _settings.SavedLocations.RemoveAt(_settings.SavedLocations.Count - 1);
            }
            SettingsStore.Save(_settings);
            await LoadWeatherForLocationAsync(chosen, true);
        }

        private int HitTestSearchRow(Point pt)
        {
            if (!_searchActive || !_rcSearchDropdown.Contains(pt)) return -1;
            int visibleCount = Math.Min(8, _searchLabels.Count);
            float rowH = 34f;
            float headerH = 26f;
            float pad = 8f;
            float startY = _rcSearchDropdown.Y + headerH + pad * 0.5f;
            int idx = (int)Math.Floor((pt.Y - startY) / rowH);
            if (idx >= 0 && idx < visibleCount) return idx;
            return -1;
        }

        private void BuildContextMenu()
        {
            _menu = new ContextMenuStrip
            {
                BackColor = Color.FromArgb(22, 30, 44),
                ForeColor = Color.FromArgb(238, 244, 252),
                ShowImageMargin = false
            };

            _menu.Items.Add("Set Location...", null, (s, e) => ShowSearchOverlay());
            _menu.Items.Add("Detect My Current Location", null, async (s, e) => await DetectAndLoadMyLocationAsync());
            _menu.Items.Add("Refresh Weather", null, async (s, e) =>
            {
                if (_weather != null && _weather.Location != null)
                    await LoadWeatherForLocationAsync(_weather.Location, false);
            });
            _menu.Items.Add(new ToolStripSeparator());

            _menu.Items.Add("Toggle Weather Sounds (Space)", null, (s, e) =>
            {
                _sound.TogglePlay();
                _settings.MusicEnabled = _sound.IsPlaying;
                SettingsStore.Save(_settings);
                Invalidate();
            });

            var previewSub = new ToolStripMenuItem("Preview Live Sky Scenes");
            previewSub.BackColor = _menu.BackColor; previewSub.ForeColor = _menu.ForeColor;
            AddPreviewMenuItem(previewSub, "Live Local Weather", () => ExitPreviewScene());
            previewSub.DropDownItems.Add(new ToolStripSeparator());
            AddPreviewMenuItem(previewSub, "Clear Afternoon", () => ApplyPreviewScene("Clear Afternoon", WeatherSceneKind.Clear, 0.65f, false, 0f, 0f, 0.72f));
            AddPreviewMenuItem(previewSub, "Partly Cloudy Breeze", () => ApplyPreviewScene("Partly Cloudy Breeze", WeatherSceneKind.PartlyCloudy, 0.52f, false, 0f, 0f, 0.64f, 22.0));
            AddPreviewMenuItem(previewSub, "Desert Golden Heat", () => ApplyPreviewScene("Desert Golden Heat", WeatherSceneKind.Clear, 0.45f, false, 0f, 0.85f, 0.70f, 16.0, 36.0));
            AddPreviewMenuItem(previewSub, "Crisp Dawn Sunrise", () => ApplyPreviewScene("Dawn Sunrise", WeatherSceneKind.PartlyCloudy, 0.05f, false, 0f, 0.15f, 0.24f, 10.0, 12.0));
            AddPreviewMenuItem(previewSub, "Golden Hour Sunset", () => ApplyPreviewScene("Golden Hour Sunset", WeatherSceneKind.PartlyCloudy, 0.03f, false, 0f, 0.30f, 0.76f, 12.0, 19.0));
            AddPreviewMenuItem(previewSub, "Blue Hour Dusk", () => ApplyPreviewScene("Blue Hour Dusk", WeatherSceneKind.PartlyCloudy, -0.10f, false, 0f, 0f, 0.76f, 10.0, 14.0));
            AddPreviewMenuItem(previewSub, "Starry Clear Night", () => ApplyPreviewScene("Starry Clear Night", WeatherSceneKind.Clear, -0.55f, false, 0f, 0f, 0.76f, 8.0, 16.0));
            AddPreviewMenuItem(previewSub, "Aurora Borealis Night", () => ApplyPreviewScene("Aurora Borealis", WeatherSceneKind.Clear, -0.62f, false, 0.95f, 0f, 0.78f, 12.0, -4.0));
            previewSub.DropDownItems.Add(new ToolStripSeparator());
            AddPreviewMenuItem(previewSub, "Overcast Canopy", () => ApplyPreviewScene("Overcast Canopy", WeatherSceneKind.Overcast, 0.35f, false, 0f, 0f, 0.55f, 18.0));
            AddPreviewMenuItem(previewSub, "Misty Morning Fog", () => ApplyPreviewScene("Morning Fog", WeatherSceneKind.Fog, 0.22f, false, 0f, 0f, 0.30f, 5.0, 9.0));
            AddPreviewMenuItem(previewSub, "Soft Drizzle", () => ApplyPreviewScene("Soft Drizzle", WeatherSceneKind.Drizzle, 0.28f, false, 0f, 0f, 0.50f, 14.0, 11.0));
            AddPreviewMenuItem(previewSub, "Steady Rain", () => ApplyPreviewScene("Steady Rain", WeatherSceneKind.Rain, 0.30f, false, 0f, 0f, 0.50f, 24.0, 12.0));
            AddPreviewMenuItem(previewSub, "Heavy Downpour", () => ApplyPreviewScene("Heavy Downpour", WeatherSceneKind.HeavyRain, 0.18f, false, 0f, 0f, 0.50f, 36.0, 11.0));
            AddPreviewMenuItem(previewSub, "Evening Thunderstorm", () => ApplyPreviewScene("Thunderstorm", WeatherSceneKind.Thunderstorm, -0.10f, true, 0f, 0f, 0.50f, 44.0, 17.0));
            AddPreviewMenuItem(previewSub, "Winter Snowfall", () => ApplyPreviewScene("Winter Snowfall", WeatherSceneKind.Snow, 0.28f, false, 0f, 0f, 0.50f, 16.0, -2.5));
            AddPreviewMenuItem(previewSub, "Blizzard Whiteout", () => ApplyPreviewScene("Blizzard", WeatherSceneKind.HeavySnow, 0.20f, false, 0f, 0f, 0.50f, 54.0, -8.0));
            _menu.Items.Add(previewSub);

            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add("Toggle °F / °C", null, (s, e) => ToggleUnits());
            _menu.Items.Add("Fullscreen (F11)", null, (s, e) => ToggleFullscreen());
        }

        private void AddPreviewMenuItem(ToolStripMenuItem parent, string title, Action action)
        {
            var item = new ToolStripMenuItem(title, null, (s, e) => action());
            item.BackColor = _menu.BackColor;
            item.ForeColor = _menu.ForeColor;
            parent.DropDownItems.Add(item);
        }

        private void ToggleUnits()
        {
            _settings.UseFahrenheit = !_settings.UseFahrenheit;
            SettingsStore.Save(_settings);
            Invalidate();
        }

        private void ToggleFullscreen()
        {
            if (!_isFullscreen)
            {
                _prevWindowState = WindowState;
                _prevBounds = Bounds;
                WindowState = FormWindowState.Maximized;
                _isFullscreen = true;
            }
            else
            {
                WindowState = _prevWindowState;
                if (_prevBounds.Width > 200) Bounds = _prevBounds;
                _isFullscreen = false;
            }
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _mousePos = e.Location;

            if (_draggingVolume)
            {
                UpdateVolumeFromX(e.X);
                return;
            }

            if (_draggingHourly)
            {
                _hourlyScrollX = Math.Max(0, Math.Min(_hourlyMaxScroll, _dragHourlyStartScroll - (e.X - _dragHourlyStartX)));
                Invalidate();
                return;
            }

            if (_searchActive)
            {
                int row = HitTestSearchRow(e.Location);
                if (row != _searchHoverIndex)
                {
                    _searchHoverIndex = row;
                    Invalidate();
                }
                if (_rcSearchClearBtn.Contains(e.Location) || row >= 0)
                {
                    Cursor = Cursors.Hand;
                    return;
                }
                if (_rcSearchBar.Contains(e.Location))
                {
                    Cursor = Cursors.IBeam;
                    return;
                }
            }

            bool overInteractive =
                _rcLocationBtn.Contains(e.Location) ||
                _rcLocateBtn.Contains(e.Location) ||
                _rcRefreshBtn.Contains(e.Location) ||
                _rcSearchBar.Contains(e.Location) ||
                _rcSoundPlayBtn.Contains(e.Location) ||
                _rcSoundLabel.Contains(e.Location) ||
                _rcVolumeSlider.Contains(e.Location) ||
                _rcUnitBtn.Contains(e.Location) ||
                _rcMenuBtn.Contains(e.Location) ||
                _rcMinBtn.Contains(e.Location) ||
                _rcMaxBtn.Contains(e.Location) ||
                _rcCloseBtn.Contains(e.Location) ||
                _rcPreviewClearBtn.Contains(e.Location);

            Cursor = _rcSearchBar.Contains(e.Location) ? Cursors.IBeam : (overInteractive ? Cursors.Hand : Cursors.Default);
        }

        protected override async void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (e.Button == MouseButtons.Right)
            {
                if (_searchActive) HideSearchOverlay();
                _menu.Show(this, e.Location);
                return;
            }

            if (e.Button != MouseButtons.Left) return;

            if (_searchActive)
            {
                if (_rcSearchClearBtn.Contains(e.Location))
                {
                    _searchQuery = "";
                    _searchDebounce.Stop();
                    ShowDefaultSearchItems();
                    Invalidate();
                    return;
                }
                int row = HitTestSearchRow(e.Location);
                if (row >= 0)
                {
                    SelectSearchIndex(row);
                    return;
                }
                if (_rcSearchBar.Contains(e.Location))
                {
                    return; // stay focused in top rounded search pill
                }
                if (_rcSearchDropdown.Contains(e.Location))
                {
                    return;
                }
                HideSearchOverlay();
            }

            if (_rcCloseBtn.Contains(e.Location)) { Close(); return; }
            if (_rcMinBtn.Contains(e.Location)) { WindowState = FormWindowState.Minimized; return; }
            if (_rcMaxBtn.Contains(e.Location))
            {
                WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
                return;
            }
            if (_rcMenuBtn.Contains(e.Location))
            {
                _menu.Show(this, new Point((int)_rcMenuBtn.Left - 140, (int)_rcMenuBtn.Bottom + 4));
                return;
            }
            if (_rcUnitBtn.Contains(e.Location)) { ToggleUnits(); return; }
            if (_rcSearchBar.Contains(e.Location)) { ShowSearchOverlay(); return; }
            if (_rcLocationBtn.Contains(e.Location)) { ToggleSearchOverlay(); return; }
            if (_rcLocateBtn.Contains(e.Location)) { await DetectAndLoadMyLocationAsync(); return; }
            if (_rcRefreshBtn.Contains(e.Location))
            {
                if (_weather != null && _weather.Location != null)
                    await LoadWeatherForLocationAsync(_weather.Location, false);
                return;
            }
            if (_rcSoundPlayBtn.Contains(e.Location) || _rcSoundLabel.Contains(e.Location))
            {
                _sound.TogglePlay();
                _settings.MusicEnabled = _sound.IsPlaying;
                SettingsStore.Save(_settings);
                Invalidate();
                return;
            }
            if (_rcVolumeSlider.Contains(e.Location))
            {
                _draggingVolume = true;
                UpdateVolumeFromX(e.X);
                return;
            }
            if (_rcPreviewClearBtn.Contains(e.Location))
            {
                ExitPreviewScene();
                return;
            }
            if (_rcHourlyStrip.Contains(e.Location) && _hourlyMaxScroll > 0)
            {
                _draggingHourly = true;
                _dragHourlyStartX = e.X;
                _dragHourlyStartScroll = _hourlyScrollX;
                return;
            }

            ReleaseCapture();
            SendMessage(Handle, 0xA1, (IntPtr)0x2, IntPtr.Zero);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_draggingVolume)
            {
                _draggingVolume = false;
                _settings.MusicVolume = _sound.Volume;
                SettingsStore.Save(_settings);
            }
            _draggingHourly = false;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Y < 56 && !_rcLocationBtn.Contains(e.Location) && !_rcSearchBar.Contains(e.Location) && !_rcSoundPlayBtn.Contains(e.Location))
            {
                WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_hourlyMaxScroll > 0)
            {
                _hourlyScrollX = Math.Max(0, Math.Min(_hourlyMaxScroll, _hourlyScrollX - e.Delta * 0.65f));
                Invalidate();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);

            if (_searchActive)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    HideSearchOverlay();
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Enter)
                {
                    int idx = _searchHoverIndex >= 0 ? _searchHoverIndex : _searchSelectedIndex;
                    SelectSearchIndex(idx);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Down && _searchLabels.Count > 0)
                {
                    int maxIdx = Math.Min(8, _searchLabels.Count) - 1;
                    _searchSelectedIndex = Math.Min(maxIdx, _searchSelectedIndex + 1);
                    _searchHoverIndex = -1;
                    Invalidate();
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Up && _searchLabels.Count > 0)
                {
                    _searchSelectedIndex = Math.Max(0, _searchSelectedIndex - 1);
                    _searchHoverIndex = -1;
                    Invalidate();
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Back)
                {
                    if (_searchQuery.Length > 0)
                    {
                        _searchQuery = e.Control ? "" : _searchQuery.Substring(0, _searchQuery.Length - 1);
                        OnSearchQueryEdited();
                    }
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                else if (e.Control && e.KeyCode == Keys.V)
                {
                    try
                    {
                        if (Clipboard.ContainsText())
                        {
                            string clip = Clipboard.GetText().Replace("\r", "").Replace("\n", " ").Trim();
                            if (!string.IsNullOrEmpty(clip))
                            {
                                _searchQuery = (_searchQuery + clip);
                                if (_searchQuery.Length > 60) _searchQuery = _searchQuery.Substring(0, 60);
                                OnSearchQueryEdited();
                            }
                        }
                    }
                    catch { }
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                return;
            }

            if (e.KeyCode == Keys.F11) { ToggleFullscreen(); e.Handled = true; }
            else if (e.KeyCode == Keys.OemQuestion || (e.Control && e.KeyCode == Keys.K)) { ShowSearchOverlay(); e.Handled = true; }
            else if (e.KeyCode == Keys.Space)
            {
                _sound.TogglePlay();
                _settings.MusicEnabled = _sound.IsPlaying;
                SettingsStore.Save(_settings);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.U) { ToggleUnits(); e.Handled = true; }
            else if (e.KeyCode == Keys.Escape && _previewLabel != null) { ExitPreviewScene(); e.Handled = true; }
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (!_searchActive) return;

            if (!char.IsControl(e.KeyChar) && _searchQuery.Length < 60)
            {
                _searchQuery += e.KeyChar;
                OnSearchQueryEdited();
                e.Handled = true;
            }
        }

        private void OnSearchQueryEdited()
        {
            _searchDebounce.Stop();
            if (string.IsNullOrWhiteSpace(_searchQuery))
            {
                ShowDefaultSearchItems();
            }
            else
            {
                _searchStatus = "SEARCHING...";
                _searchDebounce.Start();
            }
            Invalidate();
        }

        private void UpdateVolumeFromX(int mouseX)
        {
            float v = (mouseX - _rcVolumeSlider.Left) / Math.Max(1f, _rcVolumeSlider.Width);
            _sound.Volume = Math.Max(0f, Math.Min(1f, v));
            Invalidate();
        }

        public static Point DecodeLParamScreenPoint(IntPtr lParam)
        {
            long lp = lParam.ToInt64();
            int sx = unchecked((short)(lp & 0xFFFF));
            int sy = unchecked((short)((lp >> 16) & 0xFFFF));
            return new Point(sx, sy);
        }

        // Borderless native resize hit-testing (signed 16-bit multi-monitor safe!)
        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84;
            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if (WindowState == FormWindowState.Normal && m.Result == (IntPtr)1)
                {
                    Point pt = PointToClient(DecodeLParamScreenPoint(m.LParam));
                    int w = ClientSize.Width;
                    int h = ClientSize.Height;
                    if (pt.X >= 0 && pt.X <= w && pt.Y >= 0 && pt.Y <= h)
                    {
                        const int grip = 5;
                        bool l = pt.X <= grip;
                        bool r = pt.X >= w - grip;
                        bool t = pt.Y <= grip;
                        bool b = pt.Y >= h - grip;
                        if (t && l) { m.Result = (IntPtr)13; return; }
                        if (t && r) { m.Result = (IntPtr)14; return; }
                        if (b && l) { m.Result = (IntPtr)16; return; }
                        if (b && r) { m.Result = (IntPtr)17; return; }
                        if (l) { m.Result = (IntPtr)10; return; }
                        if (r) { m.Result = (IntPtr)11; return; }
                        if (t) { m.Result = (IntPtr)12; return; }
                        if (b) { m.Result = (IntPtr)15; return; }
                    }
                }
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (WindowState == FormWindowState.Normal)
            {
                _settings.WindowWidth = ClientSize.Width;
                _settings.WindowHeight = ClientSize.Height;
            }
            _settings.MusicVolume = _sound.Volume;
            _settings.MusicEnabled = _sound.IsPlaying;
            SettingsStore.Save(_settings);

            _frameTimer.Stop();
            _refreshTimer.Stop();
            _sound.Dispose();
            _renderer.Dispose();
            base.OnFormClosing(e);
        }

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    }
}
