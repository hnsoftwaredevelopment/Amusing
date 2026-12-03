using Amusing.Mijn.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;

namespace Amusing.Mijn.Tests;

public sealed class PlanningWarningIntegrationTests
{
    [PlanningWarningDatabaseFact]
    public async Task WaitlistPromotionAndNewChoirLinkEachQueueOneWarningPerRecipient()
    {
        var settings = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable("MIJN_PLANNING_WARNING_TEST_CONNECTION"));
        Assert.Equal("127.0.0.1", settings.Server);
        Assert.StartsWith("mijn_test_kan115_", settings.Database);
        await using var source = new MySqlDataSource(settings.ConnectionString);
        var worker = new PlanningWarningWorker(source, new ConfigurationBuilder().Build(), NullLogger<PlanningWarningWorker>.Instance);

        Assert.True(await worker.QueueNextAsync(default));
        Assert.False(await worker.QueueNextAsync(default));
        Assert.Equal(new[] { "3:contactpersoon1:koor@example.invalid", "3:muzikant:eva1@example.invalid" }, await Recipients());

        await using (var add = source.CreateCommand("""
            INSERT INTO ah_zanggroepen(zanggroep_id,naam,standplaats,beschrijving) VALUES (4,'Koor D','','');
            INSERT INTO ah_inschrijvingen(festival_id,zanggroep_id,ingeschreven,wachtlijst) VALUES (1,4,NOW(),0);
            INSERT INTO ah_personen_rollen(persoon_id,zanggroep_id,rol) VALUES (11,4,'dirigent'),(10,4,'muzikant');
            UPDATE ah_inschrijvingen SET aantal_deelnemers=25 WHERE zanggroep_id=4;
            """))
            await add.ExecuteNonQueryAsync();

        Assert.True(await worker.QueueNextAsync(default));
        Assert.False(await worker.QueueNextAsync(default));
        Assert.Equal(new[] { "3:contactpersoon1:koor@example.invalid", "3:muzikant:eva1@example.invalid",
            "4:muzikant:eva1@example.invalid" }, await Recipients());

        async Task<string[]> Recipients()
        {
            await using var select = source.CreateCommand("""
                SELECT CONCAT(zanggroep_id,':',ontvanger_rol,':',ontvanger)
                FROM mijn_inschrijfmail WHERE soort='planning'
                ORDER BY zanggroep_id,ontvanger_rol
                """);
            await using var read = await select.ExecuteReaderAsync();
            var values = new List<string>();
            while (await read.ReadAsync()) values.Add(read.GetString(0));
            return values.ToArray();
        }
    }

    private sealed class PlanningWarningDatabaseFactAttribute : FactAttribute
    {
        public PlanningWarningDatabaseFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MIJN_PLANNING_WARNING_TEST_CONNECTION")))
                Skip = "Use the isolated KAN-115 MariaDB fixture.";
        }
    }
}
