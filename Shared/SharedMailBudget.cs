using System.Net.Mail;
using Microsoft.Extensions.Configuration;
using MySqlConnector;

namespace Amusing.Mail;

public sealed class MailBudgetDeferredException(DateTime retryAt)
    : Exception("Het gedeelde verzendbudget is tijdelijk vol; probeer later opnieuw.")
{
    public DateTime RetryAt { get; } = retryAt;
}

/// <summary>One explicitly configured database for all apps/environments using the sender domain.</summary>
public sealed class SharedMailBudget(IConfiguration configuration)
{
    public static bool IsQuotaError(MailKit.Net.Smtp.SmtpCommandException error) =>
        (int)error.StatusCode is >= 400 and < 500 && error.Message.Contains("quota", StringComparison.OrdinalIgnoreCase);

    public static int CountRecipients(MimeKit.MimeMessage message) =>
        message.To.Mailboxes.Concat(message.Cc.Mailboxes).Concat(message.Bcc.Mailboxes)
            .Select(mailbox => mailbox.Address).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    private bool Enabled => configuration.GetValue<bool>("MailBudget:Enabled");
    private string ConnectionString => configuration.GetConnectionString("MailBudget")
        ?? throw new InvalidOperationException("Configure the shared MailBudget connection before enabling it.");
    private static string Domain(string sender) => new MailAddress(sender).Host.ToLowerInvariant();

    public async Task ReserveAsync(string sender, int recipients, bool account, CancellationToken ct = default)
    {
        if (!Enabled) return; // Explicit staged rollout; no application-database fallback.
        if (recipients < 1 || recipients > (account ? 250 : 200)) throw new ArgumentOutOfRangeException(nameof(recipients));
        string domain = Domain(sender);
        await using var db = new MySqlConnection(ConnectionString);
        await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, ct);
        await using (var create = Command(db, tx, "INSERT INTO shared_mail_domain(domain) VALUES(@domain) ON DUPLICATE KEY UPDATE domain=@domain", domain))
            await create.ExecuteNonQueryAsync(ct);
        DateTime now;
        DateTime? pause;
        await using (var gate = Command(db, tx, "SELECT UTC_TIMESTAMP(6),paused_until FROM shared_mail_domain WHERE domain=@domain FOR UPDATE", domain))
        await using (var reader = await gate.ExecuteReaderAsync(ct))
        {
            await reader.ReadAsync(ct);
            now = reader.GetDateTime(0);
            pause = reader.IsDBNull(1) ? null : reader.GetDateTime(1);
        }
        if (pause > now) throw new MailBudgetDeferredException(pause.Value);
        await using (var clean = Command(db, tx, "DELETE FROM shared_mail_attempt WHERE domain=@domain AND expires_at<=@now", domain))
        {
            clean.Parameters.AddWithValue("@now", now);
            await clean.ExecuteNonQueryAsync(ct);
        }
        // Read after acquiring the domain row lock: independent processes cannot overbook.
        await using (var usage = Command(db, tx, "SELECT COALESCE(SUM(recipients),0),MIN(expires_at) FROM shared_mail_attempt WHERE domain=@domain", domain))
        await using (var reader = await usage.ExecuteReaderAsync(ct))
        {
            await reader.ReadAsync(ct);
            int used = Convert.ToInt32(reader.GetValue(0));
            // Ordinary mail can consume only 200; account mail may use the remaining 50.
            if (used + recipients > (account ? 250 : 200))
                throw new MailBudgetDeferredException(reader.IsDBNull(1) ? now.AddHours(1) : reader.GetDateTime(1));
        }
        await using (var reserve = Command(db, tx, "INSERT INTO shared_mail_attempt(domain,recipients,expires_at) VALUES(@domain,@count,@expires)", domain))
        {
            reserve.Parameters.AddWithValue("@count", recipients);
            // Keep the reservation through the SMTP timeout plus a full rolling hour.
            // Failed/uncertain attempts also count; never refund after a possible submission.
            reserve.Parameters.AddWithValue("@expires", now.AddHours(1).AddMinutes(2));
            await reserve.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    public async Task PauseAsync(string sender, CancellationToken ct = default)
    {
        if (!Enabled) return;
        await using var db = new MySqlConnection(ConnectionString);
        await db.OpenAsync(ct);
        await using var cmd = Command(db, null, """
            INSERT INTO shared_mail_domain(domain,paused_until) VALUES(@domain,UTC_TIMESTAMP(6)+INTERVAL 1 HOUR)
            ON DUPLICATE KEY UPDATE paused_until=GREATEST(COALESCE(paused_until,UTC_TIMESTAMP(6)),UTC_TIMESTAMP(6)+INTERVAL 1 HOUR)
            """, Domain(sender));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static MySqlCommand Command(MySqlConnection db, MySqlTransaction? tx, string sql, string domain)
    {
        var cmd = new MySqlCommand(sql, db, tx);
        cmd.Parameters.AddWithValue("@domain", domain);
        return cmd;
    }
}
