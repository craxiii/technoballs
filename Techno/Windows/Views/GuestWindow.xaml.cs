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
using Techno.Windows.Controls.GuestFeatures;

namespace Techno.Windows
{
    public partial class GuestWindow : UserControl
    {
        private const string DefaultName = "Mechanic Name";
        private const string DefaultPosition = "Mechanic";
        private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
        private const string AvatarErrorTag = "[GuestWindow Avatar Error]";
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

        // Mechanic Feature Views
        private Schedule? _scheduleView;
        private Certificates? _certificatesView;
        private RequestTraining? _requestTrainingView;

        static GuestWindow()
        {
            _httpClient.DefaultRequestHeaders.Add("User-Agent", UserAgent);
        }

        public GuestWindow()
        {
            InitializeComponent();

            if (DesignerProperties.GetIsInDesignMode(this))
            {
                EnableDesignModePreview();
                BtnSchedule_Click(this, new RoutedEventArgs());
            }
        }

        public GuestWindow(UserProfile user) : this()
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

            // Default view on launch after _currentUser is initialized
            BtnSchedule_Click(this, new RoutedEventArgs());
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

        #region Sidebar Active Highlight Management

        private void HighlightActiveNavButton(Button activeButton, TextBlock activeText)
        {
            _currentActiveNavButton = activeButton;
            _currentActiveNavText = activeText;

            var inactiveTextFg = (SolidColorBrush)FindResource("FeatureColorBrush");
            var activeTextFg = (SolidColorBrush)FindResource("MainTextBrush");

            BtnSchedule.ClearValue(Button.BackgroundProperty);
            BtnCertificates.ClearValue(Button.BackgroundProperty);
            BtnRequestTraining.ClearValue(Button.BackgroundProperty);

            BtnSchedule.Tag = null;
            BtnCertificates.Tag = null;
            BtnRequestTraining.Tag = null;

            TxtNavSchedule.Foreground = inactiveTextFg;
            TxtNavCertificates.Foreground = inactiveTextFg;
            TxtNavTraining.Foreground = inactiveTextFg;

            activeButton.Tag = "Active";
            activeText.Foreground = activeTextFg;
        }

        #endregion

        #region Mechanic Navigation Handlers

        private void BtnSchedule_Click(object sender, RoutedEventArgs e)
        {
            HighlightActiveNavButton(BtnSchedule, TxtNavSchedule);
            UserSettingsOverlay.Visibility = Visibility.Collapsed;
            UserSettingsHost.Content = null;

            if (_scheduleView == null)
            {
                _scheduleView = _currentUser != null
                    ? new Schedule(_currentUser)
                    : new Schedule();
            }

            ContentHost.Content = _scheduleView;
        }

        private void BtnCertificates_Click(object sender, RoutedEventArgs e)
        {
            HighlightActiveNavButton(BtnCertificates, TxtNavCertificates);
            UserSettingsOverlay.Visibility = Visibility.Collapsed;
            UserSettingsHost.Content = null;

            if (_certificatesView == null)
            {
                _certificatesView = _currentUser != null
                    ? new Certificates(_currentUser)
                    : new Certificates();
            }
            else
            {
                _ = _certificatesView.LoadCertificatesDataAsync();
            }

            ContentHost.Content = _certificatesView;
        }

        private void BtnRequestTraining_Click(object sender, RoutedEventArgs e)
        {
            HighlightActiveNavButton(BtnRequestTraining, TxtNavTraining);
            UserSettingsOverlay.Visibility = Visibility.Collapsed;
            UserSettingsHost.Content = null;

            if (_requestTrainingView == null)
            {
                _requestTrainingView = _currentUser != null
                    ? new RequestTraining(_currentUser)
                    : new RequestTraining();
            }
            else
            {
                _ = _requestTrainingView.LoadRequestTrainingDataAsync();
            }

            ContentHost.Content = _requestTrainingView;
        }

        #endregion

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

