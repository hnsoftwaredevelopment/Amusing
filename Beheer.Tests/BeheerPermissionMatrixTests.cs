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
            INSERT INTO ah_beheer VALUES (1,'admin','','fixture'), (2,'algemeen','','fixture'), (3,'pr','','fixture');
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

        var values = new Dictionary<BeheerPermissionCell, bool> { [cell] = true };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => For(2).ReadAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => For(2).SaveAsync(initial.Revision, values));
        Assert.True(await matrix.SaveAsync(initial.Revision, values));
        Assert.False(await matrix.SaveAsync(initial.Revision, values));

        var current = await matrix.ReadAsync();
        Assert.Equal(1UL, current.Revision);
        Assert.True(current.IsAllowed(cell));
        Assert.True(await matrix.SaveAsync(current.Revision, values));
        Assert.True(await matrix.SaveAsync(current.Revision,
            new Dictionary<BeheerPermissionCell, bool> { [cell] = false }));
        Assert.False((await matrix.ReadAsync()).Overrides[cell]);

        var actor = new UserContextHelper(new TestAuth(2), new HttpContextAccessor());
        var registration = new RegistrationEdit(10, 20, "Fixture", null, null, null, null, 1, 1, false, false, false);
        var registrationService = new RegistrationEditService(configuration, actor);
        Assert.False(await registrationService.CanManagePaymentsAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            registrationService.SaveAsync(registration, registration with { PaidAmount = 20 }, RegistrationEditAction.Payment));

        var restricted = new Dictionary<BeheerPermissionCell, bool>
        {
            [new("algemeen", BeheerActionAuthorization.Availability)] = false,
            [new("algemeen", BeheerActionAuthorization.PlanningExport)] = false,
            [new("algemeen", BeheerActionAuthorization.Waitlist)] = false,
        };
        Assert.True(await matrix.SaveAsync((await matrix.ReadAsync()).Revision, restricted));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            registrationService.SaveAsync(registration, registration with { From = TimeSpan.FromHours(12) }));
        Assert.True(await matrix.SaveAsync((await matrix.ReadAsync()).Revision,
            new Dictionary<BeheerPermissionCell, bool> { [new("algemeen", BeheerActionAuthorization.Registration)] = false }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => registrationService.SaveAsync(registration, registration));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new RegistrationAvailabilityService(configuration, actor)
            .SaveAsync(new(10, 20, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, false), TimeSpan.Zero, TimeSpan.Zero));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new RegistrationPlanningExportService(configuration, actor).ReadAsync(10));
        var principal = (await new TestAuth(2).GetAuthenticationStateAsync()).User;
        var waitlist = new WaitlistService(configuration);
        Assert.NotNull(await waitlist.ReturnToWaitlistAsync(principal, 10, 20));
        Assert.NotNull((await waitlist.PlaceAsync(principal, 10, [20], null)).Error);

        var prUser = new UserContextHelper(new TestAuth(3), new HttpContextAccessor());
        var prRegistration = new RegistrationEditService(configuration, prUser);
        Assert.True(await prRegistration.CanAsync(BeheerActionAuthorization.Registration));
        Assert.False(await prRegistration.CanManagePaymentsAsync());
        Assert.False(await prRegistration.CanAsync(BeheerActionAuthorization.Availability));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            prRegistration.SaveAsync(registration, registration with { From = TimeSpan.FromHours(12) }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            prRegistration.SaveAsync(registration, registration, RegistrationEditAction.Confirmation));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            prRegistration.SaveAsync(registration, registration, RegistrationEditAction.Cancellation));
        var registrations = new RegistrationService(new GenericDataService(configuration), configuration, prUser);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => registrations.AddRegistrationAsync(10, 20, 10, "A"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => registrations.RegisterGroupForCurrentFestivalAsync(20, 10));

        await using var audit = new MySqlCommand("""
            SELECT actor_id, old_allowed, new_allowed FROM beheer_role_permission_audit WHERE action_key='payment' ORDER BY revision
            """, connection);
        await using var reader = await audit.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(1U, reader.GetUInt32(0));
        Assert.False(reader.GetBoolean(1));
        Assert.True(reader.GetBoolean(2));
        Assert.True(await reader.ReadAsync());
        Assert.True(reader.GetBoolean(1));
        Assert.False(reader.GetBoolean(2));
        Assert.False(await reader.ReadAsync());
    }

    private sealed class TestAuth(int actor) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(
            new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, actor.ToString())], "fixture"))));
    }
}
