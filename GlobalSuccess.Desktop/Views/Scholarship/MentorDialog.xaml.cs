using System.Net.Http.Json;
using System.Windows;
using GlobalSuccess.Desktop.Services;

namespace GlobalSuccess.Desktop.Views.Scholarship;

public partial class MentorDialog : Window
{
    private sealed record Profile(long UserId, string FullName, string? AvatarUrl)
    {
        public string Initial => string.IsNullOrWhiteSpace(FullName) ? "M" : FullName[..1].ToUpper();
        public string Label => $"Mentor · #{UserId}";
        public Uri? Photo => Uri.TryCreate(AvatarUrl, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https" ? uri : null;
    }

    private void OpenProfile(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Profile person }) return;
        Close();
        MainWindow.Instance?.NavigateTo(new Account.AccountView(person.UserId));
    }

    public MentorDialog(ScholarshipItem item)
    {
        InitializeComponent();
        Heading.Text = item.Title;
        Loaded += async (_, _) =>
        {
            try
            {
                var profiles = await ApiClient.Http.GetFromJsonAsync<Profile[]>(
                    $"api/scholarships/{item.ScholarshipId}/mentors");
                Profiles.ItemsSource = profiles;
                Status.Text = profiles?.Length > 0 ? "" : "Chưa có mentor cho học bổng này.";
            }
            catch (Exception) { Status.Text = "Không tải được danh sách mentor."; }
        };
    }
}
