using Amusing.Mail;
using Amusing.Models;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Amusing.Services.MailQueue;

public sealed class SmtpQueueTransport(EmailSettings settings, SharedMailBudget? budget = null, bool account = false,
    IConfiguration? configuration = null) : IQueueMailTransport
{
    public async Task<MailAttempt> SendAsync(byte[] mime, CancellationToken cancellationToken)
    {
        if (configuration?.GetValue<bool>("Amusing:BlockOutboundMail") == true)
            return new MailAttempt(MailOutcome.PermanentFailure, "Uitgaande e-mail is geblokkeerd in deze omgeving.");

        bool sending = false;
        string? sender = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        using var client = new SmtpClient();
        try
        {
            using var data = new MemoryStream(mime, writable: false);
            var message = await MimeMessage.LoadAsync(data, timeout.Token);
            await client.ConnectAsync(settings.SmtpHost, settings.SmtpPort,
                settings.EnableSsl ? SecureSocketOptions.StartTls : SecureSocketOptions.None, timeout.Token);
            if (!string.IsNullOrWhiteSpace(settings.SmtpUser))
                await client.AuthenticateAsync(settings.SmtpUser, settings.SmtpPass, timeout.Token);
            sender = (message.Sender ?? message.From.Mailboxes.First()).Address;
            if (budget is not null)
            {
                try { await budget.ReserveAsync(sender, SharedMailBudget.CountRecipients(message), account, timeout.Token); }
                catch (MySqlConnector.MySqlException)
                {
                    return new(MailOutcome.TemporaryFailure, "Verzendbudget tijdelijk niet beschikbaar; opnieuw proberen.");
                }
            }
            sending = true;
            await client.SendAsync(message, timeout.Token);
            // SMTP has accepted responsibility. QUIT/logging failures must never trigger another Send.
            try { await client.DisconnectAsync(true, timeout.Token); } catch { /* Accepted already. */ }
            return new(MailOutcome.Accepted);
        }
        catch (MailBudgetDeferredException ex)
        {
            return new(MailOutcome.TemporaryFailure, ex.Message, RetryAt: ex.RetryAt);
        }
        catch (MailKit.Security.AuthenticationException ex)
        {
            var command=FindCause<SmtpCommandException>(ex);
            if(command is not null && (int)command.StatusCode is >=400 and <500)
                return new(MailOutcome.TemporaryFailure,"SMTP-aanmelding tijdelijk niet beschikbaar.",(int)command.StatusCode);
            return new(MailOutcome.ConfigurationFailure, "SMTP-aanmelding mislukt.");
        }
        catch (SmtpCommandException ex)
        {
            int code = (int)ex.StatusCode;
            if (code is 530 or 534 or 535 or 538) return new(MailOutcome.ConfigurationFailure, ex.Message, code);
            if (code is >= 400 and < 500)
            {
                bool quota = SharedMailBudget.IsQuotaError(ex);
                if (quota && budget is not null && sender is not null)
                {
                    try { await budget.PauseAsync(sender, timeout.Token); }
                    catch (Exception pauseError) when (pauseError is MySqlConnector.MySqlException or OperationCanceledException)
                    {
                        return new(MailOutcome.TemporaryFailure,
                            "SMTP-quotum bereikt; de gedeelde verzendpauze kon niet worden opgeslagen.", code, Quota: true);
                    }
                }
                return new(MailOutcome.TemporaryFailure, ex.Message, code, quota);
            }
            if(ex.ErrorCode==SmtpErrorCode.SenderNotAccepted)
                return new(MailOutcome.ConfigurationFailure,"SMTP-afzender geweigerd; controleer de afzenderconfiguratie.",code);
            return new(code is >= 500 and < 600 ? MailOutcome.PermanentFailure : MailOutcome.Uncertain, ex.Message, code);
        }
        catch (SslHandshakeException ex)
        {
            // Certificate failures remain blocked; only a transport interruption before DATA is retriable.
            bool temporary=ex.ServerCertificate is null &&
                (FindCause<IOException>(ex) is not null || FindCause<System.Net.Sockets.SocketException>(ex) is not null);
            return new(temporary?MailOutcome.TemporaryFailure:MailOutcome.ConfigurationFailure,
                temporary?"SMTP TLS-verbinding tijdelijk onderbroken.":"SMTP TLS-verbinding mislukt.");
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or OperationCanceledException or MailKit.ProtocolException)
        {
            return new(sending ? MailOutcome.Uncertain : MailOutcome.TemporaryFailure,
                sending ? "SMTP-uitkomst onbekend; controleer voor opnieuw verzenden." : "SMTP tijdelijk niet bereikbaar.");
        }
        catch (Exception) { return new(MailOutcome.ConfigurationFailure, "SMTP-configuratie of bericht kon niet worden verwerkt."); }
    }

    private static T? FindCause<T>(Exception error) where T:Exception
    {
        for(Exception? cause=error.InnerException;cause is not null;cause=cause.InnerException)
            if(cause is T match)return match;
        return null;
    }
}
