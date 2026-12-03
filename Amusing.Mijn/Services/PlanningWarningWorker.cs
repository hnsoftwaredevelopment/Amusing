using System.Net.Mail;
using System.Text.Json;
using Amusing.Services;
using MySqlConnector;

namespace Amusing.Mijn.Services;

public sealed class PlanningWarningWorker(MySqlDataSource source, IConfiguration configuration,
    ILogger<PlanningWarningWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue<bool>("PlanningWarnings:Enabled") ||
            !configuration.GetValue<bool>("EnrollmentMail:Enabled")) return;

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        do
        {
            try
            {
                for (var processed = 0; processed < 20 && await QueueNextAsync(stoppingToken); processed++) { }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Planningswaarschuwingen konden niet worden klaargezet ({ErrorType}).", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<bool> QueueNextAsync(CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        ulong id;
        uint festival, group;
        HashSet<string> eventNames;
        await using (var select = Command("""
            SELECT id,festival_id,zanggroep_id,namen FROM mijn_planningswaarschuwing_event
            WHERE verwerkt_op IS NULL ORDER BY id LIMIT 1 FOR UPDATE SKIP LOCKED
            """))
        await using (var reader = await select.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct)) return false;
            id = reader.GetUInt64(0);
            festival = reader.GetUInt32(1);
            group = reader.GetUInt32(2);
            var capturedNames = JsonSerializer.Deserialize<string[]>(reader.GetString(3)) ?? [];
            eventNames = new(capturedNames.Select(PlanningWarnings.NormalizeName), StringComparer.OrdinalIgnoreCase);
        }

        var participants = new List<Participant>();
        await using (var select = Command("""
            SELECT i.zanggroep_id,r.persoon_id,COALESCE(g.naam,''),r.rol,
                CONCAT_WS(' ',NULLIF(TRIM(p.voornaam),''),NULLIF(TRIM(p.tussenvoegsel),''),NULLIF(TRIM(p.achternaam),'')),
                COALESCE(p.email,''),COALESCE(v.taal,'nl')
            FROM ah_inschrijvingen i JOIN ah_festivals f USING(festival_id)
            JOIN ah_zanggroepen g ON g.zanggroep_id=i.zanggroep_id AND g.actief=1
            JOIN ah_personen_rollen r ON r.zanggroep_id=i.zanggroep_id
            JOIN ah_personen p ON p.persoon_id=r.persoon_id AND p.actief=1
            LEFT JOIN mijn_taalvoorkeur v ON v.persoon_id=p.persoon_id
            WHERE i.festival_id=@festival AND f.festivaldatum>=CURRENT_DATE
              AND COALESCE(i.wachtlijst,0)=0
              AND (i.afgehaakt IS NULL OR CAST(i.afgehaakt AS CHAR) LIKE '0000-%')
              AND r.rol IN ('dirigent','muzikant','contactpersoon1')
            ORDER BY r.persoon_id,r.rol
            """))
        {
            select.Parameters.AddWithValue("@festival", festival);
            await using var reader = await select.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                participants.Add(new(reader.GetUInt32(0), reader.GetUInt32(1), reader.GetString(2),
                    reader.GetString(3), PlanningWarnings.NormalizeName(reader.GetString(4)), reader.GetString(5), reader.GetString(6)));
        }

        var warnings = PlanningWarnings.Find(participants.Select(p => new PlanningWarningRole(p.Group, p.Name, p.Role)), group)
            .Where(eventNames.Contains).ToArray();
        var target = participants.Where(p => p.Group == group).ToArray();
        if (warnings.Length > 0)
        {
            var recipients = new Dictionary<string, Participant>(StringComparer.OrdinalIgnoreCase);
            foreach (var warning in warnings)
            {
                var participant = target.FirstOrDefault(p => p.Role is "dirigent" or "muzikant" &&
                    StringComparer.OrdinalIgnoreCase.Equals(p.Name, warning) && MailAddress.TryCreate(p.Email, out _));
                AddRecipient(participant);
            }

            var contact = target.FirstOrDefault(p => p.Role == "contactpersoon1" && MailAddress.TryCreate(p.Email, out _));
            if (contact is not null)
            {
                var samePerson = recipients.FirstOrDefault(entry =>
                    StringComparer.OrdinalIgnoreCase.Equals(entry.Value.Name, contact.Name));
                if (samePerson.Key is not null) recipients.Remove(samePerson.Key);
                var contactAddress = new MailAddress(contact.Email).Address;
                recipients[contactAddress] = contact;
            }

            foreach (var (address, recipient) in recipients)
            {
                var (subject, body) = PlanningWarningText.Render(recipient.Language, recipient.Choir, recipient.Role == "contactpersoon1" ? warnings : []);
                await using var enqueue = Command("""
                    INSERT INTO mijn_inschrijfmail
                      (festival_id,zanggroep_id,soort,ontvanger,onderwerp,bericht,volgende_poging,ontvanger_rol,gebeurtenis_id)
                    VALUES (@festival,@group,'planning',@email,@subject,@body,UTC_TIMESTAMP(6),@role,@id)
                    """);
                enqueue.Parameters.AddWithValue("@festival", festival);
                enqueue.Parameters.AddWithValue("@group", group);
                enqueue.Parameters.AddWithValue("@email", address);
                enqueue.Parameters.AddWithValue("@subject", subject);
                enqueue.Parameters.AddWithValue("@body", body);
                enqueue.Parameters.AddWithValue("@role", recipient.Role);
                enqueue.Parameters.AddWithValue("@id", id);
                await enqueue.ExecuteNonQueryAsync(ct);
            }

            void AddRecipient(Participant? participant)
            {
                if (participant is not null && MailAddress.TryCreate(participant.Email, out var address))
                    recipients.TryAdd(address.Address, participant);
            }
        }

        await using var complete = Command("UPDATE mijn_planningswaarschuwing_event SET verwerkt_op=UTC_TIMESTAMP(6) WHERE id=@id");
        complete.Parameters.AddWithValue("@id", id);
        await complete.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return true;

        MySqlCommand Command(string sql) => new(sql, connection, tx);
    }

    private sealed record Participant(uint Group, uint Person, string Choir, string Role, string Name, string Email, string Language);
}
