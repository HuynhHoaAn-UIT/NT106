using System.Windows;
using System.Windows.Controls;

namespace GlobalSuccess.Desktop.Views.Community;

internal sealed record CommunityProfile(string FullName)
{
    public string Initials => Abbreviate(FullName);

    public static string Abbreviate(string name) => string.Concat(name
        .Split(' ', StringSplitOptions.RemoveEmptyEntries).TakeLast(2)
        .Select(word => System.Globalization.StringInfo.GetNextTextElement(word).ToUpperInvariant()));
}

public partial class CommunityView : UserControl
{
    public CommunityView() => InitializeComponent();

    private void Compose_Click(object sender, RoutedEventArgs e) =>
        MainWindow.Instance?.NavigateTo(new CreatePostView());
}
