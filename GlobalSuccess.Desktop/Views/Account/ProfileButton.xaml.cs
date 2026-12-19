using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using GlobalSuccess.Desktop.Services;

namespace GlobalSuccess.Desktop.Views.Account;

public partial class ProfileButton : UserControl
{
    public ProfileButton() => InitializeComponent();

    private async void LoadAvatar(object sender, RoutedEventArgs e)
    {
        var token = ApiClient.SavedToken;
        if (string.IsNullOrWhiteSpace(ApiClient.CurrentFullName))
        {
            try
            {
                var me = await ApiClient.Http.GetFromJsonAsync<UserProfileResponse>("api/user/profile");
                if (me == null || token != ApiClient.SavedToken) return;
                ApiClient.CurrentFullName = me.FullName;
                ApiClient.CurrentAvatarUrl = me.AvatarUrl;
            }
            catch (Exception) { return; }
        }
        Letters.Text = Initials(ApiClient.CurrentFullName);
        Photo.ImageSource = Avatar(ApiClient.CurrentAvatarUrl);
    }

    internal static string Initials(string? name)
    {
        var parts = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "GS",
            1 => parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant(),
            _ => $"{parts[^2][0]}{parts[^1][0]}".ToUpperInvariant()
        };
    }

    internal static BitmapImage? Avatar(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return null;
        try { return new BitmapImage(uri); }
        catch (Exception) { return null; }
    }

    private void OpenProfile(object sender, RoutedEventArgs e) =>
        MainWindow.Instance?.NavigateTo(new AccountView());
}
