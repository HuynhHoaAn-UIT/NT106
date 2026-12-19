using System.Windows;
using System.Windows.Controls;

namespace GlobalSuccess.Desktop.Views.Account
{
    public partial class HelpCenterView : UserControl
    {
        public HelpCenterView() => InitializeComponent();

        private void BtnHome_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Instance?.NavigateTo(new Home.HomeView());
        }

        private void BtnAccount_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Instance?.NavigateTo(new AccountView());
        }

        private void BtnSettings_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Instance?.NavigateTo(new AccountSettingsView());
        }
    }
}
