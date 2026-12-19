
using System.Windows.Controls;

namespace GlobalSuccess.Desktop.Views.SavedItems
{
    public partial class SavedItemsView : UserControl
    {
        public SavedItemsView()
        {
            InitializeComponent();
        }
        private void SearchChanged(object sender, TextChangedEventArgs e)
        {
            Board?.Search(((TextBox)sender).Text);
        }
    }
}
