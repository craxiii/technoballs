using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace Techno.Windows
{
    public partial class LogOutConfirmation : UserControl
    {
        public LogOutConfirmation()
        {
            InitializeComponent();
        }

        public void ShowModal()
        {
            this.Visibility = Visibility.Visible;
            var popIn = (Storyboard)this.Resources["ModalPopInStoryboard"];
            popIn?.Begin(this);
        }

        public void HideModal()
        {
            if (this.Visibility == Visibility.Collapsed) return;

            var popOut = (Storyboard)this.Resources["ModalPopOutStoryboard"];
            if (popOut != null)
            {
                EventHandler completedHandler = null!;
                completedHandler = (s, e) =>
                {
                    popOut.Completed -= completedHandler;
                    this.Visibility = Visibility.Collapsed;
                };

                popOut.Completed += completedHandler;
                popOut.Begin(this);
            }
            else
            {
                this.Visibility = Visibility.Collapsed;
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            HideModal();
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            BtnConfirm.IsEnabled = false;

            var popOut = (Storyboard)this.Resources["ModalPopOutStoryboard"];
            if (popOut != null)
            {
                EventHandler completedHandler = null!;
                completedHandler = (s, ev) =>
                {
                    popOut.Completed -= completedHandler;
                    this.Visibility = Visibility.Collapsed;
                    BtnConfirm.IsEnabled = true;

                    // Navigate smoothly to Login after modal finishes shrinking & fading out
                    ExecuteLogoutNavigation();
                };

                popOut.Completed += completedHandler;
                popOut.Begin(this);
            }
            else
            {
                this.Visibility = Visibility.Collapsed;
                BtnConfirm.IsEnabled = true;
                ExecuteLogoutNavigation();
            }
        }

        private void ExecuteLogoutNavigation()
        {
            Window currentWindow = Window.GetWindow(this);
            if (currentWindow != null)
            {
                if (currentWindow is MainWindow mainWindow)
                {
                    mainWindow.NavigateTo(new LogInWindow());
                }
                else
                {
                    var mainWin = Application.Current.MainWindow as MainWindow;
                    if (mainWin != null)
                    {
                        mainWin.NavigateTo(new LogInWindow());
                        mainWin.Show();
                        if (currentWindow != mainWin)
                        {
                            currentWindow.Close();
                        }
                    }
                    else
                    {
                        var newMainWindow = new MainWindow();
                        newMainWindow.Show();
                        newMainWindow.NavigateTo(new LogInWindow());
                        currentWindow.Close();
                    }
                }
            }
        }
    }
}