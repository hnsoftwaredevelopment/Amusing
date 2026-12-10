using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using MySqlConnector;

namespace Amusing.Mijn.Services;

public sealed class PersonalContactInput : IValidatableObject
{
    [Required(ErrorMessageResourceType=typeof(ValidationText), ErrorMessageResourceName=nameof(ValidationText.RequiredFirstName)), StringLength(40, ErrorMessageResourceType=typeof(ValidationText), ErrorMessageResourceName=nameof(ValidationText.ValidationLength))] public string FirstName { get; set; } = "";
    [StringLength(20, ErrorMessageResourceType=typeof(ValidationText), ErrorMessageResourceName=nameof(ValidationText.ValidationLength))] public string? Prefix { get; set; }
    [Required(ErrorMessageResourceType=typeof(ValidationText), ErrorMessageResourceName=nameof(ValidationText.RequiredLastName)), StringLength(50, ErrorMessageResourceType=typeof(ValidationText), ErrorMessageResourceName=nameof(ValidationText.ValidationLength))] public string LastName { get; set; } = "";
    [StringLength(15, ErrorMessageResourceType=typeof(ValidationText), ErrorMessageResourceName=nameof(ValidationText.ValidationLength))] public string? Phone { get; set; }
    [StringLength(15, ErrorMessageResourceType=typeof(ValidationText), ErrorMessageResourceName=nameof(ValidationText.ValidationLength))] public string? Mobile { get; set; }
    public string Email { get; set; } = "";

    public static bool PhoneValid(string value) =>
        Regex.IsMatch(value.Trim(), @"^[+0][1-9][0-9\- ]{7,14}$", RegexOptions.CultureInvariant);

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (!string.IsNullOrWhiteSpace(Phone) && !PhoneValid(Phone))
            yield return new(ValidationText.InvalidLandline, [nameof(Phone)]);
        if (!string.IsNullOrWhiteSpace(Mobile) && !PhoneValid(Mobile))
            yield return new(ValidationText.InvalidMobile, [nameof(Mobile)]);
    }
}

public sealed class PersonalContacts(MySqlDataSource source, IHttpContextAccessor? context = null)
{
    public async Task<PersonalContactInput?> ReadAsync(uint actor, CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        return await ReadAsync(connection, null, actor, ct);
    }

    private static async Task<PersonalContactInput?> ReadAsync(MySqlConnection connection, MySqlTransaction? transaction,
        uint actor, CancellationToken ct, bool includeInactive = false)
    {
        await using var command = new MySqlCommand("""
            SELECT p.voornaam, p.tussenvoegsel, p.achternaam, c.telefoon_vast, c.telefoon_mobiel, p.email
            FROM ah_personen p LEFT JOIN ah_contactgegevens c USING (persoon_id)
            WHERE p.persoon_id=@actor AND (@includeInactive OR p.actief=1)
            """, connection, transaction);
        command.Parameters.AddWithValue("@actor", actor);
        command.Parameters.AddWithValue("@includeInactive", includeInactive);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        string Text(int column) => reader.IsDBNull(column) ? "" : reader.GetString(column);
        return new() { FirstName = Text(0), Prefix = Text(1), LastName = Text(2), Phone = Text(3), Mobile = Text(4), Email = Text(5) };
    }

    public async Task<PersonalContactInput?> ReadLinkedAsync(uint actor, uint group, uint person, CancellationToken ct)
    {
        if (!CanEditLinked(actor, group, person)) return null;
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        if (!await IsLinkedAsync(connection, tx, group, person, ct)) return null;
        return await ReadAsync(connection, tx, person, ct, IncludeInactive(group));
    }

    private bool CanEditLinked(uint actor, uint group, uint person) =>
        context?.HttpContext?.User.IsAdministrator() == true
            ? SupportMode.CanSupport(context, actor, group)
            : actor == person;

    private bool IncludeInactive(uint? group) => group is not null && context?.HttpContext?.User.IsAdministrator() == true;

