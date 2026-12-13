using Azure;
using Azure.Communication.Email;
using MimeKit;

namespace GlobalSuccess.Api.Services;

public class EmailService(IConfiguration config, IWebHostEnvironment environment)
{
    public async Task SendOtpAsync(string recipient, string otp, bool restore)
    {
        var action = restore ? "khôi phục tài khoản đã xóa" : "đặt lại mật khẩu";
        var subject = $"GlobalSuccess - Xác minh yêu cầu {action}";
        var body = $"Mã OTP để {action} là {otp}. Mã có hiệu lực trong 5 phút. Không chia sẻ mã này.";

        if (environment.IsDevelopment() && config.GetValue<bool>("LocalMailpit"))
        {
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress("GlobalSuccess", "demo@localhost.test"));
            message.To.Add(new MailboxAddress("", recipient));
            message.Subject = subject;
            message.Body = new TextPart("plain") { Text = body };
            using var smtp = new MailKit.Net.Smtp.SmtpClient();
            await smtp.ConnectAsync("127.0.0.1", 1025, MailKit.Security.SecureSocketOptions.None);
            await smtp.SendAsync(message);
            await smtp.DisconnectAsync(true);
            return;
        }

        // Resolve Azure settings only when sending mail, so login works without Azure.
        var client = new EmailClient(config["AzureEmail:ConnectionString"]);
        var result = await client.SendAsync(WaitUntil.Completed, config["AzureEmail:SenderAddress"],
            recipient, subject, body);
        if (result.Value.Status != EmailSendStatus.Succeeded)
            throw new InvalidOperationException("Email delivery failed");
    }
}
