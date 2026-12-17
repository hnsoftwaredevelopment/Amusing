using Amusing.Components;
using Amusing.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

public class RecordLinkTests
{
    [Theory]
    [InlineData(12, 0, "/Maintenance-Groups?groupId=12")]
    [InlineData(0, 23, "/Maintenance-Persons?personId=23")]
    [InlineData(0, 24, "/Maintenance-Persons?personId=24")]
    [InlineData(0, 0, null)]
    public async Task NamesUseTheLinkedRecord(long groupId, long personId, string? url)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["GroupId"] = groupId, ["PersonId"] = personId, ["Name"] = "A & B"
            });
            return (await renderer.RenderComponentAsync<RecordLink>(parameters)).ToHtmlString();
        });
        Assert.Contains("A &amp; B", html);
        if (url is null) Assert.DoesNotContain("<a ", html);
        else Assert.Contains($"href=\"{url}\"", html);
    }

    [Fact]
    public void SameNamePerformancesKeepTheirIdsAndExportText()
    {
        var row = new StageScheduleRow();
        row.SetSlot("12", "Koor", 1);
        row.SetSlot("12", "Koor", 2);
        Assert.Equal(new uint[] { 1, 2 }, row.GroupsAt("12").Select(group => group.Id));
        Assert.Equal("Koor, Koor", row["12"]);
    }
}