    private static async Task<bool> IsLinkedAsync(MySqlConnection connection, MySqlTransaction tx, uint group, uint person, CancellationToken ct)
    {
        await using var command = new MySqlCommand("""
            SELECT 1 FROM ah_personen_rollen WHERE zanggroep_id=@group AND persoon_id=@person LIMIT 1 FOR UPDATE
            """, connection, tx);
        command.Parameters.AddWithValue("@group", group);
        command.Parameters.AddWithValue("@person", person);
        return await command.ExecuteScalarAsync(ct) is not null;
    }

    public Task<bool> SaveAsync(uint actor, PersonalContactInput input, CancellationToken ct) =>
        SaveAsync(actor, null, actor, input, ct);

    public Task<bool> SaveLinkedAsync(uint actor, uint group, uint person, PersonalContactInput input, CancellationToken ct) =>
        SaveAsync(actor, group, person, input, ct);

    private async Task<bool> SaveAsync(uint actor, uint? group, uint person, PersonalContactInput input, CancellationToken ct)
    {
        if (group is { } choir && !CanEditLinked(actor, choir, person)) return false;
        if (!Validator.TryValidateObject(input, new ValidationContext(input), [], true)) return false;
        var first = input.FirstName.Trim();
        var prefix = input.Prefix?.Trim() ?? "";
        var last = input.LastName.Trim();
        var phone = input.Phone?.Trim() ?? "";
        var mobile = input.Mobile?.Trim() ?? "";

        await using var connection = await source.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using var account = new MySqlCommand("SELECT actief FROM ah_personen WHERE persoon_id=@actor FOR UPDATE", connection, tx);
        if (group is { } linkedGroup && !await IsLinkedAsync(connection, tx, linkedGroup, person, ct)) return false;
        account.Parameters.AddWithValue("@actor", person);
        var active = await account.ExecuteScalarAsync(ct);
        var includeInactive = IncludeInactive(group);
        if (active is null || (!includeInactive && !Convert.ToBoolean(active))) return false;

        var previous = await ReadAsync(connection, tx, person, ct, includeInactive);
        if (previous is null) return false;

        var fields = new List<string>();
        if (previous.FirstName != first) fields.Add("FirstName");
        if (previous.Prefix != prefix) fields.Add("Prefix");
        if (previous.LastName != last) fields.Add("LastName");
        if (previous.Phone != phone) fields.Add("Phone");
        if (previous.Mobile != mobile) fields.Add("Mobile");
        if (fields.Count == 0) return true;

        await using var command = new MySqlCommand("""
            UPDATE ah_personen SET voornaam=@first,tussenvoegsel=@prefix,achternaam=@last WHERE persoon_id=@person;
            INSERT INTO ah_contactgegevens(persoon_id,telefoon_vast,telefoon_mobiel)
            VALUES(@person,@phone,@mobile)
            ON DUPLICATE KEY UPDATE telefoon_vast=VALUES(telefoon_vast),telefoon_mobiel=VALUES(telefoon_mobiel);
            INSERT INTO mijn_audit_log(occurred_at,actor_type,actor_id,action,changed_fields,group_id,target_person_id)
            VALUES(UTC_TIMESTAMP(6),@actorType,@actor,'PersonalContactChanged',@fields,@group,@person);
            """, connection, tx);
        command.Parameters.AddWithValue("@actor", actor);
        command.Parameters.AddWithValue("@actorType", includeInactive ? SupportMode.ActorType : "choir_person");
        command.Parameters.AddWithValue("@person", person);
        command.Parameters.AddWithValue("@group", (object?)group ?? DBNull.Value);
        command.Parameters.AddWithValue("@first", first);
        command.Parameters.AddWithValue("@prefix", prefix);
        command.Parameters.AddWithValue("@last", last);
        command.Parameters.AddWithValue("@phone", phone);
        command.Parameters.AddWithValue("@mobile", mobile);
        command.Parameters.AddWithValue("@fields", string.Join(",", fields));
        await command.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
