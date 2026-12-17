using System.Net.Http;
using System.Net.Http.Headers;

namespace GlobalSuccess.Desktop.Services
{
    public static class ApiClient
    {
        internal static string? Server { get; } = Environment.GetEnvironmentVariable("NT106_SERVER");
        public static HttpClient Http { get; } = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = Server == null ? new Uri("http://localhost:5116/") : new UriBuilder("https", Server, 443).Uri
        };

        public static string? SavedToken { get; private set; }
        public static string? CurrentAvatarUrl { get; set; }
        public static string? CurrentFullName { get; set; }

        // Gọi hàm này sau khi đăng nhập thành công
        public static void SetBearerToken(string token)
        {
            SavedToken = token;
            // GẮN TOKEN VÀO AUTHORIZATION HEADER
            Http.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", token);
        }

        public static void ClearToken()
        {
            SavedToken = null;
            CurrentAvatarUrl = null;
            CurrentFullName = null;
            Http.DefaultRequestHeaders.Authorization = null;
        }

        // [Task 30.3] Xóa JWT trên Client và đóng luôn kết nối Socket
        public static void EndSession()
        {
            ClearToken();
            SocketClient.CloseCurrent();
        }
    }
}