using System.IO;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using GlobalSuccess.Desktop.Services;
using Microsoft.Win32;

namespace GlobalSuccess.Desktop.Views.Account
{
    public partial class AccountView : UserControl
    {
        private sealed record PublicProfile(long UserId, bool IsOwner, string FullName, string? AvatarUrl, bool IsMentor,
            bool IsStudent, string Bio, byte[]? Cover, string Role);

        private readonly long? target;
        private bool isOwner;
        private bool profileIsAdmin;
        private long profileUserId;
        private bool isFollowing;
        private sealed record FollowState(bool IsFollowing, long Followers, long Following);
        private string savedBio = "";
        private byte[]? savedCover, draftCover;

        public AccountView() : this(null) { }
        public AccountView(long? userId)
        {
            target = userId;
            InitializeComponent();
            // Configure the feed before Loaded. Profile and posts load independently.
            ProfileFeed.Mine = userId == null;
            ProfileFeed.AuthorId = userId;
        }

        private async void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                var path = target == null ? "api/profiles" : $"api/profiles/{target}";
                var profile = await ApiClient.Http.GetFromJsonAsync<PublicProfile>(path);
                if (profile == null || profile.UserId <= 0) throw new InvalidDataException();
                isOwner = profile.IsOwner;
                profileUserId = profile.UserId;
                FollowButton.Visibility = isOwner ? Visibility.Collapsed : Visibility.Visible;
                FullName.Text = profile.FullName;
                AccountId.Text = $"ID #{profile.UserId}";
                Initials.Text = ProfileButton.Initials(profile.FullName);
                Avatar.ImageSource = ProfileButton.Avatar(profile.AvatarUrl);
                profileIsAdmin = profile.Role == "Admin";
                ShowParticipation(new Participation(profile.IsMentor, !profile.IsMentor));
                savedBio = profile.Bio;
                savedCover = profile.Cover;
                ShowPublicInfo();
                Card.Visibility = Visibility.Visible;
                PostsHeading.Text = isOwner ? "Bài viết của tôi" : $"Bài viết của {profile.FullName}";
                Feedback.Text = "";
                await LoadFollowAsync();
            }
            catch (Exception) { Feedback.Text = "Không tải được hồ sơ hoặc tài khoản không còn hoạt động."; }
        }

        private async Task LoadFollowAsync()
        {
            var token = ApiClient.SavedToken;
            FollowButton.IsEnabled = false;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var status = await ApiClient.Http.GetFromJsonAsync<FollowState>(
                    $"api/follows/{profileUserId}", timeout.Token);
                if (!IsLoaded || token != ApiClient.SavedToken || status == null) return;
                isFollowing = status.IsFollowing;
                FollowButton.Content = isFollowing ? "Bỏ theo dõi" : "Theo dõi";
                FollowInfo.Text = $"{status.Followers} người theo dõi  ·  Đang theo dõi {status.Following}";
                FollowButton.IsEnabled = !isOwner;
            }
            catch (Exception)
            {
                if (IsLoaded && token == ApiClient.SavedToken)
                    FollowInfo.Text = "Không tải được trạng thái theo dõi.";
            }
        }

        private async void Follow_Click(object sender, RoutedEventArgs e)
        {
            if (isOwner || profileUserId <= 0 || string.IsNullOrWhiteSpace(ApiClient.SavedToken)) return;
            var token = ApiClient.SavedToken;
            FollowButton.IsEnabled = false;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var path = $"api/follows/{profileUserId}";
                using var response = isFollowing
                    ? await ApiClient.Http.DeleteAsync(path, timeout.Token)
                    : await ApiClient.Http.PutAsync(path, null, timeout.Token);
                response.EnsureSuccessStatusCode();
                if (!IsLoaded || token != ApiClient.SavedToken) return;
                await LoadFollowAsync();
            }
            catch (Exception)
            {
                if (IsLoaded && token == ApiClient.SavedToken)
                {
                    MessageBox.Show("Không thực hiện được thao tác theo dõi. Vui lòng thử lại.");
                    await LoadFollowAsync();
                }
            }
        }

        private static BitmapImage Decode(byte[] data)
        {
            using var stream = new MemoryStream(data);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            using var header = new MemoryStream(data);
            var frame = BitmapFrame.Create(header, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if (frame.PixelWidth >= frame.PixelHeight)
                image.DecodePixelWidth = Math.Min(frame.PixelWidth, 1280);
            else
                image.DecodePixelHeight = Math.Min(frame.PixelHeight, 1280);
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }

        private void ShowPublicInfo()
        {
            OwnerActions.Visibility = isOwner ? Visibility.Visible : Visibility.Collapsed;
            Editor.Visibility = Visibility.Collapsed;
            Bio.Visibility = Visibility.Visible;
            Bio.Text = savedBio.Length == 0 ? "Chưa có lời giới thiệu." : savedBio;
            try { Cover.ImageSource = savedCover == null ? null : Decode(savedCover); }
            catch (Exception) { Cover.ImageSource = null; }
        }

        private void BeginEdit(object sender, RoutedEventArgs e)
        {
            if (!isOwner) return;
            draftCover = savedCover;
            BioInput.Text = savedBio;
            OwnerActions.Visibility = ParticipationPanel.Visibility = Bio.Visibility = Visibility.Collapsed;
            Editor.Visibility = Visibility.Visible;
            BioInput.Focus();
        }

        private void ChooseCover(object sender, RoutedEventArgs e)
        {
            var picker = new OpenFileDialog { Filter = "Ảnh JPG hoặc PNG|*.jpg;*.jpeg;*.png" };
            if (picker.ShowDialog() != true) return;
            try
            {
                if (new FileInfo(picker.FileName).Length > 10 * 1024 * 1024) throw new InvalidDataException();
                var image = Decode(File.ReadAllBytes(picker.FileName));
                using var output = new MemoryStream();
                var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
                encoder.Frames.Add(BitmapFrame.Create(image));
                encoder.Save(output);
                if (output.Length > 1000000) throw new InvalidDataException();
                draftCover = output.ToArray();
                Cover.ImageSource = image;
            }
            catch (Exception) { MessageBox.Show("Hãy chọn ảnh JPG hoặc PNG tối đa 10 MB. Ảnh ngang sẽ hiển thị tốt hơn."); }
        }

        private void ClearCover(object sender, RoutedEventArgs e)
        {
            draftCover = null;
            Cover.ImageSource = null;
        }

        private void CancelEdit(object sender, RoutedEventArgs e) => ShowPublicInfo();

        private async void SaveEdit(object sender, RoutedEventArgs e)
        {
            if (!isOwner) return;
            Editor.IsEnabled = false;
            try
            {
                var bio = BioInput.Text.Trim();
                using var response = await ApiClient.Http.PutAsJsonAsync("api/profiles", new { bio, cover = draftCover });
                if (response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable)
                {
                    MessageBox.Show("Cần chạy PublicProfiles.sql trên database trước khi lưu.");
                    return;
                }
                response.EnsureSuccessStatusCode();
                savedBio = bio;
                savedCover = draftCover;
                ShowPublicInfo();
            }
            catch (Exception) { MessageBox.Show("Chưa lưu được hồ sơ. Vui lòng thử lại."); }
            finally { Editor.IsEnabled = true; }
        }

        private void ShowMine(object sender, RoutedEventArgs e) => MainWindow.Instance?.NavigateTo(new AccountView());

        private sealed record Participation(bool IsMentor, bool IsStudent);
        private Participation? current;

        private void ShowParticipation(Participation value)
        {
            current = value;
            ParticipationBadge.Text = profileIsAdmin ? "Admin" : value.IsMentor ? "Mentor" : "User";
        }

        private void ToggleParticipation(object sender, RoutedEventArgs e)
        {
            if (ParticipationPanel.IsVisible)
            {
                ParticipationPanel.Visibility = Visibility.Collapsed;
                return;
            }
            if (current == null || !isOwner || profileIsAdmin) return;
            Mentor.IsChecked = current.IsMentor;
            Student.IsChecked = !current.IsMentor;
            ParticipationPanel.Visibility = Visibility.Visible;
            ParticipationPanel.BringIntoView();
        }

        private async void SaveParticipation(object sender, RoutedEventArgs e)
        {
            if (!isOwner || profileIsAdmin) return;
            var value = new Participation(Mentor.IsChecked == true, Mentor.IsChecked != true);
            if (!value.IsMentor && !value.IsStudent)
            {
                MessageBox.Show("Chọn Mentor hoặc User.");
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
