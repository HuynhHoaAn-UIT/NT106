using System.Security.Cryptography;

namespace GlobalSuccess.Api.Services;

// One API process for the desktop lab. Restarting it invalidates pending codes.
public sealed class OtpStore(TimeProvider clock)
{
    private sealed record Challenge(string Code, string Status, string Version, DateTimeOffset Expires)
    {
        public int Attempts = 5;
    }

    private readonly Dictionary<long, Challenge> pending = new();

    public string? Issue(long id, string status, string version)
    {
        lock (pending)
        {
            var now = clock.GetUtcNow();
            foreach (var key in pending.Where(x => x.Value.Expires <= now).Select(x => x.Key).ToArray())
                pending.Remove(key);

            if (pending.TryGetValue(id, out var last) && last.Status == status && last.Version == version &&
                last.Expires > now.AddMinutes(4)) return null;

            var code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
            pending[id] = new(code, status, version, now.AddMinutes(5));
            return code;
        }
    }

    public void Cancel(long id, string code)
    {
        lock (pending)
            if (pending.TryGetValue(id, out var item) && item.Code == code)
                pending.Remove(id);
    }

    public bool Check(long id, string status, string version, string code, bool consume)
    {
        lock (pending)
        {
            if (!pending.TryGetValue(id, out var item) || item.Status != status ||
                item.Version != version || item.Expires <= clock.GetUtcNow() || item.Attempts == 0)
                return false;

            if (string.IsNullOrWhiteSpace(code) || item.Code != code.Trim())
            {
                item.Attempts--;
                return false;
            }
            if (consume) pending.Remove(id);
            return true;
        }
    }
}
