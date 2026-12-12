using Amusing.Helpers;
using MySqlConnector;

namespace Amusing.Services;

public sealed record FestivalTariffTier(int FromParticipants, decimal Amount);
public sealed record FestivalTariff(uint FestivalId, DateOnly Date, decimal? Vat, IReadOnlyList<FestivalTariffTier> Tiers, bool CanEdit);

public sealed class FestivalTariffService(IConfiguration config, UserContextHelper users, TimeProvider? clock = null)
{
    private static readonly TimeZoneInfo FestivalZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");

    public async Task<FestivalTariff?> ReadAsync(uint festivalId)
    {
        await using var connection = new MySqlConnection(config.GetConnectionString("DefaultConnection"));
        await connection.OpenAsync();
        var (_, canEdit) = await ReadPermissionAsync(connection, null);
        return await ReadAsync(connection, null, festivalId, canEdit);
    }

    public async Task<string?> SaveAsync(FestivalTariff original, decimal vat, IReadOnlyList<FestivalTariffTier> tiers)
    {
        var ordered = tiers.OrderBy(tier => tier.FromParticipants).ToArray();
        if (Validate(vat, ordered) is { } error)
            return error;

        await using var connection = new MySqlConnection(config.GetConnectionString("DefaultConnection"));
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var (actor, canEdit) = await ReadPermissionAsync(connection, transaction);
        if (!canEdit)
            throw new UnauthorizedAccessException();

        var current = await ReadAsync(connection, transaction, original.FestivalId, canEdit);
        if (current is null)
            return "De festivaleditie bestaat niet meer.";
        if (!current.CanEdit)
            return "De tarieven van een afgelopen editie kunnen niet worden gewijzigd.";
        if (original.Date != current.Date || original.Vat != current.Vat || !original.Tiers.SequenceEqual(current.Tiers))
            return "De tarieven zijn inmiddels gewijzigd. Open de editie opnieuw voordat je opslaat.";
        if (current.Vat == vat && ordered.SequenceEqual(current.Tiers))
            return null;

        await using var command = new MySqlCommand("""
            UPDATE ah_festivals SET btw_percentage=@vat WHERE festival_id=@festival;
            DELETE FROM ah_festival_deelnemerstarieven WHERE festival_id=@festival;
            """, connection, transaction);
        command.Parameters.AddWithValue("@festival", original.FestivalId);
        command.Parameters.AddWithValue("@vat", vat);
        await command.ExecuteNonQueryAsync();

        command.CommandText = """
            INSERT INTO ah_festival_deelnemerstarieven (festival_id,vanaf_deelnemers,bedrag_incl_btw)
            VALUES(@festival,@participants,@amount)
            """;
        var participants = command.Parameters.Add("@participants", MySqlDbType.Int32);
        var amount = command.Parameters.Add("@amount", MySqlDbType.Decimal);
        foreach (var tier in ordered)
        {
            participants.Value = tier.FromParticipants;
            amount.Value = tier.Amount;
            await command.ExecuteNonQueryAsync();
        }

        command.CommandText = """
            INSERT INTO mijn_audit_log(occurred_at,actor_type,actor_id,action,festival_id,changed_fields)
            VALUES(UTC_TIMESTAMP(6),'beheer',@actor,'FestivalTariffsUpdated',@festival,@fields)
            """;
        command.Parameters.AddWithValue("@actor", actor);
        var fields = new List<string>();
        if (current.Vat != vat)
            fields.Add("BtwPercentage");
        if (!ordered.SequenceEqual(current.Tiers))
            fields.Add("Deelnemersstaffels");
        command.Parameters.AddWithValue("@fields", string.Join(",", fields));
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        return null;
    }

    public static string? Validate(decimal vat, IReadOnlyList<FestivalTariffTier> tiers)
    {
        if (vat < 0 || vat > 100 || decimal.Round(vat, 2) != vat)
            return "Vul een btw-percentage tussen 0 en 100 in, met maximaal twee decimalen.";
        if (!tiers.Any(tier => tier.FromParticipants == 1) || tiers.Any(tier => tier.FromParticipants < 1))
            return "De eerste staffel moet bij één deelnemer beginnen.";
        if (tiers.Select(tier => tier.FromParticipants).Distinct().Count() != tiers.Count)
            return "Een beginaantal mag maar één keer voorkomen.";
        if (tiers.Any(tier => tier.Amount < 0 || tier.Amount > 99_999_999.99m || decimal.Round(tier.Amount, 2) != tier.Amount))
            return "Vul geldige bedragen inclusief btw in, met maximaal twee decimalen.";
        return null;
    }

    private async Task<(int Actor, bool CanEdit)> ReadPermissionAsync(MySqlConnection connection, MySqlTransaction? transaction)
    {
        var actor = await users.GetUserIdAsync();
        if (actor <= 0)
            throw new UnauthorizedAccessException();

        await using var command = new MySqlCommand(
            "SELECT role FROM ah_beheer WHERE user_id=@actor" + (transaction is null ? "" : " FOR UPDATE"),
            connection, transaction);
        command.Parameters.AddWithValue("@actor", actor);
        var roles = await command.ExecuteScalarAsync() as string;
        if (string.IsNullOrWhiteSpace(roles))
            throw new UnauthorizedAccessException();
        return (actor, roles.Split(',').Any(RegistrationEditService.MayEditPayments));
    }

    private async Task<FestivalTariff?> ReadAsync(MySqlConnection connection, MySqlTransaction? transaction, uint festivalId, bool canEdit)
    {
        await using var command = new MySqlCommand("""
            SELECT f.festivaldatum, f.btw_percentage, t.vanaf_deelnemers, t.bedrag_incl_btw
            FROM ah_festivals f
            LEFT JOIN ah_festival_deelnemerstarieven t ON t.festival_id=f.festival_id
            WHERE f.festival_id=@festival
            ORDER BY t.vanaf_deelnemers
            """ + (transaction is null ? "" : " FOR UPDATE"), connection, transaction);
        command.Parameters.AddWithValue("@festival", festivalId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return null;

        var date = DateOnly.FromDateTime(reader.GetDateTime(0));
        decimal? vat = reader.IsDBNull(1) ? null : reader.GetDecimal(1);
        var tiers = new List<FestivalTariffTier>();
        do
        {
            if (!reader.IsDBNull(2))
                tiers.Add(new(reader.GetInt32(2), reader.GetDecimal(3)));
        } while (await reader.ReadAsync());

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime((clock ?? TimeProvider.System).GetUtcNow(), FestivalZone).DateTime);
        return new(festivalId, date, vat, tiers, canEdit && date >= today);
    }
}
