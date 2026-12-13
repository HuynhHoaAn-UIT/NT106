using Azure;
using Azure.Communication.Email;

namespace GlobalSuccess.Api.Services;

public class EmailService
{
    private readonly IConfiguration _config;

    public EmailService(IConfiguration config) => _config = config;

    public async Task SendOtpAsync(string recipient, string otp)
    {
        // Login must work even if Azure Email is not configured on this machine.
        var connectionString = _config["AzureEmail:ConnectionString"];
        var sender = _config["AzureEmail:SenderAddress"];
        if (string.IsNullOrWhiteSpace(connectionString) || string.IsNullOrWhiteSpace(sender))
            throw new InvalidOperationException("Missing Azure Email settings");

        var client = new EmailClient(connectionString);
        var operation = await client.SendAsync(
            WaitUntil.Completed,
            sender,
            recipient,
            "GlobalSuccess - Mã xác thực OTP",
            $"Mã OTP của bạn là: {otp}. Mã có hiệu lực trong 5 phút.");

        if (!operation.HasCompleted)
            throw new InvalidOperationException("Email operation incomplete");
    }
}
