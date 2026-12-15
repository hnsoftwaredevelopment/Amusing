using Amusing.Helpers;
using MySqlConnector;

namespace Amusing.Services;

public sealed class BeheerActionAuthorization(IConfiguration configuration, UserContextHelper users)
{
    public const string Payment = "payment";
    public const string Tariff = "festival-tariff";
    public const string Review = "festival-review";
    public const string Registration = "registration";
    public const string RegistrationCreate = "registration-create";
    public const string RegistrationConfirm = "registration-confirm";
    public const string RegistrationCancel = "registration-cancel";
    public const string Availability = "availability";
    public const string PlanningExport = "planning-export";
    public const string Waitlist = "waitlist-placement";

    public static string ForRegistrationEdit(RegistrationEditAction action) => action switch
    {
        RegistrationEditAction.Details => Registration,
        RegistrationEditAction.Payment => Payment,
        RegistrationEditAction.Confirmation => RegistrationConfirm,
        RegistrationEditAction.Cancellation => RegistrationCancel,
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    public async Task<IReadOnlySet<string>> ReadAsync()
    {
        await using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        await connection.OpenAsync();
        return await ReadAsync(connection, null, await users.GetUserIdAsync());
    }

    public static async Task RequireAsync(MySqlConnection connection, MySqlTransaction? transaction,
        long actor, string action, CancellationToken ct = default)
    {
        if (!(await ReadAsync(connection, transaction, actor, ct)).Contains(action))
            throw new UnauthorizedAccessException("Je hebt geen rechten voor deze actie.");
    }

    public static async Task<IReadOnlySet<string>> ReadAsync(MySqlConnection connection, MySqlTransaction? transaction,
        long actor, CancellationToken ct = default, bool requireAccount = false)
    {
        if (actor <= 0)
        {
            if (requireAccount) throw new UnauthorizedAccessException();
            return new HashSet<string>();
        }

        string roles;
        bool hasCredentials;
        var locking = transaction is null ? "" : " LOCK IN SHARE MODE";
        await using (var account = new MySqlCommand("""
            SELECT role, COALESCE(NULLIF(PasswordHash,''), NULLIF(password,'')) IS NOT NULL
            FROM ah_beheer WHERE user_id=@actor
            """ + locking, connection, transaction))
        {
            account.Parameters.AddWithValue("@actor", actor);
            await using var reader = await account.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct) || string.IsNullOrWhiteSpace(reader.GetString(0)))
            {
                if (requireAccount) throw new UnauthorizedAccessException();
                return new HashSet<string>();
            }
            roles = reader.GetString(0);
            hasCredentials = reader.GetBoolean(1);
        }

        var values = new Dictionary<BeheerPermissionCell, bool>();
        await using (var command = new MySqlCommand(
            "SELECT role_key, action_key, allowed FROM beheer_role_permission" + locking, connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
                values.Add(new(reader.GetString(0), reader.GetString(1)), reader.GetBoolean(2));
        }
        return Resolve(roles, hasCredentials, values);
    }

    public static IReadOnlySet<string> Resolve(string roles, bool hasCredentials,
        IReadOnlyDictionary<BeheerPermissionCell, bool> overrides)
    {
        var assigned = roles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(role => role.ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToArray();
        if (assigned.Any(role => !BeheerPermissionMatrix.Roles.Any(known => known.Key == role)))
            return new HashSet<string>();

        var result = new HashSet<string>();
        var snapshot = new BeheerPermissionSnapshot(0, overrides);
        foreach (var action in BeheerPermissionMatrix.Actions)
        {
            if ((action.Key == Payment && assigned.Length != 1) || (action.Key == Waitlist && !hasCredentials))
                continue;
            if (assigned.Any(role => snapshot.IsAllowed(new(role, action.Key))))
                result.Add(action.Key);
        }
        return result;
    }
}
