using System.Windows;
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

            // Navigates directly to the login authentication view
            NavigateTo(new AdminWindow());
        }

        public void NavigateTo(System.Windows.Controls.UserControl newPage)
        {
            this.Content = newPage;
        }
    }
}