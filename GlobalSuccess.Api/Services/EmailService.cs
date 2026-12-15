using Azure;
using Azure.Communication.Email;

namespace GlobalSuccess.Api.Services;

public class EmailService
{
    private readonly IConfiguration _config;

    public EmailService(IConfiguration config) => _config = config;

    public async Task SendOtpAsync(string recipient, string otp, bool restore = false)
    {
        // Login must work even if Azure Email is not configured on this machine.
        var connectionString = _config["AzureEmail:ConnectionString"];
        var sender = _config["AzureEmail:SenderAddress"];
        if (string.IsNullOrWhiteSpace(connectionString) || string.IsNullOrWhiteSpace(sender))
            throw new InvalidOperationException("Missing Azure Email settings");

        var action = restore ? "khôi phục tài khoản đã xóa" : "đặt lại mật khẩu";
        var client = new EmailClient(connectionString);
        var operation = await client.SendAsync(
            WaitUntil.Completed,
            sender,
            recipient,
            $"GlobalSuccess - Mã {action}",
            $"Mã OTP để {action} là {otp}. Mã có hiệu lực trong 5 phút. Không chia sẻ mã này với bất kỳ ai.");

        if (!operation.HasCompleted || operation.Value.Status != EmailSendStatus.Succeeded)
            throw new InvalidOperationException("Email operation incomplete");
    }
}
