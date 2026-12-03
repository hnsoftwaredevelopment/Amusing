using Amusing.Mail;
using Microsoft.Extensions.Configuration;
using MySqlConnector;
using Xunit;

namespace Beheer.Tests;

public sealed class SharedMailBudgetTests
{
    [QueueDatabaseFact]
    public async Task IndependentApplicationsShareLimitAndReserveAccountCapacity()
    {
        var connection = Environment.GetEnvironmentVariable("BEHEER_MAIL_TEST_CONNECTION")!;
        Assert.StartsWith("mijn_test_", new MySqlConnectionStringBuilder(connection).Database);
        await using var db = new MySqlConnection(connection);
        await db.OpenAsync();
        await new MySqlCommand(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "001-shared-mail-budget.sql")), db).ExecuteNonQueryAsync();
        var config = new ConfigurationManager();
        config["MailBudget:Enabled"] = "true";
        config["ConnectionStrings:MailBudget"] = connection;
        var beheer = new SharedMailBudget(config);
        var mijn = new SharedMailBudget(config);
        var domain = Guid.NewGuid().ToString("N") + ".example.invalid";
        // Independent instances compete for the last ordinary slot.
        await beheer.ReserveAsync("bulk@" + domain, 199, false);
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
        {
            try { await new SharedMailBudget(config).ReserveAsync("sender@" + domain.ToUpperInvariant(), 1, false); return true; }
            catch (MailBudgetDeferredException) { return false; }
        }));
        Assert.Single(results, allowed => allowed);
        await mijn.ReserveAsync("account@" + domain, 50, true);
        await Assert.ThrowsAsync<MailBudgetDeferredException>(() => beheer.ReserveAsync("account@" + domain, 1, true));
        await mijn.ReserveAsync("account@other." + domain, 1, true);
        await using var expire = new MySqlCommand("UPDATE shared_mail_attempt SET expires_at=UTC_TIMESTAMP(6)-INTERVAL 1 SECOND WHERE domain=@domain", db);
        expire.Parameters.AddWithValue("@domain", domain);
        await expire.ExecuteNonQueryAsync();
        await beheer.ReserveAsync("bulk@" + domain, 1, false);
        await mijn.PauseAsync("account@" + domain);
        await Assert.ThrowsAsync<MailBudgetDeferredException>(() => beheer.ReserveAsync("bulk@" + domain, 1, false));
        await Assert.ThrowsAsync<MailBudgetDeferredException>(() => mijn.ReserveAsync("account@" + domain, 1, true));
    }

    [Fact]
    public async Task EnabledWithoutSharedConnectionFailsClosed()
    {
        var config = new ConfigurationManager();
        config["MailBudget:Enabled"] = "true";
        await Assert.ThrowsAsync<InvalidOperationException>(() => new SharedMailBudget(config).ReserveAsync("sender@example.invalid", 1, false));
    }
}
