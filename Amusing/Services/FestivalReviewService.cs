using Amusing.Helpers;
using Amusing.Shared;

namespace Amusing.Services;

public sealed record FestivalReview(uint FestivalId, FestivalReviewSettings Settings, bool CanEdit);

public sealed class FestivalReviewService(GenericDataService data, UserContextHelper users)
{
    public async Task<FestivalReview?> ReadAsync(uint festivalId)
    {
        var parameters = new Dictionary<string, object> { ["@festival"] = festivalId, ["@actor"] = await users.GetUserIdAsync() };
        var results = await data.ExecuteQueryAsync("""
            SELECT f.beoordeling_beschikbaar, f.beoordelingsvraag_nl, f.beoordelingsvraag_de, f.beoordelingsvraag_en,
                   FIND_IN_SET('admin', b.role)>0
            FROM ah_festivals f
            JOIN ah_beheer b ON b.user_id=@actor
            WHERE f.festival_id=@festival
            """, reader => new FestivalReview(festivalId,
                new(reader.GetBoolean(0), reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3)),
                reader.GetBoolean(4)), parameters);
        return results.SingleOrDefault();
    }

    public async Task<string?> SaveAsync(FestivalReview original, FestivalReviewSettings settings)
    {
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        settings = new(settings.Enabled, Clean(settings.Dutch), Clean(settings.German), Clean(settings.English));
        if (new[] { settings.Dutch, settings.German, settings.English }
            .Any(text => text is not null && (text.Length > FestivalReviewSettings.MaxQuestionLength || text.Any(char.IsControl))))
            return $"Gebruik per taal één regel van maximaal {FestivalReviewSettings.MaxQuestionLength} tekens.";

        var current = await ReadAsync(original.FestivalId);
        if (current is not { CanEdit: true })
            return "Je hebt geen rechten om de beoordelingsinstelling van deze editie te wijzigen.";
        if (current.Settings != original.Settings)
            return "De instellingen zijn inmiddels gewijzigd. Open de editie opnieuw voordat je opslaat.";
        if (current.Settings == settings)
            return null;

        var parameters = new Dictionary<string, object>
        {
            ["@festival"] = original.FestivalId, ["@actor"] = await users.GetUserIdAsync(),
            ["@enabled"] = settings.Enabled,
            ["@nl"] = (object?)settings.Dutch ?? DBNull.Value,
            ["@de"] = (object?)settings.German ?? DBNull.Value,
            ["@en"] = (object?)settings.English ?? DBNull.Value,
            ["@oldEnabled"] = original.Settings.Enabled,
            ["@oldNl"] = (object?)original.Settings.Dutch ?? DBNull.Value,
            ["@oldDe"] = (object?)original.Settings.German ?? DBNull.Value,
            ["@oldEn"] = (object?)original.Settings.English ?? DBNull.Value
        };
        var changed = await data.ExecuteNonQueryAsync("""
            UPDATE ah_festivals f
            JOIN ah_beheer b ON b.user_id=@actor AND FIND_IN_SET('admin', b.role)>0
            SET f.beoordeling_beschikbaar=@enabled, f.beoordelingsvraag_nl=@nl,
                f.beoordelingsvraag_de=@de, f.beoordelingsvraag_en=@en
            WHERE f.festival_id=@festival AND f.beoordeling_beschikbaar=@oldEnabled
              AND BINARY f.beoordelingsvraag_nl <=> BINARY @oldNl
              AND BINARY f.beoordelingsvraag_de <=> BINARY @oldDe
              AND BINARY f.beoordelingsvraag_en <=> BINARY @oldEn
            """, parameters);
        return changed == 1 ? null : "Opslaan is niet gelukt. De instellingen of je rechten zijn gewijzigd. Open de editie opnieuw.";
    }
}
