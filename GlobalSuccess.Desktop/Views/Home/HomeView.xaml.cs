using System.Windows;
using System.Windows.Controls;
using GlobalSuccess.Desktop.Views.Account;

namespace GlobalSuccess.Desktop.Views.Home
{
    public partial class HomeView : UserControl
    {
        public HomeView() => InitializeComponent();

        private void SearchChanged(object sender, TextChangedEventArgs e)
        {
            Board?.Search(((TextBox)sender).Text);
        }

        private void BtnAccount_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Instance?.NavigateTo(new AccountView());
        }

        private void BtnSupport_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Instance?.NavigateTo(new HelpCenterView());
        }
    }
}
