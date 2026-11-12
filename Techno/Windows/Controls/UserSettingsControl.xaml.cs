using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Techno.Models;
using Techno.Services;

namespace Techno.Windows
{
    public partial class UserSettingsControl : UserControl
    {
        private UserProfile _user = new UserProfile();
        private readonly PostgresAuthService _authService = new PostgresAuthService();

        private static readonly HttpClient _httpClient = new HttpClient();
        private bool _isEditingUsername = false;

        static UserSettingsControl()
        {
            _httpClient.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
        }

        public UserSettingsControl()
        {
            InitializeComponent();
        }

        private void UserSettingsControl_Loaded(object sender, RoutedEventArgs e)
        {
            AdjustOverlayToWindow();

            Window parentWindow = Window.GetWindow(this);
            if (parentWindow != null)
            {
                parentWindow.SizeChanged -= ParentWindow_SizeChanged;
                parentWindow.SizeChanged += ParentWindow_SizeChanged;
            }

            if (Resources["ModalPopInStoryboard"] is Storyboard popIn)
            {
                popIn.Begin(this);
            }
        }

        private void ParentWindow_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            AdjustOverlayToWindow();
        }

        private void AdjustOverlayToWindow()
        {
            try
            {
                Window parentWindow = Window.GetWindow(this);
                if (parentWindow == null) return;

                Point relativePoint = this.TransformToAncestor(parentWindow).Transform(new Point(0, 0));

                double leftOffset = relativePoint.X;
                double topOffset = relativePoint.Y;
                double rightOffset = Math.Max(0, parentWindow.ActualWidth - (leftOffset + this.ActualWidth));
                double bottomOffset = Math.Max(0, parentWindow.ActualHeight - (topOffset + this.ActualHeight));

                ModalOverlayGrid.Margin = new Thickness(-leftOffset, -topOffset, -rightOffset, -bottomOffset);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[UserSettings Overlay Offset Error]: {ex.Message}");
            }
        }

        public void InitializeUser(UserProfile user)
        {
            _user = user;
            LoadUserData();
        }

        private async void LoadUserData()
        {
            TxtDisplayName.Text = string.IsNullOrEmpty(_user.Name) ? "Craxi Concepcion" : _user.Name;
            TxtDisplayUsername.Text = string.IsNullOrEmpty(_user.Username) ? "craxi.concepcion" : _user.Username;
            TxtDisplayPosition.Text = string.IsNullOrEmpty(_user.Position) ? "Manager" : _user.Position;
            TxtDisplayUserMode.Text = string.IsNullOrEmpty(_user.Role) ? "Admin" : _user.Role;
            TxtDisplayPassword.Text = "******************";

            var cachedBitmap = AvatarCache.Get(_user.Username);
            if (cachedBitmap != null)
            {
                AvatarEllipse.Fill = new ImageBrush(cachedBitmap) { Stretch = Stretch.UniformToFill };
                TxtAvatarIcon.Visibility = Visibility.Collapsed;
                return;
            }

            if (!string.IsNullOrEmpty(_user.AvatarUrl))
            {
                await LoadAvatarAsync(_user.AvatarUrl);
            }
            else
            {
                AvatarEllipse.Fill = new SolidColorBrush(Color.FromRgb(0xE9, 0xF4, 0xF4));
                TxtAvatarIcon.Visibility = Visibility.Visible;
            }
        }

        #region Avatar Handling

        private async void BtnEditAvatar_Click(object sender, RoutedEventArgs e)
        {
            if (_user == null || _user.Id == 0)
            {
                ShowStatus("Invalid user session.", isError: true);
                return;
            }

            var openFileDialog = new OpenFileDialog
            {
                Title = "Select Profile Photo",
                Filter = "Image files (*.png, *.jpg, *.jpeg)|*.png;*.jpg;*.jpeg",
                Multiselect = false
            };

            if (openFileDialog.ShowDialog() == true)
            {
                string localPath = openFileDialog.FileName;

                BtnEditAvatar.IsEnabled = false;
                ShowStatus("Updating Profile Picture...", isError: false);

                try
                {
                    byte[] imageBytes = File.ReadAllBytes(localPath);
                    string base64String = Convert.ToBase64String(imageBytes);

                    bool updatedInDb = await _authService.UpdateProfilePictureAsync(_user.Id, base64String);

                    if (updatedInDb)
                    {
                        _user.AvatarUrl = base64String;
                        RenderAndCacheLocalImage(localPath);
                        NotifyParentWindowSidebar(_user.Username);

                        ShowStatus("Profile photo updated!", isError: false);
                    }
                    else
                    {
                        ShowStatus("Failed to save photo to PostgreSQL.", isError: true);
                    }
                }
                catch (Exception ex)
                {
                    ShowStatus($"Image Error: {ex.Message}", isError: true);
                }

                BtnEditAvatar.IsEnabled = true;
            }
        }

        private void RenderAndCacheLocalImage(string localPath)
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(localPath, UriKind.Absolute);
                bitmap.DecodePixelWidth = 240;
                bitmap.EndInit();
                bitmap.Freeze();

                AvatarCache.Set(_user.Username, bitmap);

