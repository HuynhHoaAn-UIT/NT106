using System;
using System.Net.Http.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlobalSuccess.Desktop.Services;

namespace GlobalSuccess.Desktop.Views.Account
{
    public partial class AccountView : UserControl
    {
        public AccountView()
        {
            InitializeComponent();
        }

        private async void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            await Task.WhenAll(LoadUserProfileAsync(), LoadParticipation());
        }

        // Tải thông tin hồ sơ người dùng từ REST API
        private async Task LoadUserProfileAsync()
        {
            // Hiển thị ngay từ bộ nhớ đệm nếu đã có
            if (!string.IsNullOrWhiteSpace(ApiClient.CurrentFullName))
            {
                txtProfileFullName.Text = ApiClient.CurrentFullName;
                txtSidebarFullName.Text = ApiClient.CurrentFullName;
                string initials = GetInitials(ApiClient.CurrentFullName);
                txtProfileAvatar.Text = initials;
                txtSidebarAvatar.Text = initials;
                txtTopbarAvatar.Text = initials;
            }
            if (!string.IsNullOrWhiteSpace(ApiClient.CurrentAvatarUrl))
            {
                SetAvatarImage(imgProfileAvatar, txtProfileAvatar, ApiClient.CurrentAvatarUrl);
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
                            txtProfileFullName.Text = profile.FullName;
                            txtSidebarFullName.Text = profile.FullName;

                            string initials = GetInitials(profile.FullName);
                            txtProfileAvatar.Text = initials;
                            txtSidebarAvatar.Text = initials;
                            txtTopbarAvatar.Text = initials;
                        }

                        if (!string.IsNullOrWhiteSpace(profile.AvatarUrl))
                        {
                            ApiClient.CurrentAvatarUrl = profile.AvatarUrl;
                            SetAvatarImage(imgProfileAvatar, txtProfileAvatar, profile.AvatarUrl);
                            SetAvatarImage(imgSidebarAvatar, txtSidebarAvatar, profile.AvatarUrl);
                            SetAvatarImage(imgTopbarAvatar, txtTopbarAvatar, profile.AvatarUrl);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Bỏ qua lỗi mạng khi tải hồ sơ nền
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
                    // Fallback ve chu cai viet tat neu khong tai duoc anh
                }
            }
            brush.ImageSource = null;
            textBlock.Visibility = Visibility.Visible;
        }

        // Trích xuất 2 chữ cái đầu đại diện avatar (VD: Nguyễn Kim Loan -> KL)
        private string GetInitials(string fullName)
        {
            if (string.IsNullOrWhiteSpace(fullName)) return "U";

            var parts = fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1)
                return parts[0].Length >= 2 ? parts[0].Substring(0, 2).ToUpper() : parts[0].ToUpper();

            return $"{char.ToUpper(parts[^2][0])}{char.ToUpper(parts[^1][0])}";
        }

        private sealed record Participation(bool IsMentor, bool IsStudent);
        private Participation? current;

        private void ShowParticipation(Participation value)
        {
            current = value;
            ParticipationBadge.Text = SidebarParticipation.Text = (value.IsMentor, value.IsStudent) switch
            {
                (true, true) => "Mentor · Student",
                (true, false) => "Mentor",
                (false, true) => "Student",
                _ => "Chưa chọn"
            };
        }

        private async Task LoadParticipation()
        {
            try
            {
                var value = await ApiClient.Http.GetFromJsonAsync<Participation>("api/user/participation");
                if (value != null) ShowParticipation(value);
            }
            catch (Exception)
            {
                ParticipationBadge.Text = "Chưa tải được trạng thái";
            }
        }

        private async void ToggleParticipation(object sender, RoutedEventArgs e)
        {
            if (ParticipationPanel.IsVisible)
            {
                ParticipationPanel.Visibility = Visibility.Collapsed;
                return;
            }
            if (current == null) await LoadParticipation();
            if (current == null)
            {
                MessageBox.Show("Không tải được trạng thái. Kiểm tra kết nối và hai cột is_mentor, is_student.");
                return;
            }
            Mentor.IsChecked = current.IsMentor;
            Student.IsChecked = current.IsStudent;
            ParticipationPanel.Visibility = Visibility.Visible;
            ParticipationPanel.BringIntoView();
        }

        private async void SaveParticipation(object sender, RoutedEventArgs e)
        {
            var value = new Participation(Mentor.IsChecked == true, Student.IsChecked == true);
            if (!value.IsMentor && !value.IsStudent)
            {
                MessageBox.Show("Chọn Mentor, Student hoặc cả hai.");
                return;
            }
            SaveStatus.IsEnabled = false;
            try
            {
                using var result = await ApiClient.Http.PutAsJsonAsync("api/user/participation", value);
                result.EnsureSuccessStatusCode();
                ShowParticipation(value);
                ParticipationPanel.Visibility = Visibility.Collapsed;
            }
            catch (Exception)
            {
                MessageBox.Show("Chưa lưu được trạng thái. Vui lòng thử lại.");
            }
            finally { SaveStatus.IsEnabled = true; }
        }

        private void BtnHome_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Instance?.NavigateTo(new Home.HomeView());
        }

        private void BtnEditProfile_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Instance?.NavigateTo(new AccountSettingsView());
        }

        private void BtnSupport_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Instance?.NavigateTo(new HelpCenterView());
        }
    }

    public class UserProfileResponse
    {
        public long UserId { get; set; }
        public string Email { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string? AvatarUrl { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
