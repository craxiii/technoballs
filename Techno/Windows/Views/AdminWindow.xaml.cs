using System;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Techno.Models;
using Techno.Services;
using Techno.Windows.Controls;
using Techno.Windows.Controls.AdminFeatures;

namespace Techno.Windows
{
    public partial class AdminWindow : UserControl
    {
        private const string DefaultName = "Admin Name";
        private const string DefaultPosition = "Administrator";
        private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
        private const string AvatarErrorTag = "[AdminWindow Avatar Error]";
        private const int AvatarDecodeWidth = 120;

        private static readonly HttpClient _httpClient = new HttpClient();
        private readonly UserProfile _currentUser = null!;
        private bool _isProfileExpanded;
        private bool _isRefreshing;
        private bool _isSidebarExpanded;
        private bool _isNavPanelExpanded = true;
        private bool _isDarkMode = true;

        private Button? _currentActiveNavButton;
        private TextBlock? _currentActiveNavText;

        // View Instances
        private RosterPlanning? _rosterPlanningView;
        private ForecastTraining? _forecastTrainingView;
        private Approvals? _approvalsView;
        private Personnel? _personnelView;

        static AdminWindow()
        {
            _httpClient.DefaultRequestHeaders.Add("User-Agent", UserAgent);
        }

        public AdminWindow()
        {
            InitializeComponent();

            if (DesignerProperties.GetIsInDesignMode(this))
            {
                EnableDesignModePreview();
            }

            // Default view on launch
            BtnRosterPlanning_Click(this, new RoutedEventArgs());
        }

        public AdminWindow(UserProfile user) : this()
        {
            _currentUser = user;

            if (user != null)
            {
                string name = string.IsNullOrEmpty(user.Name) ? DefaultName : user.Name;
                string position = string.IsNullOrEmpty(user.Position) ? DefaultPosition : user.Position;

                TxtNameCollapsed.Text = name;
                TxtNameExpanded.Text = name;

                TxtPositionCollapsed.Text = position;
                TxtPositionExpanded.Text = position;

                _ = LoadSidebarAvatarAsync(_currentUser.Username, _currentUser.AvatarUrl ?? string.Empty);
            }
        }

        private void EnableDesignModePreview()
        {
            GridLeftStrip.Width = 140;

            ImgAppLogo.Visibility = Visibility.Collapsed;
            ImgFullLogo.Visibility = Visibility.Visible;
            ImgFullLogo.Opacity = 1;

            TxtToggleSidebar.Visibility = Visibility.Visible;
            TxtRefresh.Visibility = Visibility.Visible;
            TxtSwitchMode.Visibility = Visibility.Visible;
            TxtTool.Visibility = Visibility.Visible;
            TxtSettings.Visibility = Visibility.Visible;
            TxtLogout.Visibility = Visibility.Visible;
        }

        #region Sidebar Active Highlight Management (Lag-Free Dynamic Binding)

        private void HighlightActiveNavButton(Button activeButton, TextBlock activeText)
        {
            _currentActiveNavButton = activeButton;
            _currentActiveNavText = activeText;

            var inactiveTextFg = (SolidColorBrush)FindResource("FeatureColorBrush");
            var activeTextFg = (SolidColorBrush)FindResource("MainTextBrush");

            // Clear local background overrides
            BtnRosterPlanning.ClearValue(Button.BackgroundProperty);
            BtnForecastTraining.ClearValue(Button.BackgroundProperty);
            BtnApprovals.ClearValue(Button.BackgroundProperty);
            BtnPersonnel.ClearValue(Button.BackgroundProperty);
            BtnExportData.ClearValue(Button.BackgroundProperty);

            BtnRosterPlanning.Tag = null;
            BtnForecastTraining.Tag = null;
            BtnApprovals.Tag = null;
            BtnPersonnel.Tag = null;
            BtnExportData.Tag = null;

            TxtNavRoster.Foreground = inactiveTextFg;
            TxtNavForecast.Foreground = inactiveTextFg;
            TxtNavApprovals.Foreground = inactiveTextFg;
            TxtNavPersonnel.Foreground = inactiveTextFg;
            TxtNavExport.Foreground = inactiveTextFg;

            // Activate target tab
            activeButton.Tag = "Active";
            activeText.Foreground = activeTextFg;

            // Update sidebar refresh label & tooltip based on active window
            bool isRosterView = activeButton == BtnRosterPlanning;
            TxtRefresh.Text = isRosterView ? "Reset" : "Refresh";
            BtnRefresh.ToolTip = isRosterView
                ? "Reset or revert roster changes for the selected week"
                : "Refresh current view data";
        }

