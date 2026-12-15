using System.Diagnostics;
using System.Dynamic;

using Amusing.Helpers;
using Amusing.Models;

using MailKit.Net.Smtp;
using MailKit.Security;

using MimeKit;

namespace Amusing.Services;

public record MailingFailure(string Recipient, string Reason);

public record MailingSendResult(int Requested, int Sent, int Failed, IReadOnlyList<MailingFailure> Failures)
{
    public bool HasFailures => Failed > 0;

    public MailingSendResult(int requested, int sent, int failed)
        : this(requested, sent, failed, [])
    {
    }
}

public class MailingService : IParticipationInvoiceSender
{
    private readonly EmailSettings _emailSettings;
    private readonly Amusing.Mail.SharedMailBudget? _budget;
    private readonly IMailingLogger _logger;
    private readonly IConfiguration? _configuration;
    private readonly GenericDataService _dataService;
    private readonly FieldMappingService _mappingService;

    public MailingService(
        GenericDataService dataService,
        EmailSettings emailSettings,
        FieldMappingService mappingService,
        IMailingLogger logger, Amusing.Mail.SharedMailBudget? budget = null,
        IConfiguration? configuration = null)
    {
        _emailSettings = emailSettings;
        _logger = logger;
        _budget = budget;
        _configuration = configuration;
        _dataService = dataService;
        _mappingService = mappingService;
    }

    public MailQueue.BulkMailDraft PrepareQueuedBulkMail(TemplatesListModel template, IReadOnlyList<ExpandoObject> recipients)
        => MailQueue.BulkMailDraft.Create(template, recipients, _emailSettings);

    public string GetBulkMailThrottleDescription()
    {
        int batchSize = Math.Max(1, _emailSettings.BulkMailBatchSize);
        int batchDelaySeconds = Math.Max(1, _emailSettings.BulkMailBatchDelaySeconds);
        int hourlyLimit = Math.Max(1, _emailSettings.BulkMailHourlyLimit);
        int hourlyWindowSeconds = Math.Max(1, _emailSettings.BulkMailHourlyWindowSeconds);
        return $"maximaal {batchSize} mails per {batchDelaySeconds} seconden en {hourlyLimit} mails per {hourlyWindowSeconds} seconden";
    }

    #region Template Replacement

    private string ReplaceTemplateFields(string templateText, IDictionary<string, object> recipient)
    {
        foreach (var kvp in recipient)
        {
            string placeholder = "{" + kvp.Key + "}";
            string value = kvp.Value?.ToString() ?? string.Empty;
            templateText = templateText.Replace(placeholder, value, StringComparison.OrdinalIgnoreCase);
        }
        return templateText;
    }

    #endregion

    #region Send Mail Core

    private async Task<string?> SendMimeMessageAsync(MimeMessage message, bool account = false)
    {
        if (_configuration?.GetValue<bool>("Amusing:BlockOutboundMail") == true)
            return "Uitgaande e-mail is geblokkeerd in deze omgeving.";

        try
        {
            using var client = new SmtpClient();
            var secureOption = _emailSettings.EnableSsl ? SecureSocketOptions.StartTls : SecureSocketOptions.None;

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            await client.ConnectAsync(_emailSettings.SmtpHost, _emailSettings.SmtpPort, secureOption, timeout.Token);
            await client.AuthenticateAsync(_emailSettings.SmtpUser, _emailSettings.SmtpPass, timeout.Token);
            var sender = (message.Sender ?? message.From.Mailboxes.First()).Address;
            if (_budget is not null)
                await _budget.ReserveAsync(sender, Amusing.Mail.SharedMailBudget.CountRecipients(message), account, timeout.Token);
            try { await client.SendAsync(message, timeout.Token); }
            catch (SmtpCommandException ex) when (_budget is not null && Amusing.Mail.SharedMailBudget.IsQuotaError(ex))
            {
                await _budget.PauseAsync(sender, timeout.Token);
                throw;
            }
            try { await client.DisconnectAsync(true, timeout.Token); } catch { /* SMTP accepted the message. */ }

            await _logger.LogMailSentAsync(message.To.ToString(), message.Subject, success: true);
            return null;
        }
        catch (Exception smtpEx)
        {
            Debug.WriteLine($"[MailingService] SMTP failed: {smtpEx}");

            await _logger.LogMailSentAsync(
                message.To.ToString(),
                message.Subject,
                success: false,
                errorMessage: smtpEx.Message);
            return smtpEx.Message;
        }
    }

