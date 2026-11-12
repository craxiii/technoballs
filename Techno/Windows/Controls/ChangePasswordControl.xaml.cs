using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Techno.Models;
using Techno.Services;

namespace Techno.Windows
{
    public partial class ChangePasswordControl : UserControl
    {
        private static readonly Geometry EyeOpenGeometry = Geometry.Parse(
            "M12,4.5C7,4.5 2.73,7.61 1,12C2.73,16.39 7,19.5 12,19.5C17,19.5 21.27,16.39 23,12C21.27,7.61 17,4.5 12,4.5ZM12,17C9.24,17 7,14.76 7,12C7,9.24 9.24,7 12,7C14.76,7 17,9.24 17,12C17,14.76 14.76,17 12,17ZM12,9C10.34,9 9,10.34 9,12C9,13.66 10.34,15 12,15C13.66,15 15,13.66 15,12C15,10.34 13.66,9 12,9Z");

        private static readonly Geometry EyeClosedGeometry = Geometry.Parse(
            "M12,4.5C7,4.5 2.73,7.61 1,12C2.73,16.39 7,19.5 12,19.5C17,19.5 21.27,16.39 23,12C21.27,7.61 17,4.5 12,4.5ZM12,17C9.24,17 7,14.76 7,12C7,9.24 9.24,7 12,7C14.76,7 17,9.24 17,12C17,14.76 14.76,17 12,17ZM12,9C10.34,9 9,10.34 9,12C9,13.66 10.34,15 12,15C13.66,15 15,13.66 15,12C15,10.34 13.66,9 12,9Z M3.2,1.8 L22.2,20.8 L20.8,22.2 L1.8,3.2 Z");

        public UserProfile? CurrentUser { get; set; }
        private readonly PostgresAuthService _authService = new PostgresAuthService();

        private bool _isCurrentPassVisible = false;
        private bool _isNewPassVisible = false;
        private bool _isConfirmPassVisible = false;

        public ChangePasswordControl()
        {
            InitializeComponent();
        }

        private void ChangePasswordControl_Loaded(object sender, RoutedEventArgs e)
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
                System.Diagnostics.Debug.WriteLine($"[ChangePassword Overlay Offset Error]: {ex.Message}");
            }
        }

        public void InitializeUser(UserProfile user)
        {
            CurrentUser = user;
        }

        // --- Vector Geometry Eye Toggle Handlers ---

        private void BtnToggleCurrentPass_Click(object sender, RoutedEventArgs e)
        {
            _isCurrentPassVisible = !_isCurrentPassVisible;
            TogglePasswordField(TxtCurrentPassword, TxtCurrentPasswordPlain, PathEyeCurrent, _isCurrentPassVisible);
        }

        private void BtnToggleNewPass_Click(object sender, RoutedEventArgs e)
        {
            _isNewPassVisible = !_isNewPassVisible;
            TogglePasswordField(TxtNewPassword, TxtNewPasswordPlain, PathEyeNew, _isNewPassVisible);
        }

        private void BtnToggleConfirmPass_Click(object sender, RoutedEventArgs e)
        {
            _isConfirmPassVisible = !_isConfirmPassVisible;
            TogglePasswordField(TxtConfirmPassword, TxtConfirmPasswordPlain, PathEyeConfirm, _isConfirmPassVisible);
        }

        private void TogglePasswordField(PasswordBox passBox, TextBox textBox, Path pathEye, bool isVisible)
        {
            if (isVisible)
            {
                textBox.Text = passBox.Password;
                passBox.Visibility = Visibility.Collapsed;
                textBox.Visibility = Visibility.Visible;
                textBox.Focus();
                textBox.CaretIndex = textBox.Text.Length;
                pathEye.Data = EyeClosedGeometry;
            }
            else
            {
                passBox.Password = textBox.Text;
                textBox.Visibility = Visibility.Collapsed;
                passBox.Visibility = Visibility.Visible;
                passBox.Focus();
                pathEye.Data = EyeOpenGeometry;
            }
        }

        private string GetCurrentPasswordValue() => _isCurrentPassVisible ? TxtCurrentPasswordPlain.Text.Trim() : TxtCurrentPassword.Password.Trim();
        private string GetNewPasswordValue() => _isNewPassVisible ? TxtNewPasswordPlain.Text.Trim() : TxtNewPassword.Password.Trim();
        private string GetConfirmPasswordValue() => _isConfirmPassVisible ? TxtConfirmPasswordPlain.Text.Trim() : TxtConfirmPassword.Password.Trim();

        // --- Action Handlers ---

        private async void BtnChangePassword_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentUser == null) return;

            string currentPassword = GetCurrentPasswordValue();
            string newPassword = GetNewPasswordValue();
            string confirmPassword = GetConfirmPasswordValue();

            if (string.IsNullOrEmpty(currentPassword) || string.IsNullOrEmpty(newPassword) || string.IsNullOrEmpty(confirmPassword))
            {
                ShowStatus("All password fields are required.", isError: true);
                return;
            }

            if (currentPassword != CurrentUser.Password)
            {
                ShowStatus("Current password is incorrect.", isError: true);
                return;
            }

            if (newPassword != confirmPassword)
            {
                ShowStatus("New passwords do not match.", isError: true);
                return;
            }

            if (newPassword == currentPassword)
            {
                ShowStatus("New password must be different from current password.", isError: true);
                return;
            }

            BtnChangePassword.IsEnabled = false;
            ShowStatus("Updating Password...", isError: false);

            bool success = await _authService.UpdatePasswordAsync(CurrentUser.Id, newPassword);

            if (success)
            {
                CurrentUser.Password = newPassword;
                ShowStatus("Password changed successfully! Returning...", isError: false);

                await Task.Delay(1200);

                NavigateBackToSettings();
            }
            else
            {
                ShowStatus("Failed to update password.", isError: true);
                BtnChangePassword.IsEnabled = true;
            }
        }

        private void BtnBack_Click(object sender, RoutedEventArgs e)
        {
            NavigateBackToSettings();
        }

        private void NavigateBackToSettings()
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
            ModalOverlayGrid.Visibility = Visibility.Collapsed;

            ContentControl? targetHost = GetParentContentHost();
            if (targetHost != null)
            {
                var settingsView = new UserSettingsControl();
                if (CurrentUser != null)
                {
                    settingsView.InitializeUser(CurrentUser);
                }
                targetHost.Content = settingsView;
                return;
            }

            // Fallback: ensure no invisible overlay blocks clicks if host is not found
            DependencyObject? parent = VisualTreeHelper.GetParent(this);
            while (parent != null)
            {
                if (parent is FrameworkElement fe && fe.Name == "UserSettingsOverlay")
                {
                    fe.Visibility = Visibility.Collapsed;
                }
                if (parent is ContentControl host && (host.Name == "UserSettingsHost" || host.Name == "ContentHost"))
                {
                    host.Content = null;
                }
                parent = VisualTreeHelper.GetParent(parent);
            }
        }

        private ContentControl? GetParentContentHost()
        {
            DependencyObject? parent = VisualTreeHelper.GetParent(this);
            while (parent != null)
            {
                if (parent is ContentControl contentControl &&
                    (contentControl.Name == "UserSettingsHost" || contentControl.Name == "ContentHost"))
                {
                    return contentControl;
                }
                parent = VisualTreeHelper.GetParent(parent);
            }
            return null;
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