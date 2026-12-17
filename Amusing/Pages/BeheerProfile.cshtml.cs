using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Claims;
using Amusing.Authentication;
using Amusing.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using MySqlConnector;

namespace Amusing.Pages;

[Authorize]
[EnableRateLimiting("beheer-login")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class BeheerProfileModel(IConfiguration configuration, CustomAuthenticationService authentication,
    LoggingService audit, ILogger<BeheerProfileModel> logger) : PageModel
{
    private const string CookieScheme = CookieAuthenticationDefaults.AuthenticationScheme;

    [BindProperty]
    public ProfileInput Input { get; set; } = new();

    [TempData]
    public bool Saved { get; set; }

    public bool PasswordChangeRequested { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        await using var connection = await OpenConnectionAsync(ct);
        await using var command = new MySqlCommand("""
            SELECT username, herstel_email, weergavenaam, begroetingsnaam
            FROM ah_beheer WHERE user_id = @id AND role <> ''
            """, connection);
        command.Parameters.AddWithValue("@id", userId);

        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return Forbid();

        Input = new ProfileInput
        {
            Username = reader.GetString(0),
            RecoveryEmail = reader.GetValue(1) as string,
            DisplayName = reader.GetValue(2) as string,
            GreetingName = reader.GetValue(3) as string
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? currentPassword, string? newPassword,
        string? repeatPassword, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        PasswordChangeRequested = !string.IsNullOrEmpty(newPassword) || !string.IsNullOrEmpty(repeatPassword);
        if (!ModelState.IsValid)
            return Page();
        if (currentPassword is null or { Length: 0 or > 4096 })
            return Error("Vul je huidige wachtwoord in.");
        if (PasswordChangeRequested && !PasswordRecoveryRules.ValidPassword(newPassword ?? "", repeatPassword ?? ""))
            return Error("Vul twee gelijke nieuwe wachtwoorden in van minstens 12 tekens en maximaal 72 bytes.");

        var username = Input.Username.Trim();
        var greetingName = Input.GreetingName?.Trim();
        string storedUsername;
        bool credentialsChanged;
        try
        {
            await using var connection = await OpenConnectionAsync(ct);
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            await using var account = new MySqlCommand("""
                SELECT username FROM ah_beheer WHERE user_id = @id AND role <> '' FOR UPDATE
                """, connection, transaction);
            account.Parameters.AddWithValue("@id", userId);
            if (await account.ExecuteScalarAsync(ct) is not string existingUsername)
                return Forbid();
            storedUsername = existingUsername;

            var verified = await authentication.ValidateUserAsync(storedUsername, currentPassword);
            if (verified?.UserId != userId)
                return Error("Het huidige wachtwoord klopt niet.");

            credentialsChanged = PasswordChangeRequested || !string.Equals(storedUsername, username, StringComparison.Ordinal);
            await using var update = new MySqlCommand("""
                UPDATE ah_beheer
                SET username = @username, herstel_email = NULLIF(@email, ''),
                    weergavenaam = NULLIF(@displayName, ''), begroetingsnaam = NULLIF(@greetingName, ''),
                    password = IF(@hash IS NULL, password, ''), PasswordHash = COALESCE(@hash, PasswordHash)
                WHERE user_id = @id
                """, connection, transaction);
            update.Parameters.AddWithValue("@id", userId);
            update.Parameters.AddWithValue("@username", username);
            update.Parameters.AddWithValue("@email", Input.RecoveryEmail?.Trim());
            update.Parameters.AddWithValue("@displayName", Input.DisplayName?.Trim());
            update.Parameters.AddWithValue("@greetingName", greetingName);
            update.Parameters.AddWithValue("@hash", PasswordChangeRequested ? BCrypt.Net.BCrypt.HashPassword(newPassword!, 11) : null);
            await update.ExecuteNonQueryAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
        {
            return Error("Deze gebruikersnaam is al in gebruik.");
        }
        catch (MySqlException ex)
        {
            logger.LogWarning("Beheer-profiel kon niet worden opgeslagen ({ErrorCode}).", ex.ErrorCode);
            return Error("Je profiel kon niet worden opgeslagen. Probeer het opnieuw.");
        }

        try
        {
            await audit.WriteUserActionAsync("Beheer", "Gebruikers", "updated", "<_userName> heeft het eigen profiel bijgewerkt.", User);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Beheer kon een profielwijziging niet registreren.");
        }

        if (credentialsChanged)
        {
            await HttpContext.SignOutAsync(CookieScheme);
            return LocalRedirect("/login?profile=changed");
        }

        var session = await HttpContext.AuthenticateAsync(CookieScheme);
        if (session.Principal?.Identity is ClaimsIdentity identity)
        {
            const string claimType = "beheer:greeting-name";
            foreach (var claim in identity.FindAll(claimType).ToArray())
                identity.RemoveClaim(claim);
            if (!string.IsNullOrEmpty(greetingName))
                identity.AddClaim(new Claim(claimType, greetingName));
            await HttpContext.SignInAsync(CookieScheme, session.Principal, session.Properties);
        }
        Saved = true;
        return RedirectToPage();
    }

    private bool TryGetUserId(out int id) =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out id) && id > 0;

    private async Task<MySqlConnection> OpenConnectionAsync(CancellationToken ct)
    {
        var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        try
        {
            await connection.OpenAsync(ct);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private IActionResult Error(string message)
    {
        ModelState.AddModelError(string.Empty, message);
        return Page();
    }

    public sealed class ProfileInput
    {
        [Display(Name = "Gebruikersnaam"), Required(ErrorMessage = "Vul een gebruikersnaam in."), StringLength(100)]
        public string Username { get; set; } = "";

        [Display(Name = "E-mail adres voor herstel"), EmailAddress(ErrorMessage = "Vul een geldig e-mailadres in."), StringLength(80)]
        public string? RecoveryEmail { get; set; }

        [Display(Name = "Weergavenaam voor koren"), StringLength(100)]
        public string? DisplayName { get; set; }

        [Display(Name = "Weergavenaam"), StringLength(100)]
        public string? GreetingName { get; set; }
    }
}
