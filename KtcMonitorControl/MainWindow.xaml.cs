using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace KtcMonitorControl
{
    public partial class MainWindow : Window
    {
        private readonly DdcciHelper _ddcci = new(autoInit: false, logger: Log);
        private readonly HspScalingService _hsp = new(logger: Log);
        private readonly SemaphoreSlim _ddcGate = new(1, 1);
        private readonly AppSettings _settings;

        private readonly HashSet<string> _loadedFeatures = new(StringComparer.OrdinalIgnoreCase);
        private MonitorStateSnapshot _cachedState = new();
        private string _activeTab = "favorites";

        private record DiscoveredCard(string Key, string Label, string CategoryTag, string CategoryTitle, Border Card, StackPanel CategoryPanel);
        private readonly List<DiscoveredCard> _discoveredCards = new();
        private readonly List<Border> _untaggedCards = new();

        private bool _isUpdatingUi = true;
        private bool _isUpdatingMonitorList = false;
        private bool _isUpdatingColorPicker = false;
        private string _colorPickerTarget = "accent"; // "accent" | "bg"
        private bool _isInitialized = false;
        private bool _isLoading = false;
        private int _refreshGeneration = 0;
        private string? _editingPresetId = null;
        private readonly Dictionary<string, uint> _editingPresetSettings = new(StringComparer.OrdinalIgnoreCase);

        private CancellationTokenSource? _refreshCts;
        private CancellationTokenSource? _displayChangeCts;
        private CancellationTokenSource? _autoIntegerCts;
        private volatile bool _dualModeSwitchInProgress = false;
        private DateTime _lastDualModeCompleteUtc = DateTime.MinValue;

        private static readonly object _logLock = new();
        private static volatile bool _loggingEnabled = false;

        // Debounce timers for sliders
        private readonly DispatcherTimer _brightnessTimer;
        private readonly DispatcherTimer _contrastTimer;
        private readonly DispatcherTimer _blackEqTimer;
        private readonly DispatcherTimer _sharpnessTimer;
        private readonly DispatcherTimer _volumeTimer;
        private readonly DispatcherTimer _userRedTimer;
        private readonly DispatcherTimer _userGreenTimer;
        private readonly DispatcherTimer _userBlueTimer;
        private readonly DispatcherTimer _hueTimer;
        private readonly DispatcherTimer _satTimer;
        private readonly DispatcherTimer _osdHPosTimer;
        private readonly DispatcherTimer _osdVPosTimer;

        private uint _pendingBrightness = 50;
        private uint _pendingContrast = 50;
        private uint _pendingBlackEq = 50;
        private uint _pendingSharpness = 5;
        private uint _pendingVolume = 50;
        private uint _pendingUserRed = 50;
        private uint _pendingUserGreen = 50;
        private uint _pendingUserBlue = 50;
        private uint _pendingOsdHPos = 50;
        private uint _pendingOsdVPos = 50;
        private string _pendingHueChannel = "red";
        private uint _pendingHueVal = 50;
        private string _pendingSatChannel = "red";
        private uint _pendingSatVal = 50;

        public MainWindow()
        {
            _settings = AppSettings.Load();
            _loggingEnabled = _settings.EnableDiagnosticLogging;
            _ddcci.SetPreferredMonitor(_settings.SelectedMonitorId);
            _activeTab = _settings.DefaultTab;
            _isInitialized = false;
            _isUpdatingUi = true;

            _brightnessTimer = CreateDebounceTimer(() => _ = SendVcpAsync(DdcciHelper.VCP_BRIGHTNESS, _pendingBrightness, $"Brightness: {_pendingBrightness}%"));
            _contrastTimer = CreateDebounceTimer(() => _ = SendVcpAsync(DdcciHelper.VCP_CONTRAST, _pendingContrast, $"Contrast: {_pendingContrast}%"));
            _blackEqTimer = CreateDebounceTimer(() => _ = SendVcpAsync(DdcciHelper.VCP_BLACK_EQUALIZE, _pendingBlackEq, $"Black Equalize: {_pendingBlackEq}"));
            _sharpnessTimer = CreateDebounceTimer(() => _ = SendVcpAsync(DdcciHelper.VCP_SHARPNESS, _pendingSharpness, $"Sharpness: {_pendingSharpness * 10}%"));
            _volumeTimer = CreateDebounceTimer(() => _ = SendVcpAsync(DdcciHelper.VCP_VOLUME, _pendingVolume, $"Volume: {_pendingVolume}%"));
            _userRedTimer = CreateDebounceTimer(() => _ = SendVcpAsync(DdcciHelper.VCP_COLOR_TEMP_RED, _pendingUserRed, $"User Red: {_pendingUserRed}"));
            _userGreenTimer = CreateDebounceTimer(() => _ = SendVcpAsync(DdcciHelper.VCP_COLOR_TEMP_GREEN, _pendingUserGreen, $"User Green: {_pendingUserGreen}"));
            _userBlueTimer = CreateDebounceTimer(() => _ = SendVcpAsync(DdcciHelper.VCP_COLOR_TEMP_BLUE, _pendingUserBlue, $"User Blue: {_pendingUserBlue}"));
            _hueTimer = CreateDebounceTimer(() =>
            {
                if (TryGetHueVcp(_pendingHueChannel, out byte code))
                    _ = SendVcpAsync(code, _pendingHueVal, $"Hue ({_pendingHueChannel}): {_pendingHueVal}");
            });
            _satTimer = CreateDebounceTimer(() =>
            {
                if (TryGetSatVcp(_pendingSatChannel, out byte code))
                    _ = SendVcpAsync(code, _pendingSatVal, $"Saturation ({_pendingSatChannel}): {_pendingSatVal}");
            });
            _osdHPosTimer = CreateDebounceTimer(() => _ = SendVcpAsync(DdcciHelper.VCP_OSD_H_POS, _pendingOsdHPos, $"OSD H Position: {_pendingOsdHPos}"));
            _osdVPosTimer = CreateDebounceTimer(() => _ = SendVcpAsync(DdcciHelper.VCP_OSD_V_POS, _pendingOsdVPos, $"OSD V Position: {_pendingOsdVPos}"));

            InitializeComponent();
            if (_settings.RememberWindowSize && _settings.WindowWidth.HasValue && _settings.WindowHeight.HasValue)
            {
                double maxW = Math.Max(MinWidth, SystemParameters.WorkArea.Width);
                double maxH = Math.Max(MinHeight, SystemParameters.WorkArea.Height);
                Width = Math.Clamp(_settings.WindowWidth.Value, MinWidth, maxW);
                Height = Math.Clamp(_settings.WindowHeight.Value, MinHeight, maxH);
            }
            ApplyTheme(save: false);
            RenderAccentSwatches();
            RenderSavedThemes();
            DiscoverFeatureCards();
            BuildFavoritesPickerUi();
            SyncAppSettingsUi();
            RenderPresetsUi();
            RenderAllCustomSliderButtons();
            SelectSidebarTab(_activeTab);
            ApplyTabVisibility(_activeTab);

            _isUpdatingUi = false;
            _isInitialized = true;
            Log($"InitializeComponent completed (defaultTab={_activeTab}, lockWhileLoading={_settings.LockControlsWhileLoading}, lazy={_settings.LazyLoadCategories}).");

            StateChanged += (s, e) => UpdateWindowMaximizeState();
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += SystemEvents_DisplaySettingsChanged;
            Microsoft.Win32.SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
            Closing += (s, e) =>
            {
                if (_settings.RememberWindowSize && WindowState == WindowState.Normal)
                {
                    _settings.WindowWidth = Math.Round(ActualWidth);
                    _settings.WindowHeight = Math.Round(ActualHeight);
                    _settings.Save();
                }
                Log($"Window Closing triggered. Cancel={e.Cancel}");
            };
            Closed += (s, e) =>
            {
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= SystemEvents_DisplaySettingsChanged;
                Microsoft.Win32.SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged;
                CancelActiveRefresh();
                CancelPendingDisplayChange();
                CancelPendingAutoInteger();
                _ddcci.Dispose();
                _ddcGate.Dispose();
                Log("Window Closed.");
            };

            Loaded += async (s, e) =>
            {
                Log("Window Loaded event fired.");
                await LoadForActiveTabAsync(forceReload: true, forceReEnumerate: true);
            };
        }

        public static void Log(string msg)
        {
            if (!_loggingEnabled) return;
            try
            {
                string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gui.log");
                lock (_logLock)
                {
                    if (File.Exists(logPath) && new FileInfo(logPath).Length > 262144)
                    {
                        string oldPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gui.log.old");
                        if (File.Exists(oldPath)) File.Delete(oldPath);
                        File.Move(logPath, oldPath);
                    }
                    File.AppendAllText(logPath, $"[{DateTime.Now:HH:mm:ss.fff}] {msg}\r\n");
                }
            }
            catch { }
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var helper = new WindowInteropHelper(this);
            UpdateWindowTitleBarTheme();
            var source = HwndSource.FromHwnd(helper.Handle);
            source?.AddHook(WndProc);
        }

        private void BtnWinMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void BtnWinMaximize_Click(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        private void BtnWinClose_Click(object sender, RoutedEventArgs e) => Close();

        private void UpdateWindowMaximizeState()
        {
            bool isMax = WindowState == WindowState.Maximized;
            if (RootGrid != null) RootGrid.Margin = isMax ? new Thickness(7) : new Thickness(0);
            if (PathWinMaximize != null)
            {
                PathWinMaximize.Data = System.Windows.Media.Geometry.Parse(
                    isMax ? "M 2.5,0.5 H 9.5 V 7.5 M 0.5,2.5 H 7.5 V 9.5 H 0.5 Z" : "M 0.5,0.5 H 9.5 V 9.5 H 0.5 Z");
            }
            if (BtnWinMaximize != null) BtnWinMaximize.ToolTip = isMax ? "Restore" : "Maximize";
        }

        private void UpdateWindowTitleBarTheme()
        {
            try
            {
                bool seamless = _settings.UseSeamlessTitleBar;
                if (seamless)
                {
                    var chrome = new System.Windows.Shell.WindowChrome
                    {
                        CaptionHeight = 36,
                        ResizeBorderThickness = new Thickness(6),
                        GlassFrameThickness = new Thickness(1),
                        UseAeroCaptionButtons = false
                    };
                    System.Windows.Shell.WindowChrome.SetWindowChrome(this, chrome);
                }
                else
                {
                    System.Windows.Shell.WindowChrome.SetWindowChrome(this, null);
                }

                if (PanelCustomCaptionButtons != null)
                    PanelCustomCaptionButtons.Visibility = seamless ? Visibility.Visible : Visibility.Collapsed;
                if (BorderTopHeader != null)
                    BorderTopHeader.Padding = seamless ? new Thickness(0, 0, 128, 16) : new Thickness(0, 0, 0, 16);
                if (ChkShowWindowBorder != null)
                    ChkShowWindowBorder.IsEnabled = seamless;

                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;

                int roundPref = 2; // DWMWCP_ROUND — native Windows 11 rounded corners
                DwmSetWindowAttribute(hwnd, 33, ref roundPref, sizeof(int));

                if (seamless)
                {
                    int borderColor = _settings.ShowWindowBorder
                        ? unchecked((int)0xFFFFFFFF) // DWMWA_COLOR_DEFAULT
                        : unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
                    DwmSetWindowAttribute(hwnd, 34, ref borderColor, sizeof(int));
                }
                else
                {
                    int defaultBorder = unchecked((int)0xFFFFFFFF); // DWMWA_COLOR_DEFAULT
                    DwmSetWindowAttribute(hwnd, 34, ref defaultBorder, sizeof(int));
                    if (Resources["SidebarBackground"] is System.Windows.Media.SolidColorBrush bgBrush)
                    {
                        var c = bgBrush.Color;
                        double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
                        int useDark = lum > 0.55 ? 0 : 1;
                        DwmSetWindowAttribute(hwnd, 20, ref useDark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
                        int bgr = (c.B << 16) | (c.G << 8) | c.R;
                        DwmSetWindowAttribute(hwnd, 35, ref bgr, sizeof(int)); // DWMWA_CAPTION_COLOR
                    }
                }
            }
            catch { }
        }

        private const int WM_DISPLAYCHANGE = 0x007E;

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_DISPLAYCHANGE)
            {
                if (_dualModeSwitchInProgress)
                {
                    Log("WM_DISPLAYCHANGE ignored (Dual-Mode recovery in progress).");
                    return IntPtr.Zero;
                }

                if ((DateTime.UtcNow - _lastDualModeCompleteUtc).TotalMilliseconds < 1500)
                {
                    Log("WM_DISPLAYCHANGE ignored (post Dual-Mode cooldown).");
                    return IntPtr.Zero;
                }

                ScheduleDebouncedDisplayReload();
            }
            return IntPtr.Zero;
        }

        private void ScheduleDebouncedDisplayReload()
        {
            CancelPendingDisplayChange();
            CancelActiveRefresh();

            var cts = new CancellationTokenSource();
            _displayChangeCts = cts;
            var token = cts.Token;

            Log("WM_DISPLAYCHANGE received -> debouncing reload (1200ms).");

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(1200, token);
                    if (token.IsCancellationRequested || _dualModeSwitchInProgress) return;

                    await Dispatcher.InvokeAsync(async () =>
                    {
                        if (token.IsCancellationRequested || _dualModeSwitchInProgress) return;
                        await WaitForMonitorAndReloadAsync("Display mode changed — reconnecting...", token);
                    });
                }
                catch (OperationCanceledException) { }
            }, token);
        }

        private void CancelPendingDisplayChange()
        {
            var old = Interlocked.Exchange(ref _displayChangeCts, null);
            if (old != null)
            {
                try { old.Cancel(); } catch { }
                old.Dispose();
            }
        }

        private void CancelActiveRefresh()
        {
            var old = Interlocked.Exchange(ref _refreshCts, null);
            if (old != null)
            {
                try { old.Cancel(); } catch { }
                old.Dispose();
            }
        }

        private void SetLoadingState(bool isLoading)
        {
            _isLoading = isLoading;
            bool shouldLock = isLoading && _settings.LockControlsWhileLoading;
            if (MonitorSettingsContainer != null)
            {
                MonitorSettingsContainer.IsEnabled = !shouldLock;
                MonitorSettingsContainer.Opacity = shouldLock ? 0.45 : 1.0;
            }
            if (CardQuickPresets != null)
            {
                CardQuickPresets.IsEnabled = !shouldLock;
                CardQuickPresets.Opacity = shouldLock ? 0.45 : 1.0;
            }
            if (PanelPresets != null)
            {
                PanelPresets.IsEnabled = !shouldLock;
                PanelPresets.Opacity = shouldLock ? 0.45 : 1.0;
            }
            if (CmbMonitorSelector != null)
            {
                CmbMonitorSelector.IsEnabled = !isLoading;
            }
        }

        private DispatcherTimer CreateDebounceTimer(Action action)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                if (!_isInitialized || _isUpdatingUi) return;
                action();
            };
            return timer;
        }

        private void StopAllDebounceTimers()
        {
            _brightnessTimer?.Stop();
            _contrastTimer?.Stop();
            _blackEqTimer?.Stop();
            _sharpnessTimer?.Stop();
            _volumeTimer?.Stop();
            _userRedTimer?.Stop();
            _userGreenTimer?.Stop();
            _userBlueTimer?.Stop();
            _hueTimer?.Stop();
            _satTimer?.Stop();
            _osdHPosTimer?.Stop();
            _osdVPosTimer?.Stop();
        }

        #region Direct In-Process DDC/CI Engine
        private async Task<bool> SendVcpAsync(byte code, uint value, string doneStatus)
        {
            if (_isLoading && !_settings.LockControlsWhileLoading)
            {
                SetStatus($"Queued: {doneStatus}...");
            }

            bool ok = false;
            await _ddcGate.WaitAsync();
            try
            {
                ok = await Task.Run(() => _ddcci.SetVcp(code, value));
            }
            catch (Exception ex)
            {
                Log($"SendVcpAsync(0x{code:X2}, {value}) EXCEPTION: {ex.Message}");
            }
            finally
            {
                _ddcGate.Release();
            }

            Log($"SetVcp(0x{code:X2}, {value}) -> ok={ok} (target={_ddcci.MonitorName}, dev={_ddcci.SelectedDeviceName})");
            SetStatus(ok ? doneStatus : $"{doneStatus} (DDC/CI failed)");
            return ok;
        }

        private async Task<bool> SendMultipleVcpAsync((byte code, uint value)[] commands, string doneStatus)
        {
            if (_isLoading && !_settings.LockControlsWhileLoading)
            {
                SetStatus($"Queued: {doneStatus}...");
            }

            bool ok = false;
            await _ddcGate.WaitAsync();
            try
            {
                ok = await Task.Run(() => _ddcci.SetMultipleVcp(commands));
            }
            catch (Exception ex)
            {
                Log($"SendMultipleVcpAsync EXCEPTION: {ex.Message}");
            }
            finally
            {
                _ddcGate.Release();
            }

            SetStatus(ok ? doneStatus : $"{doneStatus} (partial DDC/CI error)");
            return ok;
        }

        private static bool TryGetHueVcp(string channel, out byte code)
        {
            code = channel switch
            {
                "red" => DdcciHelper.VCP_HUE_RED,
                "green" => DdcciHelper.VCP_HUE_GREEN,
                "blue" => DdcciHelper.VCP_HUE_BLUE,
                "cyan" => DdcciHelper.VCP_HUE_CYAN,
                "magenta" => DdcciHelper.VCP_HUE_MAGENTA,
                "yellow" => DdcciHelper.VCP_HUE_YELLOW,
                _ => 0
            };
            return code != 0;
        }

        private static bool TryGetSatVcp(string channel, out byte code)
        {
            code = channel switch
            {
                "red" => DdcciHelper.VCP_SAT_RED,
                "green" => DdcciHelper.VCP_SAT_GREEN,
                "blue" => DdcciHelper.VCP_SAT_BLUE,
                "cyan" => DdcciHelper.VCP_SAT_CYAN,
                "magenta" => DdcciHelper.VCP_SAT_MAGENTA,
                "yellow" => DdcciHelper.VCP_SAT_YELLOW,
                _ => 0
            };
            return code != 0;
        }
        #endregion

        #region Auto-Discovered Feature Cards & Favorites
        private void DiscoverFeatureCards()
        {
            _discoveredCards.Clear();
            _untaggedCards.Clear();
            var cardStyle = TryFindResource("CardPanel") as Style;
            var categories = new (string tag, string title, StackPanel panel)[]
            {
                ("display", "Display", PanelDisplay),
                ("color", "Color", PanelColor),
                ("gaming", "Gaming Setup", PanelGaming),
                ("advanced", "Advanced Settings", PanelAdvanced),
                ("input", "Input", PanelInput),
                ("system", "System Set", PanelSystem)
            };

            foreach (var (catTag, catTitle, panel) in categories)
            {
                CollectTaggedCards(panel, catTag, catTitle, panel, cardStyle);
            }
        }

        private void CollectTaggedCards(DependencyObject parent, string catTag, string catTitle, StackPanel catPanel, Style? cardStyle)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent))
            {
                if (child is Border border && border.Tag is string key && !string.IsNullOrWhiteSpace(key))
                {
                    string label = FindFirstTitleText(border) ?? key;
                    _discoveredCards.Add(new DiscoveredCard(key, label, catTag, catTitle, border, catPanel));
                }
                else if (child is Border untaggedBorder && cardStyle != null && ReferenceEquals(untaggedBorder.Style, cardStyle))
                {
                    // OSD-only / non-favoritable card (e.g. USB Sleep Power, DDC/CI, Smart Uniformity, Hot Key, Reset)
                    _untaggedCards.Add(untaggedBorder);
                }
                else if (child is DependencyObject depObj)
                {
                    CollectTaggedCards(depObj, catTag, catTitle, catPanel, cardStyle);
                }
            }
        }

        private static string? FindFirstTitleText(DependencyObject root)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root))
            {
                if (child is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text))
                {
                    return tb.Text;
                }
                if (child is DependencyObject depObj)
                {
                    var found = FindFirstTitleText(depObj);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private void BuildFavoritesPickerUi()
        {
            PanelFavoritesPicker.Children.Clear();
            var favSet = new HashSet<string>(_settings.FavoriteIds, StringComparer.OrdinalIgnoreCase);
            var cbStyle = (Style)FindResource("SettingCheckBox");
            var captionFont = (double)FindResource("FontCaption");
            var secondaryBrush = (System.Windows.Media.Brush)FindResource("TextSecondary");

            foreach (var group in _discoveredCards.GroupBy(c => c.CategoryTitle))
            {
                PanelFavoritesPicker.Children.Add(new TextBlock
                {
                    Text = group.Key,
                    FontSize = captionFont,
                    FontWeight = FontWeights.Medium,
                    Foreground = secondaryBrush,
                    Margin = new Thickness(0, 8, 0, 4)
                });

                var wrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
                foreach (var card in group)
                {
                    var cb = new CheckBox
                    {
                        Content = card.Label,
                        Tag = card.Key,
                        Style = cbStyle,
                        IsChecked = favSet.Contains(card.Key)
                    };
                    cb.Click += FavCheckBox_Changed;
                    wrap.Children.Add(cb);
                }
                PanelFavoritesPicker.Children.Add(wrap);
            }
        }
        #endregion

        #region Navigation, Favorites & App Settings
        private void SelectSidebarTab(string tag)
        {
            TabFavorites.IsChecked = (tag == "favorites");
            TabPresets.IsChecked = (tag == "presets");
            TabAll.IsChecked = (tag == "all");
            TabDisplay.IsChecked = (tag == "display");
            TabColor.IsChecked = (tag == "color");
            TabGaming.IsChecked = (tag == "gaming");
            TabAdvanced.IsChecked = (tag == "advanced");
            TabInput.IsChecked = (tag == "input");
            TabSystem.IsChecked = (tag == "system");
            TabAppSettings.IsChecked = (tag == "appsettings");
        }

        private async void NavTab_Click(object sender, RoutedEventArgs e)
        {
            // Always allow immediate tab switching, even on first launch before monitor finishes loading!
            if (sender is not RadioButton rb || rb.Tag == null) return;
            string tag = rb.Tag.ToString() ?? "favorites";
            _activeTab = tag;

            ApplyTabVisibility(tag);

            if (tag == "appsettings" || tag == "presets") return;

            // Lazy-load any feature keys not yet read for this category
            await LoadForActiveTabAsync(forceReload: false, forceReEnumerate: false);
        }

        private void ApplyTabVisibility(string tag)
        {
            bool isAppSettings = (tag == "appsettings");
            bool isPresets = (tag == "presets");
            bool isFavorites = (tag == "favorites");
            bool showMonitorPanels = !isAppSettings && !isPresets;

            PanelAppSettings.Visibility = isAppSettings ? Visibility.Visible : Visibility.Collapsed;
            PanelPresets.Visibility = isPresets ? Visibility.Visible : Visibility.Collapsed;
            MonitorSettingsContainer.Visibility = showMonitorPanels ? Visibility.Visible : Visibility.Collapsed;
            CardQuickPresets.Visibility = (isFavorites && _settings.ShowPresetsInFavorites && _settings.Presets.Count > 0)
                ? Visibility.Visible
                : Visibility.Collapsed;
            BorderEmptyFavorites.Visibility = Visibility.Collapsed;

            if (showMonitorPanels)
            {
                var banners = new[] { BannerDisplay, BannerColor, BannerGaming, BannerAdvanced, BannerInput, BannerSystem };

                if (isFavorites)
                {
                    var favs = new HashSet<string>(_settings.FavoriteIds, StringComparer.OrdinalIgnoreCase);

                    foreach (var b in banners) b.Visibility = Visibility.Collapsed;
                    foreach (var u in _untaggedCards) u.Visibility = Visibility.Collapsed;

                    var visiblePanels = new HashSet<StackPanel>();
                    foreach (var card in _discoveredCards)
                    {
                        bool vis = favs.Contains(card.Key);
                        card.Card.Visibility = vis ? Visibility.Visible : Visibility.Collapsed;
                        if (vis) visiblePanels.Add(card.CategoryPanel);
                    }

                    ContainerNativeColor.Visibility = (CardGamma.Visibility == Visibility.Visible || CardHue.Visibility == Visibility.Visible || CardSat.Visibility == Visibility.Visible || CardLowBlue.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;

                    PanelDisplay.Visibility = visiblePanels.Contains(PanelDisplay) ? Visibility.Visible : Visibility.Collapsed;
                    PanelColor.Visibility = visiblePanels.Contains(PanelColor) ? Visibility.Visible : Visibility.Collapsed;
                    PanelGaming.Visibility = visiblePanels.Contains(PanelGaming) ? Visibility.Visible : Visibility.Collapsed;
                    PanelAdvanced.Visibility = visiblePanels.Contains(PanelAdvanced) ? Visibility.Visible : Visibility.Collapsed;
                    PanelInput.Visibility = visiblePanels.Contains(PanelInput) ? Visibility.Visible : Visibility.Collapsed;
                    PanelSystem.Visibility = visiblePanels.Contains(PanelSystem) ? Visibility.Visible : Visibility.Collapsed;

                    if (visiblePanels.Count == 0 && CardQuickPresets.Visibility != Visibility.Visible)
                    {
                        BorderEmptyFavorites.Visibility = Visibility.Visible;
                    }
                }
                else
                {
                    // Show section banners ONLY on All Settings (single-category tabs already have the page header)
                    bool showBanners = (tag == "all");
                    foreach (var b in banners) b.Visibility = showBanners ? Visibility.Visible : Visibility.Collapsed;
                    foreach (var u in _untaggedCards) u.Visibility = Visibility.Visible;
                    foreach (var card in _discoveredCards) card.Card.Visibility = Visibility.Visible;

                    ContainerNativeColor.Visibility = Visibility.Visible;

                    PanelDisplay.Visibility = (tag == "all" || tag == "display") ? Visibility.Visible : Visibility.Collapsed;
                    PanelColor.Visibility = (tag == "all" || tag == "color") ? Visibility.Visible : Visibility.Collapsed;
                    PanelGaming.Visibility = (tag == "all" || tag == "gaming") ? Visibility.Visible : Visibility.Collapsed;
                    PanelAdvanced.Visibility = (tag == "all" || tag == "advanced") ? Visibility.Visible : Visibility.Collapsed;
                    PanelInput.Visibility = (tag == "all" || tag == "input") ? Visibility.Visible : Visibility.Collapsed;
                    PanelSystem.Visibility = (tag == "all" || tag == "system") ? Visibility.Visible : Visibility.Collapsed;
                }
            }

            switch (tag)
            {
                case "favorites":
                    TxtActiveSectionTitle.Text = "Favorites";
                    TxtActiveSectionSub.Text = "Quick access to your presets and pinned controls";
                    break;
                case "presets":
                    TxtActiveSectionTitle.Text = "Custom Presets";
                    TxtActiveSectionSub.Text = "Create, edit, and apply multi-setting monitor profiles in one click";
                    break;
                case "display":
                    TxtActiveSectionTitle.Text = "Display";
                    TxtActiveSectionSub.Text = "Brightness, Contrast, Black Equalize, Sharpness, Presets, Aspect Ratio, Professional Modes";
                    break;
                case "color":
                    TxtActiveSectionTitle.Text = "Color";
                    TxtActiveSectionSub.Text = "Color Temperature, User RGB, Gamma, 6-Axis Hue & Saturation, Low Blue Light, Color Range";
                    break;
                case "gaming":
                    TxtActiveSectionTitle.Text = "Gaming Setup";
                    TxtActiveSectionSub.Text = "Adaptive-Sync, Overdrive, Game Assist, Low Input Lag, Dynamic Clarity (DAC)";
                    break;
                case "advanced":
                    TxtActiveSectionTitle.Text = "Advanced Settings";
                    TxtActiveSectionSub.Text = "HDR, RGB Light, Local Dimming, KVM, Dual-Mode, DSC";
                    break;
                case "input":
                    TxtActiveSectionTitle.Text = "Input";
                    TxtActiveSectionSub.Text = "Active video input status (read-only)";
                    break;
                case "system":
                    TxtActiveSectionTitle.Text = "System Set";
                    TxtActiveSectionSub.Text = "Language, OSD Setup, LED Indicator, Audio, Power Control, Telemetry";
                    break;
                case "appsettings":
                    TxtActiveSectionTitle.Text = "App Settings";
                    TxtActiveSectionSub.Text = "Accent color, startup behavior, and Favorites selection";
                    break;
                default:
                    TxtActiveSectionTitle.Text = "All Settings";
                    TxtActiveSectionSub.Text = "Direct hardware control matching the physical monitor OSD";
                    break;
            }

            MainScrollViewer.ScrollToTop();
        }

        private IEnumerable<string> GetFeatureKeysForTab(string tab)
        {
            return tab switch
            {
                "favorites" => _settings.FavoriteIds,
                "presets" => Array.Empty<string>(),
                "appsettings" => Array.Empty<string>(),
                "all" => _discoveredCards.Select(c => c.Key),
                _ => _discoveredCards.Where(c => c.CategoryTag == tab).Select(c => c.Key)
            };
        }

        private void SyncAppSettingsUi()
        {
            ChkLockWhileLoading.IsChecked = _settings.LockControlsWhileLoading;
            ChkLazyLoad.IsChecked = _settings.LazyLoadCategories;
            ChkShowPresetsInFavorites.IsChecked = _settings.ShowPresetsInFavorites;
            ChkHideWindowsModeInHeader.IsChecked = _settings.HideWindowsModeInHeader;
            ChkRememberWindowSize.IsChecked = _settings.RememberWindowSize;
            ChkEnableLogging.IsChecked = _settings.EnableDiagnosticLogging;
            if (ChkAutoFhdInteger != null) ChkAutoFhdInteger.IsChecked = _settings.AutoApplyFhdIntegerScaling;

            RbDefFav.IsChecked = (_settings.DefaultTab == "favorites");
            RbDefPresets.IsChecked = (_settings.DefaultTab == "presets");
            RbDefAll.IsChecked = (_settings.DefaultTab == "all");

            RbThemeDark.IsChecked = !string.Equals(_settings.ThemeMode, "light", StringComparison.OrdinalIgnoreCase);
            RbThemeLight.IsChecked = string.Equals(_settings.ThemeMode, "light", StringComparison.OrdinalIgnoreCase);

            string surf = (_settings.SurfaceMode ?? "neutral").ToLowerInvariant();
            RbSurfaceNeutral.IsChecked = (surf == "neutral");
            RbSurfaceAccent.IsChecked = (surf == "accent");
            RbSurfaceCustom.IsChecked = (surf == "custom");
            PanelTintStrength.Visibility = (surf == "accent") ? Visibility.Visible : Visibility.Collapsed;
            SliderTintStrength.Value = Math.Clamp(_settings.SurfaceTintStrength, 0, 100);
            TxtTintStrengthVal.Text = $"{_settings.SurfaceTintStrength}%";
            PanelCustomBgInput.Visibility = (surf == "custom") ? Visibility.Visible : Visibility.Collapsed;
            TxtCustomBgHex.Text = _settings.CustomBackgroundColor ?? "#141415";
            ChkShowCardBorders.IsChecked = _settings.ShowCardBorders;
            ChkShowControlBorders.IsChecked = _settings.ShowControlBorders;
            ChkShowSectionDividers.IsChecked = _settings.ShowSectionDividers;
            ChkShowSidebarDivider.IsChecked = _settings.ShowSidebarDivider;
            ChkUseSeamlessTitleBar.IsChecked = _settings.UseSeamlessTitleBar;
            ChkShowWindowBorder.IsChecked = _settings.ShowWindowBorder;
            ChkShowWindowBorder.IsEnabled = _settings.UseSeamlessTitleBar;
            ChkShowSidebarIcon.IsChecked = _settings.ShowSidebarIcon;
            RbDefDisplay.IsChecked = (_settings.DefaultTab == "display");
            RbDefColor.IsChecked = (_settings.DefaultTab == "color");
            RbDefGaming.IsChecked = (_settings.DefaultTab == "gaming");
            RbDefAdvanced.IsChecked = (_settings.DefaultTab == "advanced");
            RbDefInput.IsChecked = (_settings.DefaultTab == "input");
            RbDefSystem.IsChecked = (_settings.DefaultTab == "system");
        }

        private void AppSetting_Changed(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized) return;
            _settings.LockControlsWhileLoading = ChkLockWhileLoading.IsChecked == true;
            _settings.LazyLoadCategories = ChkLazyLoad.IsChecked == true;
            _settings.ShowPresetsInFavorites = ChkShowPresetsInFavorites.IsChecked == true;
            _settings.HideWindowsModeInHeader = ChkHideWindowsModeInHeader.IsChecked == true;
            _settings.RememberWindowSize = ChkRememberWindowSize.IsChecked == true;
            _settings.EnableDiagnosticLogging = ChkEnableLogging.IsChecked == true;
            _loggingEnabled = _settings.EnableDiagnosticLogging;
            _settings.Save();
            SetLoadingState(_isLoading);
            UpdateHeaderBadge(_cachedState);
            SetStatus("App settings saved.");
        }

        private static readonly (string Name, string Hex)[] BuiltInAccents =
        {
            ("Blue", "#5B9CF6"),
            ("Rose", "#D94B75"),
            ("Amber", "#E5944D"),
            ("Sage", "#4CC38A"),
            ("Violet", "#9B8AFB"),
            ("Mono", "#EDEDED")
        };

        private static bool TryParseHexColor(string? input, out System.Windows.Media.Color color, out string normalizedHex)
        {
            color = default;
            normalizedHex = "";
            if (string.IsNullOrWhiteSpace(input)) return false;
            string s = input.Trim();
            if (!s.StartsWith("#")) s = "#" + s;
            if (s.Length != 7) return false;
            try
            {
                if (System.Windows.Media.ColorConverter.ConvertFromString(s) is System.Windows.Media.Color parsed)
                {
                    color = parsed;
                    normalizedHex = $"#{parsed.R:X2}{parsed.G:X2}{parsed.B:X2}";
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static System.Windows.Media.Color BlendColor(System.Windows.Media.Color a, System.Windows.Media.Color b, double t)
        {
            byte Lerp(byte x, byte y) => (byte)Math.Clamp(Math.Round(x + (y - x) * t), 0, 255);
            return System.Windows.Media.Color.FromRgb(Lerp(a.R, b.R), Lerp(a.G, b.G), Lerp(a.B, b.B));
        }

        private static System.Windows.Media.Color ShiftColor(System.Windows.Media.Color c, int delta)
        {
            byte Clamp(int v) => (byte)Math.Clamp(v, 0, 255);
            return System.Windows.Media.Color.FromRgb(Clamp(c.R + delta), Clamp(c.G + delta), Clamp(c.B + delta));
        }

        private void ApplyTheme(bool save)
        {
            if (!TryParseHexColor(_settings.AccentColor, out var accent, out string normAccent))
            {
                accent = System.Windows.Media.Color.FromRgb(0x5B, 0x9C, 0xF6);
                normAccent = "#5B9CF6";
                _settings.AccentColor = normAccent;
            }

            string themeMode = string.Equals(_settings.ThemeMode, "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark";
            string surfMode = (_settings.SurfaceMode ?? "neutral").ToLowerInvariant();

            System.Windows.Media.Color winBg;
            bool isLight;

            if (surfMode == "custom" && TryParseHexColor(_settings.CustomBackgroundColor, out var customBg, out string normBg))
            {
                winBg = customBg;
                _settings.CustomBackgroundColor = normBg;
                double bgLum = (0.299 * winBg.R + 0.587 * winBg.G + 0.114 * winBg.B) / 255.0;
                isLight = bgLum > 0.55;
            }
            else if (themeMode == "light")
            {
                isLight = true;
                var baseLight = System.Windows.Media.Color.FromRgb(0xF5, 0xF5, 0xF7);
                double tintT = Math.Clamp(_settings.SurfaceTintStrength, 0, 100) / 100.0 * 0.16;
                winBg = surfMode == "accent" ? BlendColor(baseLight, accent, tintT) : baseLight;
            }
            else
            {
                isLight = false;
                var baseDark = System.Windows.Media.Color.FromRgb(0x14, 0x14, 0x15);
                double tintT = Math.Clamp(_settings.SurfaceTintStrength, 0, 100) / 100.0 * 0.28;
                winBg = surfMode == "accent"
                    ? BlendColor(System.Windows.Media.Color.FromRgb(0x10, 0x10, 0x12), accent, tintT)
                    : baseDark;
            }

            // Compute accent contrast foreground & subtle tinted states
            double accentLum = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) / 255.0;
            // On Light theme, if accent is near-white (#EDEDED), darken it slightly for visibility on white cards
            var effectiveAccent = (isLight && accentLum > 0.80)
                ? System.Windows.Media.Color.FromRgb(0x27, 0x27, 0x2A)
                : accent;
            double effLum = (0.299 * effectiveAccent.R + 0.587 * effectiveAccent.G + 0.114 * effectiveAccent.B) / 255.0;
            var accentFg = effLum > 0.58
                ? System.Windows.Media.Color.FromRgb(0x11, 0x11, 0x12)
                : System.Windows.Media.Color.FromRgb(0xFF, 0xFF, 0xFF);

            Resources["AccentBrush"] = new System.Windows.Media.SolidColorBrush(effectiveAccent);
            Resources["AccentSubtleBrush"] = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromArgb((byte)(isLight ? 0x1F : 0x26), effectiveAccent.R, effectiveAccent.G, effectiveAccent.B));
            Resources["AccentBorderBrush"] = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromArgb((byte)(isLight ? 0x80 : 0x99), effectiveAccent.R, effectiveAccent.G, effectiveAccent.B));
            Resources["AccentForegroundBrush"] = new System.Windows.Media.SolidColorBrush(accentFg);

            if (isLight)
            {
                Resources["WindowBackground"] = new System.Windows.Media.SolidColorBrush(winBg);
                Resources["SidebarBackground"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, -8));
                Resources["SidebarBorder"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, -22));
                Resources["CardBackground"] = new System.Windows.Media.SolidColorBrush(BlendColor(System.Windows.Media.Color.FromRgb(0xFF, 0xFF, 0xFF), winBg, 0.18));
                Resources["CardBorder"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, -22));
                Resources["SubtleSurface"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, -4));
                Resources["ControlBackground"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, -6));
                Resources["ControlBorder"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, -28));
                Resources["ButtonHover"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, -14));
                Resources["ButtonActive"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, -20));
                Resources["NavHoverBg"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, -14));
                Resources["NavActiveBg"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xFF, 0xFF));
                Resources["SliderTrack"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, -28));
                Resources["SliderThumbFill"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x18, 0x18, 0x1B));
                Resources["ScrollThumb"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, -34));
                Resources["ScrollThumbHover"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, -56));
                Resources["TextMain"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x18, 0x18, 0x1B));
                Resources["TextSecondary"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x52, 0x52, 0x5B));
                Resources["TextDim"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x71, 0x71, 0x7A));
                Resources["WarningBg"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFE, 0xF6, 0xE7));
                Resources["WarningBorder"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE5, 0xC5, 0x8A));
                Resources["WarningText"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8A, 0x5A, 0x12));
                Resources["PositiveBg"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xEA, 0xF7, 0xF0));
                Resources["PositiveBorder"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xB5, 0xDF, 0xC7));
            }
            else
            {
                Resources["WindowBackground"] = new System.Windows.Media.SolidColorBrush(winBg);
                Resources["SidebarBackground"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, -5));
                Resources["SidebarBorder"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, +15));
                Resources["CardBackground"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, +6));
                Resources["CardBorder"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, +20));
                Resources["SubtleSurface"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, +3));
                Resources["ControlBackground"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, +14));
                Resources["ControlBorder"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, +29));
                Resources["ButtonHover"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, +22));
                Resources["ButtonActive"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, +28));
                Resources["NavHoverBg"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, +7));
                Resources["NavActiveBg"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, +13));
                Resources["SliderTrack"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, +25));
                Resources["SliderThumbFill"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xED, 0xED, 0xED));
                Resources["ScrollThumb"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, +28));
                Resources["ScrollThumbHover"] = new System.Windows.Media.SolidColorBrush(ShiftColor(winBg, +48));
                Resources["TextMain"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xED, 0xED, 0xED));
                Resources["TextSecondary"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xA1, 0xA1, 0xA6));
                Resources["TextDim"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x7C, 0x7C, 0x84));
                Resources["WarningBg"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x24, 0x1E, 0x14));
                Resources["WarningBorder"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4A, 0x3A, 0x1E));
                Resources["WarningText"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE6, 0xC3, 0x7A));
                Resources["PositiveBg"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x16, 0x22, 0x1C));
                Resources["PositiveBorder"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x26, 0x40, 0x32));
            }

            if (TxtActiveAccentHex != null) TxtActiveAccentHex.Text = normAccent;
            // Apply each border toggle independently without altering surface brightness
            Resources["SidebarDividerBrush"] = Resources["SidebarBorder"];
            if (SidebarPanel != null)
            {
                SidebarPanel.BorderThickness = _settings.ShowSidebarDivider ? new Thickness(0, 0, 1, 0) : new Thickness(0);
            }
            if (IconSidebarBrand != null)
            {
                IconSidebarBrand.Visibility = _settings.ShowSidebarIcon ? Visibility.Visible : Visibility.Collapsed;
            }
            if (TxtSidebarBrandSub != null)
            {
                TxtSidebarBrandSub.Margin = _settings.ShowSidebarIcon ? new Thickness(26, 0, 0, 14) : new Thickness(0, 0, 0, 14);
            }
            if (!_settings.ShowCardBorders)
            {
                Resources["CardBorder"] = System.Windows.Media.Brushes.Transparent;
            }
            if (!_settings.ShowControlBorders)
            {
                Resources["ControlBorder"] = System.Windows.Media.Brushes.Transparent;
                Resources["AccentBorderBrush"] = System.Windows.Media.Brushes.Transparent;
            }
            if (!_settings.ShowSectionDividers)
            {
                Resources["SidebarBorder"] = System.Windows.Media.Brushes.Transparent;
            }
            if (TxtCustomAccentHex != null && !TxtCustomAccentHex.IsKeyboardFocused) TxtCustomAccentHex.Text = normAccent;
            if (PreviewCustomAccent != null) PreviewCustomAccent.Background = new System.Windows.Media.SolidColorBrush(effectiveAccent);
            if (PreviewCustomBg != null) PreviewCustomBg.Background = new System.Windows.Media.SolidColorBrush(winBg);

            UpdateWindowTitleBarTheme();

            if (save)
            {
                _settings.Save();
                RenderAccentSwatches();
                RenderSavedThemes();
                BuildFavoritesPickerUi();
                RenderPresetsUi();
            }
        }

        private void ApplyAccentColor(string? hex, bool save)
        {
            if (TryParseHexColor(hex, out _, out string norm))
            {
                _settings.AccentColor = norm;
            }
            ApplyTheme(save);
            if (save) SetStatus($"Accent color set to {_settings.AccentColor}");
        }

        private void RbThemeMode_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || sender is not RadioButton rb || rb.Tag is not string mode) return;
            _settings.ThemeMode = mode;
            ApplyTheme(save: true);
            SetStatus($"Theme set to {(mode == "light" ? "Light" : "Dark")}");
        }

        private void AppearanceToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized) return;
            _settings.ShowCardBorders = ChkShowCardBorders.IsChecked == true;
            _settings.ShowControlBorders = ChkShowControlBorders.IsChecked == true;
            _settings.ShowSectionDividers = ChkShowSectionDividers.IsChecked == true;
            _settings.ShowSidebarDivider = ChkShowSidebarDivider.IsChecked == true;
            _settings.UseSeamlessTitleBar = ChkUseSeamlessTitleBar.IsChecked == true;
            _settings.ShowWindowBorder = ChkShowWindowBorder.IsChecked == true;
            _settings.ShowSidebarIcon = ChkShowSidebarIcon.IsChecked == true;
            ApplyTheme(save: true);
        }

        private void RbSurfaceMode_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || sender is not RadioButton rb || rb.Tag is not string mode) return;
            _settings.SurfaceMode = mode;
            if (PanelTintStrength != null)
                PanelTintStrength.Visibility = (mode == "accent") ? Visibility.Visible : Visibility.Collapsed;
            if (PanelCustomBgInput != null)
                PanelCustomBgInput.Visibility = (mode == "custom") ? Visibility.Visible : Visibility.Collapsed;
            if (mode != "custom" && _colorPickerTarget == "bg" && PanelColorPicker != null)
                PanelColorPicker.Visibility = Visibility.Collapsed;
            ApplyTheme(save: true);
            SetStatus($"Background surface set to {rb.Content}");
        }

        private void SliderTintStrength_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized || _isUpdatingUi) return;
            int val = (int)Math.Round(SliderTintStrength.Value);
            _settings.SurfaceTintStrength = Math.Clamp(val, 0, 100);
            if (TxtTintStrengthVal != null) TxtTintStrengthVal.Text = $"{_settings.SurfaceTintStrength}%";
            ApplyTheme(save: true);
        }

        private static (double h, double s, double l) RgbToHsl(System.Windows.Media.Color c)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            double l = (max + min) / 2.0;
            double d = max - min;
            if (d < 1e-6) return (0, 0, l * 100.0);
            double s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
            double h;
            if (max == r) h = ((g - b) / d + (g < b ? 6.0 : 0.0)) * 60.0;
            else if (max == g) h = ((b - r) / d + 2.0) * 60.0;
            else h = ((r - g) / d + 4.0) * 60.0;
            return (h, s * 100.0, l * 100.0);
        }

        private static System.Windows.Media.Color HslToRgb(double h, double sPercent, double lPercent)
        {
            double s = Math.Clamp(sPercent, 0, 100) / 100.0;
            double l = Math.Clamp(lPercent, 0, 100) / 100.0;
            double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
            double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
            double m = l - c / 2.0;
            double r1, g1, b1;
            if (h < 60) { r1 = c; g1 = x; b1 = 0; }
            else if (h < 120) { r1 = x; g1 = c; b1 = 0; }
            else if (h < 180) { r1 = 0; g1 = c; b1 = x; }
            else if (h < 240) { r1 = 0; g1 = x; b1 = c; }
            else if (h < 300) { r1 = x; g1 = 0; b1 = c; }
            else { r1 = c; g1 = 0; b1 = x; }
            return System.Windows.Media.Color.FromRgb(
                (byte)Math.Clamp(Math.Round((r1 + m) * 255.0), 0, 255),
                (byte)Math.Clamp(Math.Round((g1 + m) * 255.0), 0, 255),
                (byte)Math.Clamp(Math.Round((b1 + m) * 255.0), 0, 255));
        }

        private void OpenColorPicker(string target)
        {
            if (PanelColorPicker == null) return;
            if (PanelColorPicker.Visibility == Visibility.Visible && _colorPickerTarget == target)
            {
                PanelColorPicker.Visibility = Visibility.Collapsed;
                return;
            }
            _colorPickerTarget = target;
            TxtColorPickerTitle.Text = target == "bg" ? "Pick Background Color" : "Pick Accent Color";
            string hex = target == "bg" ? (_settings.CustomBackgroundColor ?? "#141415") : (_settings.AccentColor ?? "#5B9CF6");
            if (TryParseHexColor(hex, out var col, out _))
            {
                var (h, s, l) = RgbToHsl(col);
                _isUpdatingColorPicker = true;
                try
                {
                    SliderPickHue.Value = h;
                    SliderPickSat.Value = s;
                    SliderPickLight.Value = Math.Clamp(l, 5, 95);
                }
                finally { _isUpdatingColorPicker = false; }
            }
            PanelColorPicker.Visibility = Visibility.Visible;
        }

        private void PreviewCustomAccent_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => OpenColorPicker("accent");
        private void BtnPickAccentColor_Click(object sender, RoutedEventArgs e) => OpenColorPicker("accent");
        private void PreviewCustomBg_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => OpenColorPicker("bg");
        private void BtnPickBgColor_Click(object sender, RoutedEventArgs e) => OpenColorPicker("bg");
        private void BtnCloseColorPicker_Click(object sender, RoutedEventArgs e)
        {
            if (PanelColorPicker != null) PanelColorPicker.Visibility = Visibility.Collapsed;
        }

        private void SliderColorPicker_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized || _isUpdatingUi || _isUpdatingColorPicker) return;
            var col = HslToRgb(SliderPickHue.Value, SliderPickSat.Value, SliderPickLight.Value);
            string hex = $"#{col.R:X2}{col.G:X2}{col.B:X2}";
            if (_colorPickerTarget == "bg")
            {
                _settings.SurfaceMode = "custom";
                _settings.CustomBackgroundColor = hex;
                if (TxtCustomBgHex != null) TxtCustomBgHex.Text = hex;
                ApplyTheme(save: true);
            }
            else
            {
                _settings.AccentColor = hex;
                if (TxtCustomAccentHex != null) TxtCustomAccentHex.Text = hex;
                ApplyTheme(save: true);
            }
        }

        private void RenderSavedThemes()
        {
            if (PanelSavedThemes == null) return;
            PanelSavedThemes.Children.Clear();

            if (_settings.SavedThemes.Count == 0)
            {
                PanelSavedThemes.Children.Add(new TextBlock
                {
                    Text = "No saved themes yet",
                    FontSize = (double)FindResource("FontCaption"),
                    Foreground = (System.Windows.Media.Brush)FindResource("TextDim"),
                    Margin = new Thickness(0, 0, 0, 4)
                });
                return;
            }

            foreach (var theme in _settings.SavedThemes)
            {
                var t = theme;
                TryParseHexColor(t.AccentColor, out var accCol, out _);
                var bgPreviewCol = t.SurfaceMode == "custom" && TryParseHexColor(t.CustomBackgroundColor, out var cbg, out _)
                    ? cbg
                    : (t.ThemeMode == "light" ? System.Windows.Media.Color.FromRgb(0xF5, 0xF5, 0xF7) : System.Windows.Media.Color.FromRgb(0x16, 0x16, 0x18));

                var bgChip = new Border
                {
                    Width = 16,
                    Height = 16,
                    CornerRadius = new CornerRadius(4),
                    Background = new System.Windows.Media.SolidColorBrush(bgPreviewCol),
                    BorderBrush = (System.Windows.Media.Brush)FindResource("ControlBorder"),
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 8, 0),
                    Child = new System.Windows.Shapes.Ellipse
                    {
                        Width = 7,
                        Height = 7,
                        Fill = new System.Windows.Media.SolidColorBrush(accCol),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                var label = new TextBlock
                {
                    Text = t.Name,
                    FontSize = (double)FindResource("FontCaption"),
                    Foreground = (System.Windows.Media.Brush)FindResource("TextMain"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                stack.Children.Add(bgChip);
                stack.Children.Add(label);

                var btn = new Button
                {
                    Content = stack,
                    Style = (Style)FindResource("QuickButton"),
                    Padding = new Thickness(10, 6, 12, 6),
                    Margin = new Thickness(0, 0, 8, 8),
                    ToolTip = $"{t.ThemeMode} · {t.SurfaceMode} ({t.SurfaceTintStrength}%) · {t.AccentColor} (right-click to remove)"
                };
                btn.Click += (s, e) =>
                {
                    _settings.ThemeMode = t.ThemeMode;
                    _settings.SurfaceMode = t.SurfaceMode;
                    _settings.SurfaceTintStrength = t.SurfaceTintStrength;
                    _settings.CustomBackgroundColor = t.CustomBackgroundColor;
                    _settings.AccentColor = t.AccentColor;
                    _settings.ShowCardBorders = t.ShowCardBorders;
                    _settings.ShowControlBorders = t.ShowControlBorders;
                    _settings.ShowSectionDividers = t.ShowSectionDividers;
                    _settings.ShowSidebarDivider = t.ShowSidebarDivider;
                    _settings.UseSeamlessTitleBar = t.UseSeamlessTitleBar;
                    _settings.ShowWindowBorder = t.ShowWindowBorder;
                    _settings.ShowSidebarIcon = t.ShowSidebarIcon;
                    _isUpdatingUi = true;
                    try { SyncAppSettingsUi(); } finally { _isUpdatingUi = false; }
                    ApplyTheme(save: true);
                    SetStatus($"Applied theme '{t.Name}'");
                };
                btn.MouseRightButtonUp += (s, e) =>
                {
                    _settings.SavedThemes.RemoveAll(x => x.Id == t.Id);
                    _settings.Save();
                    RenderSavedThemes();
                    SetStatus($"Removed saved theme '{t.Name}'");
                    e.Handled = true;
                };
                PanelSavedThemes.Children.Add(btn);
            }
        }

        private void BtnSaveTheme_Click(object sender, RoutedEventArgs e)
        {
            string name = TxtNewThemeName?.Text.Trim() ?? "";
            if (string.IsNullOrEmpty(name))
            {
                string modeLabel = string.Equals(_settings.ThemeMode, "light", StringComparison.OrdinalIgnoreCase) ? "Light" : "Dark";
                name = $"{modeLabel} {_settings.AccentColor}";
            }
            _settings.SavedThemes.Add(new SavedTheme
            {
                Name = name,
                ThemeMode = _settings.ThemeMode,
                SurfaceMode = _settings.SurfaceMode,
                SurfaceTintStrength = _settings.SurfaceTintStrength,
                CustomBackgroundColor = _settings.CustomBackgroundColor,
                AccentColor = _settings.AccentColor,
                ShowCardBorders = _settings.ShowCardBorders,
                ShowControlBorders = _settings.ShowControlBorders,
                ShowSectionDividers = _settings.ShowSectionDividers,
                ShowSidebarDivider = _settings.ShowSidebarDivider,
                UseSeamlessTitleBar = _settings.UseSeamlessTitleBar,
                ShowWindowBorder = _settings.ShowWindowBorder,
                ShowSidebarIcon = _settings.ShowSidebarIcon
            });
            _settings.Save();
            if (TxtNewThemeName != null) TxtNewThemeName.Text = "";
            RenderSavedThemes();
            SetStatus($"Saved theme '{name}'");
        }

        private void TxtCustomBgHex_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (PreviewCustomBg == null || TxtCustomBgHex == null) return;
            if (TryParseHexColor(TxtCustomBgHex.Text, out var col, out _))
            {
                PreviewCustomBg.Background = new System.Windows.Media.SolidColorBrush(col);
            }
        }

        private void BtnApplyCustomBg_Click(object sender, RoutedEventArgs e)
        {
            if (TxtCustomBgHex == null) return;
            if (!TryParseHexColor(TxtCustomBgHex.Text, out _, out string norm))
            {
                SetStatus("Enter a valid hex background color (e.g. #121820 or #F4F1EA)");
                return;
            }
            _settings.SurfaceMode = "custom";
            _settings.CustomBackgroundColor = norm;
            ApplyTheme(save: true);
            SetStatus($"Background color set to {norm}");
        }

        private void RenderAccentSwatches()
        {
            if (PanelAccentSwatches == null) return;
            PanelAccentSwatches.Children.Clear();

            string current = _settings.AccentColor ?? "#5B9CF6";

            void AddSwatch(string label, string hex, bool isCustom)
            {
                if (!TryParseHexColor(hex, out var col, out string norm)) return;
                bool isSelected = string.Equals(norm, current, StringComparison.OrdinalIgnoreCase);

                var dot = new System.Windows.Shapes.Ellipse
                {
                    Width = 14,
                    Height = 14,
                    Fill = new System.Windows.Media.SolidColorBrush(col),
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var text = new TextBlock
                {
                    Text = label,
                    FontSize = (double)FindResource("FontCaption"),
                    Foreground = (System.Windows.Media.Brush)FindResource(isSelected ? "TextMain" : "TextSecondary"),
                    FontWeight = isSelected ? FontWeights.Medium : FontWeights.Normal,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                stack.Children.Add(dot);
                stack.Children.Add(text);

                var btn = new Button
                {
                    Content = stack,
                    Style = (Style)FindResource("QuickButton"),
                    Padding = new Thickness(10, 6, 12, 6),
                    Margin = new Thickness(0, 0, 8, 8),
                    ToolTip = isCustom ? $"{norm} (right-click to remove)" : $"{label} ({norm})"
                };

                if (isSelected)
                {
                    btn.BorderBrush = (System.Windows.Media.Brush)FindResource("AccentBorderBrush");
                    btn.Background = (System.Windows.Media.Brush)FindResource("AccentSubtleBrush");
                }

                btn.Click += (s, e) => ApplyAccentColor(norm, save: true);

                if (isCustom)
                {
                    btn.MouseRightButtonUp += (s, e) =>
                    {
                        _settings.CustomAccentColors.RemoveAll(x => string.Equals(x, norm, StringComparison.OrdinalIgnoreCase));
                        _settings.Save();
                        RenderAccentSwatches();
                        SetStatus($"Removed custom accent {norm}");
                        e.Handled = true;
                    };
                }

                PanelAccentSwatches.Children.Add(btn);
            }

            foreach (var (name, hex) in BuiltInAccents)
            {
                AddSwatch(name, hex, isCustom: false);
            }
            foreach (var customHex in _settings.CustomAccentColors)
            {
                AddSwatch(customHex.ToUpperInvariant(), customHex, isCustom: true);
            }
        }

        private void TxtCustomAccentHex_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (PreviewCustomAccent == null || TxtCustomAccentHex == null) return;
            if (TryParseHexColor(TxtCustomAccentHex.Text, out var col, out _))
            {
                PreviewCustomAccent.Background = new System.Windows.Media.SolidColorBrush(col);
            }
        }

        private void BtnAddCustomAccent_Click(object sender, RoutedEventArgs e)
        {
            if (TxtCustomAccentHex == null) return;
            if (!TryParseHexColor(TxtCustomAccentHex.Text, out _, out string norm))
            {
                SetStatus("Enter a valid hex color (e.g. #4F9CF9)");
                return;
            }

            bool isBuiltIn = BuiltInAccents.Any(b => string.Equals(b.Hex, norm, StringComparison.OrdinalIgnoreCase));
            if (!isBuiltIn && !_settings.CustomAccentColors.Contains(norm, StringComparer.OrdinalIgnoreCase))
            {
                _settings.CustomAccentColors.Add(norm);
            }
            ApplyAccentColor(norm, save: true);
        }

        private void UpdateHeaderBadge(MonitorStateSnapshot data)
        {
            if (data == null || !data.Connected) return;
            string hdrTag = data.WindowsHdr ? "HDR" : "SDR";
            string winStr = $"{data.Width}×{data.Height} @ {data.RefreshRate}Hz";
            string scalerStr = (data.HwResWidth > 0 && data.HwResHeight > 0 && data.VerticalFreqX100 > 0)
                ? $"{data.HwResWidth}×{data.HwResHeight} @ {(data.VerticalFreqX100 / 100.0).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}Hz"
                : winStr;

            TxtSidebarMonitorInfo.Foreground = (System.Windows.Media.Brush)FindResource("TextSecondary");
            if (_settings.HideWindowsModeInHeader)
            {
                TxtSidebarMonitorInfo.Text = $"Scaler: {scalerStr}";
            }
            else
            {
                TxtSidebarMonitorInfo.Text = $"Scaler: {scalerStr}\nWin: {winStr} {hdrTag}";
            }
        }

        private void RbDefaultTab_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || sender is not RadioButton rb || rb.Tag is not string tag) return;
            _settings.DefaultTab = tag;
            _settings.Save();
            SetStatus($"Default startup category set to: {rb.Content}");
        }

        private void FavCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || sender is not CheckBox cb || cb.Tag is not string key) return;
            if (cb.IsChecked == true)
            {
                if (!_settings.FavoriteIds.Contains(key, StringComparer.OrdinalIgnoreCase))
                    _settings.FavoriteIds.Add(key);
            }
            else
            {
                _settings.FavoriteIds.RemoveAll(x => string.Equals(x, key, StringComparison.OrdinalIgnoreCase));
            }
            _settings.Save();
            SetStatus($"Favorites updated ({_settings.FavoriteIds.Count} items).");
        }
        #endregion

        #region Custom Presets Engine & Editor
        private void BtnGoToPresets_Click(object sender, RoutedEventArgs e)
        {
            _activeTab = "presets";
            SelectSidebarTab("presets");
            ApplyTabVisibility("presets");
        }

        private void RenderPresetsUi()
        {
            PanelQuickPresetsStrip.Children.Clear();
            PanelPresetsList.Children.Clear();

            var accentStyle = (Style)FindResource("AccentButton");
            var presetChipStyle = (Style)FindResource("PresetChipButton");
            var quickStyle = (Style)FindResource("QuickButton");
            var cardStyle = (Style)FindResource("CardPanel");
            var bodyFont = (double)FindResource("FontBody");
            var captionFont = (double)FindResource("FontCaption");

            foreach (var preset in _settings.Presets)
            {
                var p = preset;

                // 1. Compact one-click button for Favorites Quick Presets strip (quiet chip, no emoji)
                var stripBtn = new Button
                {
                    Content = p.Name,
                    Style = presetChipStyle,
                    Margin = new Thickness(0, 0, 8, 8),
                    ToolTip = p.BuildSummary()
                };
                stripBtn.Click += async (s, e) => await ApplyPresetAsync(p);
                PanelQuickPresetsStrip.Children.Add(stripBtn);

                // 2. Full card for Presets management tab
                var card = new Border { Style = cardStyle };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                infoStack.Children.Add(new TextBlock
                {
                    Text = p.Name,
                    FontSize = bodyFont,
                    FontWeight = FontWeights.Medium,
                    Foreground = (System.Windows.Media.Brush)FindResource("TextMain")
                });
                infoStack.Children.Add(new TextBlock
                {
                    Text = p.BuildSummary(),
                    FontSize = captionFont,
                    Foreground = (System.Windows.Media.Brush)FindResource("TextDim"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 3, 12, 0)
                });
                Grid.SetColumn(infoStack, 0);
                grid.Children.Add(infoStack);

                var btnStack = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var secondaryStyle = (Style)FindResource("SecondaryButton");

                var btnApply = new Button { Content = "Apply", Style = accentStyle, Margin = new Thickness(0, 0, 8, 0) };
                btnApply.Click += async (s, e) => await ApplyPresetAsync(p);
                btnStack.Children.Add(btnApply);

                var btnEdit = new Button { Content = "Edit", Style = secondaryStyle, Margin = new Thickness(0, 0, 8, 0) };
                btnEdit.Click += (s, e) => OpenPresetEditor(p, p);
                btnStack.Children.Add(btnEdit);

                var btnDelete = new Button { Content = "Delete", Style = secondaryStyle, Foreground = (System.Windows.Media.Brush)FindResource("StatusNegative"), Margin = new Thickness(0) };
                btnDelete.Click += (s, e) =>
                {
                    _settings.Presets.RemoveAll(x => x.Id == p.Id);
                    _settings.Save();
                    if (_editingPresetId == p.Id) BorderPresetEditor.Visibility = Visibility.Collapsed;
                    RenderPresetsUi();
                    SetStatus($"Deleted preset '{p.Name}'.");
                };
                btnStack.Children.Add(btnDelete);

                Grid.SetColumn(btnStack, 1);
                grid.Children.Add(btnStack);
                card.Child = grid;
                PanelPresetsList.Children.Add(card);
            }

            if (_settings.Presets.Count == 0)
            {
                PanelPresetsList.Children.Add(new TextBlock
                {
                    Text = "No presets yet. Click '+ New Preset' or 'Capture From Current Monitor State' to create one.",
                    FontSize = captionFont,
                    Foreground = (System.Windows.Media.Brush)FindResource("TextDim"),
                    Margin = new Thickness(0, 4, 0, 12)
                });
            }

            CardQuickPresets.Visibility = (_activeTab == "favorites" && _settings.ShowPresetsInFavorites && _settings.Presets.Count > 0)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private async Task ApplyPresetAsync(UserPreset preset)
        {
            if (_dualModeSwitchInProgress) return;

            preset.MigrateLegacyFields();
            Log($"Applying preset '{preset.Name}': {preset.BuildSummary()}");
            CancelActiveRefresh();
            CancelPendingDisplayChange();
            SetLoadingState(true);

            bool hasDualMode = preset.Settings.TryGetValue("dualmode", out uint targetDm);
            bool changingDualMode = hasDualMode &&
                (!_loadedFeatures.Contains("dualmode") || _cachedState.DualMode != targetDm);

            if (changingDualMode)
            {
                _dualModeSwitchInProgress = true;
            }

            try
            {
                // Step 1: If Dual-Mode is changing, switch it FIRST and wait for DP PHY + target resolution + scaler settle
                if (changingDualMode)
                {
                    string dmLabel = targetDm == 1 ? "FHD @ 320Hz" : "4K @ 160Hz";
                    SetStatus($"Preset '{preset.Name}': switching Dual-Mode to {dmLabel}...");
                    bool dmOk = await SendVcpAsync(DdcciHelper.VCP_DUAL_MODE, targetDm, $"Preset '{preset.Name}': waiting for {dmLabel}...");
                    if (dmOk)
                    {
                        await Task.Delay(2200);
                        await _ddcGate.WaitAsync();
                        try
                        {
                            _ddcci.InvalidateHandle();
                            var deadline = DateTime.UtcNow.AddSeconds(12);
                            while (DateTime.UtcNow < deadline)
                            {
                                bool ready = await Task.Run(() => _ddcci.ProbeReady(CancellationToken.None, expectedDualMode: targetDm));
                                if (ready) break;
                                await Task.Delay(350);
                            }
                        }
                        finally
                        {
                            _ddcGate.Release();
                        }

                        // Let the KTC scaler finish its internal post-mode-switch profile restore before writing DAC/Brightness
                        SetStatus($"Preset '{preset.Name}': stabilizing monitor...");
                        await Task.Delay(1100);
                    }
                }

                // Step 2: Apply remaining VCP settings in hardware-safe ApplyOrder
                var cmds = new List<(byte code, uint val, int settleMs)>();
                foreach (var def in PresetSettingCatalog.All.OrderBy(d => d.ApplyOrder))
                {
                    if (def.Key == "dualmode" || def.Key == "fhdinteger" || !def.VcpCode.HasValue) continue;
                    if (!preset.Settings.TryGetValue(def.Key, out uint val)) continue;
                    if (def.RequiresEur102 && !_cachedState.IsEur102Firmware) continue;
                    if (def.IsNumeric) val = Math.Clamp(val, def.Min, def.Max);
                    cmds.Add((def.VcpCode.Value, val, def.SettleMs));
                }

                if (cmds.Count > 0)
                {
                    SetStatus($"Preset '{preset.Name}': applying {cmds.Count} setting(s)...");
                    await _ddcGate.WaitAsync();
                    try
                    {
                        await Task.Run(() =>
                        {
                            foreach (var (code, val, settleMs) in cmds)
                            {
                                _ddcci.SetVcp(code, val);
                                Thread.Sleep(settleMs);
                            }

                            // Verify critical registers stuck; retry any mismatched ones once after a short settle
                            var retry = new List<(byte code, uint val, int settleMs)>();
                            foreach (var item in cmds)
                            {
                                if (_ddcci.GetVcp(item.code, out uint actual) && actual != item.val)
                                {
                                    Log($"Preset verify mismatch on 0x{item.code:X2}: expected={item.val}, actual={actual} -> retrying.");
                                    retry.Add(item);
                                }
                            }

                            if (retry.Count > 0)
                            {
                                Thread.Sleep(250);
                                foreach (var (code, val, settleMs) in retry)
                                {
                                    _ddcci.SetVcp(code, val);
                                    Thread.Sleep(settleMs);
                                }
                            }
                        });
                    }
                    finally
                    {
                        _ddcGate.Release();
                    }
                }

                // Step 3: Apply Crisp 2×2 Integer Scaling (FHD 320Hz) if explicitly specified in preset
                bool hasExplicitFhdInt = preset.Settings.TryGetValue("fhdinteger", out uint targetFhdInt);
                if (hasExplicitFhdInt)
                {
                    bool enableInt = targetFhdInt == 1;
                    if (changingDualMode) await Task.Delay(500);
                    SetStatus($"Preset '{preset.Name}': setting FHD 320Hz scaling to {(enableInt ? "Crisp 2×2 Integer" : "Stock Bilinear")}...");
                    HspOperationResult hspRes;
                    await _ddcGate.WaitAsync();
                    try
                    {
                        hspRes = await Task.Run(() => _hsp.SetIntegerScaling(enableInt));
                        if (hspRes.Status == HspModeStatus.AdminRequired)
                        {
                            var mode = DdcciHelper.GetDisplayMode(_ddcci.SelectedDeviceName);
                            if (mode.width == 1920 && mode.height == 1080)
                                hspRes = await RunElevatedKtcFhdIntegerAsync(enableInt);
                        }
                    }
                    finally
                    {
                        _ddcGate.Release();
                    }
                    ApplyHspResultToUi(hspRes);
                }

                // Step 4: Invalidate cache and refresh active tab if it shows monitor controls
                _loadedFeatures.Clear();
                if (_activeTab != "presets" && _activeTab != "appsettings")
                {
                    await LoadForActiveTabAsync(forceReload: true, forceReEnumerate: false);
                }
                else
                {
                    SetLoadingState(false);
                }

                SetStatus($"Preset '{preset.Name}' applied.");
                Log($"Preset '{preset.Name}' applied successfully.");

                if (!hasExplicitFhdInt && hasDualMode && targetDm == 1 && _settings.AutoApplyFhdIntegerScaling)
                {
                    ScheduleAutoFhdIntegerApply(1500);
                }
            }
            catch (Exception ex)
            {
                Log($"ApplyPresetAsync EXCEPTION: {ex}");
                SetLoadingState(false);
                SetStatus($"Preset error: {ex.Message}");
            }
            finally
            {
                if (changingDualMode)
                {
                    _lastDualModeCompleteUtc = DateTime.UtcNow;
                    _dualModeSwitchInProgress = false;
                }
            }
        }

        private void BtnNewPreset_Click(object sender, RoutedEventArgs e)
        {
            OpenPresetEditor(null, new UserPreset { Name = $"Preset {_settings.Presets.Count + 1}" });
        }

        private async void BtnCapturePreset_Click(object sender, RoutedEventArgs e)
        {
            SetLoadingState(true);
            SetStatus("Reading current monitor state for preset...");
            try
            {
                var keys = new HashSet<string>
                {
                    "dualmode", "brightness", "contrast", "overdrive", "dac",
                    "localdimming", "sync", "lag", "hdr", "profmode", "colortemp", "lowblue"
                };

                MonitorStateSnapshot? snap = null;
                HspOperationResult? hspSnap = null;
                await _ddcGate.WaitAsync();
                try
                {
                    snap = await Task.Run(() =>
                    {
                        if (!_ddcci.IsConnected) _ddcci.RefreshMonitors(CancellationToken.None, maxEnumAttempts: 2);
                        return _ddcci.ReadFeatureKeys(keys, _cachedState, CancellationToken.None);
                    });
                    if (snap != null && snap.Connected && snap.DualMode == 1)
                    {
                        hspSnap = await Task.Run(() => _hsp.GetStatus());
                    }
                }
                finally { _ddcGate.Release(); }

                SetLoadingState(false);
                if (snap == null || !snap.Connected)
                {
                    SetStatus("Could not read monitor state. Check connection.");
                    return;
                }

                _cachedState = snap;
                var captured = new UserPreset
                {
                    Name = snap.DualMode == 1 ? "Captured FHD 320Hz" : "Captured 4K 160Hz",
                    Settings = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["dualmode"] = snap.DualMode,
                        ["brightness"] = snap.Brightness,
                        ["contrast"] = snap.Contrast,
                        ["overdrive"] = snap.Overdrive,
                        ["dac"] = snap.Dac,
                        ["localdimming"] = snap.LocalDimming,
                        ["sync"] = snap.AdaptiveSync,
                        ["lag"] = snap.LowInputLag,
                        ["hdr"] = snap.Hdr,
                        ["profmode"] = snap.ProfMode,
                        ["colortemp"] = snap.ColorTemp == 0 ? 5u : snap.ColorTemp,
                        ["lowblue"] = snap.LowBlue
                    }
                };
                if (hspSnap?.Status == HspModeStatus.IntegerNearestActive)
                    captured.Settings["fhdinteger"] = 1;
                else if (hspSnap?.Status == HspModeStatus.BilinearStock)
                    captured.Settings["fhdinteger"] = 0;

                OpenPresetEditor(null, captured);
                SetStatus("Captured current monitor settings into editor.");
            }
            catch (Exception ex)
            {
                SetLoadingState(false);
                SetStatus($"Capture error: {ex.Message}");
            }
        }

        private void OpenPresetEditor(UserPreset? existing, UserPreset values)
        {
            values.MigrateLegacyFields();
            _editingPresetId = existing?.Id;
            TxtPresetEditorTitle.Text = existing == null ? "New Preset" : $"Edit Preset: {existing.Name}";
            TxtPresetName.Text = values.Name;

            _editingPresetSettings.Clear();
            foreach (var kv in values.Settings)
            {
                if (PresetSettingCatalog.Find(kv.Key) != null)
                    _editingPresetSettings[kv.Key] = kv.Value;
            }

            RenderPresetEditorRows();
            BorderPresetEditor.Visibility = Visibility.Visible;
            MainScrollViewer.ScrollToBottom();
        }

        private void RenderPresetEditorRows()
        {
            if (PanelPresetSettingRows == null || CmbAddPresetSetting == null) return;
            PanelPresetSettingRows.Children.Clear();

            var comboStyle = (Style)FindResource("DarkComboBox");
            var textBoxStyle = (Style)FindResource("DarkTextBox");
            var quickStyle = (Style)FindResource("QuickButton");
            var bodyFont = (double)FindResource("FontBody");
            var captionFont = (double)FindResource("FontCaption");

            int rendered = 0;
            foreach (var def in PresetSettingCatalog.All)
            {
                if (!_editingPresetSettings.TryGetValue(def.Key, out uint currentVal)) continue;
                rendered++;
                var d = def;

                var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var labelStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                labelStack.Children.Add(new TextBlock
                {
                    Text = d.Name,
                    FontSize = bodyFont,
                    Foreground = (System.Windows.Media.Brush)FindResource("TextMain"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                labelStack.Children.Add(new TextBlock
                {
                    Text = d.Category,
                    FontSize = 11,
                    Foreground = (System.Windows.Media.Brush)FindResource("TextDim")
                });
                Grid.SetColumn(labelStack, 0);
                row.Children.Add(labelStack);

                if (d.IsNumeric)
                {
                    var numGrid = new Grid { VerticalAlignment = VerticalAlignment.Center };
                    numGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                    numGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var tb = new TextBox
                    {
                        Style = textBoxStyle,
                        Text = currentVal.ToString(),
                        FontFamily = (System.Windows.Media.FontFamily)FindResource("FontMono"),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    tb.TextChanged += (s, e) =>
                    {
                        if (uint.TryParse(tb.Text.Trim(), out uint parsed))
                            _editingPresetSettings[d.Key] = Math.Clamp(parsed, d.Min, d.Max);
                    };
                    Grid.SetColumn(tb, 0);
                    numGrid.Children.Add(tb);

                    var rangeHint = new TextBlock
                    {
                        Text = $"({d.Min}–{d.Max}{d.UnitSuffix})",
                        FontSize = captionFont,
                        Foreground = (System.Windows.Media.Brush)FindResource("TextDim"),
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(8, 0, 0, 0)
                    };
                    Grid.SetColumn(rangeHint, 1);
                    numGrid.Children.Add(rangeHint);

                    Grid.SetColumn(numGrid, 1);
                    row.Children.Add(numGrid);
                }
                else
                {
                    var cmb = new ComboBox
                    {
                        Style = comboStyle,
                        Margin = new Thickness(0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    int selIdx = 0;
                    for (int i = 0; i < d.Options.Length; i++)
                    {
                        var opt = d.Options[i];
                        cmb.Items.Add(new ComboBoxItem { Content = opt.Label, Tag = opt.Value });
                        if (opt.Value == currentVal || (d.Key == "colortemp" && currentVal == 0 && opt.Value == 5))
                            selIdx = i;
                    }
                    cmb.SelectedIndex = selIdx;
                    cmb.SelectionChanged += (s, e) =>
                    {
                        if (cmb.SelectedItem is ComboBoxItem item && item.Tag is uint v)
                            _editingPresetSettings[d.Key] = v;
                    };
                    Grid.SetColumn(cmb, 1);
                    row.Children.Add(cmb);
                }

                var btnRemove = new Button
                {
                    Content = "×",
                    Style = quickStyle,
                    Margin = new Thickness(8, 0, 0, 0),
                    Padding = new Thickness(9, 4, 9, 4),
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = $"Remove {d.Name} from preset"
                };
                btnRemove.Click += (s, e) =>
                {
                    _editingPresetSettings.Remove(d.Key);
                    RenderPresetEditorRows();
                };
                Grid.SetColumn(btnRemove, 2);
                row.Children.Add(btnRemove);

                PanelPresetSettingRows.Children.Add(row);
            }

            if (rendered == 0)
            {
                PanelPresetSettingRows.Children.Add(new TextBlock
                {
                    Text = "No settings added yet — pick a setting below and click '+ Add Setting'.",
                    FontSize = captionFont,
                    Foreground = (System.Windows.Media.Brush)FindResource("TextDim"),
                    Margin = new Thickness(0, 2, 0, 6)
                });
            }

            // Populate "Add Setting" dropdown with all remaining settings not yet in this preset
            CmbAddPresetSetting.Items.Clear();
            foreach (var def in PresetSettingCatalog.All)
            {
                if (_editingPresetSettings.ContainsKey(def.Key)) continue;
                CmbAddPresetSetting.Items.Add(new ComboBoxItem
                {
                    Content = $"{def.Category} · {def.Name}",
                    Tag = def.Key
                });
            }
            if (CmbAddPresetSetting.Items.Count > 0)
            {
                CmbAddPresetSetting.SelectedIndex = 0;
                CmbAddPresetSetting.IsEnabled = true;
            }
            else
            {
                CmbAddPresetSetting.Items.Add(new ComboBoxItem { Content = "(All settings added)", Tag = "" });
                CmbAddPresetSetting.SelectedIndex = 0;
                CmbAddPresetSetting.IsEnabled = false;
            }
        }

        private void BtnAddPresetSetting_Click(object sender, RoutedEventArgs e)
        {
            if (CmbAddPresetSetting?.SelectedItem is not ComboBoxItem item) return;
            string key = item.Tag?.ToString() ?? "";
            var def = PresetSettingCatalog.Find(key);
            if (def == null) return;

            _editingPresetSettings[def.Key] = def.DefaultValue;
            RenderPresetEditorRows();
        }

        private void BtnSavePresetEditor_Click(object sender, RoutedEventArgs e)
        {
            string name = TxtPresetName.Text.Trim();
            if (string.IsNullOrEmpty(name)) name = "Custom Preset";

            var target = _editingPresetId != null
                ? _settings.Presets.FirstOrDefault(x => x.Id == _editingPresetId)
                : null;

            if (target == null)
            {
                target = new UserPreset();
                _settings.Presets.Add(target);
            }

            target.Name = name;
            target.MigrateLegacyFields();
            target.Settings = new Dictionary<string, uint>(_editingPresetSettings, StringComparer.OrdinalIgnoreCase);

            _settings.Save();
            BorderPresetEditor.Visibility = Visibility.Collapsed;
            _editingPresetId = null;
            RenderPresetsUi();
            SetStatus($"Saved preset '{target.Name}'.");
        }

        private void BtnCancelPresetEditor_Click(object sender, RoutedEventArgs e)
        {
            BorderPresetEditor.Visibility = Visibility.Collapsed;
            _editingPresetId = null;
        }
        #endregion

        #region Custom Saved Slider Quick Values
        private void RenderAllCustomSliderButtons()
        {
            RenderCustomSliderRow("brightness", CustomQuickBrightness, v => $"{v}%", ApplyQuickBrightnessAsync);
            RenderCustomSliderRow("contrast", CustomQuickContrast, v => $"{v}%", ApplyQuickContrastAsync);
            RenderCustomSliderRow("blackeq", CustomQuickBlackEq, v => $"{v}", ApplyQuickBlackEqAsync);
            RenderCustomSliderRow("sharpness", CustomQuickSharpness, v => $"{v * 10}%", ApplyQuickSharpnessAsync);
            RenderCustomSliderRow("volume", CustomQuickVolume, v => $"{v}%", ApplyQuickVolumeAsync);
        }

        private void RenderCustomSliderRow(string key, StackPanel container, Func<uint, string> formatLabel, Func<uint, Task> onClick)
        {
            if (container == null) return;
            container.Children.Clear();

            if (!_settings.CustomSliderValues.TryGetValue(key, out var values) || values.Count == 0) return;

            var style = (Style)FindResource("CustomQuickButton");
            foreach (uint val in values)
            {
                uint captured = val;
                var btn = new Button
                {
                    Content = formatLabel(captured),
                    Style = style,
                    ToolTip = "Custom saved value (right-click to remove)"
                };
                btn.Click += async (s, e) => await onClick(captured);
                btn.MouseRightButtonUp += (s, e) =>
                {
                    if (_settings.CustomSliderValues.TryGetValue(key, out var list))
                    {
                        list.Remove(captured);
                        _settings.Save();
                        RenderAllCustomSliderButtons();
                        SetStatus($"Removed saved {key} value ({formatLabel(captured)}).");
                    }
                    e.Handled = true;
                };
                container.Children.Add(btn);
            }
        }

        private void BtnSaveCustomSlider_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string key) return;

            uint val = key switch
            {
                "brightness" => (uint)Math.Round(SliderBrightness.Value),
                "contrast" => (uint)Math.Round(SliderContrast.Value),
                "blackeq" => (uint)Math.Round(SliderBlackEq.Value),
                "sharpness" => (uint)Math.Round(SliderSharpness.Value),
                "volume" => (uint)Math.Round(SliderVolume.Value),
                _ => 0
            };

            if (!_settings.CustomSliderValues.TryGetValue(key, out var list))
            {
                list = new List<uint>();
                _settings.CustomSliderValues[key] = list;
            }

            if (!list.Contains(val))
            {
                list.Add(val);
                list.Sort();
                _settings.Save();
                RenderAllCustomSliderButtons();
                string label = key == "sharpness" ? $"{val * 10}%" : (key == "blackeq" ? $"{val}" : $"{val}%");
                SetStatus($"Saved custom {key} value: {label} (right-click pill to remove).");
            }
            else
            {
                SetStatus($"Value already saved for {key}.");
            }
        }
        #endregion

        #region Data Loading (Selective / Lazy, Cancellable, Lockable)
        private async Task WaitForMonitorAndReloadAsync(string statusMsg, CancellationToken externalCt = default)
        {
            CancelActiveRefresh();
            var cts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
            _refreshCts = cts;
            var ct = cts.Token;

            _loadedFeatures.Clear();
            SetLoadingState(true);
            SetStatus(statusMsg);
            Log($"WaitForMonitorAndReloadAsync started: {statusMsg}");

            bool ready = false;
            var deadline = DateTime.UtcNow.AddSeconds(10);

            await _ddcGate.WaitAsync(ct);
            try
            {
                _ddcci.InvalidateHandle();
                while (!ct.IsCancellationRequested && DateTime.UtcNow < deadline)
                {
                    ready = await Task.Run(() => _ddcci.ProbeReady(ct), ct);
                    if (ready) break;
                    await Task.Delay(400, ct);
                }
            }
            catch (OperationCanceledException)
            {
                SetLoadingState(false);
                return;
            }
            finally
            {
                _ddcGate.Release();
            }

            if (ct.IsCancellationRequested)
            {
                SetLoadingState(false);
                return;
            }

            Log($"WaitForMonitorAndReloadAsync probe result: ready={ready}");
            await LoadForActiveTabAsync(forceReload: true, forceReEnumerate: !ready);
        }

        private async Task LoadForActiveTabAsync(bool forceReload, bool forceReEnumerate, bool strictPreferred = false)
        {
            if (forceReload)
            {
                _loadedFeatures.Clear();
            }

            var targetKeys = _settings.LazyLoadCategories
                ? new HashSet<string>(GetFeatureKeysForTab(_activeTab), StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(_discoveredCards.Select(c => c.Key), StringComparer.OrdinalIgnoreCase);

            // If we opened AppSettings on startup, just connect & query display mode with 0 VCP reads
            if (targetKeys.Count == 0 && !forceReEnumerate)
            {
                SetLoadingState(false);
                return;
            }

            var missingKeys = forceReload
                ? targetKeys
                : new HashSet<string>(targetKeys.Where(k => !_loadedFeatures.Contains(k)), StringComparer.OrdinalIgnoreCase);

            if (missingKeys.Count == 0 && !forceReEnumerate && _ddcci.IsConnected)
            {
                SetLoadingState(false);
                return;
            }

            CancelActiveRefresh();
            var cts = new CancellationTokenSource();
            _refreshCts = cts;
            var ct = cts.Token;
            int myGen = Interlocked.Increment(ref _refreshGeneration);

            SetLoadingState(true);
            SetStatus(missingKeys.Count > 0
                ? $"Reading {_activeTab} settings ({missingKeys.Count} items)..."
                : "Connecting to KTC monitor...");
            StopAllDebounceTimers();

            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                MonitorStateSnapshot? data = null;

                await _ddcGate.WaitAsync(ct);
                try
                {
                    data = await Task.Run(() =>
                    {
                        if (forceReEnumerate || !_ddcci.IsConnected)
                        {
                            _ddcci.RefreshMonitors(ct, maxEnumAttempts: 3, strictPreferred: strictPreferred);
                        }
                        return _ddcci.ReadFeatureKeys(missingKeys, _cachedState, ct);
                    }, ct);
                }
                finally
                {
                    _ddcGate.Release();
                }

                sw.Stop();
                if (ct.IsCancellationRequested || myGen != _refreshGeneration) return;

                RefreshMonitorSelectorUi();

                if (data == null || !data.Connected)
                {
                    var negBrush = (System.Windows.Media.Brush)FindResource("StatusNegative");
                    TxtSidebarMonitorInfo.Text = "Not detected\nCheck DDC/CI";
                    TxtSidebarMonitorInfo.Foreground = negBrush;
                    SetStatus("Monitor not responding. Click Refresh to retry");
                    SetLoadingState(false);
                    return;
                }

                _cachedState = data;
                foreach (var k in missingKeys) _loadedFeatures.Add(k);

                ApplyStateToUi(data, missingKeys);

                Log($"Loaded {missingKeys.Count} feature(s) for tab '{_activeTab}' in {sw.ElapsedMilliseconds}ms ({data.DisplayModeStr}, winHdr={data.WindowsHdr}, br={data.Brightness}, hdr={data.Hdr}, prof={data.ProfMode}, preset={data.Preset}).");
                SetStatus($"Ready — {data.DisplayModeStr} ({sw.ElapsedMilliseconds}ms)");
                SetLoadingState(false);
            }
            catch (OperationCanceledException)
            {
                Log($"LoadForActiveTabAsync (gen {myGen}) cancelled.");
                if (myGen == _refreshGeneration) SetLoadingState(false);
            }
            catch (Exception ex)
            {
                Log($"LoadForActiveTabAsync EXCEPTION: {ex}");
                SetLoadingState(false);
                SetStatus($"Load error: {ex.Message}");
            }
        }

        private void RefreshMonitorSelectorUi()
        {
            if (CmbMonitorSelector == null) return;
            var monitors = _ddcci.DetectedMonitors;
            string? activeId = _ddcci.SelectedMonitorId;
            string? activeDev = _ddcci.SelectedDeviceName;

            _isUpdatingMonitorList = true;
            try
            {
                CmbMonitorSelector.ItemsSource = monitors;
                MonitorEntry? selected = null;
                if (!string.IsNullOrEmpty(activeId))
                {
                    selected = monitors.FirstOrDefault(m => string.Equals(m.Id, activeId, StringComparison.OrdinalIgnoreCase));
                }
                if (selected == null && !string.IsNullOrEmpty(activeDev))
                {
                    selected = monitors.FirstOrDefault(m => m.IsCompatible && string.Equals(m.DeviceName, activeDev, StringComparison.OrdinalIgnoreCase));
                }
                if (selected == null && !string.IsNullOrEmpty(_settings.SelectedMonitorId))
                {
                    selected = monitors.FirstOrDefault(m => string.Equals(m.Id, _settings.SelectedMonitorId, StringComparison.OrdinalIgnoreCase));
                }
                CmbMonitorSelector.SelectedItem = selected;
            }
            finally
            {
                _isUpdatingMonitorList = false;
            }
        }

        private async void CmbMonitorSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingMonitorList || _dualModeSwitchInProgress) return;
            if (CmbMonitorSelector.SelectedItem is not MonitorEntry entry || !entry.IsCompatible) return;

            if (_ddcci.IsConnected && string.Equals(entry.Id, _ddcci.SelectedMonitorId, StringComparison.OrdinalIgnoreCase))
                return;

            _settings.SelectedMonitorId = entry.Id;
            _settings.Save();
            _ddcci.SetPreferredMonitor(entry.Id, entry.DeviceName);
            _ddcci.InvalidateHandle();

            Log($"User switched target monitor to: {entry.FriendlyName} ({entry.DeviceName}, id={entry.Id})");
            SetStatus($"Switching to {entry.FriendlyName} ({entry.ShortDevice})...");
            await LoadForActiveTabAsync(forceReload: true, forceReEnumerate: true, strictPreferred: true);
        }

        private void ApplyStateToUi(MonitorStateSnapshot data, ISet<string> updatedKeys)
        {
            _isUpdatingUi = true;
            try
            {
                UpdateHeaderBadge(data);

                bool Has(string key) => updatedKeys.Contains(key);

                // Display
                if (Has("brightness"))
                {
                    _pendingBrightness = data.Brightness;
                    if (data.Brightness > 0 || SliderBrightness.Value == 0)
                    {
                        SliderBrightness.Value = data.Brightness;
                        TxtBrightnessVal.Text = $"{data.Brightness}%";
                    }
                }
                if (Has("contrast"))
                {
                    _pendingContrast = data.Contrast;
                    if (data.Contrast > 0 || SliderContrast.Value == 0)
                    {
                        SliderContrast.Value = data.Contrast;
                        TxtContrastVal.Text = $"{data.Contrast}%";
                    }
                }
                if (Has("blackeq"))
                {
                    _pendingBlackEq = data.BlackEq;
                    SliderBlackEq.Value = data.BlackEq;
                    TxtBlackEqVal.Text = $"{data.BlackEq}";
                }
                if (Has("sharpness"))
                {
                    _pendingSharpness = data.Sharpness;
                    SliderSharpness.Value = data.Sharpness;
                    TxtSharpnessVal.Text = $"{data.Sharpness * 10}%";
                }
                if (Has("preset"))
                {
                    RbPresetStd.IsChecked = (data.Preset <= 1);
                    RbPresetMovie.IsChecked = (data.Preset == 2);
                    RbPresetReader.IsChecked = (data.Preset == 3);
                    RbPresetRts.IsChecked = (data.Preset == 4);
                    RbPresetFps1.IsChecked = (data.Preset == 5);
                    RbPresetFps2.IsChecked = (data.Preset == 6);
                    RbPresetPlayer1.IsChecked = (data.Preset == 7);
                    RbPresetPlayer2.IsChecked = (data.Preset == 8);
                    RbPresetPlayer3.IsChecked = (data.Preset == 9);
                }
                if (Has("aspect"))
                {
                    RbAspFull.IsChecked = (data.AspectRatio == 0);
                    RbAsp169.IsChecked = (data.AspectRatio == 1);
                    RbAsp43.IsChecked = (data.AspectRatio >= 2);
                }
                if (Has("profmode") || Has("gamma") || Has("hue") || Has("sat") || Has("lowblue"))
                {
                    RbProfNative.IsChecked = (data.ProfMode == 0);
                    RbProfSrgb.IsChecked = (data.ProfMode == 1);
                    RbProfP3.IsChecked = (data.ProfMode == 2);
                    RbProfAdobe.IsChecked = (data.ProfMode == 3);
                    RbProfBt2020.IsChecked = (data.ProfMode == 4);

                    bool isNative = (data.ProfMode == 0);
                    ContainerNativeColor.IsEnabled = isNative;
                    ContainerNativeColor.Opacity = isNative ? 1.0 : 0.4;
                    BorderNativeNotice.Visibility = isNative ? Visibility.Collapsed : Visibility.Visible;
                }

                // Color
                if (Has("colortemp"))
                {
                    RbTempPreset.IsChecked = (data.ColorTemp == 5 || data.ColorTemp == 0);
                    RbTempNormal.IsChecked = (data.ColorTemp == 1);
                    RbTempWarm.IsChecked = (data.ColorTemp == 2);
                    RbTempCool.IsChecked = (data.ColorTemp == 3);
                    RbTempUser.IsChecked = (data.ColorTemp == 4);
                    PanelUserRgb.Visibility = (data.ColorTemp == 4) ? Visibility.Visible : Visibility.Collapsed;
                    if (data.ColorTemp == 4)
                    {
                        _pendingUserRed = data.UserRed;
                        _pendingUserGreen = data.UserGreen;
                        _pendingUserBlue = data.UserBlue;
                        SliderUserRed.Value = data.UserRed; TxtUserRedVal.Text = $"{data.UserRed}";
                        SliderUserGreen.Value = data.UserGreen; TxtUserGreenVal.Text = $"{data.UserGreen}";
                        SliderUserBlue.Value = data.UserBlue; TxtUserBlueVal.Text = $"{data.UserBlue}";
                    }
                }
                if (Has("gamma"))
                {
                    RbGammaOff.IsChecked = (data.Gamma == 0);
                    RbGamma18.IsChecked = (data.Gamma == 1);
                    RbGamma20.IsChecked = (data.Gamma == 2);
                    RbGamma22.IsChecked = (data.Gamma == 3);
                    RbGamma24.IsChecked = (data.Gamma == 4);
                }
                if (Has("hue"))
                {
                    SliderHueRed.Value = data.HueRed; TxtHueRedVal.Text = $"{data.HueRed}";
                    SliderHueGreen.Value = data.HueGreen; TxtHueGreenVal.Text = $"{data.HueGreen}";
                    SliderHueBlue.Value = data.HueBlue; TxtHueBlueVal.Text = $"{data.HueBlue}";
                    SliderHueCyan.Value = data.HueCyan; TxtHueCyanVal.Text = $"{data.HueCyan}";
                    SliderHueMagenta.Value = data.HueMagenta; TxtHueMagentaVal.Text = $"{data.HueMagenta}";
                    SliderHueYellow.Value = data.HueYellow; TxtHueYellowVal.Text = $"{data.HueYellow}";
                }
                if (Has("sat"))
                {
                    SliderSatRed.Value = data.SatRed; TxtSatRedVal.Text = $"{data.SatRed}";
                    SliderSatGreen.Value = data.SatGreen; TxtSatGreenVal.Text = $"{data.SatGreen}";
                    SliderSatBlue.Value = data.SatBlue; TxtSatBlueVal.Text = $"{data.SatBlue}";
                    SliderSatCyan.Value = data.SatCyan; TxtSatCyanVal.Text = $"{data.SatCyan}";
                    SliderSatMagenta.Value = data.SatMagenta; TxtSatMagentaVal.Text = $"{data.SatMagenta}";
                    SliderSatYellow.Value = data.SatYellow; TxtSatYellowVal.Text = $"{data.SatYellow}";
                }
                if (Has("lowblue"))
                {
                    RbLowBlue0.IsChecked = (data.LowBlue == 0);
                    RbLowBlue25.IsChecked = (data.LowBlue == 25);
                    RbLowBlue50.IsChecked = (data.LowBlue == 50);
                    RbLowBlue75.IsChecked = (data.LowBlue == 75);
                    RbLowBlue100.IsChecked = (data.LowBlue == 100);
                    TxtLowBlueVal.Text = $"{data.LowBlue}%";
                }
                if (Has("colorrange"))
                {
                    RbCrAuto.IsChecked = (data.ColorRange == 0);
                    RbCrFull.IsChecked = (data.ColorRange == 1);
                    RbCrLimit.IsChecked = (data.ColorRange >= 2);
                }

                // Gaming
                if (Has("sync"))
                {
                    RbSyncOff.IsChecked = (data.AdaptiveSync == 0);
                    RbSyncOn.IsChecked = (data.AdaptiveSync == 1);
                }
                if (Has("overdrive"))
                {
                    RbOdOff.IsChecked = (data.Overdrive == 0);
                    RbOdStd.IsChecked = (data.Overdrive == 1);
                    RbOdAdv.IsChecked = (data.Overdrive == 2);
                    RbOdUltra.IsChecked = (data.Overdrive == 3);
                    RbOdDynamic.IsChecked = (data.Overdrive == 4);
                }
                if (Has("gameassist"))
                {
                    RbTimerOff.IsChecked = (data.Timer == 0);
                    RbTimer15.IsChecked = (data.Timer == 1);
                    RbTimer30.IsChecked = (data.Timer == 2);
                    RbTimer45.IsChecked = (data.Timer == 3);
                    RbTimer60.IsChecked = (data.Timer == 4);
                    RbTimer90.IsChecked = (data.Timer == 5);

                    RbCrossOff.IsChecked = (data.Crosshair == 0);
                    RbCross1.IsChecked = (data.Crosshair == 1);
                    RbCross2.IsChecked = (data.Crosshair == 2);
                    RbCross3.IsChecked = (data.Crosshair == 3);
                    RbCross4.IsChecked = (data.Crosshair == 4);
                    RbCross5.IsChecked = (data.Crosshair == 5);
                    RbCross6.IsChecked = (data.Crosshair == 6);
                    RbCross7.IsChecked = (data.Crosshair == 7);
                    RbCross8.IsChecked = (data.Crosshair == 8);
                    RbCross9.IsChecked = (data.Crosshair == 9);
                    RbCross10.IsChecked = (data.Crosshair == 10);

                    PanelAiCrossControls.IsEnabled = data.AiCrosshairSupported;
                    PanelAiCrossControls.Opacity = data.AiCrosshairSupported ? 1.0 : 0.45;
                    BadgeAiCrossUnsupported.Visibility = Visibility.Visible;
                    TxtAiCrossBadge.Text = data.AiCrosshairSupported ? "EUR-1.0.2 · Untested" : "OSD Only · EUR-1.0.2 (Untested)";
                    TxtAiCrossSub.Text = data.AiCrosshairSupported
                        ? "Auto-inverting reticle (FW EUR-1.0.2, untested; requires static Crosshair On, cleared when Crosshair is Off)."
                        : "Auto-inverting reticle (requires static Crosshair On). Regulated in physical monitor OSD on FW EUR-1.0.1 (DDC/CI added in EUR-1.0.2, untested).";
                    if (data.AiCrosshairSupported)
                    {
                        RbAiCross0.IsChecked = (data.AiCrosshair == 0);
                        RbAiCross1.IsChecked = (data.AiCrosshair == 1);
                        RbAiCross2.IsChecked = (data.AiCrosshair == 2);
                    }
                    else
                    {
                        RbAiCross0.IsChecked = false;
                        RbAiCross1.IsChecked = false;
                        RbAiCross2.IsChecked = false;
                    }

                    RbFpsOff.IsChecked = (data.FpsCounter == 0);
                    RbFpsOn.IsChecked = (data.FpsCounter == 1);
                }
                if (Has("lag"))
                {
                    RbLagOff.IsChecked = (data.LowInputLag == 0);
                    RbLagOn.IsChecked = (data.LowInputLag == 1);
                }
                if (Has("dac"))
                {
                    RbDacOff.IsChecked = (data.Dac == 0);
                    RbDacPlus.IsChecked = (data.Dac == 1);
                    RbDacPro.IsChecked = (data.Dac == 2);
                }

                // Advanced
                if (Has("hdr"))
                {
                    RbHdrOff.IsChecked = (data.Hdr == 0);
                    RbHdrDisplay.IsChecked = (data.Hdr == 1);
                    RbHdrGame.IsChecked = (data.Hdr == 2);
                    RbHdrCinema.IsChecked = (data.Hdr == 3);
                    RbHdr600.IsChecked = (data.Hdr == 4);
                }
                if (Has("rgb"))
                {
                    RbRgbOff.IsChecked = (data.RgbLight == 0);
                    RbRgbBreath.IsChecked = (data.RgbLight == 1);
                    RbRgbRed.IsChecked = (data.RgbLight == 2);
                    RbRgbGreen.IsChecked = (data.RgbLight == 3);
                    RbRgbBlue.IsChecked = (data.RgbLight == 4);
                    RbRgbYellow.IsChecked = (data.RgbLight == 5);
                    RbRgbMagenta.IsChecked = (data.RgbLight == 6);
                    RbRgbCyan.IsChecked = (data.RgbLight == 7);
                    RbRgbWhite.IsChecked = (data.RgbLight == 8);
                    RbRgbMode9.IsChecked = (data.RgbLight == 9);
                    RbRgbMode9.IsEnabled = data.IsEur102Firmware;
                    RbRgbMode9.Opacity = data.IsEur102Firmware ? 1.0 : 0.45;
                }
                if (Has("localdimming"))
                {
                    RbLdOff.IsChecked = (data.LocalDimming == 0);
                    RbLdAuto.IsChecked = (data.LocalDimming == 1);
                    RbLdLow.IsChecked = (data.LocalDimming == 4);
                    RbLdStd.IsChecked = (data.LocalDimming == 2);
                    RbLdHigh.IsChecked = (data.LocalDimming == 3);
                }
                if (Has("kvm"))
                {
                    RbKvmOff.IsChecked = (data.Kvm == 0);
                    RbKvmAuto.IsChecked = (data.Kvm == 1);
                    RbKvmUsbB.IsChecked = (data.Kvm == 2);
                    RbKvmUsbC.IsChecked = (data.Kvm == 3);
                }
                if (Has("dualmode") || Has("fhdinteger"))
                {
                    RbDm4K.IsChecked = (data.DualMode == 0);
                    RbDmFhd.IsChecked = (data.DualMode == 1);
                    RbDmCrop245.IsChecked = (data.DualMode == 2);
                    RbDmCrop245.IsEnabled = data.IsEur102Firmware;
                    RbDmCrop245.Opacity = data.IsEur102Firmware ? 1.0 : 0.45;

                    if (data.DualMode != 1)
                    {
                        SetFhdIntegerDisabledUi("Only in FHD 320Hz");
                    }
                    else
                    {
                        _ = RefreshFhdIntegerStatusAsync();
                    }
                }
                if (Has("dcr"))
                {
                    RbDcrOff.IsChecked = (data.Dcr == 0);
                    RbDcrOn.IsChecked = (data.Dcr >= 1);
                }
                if (Has("usbsleep"))
                {
                    PanelUsbSleepControls.IsEnabled = data.UsbSleepSupported;
                    PanelUsbSleepControls.Opacity = data.UsbSleepSupported ? 1.0 : 0.45;
                    BadgeUsbSleepUnsupported.Visibility = Visibility.Visible;
                    TxtUsbSleepBadge.Text = data.UsbSleepSupported ? "EUR-1.0.2 · Untested" : "OSD Only · EUR-1.0.2 (Untested)";
                    TxtUsbSleepSub.Text = data.UsbSleepSupported
                        ? "USB hub power behavior in monitor standby (FW EUR-1.0.2, untested)."
                        : "Requires FW EUR-1.0.2 for DDC/CI (untested) — regulated in physical monitor OSD on EUR-1.0.1.";
                    if (data.UsbSleepSupported)
                    {
                        RbUsbSleep0.IsChecked = (data.UsbSleep == 0);
                        RbUsbSleep1.IsChecked = (data.UsbSleep == 1);
                        RbUsbSleep2.IsChecked = (data.UsbSleep == 2);
                    }
                    else
                    {
                        RbUsbSleep0.IsChecked = false;
                        RbUsbSleep1.IsChecked = false;
                        RbUsbSleep2.IsChecked = false;
                    }
                }
                if (Has("dsc"))
                {
                    RbDscOff.IsChecked = (data.Dsc == 0);
                    RbDscOn.IsChecked = (data.Dsc >= 1);
                    PanelDscControls.IsEnabled = data.IsEur102Firmware;
                    PanelDscControls.Opacity = data.IsEur102Firmware ? 1.0 : 0.45;
                    TxtDscBadge.Text = data.IsEur102Firmware ? "EUR-1.0.2 · Untested" : "Read-Only · EUR-1.0.2 (Untested)";
                }

                // Input & System (0x60 is strictly read-only: 15=DP, 16=Type-C, 17=HDMI 1, 18=HDMI 2; Auto stays in GUI to match physical OSD)
                if (Has("input"))
                {
                    RbInputAuto.IsChecked = false;
                    RbInputDp.IsChecked = (data.InputSource == 15);
                    RbInputHdmi1.IsChecked = (data.InputSource == 17);
                    RbInputHdmi2.IsChecked = (data.InputSource == 18);
                    RbInputTypeC.IsChecked = (data.InputSource == 16);
                }
                if (Has("language"))
                {
                    RbLangEn.IsChecked = (data.OsdLanguage == 1);
                    RbLangZh.IsChecked = (data.OsdLanguage == 2);
                    RbLangPt.IsChecked = (data.OsdLanguage == 3);
                    RbLangKo.IsChecked = (data.OsdLanguage == 4);
                    RbLangJa.IsChecked = (data.OsdLanguage == 5);
                    RbLangDe.IsChecked = (data.OsdLanguage == 6);
                    RbLangFr.IsChecked = (data.OsdLanguage == 7);
                    RbLangIt.IsChecked = (data.OsdLanguage == 8);
                    RbLangEs.IsChecked = (data.OsdLanguage == 9);
                    RbLangAr.IsChecked = (data.OsdLanguage == 10);
                    RbLangTr.IsChecked = (data.OsdLanguage == 11);
                }
                if (Has("osdsetup"))
                {
                    _pendingOsdHPos = data.OsdHPos;
                    SliderOsdHPos.Value = data.OsdHPos;
                    TxtOsdHPosVal.Text = $"{data.OsdHPos}";

                    _pendingOsdVPos = data.OsdVPos;
                    SliderOsdVPos.Value = data.OsdVPos;
                    TxtOsdVPosVal.Text = $"{data.OsdVPos}";

                    RbOsdTime15.IsChecked = (data.OsdTimeout == 15);
                    RbOsdTime30.IsChecked = (data.OsdTimeout == 30);
                    RbOsdTime45.IsChecked = (data.OsdTimeout == 45);
                    RbOsdTime60.IsChecked = (data.OsdTimeout == 60);

                    RbOsdTrans0.IsChecked = (data.OsdTransparency == 0);
                    RbOsdTrans20.IsChecked = (data.OsdTransparency == 1);
                    RbOsdTrans40.IsChecked = (data.OsdTransparency == 2);
                    RbOsdTrans60.IsChecked = (data.OsdTransparency == 3);
                    RbOsdTrans80.IsChecked = (data.OsdTransparency == 4);
                    RbOsdTrans100.IsChecked = (data.OsdTransparency == 5);

                    RbOsdStyleOrange.IsChecked = (data.OsdStyle == 0);
                    RbOsdStyleBlue.IsChecked = (data.OsdStyle == 1);
                    RbOsdStyleRed.IsChecked = (data.OsdStyle == 2);
                    RbOsdStyleGreen.IsChecked = (data.OsdStyle == 3);
                }
                if (Has("led"))
                {
                    RbLedOff.IsChecked = (data.LedIndicator == 0);
                    RbLedOn.IsChecked = (data.LedIndicator >= 1);
                }
                if (Has("audio"))
                {
                    _pendingVolume = data.Volume;
                    SliderVolume.Value = data.Volume;
                    TxtVolumeVal.Text = $"{data.Volume}%";
                    RbAudioUnmute.IsChecked = (data.Mute == 0);
                    RbAudioMute.IsChecked = (data.Mute >= 1);
                }
                if (Has("monitorinfo"))
                {
                    uint days = data.UsageHours / 24;
                    uint remHrs = data.UsageHours % 24;
                    TxtUsageTime.Text = $"Usage Time: {data.UsageHours} h ({days}d {remHrs}h)";
                    TxtHwResolution.Text = (data.HwResWidth > 0 && data.HwResHeight > 0)
                        ? $"Scaler Resolution: {data.HwResWidth} × {data.HwResHeight}"
                        : $"Scaler Resolution: {data.Width} × {data.Height}";
                    TxtVerticalFreq.Text = data.VerticalFreqX100 > 0
                        ? $"Vertical Refresh: {data.VerticalFreqX100 / 100.0:F2} Hz"
                        : $"Vertical Refresh: {data.RefreshRate} Hz";
                    TxtHorizontalFreq.Text = data.HorizontalFreqX100 > 0
                        ? $"Horizontal Freq: {data.HorizontalFreqX100 / 100.0:F2} kHz"
                        : "Horizontal Freq: —";
                }
            }
            finally
            {
                _isUpdatingUi = false;
            }
        }
        #endregion

        #region Gaming Handlers
        private async void RbOverdrive_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting Overdrive: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_OVERDRIVE, val, $"Overdrive: {rb.Content}");
        }

        private async void RbDac_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting Dynamic Clarity: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_DAC_MPRT, val, $"Dynamic Clarity: {rb.Content}");
        }

        private async void RbAdaptiveSync_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting Adaptive-Sync: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_ADAPTIVE_SYNC, val, $"Adaptive-Sync: {rb.Content}");
        }

        private async void RbLowInputLag_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting Low Input Lag: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_LOW_INPUT_LAG, val, $"Low Input Lag: {rb.Content}");
        }

        private async void RbTimer_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting Game Timer: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_TIMER, val, $"Game Timer: {rb.Content}");
        }

        private async void RbCrosshair_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            string label = rb.ToolTip?.ToString() ?? rb.Content?.ToString() ?? $"Style {val}";
            SetStatus($"Setting Crosshair: {label}...");
            bool ok = await SendVcpAsync(DdcciHelper.VCP_CROSSHAIR, val, $"Crosshair: {label}");
            if (ok && val == 0 && _cachedState.AiCrosshairSupported)
            {
                // Firmware automatically clears AI Crosshair (0xF8) when Crosshair (0xD8) is turned Off
                _cachedState.AiCrosshair = 0;
                _isUpdatingUi = true;
                try { RbAiCross0.IsChecked = true; } finally { _isUpdatingUi = false; }
            }
        }

        private async void RbAiCrosshair_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting AI Crosshair: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_AI_CROSSHAIR, val, $"AI Crosshair: {rb.Content}");
        }

        private async void RbFpsDisplay_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting FPS Counter: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_FPS_DISPLAY, val, $"FPS Counter: {rb.Content}");
        }
        #endregion

        #region Advanced Handlers
        private async void RbDualMode_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            if (_dualModeSwitchInProgress) return;

            if (val == 2)
            {
                var confirm = MessageBox.Show(
                    "24.5\" Crop mode (VCP 0xE5 = 2) is an untested FW EUR-1.0.2 feature and causes a black screen on EUR-1.0.1.\n\nSwitch to 24.5\" Crop anyway?",
                    "Untested EUR-1.0.2 Feature",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (confirm != MessageBoxResult.Yes)
                {
                    _isUpdatingUi = true;
                    try
                    {
                        RbDm4K.IsChecked = (_cachedState.DualMode == 0);
                        RbDmFhd.IsChecked = (_cachedState.DualMode == 1);
                        RbDmCrop245.IsChecked = (_cachedState.DualMode == 2);
                    }
                    finally { _isUpdatingUi = false; }
                    return;
                }
            }

            string label = val switch { 1 => "FHD @ 320Hz", 2 => "24.5\" Crop", _ => "4K @ 160Hz" };
            _dualModeSwitchInProgress = true;
            CancelPendingDisplayChange();
            CancelActiveRefresh();
            SetLoadingState(true);

            try
            {
                Log($"Dual-Mode switch initiated -> {label} (val={val})");
                SetStatus($"Switching Dual-Mode to {label}...");

                bool ok = await SendVcpAsync(DdcciHelper.VCP_DUAL_MODE, val, $"Switching to {label}, waiting for monitor...");
                if (!ok)
                {
                    SetStatus($"Failed to send Dual-Mode switch to {label}");
                    SetLoadingState(false);
                    return;
                }

                await Task.Delay(2200);
                await WaitForMonitorAndReloadAsync($"Reconnecting after switch to {label}...");

                if (val == 1 && _settings.AutoApplyFhdIntegerScaling)
                {
                    ScheduleAutoFhdIntegerApply(1500);
                }
            }
            finally
            {
                _lastDualModeCompleteUtc = DateTime.UtcNow;
                _dualModeSwitchInProgress = false;
            }
        }

        private void SystemEvents_DisplaySettingsChanged(object? sender, EventArgs e)
        {
            if (_settings.AutoApplyFhdIntegerScaling && !_dualModeSwitchInProgress)
            {
                ScheduleAutoFhdIntegerApply(1500);
            }
        }

        private void SystemEvents_PowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
        {
            if (e.Mode == Microsoft.Win32.PowerModes.Resume && _settings.AutoApplyFhdIntegerScaling)
            {
                ScheduleAutoFhdIntegerApply(1800);
            }
        }

        private void CancelPendingAutoInteger()
        {
            var old = Interlocked.Exchange(ref _autoIntegerCts, null);
            if (old != null)
            {
                try { old.Cancel(); } catch { }
                old.Dispose();
            }
        }

        private void ScheduleAutoFhdIntegerApply(int delayMs)
        {
            CancelPendingAutoInteger();
            var cts = new CancellationTokenSource();
            _autoIntegerCts = cts;
            var token = cts.Token;

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(delayMs, token);
                    if (token.IsCancellationRequested || _dualModeSwitchInProgress) return;

                    HspOperationResult res;
                    await _ddcGate.WaitAsync(token);
                    try
                    {
                        res = _hsp.SetIntegerScaling(true);
                        if (res.Status == HspModeStatus.AdminRequired && !token.IsCancellationRequested)
                        {
                            var mode = DdcciHelper.GetDisplayMode(_ddcci.SelectedDeviceName);
                            if (mode.width == 1920 && mode.height == 1080)
                            {
                                res = await RunElevatedKtcFhdIntegerAsync(true);
                            }
                            else
                            {
                                res = new HspOperationResult(true, HspModeStatus.NotInDualModeFhd, VendorName: res.VendorName,
                                    Message: "Available only in FHD 320Hz Dual-Mode");
                            }
                        }
                    }
                    finally
                    {
                        _ddcGate.Release();
                    }

                    if (token.IsCancellationRequested) return;
                    await Dispatcher.InvokeAsync(() =>
                    {
                        ApplyHspResultToUi(res);
                        if (res.Success && res.Status == HspModeStatus.IntegerNearestActive)
                        {
                            SetStatus($"Auto-applied Crisp 2×2 Integer Scaling ({res.VendorName})");
                        }
                    });
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { Log($"ScheduleAutoFhdIntegerApply EXCEPTION: {ex.Message}"); }
            }, token);
        }

        private void SetFhdIntegerDisabledUi(string badgeText)
        {
            if (PanelFhdIntegerControls == null) return;
            PanelFhdIntegerControls.IsEnabled = false;
            PanelFhdIntegerControls.Opacity = 0.45;
            if (TxtFhdIntegerBadge != null) TxtFhdIntegerBadge.Text = badgeText;
            bool prev = _isUpdatingUi;
            _isUpdatingUi = true;
            try
            {
                RbFhdIntOff.IsChecked = false;
                RbFhdIntOn.IsChecked = false;
            }
            finally { _isUpdatingUi = prev; }
        }

        private async Task<HspOperationResult> RunElevatedKtcFhdIntegerAsync(bool enable)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string cliPath = Path.Combine(baseDir, "ktc.exe");
            if (!File.Exists(cliPath)) cliPath = Path.Combine(baseDir, "KtcQuickControl.exe");
            if (!File.Exists(cliPath))
            {
                return new HspOperationResult(false, HspModeStatus.AdminRequired, VendorName: "Intel IGCL",
                    Message: "ktc.exe not found — please run KtcMonitorControl.exe as Administrator for Intel GPU.");
            }

            string arg = enable ? "--fhd-integer on" : "--fhd-integer off";
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = cliPath,
                    Arguments = arg,
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                };
                using var proc = System.Diagnostics.Process.Start(psi);
                if (proc == null)
                    return new HspOperationResult(false, HspModeStatus.AdminRequired, VendorName: "Intel IGCL", Message: "Could not start elevated helper.");

                await proc.WaitForExitAsync();
                bool ok = proc.ExitCode == 0;
                return new HspOperationResult(
                    ok,
                    ok ? (enable ? HspModeStatus.IntegerNearestActive : HspModeStatus.BilinearStock) : HspModeStatus.IoError,
                    VendorName: "Intel IGCL",
                    Message: ok
                        ? (enable ? "Crisp 2×2 Integer Scaling enabled (0x00) via elevated helper" : "Restored Stock Bilinear (0x03) via elevated helper")
                        : $"Elevated helper failed (exit code {proc.ExitCode})");
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return new HspOperationResult(false, HspModeStatus.AdminRequired, VendorName: "Intel IGCL",
                    Message: "Administrator elevation cancelled — no change applied.");
            }
            catch (Exception ex)
            {
                Log($"RunElevatedKtcFhdIntegerAsync EXCEPTION: {ex.Message}");
                return new HspOperationResult(false, HspModeStatus.IoError, VendorName: "Intel IGCL", Message: ex.Message);
            }
        }

        private void ApplyHspResultToUi(HspOperationResult res)
        {
            if (PanelFhdIntegerControls == null) return;
            bool prev = _isUpdatingUi;
            _isUpdatingUi = true;
            try
            {
                switch (res.Status)
                {
                    case HspModeStatus.IntegerNearestActive:
                        PanelFhdIntegerControls.IsEnabled = true;
                        PanelFhdIntegerControls.Opacity = 1.0;
                        RbFhdIntOn.IsChecked = true;
                        RbFhdIntOff.IsChecked = false;
                        TxtFhdIntegerBadge.Text = $"Active (0x00) · {res.VendorName}";
                        break;
                    case HspModeStatus.BilinearStock:
                        PanelFhdIntegerControls.IsEnabled = true;
                        PanelFhdIntegerControls.Opacity = 1.0;
                        RbFhdIntOff.IsChecked = true;
                        RbFhdIntOn.IsChecked = false;
                        TxtFhdIntegerBadge.Text = $"Stock Bilinear (0x03) · {res.VendorName}";
                        break;
                    case HspModeStatus.NotInDualModeFhd:
                        SetFhdIntegerDisabledUi("Only in FHD 320Hz");
                        break;
                    case HspModeStatus.AdminRequired:
                        // Keep controls clickable on Intel: UAC will be requested via ktc.exe only when the user actually toggles!
                        PanelFhdIntegerControls.IsEnabled = true;
                        PanelFhdIntegerControls.Opacity = 1.0;
                        RbFhdIntOff.IsChecked = false;
                        RbFhdIntOn.IsChecked = false;
                        TxtFhdIntegerBadge.Text = "Intel GPU (UAC on change)";
                        break;
                    case HspModeStatus.MonitorNotFound:
                    case HspModeStatus.UnsupportedGpuOrNoTransport:
                        SetFhdIntegerDisabledUi("GPU / EDID Unsupported");
                        break;
                    default:
                        SetFhdIntegerDisabledUi("Unavailable");
                        break;
                }
            }
            finally { _isUpdatingUi = prev; }
        }

        private async Task RefreshFhdIntegerStatusAsync()
        {
            if (TxtFhdIntegerBadge != null) TxtFhdIntegerBadge.Text = "Checking...";
            HspOperationResult res;
            await _ddcGate.WaitAsync();
            try
            {
                res = await Task.Run(() => _hsp.GetStatus());
            }
            finally
            {
                _ddcGate.Release();
            }
            ApplyHspResultToUi(res);
        }

        private async void RbFhdInteger_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !int.TryParse(rb.Tag?.ToString(), out int val)) return;
            bool enable = val == 1;
            PanelFhdIntegerControls.IsEnabled = false;
            SetStatus(enable ? "Enabling Crisp 2×2 Integer Scaling (SC0+SC1 = 0x00)..." : "Restoring Stock Bilinear (SC0+SC1 = 0x03)...");

            HspOperationResult res;
            await _ddcGate.WaitAsync();
            try
            {
                res = await Task.Run(() => _hsp.SetIntegerScaling(enable));
                if (res.Status == HspModeStatus.AdminRequired)
                {
                    res = await RunElevatedKtcFhdIntegerAsync(enable);
                }
            }
            finally
            {
                _ddcGate.Release();
            }

            ApplyHspResultToUi(res);
            SetStatus(res.Message ?? (res.Success ? "Updated FHD Integer Scaling" : "FHD Integer Scaling failed"));
        }

        private void ChkAutoFhdInteger_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized) return;
            _settings.AutoApplyFhdIntegerScaling = ChkAutoFhdInteger.IsChecked == true;
            _settings.Save();
            SetStatus(_settings.AutoApplyFhdIntegerScaling
                ? "Auto-apply Crisp 2×2 Integer Scaling on FHD 320Hz enabled"
                : "Auto-apply Crisp 2×2 Integer Scaling disabled");

            if (_settings.AutoApplyFhdIntegerScaling && _cachedState.DualMode == 1)
            {
                ScheduleAutoFhdIntegerApply(250);
            }
        }

        private async void RbLocalDimming_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting Local Dimming: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_LOCAL_DIMMING, val, $"Local Dimming: {rb.Content}");
        }

        private async void RbDsc_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            if (_dualModeSwitchInProgress) return;

            var confirm = MessageBox.Show(
                $"Toggle DSC to {rb.Content} (VCP 0xDA)?\n\nThis is an untested FW EUR-1.0.2 feature that updates DPCD and triggers an HPD display reconnect (~4–5s). Disabling DSC limits bandwidth on DP 1.4.",
                "Untested EUR-1.0.2 Feature (DSC)",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
            {
                _isUpdatingUi = true;
                try
                {
                    RbDscOff.IsChecked = (_cachedState.Dsc == 0);
                    RbDscOn.IsChecked = (_cachedState.Dsc >= 1);
                }
                finally { _isUpdatingUi = false; }
                return;
            }

            _dualModeSwitchInProgress = true;
            CancelPendingDisplayChange();
            CancelActiveRefresh();
            SetLoadingState(true);
            try
            {
                SetStatus($"Setting DSC: {rb.Content} (reconnecting ~4–5s)...");
                bool ok = await SendVcpAsync(DdcciHelper.VCP_DSC, val, $"DSC: {rb.Content}, waiting for monitor...");
                if (!ok)
                {
                    SetLoadingState(false);
                    return;
                }
                await Task.Delay(2200);
                await WaitForMonitorAndReloadAsync($"Reconnecting after DSC {rb.Content}...");
            }
            finally
            {
                _lastDualModeCompleteUtc = DateTime.UtcNow;
                _dualModeSwitchInProgress = false;
            }
        }

        private async void RbHdr_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting HDR: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_HDR, val, $"HDR: {rb.Content}");
        }

        private async void RbKvm_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting KVM: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_KVM, val, $"KVM: {rb.Content}");
        }

        private async void RbRgbLight_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting RGB Light: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_RGB_LIGHT, val, $"RGB Light: {rb.Content}");
        }

        private async void RbDcr_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting DCR: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_DCR, val, $"DCR: {rb.Content}");
        }

        private async void RbUsbSleep_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting USB Sleep Power: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_USB_SLEEP, val, $"USB Sleep Power: {rb.Content}");
        }
        #endregion

        #region Display Handlers
        private void SliderBrightness_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized || _isUpdatingUi) return;
            if (TxtBrightnessVal != null)
            {
                uint val = (uint)Math.Round(SliderBrightness.Value);
                TxtBrightnessVal.Text = $"{val}%";
                _pendingBrightness = val;
            }
            _brightnessTimer?.Stop();
            _brightnessTimer?.Start();
        }

        private async void BtnQuickBrightness_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || sender is not Button btn || !uint.TryParse(btn.Tag?.ToString(), out uint val)) return;
            await ApplyQuickBrightnessAsync(val);
        }

        private async Task ApplyQuickBrightnessAsync(uint val)
        {
            _brightnessTimer?.Stop();
            _isUpdatingUi = true;
            try
            {
                SliderBrightness.Value = val;
                TxtBrightnessVal.Text = $"{val}%";
                _pendingBrightness = val;
            }
            finally { _isUpdatingUi = false; }

            await SendVcpAsync(DdcciHelper.VCP_BRIGHTNESS, val, $"Brightness: {val}%");
        }

        private void SliderContrast_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized || _isUpdatingUi) return;
            if (TxtContrastVal != null)
            {
                uint val = (uint)Math.Round(SliderContrast.Value);
                TxtContrastVal.Text = $"{val}%";
                _pendingContrast = val;
            }
            _contrastTimer?.Stop();
            _contrastTimer?.Start();
        }

        private async void BtnQuickContrast_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || sender is not Button btn || !uint.TryParse(btn.Tag?.ToString(), out uint val)) return;
            await ApplyQuickContrastAsync(val);
        }

        private async Task ApplyQuickContrastAsync(uint val)
        {
            _contrastTimer?.Stop();
            _isUpdatingUi = true;
            try
            {
                SliderContrast.Value = val;
                TxtContrastVal.Text = $"{val}%";
                _pendingContrast = val;
            }
            finally { _isUpdatingUi = false; }

            await SendVcpAsync(DdcciHelper.VCP_CONTRAST, val, $"Contrast: {val}%");
        }

        private void SliderBlackEq_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized || _isUpdatingUi) return;
            if (TxtBlackEqVal != null)
            {
                uint val = (uint)Math.Round(SliderBlackEq.Value);
                TxtBlackEqVal.Text = $"{val}";
                _pendingBlackEq = val;
            }
            _blackEqTimer?.Stop();
            _blackEqTimer?.Start();
        }

        private async void BtnQuickBlackEq_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || sender is not Button btn || !uint.TryParse(btn.Tag?.ToString(), out uint val)) return;
            await ApplyQuickBlackEqAsync(val);
        }

        private async Task ApplyQuickBlackEqAsync(uint val)
        {
            _blackEqTimer?.Stop();
            _isUpdatingUi = true;
            try
            {
                SliderBlackEq.Value = val;
                TxtBlackEqVal.Text = $"{val}";
                _pendingBlackEq = val;
            }
            finally { _isUpdatingUi = false; }

            await SendVcpAsync(DdcciHelper.VCP_BLACK_EQUALIZE, val, $"Black Equalize: {val}");
        }

        private void SliderSharpness_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized || _isUpdatingUi) return;
            if (TxtSharpnessVal != null)
            {
                uint val = (uint)Math.Round(SliderSharpness.Value);
                TxtSharpnessVal.Text = $"{val * 10}%";
                _pendingSharpness = val;
            }
            _sharpnessTimer?.Stop();
            _sharpnessTimer?.Start();
        }

        private async void BtnQuickSharpness_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || sender is not Button btn || !uint.TryParse(btn.Tag?.ToString(), out uint val)) return;
            await ApplyQuickSharpnessAsync(val);
        }

        private async Task ApplyQuickSharpnessAsync(uint val)
        {
            _sharpnessTimer?.Stop();
            _isUpdatingUi = true;
            try
            {
                SliderSharpness.Value = val;
                TxtSharpnessVal.Text = $"{val * 10}%";
                _pendingSharpness = val;
            }
            finally { _isUpdatingUi = false; }

            await SendVcpAsync(DdcciHelper.VCP_SHARPNESS, val, $"Sharpness: {val * 10}%");
        }

        private async void RbPreset_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting Preset: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_PRESET, val, $"Preset: {rb.Content}");
        }

        private async void RbAspect_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting Aspect Ratio: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_ASPECT_RATIO, val, $"Aspect Ratio: {rb.Content}");
        }

        private async void RbProfMode_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting Professional Mode: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_PROFESSIONAL_MODE, val, $"Professional Mode: {rb.Content}");
            bool isNative = (val == 0);
            ContainerNativeColor.IsEnabled = isNative;
            ContainerNativeColor.Opacity = isNative ? 1.0 : 0.4;
            BorderNativeNotice.Visibility = isNative ? Visibility.Collapsed : Visibility.Visible;
        }
        #endregion

        #region Color Handlers
        private async void RbColorTemp_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            PanelUserRgb.Visibility = (val == 4) ? Visibility.Visible : Visibility.Collapsed;
            SetStatus($"Setting Color Temperature: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_COLOR_TEMP, val, $"Color Temperature: {rb.Content}");
        }

        private void SliderUserRed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized || _isUpdatingUi) return;
            uint val = (uint)Math.Round(SliderUserRed.Value);
            TxtUserRedVal.Text = $"{val}";
            _pendingUserRed = val;
            _userRedTimer?.Stop();
            _userRedTimer?.Start();
        }

        private void SliderUserGreen_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized || _isUpdatingUi) return;
            uint val = (uint)Math.Round(SliderUserGreen.Value);
            TxtUserGreenVal.Text = $"{val}";
            _pendingUserGreen = val;
            _userGreenTimer?.Stop();
            _userGreenTimer?.Start();
        }

        private void SliderUserBlue_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized || _isUpdatingUi) return;
            uint val = (uint)Math.Round(SliderUserBlue.Value);
            TxtUserBlueVal.Text = $"{val}";
            _pendingUserBlue = val;
            _userBlueTimer?.Stop();
            _userBlueTimer?.Start();
        }

        private async Task<bool> ResetUserRgbInternalAsync()
        {
            _userRedTimer?.Stop();
            _userGreenTimer?.Stop();
            _userBlueTimer?.Stop();

            _isUpdatingUi = true;
            try
            {
                SliderUserRed.Value = 50; TxtUserRedVal.Text = "50"; _pendingUserRed = 50;
                SliderUserGreen.Value = 50; TxtUserGreenVal.Text = "50"; _pendingUserGreen = 50;
                SliderUserBlue.Value = 50; TxtUserBlueVal.Text = "50"; _pendingUserBlue = 50;
            }
            finally { _isUpdatingUi = false; }

            if (await SendVcpAsync(DdcciHelper.VCP_RESET_USER_RGB, 1, "Reset User RGB to 50"))
                return true;

            Log("1-shot User RGB reset (0x0A) failed -> falling back to per-channel writes.");
            return await SendMultipleVcpAsync(new[]
            {
                (DdcciHelper.VCP_COLOR_TEMP_RED, 50u),
                (DdcciHelper.VCP_COLOR_TEMP_GREEN, 50u),
                (DdcciHelper.VCP_COLOR_TEMP_BLUE, 50u)
            }, "Reset User RGB to 50");
        }

        private async void BtnResetUserRgb_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized) return;
            await ResetUserRgbInternalAsync();
        }

        private async void RbGamma_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting Gamma: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_GAMMA, val, $"Gamma: {rb.Content}");
        }

        private void SliderHue_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not Slider slider || slider.Tag == null) return;
            string channel = slider.Tag.ToString() ?? "red";
            uint val = (uint)Math.Round(slider.Value);
            switch (channel)
            {
                case "red": TxtHueRedVal.Text = $"{val}"; break;
                case "green": TxtHueGreenVal.Text = $"{val}"; break;
                case "blue": TxtHueBlueVal.Text = $"{val}"; break;
                case "cyan": TxtHueCyanVal.Text = $"{val}"; break;
                case "magenta": TxtHueMagentaVal.Text = $"{val}"; break;
                case "yellow": TxtHueYellowVal.Text = $"{val}"; break;
            }
            _pendingHueChannel = channel;
            _pendingHueVal = val;
            _hueTimer?.Stop();
            _hueTimer?.Start();
        }

        private async Task<bool> ResetHueInternalAsync()
        {
            _hueTimer?.Stop();

            _isUpdatingUi = true;
            try
            {
                SliderHueRed.Value = 50; TxtHueRedVal.Text = "50";
                SliderHueGreen.Value = 50; TxtHueGreenVal.Text = "50";
                SliderHueBlue.Value = 50; TxtHueBlueVal.Text = "50";
                SliderHueCyan.Value = 50; TxtHueCyanVal.Text = "50";
                SliderHueMagenta.Value = 50; TxtHueMagentaVal.Text = "50";
                SliderHueYellow.Value = 50; TxtHueYellowVal.Text = "50";
            }
            finally { _isUpdatingUi = false; }

            if (await SendVcpAsync(DdcciHelper.VCP_RESET_HUE, 1, "Reset 6-Axis Hue to 50"))
                return true;

            Log("1-shot 6-Axis Hue reset (0xEC) failed -> falling back to per-channel writes.");
            return await SendMultipleVcpAsync(new[]
            {
                (DdcciHelper.VCP_HUE_RED, 50u),
                (DdcciHelper.VCP_HUE_GREEN, 50u),
                (DdcciHelper.VCP_HUE_BLUE, 50u),
                (DdcciHelper.VCP_HUE_CYAN, 50u),
                (DdcciHelper.VCP_HUE_MAGENTA, 50u),
                (DdcciHelper.VCP_HUE_YELLOW, 50u)
            }, "Reset 6-Axis Hue to 50");
        }

        private async void BtnResetHue_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized) return;
            await ResetHueInternalAsync();
        }

        private void SliderSat_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not Slider slider || slider.Tag == null) return;
            string channel = slider.Tag.ToString() ?? "red";
            uint val = (uint)Math.Round(slider.Value);
            switch (channel)
            {
                case "red": TxtSatRedVal.Text = $"{val}"; break;
                case "green": TxtSatGreenVal.Text = $"{val}"; break;
                case "blue": TxtSatBlueVal.Text = $"{val}"; break;
                case "cyan": TxtSatCyanVal.Text = $"{val}"; break;
                case "magenta": TxtSatMagentaVal.Text = $"{val}"; break;
                case "yellow": TxtSatYellowVal.Text = $"{val}"; break;
            }
            _pendingSatChannel = channel;
            _pendingSatVal = val;
            _satTimer?.Stop();
            _satTimer?.Start();
        }

        private async Task<bool> ResetSatInternalAsync()
        {
            _satTimer?.Stop();

            _isUpdatingUi = true;
            try
            {
                SliderSatRed.Value = 50; TxtSatRedVal.Text = "50";
                SliderSatGreen.Value = 50; TxtSatGreenVal.Text = "50";
                SliderSatBlue.Value = 50; TxtSatBlueVal.Text = "50";
                SliderSatCyan.Value = 50; TxtSatCyanVal.Text = "50";
                SliderSatMagenta.Value = 50; TxtSatMagentaVal.Text = "50";
                SliderSatYellow.Value = 50; TxtSatYellowVal.Text = "50";
            }
            finally { _isUpdatingUi = false; }

            if (await SendVcpAsync(DdcciHelper.VCP_RESET_SAT, 1, "Reset 6-Axis Saturation to 50"))
                return true;

            Log("1-shot 6-Axis Saturation reset (0xCE) failed -> falling back to per-channel writes.");
            return await SendMultipleVcpAsync(new[]
            {
                (DdcciHelper.VCP_SAT_RED, 50u),
                (DdcciHelper.VCP_SAT_GREEN, 50u),
                (DdcciHelper.VCP_SAT_BLUE, 50u),
                (DdcciHelper.VCP_SAT_CYAN, 50u),
                (DdcciHelper.VCP_SAT_MAGENTA, 50u),
                (DdcciHelper.VCP_SAT_YELLOW, 50u)
            }, "Reset 6-Axis Saturation to 50");
        }

        private async void BtnResetSat_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized) return;
            await ResetSatInternalAsync();
        }

        private async void BtnResetAllColor_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized) return;
            SetStatus("Resetting User RGB, 6-Axis Hue, and 6-Axis Saturation to 50...");
            bool okRgb = await ResetUserRgbInternalAsync();
            bool okHue = await ResetHueInternalAsync();
            bool okSat = await ResetSatInternalAsync();
            SetStatus(okRgb && okHue && okSat
                ? "Reset all color calibration channels to 50"
                : "Reset all color calibration finished (partial DDC/CI error)");
        }

        private async void RbLowBlue_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting Low Blue Light: {rb.Content}...");
            TxtLowBlueVal.Text = $"{val}%";
            await SendVcpAsync(DdcciHelper.VCP_LOW_BLUE_LIGHT, val, $"Low Blue Light: {rb.Content}");
        }

        private async void RbColorRange_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting Color Range: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_COLOR_RANGE, val, $"Color Range: {rb.Content}");
        }
        #endregion

        #region Input Handlers
        // VCP 0x60 SET is strictly disabled due to confirmed firmware bug in 0x00490C27 (EUR-1.0.1 / EUR-1.0.2).
        #endregion

        #region System Handlers
        private async void RbOsdLanguage_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting OSD Language: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_OSD_LANGUAGE_WRITE, val, $"OSD Language: {rb.Content}");
        }

        private void SliderOsdHPos_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized || _isUpdatingUi) return;
            uint val = (uint)Math.Round(SliderOsdHPos.Value);
            TxtOsdHPosVal.Text = $"{val}";
            _pendingOsdHPos = val;
            _osdHPosTimer?.Stop();
            _osdHPosTimer?.Start();
        }

        private void SliderOsdVPos_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized || _isUpdatingUi) return;
            uint val = (uint)Math.Round(SliderOsdVPos.Value);
            TxtOsdVPosVal.Text = $"{val}";
            _pendingOsdVPos = val;
            _osdVPosTimer?.Stop();
            _osdVPosTimer?.Start();
        }

        private async void RbOsdTimeout_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting OSD Timeout: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_OSD_TIMEOUT, val, $"OSD Timeout: {rb.Content}");
        }

        private async void RbOsdTransparency_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting OSD Transparency: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_OSD_TRANSPARENCY, val, $"OSD Transparency: {rb.Content}");
        }

        private async void RbOsdStyle_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting OSD Style: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_OSD_STYLE, val, $"OSD Style: {rb.Content}");
        }

        private async void BtnPowerStandby_Click(object sender, RoutedEventArgs e)
        {
            SetStatus("Putting monitor into DPMS Standby...");
            await SendVcpAsync(DdcciHelper.VCP_POWER_MODE, 4, "Monitor set to Standby");
        }

        private async void BtnPowerOff_Click(object sender, RoutedEventArgs e)
        {
            var res = MessageBox.Show(
                "Turn the monitor power OFF?\n(You will need to press the monitor's physical power button to turn it back on.)",
                "Confirm Monitor Power Off",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (res != MessageBoxResult.Yes) return;

            SetStatus("Turning monitor Off...");
            await SendVcpAsync(DdcciHelper.VCP_POWER_MODE, 5, "Power Off command sent");
        }

        private async void BtnResetBrightContrast_Click(object sender, RoutedEventArgs e)
        {
            var res = MessageBox.Show(
                "Reset Brightness and Contrast to factory defaults?",
                "Confirm Brightness & Contrast Reset",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (res != MessageBoxResult.Yes) return;

            SetStatus("Resetting Brightness & Contrast...");
            await SendVcpAsync(DdcciHelper.VCP_RESET_BRIGHT_CONTRAST, 1, "Brightness & Contrast reset");
            await Task.Delay(600);
            _loadedFeatures.Remove("brightness");
            _loadedFeatures.Remove("contrast");
        }

        private async void BtnResetColor_Click(object sender, RoutedEventArgs e)
        {
            var res = MessageBox.Show(
                "Reset Color settings (Color Temp, User RGB, Gamma, Hue/Sat) to factory defaults?",
                "Confirm Color Reset",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (res != MessageBoxResult.Yes) return;

            SetStatus("Resetting Color settings...");
            bool ok = await SendVcpAsync(DdcciHelper.VCP_RESET_COLOR, 1, "Color settings reset");
            if (!ok)
            {
                Log("MCCS Reset Color (0x08) failed -> falling back to User RGB / Hue / Saturation resets.");
                await ResetUserRgbInternalAsync();
                await ResetHueInternalAsync();
                await ResetSatInternalAsync();
            }
            await Task.Delay(600);
            _loadedFeatures.Remove("colortemp");
            _loadedFeatures.Remove("gamma");
            _loadedFeatures.Remove("hue");
            _loadedFeatures.Remove("sat");
        }

        private async void BtnFactoryReset_Click(object sender, RoutedEventArgs e)
        {
            var res = MessageBox.Show(
                "Reset all monitor OSD settings to factory defaults?",
                "Confirm Factory Reset",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (res != MessageBoxResult.Yes) return;

            SetStatus("Performing Factory Reset...");
            await SendVcpAsync(DdcciHelper.VCP_FACTORY_RESET, 1, "Factory Reset sent");
            await Task.Delay(1500);
            await LoadForActiveTabAsync(forceReload: true, forceReEnumerate: false);
        }

        private async void RbLed_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting LED Indicator: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_LED_INDICATOR, val, $"LED Indicator: {rb.Content}");
        }

        private void SliderVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized || _isUpdatingUi) return;
            if (TxtVolumeVal != null)
            {
                uint val = (uint)Math.Round(SliderVolume.Value);
                TxtVolumeVal.Text = $"{val}%";
                _pendingVolume = val;
            }
            _volumeTimer?.Stop();
            _volumeTimer?.Start();
        }

        private async void BtnQuickVolume_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || sender is not Button btn || !uint.TryParse(btn.Tag?.ToString(), out uint val)) return;
            await ApplyQuickVolumeAsync(val);
        }

        private async Task ApplyQuickVolumeAsync(uint val)
        {
            _volumeTimer?.Stop();
            _isUpdatingUi = true;
            try
            {
                SliderVolume.Value = val;
                TxtVolumeVal.Text = $"{val}%";
                _pendingVolume = val;
            }
            finally { _isUpdatingUi = false; }

            await SendVcpAsync(DdcciHelper.VCP_VOLUME, val, $"Volume: {val}%");
        }

        private async void RbAudioMute_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting Audio Mute: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_AUDIO_MUTE, val, $"Audio: {rb.Content}");
        }
        #endregion

        private async void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            CancelPendingDisplayChange();
            await LoadForActiveTabAsync(forceReload: true, forceReEnumerate: true);
        }

        private async Task<FactoryCalibrationTelemetry> RunElevatedKtcCalibrationInfoAsync()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string cliPath = Path.Combine(baseDir, "ktc.exe");
            if (!File.Exists(cliPath)) cliPath = Path.Combine(baseDir, "KtcQuickControl.exe");
            if (!File.Exists(cliPath))
            {
                return new FactoryCalibrationTelemetry(false, AdminRequired: true, VendorName: "Intel IGCL",
                    Message: "ktc.exe not found — please run KtcMonitorControl.exe as Administrator for Intel GPU.");
            }

            string tempJson = Path.Combine(Path.GetTempPath(), $"ktc_cal_{Guid.NewGuid():N}.json");
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = cliPath,
                    Arguments = $"--calibration-info --json --out \"{tempJson}\"",
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                };
                using var proc = System.Diagnostics.Process.Start(psi);
                if (proc == null)
                {
                    return new FactoryCalibrationTelemetry(false, AdminRequired: true, VendorName: "Intel IGCL",
                        Message: "Could not start elevated helper.");
                }

                await proc.WaitForExitAsync();
                if (!File.Exists(tempJson))
                {
                    return new FactoryCalibrationTelemetry(false, VendorName: "Intel IGCL",
                        Message: $"Elevated helper failed (exit code {proc.ExitCode})");
                }

                string json = await File.ReadAllTextAsync(tempJson);
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var root = doc.RootElement;

                static byte[]? ReadByteArray(System.Text.Json.JsonElement el, string prop)
                {
                    if (!el.TryGetProperty(prop, out var v) || v.ValueKind != System.Text.Json.JsonValueKind.Array) return null;
                    var list = new List<byte>();
                    foreach (var item in v.EnumerateArray())
                        if (item.TryGetInt32(out int n) && n >= 0 && n <= 255) list.Add((byte)n);
                    return list.Count > 0 ? list.ToArray() : null;
                }

                static byte[]? ParseHex(System.Text.Json.JsonElement el, string prop)
                {
                    if (!el.TryGetProperty(prop, out var v) || v.ValueKind != System.Text.Json.JsonValueKind.String) return null;
                    string? s = v.GetString();
                    if (string.IsNullOrWhiteSpace(s) || s == "—") return null;
                    var parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    var list = new List<byte>(parts.Length);
                    foreach (var p in parts)
                    {
                        if (byte.TryParse(p, System.Globalization.NumberStyles.HexNumber, null, out byte b)) list.Add(b);
                    }
                    return list.Count > 0 ? list.ToArray() : null;
                }

                static string? ReadStr(System.Text.Json.JsonElement el, string prop) =>
                    el.TryGetProperty(prop, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;

                bool ok = root.TryGetProperty("success", out var okEl) && okEl.ValueKind == System.Text.Json.JsonValueKind.True;
                bool adminReq = root.TryGetProperty("adminRequired", out var admEl) && admEl.ValueKind == System.Text.Json.JsonValueKind.True;
                return new FactoryCalibrationTelemetry(
                    ok,
                    AdminRequired: adminReq,
                    VendorName: ReadStr(root, "vendor") ?? "Intel IGCL",
                    Protocol: ReadStr(root, "protocol"),
                    Version: ReadStr(root, "version"),
                    FactoryWbRgbGain: ReadByteArray(root, "factoryWbRgbGain"),
                    ActiveLutSlot: ParseHex(root, "activeLutSlotHex"),
                    CalibrationHeader: ParseHex(root, "calibrationHeaderHex"),
                    Capabilities: ParseHex(root, "capabilitiesHex"),
                    GamutMeta: ParseHex(root, "gamutMetaHex"),
                    PresetLutMeta: ParseHex(root, "presetLutMetaHex"),
                    HdrLdState: ParseHex(root, "hdrLdStateHex"),
                    SixAxisLuma: ReadByteArray(root, "sixAxisLuminance"),
                    Message: ReadStr(root, "message"));
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return new FactoryCalibrationTelemetry(false, AdminRequired: true, VendorName: "Intel IGCL",
                    Message: "Administrator elevation cancelled.");
            }
            catch (Exception ex)
            {
                Log($"RunElevatedKtcCalibrationInfoAsync EXCEPTION: {ex.Message}");
                return new FactoryCalibrationTelemetry(false, VendorName: "Intel IGCL", Message: ex.Message);
            }
            finally
            {
                try { if (File.Exists(tempJson)) File.Delete(tempJson); } catch { }
            }
        }

        private async void BtnInspectCalibration_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized) return;
            BtnInspectCalibration.IsEnabled = false;
            SetStatus("Reading factory calibration & LUT telemetry (zycolor VCP 0x81, read-only)...");
            try
            {
                FactoryCalibrationTelemetry cal;
                await _ddcGate.WaitAsync();
                try
                {
                    cal = await Task.Run(() => _hsp.ReadFactoryCalibrationTelemetry());
                    if (cal.AdminRequired)
                    {
                        cal = await RunElevatedKtcCalibrationInfoAsync();
                    }
                }
                finally
                {
                    _ddcGate.Release();
                }

                PanelCalibrationTelemetry.Visibility = Visibility.Visible;
                if (!cal.Success)
                {
                    TxtCalProtocol.Text = cal.AdminRequired
                        ? "Run as Administrator (Intel GPU raw I2C)"
                        : $"Unavailable ({cal.Message})";
                    TxtCalWbGain.Text = "—";
                    TxtCalSixAxisLuma.Text = "—";
                    TxtCalLutSlot.Text = "—";
                    TxtCalHeader.Text = "—";
                    TxtCalCapabilities.Text = "—";
                    TxtCalGamutMeta.Text = "—";
                    TxtCalPresetMeta.Text = "—";
                    TxtCalHdrLdState.Text = "—";
                    SetStatus(cal.Message ?? "Factory calibration telemetry unavailable");
                    return;
                }

                TxtCalProtocol.Text = $"{cal.Protocol} {cal.Version} ({cal.VendorName})";

                TxtCalWbGain.Text = cal.FactoryWbRgbGain is { Length: >= 3 } wb
                    ? $"R {wb[0]} · G {wb[1]} · B {wb[2]}  [{HspScalingService.FormatHex(wb)}]"
                    : HspScalingService.FormatHex(cal.FactoryWbRgbGain);

                TxtCalSixAxisLuma.Text = cal.SixAxisLuma is { Length: >= 6 } luma
                    ? $"R {luma[0]} · Y {luma[1]} · G {luma[2]} · C {luma[3]} · B {luma[4]} · M {luma[5]}"
                    : HspScalingService.FormatHex(cal.SixAxisLuma);

                TxtCalLutSlot.Text = HspScalingService.FormatHex(cal.ActiveLutSlot);
                TxtCalHeader.Text = HspScalingService.FormatHex(cal.CalibrationHeader);
                TxtCalCapabilities.Text = HspScalingService.FormatHex(cal.Capabilities);
                TxtCalGamutMeta.Text = HspScalingService.FormatHex(cal.GamutMeta);
                TxtCalPresetMeta.Text = HspScalingService.FormatHex(cal.PresetLutMeta);
                TxtCalHdrLdState.Text = HspScalingService.FormatHex(cal.HdrLdState);

                SetStatus($"Factory calibration telemetry loaded ({cal.Protocol} {cal.Version} via {cal.VendorName}).");
            }
            catch (Exception ex)
            {
                Log($"BtnInspectCalibration_Click EXCEPTION: {ex.Message}");
                SetStatus($"Calibration telemetry error: {ex.Message}");
            }
            finally
            {
                BtnInspectCalibration.IsEnabled = true;
            }
        }

        private void SetStatus(string msg)
        {
            TxtStatus.Text = $"{DateTime.Now:HH:mm:ss} — {msg}";
        }
    }

    public static class PopupPlacementHelper
    {
        public static readonly DependencyProperty ForceLeftAlignProperty =
            DependencyProperty.RegisterAttached(
                "ForceLeftAlign",
                typeof(bool),
                typeof(PopupPlacementHelper),
                new PropertyMetadata(false, OnForceLeftAlignChanged));

        public static bool GetForceLeftAlign(DependencyObject obj) => (bool)obj.GetValue(ForceLeftAlignProperty);
        public static void SetForceLeftAlign(DependencyObject obj, bool value) => obj.SetValue(ForceLeftAlignProperty, value);

        private static void OnForceLeftAlignChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is System.Windows.Controls.Primitives.Popup popup)
            {
                if ((bool)e.NewValue)
                {
                    popup.Placement = System.Windows.Controls.Primitives.PlacementMode.Custom;
                    popup.CustomPopupPlacementCallback = LeftAlignCallback;
                }
                else
                {
                    popup.CustomPopupPlacementCallback = null;
                }
            }
        }

        private static System.Windows.Controls.Primitives.CustomPopupPlacement[] LeftAlignCallback(
            Size popupSize, Size targetSize, Point offset)
        {
            return new[]
            {
                new System.Windows.Controls.Primitives.CustomPopupPlacement(
                    new Point(-8, targetSize.Height),
                    System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal),
                new System.Windows.Controls.Primitives.CustomPopupPlacement(
                    new Point(-8, -popupSize.Height + 10),
                    System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)
            };
        }
    }
}
