using System;
using System.Net.Http.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlobalSuccess.Desktop.Services;
using GlobalSuccess.Desktop.Views.Account;
using GlobalSuccess.Desktop.Views.Scholarship;

namespace GlobalSuccess.Desktop.Views.Home
{
    public partial class HomeView : UserControl
    {
        public HomeView()
        {
            InitializeComponent();
            var messagesButton = LogicalTreeHelper.GetChildren(this)
                .OfType<DependencyObject>()
                .SelectMany(Descendants)
                .OfType<Button>()
                .SingleOrDefault(button => button.Content is StackPanel panel &&
                    panel.Children.OfType<TextBlock>().Any(label => label.Text == "Tin nhắn"));
            if (messagesButton != null)
                messagesButton.Click += (_, _) => MainWindow.Instance?.NavigateTo(new Messages.MessageView());
        }

        internal static IEnumerable<DependencyObject> Descendants(DependencyObject element)
        {
            yield return element;
            foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
            {
                foreach (var descendant in Descendants(child))
                    yield return descendant;
            }
        }

        private async void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            AddScholarship.Visibility = ApiClient.IsAdmin ? Visibility.Visible : Visibility.Collapsed;
            if (ApiClient.IsAdmin) HomeSubtitle.Text = "Admin · Quản lý học bổng";
            await Task.WhenAll(LoadUserProfileAsync(), LoadScholarships());
        }

        // Tải thông tin hồ sơ người dùng để hiển thị trên avatar và sidebar
        private async Task LoadUserProfileAsync()
        {
            // Hiển thị ngay từ bộ nhớ đệm nếu đã có
            if (!string.IsNullOrWhiteSpace(ApiClient.CurrentFullName))
            {
                txtSidebarFullName.Text = ApiClient.CurrentFullName;
                string initials = GetInitials(ApiClient.CurrentFullName);
                txtSidebarAvatar.Text = initials;
                txtTopbarAvatar.Text = initials;
            }
            if (!string.IsNullOrWhiteSpace(ApiClient.CurrentAvatarUrl))
            {
                SetAvatarImage(imgSidebarAvatar, txtSidebarAvatar, ApiClient.CurrentAvatarUrl);
                SetAvatarImage(imgTopbarAvatar, txtTopbarAvatar, ApiClient.CurrentAvatarUrl);
            }

            try
            {
                var response = await ApiClient.Http.GetAsync("api/user/profile");
                if (response.IsSuccessStatusCode)
                {
                    var profile = await response.Content.ReadFromJsonAsync<UserProfileResponse>();
                    if (profile != null)
                    {
                        if (!string.IsNullOrWhiteSpace(profile.FullName))
                        {
                            ApiClient.CurrentFullName = profile.FullName;
                            txtSidebarFullName.Text = profile.FullName;
                            string initials = GetInitials(profile.FullName);
                            txtSidebarAvatar.Text = initials;
                            txtTopbarAvatar.Text = initials;
                        }

                        if (!string.IsNullOrWhiteSpace(profile.AvatarUrl))
                        {
                            ApiClient.CurrentAvatarUrl = profile.AvatarUrl;
                            SetAvatarImage(imgSidebarAvatar, txtSidebarAvatar, profile.AvatarUrl);
                            SetAvatarImage(imgTopbarAvatar, txtTopbarAvatar, profile.AvatarUrl);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Bỏ qua lỗi mạng khi tải dữ liệu nền
            }
        }

        // Hiển thị ảnh đại diện hoặc fallback về chữ cái viết tắt
        private void SetAvatarImage(ImageBrush brush, TextBlock textBlock, string? url)
        {
            if (!string.IsNullOrWhiteSpace(url))
            {
                try
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(url, UriKind.Absolute);
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    brush.ImageSource = bitmap;
                    textBlock.Visibility = Visibility.Collapsed;
                    return;
                }
                catch
                {
                    // Fallback ve chu cai viet tat neu khong load duoc anh
                }
            }
            brush.ImageSource = null;
            textBlock.Visibility = Visibility.Visible;
        }

        // Trích xuất 2 chữ cái đầu viết tắt cho avatar
        private string GetInitials(string fullName)
        {
            if (string.IsNullOrWhiteSpace(fullName)) return "U";

            var parts = fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1)
                return parts[0].Length >= 2 ? parts[0].Substring(0, 2).ToUpper() : parts[0].ToUpper();

            return $"{char.ToUpper(parts[^2][0])}{char.ToUpper(parts[^1][0])}";
        }

        private ScholarshipItem[] items = [];
        private int requestNumber;

        private async Task LoadScholarships()
        {
            var request = ++requestNumber;
            ListStatus.Text = "Đang tải học bổng…";
            try
            {
                var result = await ApiClient.Http.GetFromJsonAsync<ScholarshipItem[]>("api/scholarships");
                if (request != requestNumber) return;
                items = result ?? [];
                ApplySearch();
            }
            catch (Exception)
            {
                if (request == requestNumber)
                    ListStatus.Text = "Không cập nhật được học bổng. Kiểm tra kết nối rồi bấm Làm mới.";
            }
        }

        private void ApplySearch()
        {
            var term = ScholarshipSearch.Text.Trim();
            var visible = items.Where(item =>
                item.Title.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                item.Description.Contains(term, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            ScholarshipList.ItemsSource = visible;
            ListStatus.Text = items.Length == 0 ? "Chưa có học bổng nào."
                : visible.Length == 0 ? "Không tìm thấy học bổng phù hợp." : "";
        }

        private void SearchChanged(object sender, TextChangedEventArgs e)
        {
            if (ScholarshipList != null) ApplySearch();
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadScholarships();

        private void Detail_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: ScholarshipItem item })
                MainWindow.Instance?.NavigateTo(new ScholarshipDetailView(item.ScholarshipId));
        }

        private async void Add_Click(object sender, RoutedEventArgs e) => await EditScholarship(null);

        private async void Edit_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: ScholarshipItem item }) await EditScholarship(item);
        }

        private async Task EditScholarship(ScholarshipItem? item)
        {
            if (!ApiClient.IsAdmin) return;
            var dialog = new ScholarshipDialog(item) { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() != true) return;
            ScholarshipSearch.Clear();
            await LoadScholarships();
        }

        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (!ApiClient.IsAdmin || sender is not Button { DataContext: ScholarshipItem item }) return;
            if (MessageBox.Show($"Xóa học bổng “{item.Title}”?\nCác đơn ứng tuyển và lượt lưu liên quan cũng sẽ bị xóa.",
                "Xác nhận xóa", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
                != MessageBoxResult.Yes) return;
            try
            {
                using var response = await ApiClient.Http.DeleteAsync($"api/scholarships/{item.ScholarshipId}");
                if (response.StatusCode != System.Net.HttpStatusCode.NotFound) response.EnsureSuccessStatusCode();
                await LoadScholarships();
            }
            catch (Exception)
            {
                MessageBox.Show("Không xác nhận được kết quả xóa. Hãy làm mới danh sách và kiểm tra quyền Admin.");
            }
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
