using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WordPressContract;

// Offline model. Only explicitly published groups and already reviewed image bytes belong here.
internal record Choir(int Id, string Name, int Genre, string City, string Website, string Description, byte[]? Photo);
internal record Show(TimeOnly Time, int StageNumber, string Stage, int ChoirId);
internal record Edition(DateOnly Date, int[] Participants, bool Published, Show[] Shows);

internal record Enrollment(int Id, string Name, string Genre, string City);
internal record Festival(DateOnly Date);
internal record Performance(string Time, string Podium, [property: JsonPropertyName("podium-id")] int PodiumId,
    string Group, [property: JsonPropertyName("group-id")] int GroupId, string Genre, string City);
internal record Detail(string Name, int Genre, string City, string Website, string Description, byte[]? Photo);
internal record Genre(int Id, string Name);
internal record Reply(int Status, string Json);

internal class ReadContract(DateOnly today, Edition[] editions, Choir[] choirs, Dictionary<int, string> genres)
{
    private static Reply Ok<T>(T value) => new(200, JsonSerializer.Serialize(value, JsonSerializerOptions.Web));
    private static readonly Reply Missing = new(404, """{"error":"Not found"}""");

    public Reply Get(string route) => route.Split('/') switch
    {
        ["genre"] => Ok(genres.OrderBy(g => g.Key).Select(g => new Genre(g.Key, Text(g.Value)))),
        ["group", var key] when PositiveId(key, out var id)
            && choirs.SingleOrDefault(g => g.Id == id) is { } g =>
            Ok(new Detail(Text(g.Name), g.Genre, Text(g.City), Website(g.Website),
                WebUtility.HtmlEncode(Text(g.Description)), g.Photo)),
        ["festival", var key] when Find(key) is { } e => Ok(new Festival(e.Date)),
        ["festival", "enrollments", var key] when key != "previous" && Find(key) is { } e =>
            Ok(choirs.Where(g => e.Participants.Contains(g.Id))
                .Select(g => new Enrollment(g.Id, Text(g.Name), Text(genres[g.Genre]), Text(g.City)))
                .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Id)),
        ["festival", "planning", var key] when Find(key) is { } e =>
            Ok(from show in e.Published ? e.Shows : Array.Empty<Show>()
               join choir in choirs on show.ChoirId equals choir.Id
               orderby show.Time, show.StageNumber, choir.Id
               select new Performance(show.Time.ToString("HH:mm", CultureInfo.InvariantCulture),
                   Text(show.Stage), show.StageNumber, Text(choir.Name), choir.Id,
                   Text(genres[choir.Genre]), Text(choir.City))),
        _ => Missing
    };

    private static bool PositiveId(string key, out int id) =>
        int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;

    private Edition? Find(string key) => key switch
    {
        "next" => editions.Where(e => e.Date >= today).MinBy(e => e.Date),
        "previous" => editions.Where(e => e.Date < today).MaxBy(e => e.Date),
        _ when key.Length == 4 && PositiveId(key, out var year) =>
            editions.SingleOrDefault(e => e.Date.Year == year),
        _ => null
    };

    // Omit the whole field on a suspected address, including nested URL and HTML encodings.
    private static string Text(string value)
    {
        var probe = value;
        for (var i = 0; i < 6; i++)
        {
            var decoded = WebUtility.HtmlDecode(Uri.UnescapeDataString(probe)).Normalize(NormalizationForm.FormKC);
            if (decoded.Contains('@') || decoded.Contains("mailto:", StringComparison.OrdinalIgnoreCase)
                || decoded.Contains("&commat;", StringComparison.OrdinalIgnoreCase)) return "";
            if (decoded == probe) return value;
            probe = decoded;
        }
        return "";
    }

    private static string Website(string value)
    {
        if (Text(value).Length == 0 || value.Any(char.IsWhiteSpace) || value.Contains('\\')
            || !Uri.TryCreate(value, UriKind.Absolute, out var url)
            || url.Scheme is not ("http" or "https") || url.UserInfo.Length != 0
            || !url.IsWellFormedOriginalString()) return "";
        return url.AbsoluteUri;
    }
}
