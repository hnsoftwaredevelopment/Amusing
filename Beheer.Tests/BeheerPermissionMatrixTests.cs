using System.Security.Claims;
using Amusing.Helpers;
using Amusing.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using MySqlConnector;
using Xunit;

namespace Beheer.Tests;

public sealed class PermissionDatabaseFactAttribute : FactAttribute
{
    public PermissionDatabaseFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BEHEER_PERMISSION_TEST_CONNECTION")))
            Skip = "Set BEHEER_PERMISSION_TEST_CONNECTION to an isolated beheer_test_ database.";
    }
}

public sealed class BeheerPermissionMatrixTests
{
    [PermissionDatabaseFact]
    public async Task PersistsAndAuditsOnlyChangesAndRejectsStaleOrUnauthorisedWrites()
    {
        var connectionString = Environment.GetEnvironmentVariable("BEHEER_PERMISSION_TEST_CONNECTION")!;
        var connectionOptions = new MySqlConnectionStringBuilder(connectionString);
        Assert.StartsWith("beheer_test_", connectionOptions.Database, StringComparison.Ordinal);

        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync();
        await using var schema = new MySqlCommand("""
            CREATE TABLE ah_beheer (
                user_id INT UNSIGNED PRIMARY KEY, role VARCHAR(50) NOT NULL,
                password VARCHAR(50) NOT NULL, PasswordHash VARCHAR(128) NULL);
            INSERT INTO ah_beheer VALUES (1,'admin','','fixture'), (2,'algemeen','','fixture');
            """, connection);
        await schema.ExecuteNonQueryAsync();
        await using var migration = new MySqlCommand(
            await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "003-beheerrechten.sql")), connection);
        await migration.ExecuteNonQueryAsync();
        await migration.ExecuteNonQueryAsync();

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = connectionString
        }).Build();
        BeheerPermissionMatrix For(int actor) => new(configuration,
            new UserContextHelper(new TestAuth(actor), new HttpContextAccessor()));
        var matrix = For(1);
        var cell = new BeheerPermissionCell("algemeen", "payment");
        var initial = await matrix.ReadAsync();
        Assert.Equal(0UL, initial.Revision);
        Assert.Empty(initial.Overrides);
        Assert.False(BeheerPermissionMatrix.Actions.Single(action => action.Key == "payment").DefaultAllowed(cell.Role));

        var values = new Dictionary<BeheerPermissionCell, PermissionOverride> { [cell] = PermissionOverride.Allow };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => For(2).ReadAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => For(2).SaveAsync(initial.Revision, values));
        Assert.True(await matrix.SaveAsync(initial.Revision, values));
        Assert.False(await matrix.SaveAsync(initial.Revision, values));

        var current = await matrix.ReadAsync();
        Assert.Equal(1UL, current.Revision);
        Assert.Equal(PermissionOverride.Allow, current.Overrides[cell]);
        Assert.True(await matrix.SaveAsync(current.Revision, values));
        Assert.True(await matrix.SaveAsync(current.Revision,
            new Dictionary<BeheerPermissionCell, PermissionOverride> { [cell] = PermissionOverride.Default }));
        Assert.Empty((await matrix.ReadAsync()).Overrides);

        await using var audit = new MySqlCommand("""
            SELECT actor_id, old_allowed, new_allowed FROM beheer_role_permission_audit ORDER BY revision
            """, connection);
        await using var reader = await audit.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(1U, reader.GetUInt32(0));
        Assert.True(reader.IsDBNull(1));
        Assert.True(reader.GetBoolean(2));
        Assert.True(await reader.ReadAsync());
        Assert.True(reader.GetBoolean(1));
        Assert.True(reader.IsDBNull(2));
        Assert.False(await reader.ReadAsync());
    }

    private sealed class TestAuth(int actor) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(
            new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, actor.ToString())], "fixture"))));
    }
}