    #endregion

    #region Public Send Methods

    public async Task<MailingSendResult> SendTestMailAsync(TemplatesListModel template, List<ExpandoObject> recipients, string testEmail, int numberToSend = 15)
    {
        var toSend = recipients.Take(numberToSend);
        int requested = 0;
        int sent = 0;
        int failed = 0;
        List<MailingFailure> failures = [];

        foreach (var recipient in toSend)
        {
            var dict = recipient as IDictionary<string, object>;
            if (dict == null)
                continue;

            requested++;
            if (!MailboxAddress.TryParse(testEmail, out MailboxAddress? mailboxAddress))
            {
                failed++;
                failures.Add(new MailingFailure(testEmail, "Ongeldig e-mailadres"));
                continue;
            }

            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(_emailSettings.SenderName, _emailSettings.SenderAddress));
            message.To.Add(mailboxAddress);
            message.Subject = ReplaceTemplateFields(template.TemplateSubject, dict);
            message.Body = new TextPart("html") { Text = ReplaceTemplateFields(template.TemplateContent ?? "", dict) };

            string? errorMessage = await SendMimeMessageAsync(message);
            if ( string.IsNullOrWhiteSpace(errorMessage) )
                sent++;
            else
            {
                failed++;
                failures.Add(new MailingFailure(testEmail, errorMessage));
            }
        }

