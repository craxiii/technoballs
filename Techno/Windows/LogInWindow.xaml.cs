using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Techno.Models;
using Techno.Services;

namespace Techno.Windows
{
    public partial class LogInWindow : UserControl
    {
        #region Constants

        private const string AdminRole = "Admin";
        private const string PopOutStoryboardKey = "PopOutStoryboard";

        private const int MaxFailedAttempts = 5;
        private const int LockoutDurationSeconds = 30;
        private const int StatusRenderDelayMs = 350;

        private const string StatusErrorHex = "#FF6B6B";
        private const string StatusInfoHex = "#A0B2C6";

        private const string MsgEnterCredentials = "Please enter both username and password.";
        private const string MsgLoggingIn = "Logging In...";
        private const string MsgLockoutExpired = "Lockout expired. You may try logging in again.";
        private const string MsgAppLockedFormat = "App is locked. Try again in {0}s.";
        private const string MsgTooManyAttemptsFormat = "Too many failed attempts! App locked for {0}s.";
        private const string MsgInvalidCredentialsFormat = "Invalid username or password. {0} attempt{1} remaining.";
        private const string MsgConnectionErrorFormat = "Connection Error: {0}";

        private const string EyeOpenData =
            "M12,4.5C7,4.5 2.73,7.61 1,12C2.73,16.39 7,19.5 12,19.5C17,19.5 21.27,16.39 23,12C21.27,7.61 17,4.5 12,4.5ZM12,17C9.24,17 7,14.76 7,12C7,9.24 9.24,7 12,7C14.76,7 17,9.24 17,12C17,14.76 14.76,17 12,17ZM12,9C10.34,9 9,10.34 9,12C9,13.66 10.34,15 12,15C13.66,15 15,13.66 15,12C15,10.34 13.66,9 12,9Z";

        private const string EyeSlashData = " M3.2,1.8 L22.2,20.8 L20.8,22.2 L1.8,3.2 Z";

        #endregion

        #region Static Resources & Pre-Frozen Brushes

        private static readonly SolidColorBrush StatusErrorBrush = CreateBrush(StatusErrorHex);
        private static readonly SolidColorBrush StatusInfoBrush = CreateBrush(StatusInfoHex);

        private static readonly Geometry EyeOpenGeometry = Geometry.Parse(EyeOpenData);
        private static readonly Geometry EyeClosedGeometry = Geometry.Parse(EyeOpenData + EyeSlashData);

        #endregion

        #region Fields

        private readonly DatabaseService _db = new DatabaseService();

        private bool _isPasswordVisible;
        private int _failedAttempts = 0;
        private int _secondsRemaining = 0;
        private DispatcherTimer? _lockoutTimer;

        #endregion

        #region Constructor

        public LogInWindow()
        {
            InitializeComponent();

            CheckExistingLockout();

            UpdateEyeIcon();
            UpdatePlaceholderVisibilities();
        }

        #endregion

        #region Event Handlers

        private void TxtUsername_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateUsernamePlaceholder();
        }

        private void TxtPassword_PasswordChanged(object sender, RoutedEventArgs e)
        {
            UpdatePasswordPlaceholder();
        }