        #endregion

        private void BtnRosterPlanning_Click(object sender, RoutedEventArgs e)
        {
            HighlightActiveNavButton(BtnRosterPlanning, TxtNavRoster);
            UserSettingsOverlay.Visibility = Visibility.Collapsed;
            UserSettingsHost.Content = null;

            if (_rosterPlanningView == null)
            {
                _rosterPlanningView = new RosterPlanning();
                _rosterPlanningView.RequestNavigateToForecast += RosterPlanningView_RequestNavigateToForecast;
            }

            ContentHost.Content = _rosterPlanningView;
        }

        private void RosterPlanningView_RequestNavigateToForecast(object? sender, EventArgs e)
        {
            BtnForecastTraining_Click(this, new RoutedEventArgs());
        }

        private void BtnForecastTraining_Click(object sender, RoutedEventArgs e)
        {
            HighlightActiveNavButton(BtnForecastTraining, TxtNavForecast);
            UserSettingsOverlay.Visibility = Visibility.Collapsed;
            UserSettingsHost.Content = null;

            if (_forecastTrainingView == null)
            {
                _forecastTrainingView = new ForecastTraining();
            }
            else
            {
                _ = _forecastTrainingView.RefreshDashboardDataAsync();
            }

            ContentHost.Content = _forecastTrainingView;
        }

        private void BtnApprovals_Click(object sender, RoutedEventArgs e)
        {
            HighlightActiveNavButton(BtnApprovals, TxtNavApprovals);
            UserSettingsOverlay.Visibility = Visibility.Collapsed;
            UserSettingsHost.Content = null;

            if (_approvalsView == null)
            {
                _approvalsView = new Approvals();
            }
            else
            {
                _ = _approvalsView.LoadApprovalsQueueAsync();
            }

            ContentHost.Content = _approvalsView;
        }

        private void BtnPersonnel_Click(object sender, RoutedEventArgs e)
        {
            HighlightActiveNavButton(BtnPersonnel, TxtNavPersonnel);
            UserSettingsOverlay.Visibility = Visibility.Collapsed;
            UserSettingsHost.Content = null;

            if (_personnelView == null)
            {
                _personnelView = new Personnel();
            }
            else
            {
                _ = _personnelView.LoadPersonnelAsync();
            }

            ContentHost.Content = _personnelView;
        }

        private void BtnExportData_Click(object sender, RoutedEventArgs e)
        {
            HighlightActiveNavButton(BtnExportData, TxtNavExport);
            UserSettingsOverlay.Visibility = Visibility.Collapsed;
            UserSettingsHost.Content = null;
            ContentHost.Content = null; // Blank placeholder
        }

