using System.Net;
using System.Text.RegularExpressions;

namespace Amusing.Mijn.Tests;

public partial class LoginTests
{
    [DatabaseFact]
    public async Task MemberEditsOnlyOwnLinkedContactAndRosterShowsAllSavedFields()
    {
        await Execute("UPDATE ah_personen_rollen SET rol='zanger' WHERE persoon_id=42; UPDATE ah_personen SET actief=1 WHERE persoon_id=43; INSERT INTO ah_personen_rollen VALUES(43,1,'zanger'),(43,2,'zanger')");
        await Login();
        var own = "/koor/1/personen/42/contactgegevens";
        var form = await ContactFormAsync(own);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync("/koor/1/personen/43/contactgegevens",new FormUrlEncodedContent(form))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync("/koor/2/personen/42/contactgegevens")).StatusCode);
        var saved=await client.PostAsync(own,new FormUrlEncodedContent(form));
        Assert.Equal(HttpStatusCode.Redirect,saved.StatusCode);
        var roster=await client.GetStringAsync(saved.Headers.Location);
        Assert.Contains("Nieuwe Naam",roster);
        Assert.Contains("0741234567",roster);
        Assert.Contains("0612345678",roster);
    }

    [DatabaseFact]
    public async Task SupportEditsOnlyPeopleInSelectedChoirAndRecordsActorAndTarget()
    {
        await Execute("INSERT INTO ah_beheer(user_id,username,role,PasswordHash) VALUES(42,'testbeheer','admin',@hash); UPDATE ah_personen SET email=NULL WHERE persoon_id=43; INSERT INTO ah_personen_rollen VALUES(43,2,'zanger')",originalHash);
        var login=await PostAsync("/account/beheer-inloggen",await client.GetStringAsync("/account/beheer"),new()
        {
            ["username"]="testbeheer",["password"]=Password
        });
        Assert.Equal(HttpStatusCode.Redirect,login.StatusCode);
        var path="/koor/2/personen/43/contactgegevens";
        Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync(path)).StatusCode);
        await PostAsync("/ondersteuning/koor",await client.GetStringAsync("/"),new(){["group"]="2"});
        var form=await ContactFormAsync(path);
        Assert.Equal(HttpStatusCode.NotFound,(await client.PostAsync("/koor/1/personen/42/contactgegevens",new FormUrlEncodedContent(form))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync("/koor/2/personen/42/contactgegevens",new FormUrlEncodedContent(form))).StatusCode);
        var saved=await client.PostAsync(path,new FormUrlEncodedContent(form));
        Assert.Equal(HttpStatusCode.Redirect,saved.StatusCode);
        var roster=await client.GetStringAsync(saved.Headers.Location);
        Assert.Contains("Nieuwe Naam",roster);
        Assert.Contains("0741234567",roster);
        Assert.Contains("0612345678",roster);
        await using var audit=source.CreateCommand("""
            SELECT COUNT(*) FROM mijn_audit_log WHERE action='PersonalContactChanged'
                AND actor_type='beheer' AND actor_id=42 AND group_id=2 AND target_person_id=43
            """);
        Assert.Equal(1,Convert.ToInt32(await audit.ExecuteScalarAsync()));
    }

    private async Task<Dictionary<string,string>> ContactFormAsync(string path)
    {
        var page=await client.GetStringAsync(path);
        var csrf=WebUtility.HtmlDecode(Regex.Match(page,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
        Assert.NotEmpty(csrf);
        return new()
        {
            ["_handler"]="personal-contact",["__RequestVerificationToken"]=csrf,
            ["Input.FirstName"]="Nieuwe",["Input.LastName"]="Naam",
            ["Input.Phone"]="0741234567",["Input.Mobile"]="0612345678"
        };
    }
}
