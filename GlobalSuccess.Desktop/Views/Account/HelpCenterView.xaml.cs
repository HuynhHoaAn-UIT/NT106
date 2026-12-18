using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlobalSuccess.Desktop.Services;

namespace GlobalSuccess.Desktop.Views.Account
{
    public partial class HelpCenterView : UserControl
    {
        public HelpCenterView()
        {
            InitializeComponent();
        }

        private async void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadUserProfileAsync();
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
            catch
            {
                // Giữ nguyên giao diện mặc định nếu không tải được profile
            }
        }

        // Đặt ảnh đại diện hoặc hiển thị chữ cái viết tắt
        private void SetAvatarImage(ImageBrush brush, TextBlock textBlock, string relativeOrAbsoluteUrl)
        {
            if (!string.IsNullOrWhiteSpace(relativeOrAbsoluteUrl))
            {
                try
                {
                    string fullUrl = relativeOrAbsoluteUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                        ? relativeOrAbsoluteUrl
                        : new Uri(ApiClient.Http.BaseAddress!, relativeOrAbsoluteUrl).ToString();

                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(fullUrl, UriKind.Absolute);
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    brush.ImageSource = bitmap;
                    textBlock.Visibility = Visibility.Collapsed;
                    return;
                }
                catch
                {
                    // Fallback về chữ cái viết tắt nếu không tải được ảnh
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

        // Điều hướng thanh bên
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
