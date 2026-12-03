using Amusing.Services.MailQueue;
using MySqlConnector;
using MimeKit;
using Xunit;

namespace Beheer.Tests;

public sealed class QueueDatabaseFactAttribute : FactAttribute
{
    public QueueDatabaseFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BEHEER_MAIL_TEST_CONNECTION")))
            Skip="Set BEHEER_MAIL_TEST_CONNECTION to an isolated mijn_test_ database.";
    }
}
public class MailQueueStoreTests : IAsyncLifetime
{
    private string _connection="";
    private readonly TestClock _clock=new();
    private MailQueueStore Store => new(_connection,_clock,TimeSpan.Zero);
    public async Task InitializeAsync()
    {
        _connection=Environment.GetEnvironmentVariable("BEHEER_MAIL_TEST_CONNECTION")??"";
        if(_connection.Length==0)return;
        var builder=new MySqlConnectionStringBuilder(_connection);
        if(!builder.Database.StartsWith("mijn_test_",StringComparison.Ordinal))throw new InvalidOperationException("Only isolated test schemas allowed.");
        await Sql("DROP TABLE IF EXISTS user_log; DROP TABLE IF EXISTS beheer_mail_message; DROP TABLE IF EXISTS beheer_mail_campaign; DROP TABLE IF EXISTS beheer_mail_gate;");
        await Sql(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"001-mailwachtrij.sql")));        await Sql(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"002-mailwachtrij-eindmelding.sql")));
        await Sql("CREATE TABLE user_log(Id INT AUTO_INCREMENT PRIMARY KEY,date DATETIME DEFAULT CURRENT_TIMESTAMP,user_id INT,template_id INT,area VARCHAR(100),action VARCHAR(100),status VARCHAR(100),report TEXT)");
    }
    public Task DisposeAsync()=>Task.CompletedTask;
    private async Task Sql(string sql){await using var db=new MySqlConnection(_connection);await db.OpenAsync();await using var cmd=new MySqlCommand(sql,db);await cmd.ExecuteNonQueryAsync();}
    private static QueueMessage Message(string label="one")
    {
        var mime=new MimeMessage();mime.From.Add(MailboxAddress.Parse("sender@example.invalid"));mime.To.Add(MailboxAddress.Parse("contact@example.invalid"));
        mime.MessageId=MimeKit.Utils.MimeUtils.GenerateMessageId();mime.Subject=label;mime.Body=new TextPart("html"){Text="<p>"+label+"</p>"};
        using var stream=new MemoryStream();mime.WriteTo(stream);return new("contact@example.invalid",stream.ToArray());
    }
    [QueueDatabaseFact]public async Task EnqueueIsIdempotentAndKeepsDifferentCopiesAtSameAddress()
    {
        var id=Guid.NewGuid();QueueMessage[] messages=[Message("koor1"),Message("koor2")];
        await Store.EnqueueAsync(id,22,"Test",1,messages);await Store.EnqueueAsync(id,22,"Test",1,messages);
        Assert.Equal(2,(await Store.MessagesAsync(id.ToString("N"))).Count);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>Store.EnqueueAsync(id,22,"Test",1,[Message("changed")]));
        Assert.Equal(2,(await Store.CampaignsAsync()).Single().Total);
    }
    [QueueDatabaseFact]public async Task QuotaBlocksOtherCampaignAndSurvivesStoreRestart()
    {
        var first=Guid.NewGuid();var second=Guid.NewGuid();
        await Store.EnqueueAsync(first,22,"First",1,[Message()]);await Store.EnqueueAsync(second,22,"Second",1,[Message()]);
        var rejected=new FakeTransport(new(MailOutcome.TemporaryFailure,"Exceeding quota",451,true));
        Assert.True(await Store.ProcessNextAsync(rejected));
        var accepted=new FakeTransport(new(MailOutcome.Accepted));
        Assert.False(await Store.ProcessNextAsync(accepted));Assert.Equal(0,accepted.Calls);
        _clock.Advance(TimeSpan.FromHours(1));
        Assert.True(await Store.ProcessNextAsync(accepted));Assert.True(await Store.ProcessNextAsync(accepted));
        Assert.Equal(2,(await Store.CampaignsAsync()).Sum(c=>c.Accepted));
        Assert.Equal(2,(await Store.MessagesAsync(first.ToString("N"))).Single().Attempts);
    }
    [QueueDatabaseFact]
    public async Task BudgetDeferralLeavesMessageWaitingWithoutCountingAnSmtpAttempt()
    {
        var id = Guid.NewGuid();
        await Store.EnqueueAsync(id, 22, "Budget", 1, [Message()]);
        var retryAt = _clock.GetUtcNow().UtcDateTime.AddMinutes(17);
        var deferred = new FakeTransport(new(MailOutcome.TemporaryFailure, RetryAt: retryAt));
        Assert.True(await Store.ProcessNextAsync(deferred));

        var message = Assert.Single(await Store.MessagesAsync(id.ToString("N")));
        Assert.Equal(QueueState.Waiting, message.State);
        Assert.Equal(retryAt, message.NextAttempt);
        Assert.Equal(0, message.Attempts);
    }

    [QueueDatabaseFact]public async Task TwoWorkersNeverSubmitSameMessageConcurrently()
    {
        await Store.EnqueueAsync(Guid.NewGuid(),22,"Test",1,[Message()]);
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport=new FakeTransport(new(MailOutcome.Accepted),async()=>{entered.SetResult();await release.Task;});
        var first=Store.ProcessNextAsync(transport);await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try {Assert.False(await Store.ProcessNextAsync(transport));Assert.Equal(1,transport.Calls);}
        finally{release.TrySetResult();await first;}
    }
    [QueueDatabaseFact]public async Task OrphanedSendingMessageNeedsReviewInsteadOfReplay()
    {
        var id=Guid.NewGuid();await Store.EnqueueAsync(id,22,"Test",1,[Message()]);await Sql("UPDATE beheer_mail_message SET state='sending'");
        var transport=new FakeTransport(new(MailOutcome.Accepted));Assert.False(await Store.ProcessNextAsync(transport));
        Assert.Equal(0,transport.Calls);Assert.Equal(QueueState.Review,(await Store.MessagesAsync(id.ToString("N"))).Single().State);
    }
    [QueueDatabaseFact]public async Task PermanentFailureAndAmbiguousAcceptanceAreNotRetried()
    {
        foreach(var outcome in new[]{MailOutcome.PermanentFailure,MailOutcome.Uncertain})
        {
            var id=Guid.NewGuid();await Store.EnqueueAsync(id,22,"Test",1,[Message()]);var transport=new FakeTransport(new(outcome,"Failure"));
            Assert.True(await Store.ProcessNextAsync(transport));Assert.False(await Store.ProcessNextAsync(transport));Assert.Equal(1,transport.Calls);
            Assert.Equal(outcome==MailOutcome.Uncertain?QueueState.Review:QueueState.Failed,(await Store.MessagesAsync(id.ToString("N"))).Single().State);
        }
    }
    [QueueDatabaseFact]public async Task AuthenticationErrorBlocksRemainingMessages()
    {
        await Store.EnqueueAsync(Guid.NewGuid(),22,"Test",1,[Message("first"),Message("second")]);
        var transport=new FakeTransport(new(MailOutcome.ConfigurationFailure,"SMTP-aanmelding mislukt",535));
        Assert.True(await Store.ProcessNextAsync(transport));_clock.Advance(TimeSpan.FromDays(1));Assert.False(await Store.ProcessNextAsync(transport));Assert.Equal(1,transport.Calls);
    }
    [QueueDatabaseFact]public async Task FiveDayOldWaitingMailNeedsReview()
    {
        var id=Guid.NewGuid();await Store.EnqueueAsync(id,22,"Test",1,[Message()]);_clock.Advance(TimeSpan.FromDays(5));
        var transport=new FakeTransport(new(MailOutcome.Accepted));Assert.True(await Store.ProcessNextAsync(transport));Assert.Equal(0,transport.Calls);
        Assert.Equal(QueueState.Review,(await Store.MessagesAsync(id.ToString("N"))).Single().State);
    }
    [QueueDatabaseFact]public async Task SharedSpacingAppliesToSecondCampaign()
    {
        await Store.EnqueueAsync(Guid.NewGuid(),22,"First",1,[Message()]);await Store.EnqueueAsync(Guid.NewGuid(),22,"Second",1,[Message()]);
        var store=new MailQueueStore(_connection,_clock);var transport=new FakeTransport(new(MailOutcome.Accepted));
        Assert.True(await store.ProcessNextAsync(transport));Assert.False(await store.ProcessNextAsync(transport));
        _clock.Advance(TimeSpan.FromSeconds(19));Assert.True(await store.ProcessNextAsync(transport));
    }
    [QueueDatabaseFact] public async Task InvalidRecipientIsVisibleAsFailedAndNeverOfferedToSmtp()
    {
        var id=Guid.NewGuid();await Store.EnqueueAsync(id,22,"Test",1,[new("invalid",[],"Ongeldig e-mailadres"),Message()]);
        var transport=new FakeTransport(new(MailOutcome.Accepted));Assert.True(await Store.ProcessNextAsync(transport));Assert.False(await Store.ProcessNextAsync(transport));
        var progress=(await Store.CampaignsAsync()).Single();Assert.Equal(2,progress.Total);Assert.Equal(1,progress.Accepted);Assert.Equal(1,progress.Failed);Assert.Equal(1,transport.Calls);
    }
    private async Task<object?> Scalar(string sql)
    {await using var db=new MySqlConnection(_connection);await db.OpenAsync();await using var cmd=new MySqlCommand(sql,db);return await cmd.ExecuteScalarAsync();}
    [QueueDatabaseFact] public async Task CompletionIsLoggedOnceEvenAfterWorkerRestart()
    {
        var id=Guid.NewGuid();await Store.EnqueueAsync(id,22,"Test",1,[Message()]);
        var transport=new FakeTransport(new(MailOutcome.Accepted));await Store.ProcessNextAsync(transport);await Store.ProcessNextAsync(transport);
        Assert.Equal(1,Convert.ToInt32(await Scalar("SELECT COUNT(*) FROM user_log")));
        Assert.Contains("Verzonden: 1, mislukt: 0, totaal: 1",(string)(await Scalar("SELECT report FROM user_log LIMIT 1"))!);
        Assert.Equal(1,transport.Calls);
    }
    [QueueDatabaseFact] public async Task WaitingAndQuotaDelayDoNotCreatePrematureCompletion()
    {
        await Store.EnqueueAsync(Guid.NewGuid(),22,"Test",1,[Message()]);
        await Store.ProcessNextAsync(new FakeTransport(new(MailOutcome.TemporaryFailure,"Exceeding quota",451,true)));
        Assert.Equal(0,Convert.ToInt32(await Scalar("SELECT COUNT(*) FROM user_log")));
        _clock.Advance(TimeSpan.FromHours(1));await Store.ProcessNextAsync(new FakeTransport(new(MailOutcome.Accepted)));
        Assert.Equal(1,Convert.ToInt32(await Scalar("SELECT COUNT(*) FROM user_log")));
    }
    [QueueDatabaseFact] public async Task OnlyInvalidRecipientsAlsoGetACompletionSummary()
    {
        await Store.EnqueueAsync(Guid.NewGuid(),22,"Test",1,[new("invalid",[],"Ongeldig e-mailadres")]);
        await Store.ProcessNextAsync(new FakeTransport(new(MailOutcome.Accepted)));
        Assert.Equal(1,Convert.ToInt32(await Scalar("SELECT COUNT(*) FROM user_log")));
        Assert.Contains("invalid",(string)(await Scalar("SELECT report FROM user_log LIMIT 1"))!);
        Assert.Equal("unsuccessful",(string)(await Scalar("SELECT status FROM user_log LIMIT 1"))!);
    }
    [QueueDatabaseFact] public async Task OrphanedAcceptanceIsReportedAsReviewNotSent()
    {
        await Store.EnqueueAsync(Guid.NewGuid(),22,"Test",1,[Message()]);await Sql("UPDATE beheer_mail_message SET state='sending'");
        var transport=new FakeTransport(new(MailOutcome.Accepted));await Store.ProcessNextAsync(transport);
        Assert.Equal(0,transport.Calls);Assert.Contains("Controle nodig: 1",(string)(await Scalar("SELECT report FROM user_log LIMIT 1"))!);
    }
    [QueueDatabaseFact] public async Task AuditInsertAndCompletionMarkerAreAtomic()
    {
        var id=Guid.NewGuid();await Store.EnqueueAsync(id,22,"Test",1,[Message()]);
        await Sql("ALTER TABLE user_log MODIFY report VARCHAR(1)");
        var transport=new FakeTransport(new(MailOutcome.Accepted));
        await Store.ProcessNextAsync(transport);
        Assert.Equal(DBNull.Value,await Scalar("SELECT finished_logged_at FROM beheer_mail_campaign LIMIT 1"));
        await Sql("ALTER TABLE user_log MODIFY report TEXT");await Store.ProcessNextAsync(transport);
        Assert.Equal(1,transport.Calls);Assert.Equal(1,Convert.ToInt32(await Scalar("SELECT COUNT(*) FROM user_log")));
    }
    [QueueDatabaseFact] public async Task FailedAuditDoesNotBlockAnotherCampaignOrLoseItsRetry()
    {
        var first=Guid.NewGuid();var second=Guid.NewGuid();
        await Store.EnqueueAsync(first,22,"Broken audit",1,[new("invalid",[],"Invalid")]);
        await Store.EnqueueAsync(second,22,"Healthy campaign",1,[Message()]);
        await Sql("ALTER TABLE user_log ADD CONSTRAINT reject_one_audit CHECK(report NOT LIKE '%Broken audit%')");
        var transport=new FakeTransport(new(MailOutcome.Accepted));
        Assert.True(await Store.ProcessNextAsync(transport));
        Assert.Equal(1,transport.Calls);
        Assert.Equal(1,Convert.ToInt32(await Scalar("SELECT COUNT(*) FROM user_log")));
        await Sql("ALTER TABLE user_log DROP CONSTRAINT reject_one_audit");
        await Store.ProcessNextAsync(transport);await Store.ProcessNextAsync(transport);
        Assert.Equal(2,Convert.ToInt32(await Scalar("SELECT COUNT(*) FROM user_log")));
        Assert.Equal(1,transport.Calls);
    }
    [QueueDatabaseFact] public async Task FailedAuditBatchDoesNotStarveLaterCompletionLogs()
    {
        var store=Store;
        for(int i=1;i<=26;i++)
            await store.EnqueueAsync(Guid.ParseExact(i.ToString("x32"),"N"),22,"Broken audit",1,[new("invalid",[],"Invalid")]);
        await store.EnqueueAsync(Guid.ParseExact(new string('f',32),"N"),22,"Healthy",1,[new("invalid",[],"Invalid")]);
        await Sql("ALTER TABLE user_log ADD CONSTRAINT reject_one_audit CHECK(report NOT LIKE '%Broken audit%')");
        var transport=new FakeTransport(new(MailOutcome.Accepted));
        await store.ProcessNextAsync(transport);await store.ProcessNextAsync(transport);
        Assert.Equal(1,Convert.ToInt32(await Scalar("SELECT COUNT(*) FROM user_log")));
        Assert.Contains("Healthy",(string)(await Scalar("SELECT report FROM user_log LIMIT 1"))!);
        Assert.Equal(0,transport.Calls);
    }
    [QueueDatabaseFact] public async Task LostCommitReplyRetriesOneStoredCampaignWithoutDuplicatingMessages()
    {
        var submission=new BulkMailSubmission();var calls=0;
        var draft=new BulkMailDraft(Guid.NewGuid(),22,"Original",[Message("koor1"),Message("koor2")]);
        async Task<string> Enqueue(BulkMailDraft snapshot,uint actor)
        {
            var id=await Store.EnqueueAsync(snapshot.Id,snapshot.TemplateId,snapshot.TemplateName,actor,snapshot.Messages);
            if(++calls==1)throw new IOException("Simulated lost commit reply");
            return id;
        }
        await Assert.ThrowsAsync<IOException>(()=>submission.SubmitAsync(draft,1,Enqueue));
        await submission.SubmitAsync(null,1,Enqueue);
        Assert.Single(await Store.CampaignsAsync());
        Assert.Equal(2,(await Store.MessagesAsync(submission.CampaignId!)).Count);
    }
    [QueueDatabaseFact]
    public async Task WorkerRechecksSendFlagBetweenMessagesAndResumes()
    {
        var id = Guid.NewGuid();
        await Store.EnqueueAsync(id, 22, "Worker regression", 1, [Message("one"), Message("two")]);
        var configuration = new Microsoft.Extensions.Configuration.ConfigurationManager();
        configuration["MailQueue:Enabled"] = "true";
        configuration["MailQueue:SendEnabled"] = "false";
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport = new FakeTransport(new(MailOutcome.Accepted), async () =>
        {
            entered.TrySetResult();
            await release.Task;
        });
        using var worker = new MailQueueWorker(Store, transport,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MailQueueWorker>.Instance,
            configuration, new TestHostEnvironment());
        await worker.StartAsync(CancellationToken.None);
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(6));
            Assert.Equal(0, Volatile.Read(ref transport.Calls));
            configuration["MailQueue:SendEnabled"] = "true";
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));

            configuration["MailQueue:SendEnabled"] = "false";
            release.TrySetResult();
            await WaitForAcceptedAsync(1);
            // Allow at least one subsequent polling interval while disabled.
            await Task.Delay(TimeSpan.FromSeconds(6));
            Assert.Equal(1, Volatile.Read(ref transport.Calls));
            Assert.Single(await Store.MessagesAsync(id.ToString("N")),
                message => message.State == QueueState.Waiting);

            configuration["MailQueue:SendEnabled"] = "true";
            await WaitForAcceptedAsync(2);
            Assert.Equal(2, Volatile.Read(ref transport.Calls));
        }
        finally
        {
            release.TrySetResult();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await worker.StopAsync(timeout.Token);
        }

        async Task WaitForAcceptedAsync(int count)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while ((await Store.MessagesAsync(id.ToString("N"), timeout.Token))
                .Count(message => message.State == QueueState.Accepted) != count)
                await Task.Delay(100, timeout.Token);
        }
    }

    [QueueDatabaseFact]
    public async Task DevelopmentWorkerNeverSendsEvenWhenEnabled()
    {
        var id = Guid.NewGuid();
        await Store.EnqueueAsync(id, 22, "Development", 1, [Message()]);
        var configuration = new Microsoft.Extensions.Configuration.ConfigurationManager();
        configuration["MailQueue:Enabled"] = "true";
        configuration["MailQueue:SendEnabled"] = "true";
        configuration["Amusing:EnvironmentName"] = "Production";
        var transport = new FakeTransport(new(MailOutcome.Accepted));
        using var worker = new MailQueueWorker(Store, transport,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MailQueueWorker>.Instance,
            configuration, new TestHostEnvironment { EnvironmentName = "Development" });
        await worker.StartAsync(CancellationToken.None);
        await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, transport.Calls);
        Assert.Equal(QueueState.Waiting, (await Store.MessagesAsync(id.ToString("N"))).Single().State);
    }

    private sealed class TestHostEnvironment : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "Beheer.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; }
            = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    private sealed class TestClock:TimeProvider
    {
        private DateTimeOffset _now=new(2026,11,22,12,0,0,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow()=>_now;
        public void Advance(TimeSpan duration)=>_now+=duration;
    }
    private sealed class FakeTransport(MailAttempt result,Func<Task>? wait=null):IQueueMailTransport
    {
        public int Calls;
        public async Task<MailAttempt> SendAsync(byte[] mime,CancellationToken ct){Interlocked.Increment(ref Calls);if(wait is not null)await wait();return result;}
    }
}
