using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace WordPressContract;

public class ContractTests
{
    private static readonly byte[] Pixel = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
    private static readonly Choir Sample = new(7, "Akkoord", 3, "Hengelo", "https://example.org/koor",
        "Een <b>koor</b>", Pixel);
    private static ReadContract Fixture(Choir? sample = null) => new(new(2026, 6, 6),
        [
            new(new(2027, 6, 5), [], false, []),
            new(new(2026, 6, 6), [8, 7], false, [new(new(11, 0), 1, "Geheim", 7)]),
            new(new(2025, 6, 7), [7], true, [
                new(new(14, 30), 2, "Markt", 7), new(new(12, 0), 5, "Plein", 7)])
        ],
        [sample ?? Sample, new(8, "Zang", 3, "Almelo", "", "post@example.invalid", null)],
        new() { [3] = "Pop" });

    private static JsonElement Read(string route) =>
        JsonSerializer.Deserialize<JsonElement>(Fixture().Get(route).Json);

    [Theory]
    [InlineData("festival/next", "date")]
    [InlineData("festival/enrollments/next", "id name genre city")]
    [InlineData("festival/planning/previous", "time podium podium-id group group-id genre city")]
    [InlineData("group/7", "name genre city website description photo")]
    [InlineData("genre", "id name")]
    public void OnlyContractFields(string route, string keys)
    {
        var root = Read(route);
        JsonElement[] rows = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToArray() : [root];
        Assert.NotEmpty(rows);
        Assert.All(rows, row => Assert.Equal(keys.Split(' ').Order(), row.EnumerateObject().Select(p => p.Name).Order()));
    }

    [Fact]
    public void EditionBoundaryAndPublication()
    {
        Assert.Equal("2026-06-06", Read("festival/next").GetProperty("date").GetString());
        Assert.Equal("2025-06-07", Read("festival/previous").GetProperty("date").GetString());
        Assert.Equal("[]", Fixture().Get("festival/planning/next").Json);
        Assert.Equal("[]", Fixture().Get("festival/enrollments/2027").Json);
        var shows = Read("festival/planning/2025");
        Assert.Equal("12:00", shows[0].GetProperty("time").GetString());
        Assert.Equal(5, shows[0].GetProperty("podium-id").GetInt32());
        var groups = Read("festival/enrollments/next");
        Assert.Equal(7, groups[0].GetProperty("id").GetInt32());
        Assert.Equal(8, groups[1].GetProperty("id").GetInt32());
    }

    [Theory]
    [InlineData("post@example.invalid")]
    [InlineData("MAILTO:post@example.invalid")]
    [InlineData("post&#64;example.invalid")]
    [InlineData("post&commat;example.invalid")]
    [InlineData("post％40example.invalid")]
    [InlineData("https://example.org/?q=post%2540example.invalid")]
    [InlineData("https://post@example.invalid/")]
    [InlineData("<a href='mailto:post@example.invalid'>Mail</a>")]
    public void OmitUnsafeFieldsWithoutChangingSource(string address)
    {
        var choir = Sample with { Name = address, City = address, Website = address, Description = address };
        var api = Fixture(choir);
        foreach (var route in new[] { "group/7", "festival/enrollments/next", "festival/planning/previous" })
        {
            var json = api.Get(route).Json;
            Assert.DoesNotContain("example.invalid", json);
            Assert.DoesNotContain("post", json);
        }
        Assert.Equal(address, choir.Description);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,test")]
    [InlineData("//example.org")]
    [InlineData("ftp://example.org")]
    [InlineData("https://example.org/\"onclick=\"test")]
    public void RejectUnsafeWebsites(string value)
    {
        Assert.Contains("\"website\":\"\"", Fixture(Sample with { Website = value }).Get("group/7").Json);
    }

    [Theory]
    [InlineData("group/post@example.invalid")]
    [InlineData("group/999")]
    [InlineData("festival/1900")]
    [InlineData("festival/enrollments/previous")]
    [InlineData("festival/planning/2025/private")]
    public void NeverEchoInput(string route) =>
        Assert.Equal(new Reply(404, """{"error":"Not found"}"""), Fixture().Get(route));

    [Fact]
    public void PhotoAndMissingDetails()
    {
        var detail = Read("group/7");
        Assert.Equal(Pixel, detail.GetProperty("photo").GetBytesFromBase64());
        Assert.Equal("https://example.org/koor", detail.GetProperty("website").GetString());
        var empty = Read("group/8");
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("photo").ValueKind);
        Assert.Equal("", empty.GetProperty("description").GetString());
    }

    [Fact]
    public void OmitAddressesFromStageAndGenre()
    {
        var api = new ReadContract(new(2026, 1, 1),
            [new(new(2026, 6, 6), [7], true, [new(new(12, 0), 1, "post@example.invalid", 7)])],
            [Sample], new() { [3] = "info@example.invalid" });
        foreach (var route in new[] { "genre", "festival/enrollments/next", "festival/planning/next" })
        {
            var reply = api.Get(route);
            Assert.Equal(200, reply.Status);
            Assert.DoesNotContain("example.invalid", reply.Json);
        }
    }

    [Fact]
    public void PublicationSwitchControlsTheCurrentScheduleIndependentlyOfItsRows()
    {
        Edition[] editions = [new(new(2026, 6, 6), [7], false, [new(new(12, 0), 5, "Plein", 7)])];
        var api = new ReadContract(new(2026, 5, 1), editions, [Sample], new() { [3] = "Pop" });
        var enrollments = api.Get("festival/enrollments/next");
        Assert.Contains("Akkoord", enrollments.Json);

        foreach (var published in new[] { false, true, false })
        {
            editions[0] = editions[0] with { Published = published };
            var schedule = api.Get("festival/planning/next");
            Assert.Equal(200, schedule.Status);
            Assert.Equal(schedule, api.Get("festival/planning/2026"));
            if (published)
                Assert.Equal("Plein", JsonSerializer.Deserialize<JsonElement>(schedule.Json)[0].GetProperty("podium").GetString());
            else
                Assert.Equal("[]", schedule.Json);
            Assert.Equal(enrollments, api.Get("festival/enrollments/next"));
        }
    }

    [ReferencePluginFact]
    public async Task RenderReferenceTraits()
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("KAN27_PHP")!)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "render.php"));
        start.ArgumentList.Add(Environment.GetEnvironmentVariable("KAN27_TRAITS")!);
        using var php = Process.Start(start)!;
        var api = Fixture(Sample with { Description = "<a href='mailto:post@example.invalid'>Mail</a>" });
        string[] paths = ["festival/next", "festival/previous", "festival/enrollments/next",
            "festival/enrollments/2027", "festival/planning/previous", "festival/planning/next",
            "group/7", "group/8", "genre"];
        await php.StandardInput.WriteAsync(JsonSerializer.Serialize(paths.ToDictionary(p => p,
            p => JsonSerializer.Deserialize<JsonElement>(api.Get(p).Json))));
        php.StandardInput.Close();
        var output = php.StandardOutput.ReadToEndAsync();
        var errors = php.StandardError.ReadToEndAsync();
        await php.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(php.ExitCode == 0, await errors + await output);
        Assert.Empty(await errors);
        Assert.Equal("OK", (await output).Trim());
    }
}

public sealed class ReferencePluginFactAttribute : FactAttribute
{
    public ReferencePluginFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("KAN27_PHP") is null ||
            Environment.GetEnvironmentVariable("KAN27_TRAITS") is null)
            Skip = "Set KAN27_PHP and KAN27_TRAITS to run the offline PHP comparison.";
    }
}