                AvatarEllipse.Fill = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
                TxtAvatarIcon.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Local Image Render Error]: {ex.Message}");
            }
        }

        public async Task LoadAvatarAsync(string imagePathOrUrl)
        {
            if (string.IsNullOrEmpty(imagePathOrUrl)) return;

            try
            {
                BitmapImage bitmap = new BitmapImage();

                if (File.Exists(imagePathOrUrl))
                {
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.UriSource = new Uri(imagePathOrUrl, UriKind.Absolute);
                    bitmap.DecodePixelWidth = 240;
                    bitmap.EndInit();
                    bitmap.Freeze();
                }
                else if (imagePathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                         imagePathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    byte[] imageBytes = await _httpClient.GetByteArrayAsync(imagePathOrUrl);
                    using (var ms = new MemoryStream(imageBytes))
                    {
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.StreamSource = ms;
                        bitmap.DecodePixelWidth = 240;
                        bitmap.EndInit();
                        bitmap.Freeze();
                    }
                }
                else
                {
                    byte[] imageBytes = Convert.FromBase64String(imagePathOrUrl);
                    using (var ms = new MemoryStream(imageBytes))
                    {
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.StreamSource = ms;
                        bitmap.DecodePixelWidth = 240;
                        bitmap.EndInit();
                        bitmap.Freeze();
                    }
                }

                AvatarCache.Set(_user.Username, bitmap);

                AvatarEllipse.Fill = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
                TxtAvatarIcon.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Avatar Load Error]: {ex.Message}");
                TxtAvatarIcon.Visibility = Visibility.Visible;
            }
        }

        private void NotifyParentWindowSidebar(string username)
        {
            DependencyObject parent = VisualTreeHelper.GetParent(this);

            while (parent != null)
            {
                var method = parent.GetType().GetMethod("UpdateSidebarAvatar");
                if (method != null)
                {
                    method.Invoke(parent, new object[] { username });
                    break;
                }
                parent = VisualTreeHelper.GetParent(parent);
            }
        }

        #endregion

        private void BtnBack_Click(object sender, RoutedEventArgs e)
        {
            BtnBack.IsEnabled = false;

            if (Resources["ModalPopOutStoryboard"] is Storyboard popOut)
            {
                EventHandler completedHandler = null!;
                completedHandler = (s, ev) =>
                {
                    popOut.Completed -= completedHandler;
                    PopOut_Completed(null, EventArgs.Empty);
                };

                popOut.Completed += completedHandler;
                popOut.Begin(this);
            }
            else
            {
                PopOut_Completed(null, EventArgs.Empty);
            }
        }

        private void PopOut_Completed(object? sender, EventArgs e)
        {
            DependencyObject? parent = VisualTreeHelper.GetParent(this);

            while (parent != null)
            {
                // 1. Collapse the parent overlay grid so clicks pass through freely
                if (parent is FrameworkElement fe && fe.Name == "UserSettingsOverlay")
                {
                    fe.Visibility = Visibility.Collapsed;
                }

                // 2. Clear the settings host container content
                if (parent is ContentControl host && (host.Name == "UserSettingsHost" || host.Name == "ContentHost"))
                {
                    host.Content = null;
                }

                parent = VisualTreeHelper.GetParent(parent);
            }
        }

        private async void BtnEditUsername_Click(object sender, RoutedEventArgs e)
        {
            if (!_isEditingUsername)
            {
                _isEditingUsername = true;
                TxtEditUsername.Text = _user.Username;
                TxtDisplayUsername.Visibility = Visibility.Collapsed;
                TxtEditUsername.Visibility = Visibility.Visible;
                BtnEditUsername.Content = "Save";
            }
            else
            {
                string newUsername = TxtEditUsername.Text.Trim();

                if (string.IsNullOrEmpty(newUsername))
                {
                    ShowStatus("Username cannot be empty.", isError: true);
                    return;
                }

                BtnEditUsername.IsEnabled = false;
                ShowStatus("Saving to PostgreSQL...", isError: false);

                bool success = await _authService.UpdateUsernameAsync(_user.Id, newUsername);

                if (success)
                {
                    _user.Username = newUsername;
                    TxtDisplayUsername.Text = newUsername;
                    ShowStatus("Username updated successfully!", isError: false);
                }
                else
                {
                    ShowStatus("Failed to update username.", isError: true);
                }

                _isEditingUsername = false;
                TxtDisplayUsername.Visibility = Visibility.Visible;
                TxtEditUsername.Visibility = Visibility.Collapsed;
                BtnEditUsername.Content = "Edit";
                BtnEditUsername.IsEnabled = true;
            }
        }

        private void BtnEditPassword_Click(object sender, RoutedEventArgs e)
        {
            DependencyObject? parent = VisualTreeHelper.GetParent(this);
            ContentControl? targetHost = null;

            while (parent != null)
            {
                if (parent is ContentControl contentControl && (contentControl.Name == "UserSettingsHost" || contentControl.Name == "ContentHost"))
                {
                    targetHost = contentControl;
                    break;
                }
                parent = VisualTreeHelper.GetParent(parent);
            }

            if (targetHost != null)
            {
                var changePasswordView = new ChangePasswordControl();
                changePasswordView.InitializeUser(_user);
                targetHost.Content = changePasswordView;
            }
        }

        private void ShowStatus(string message, bool isError)
        {
            TxtStatus.Text = message;
            TxtStatus.Foreground = isError
                ? new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B))
                : new SolidColorBrush(Color.FromRgb(0x17, 0xB8, 0xDA));
            TxtStatus.Visibility = Visibility.Visible;
        }
    }
}