using Amusing.Services;
using Microsoft.Extensions.Configuration;
using MySqlConnector;
using Xunit;

namespace Beheer.Tests;

public sealed class DashboardDatabaseFactAttribute : FactAttribute
{
    public DashboardDatabaseFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BEHEER_DASHBOARD_TEST_CONNECTION")))
            Skip = "Set BEHEER_DASHBOARD_TEST_CONNECTION to an isolated beheer_test_ database.";
    }
}

public sealed class DashboardRegistrationCountTests
{
    [DashboardDatabaseFact]
    public async Task WithdrawalsAreCountedSeparatelyInAllDashboardTables()
    {
        var connectionString = Environment.GetEnvironmentVariable("BEHEER_DASHBOARD_TEST_CONNECTION")!;
        var options = new MySqlConnectionStringBuilder(connectionString);
        Assert.StartsWith("beheer_test_", options.Database, StringComparison.Ordinal);

        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new MySqlCommand("""
            CREATE TABLE ah_genres(genre_id INT PRIMARY KEY, nl VARCHAR(20));
            CREATE TABLE ah_landen(code VARCHAR(2) CHARACTER SET utf8mb3, naam VARCHAR(20));
            CREATE TABLE ah_zanggroepen(zanggroep_id INT PRIMARY KEY, genre_id INT, land VARCHAR(2) CHARACTER SET utf8mb3);
            CREATE TABLE ah_inschrijvingen(festival_id INT, zanggroep_id INT, podiumsoort VARCHAR(10), wachtlijst INT,
                betaald VARCHAR(10), afgehaakt VARCHAR(10));
            INSERT INTO ah_genres VALUES(1,'Pop');
            INSERT INTO ah_landen VALUES('NL','Nederland');
            INSERT INTO ah_zanggroepen VALUES(1,1,'NL'),(2,1,'NL'),(3,1,'NL');
            INSERT INTO ah_inschrijvingen VALUES
                (1,1,'A',1,'2026-04-04',NULL),
                (1,2,'A',1,'2026-04-04','2026-04-05'),
                (1,3,'A',0,'0000-00-00','0000-00-00'),
                (2,1,'A',0,NULL,'2026-04-05');
            """, connection);
        await command.ExecuteNonQueryAsync();

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = connectionString
        }).Build();
        var service = new DashboardService(new GenericDataService(config));

        var total = Assert.Single(await service.GetDashboardStatisticsTotalsAsync(1));
        var genre = Assert.Single(await service.GetDashboardStatisticsGenreAsync(1));
        var country = Assert.Single(await service.GetDashboardStatisticsCountryAsync(1));
        var stage = Assert.Single(await service.GetDashboardStatisticsStageAsync(1));
        foreach (var counts in new[]
        {
            (total.Total, total.InQueue, total.Paid, total.DroppedOut),
            (genre.Total, genre.InQueue, genre.Paid, genre.DroppedOut),
            (country.Total, country.InQueue, country.Paid, country.DroppedOut),
            (stage.Total, stage.InQueue, stage.Paid, stage.DroppedOut),
        })
            Assert.Equal((2, 1, 1, 1), counts);

        var withdrawalsOnly = Assert.Single(await service.GetDashboardStatisticsTotalsAsync(2));
        Assert.Equal((0, 0, 0, 1), (withdrawalsOnly.Total, withdrawalsOnly.InQueue, withdrawalsOnly.Paid, withdrawalsOnly.DroppedOut));
        var empty = Assert.Single(await service.GetDashboardStatisticsTotalsAsync(3));
        Assert.Equal((0, 0, 0, 0), (empty.Total, empty.InQueue, empty.Paid, empty.DroppedOut));
    }
}
