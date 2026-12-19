
using System.Windows.Controls;

namespace GlobalSuccess.Desktop.Views.SavedItems
{
    public partial class SavedItemsView : UserControl
    {
        public SavedItemsView()
        {
            InitializeComponent();
            AccountName.Text = Services.ApiClient.CurrentFullName ?? "Bạn";
        }
        private void SearchChanged(object sender, TextChangedEventArgs e)
        {
            Board?.Search(((TextBox)sender).Text);
        }
    }
}
