using System.Windows;
using System.Windows.Controls;
using GlobalSuccess.Desktop.Services;
using GlobalSuccess.Desktop.Views.Account;
using GlobalSuccess.Desktop.Views.Authentication;
using GlobalSuccess.Desktop.Views.Community;
using GlobalSuccess.Desktop.Views.Home;
using GlobalSuccess.Desktop.Views.Messages;
using GlobalSuccess.Desktop.Views.SavedItems;

namespace GlobalSuccess.Desktop
{
    public partial class MainWindow : Window
    {
        // Cho phép các màn hình con gọi chuyển trang dễ dàng
        public static MainWindow? Instance { get; private set; }

        public MainWindow()
        {
            InitializeComponent();
            Instance = this;

            // Mặc định khi mở ứng dụng sẽ hiện màn hình signin
            NavigateTo(new SignInView());
        }

        public void NavigateTo(UserControl view)
        {
            if (MainContent.Content is UserControl previous)
                previous.RemoveHandler(Button.ClickEvent, new RoutedEventHandler(Sidebar_Click));
            MainContent.Content = view;
            view.AddHandler(Button.ClickEvent, new RoutedEventHandler(Sidebar_Click));
        }

        private void Sidebar_Click(object sender, RoutedEventArgs e)
        {
            // Bỏ qua nếu nút đã chuyển trang bằng sự kiện Click riêng.
            if (sender is not UserControl page || page != MainContent.Content ||
                e.OriginalSource is not Button { Content: StackPanel panel } button ||
                page.Resources["SidebarButtonStyle"] is not Style sidebar || button.Style != sidebar)
                return;

            var label = panel.Children.OfType<TextBlock>().LastOrDefault()?.Text;
            switch (label)
            {
                case "Khám phá học bổng": Open<HomeView>(); break;
                case "Cộng đồng": Open<CommunityView>(); break;
                case "Tin nhắn": Open<MessageView>(); break;
                case "Tài khoản": NavigateTo(new AccountView()); break;
                case "Mục đã lưu": Open<SavedItemsView>(); break;
                case "Cài đặt tài khoản": Open<AccountSettingsView>(); break;
                case "Trung tâm hỗ trợ": Open<HelpCenterView>(); break;
                case "Đăng xuất":
                    ApiClient.EndSession();
                    NavigateTo(new SignInView());
                    break;
                default: return;
            }
            e.Handled = true;
        }

        private void Open<T>() where T : UserControl, new()
        {
            if (MainContent.Content is not T) NavigateTo(new T());
        }
    }
}