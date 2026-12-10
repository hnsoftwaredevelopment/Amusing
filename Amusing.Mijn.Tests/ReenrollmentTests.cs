using Amusing.Mijn.Services;

namespace Amusing.Mijn.Tests;

public partial class LoginTests
{
    [DatabaseFact]
    public async Task UnpaidCancelledChoirCanEnrollAgainWithoutOverwritingPriorMail()
    {
        await ReadyChoir();
        var clock = new FixedFestivalClock();
        var service = new ChoirEnrollments(source, clock);
        Assert.Equal(EnrollmentResult.Saved, await service.RegisterAsync(42,1,ValidEnrollment(),default));
        await Execute("""
            UPDATE ah_inschrijvingen SET afgehaakt='2026-11-06',bevestigd='2026-11-05' WHERE festival_id=2027 AND zanggroep_id=1;
            UPDATE mijn_inschrijfmail SET verzonden=UTC_TIMESTAMP(6) WHERE soort='koor';
            INSERT INTO mijn_deelname_notas VALUES(2027,1,JSON_OBJECT('historisch',1));
            UPDATE ah_festivals SET wachtlijst=1 WHERE festival_id=2027;
            """);
        clock.Now = new(2026,11,7,12,0,0);

        Assert.True((await service.ViewAsync(42,1,default))!.CanSubmit);
        Assert.Contains(1u,(await service.ShortcutsAsync(42,default))!.Choirs);
        await Login();
        var page = await client.GetStringAsync("/koor/1/inschrijven");
        Assert.Contains("Koor opnieuw inschrijven",page);

        var results = await Task.WhenAll(service.RegisterAsync(42,1,ValidEnrollment(),default),
            service.RegisterAsync(42,1,ValidEnrollment(),default));
        Assert.Single(results,result=>result==EnrollmentResult.Saved);
        Assert.Single(results,result=>result==EnrollmentResult.AlreadyRegistered);
        var active = (await service.ViewAsync(42,1,default))!.Registration!;
        Assert.False(active.Cancelled);
        Assert.False(active.Confirmed);
        Assert.True(active.Waitlisted);

        await using var saved = source.CreateCommand("""
            SELECT COUNT(*) FROM mijn_herinschrijving_historie WHERE festival_id=2027 AND zanggroep_id=1
              AND JSON_UNQUOTE(JSON_EXTRACT(inschrijving,'$.afgehaakt'))='2026-11-06'
              AND JSON_EXTRACT(nota,'$.historisch')=1
            """);
        Assert.Equal(1, Convert.ToInt32(await saved.ExecuteScalarAsync()));
        await using var mail = source.CreateCommand("""
            SELECT COUNT(*) FROM mijn_inschrijfmail WHERE festival_id=2027 AND zanggroep_id=1 AND soort='koor'
            """);
        Assert.Equal(2, Convert.ToInt32(await mail.ExecuteScalarAsync()));
        await using var oldPending = source.CreateCommand("""
            SELECT GROUP_CONCAT(soort ORDER BY soort) FROM mijn_inschrijfmail
            WHERE gebeurtenis_id=0 AND verzonden IS NULL AND vervallen_op IS NOT NULL
            """);
        Assert.Equal("nota,organisatie,organisatie",await oldPending.ExecuteScalarAsync());
    }

    [DatabaseFact]
    public async Task CancelledChoirWithRecordedPaymentNeedsBeheerReview()
    {
        await ReadyChoir();
        var service = new ChoirEnrollments(source,new FixedFestivalClock());
        Assert.Equal(EnrollmentResult.Saved, await service.RegisterAsync(42,1,ValidEnrollment(),default));
        await Execute("UPDATE ah_inschrijvingen SET afgehaakt='2026-11-05',betaald_bedrag=20 WHERE festival_id=2027 AND zanggroep_id=1");
        Assert.False((await service.ViewAsync(42,1,default))!.CanSubmit);
        Assert.Equal(EnrollmentResult.PaymentReview,await service.RegisterAsync(42,1,ValidEnrollment(),default));
        Assert.True((await service.ViewAsync(42,1,default))!.Registration!.Cancelled);
    }
}