        private void BtnMechanicIcon_Click(object sender, RoutedEventArgs e)
        {
            _isNavPanelExpanded = !_isNavPanelExpanded;

            double gearTargetAngle = _isNavPanelExpanded ? 0 : -180;
            var gearRotateAnim = new DoubleAnimation
            {
                To = gearTargetAngle,
                Duration = TimeSpan.FromSeconds(0.25),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            MechanicIconRotate.BeginAnimation(RotateTransform.AngleProperty, gearRotateAnim);

            double targetWidth = _isNavPanelExpanded ? 238 : 68;

            var widthAnim = new DoubleAnimation
            {
                To = targetWidth,
                Duration = TimeSpan.FromSeconds(0.25),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };

            Visibility textVis = _isNavPanelExpanded ? Visibility.Visible : Visibility.Collapsed;

            HeaderTitlePanel.Visibility = textVis;
            TxtNavSchedule.Visibility = textVis;
            TxtNavCertificates.Visibility = textVis;
            TxtNavTraining.Visibility = textVis;
            StackProfileTextCollapsed.Visibility = textVis;
            BtnExpandProfile.Visibility = textVis;

            if (!_isNavPanelExpanded && _isProfileExpanded)
            {
                BtnToggleProfile_Click(sender, e);
            }

            GridNavPanel.BeginAnimation(FrameworkElement.WidthProperty, widthAnim);
        }

        private static SolidColorBrush CreateFrozenBrush(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private void BtnSwitchMode_Click(object sender, RoutedEventArgs e)
        {
            _isDarkMode = !_isDarkMode;

            if (_isDarkMode)
            {
                // DARK MODE PALETTE
                MainBackgroundBrush.Color = (Color)ColorConverter.ConvertFromString("#060C23");
                Resources["PanelBrush"] = CreateFrozenBrush("#1F2539");
                Resources["CardBgBrush"] = CreateFrozenBrush("#192033");
                Resources["SubContainerBgBrush"] = CreateFrozenBrush("#13192B");
                Resources["MainTextBrush"] = CreateFrozenBrush("#F8FAFC");
                Resources["SubTextBrush"] = CreateFrozenBrush("#94A3B8");
                Resources["PortalTitleBrush"] = CreateFrozenBrush("#DCDCDC");
                Resources["PortalIconBgBrush"] = CreateFrozenBrush("#2A334E");
                Resources["DividerBrush"] = CreateFrozenBrush("#2A334E");
                Resources["FeatureColorBrush"] = CreateFrozenBrush("#B4B5B7");
                Resources["FeatureIconBrush"] = CreateFrozenBrush("#17B8DA");
                Resources["NavHoverBrush"] = CreateFrozenBrush("#2A4B66");
                Resources["NavActiveBrush"] = CreateFrozenBrush("#2A4B66");
                Resources["StripHoverBrush"] = CreateFrozenBrush("#2A2A30");
                Resources["StripFgBrush"] = CreateFrozenBrush("#B4B5B7");
                Resources["ComboBgBrush"] = CreateFrozenBrush("#1E293D");
                Resources["ComboFgBrush"] = CreateFrozenBrush("#38BDF8");
                Resources["ComboBorderBrush"] = CreateFrozenBrush("#334155");
            }
            else
            {
                // SOFT LIGHT MODE PALETTE
                MainBackgroundBrush.Color = (Color)ColorConverter.ConvertFromString("#EAEFF5");
                Resources["PanelBrush"] = CreateFrozenBrush("#F8FAFC");
                Resources["CardBgBrush"] = CreateFrozenBrush("#FFFFFF");
                Resources["SubContainerBgBrush"] = CreateFrozenBrush("#F1F5F9");
                Resources["MainTextBrush"] = CreateFrozenBrush("#0F172A");
                Resources["SubTextBrush"] = CreateFrozenBrush("#64748B");
                Resources["PortalTitleBrush"] = CreateFrozenBrush("#0F172A");
                Resources["PortalIconBgBrush"] = CreateFrozenBrush("#E0F2FE");
                Resources["DividerBrush"] = CreateFrozenBrush("#E2E8F0");
                Resources["FeatureColorBrush"] = CreateFrozenBrush("#475569");
                Resources["FeatureIconBrush"] = CreateFrozenBrush("#0284C7");
                Resources["NavHoverBrush"] = CreateFrozenBrush("#E2E8F0");
                Resources["NavActiveBrush"] = CreateFrozenBrush("#E0F2FE");
                Resources["StripHoverBrush"] = CreateFrozenBrush("#E2E8F0");
                Resources["StripFgBrush"] = CreateFrozenBrush("#475569");
                Resources["ComboBgBrush"] = CreateFrozenBrush("#F1F5F9");
                Resources["ComboFgBrush"] = CreateFrozenBrush("#0369A1");
                Resources["ComboBorderBrush"] = CreateFrozenBrush("#CBD5E1");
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

            if (ContentHost.Content == _scheduleView && _scheduleView != null)
            {
                _ = _scheduleView.LoadScheduleAsync();
            }
            else if (ContentHost.Content == _certificatesView && _certificatesView != null)
            {
                _ = _certificatesView.LoadCertificatesDataAsync();
            }
            else if (ContentHost.Content == _requestTrainingView && _requestTrainingView != null)
            {
                _ = _requestTrainingView.LoadRequestTrainingDataAsync();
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