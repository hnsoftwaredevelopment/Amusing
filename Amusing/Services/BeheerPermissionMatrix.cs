using Amusing.Helpers;
using MySqlConnector;

namespace Amusing.Services;

public enum PermissionOverride { Default, Allow, Deny }

public sealed record BeheerRole(string Key, string Label);
public sealed record BeheerPermission(string Key, string Label, string Description, Func<string, bool> DefaultAllowed);
public sealed record BeheerPermissionCell(string Role, string Action);
public sealed record BeheerPermissionSnapshot(ulong Revision, IReadOnlyDictionary<BeheerPermissionCell, PermissionOverride> Overrides);

public sealed class BeheerPermissionMatrix(IConfiguration configuration, UserContextHelper users)
{
    public static IReadOnlyList<BeheerRole> Roles { get; } = Array.AsReadOnly<BeheerRole>(
    [
        new("admin", "Administrator"),
        new("penningmeester", "Penningmeester"),
        new("contactpersoon", "Contactpersoon"),
        new("vrijwilligers", "Vrijwilligers"),
        new("pr", "PR"),
        new("algemeen", "Algemeen")
    ]);

    // Defaults describe one role at a time. KAN-260 applies the existing
    // action-specific rule when an account has a combination of roles.
    public static IReadOnlyList<BeheerPermission> Actions { get; } = Array.AsReadOnly<BeheerPermission>(
    [
        new("payment", "Betalingen wijzigen", "Betaaldatum en betaald bedrag aanpassen.", RegistrationEditService.MayEditPayments),
        new("festival-tariff", "Tarieven wijzigen", "Deelnemersstaffels en btw per editie aanpassen.", RegistrationEditService.MayEditPayments),
        new("festival-review", "Beoordeling instellen", "Beoordeling of competitie per editie instellen.", role => role == "admin"),
        new("registration", "Inschrijvingen wijzigen", "Details, bevestiging en afhaakdatum aanpassen.", _ => true),
        new("availability", "Beschikbaarheid wijzigen", "Beschikbaarheid voor optredens aanpassen.", _ => true),
        new("planning-export", "Planning exporteren", "De gegevens voor de planning exporteren.", _ => true),
        new("waitlist-placement", "Wachtlijst plaatsen", "Een koor vanaf de wachtlijst plaatsen.", _ => true)
    ]);

    public async Task<BeheerPermissionSnapshot> ReadAsync()
    {
        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await AuthorizeAsync(connection, transaction, lockActor: false);
        var snapshot = await ReadSnapshotAsync(connection, transaction, lockRevision: false);
        await transaction.CommitAsync();
        return snapshot;
    }

    public async Task<bool> SaveAsync(ulong revision, IReadOnlyDictionary<BeheerPermissionCell, PermissionOverride> values)
    {
        if (values.Any(entry => !Roles.Any(role => role.Key == entry.Key.Role)
            || !Actions.Any(action => action.Key == entry.Key.Action) || !Enum.IsDefined(entry.Value)))
            throw new ArgumentException("Onbekende rol, actie of instelling.", nameof(values));

        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var actor = await AuthorizeAsync(connection, transaction, lockActor: true);
        var current = await ReadSnapshotAsync(connection, transaction, lockRevision: true);
        if (current.Revision != revision)
            return false;

        var changes = values.Where(entry => current.Overrides.GetValueOrDefault(entry.Key) != entry.Value).ToArray();
        if (changes.Length == 0)
            return true;

        var next = checked(revision + 1);
        foreach (var (cell, value) in changes)
        {
            await using var write = new MySqlCommand(value == PermissionOverride.Default
                ? "DELETE FROM beheer_role_permission WHERE role_key=@role AND action_key=@action"
                : """
                  INSERT INTO beheer_role_permission(role_key, action_key, allowed) VALUES(@role, @action, @new)
                  ON DUPLICATE KEY UPDATE allowed=VALUES(allowed)
                  """, connection, transaction);
            write.Parameters.AddWithValue("@role", cell.Role);
            write.Parameters.AddWithValue("@action", cell.Action);
            write.Parameters.AddWithValue("@new", ToDatabase(value));
            await write.ExecuteNonQueryAsync();

            await using var audit = new MySqlCommand("""
                INSERT INTO beheer_role_permission_audit
                    (actor_id, changed_at, revision, role_key, action_key, old_allowed, new_allowed)
                VALUES (@actor, UTC_TIMESTAMP(6), @revision, @role, @action, @old, @new)
                """, connection, transaction);
            audit.Parameters.AddWithValue("@actor", actor);
            audit.Parameters.AddWithValue("@revision", next);
            audit.Parameters.AddWithValue("@role", cell.Role);
            audit.Parameters.AddWithValue("@action", cell.Action);
            audit.Parameters.AddWithValue("@old", ToDatabase(current.Overrides.GetValueOrDefault(cell)));
            audit.Parameters.AddWithValue("@new", ToDatabase(value));
            await audit.ExecuteNonQueryAsync();
        }

        await using var update = new MySqlCommand(
            "UPDATE beheer_permission_revision SET revision=@revision WHERE id=1", connection, transaction);
        update.Parameters.AddWithValue("@revision", next);
        await update.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        return true;
    }

    private async Task<MySqlConnection> OpenAsync()
    {
        var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        try
        {
            await connection.OpenAsync();
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private async Task<int> AuthorizeAsync(MySqlConnection connection, MySqlTransaction transaction, bool lockActor)
    {
        var actor = await users.GetUserIdAsync();
        if (actor <= 0)
            throw new UnauthorizedAccessException();

        await using var command = new MySqlCommand("""
            SELECT FIND_IN_SET('admin', role) > 0
            FROM ah_beheer
            WHERE user_id=@actor AND COALESCE(NULLIF(PasswordHash,''), NULLIF(password,'')) IS NOT NULL
            """ + (lockActor ? " FOR UPDATE" : ""), connection, transaction);
        command.Parameters.AddWithValue("@actor", actor);
        if (Convert.ToInt32(await command.ExecuteScalarAsync()) != 1)
            throw new UnauthorizedAccessException();
        return actor;
    }

    private static async Task<BeheerPermissionSnapshot> ReadSnapshotAsync(MySqlConnection connection,
        MySqlTransaction transaction, bool lockRevision)
    {
        await using var version = new MySqlCommand("SELECT revision FROM beheer_permission_revision WHERE id=1"
            + (lockRevision ? " FOR UPDATE" : ""), connection, transaction);
        var revision = (ulong)(await version.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("De rechtenmatrix is nog niet ingericht."));

        await using var command = new MySqlCommand(
            "SELECT role_key, action_key, allowed FROM beheer_role_permission", connection, transaction);
        await using var reader = await command.ExecuteReaderAsync();
        var values = new Dictionary<BeheerPermissionCell, PermissionOverride>();
        while (await reader.ReadAsync())
            values.Add(new(reader.GetString(0), reader.GetString(1)), reader.GetBoolean(2) ? PermissionOverride.Allow : PermissionOverride.Deny);

        return new(revision, values);
    }

    private static object ToDatabase(PermissionOverride value) =>
        value == PermissionOverride.Default ? DBNull.Value : value == PermissionOverride.Allow;
}
