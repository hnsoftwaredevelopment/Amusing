using Amusing.Helpers;
using Amusing.Shared;
using MySqlConnector;

namespace Amusing.Services;

public sealed record FestivalReview(uint FestivalId, FestivalReviewSettings Settings, bool CanEdit);

public sealed class FestivalReviewService(IConfiguration configuration, UserContextHelper users)
{
    private MySqlConnection Connection() => new(configuration.GetConnectionString("DefaultConnection"));

    public async Task<FestivalReview?> ReadAsync(uint festivalId)
    {
        var actor = await users.GetUserIdAsync();
        if (actor <= 0)
            return null;

        await using var connection = Connection();
        await connection.OpenAsync();
        var actions = await BeheerActionAuthorization.ReadAsync(connection, null, actor);
        await using var command = new MySqlCommand("""
            SELECT f.beoordeling_beschikbaar, f.beoordelingsvraag_nl, f.beoordelingsvraag_de, f.beoordelingsvraag_en
            FROM ah_festivals f JOIN ah_beheer b ON b.user_id=@actor
            WHERE f.festival_id=@festival
            """, connection);
        command.Parameters.AddWithValue("@actor", actor);
        command.Parameters.AddWithValue("@festival", festivalId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return null;
        return new(festivalId, new(reader.GetBoolean(0), Text(1), Text(2), Text(3)),
            actions.Contains(BeheerActionAuthorization.Review));

        string? Text(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    public async Task<string?> SaveAsync(FestivalReview original, FestivalReviewSettings settings)
    {
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        settings = new(settings.Enabled, Clean(settings.Dutch), Clean(settings.German), Clean(settings.English));
        if (new[] { settings.Dutch, settings.German, settings.English }
            .Any(text => text is not null && (text.Length > FestivalReviewSettings.MaxQuestionLength || text.Any(char.IsControl))))
            return $"Gebruik per taal één regel van maximaal {FestivalReviewSettings.MaxQuestionLength} tekens.";

        await using var connection = Connection();
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var actions = await BeheerActionAuthorization.ReadAsync(connection, transaction, await users.GetUserIdAsync());
        if (!actions.Contains(BeheerActionAuthorization.Review))
            return "Je hebt geen rechten om de beoordelingsinstelling van deze editie te wijzigen.";
        if (original.Settings == settings)
            return null;

        await using var command = new MySqlCommand("""
            UPDATE ah_festivals f
            SET f.beoordeling_beschikbaar=@enabled, f.beoordelingsvraag_nl=@nl,
                f.beoordelingsvraag_de=@de, f.beoordelingsvraag_en=@en
            WHERE f.festival_id=@festival AND f.beoordeling_beschikbaar=@oldEnabled
              AND BINARY f.beoordelingsvraag_nl <=> BINARY @oldNl
              AND BINARY f.beoordelingsvraag_de <=> BINARY @oldDe
              AND BINARY f.beoordelingsvraag_en <=> BINARY @oldEn
            """, connection, transaction);
        command.Parameters.AddWithValue("@festival", original.FestivalId);
        command.Parameters.AddWithValue("@enabled", settings.Enabled);
        command.Parameters.AddWithValue("@nl", (object?)settings.Dutch ?? DBNull.Value);
        command.Parameters.AddWithValue("@de", (object?)settings.German ?? DBNull.Value);
        command.Parameters.AddWithValue("@en", (object?)settings.English ?? DBNull.Value);
        command.Parameters.AddWithValue("@oldEnabled", original.Settings.Enabled);
        command.Parameters.AddWithValue("@oldNl", (object?)original.Settings.Dutch ?? DBNull.Value);
        command.Parameters.AddWithValue("@oldDe", (object?)original.Settings.German ?? DBNull.Value);
        command.Parameters.AddWithValue("@oldEn", (object?)original.Settings.English ?? DBNull.Value);
        if (await command.ExecuteNonQueryAsync() != 1)
            return "De instellingen zijn inmiddels gewijzigd. Open de editie opnieuw voordat je opslaat.";
        await transaction.CommitAsync();
        return null;
    }
}
