using System.Windows;
using Techno.Services;
using Techno.Windows;

namespace Techno
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();

            this.Width = SystemParameters.WorkArea.Width * 0.95;
            this.Height = SystemParameters.WorkArea.Height * 0.93;
            this.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            LoadTestAccountAsync();
        }

        private async void LoadTestAccountAsync()
        {
            var db = new DatabaseService();

            // Put the username and password of the mechanic account you want to open
            var result = await db.AuthenticateUserAsync("thomas.gonzales", "gonzalesthomas123");

            if (result.Success && result.User != null)
            {
                NavigateTo(new GuestWindow(result.User));
            }
            else
            {
                MessageBox.Show($"Auto-login failed: {result.ErrorMessage}");
                NavigateTo(new LogInWindow());
            }
        }

        public void NavigateTo(System.Windows.Controls.UserControl newPage)
        {
            this.Content = newPage;
        }
    }
}