        private void BtnToggleSidebar_Click(object sender, RoutedEventArgs e)
        {
            _isSidebarExpanded = !_isSidebarExpanded;
            double targetWidth = _isSidebarExpanded ? 140 : 44;
            double targetAngle = _isSidebarExpanded ? 180 : 0;

            var widthAnim = new DoubleAnimation
            {
                To = targetWidth,
                Duration = TimeSpan.FromSeconds(0.25),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };

            var rotateAnim = new DoubleAnimation
            {
                To = targetAngle,
                Duration = TimeSpan.FromSeconds(0.25),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            ToggleSidebarRotate.BeginAnimation(RotateTransform.AngleProperty, rotateAnim);

            if (_isSidebarExpanded)
            {
                ImgAppLogo.Visibility = Visibility.Collapsed;
                ImgFullLogo.Visibility = Visibility.Visible;
                var fadeInLogo = new DoubleAnimation(0.0, 1.0, TimeSpan.FromSeconds(0.25))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                ImgFullLogo.BeginAnimation(OpacityProperty, fadeInLogo);
            }
            else
            {
                var fadeOutLogo = new DoubleAnimation(1.0, 0.0, TimeSpan.FromSeconds(0.18))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
                };
                fadeOutLogo.Completed += (s, ev) =>
                {
                    if (!_isSidebarExpanded)
                    {
                        ImgFullLogo.Visibility = Visibility.Collapsed;
                        ImgAppLogo.Visibility = Visibility.Visible;
                    }
                };
                ImgFullLogo.BeginAnimation(OpacityProperty, fadeOutLogo);
            }

            Visibility textVis = _isSidebarExpanded ? Visibility.Visible : Visibility.Collapsed;

            TxtToggleSidebar.Visibility = textVis;
            TxtRefresh.Visibility = textVis;
            TxtSwitchMode.Visibility = textVis;
            TxtTool.Visibility = textVis;
            TxtSettings.Visibility = textVis;
            TxtLogout.Visibility = textVis;

            GridLeftStrip.BeginAnimation(FrameworkElement.WidthProperty, widthAnim);
        }