        return new MailingSendResult(requested, sent, failed, failures);
    }

    public async Task<MailingSendResult> SendBulkMailAsync(TemplatesListModel template, List<ExpandoObject> recipients)
    {
        int requested = 0;
        int sent = 0;
        int failed = 0;
        List<MailingFailure> failures = [];
        int smtpAttemptsInBatch = 0;
        int batchSize = Math.Max(1, _emailSettings.BulkMailBatchSize);
        TimeSpan batchDelay = TimeSpan.FromSeconds(Math.Max(1, _emailSettings.BulkMailBatchDelaySeconds));
        Stopwatch batchTimer = Stopwatch.StartNew();
        int smtpAttemptsInHour = 0;
        int hourlyLimit = Math.Max(1, _emailSettings.BulkMailHourlyLimit);
        TimeSpan hourlyWindow = TimeSpan.FromSeconds(Math.Max(1, _emailSettings.BulkMailHourlyWindowSeconds));
        Stopwatch hourlyTimer = Stopwatch.StartNew();

        foreach (var recipient in recipients)
        {
            var dict = recipient as IDictionary<string, object>;
            if (dict == null || !dict.TryGetValue("Email", out var emailObj) || string.IsNullOrWhiteSpace(emailObj?.ToString()))
                continue;

            requested++;
            string email = emailObj.ToString()!;
            if (!MailboxAddress.TryParse(email, out MailboxAddress? mailboxAddress))
            {
                failed++;
                failures.Add(new MailingFailure(email, "Ongeldig e-mailadres"));
                continue;
            }

            if (smtpAttemptsInBatch >= batchSize)
            {
                TimeSpan remainingDelay = batchDelay - batchTimer.Elapsed;
                if (remainingDelay > TimeSpan.Zero)
                {
                    await Task.Delay(remainingDelay);
                }

                smtpAttemptsInBatch = 0;
                batchTimer.Restart();
            }

            if (smtpAttemptsInHour >= hourlyLimit)
            {
                TimeSpan remainingDelay = hourlyWindow - hourlyTimer.Elapsed;
                if (remainingDelay > TimeSpan.Zero)
                {
                    await Task.Delay(remainingDelay);
                }

                smtpAttemptsInHour = 0;
                hourlyTimer.Restart();
                smtpAttemptsInBatch = 0;
                batchTimer.Restart();
            }

            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(_emailSettings.SenderName, _emailSettings.SenderAddress));
            message.To.Add(mailboxAddress);
            message.Subject = ReplaceTemplateFields(template.TemplateSubject, dict);
            message.Body = new TextPart("html") { Text = ReplaceTemplateFields(template.TemplateContent ?? "", dict) };

            string? errorMessage = await SendMimeMessageAsync(message);
            smtpAttemptsInBatch++;
            smtpAttemptsInHour++;
            if ( string.IsNullOrWhiteSpace(errorMessage) )
                sent++;
            else
            {
                failed++;
                failures.Add(new MailingFailure(email, errorMessage));
            }
        }

        return new MailingSendResult(requested, sent, failed, failures);
    }

    public Task<MailingSendResult> SimulateBulkMailAsync(TemplatesListModel template, List<ExpandoObject> recipients)
    {
        int requested = 0;
        int valid = 0;
        int failed = 0;
        List<MailingFailure> failures = [];

        foreach (var recipient in recipients)
        {
            var dict = recipient as IDictionary<string, object>;
            if (dict == null || !dict.TryGetValue("Email", out var emailObj) || string.IsNullOrWhiteSpace(emailObj?.ToString()))
                continue;

            requested++;
            string email = emailObj.ToString()!;
            if (!MailboxAddress.TryParse(email, out _))
            {
                failed++;
                failures.Add(new MailingFailure(email, "Ongeldig e-mailadres"));
                continue;
            }

            _ = ReplaceTemplateFields(template.TemplateSubject, dict);
            _ = ReplaceTemplateFields(template.TemplateContent ?? "", dict);
            valid++;
        }

        return Task.FromResult(new MailingSendResult(requested, valid, failed, failures));
    }

    public async Task<List<(string Recipient, string Subject, string Body)>> GeneratePreviewAsync(
        string subjectTemplate, string bodyTemplate, IEnumerable<IDictionary<string, object>> recipients)
    {
        var result = new List<(string, string, string)>();

        foreach (var recipient in recipients)
        {
            string subject = ReplaceTemplateFields(subjectTemplate, recipient);
            string body = ReplaceTemplateFields(bodyTemplate, recipient);

            string email = recipient.TryGetValue("Email", out var val) ? val?.ToString() ?? "" : "";
            result.Add((email, subject, body));
        }

        return result;
    }

    #endregion

    #region Recipients & Lists

    public enum RecipientListSource
    {
        Unknown = 0,
        Groups,
        Persons
    }

    public async Task<List<string>> GetFestivalListAsync()
    {
        return await _dataService.ExecuteQueryAsync(
            QueryDefinitions.GetEditionsList,
            reader => reader["Festival"].ToString()!
        );
    }

    public Task<List<RecipientListModel>> GetRecipientListsAsync()
    {
        return _dataService.ExecuteQueryAsync(
            QueryDefinitions.GetAllRecipientLists,
            reader =>
            {
                string listSourceStr = reader["ListSource"] == DBNull.Value ? string.Empty : reader["ListSource"].ToString()?.Trim() ?? "";
                var listSourceEnum = listSourceStr.ToLower() switch
                {
                    "groups" => RecipientListSource.Groups,
                    "persons" => RecipientListSource.Persons,
                    _ => RecipientListSource.Unknown
                };

                return new RecipientListModel
                {
                    ListId = Convert.ToUInt32(reader["ListId"]),
                    ListName = reader["ListName"].ToString() ?? string.Empty,
                    ListCreated = reader["ListCreated"].ToString() ?? string.Empty,
                    ListChanged = reader["ListChanged"].ToString() ?? string.Empty,
                    ListSource = listSourceEnum,
                    ListFilter = reader["ListFilter"].ToString() ?? string.Empty,
                    ListQuery = reader["ListQuery"].ToString() ?? string.Empty
                };
            });
    }

    public async Task<List<ExpandoObject>> GetDynamicRecipientsAsync(string query)
    {
        List<Dictionary<string, object?>> rawList = await _dataService.ExecuteQueryAsync(query, reader =>
    {
        var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < reader.FieldCount; i++)
            dict[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
        return dict;
    }
);

        return [.. rawList.Select(ToExpando)];
    }

    private static ExpandoObject ToExpando(Dictionary<string, object?> dict)
    {
        var expando = new ExpandoObject() as IDictionary<string, object?>;
        foreach (var kvp in dict)
            expando[kvp.Key] = kvp.Value;
        return (ExpandoObject)expando;
    }

    public Task<List<RecipientListFilterModel>> GetAllRecipientsAsync()
    {
        return _dataService.ExecuteQueryAsync(
            QueryDefinitions.GetFullPersonsList,
            reader => new RecipientListFilterModel
            {
                PersonId = Convert.ToUInt16(reader["PersonId"]),
                Firstname = reader["Firstname"].ToString() ?? string.Empty,
                Lastname = reader["Lastname"].ToString() ?? string.Empty,
                Name = reader["Name"].ToString() ?? string.Empty,
                Email = reader["Email"].ToString() ?? string.Empty,
                Infomailing = Convert.ToBoolean(reader["Infomailing"]),
                Active = Convert.ToBoolean(reader["Active"]),
                Role = reader["Role"].ToString() ?? string.Empty,
                GroupName = reader["GroupName"].ToString() ?? string.Empty,
                Festival = reader["Festival"].ToString(),
                StageType = reader["StageType"].ToString() ?? string.Empty,
                Subscribed = Convert.ToBoolean(reader["Subscribed"]),
                Canceled = Convert.ToBoolean(reader["Canceled"]),
                Paid = Convert.ToBoolean(reader["Paid"]),
                Confirmed = Convert.ToBoolean(reader["Confirmed"]),
                Singers = Convert.ToInt32(reader["Singers"])
            });
    }

    public async Task<uint> AddRecipientQueryAsync(RecipientListModel model)
    {
        var parameters = new Dictionary<string, object>
        {
            {"@Name", model.ListName},
            {"@Source", model.ListSource},
            {"@Filter", model.ListFilter},
            {"@Query", model.ListQuery}
        };
        return await _dataService.ExecuteScalarAsync<uint>(QueryDefinitions.AddNewRecipientQuery, parameters);
    }

    public async Task UpdateRecipientQueryAsync(RecipientListModel model)
    {
        var parameters = new Dictionary<string, object>
        {
            {"@ListId", model.ListId},
            {"@ListName", model.ListName},
            {"@ListSource", model.ListSource},
            {"@ListFilter", model.ListFilter},
            {"@ListQuery", model.ListQuery}
        };
        await _dataService.ExecuteNonQueryAsync(QueryDefinitions.ModifyRecipientQueryById, parameters);
    }

    public async Task DeleteRecipientQueryAsync(uint queryId)
    {
        var parameters = new Dictionary<string, object> { { "QueryId", queryId } };
        await _dataService.ExecuteNonQueryAsync(QueryDefinitions.DeleteRecipientQuery, parameters);
    }

    #endregion

    public async Task SendSingleAsync(string to, string subject, string body)
    {
        var message = new MimeKit.MimeMessage();
        message.From.Add(new MimeKit.MailboxAddress(_emailSettings.SenderName, _emailSettings.SenderAddress));
        message.To.Add(MimeKit.MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new MimeKit.TextPart("html") { Text = body };

        if (await SendMimeMessageAsync(message, account: true) is not null)
            throw new InvalidOperationException("De accountmail kon niet worden verzonden.");
    }

    public Task<string?> SendInvoiceAsync(string recipient, string subject, string html)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_emailSettings.SenderName, _emailSettings.SenderAddress));
        message.To.Add(MailboxAddress.Parse(recipient));
        message.Subject = subject;
        message.Body = new TextPart("html") { Text = html };
        return SendMimeMessageAsync(message);
    }

    #region Templates

    public Task<List<TemplatesListModel>> GetMailTemplatesAsync()
    {
        return _dataService.ExecuteQueryAsync(
            QueryDefinitions.GetAllEmailTemplates,
            reader => new TemplatesListModel
            {
                TemplateId = Convert.ToUInt32(reader["TemplateId"]),
                TemplateCreated = reader["TemplateCreated"].ToString() ?? string.Empty,
                TemplateChanged = reader["TemplateChanged"].ToString() ?? string.Empty,
                RecipientListId = Convert.ToUInt32(reader["RecipientListId"]),
                RecipientListName = reader["RecipientListName"].ToString(),
                RecipientListFilter = reader["RecipientListFilter"].ToString() ?? string.Empty,
                RecipientListQuery = reader["RecipientListQuery"].ToString() ?? string.Empty,
                RecipientListSource = reader["RecipientListSource"].ToString(),
                TemplateName = reader["TemplateName"].ToString(),
                TemplateSubject = reader["TemplateSubject"].ToString(),
                TemplateContent = reader["TemplateContent"].ToString()
            });
    }

    public async Task<uint> AddTemplateQueryAsync(TemplatesListModel model)
    {
        var parameters = new Dictionary<string, object>
        {
            {"@TemplateName", model.TemplateName},
            {"@TemplateSubject", model.TemplateSubject},
            {"@TemplateContent", model.TemplateContent},
            {"@RecipientListId", model.RecipientListId.GetValueOrDefault() == 0 ? DBNull.Value : (object)model.RecipientListId!.Value}
        };
        return await _dataService.ExecuteScalarAsync<uint>(QueryDefinitions.AddNewTemplateQuery, parameters);
    }

    public async Task<TemplatesListModel> SaveTemplateAsync(TemplatesListModel snapshot)
    {
        var id = snapshot.TemplateId;
        if (id == 0)
            id = await AddTemplateQueryAsync(snapshot);
        else
            await UpdateTemplateQueryAsync(snapshot);

        var saved = (await GetMailTemplatesAsync()).SingleOrDefault(template => template.TemplateId == id)
            ?? throw new InvalidOperationException("Het sjabloon bestaat niet meer. Ververs de lijst.");
        if (saved.TemplateName != snapshot.TemplateName || saved.TemplateSubject != snapshot.TemplateSubject
            || saved.TemplateContent != snapshot.TemplateContent
            || saved.RecipientListId.GetValueOrDefault() != snapshot.RecipientListId.GetValueOrDefault())
            throw new InvalidOperationException("De opgeslagen inhoud wijkt af. Controleer het sjabloon opnieuw voordat u verdergaat.");
        return saved;
    }

    public async Task UpdateTemplateQueryAsync(TemplatesListModel model)
    {
        var parameters = new Dictionary<string, object>
        {
            {"@TemplateId", model.TemplateId},
            {"@TemplateName", model.TemplateName},
            {"@TemplateSubject", model.TemplateSubject},
            {"@TemplateContent", model.TemplateContent},
            {"@RecipientListId", model.RecipientListId.GetValueOrDefault() == 0 ? DBNull.Value : (object)model.RecipientListId!.Value}
        };
        await _dataService.ExecuteNonQueryAsync(QueryDefinitions.ModifyTemplateQueryById, parameters);
    }

    public async Task DeleteTemplateQueryAsync(uint queryId)
    {
        var parameters = new Dictionary<string, object> { { "QueryId", queryId } };
        await _dataService.ExecuteNonQueryAsync(QueryDefinitions.DeleteTemplateQuery, parameters);
    }

    #endregion
}
