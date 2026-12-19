using System.Text.Json;

// Chỉ áp dụng cho bản chạy trong repo. Không sao chép file bí mật vào bin hoặc publish.
internal static class LocalSettings
{
    public static void LoadMissing(params string[] keys)
    {
        var missing = keys.Where(key =>
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(key.Replace(":", "__"))))
            .ToArray();
        if (missing.Length == 0) return;

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "GlobalSuccess.slnx")))
            root = root.Parent;
        if (root == null) return;

        var path = Path.Combine(root.FullName, "appsettings.Local.json");
        if (!File.Exists(path)) return;

        using var json = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var key in missing)
        {
            if (json.RootElement.TryGetProperty(key, out var value) &&
                value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
                Environment.SetEnvironmentVariable(key.Replace(":", "__"), value.GetString());
        }
    }
}