        private void TxtPasswordVisible_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdatePasswordPlaceholder();
        }

        private void BtnTogglePassword_Click(object sender, RoutedEventArgs e)
        {
            _isPasswordVisible = !_isPasswordVisible;

            if (_isPasswordVisible)
            {
                TxtPasswordVisible.Text = TxtPassword.Password;
                TxtPassword.Visibility = Visibility.Collapsed;
                TxtPasswordVisible.Visibility = Visibility.Visible;
                TxtPasswordVisible.Focus();
                TxtPasswordVisible.CaretIndex = TxtPasswordVisible.Text.Length;
            }
            else
            {
                TxtPassword.Password = TxtPasswordVisible.Text;
                TxtPasswordVisible.Visibility = Visibility.Collapsed;
                TxtPassword.Visibility = Visibility.Visible;
                TxtPassword.Focus();
            }

            UpdateEyeIcon();
            UpdatePlaceholderVisibilities();
        }

        private async void BtnLogIn_Click(object sender, RoutedEventArgs e)
        {
            if (_secondsRemaining > 0)
            {
                ShowStatus(string.Format(MsgAppLockedFormat, _secondsRemaining), isError: true);
                return;
            }

            string username = TxtUsername.Text.Trim();
            string password = GetPassword();

            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                ShowStatus(MsgEnterCredentials, isError: true);
                return;
            }

            BtnLogIn.IsEnabled = false;
            ShowStatus(MsgLoggingIn, isError: false);

            await Task.Delay(StatusRenderDelayMs);

            var (success, user, errorMessage) = await _db.AuthenticateUserAsync(username, password);

            if (success && user != null)
            {
                HandleLoginSuccess(user);
            }
            else if (errorMessage.StartsWith("Database Connection Error") || errorMessage.Contains("Error"))
            {
                ShowStatus(errorMessage, isError: true);
                BtnLogIn.IsEnabled = true;
            }
            else
            {
                HandleLoginFailure();
                BtnLogIn.IsEnabled = true;
            }
        }

        #endregion

        #region Authentication

        private void HandleLoginSuccess(UserProfile user)
        {
            ResetLockoutState();

            if (Resources[PopOutStoryboardKey] is Storyboard popOut)
            {
                popOut.Completed += (s, ev) => NavigateToDashboard(user);
                popOut.Begin(this);
            }
            else
            {
                NavigateToDashboard(user);
            }
        }

        private void HandleLoginFailure()
        {
            _failedAttempts++;
            Properties.Settings.Default.FailedAttempts = _failedAttempts;
            Properties.Settings.Default.Save();

            if (_failedAttempts >= MaxFailedAttempts)
            {
                Properties.Settings.Default.LockoutUntil = DateTime.UtcNow.AddSeconds(LockoutDurationSeconds);
                Properties.Settings.Default.Save();

                StartLockoutTimer(LockoutDurationSeconds);
                return;
            }

            int remainingAttempts = MaxFailedAttempts - _failedAttempts;
            string plural = remainingAttempts == 1 ? "" : "s";

            ShowStatus(string.Format(MsgInvalidCredentialsFormat, remainingAttempts, plural), isError: true);
        }

        private void NavigateToDashboard(UserProfile user)
        {
            var mainWindow = (MainWindow)Window.GetWindow(this);
            if (mainWindow == null) return;

            if (user.Role.Equals(AdminRole, StringComparison.OrdinalIgnoreCase))
            {
                mainWindow.NavigateTo(new AdminWindow(user));
            }
            else
            {
                mainWindow.NavigateTo(new GuestWindow(user));
            }
        }

        private string GetPassword()
        {
            return _isPasswordVisible
                ? TxtPasswordVisible.Text.Trim()
                : TxtPassword.Password.Trim();
        }

        #endregion

        #region Lockout

        private void CheckExistingLockout()
        {
            DateTime lockoutUntil = Properties.Settings.Default.LockoutUntil;

            if (lockoutUntil > DateTime.UtcNow)
            {
                TimeSpan remaining = lockoutUntil - DateTime.UtcNow;
                _secondsRemaining = (int)Math.Ceiling(remaining.TotalSeconds);
                StartLockoutTimer(_secondsRemaining);
            }
            else
            {
                _failedAttempts = Properties.Settings.Default.FailedAttempts;
            }
        }

        private void StartLockoutTimer(int durationSeconds)
        {
            _secondsRemaining = durationSeconds;
            SetInputsEnabled(false);

            ShowStatus(string.Format(MsgTooManyAttemptsFormat, _secondsRemaining), isError: true);

            _lockoutTimer?.Stop();
            _lockoutTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _lockoutTimer.Tick += LockoutTimer_Tick;
            _lockoutTimer.Start();
        }

        private void LockoutTimer_Tick(object? sender, EventArgs e)
        {
            _secondsRemaining--;

            if (_secondsRemaining > 0)
            {
                ShowStatus(string.Format(MsgTooManyAttemptsFormat, _secondsRemaining), isError: true);
                return;
            }

            _lockoutTimer?.Stop();
            ResetLockoutState();
            SetInputsEnabled(true);
            ShowStatus(MsgLockoutExpired, isError: false);
        }

        private void ResetLockoutState()
        {
            _failedAttempts = 0;
            _secondsRemaining = 0;
            Properties.Settings.Default.FailedAttempts = 0;
            Properties.Settings.Default.LockoutUntil = DateTime.MinValue;
            Properties.Settings.Default.Save();
        }

        #endregion

        #region UI State

        private void ShowStatus(string message, bool isError = true)
        {
            TxtStatus.Text = message;
            TxtStatus.Foreground = isError ? StatusErrorBrush : StatusInfoBrush;
            TxtStatus.Visibility = Visibility.Visible;
        }

        private void SetInputsEnabled(bool isEnabled)
        {
            TxtUsername.IsEnabled = isEnabled;
            TxtPassword.IsEnabled = isEnabled;
            TxtPasswordVisible.IsEnabled = isEnabled;
            BtnLogIn.IsEnabled = isEnabled;
            BtnTogglePassword.IsEnabled = isEnabled;
        }

        private void UpdateEyeIcon()
        {
            PathEye.Data = _isPasswordVisible ? EyeClosedGeometry : EyeOpenGeometry;
        }

        private void UpdatePlaceholderVisibilities()
        {
            UpdateUsernamePlaceholder();
            UpdatePasswordPlaceholder();
        }

        private void UpdateUsernamePlaceholder()
        {
            TxtUsernamePlaceholder.Visibility = string.IsNullOrEmpty(TxtUsername.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void UpdatePasswordPlaceholder()
        {
            string currentPassword = _isPasswordVisible
                ? TxtPasswordVisible.Text
                : TxtPassword.Password;

            TxtPasswordPlaceholder.Visibility = string.IsNullOrEmpty(currentPassword)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        #endregion

        #region Helpers

        private static SolidColorBrush CreateBrush(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        #endregion
    }
}