        private void BtnAdminIcon_Click(object sender, RoutedEventArgs e)
        {
            _isNavPanelExpanded = !_isNavPanelExpanded;

            double gearTargetAngle = _isNavPanelExpanded ? 0 : -180;
            var gearRotateAnim = new DoubleAnimation
            {
                To = gearTargetAngle,
                Duration = TimeSpan.FromSeconds(0.25),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            AdminIconRotate.BeginAnimation(RotateTransform.AngleProperty, gearRotateAnim);

            double targetWidth = _isNavPanelExpanded ? 238 : 68;

            var widthAnim = new DoubleAnimation
            {
                To = targetWidth,
                Duration = TimeSpan.FromSeconds(0.25),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };

            Visibility textVis = _isNavPanelExpanded ? Visibility.Visible : Visibility.Collapsed;

            HeaderTitlePanel.Visibility = textVis;
            TxtNavRoster.Visibility = textVis;
            TxtNavForecast.Visibility = textVis;
            TxtNavApprovals.Visibility = textVis;
            TxtNavPersonnel.Visibility = textVis;
            TxtNavExport.Visibility = textVis;
            StackProfileTextCollapsed.Visibility = textVis;
            BtnExpandProfile.Visibility = textVis;

            if (!_isNavPanelExpanded && _isProfileExpanded)
            {
                BtnToggleProfile_Click(sender, e);
            }

            GridNavPanel.BeginAnimation(FrameworkElement.WidthProperty, widthAnim);
        }

        private void BtnSwitchMode_Click(object sender, RoutedEventArgs e)
        {
            _isDarkMode = !_isDarkMode;

            if (_isDarkMode)
            {
                // DARK MODE PALETTE
                MainBackgroundBrush.Color = (Color)ColorConverter.ConvertFromString("#060C23");
                Resources["PanelBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1F2539"));
                Resources["CardBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#192033"));
                Resources["SubContainerBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#13192B"));
                Resources["MainTextBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F8FAFC"));
                Resources["SubTextBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
                Resources["ManagerTitleBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#DCDCDC"));
                Resources["ManagerIconBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A334E"));
                Resources["DividerBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A334E"));
                Resources["FeatureColorBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#B4B5B7"));
                Resources["FeatureIconBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#17B8DA"));
                Resources["NavHoverBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A4B66"));
                Resources["NavActiveBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A4B66"));
                Resources["StripHoverBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A2A30"));
                Resources["StripFgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#B4B5B7"));

                Resources["ComboBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E293D"));
                Resources["ComboFgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#38BDF8"));
                Resources["ComboBorderBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#334155"));

                Resources["ExpiredRowBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A161A"));
                Resources["ExpiredAvatarBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#451A20"));
                Resources["ExpiredBadgeBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3B1E22"));
                Resources["ExpiredFgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#BA4D4D"));

                Resources["WarningBannerBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2D220E"));
                Resources["WarningBannerBorderBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#B45309"));
                Resources["WarningBannerFgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FBBF24"));
            }
            else
            {
                // SOFT LIGHT MODE PALETTE
                MainBackgroundBrush.Color = (Color)ColorConverter.ConvertFromString("#EAEFF5");
                Resources["PanelBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F8FAFC"));
                Resources["CardBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFFFFF"));
                Resources["SubContainerBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F1F5F9"));
                Resources["MainTextBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F172A"));
                Resources["SubTextBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#64748B"));
                Resources["ManagerTitleBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F172A"));
                Resources["ManagerIconBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E0F2FE"));
                Resources["DividerBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E2E8F0"));
                Resources["FeatureColorBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#475569"));
                Resources["FeatureIconBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0284C7"));
                Resources["NavHoverBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E2E8F0"));
                Resources["NavActiveBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E0F2FE"));
                Resources["StripHoverBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E2E8F0"));
                Resources["StripFgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#475569"));

                Resources["ComboBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F1F5F9"));
                Resources["ComboFgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0369A1"));
                Resources["ComboBorderBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CBD5E1"));

                Resources["ExpiredRowBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FEF2F2"));
                Resources["ExpiredAvatarBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FEE2E2"));
                Resources["ExpiredBadgeBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FEE2E2"));
                Resources["ExpiredFgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#DC2626"));

                Resources["WarningBannerBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FEF3C7"));
                Resources["WarningBannerBorderBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F59E0B"));
                Resources["WarningBannerFgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#92400E"));
            }

            if (_currentActiveNavButton != null && _currentActiveNavText != null)
            {
                HighlightActiveNavButton(_currentActiveNavButton, _currentActiveNavText);
            }

            TxtSwitchModeIcon.Text = _isDarkMode ? "\uE708" : "\uE706";
        }

        private void BtnToggleProfile_Click(object sender, RoutedEventArgs e)
        {
            _isProfileExpanded = !_isProfileExpanded;
            double targetHeight = _isProfileExpanded ? 210 : 44;

            var heightAnim = new DoubleAnimation
            {
                To = targetHeight,
                Duration = TimeSpan.FromSeconds(0.35),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };

            if (_isProfileExpanded)
            {
                GridExpandedProfile.Visibility = Visibility.Visible;

                var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromSeconds(0.15));
                fadeOut.Completed += (s, ev) => GridCollapsedProfile.Visibility = Visibility.Collapsed;
                GridCollapsedProfile.BeginAnimation(OpacityProperty, fadeOut);

                var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromSeconds(0.30))
                {
                    BeginTime = TimeSpan.FromSeconds(0.10)
                };
                GridExpandedProfile.BeginAnimation(OpacityProperty, fadeIn);
            }
            else
            {
                GridCollapsedProfile.Visibility = Visibility.Visible;

                var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromSeconds(0.15));
                fadeOut.Completed += (s, ev) => GridExpandedProfile.Visibility = Visibility.Collapsed;
                GridExpandedProfile.BeginAnimation(OpacityProperty, fadeOut);

                var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromSeconds(0.30))
                {
                    BeginTime = TimeSpan.FromSeconds(0.10)
                };
                GridCollapsedProfile.BeginAnimation(OpacityProperty, fadeIn);
            }

            ProfileBorder.BeginAnimation(HeightProperty, heightAnim);
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            if (_isRefreshing) return;

            _isRefreshing = true;

            if (ContentHost.Content == _rosterPlanningView && _rosterPlanningView != null)
            {
                _rosterPlanningView.OpenResetModal();
            }
            else if (ContentHost.Content == _personnelView && _personnelView != null)
            {
                _ = _personnelView.LoadPersonnelAsync();
            }
            else if (ContentHost.Content == _forecastTrainingView && _forecastTrainingView != null)
            {
                _ = _forecastTrainingView.RefreshDashboardDataAsync();
            }
            else if (ContentHost.Content == _approvalsView && _approvalsView != null)
            {
                _ = _approvalsView.LoadApprovalsQueueAsync();
            }

            var spinAnimation = new DoubleAnimation
            {
                From = 0,
                To = -360,
                Duration = TimeSpan.FromSeconds(0.8),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };

            spinAnimation.Completed += (s, ev) =>
            {
                RefreshRotate.BeginAnimation(RotateTransform.AngleProperty, null);
                RefreshRotate.Angle = 0;
                _isRefreshing = false;
            };

            RefreshRotate.BeginAnimation(RotateTransform.AngleProperty, spinAnimation);
        }

        private void BtnTool_Click(object sender, RoutedEventArgs e) { }

        private void BtnSettings_Click(object sender, RoutedEventArgs e)
        {
            LogOutModal.Visibility = Visibility.Collapsed;

            var settingsView = new UserSettingsControl();
            if (_currentUser != null)
            {
                settingsView.InitializeUser(_currentUser);
            }
            UserSettingsHost.Content = settingsView;
            UserSettingsOverlay.Visibility = Visibility.Visible;
        }

        private void BtnSettings_MouseEnter(object sender, MouseEventArgs e)
        {
            var rotateAnim = new DoubleAnimation
            {
                To = 90,
                Duration = TimeSpan.FromSeconds(0.3),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            SettingsRotate.BeginAnimation(RotateTransform.AngleProperty, rotateAnim);
        }

        private void BtnSettings_MouseLeave(object sender, MouseEventArgs e)
        {
            var rotateAnim = new DoubleAnimation
            {
                To = 0,
                Duration = TimeSpan.FromSeconds(0.3),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            SettingsRotate.BeginAnimation(RotateTransform.AngleProperty, rotateAnim);
        }

        private void BtnLogout_Click(object sender, RoutedEventArgs e)
        {
            LogOutModal.ShowModal();
        }

        public async void UpdateSidebarAvatar(string username)
        {
            if (_currentUser != null)
            {
                await LoadSidebarAvatarAsync(username, _currentUser.AvatarUrl ?? string.Empty);
            }
        }

        private async Task LoadSidebarAvatarAsync(string username, string? avatarUrl)
        {
            try
            {
                var cached = AvatarCache.Get(username);
                if (cached != null)
                {
                    ApplyAvatar(cached);
                    return;
                }

                if (string.IsNullOrEmpty(avatarUrl)) return;

                byte[] imageBytes = avatarUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                                    avatarUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    ? await _httpClient.GetByteArrayAsync(avatarUrl)
                    : Convert.FromBase64String(avatarUrl);

                var bitmap = DecodeAvatar(imageBytes);

                AvatarCache.Set(username, bitmap);
                ApplyAvatar(bitmap);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"{AvatarErrorTag}: {ex.Message}");
            }
        }

        private void ApplyAvatar(ImageSource source)
        {
            var brush = new ImageBrush(source) { Stretch = Stretch.UniformToFill };
            EllipseSidebarAvatarCollapsed.Fill = brush;
            EllipseSidebarAvatarExpanded.Fill = brush;
            TxtSidebarAvatarIconCollapsed.Visibility = Visibility.Collapsed;
            TxtSidebarAvatarIconExpanded.Visibility = Visibility.Collapsed;
        }

        private static BitmapImage DecodeAvatar(byte[] imageBytes)
        {
            using (var stream = new MemoryStream(imageBytes))
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = stream;
                bitmap.DecodePixelWidth = AvatarDecodeWidth;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
        }
    }
}