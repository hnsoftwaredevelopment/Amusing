extern alias beheer;

using Amusing.Mijn.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using TariffService = beheer::Amusing.Services.FestivalTariffService;

namespace Amusing.Mijn.Tests;

public partial class LoginTests
{
    [DatabaseFact]
    public async Task EditietarievenRespecterenRechtenHistorieEnGelijktijdigeWijzigingen()
    {
        await ReadyChoir();
        await Execute("""
            INSERT INTO ah_beheer(user_id,username,role,PasswordHash) VALUES(42,'tariefbeheer','algemeen',@hash);
            INSERT INTO ah_festivals(festival_id,festivaldatum,start_inschrijving,eind_inschrijving,btw_percentage)
            VALUES(2025,'2025-06-07','2024-09-15','2025-03-31',9);
            INSERT INTO ah_festival_deelnemerstarieven VALUES(2025,1,55),(2025,21,80);
            """, originalHash);
        var users = new beheer::Amusing.Helpers.UserContextHelper(new AvailabilityAuth(), new HttpContextAccessor());
        var tariffs = new TariffService(source, users, new FestivalTariffTestClock());
        var original = Assert.IsType<beheer::Amusing.Services.FestivalTariff>(await tariffs.ReadAsync(2027));
        Assert.False(original.CanEdit);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => tariffs.SaveAsync(original, 21m, [new(1, 100m)]));

        await Execute("UPDATE ah_beheer SET role='penningmeester' WHERE user_id=42");
        original = (await tariffs.ReadAsync(2027))!;
        var history = (await tariffs.ReadAsync(2025))!;
        Assert.True(original.CanEdit);
        Assert.False(history.CanEdit);
        Assert.NotNull(await tariffs.SaveAsync(history, 21m, [new(1, 100m)]));
        Assert.NotNull(await tariffs.SaveAsync(original, 21m, [new(2, 100m)]));
        Assert.Null(await tariffs.SaveAsync(original, 21m, [new(1, 95m), new(21, 120m)]));
        Assert.NotNull(await tariffs.SaveAsync(original, 9m, [new(1, 1m)]));
        var stored = (await tariffs.ReadAsync(2027))!;
        Assert.Equal(21m, stored.Vat);
        Assert.Equal([95m,120m], stored.Tiers.Select(tier => tier.Amount));
        Assert.Equal(9m, (await tariffs.ReadAsync(2025))!.Vat);
        Assert.Equal([55m,80m], (await tariffs.ReadAsync(2025))!.Tiers.Select(tier => tier.Amount));

        await using var audit = source.CreateCommand("""
            SELECT COUNT(*) FROM mijn_audit_log WHERE action='FestivalTariffsUpdated' AND festival_id=2027
              AND actor_type='beheer' AND actor_id=42 AND changed_fields='BtwPercentage,Deelnemersstaffels'
            """);
        Assert.Equal(1, Convert.ToInt32(await audit.ExecuteScalarAsync()));

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = Environment.GetEnvironmentVariable("MIJN_TEST_CONNECTION")
        }).Build();
        var data = new beheer::Amusing.Services.GenericDataService(config);
        var mijn = new ChoirEnrollments(source, new FixedFestivalClock());
        var enrollment = ValidEnrollment();
        enrollment.Headcount = 21;
        Assert.Equal(EnrollmentResult.Saved, await mijn.RegisterAsync(42, 1, enrollment, default));
        var view = (await mijn.ViewAsync(42, 1, default))!;
        var invoice = await new beheer::Amusing.Services.ParticipationInvoiceData(data).LoadAsync(1, 2027);
        Assert.Equal(120m, invoice.Amount.DeelnemersInclBtw);
        Assert.Equal(21m, invoice.Amount.BtwPercentage);
        Assert.Equal(invoice.Amount.TotaalInclBtw, view.ParticipationAmount!.TotaalInclBtw);

        await Execute("SET FOREIGN_KEY_CHECKS=0; ALTER TABLE ah_festivals MODIFY festival_id INT UNSIGNED NOT NULL AUTO_INCREMENT; SET FOREIGN_KEY_CHECKS=1");
        var festivals = new beheer::Amusing.Services.FestivalService(data);
        var copiedId = await festivals.InsertNewFestivalAsync(new(2028, 6, 3), new(2027, 9, 15), new(2028, 3, 31));
        var copied = (await tariffs.ReadAsync(copiedId))!;
        Assert.Equal(stored.Vat, copied.Vat);
        Assert.Equal(stored.Tiers.ToArray(), copied.Tiers.ToArray());
        Assert.Null(await tariffs.SaveAsync(copied, 9m, [new(1, 12m)]));
        Assert.Equal(21m, (await tariffs.ReadAsync(2027))!.Vat);


    }

    private sealed class FestivalTariffTestClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
    }
}
