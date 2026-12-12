extern alias beheer;

using Amusing.Mijn.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace Amusing.Mijn.Tests;

public partial class LoginTests
{
    [DatabaseFact]
    public async Task FestivalReviewFollowsEditionSettingsAndPreservesEarlierChoices()
    {
        await ReadyChoir();
        await Login();
        var service = new ChoirEnrollments(source, new FixedFestivalClock());
        await Execute("UPDATE ah_festivals SET beoordeling_beschikbaar=0 WHERE festival_id=2027");
        Assert.DoesNotContain("name=\"Input.Review\"", await client.GetStringAsync("/koor/1/inschrijven"));
        Assert.Equal(EnrollmentResult.ReviewUnavailable, await service.RegisterAsync(42,1,ValidEnrollment(),default));
        Assert.Null((await service.ViewAsync(42,1,default))!.Registration);

        await Execute("UPDATE ah_festivals SET beoordeling_beschikbaar=1,beoordelingsvraag_nl='Wilt u meedoen aan de competitie?' WHERE festival_id=2027");
        var page = await client.GetStringAsync("/koor/1/inschrijven");
        Assert.Contains("name=\"Input.Review\"", page);
        Assert.Contains("Wilt u meedoen aan de competitie?", page);
        await Execute("UPDATE mijn_taalvoorkeur SET taal='de' WHERE persoon_id=42; INSERT IGNORE INTO mijn_taalvoorkeur VALUES(42,'de')");
        var german = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/koor/1/inschrijven"));
        Assert.Contains("Möchtest du mit deinem Chor an der Bewertung teilnehmen?", german);
        await Execute("UPDATE mijn_taalvoorkeur SET taal='en' WHERE persoon_id=42; UPDATE ah_festivals SET beoordelingsvraag_en='Would you enter the competition?' WHERE festival_id=2027");
        var english = await client.GetStringAsync("/koor/1/inschrijven");
        Assert.Contains("Would you enter the competition?", english);
        var token = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(english,
            "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
        using var submitted = await client.PostAsync("/koor/1/inschrijven", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "festival-enrollment", ["__RequestVerificationToken"] = token,
            ["Input.FestivalId"] = "2027", ["Input.Headcount"] = "35", ["Input.PodiumType"] = "A",
            ["Input.Preference"] = "11", ["Input.Review"] = "true"
        }));
        Assert.Equal(System.Net.HttpStatusCode.OK, submitted.StatusCode);


        var before = (await service.ViewAsync(42,1,default))!.Registration!;
        Assert.True(before.Review);
        await Execute("UPDATE ah_festivals SET beoordeling_beschikbaar=0 WHERE festival_id=2027");
        var edit = ValidEnrollment();
        edit.Version = before.Version;
        edit.Review = false;
        Assert.Equal(EnrollmentResult.ReviewUnavailable, await service.UpdateAsync(42,1,edit,default));
        edit.Review = null;
        edit.Headcount++;
        Assert.Equal(EnrollmentResult.Saved, await service.UpdateAsync(42,1,edit,default));
        Assert.True((await service.ViewAsync(42,1,default))!.Registration!.Review);
        Assert.DoesNotContain("name=\"Input.Review\"", await client.GetStringAsync("/koor/1/inschrijven"));
    }

    [DatabaseFact]
    public async Task BeheerFestivalReviewRequiresAdminAndPreventsLostUpdates()
    {
        await Execute("INSERT INTO ah_beheer(user_id,username,role) VALUES(42,'beheer','algemeen')");
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["ConnectionStrings:DefaultConnection"] = Environment.GetEnvironmentVariable("MIJN_TEST_CONNECTION")
        }).Build();
        var service = new beheer::Amusing.Services.FestivalReviewService(
            new beheer::Amusing.Services.GenericDataService(config),
            new beheer::Amusing.Helpers.UserContextHelper(new AvailabilityAuth(), new HttpContextAccessor()));
        var readOnly = (await service.ReadAsync(2027))!;
        Assert.False(readOnly.CanEdit);
        Assert.NotNull(await service.SaveAsync(readOnly, new(false,null,null,null)));
        await Execute("UPDATE ah_beheer SET role='admin' WHERE user_id=42");
        var original = (await service.ReadAsync(2027))!;
        Assert.True(original.CanEdit);
        Assert.NotNull(await service.SaveAsync(original, new(true,new string('X',251),null,null)));
        Assert.Null(await service.SaveAsync(original, new(true,"  Wilt u deelnemen?  ",null,"Join the competition?")));
        var saved = (await service.ReadAsync(2027))!;
        Assert.Equal("Wilt u deelnemen?", saved.Settings.Dutch);
        Assert.Equal("Join the competition?", saved.Settings.English);
        Assert.NotNull(await service.SaveAsync(original, new(false,null,null,null)));
        Assert.Equal(saved, await service.ReadAsync(2027));
    }
}
