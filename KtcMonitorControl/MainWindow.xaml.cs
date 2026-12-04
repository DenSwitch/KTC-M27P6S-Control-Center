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
        private bool _isInitialized = false;
        private bool _isLoading = false;
        private int _refreshGeneration = 0;
        private string? _editingPresetId = null;

        private CancellationTokenSource? _refreshCts;
        private CancellationTokenSource? _displayChangeCts;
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

            Closing += (s, e) => Log($"Window Closing triggered. Cancel={e.Cancel}");
            Closed += (s, e) =>
            {
                CancelActiveRefresh();
                CancelPendingDisplayChange();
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

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var helper = new WindowInteropHelper(this);
            var source = HwndSource.FromHwnd(helper.Handle);
            source?.AddHook(WndProc);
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
            var tealBrush = (System.Windows.Media.Brush)FindResource("AccentTeal");

            foreach (var group in _discoveredCards.GroupBy(c => c.CategoryTitle))
            {
                PanelFavoritesPicker.Children.Add(new TextBlock
                {
                    Text = group.Key,
                    FontSize = captionFont,
                    FontWeight = FontWeights.Bold,
                    Foreground = tealBrush,
                    Margin = new Thickness(0, 4, 0, 2)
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

                    // Collapse helper containers if none of their child cards are visible
                    GridBlackEqSharpness.Visibility = (CardBlackEq.Visibility == Visibility.Visible || CardSharpness.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
                    GridAspectProf.Visibility = (CardAspect.Visibility == Visibility.Visible || CardProfMode.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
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
                    foreach (var b in banners) b.Visibility = Visibility.Visible;
                    foreach (var u in _untaggedCards) u.Visibility = Visibility.Visible;
                    foreach (var card in _discoveredCards) card.Card.Visibility = Visibility.Visible;

                    GridBlackEqSharpness.Visibility = Visibility.Visible;
                    GridAspectProf.Visibility = Visibility.Visible;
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
                    TxtActiveSectionSub.Text = "Quick access to your presets and selected settings (fast startup & minimal I2C reads)";
                    break;
                case "presets":
                    TxtActiveSectionTitle.Text = "Custom Presets";
                    TxtActiveSectionSub.Text = "Create, edit, and apply multi-setting profiles in one click (supports Dual-Mode + DAC + Overdrive + Brightness)";
                    break;
                case "display":
                    TxtActiveSectionTitle.Text = "Display";
                    TxtActiveSectionSub.Text = "Brightness, Contrast, Black Equalize, Sharpness, Presets, Aspect Ratio, Professional Modes";
                    break;
                case "color":
                    TxtActiveSectionTitle.Text = "Color";
                    TxtActiveSectionSub.Text = "Color Temperature, User RGB, Gamma, 6-Axis Hue, 6-Axis Saturation, Low Blue Light, Color Range";
                    break;
                case "gaming":
                    TxtActiveSectionTitle.Text = "Gaming Setup";
                    TxtActiveSectionSub.Text = "Adaptive-Sync, Overdrive, Game Assist, Low Input Lag, Dynamic Clarity (DAC)";
                    break;
                case "advanced":
                    TxtActiveSectionTitle.Text = "Advanced Settings";
                    TxtActiveSectionSub.Text = "HDR, RGB Light, Local Dimming (Mini-LED), KVM, USB Sleep Power, Dual-Mode, Smart Uniformity, DSC";
                    break;
                case "input":
                    TxtActiveSectionTitle.Text = "Input";
                    TxtActiveSectionSub.Text = "Video input selection: Auto, DisplayPort, HDMI 1, HDMI 2, USB-C";
                    break;
                case "system":
                    TxtActiveSectionTitle.Text = "System Set";
                    TxtActiveSectionSub.Text = "LED Indicator, Audio Volume, Mute";
                    break;
                case "appsettings":
                    TxtActiveSectionTitle.Text = "App Settings";
                    TxtActiveSectionSub.Text = "Startup category, loading lock / command queue behavior, and Favorites customization";
                    break;
                default:
                    TxtActiveSectionTitle.Text = "All Settings";
                    TxtActiveSectionSub.Text = "Direct hardware control matching physical monitor OSD";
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
            ChkEnableLogging.IsChecked = _settings.EnableDiagnosticLogging;

            RbDefFav.IsChecked = (_settings.DefaultTab == "favorites");
            RbDefPresets.IsChecked = (_settings.DefaultTab == "presets");
            RbDefAll.IsChecked = (_settings.DefaultTab == "all");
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
            _settings.EnableDiagnosticLogging = ChkEnableLogging.IsChecked == true;
            _loggingEnabled = _settings.EnableDiagnosticLogging;
            _settings.Save();
            SetLoadingState(_isLoading);
            UpdateHeaderBadge(_cachedState);
            SetStatus("App settings saved.");
        }

        private void UpdateHeaderBadge(MonitorStateSnapshot data)
        {
            if (data == null || !data.Connected) return;
            string hdrTag = data.WindowsHdr ? "HDR" : "SDR";
            string winStr = $"{data.Width}×{data.Height} @ {data.RefreshRate}Hz";
            string scalerStr = (data.HwResWidth > 0 && data.HwResHeight > 0 && data.VerticalFreqX100 > 0)
                ? $"{data.HwResWidth}×{data.HwResHeight} @ {(data.VerticalFreqX100 / 100.0).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}Hz"
                : winStr;

            TxtSidebarMonitorInfo.Text = $"KTC M27P6S\nMode: {scalerStr}";
            TxtSidebarMonitorInfo.Foreground = System.Windows.Media.Brushes.LightGreen;
            TxtHeaderBadge.Foreground = (System.Windows.Media.Brush)FindResource("AccentTeal");

            if (_settings.HideWindowsModeInHeader)
            {
                TxtHeaderBadge.Text = $"{scalerStr} / {hdrTag}";
            }
            else
            {
                TxtHeaderBadge.Text = $"Scaler: {scalerStr}  |  Win: {winStr} / {hdrTag}";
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
            var quickStyle = (Style)FindResource("QuickButton");
            var cardStyle = (Style)FindResource("CardPanel");
            var bodyFont = (double)FindResource("FontBody");
            var captionFont = (double)FindResource("FontCaption");

            foreach (var preset in _settings.Presets)
            {
                var p = preset;

                // 1. Compact one-click button for Favorites Quick Presets strip
                var stripBtn = new Button
                {
                    Content = $"⚡ {p.Name}",
                    Style = accentStyle,
                    Margin = new Thickness(0, 0, 8, 6),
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
                    FontWeight = FontWeights.Bold,
                    Foreground = System.Windows.Media.Brushes.White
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

                var btnApply = new Button { Content = "Apply", Style = accentStyle, Margin = new Thickness(0, 0, 6, 0) };
                btnApply.Click += async (s, e) => await ApplyPresetAsync(p);
                btnStack.Children.Add(btnApply);

                var btnEdit = new Button { Content = "Edit", Style = quickStyle, Padding = new Thickness(10, 6, 10, 6), FontSize = bodyFont, Foreground = System.Windows.Media.Brushes.White, Margin = new Thickness(0, 0, 6, 0) };
                btnEdit.Click += (s, e) => OpenPresetEditor(p, p);
                btnStack.Children.Add(btnEdit);

                var btnDelete = new Button { Content = "Delete", Style = quickStyle, Padding = new Thickness(10, 6, 10, 6), FontSize = bodyFont, Foreground = System.Windows.Media.Brushes.IndianRed };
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

            Log($"Applying preset '{preset.Name}': {preset.BuildSummary()}");
            CancelActiveRefresh();
            CancelPendingDisplayChange();
            SetLoadingState(true);

            bool changingDualMode = preset.DualMode.HasValue &&
                (!_loadedFeatures.Contains("dualmode") || _cachedState.DualMode != preset.DualMode.Value);

            if (changingDualMode)
            {
                _dualModeSwitchInProgress = true;
            }

            try
            {
                // Step 1: If Dual-Mode is changing, switch it FIRST and wait for DP PHY + target resolution + scaler settle
                if (changingDualMode)
                {
                    uint targetDm = preset.DualMode!.Value;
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

                // Step 2: Apply remaining settings in hardware-safe order:
                //   a) Sync / HDR / Mode toggles first (may unlock DAC or Brightness)
                //   b) DAC (backlight strobe) before Brightness, with a brief settle pause
                //   c) Brightness / Contrast / Color last so DAC or Local Dimming doesn't overwrite them
                var cmds = new List<(byte code, uint val, int settleMs)>();
                if (preset.AdaptiveSync.HasValue) cmds.Add((DdcciHelper.VCP_ADAPTIVE_SYNC, preset.AdaptiveSync.Value, 80));
                if (preset.Hdr.HasValue) cmds.Add((DdcciHelper.VCP_HDR, preset.Hdr.Value, 120));
                if (preset.ProfMode.HasValue) cmds.Add((DdcciHelper.VCP_PROFESSIONAL_MODE, preset.ProfMode.Value, 80));
                if (preset.LowInputLag.HasValue) cmds.Add((DdcciHelper.VCP_LOW_INPUT_LAG, preset.LowInputLag.Value, 60));
                if (preset.Overdrive.HasValue) cmds.Add((DdcciHelper.VCP_OVERDRIVE, preset.Overdrive.Value, 60));
                if (preset.LocalDimming.HasValue) cmds.Add((DdcciHelper.VCP_LOCAL_DIMMING, preset.LocalDimming.Value, 100));
                if (preset.Dac.HasValue) cmds.Add((DdcciHelper.VCP_DAC_MPRT, preset.Dac.Value, 180));
                if (preset.ColorTemp.HasValue) cmds.Add((DdcciHelper.VCP_COLOR_TEMP, preset.ColorTemp.Value, 60));
                if (preset.LowBlue.HasValue) cmds.Add((DdcciHelper.VCP_LOW_BLUE_LIGHT, preset.LowBlue.Value, 60));
                if (preset.Brightness.HasValue) cmds.Add((DdcciHelper.VCP_BRIGHTNESS, Math.Clamp(preset.Brightness.Value, 0u, 100u), 60));
                if (preset.Contrast.HasValue) cmds.Add((DdcciHelper.VCP_CONTRAST, Math.Clamp(preset.Contrast.Value, 0u, 100u), 60));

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

                // Step 3: Invalidate cache and refresh active tab if it shows monitor controls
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
                await _ddcGate.WaitAsync();
                try
                {
                    snap = await Task.Run(() =>
                    {
                        if (!_ddcci.IsConnected) _ddcci.RefreshMonitors(CancellationToken.None, maxEnumAttempts: 2);
                        return _ddcci.ReadFeatureKeys(keys, _cachedState, CancellationToken.None);
                    });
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
                    DualMode = snap.DualMode,
                    Brightness = snap.Brightness,
                    Contrast = snap.Contrast,
                    Overdrive = snap.Overdrive,
                    Dac = snap.Dac,
                    LocalDimming = snap.LocalDimming,
                    AdaptiveSync = snap.AdaptiveSync,
                    LowInputLag = snap.LowInputLag,
                    Hdr = snap.Hdr,
                    ProfMode = snap.ProfMode,
                    ColorTemp = snap.ColorTemp,
                    LowBlue = snap.LowBlue
                };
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
            _editingPresetId = existing?.Id;
            TxtPresetEditorTitle.Text = existing == null ? "New Preset" : $"Edit Preset: {existing.Name}";
            TxtPresetName.Text = values.Name;
            TxtPresetBrightness.Text = values.Brightness?.ToString() ?? "";
            TxtPresetContrast.Text = values.Contrast?.ToString() ?? "";

            SelectComboByTag(CmbPresetDualMode, values.DualMode);
            SelectComboByTag(CmbPresetDac, values.Dac);
            SelectComboByTag(CmbPresetOverdrive, values.Overdrive);
            SelectComboByTag(CmbPresetLocalDimming, values.LocalDimming);
            SelectComboByTag(CmbPresetSync, values.AdaptiveSync);
            SelectComboByTag(CmbPresetLag, values.LowInputLag);
            SelectComboByTag(CmbPresetHdr, values.Hdr);
            SelectComboByTag(CmbPresetProfMode, values.ProfMode);
            SelectComboByTag(CmbPresetColorTemp, values.ColorTemp);
            SelectComboByTag(CmbPresetLowBlue, values.LowBlue);

            BorderPresetEditor.Visibility = Visibility.Visible;
            MainScrollViewer.ScrollToBottom();
        }

        private static void SelectComboByTag(ComboBox cmb, uint? val)
        {
            string target = val.HasValue ? val.Value.ToString() : "";
            for (int i = 0; i < cmb.Items.Count; i++)
            {
                if (cmb.Items[i] is ComboBoxItem item && (item.Tag?.ToString() ?? "") == target)
                {
                    cmb.SelectedIndex = i;
                    return;
                }
            }
            cmb.SelectedIndex = 0;
        }

        private static uint? ReadComboTag(ComboBox cmb)
        {
            if (cmb.SelectedItem is ComboBoxItem item && uint.TryParse(item.Tag?.ToString(), out uint v))
                return v;
            return null;
        }

        private static uint? ReadNullableUint(string text, uint min, uint max)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            return uint.TryParse(text.Trim(), out uint v) ? Math.Clamp(v, min, max) : null;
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
            target.DualMode = ReadComboTag(CmbPresetDualMode);
            target.Brightness = ReadNullableUint(TxtPresetBrightness.Text, 0, 100);
            target.Contrast = ReadNullableUint(TxtPresetContrast.Text, 0, 100);
            target.Dac = ReadComboTag(CmbPresetDac);
            target.Overdrive = ReadComboTag(CmbPresetOverdrive);
            target.LocalDimming = ReadComboTag(CmbPresetLocalDimming);
            target.AdaptiveSync = ReadComboTag(CmbPresetSync);
            target.LowInputLag = ReadComboTag(CmbPresetLag);
            target.Hdr = ReadComboTag(CmbPresetHdr);
            target.ProfMode = ReadComboTag(CmbPresetProfMode);
            target.ColorTemp = ReadComboTag(CmbPresetColorTemp);
            target.LowBlue = ReadComboTag(CmbPresetLowBlue);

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
                    TxtSidebarMonitorInfo.Text = "Monitor not detected.\nCheck cable or DDC/CI in OSD.";
                    TxtSidebarMonitorInfo.Foreground = System.Windows.Media.Brushes.OrangeRed;
                    SetStatus("Monitor not responding. Click Refresh to retry.");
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
                    RbTempPreset.IsChecked = (data.ColorTemp == 0);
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
                if (Has("dualmode"))
                {
                    RbDm4K.IsChecked = (data.DualMode == 0);
                    RbDmFhd.IsChecked = (data.DualMode == 1);
                }
                if (Has("dcr"))
                {
                    RbDcrOff.IsChecked = (data.UsbSleep == 0);
                    RbDcrOn.IsChecked = (data.UsbSleep >= 1);
                }
                if (Has("dsc"))
                {
                    RbDscOff.IsChecked = (data.Dsc == 0);
                    RbDscOn.IsChecked = (data.Dsc >= 1);
                }

                // Input & System
                if (Has("input"))
                {
                    RbInputAuto.IsChecked = (data.InputSource == 0);
                    RbInputDp.IsChecked = (data.InputSource == 15);
                    RbInputHdmi1.IsChecked = (data.InputSource == 17);
                    RbInputHdmi2.IsChecked = (data.InputSource == 18);
                    RbInputTypeC.IsChecked = (data.InputSource == 16 || data.InputSource == 27);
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
            await SendVcpAsync(DdcciHelper.VCP_CROSSHAIR, val, $"Crosshair: {label}");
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

            string label = val == 1 ? "FHD @ 320Hz" : "4K @ 160Hz";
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
            }
            finally
            {
                _lastDualModeCompleteUtc = DateTime.UtcNow;
                _dualModeSwitchInProgress = false;
            }
        }

        private async void RbLocalDimming_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting Local Dimming: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_LOCAL_DIMMING, val, $"Local Dimming: {rb.Content}");
        }

        private async void RbSmartUniformity_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting Smart Uniformity: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_SMART_UNIFORMITY, val, $"Smart Uniformity: {rb.Content}");
        }

        private async void RbDsc_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting DSC: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_DSC, val, $"DSC: {rb.Content}");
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
            await SendVcpAsync(DdcciHelper.VCP_USB_SLEEP, val, $"DCR: {rb.Content}");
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

        private async void BtnResetUserRgb_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized) return;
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

            await SendMultipleVcpAsync(new[]
            {
                (DdcciHelper.VCP_COLOR_TEMP_RED, 50u),
                (DdcciHelper.VCP_COLOR_TEMP_GREEN, 50u),
                (DdcciHelper.VCP_COLOR_TEMP_BLUE, 50u)
            }, "Reset User RGB to 50");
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

        private async void BtnResetHue_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized) return;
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

            await SendMultipleVcpAsync(new[]
            {
                (DdcciHelper.VCP_HUE_RED, 50u),
                (DdcciHelper.VCP_HUE_GREEN, 50u),
                (DdcciHelper.VCP_HUE_BLUE, 50u),
                (DdcciHelper.VCP_HUE_CYAN, 50u),
                (DdcciHelper.VCP_HUE_MAGENTA, 50u),
                (DdcciHelper.VCP_HUE_YELLOW, 50u)
            }, "Reset 6-Axis Hue to 50");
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

        private async void BtnResetSat_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized) return;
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

            await SendMultipleVcpAsync(new[]
            {
                (DdcciHelper.VCP_SAT_RED, 50u),
                (DdcciHelper.VCP_SAT_GREEN, 50u),
                (DdcciHelper.VCP_SAT_BLUE, 50u),
                (DdcciHelper.VCP_SAT_CYAN, 50u),
                (DdcciHelper.VCP_SAT_MAGENTA, 50u),
                (DdcciHelper.VCP_SAT_YELLOW, 50u)
            }, "Reset 6-Axis Saturation to 50");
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
        private async void RbInputSource_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Switching Input Source to {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_INPUT_SOURCE, val, $"Input Source: {rb.Content}");
        }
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

        private async void RbOsdRotation_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || _isUpdatingUi || sender is not RadioButton rb || !uint.TryParse(rb.Tag?.ToString(), out uint val)) return;
            SetStatus($"Setting OSD Rotation: {rb.Content}...");
            await SendVcpAsync(DdcciHelper.VCP_OSD_ROTATION, val, $"OSD Rotation: {rb.Content}");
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
            await SendVcpAsync(DdcciHelper.VCP_RESET_COLOR, 1, "Color settings reset");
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

        private void SetStatus(string msg)
        {
            TxtStatus.Text = $"{DateTime.Now:HH:mm:ss} — {msg}";
        }
    }
}
