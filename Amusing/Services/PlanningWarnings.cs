using System.Text;
using System.Text.RegularExpressions;

namespace Amusing.Services;

public sealed record PlanningWarningRole(uint GroupId, string FullName, string Role);

public static class PlanningWarnings
{
    public static string NormalizeName(string name) =>
        Regex.Replace(name.Trim(), @"\s+", " ").Normalize(NormalizationForm.FormC);

    // The caller supplies active roles for participating choirs in a single edition.
    public static IReadOnlyList<string> Find(IEnumerable<PlanningWarningRole> roles, uint affectedGroupId)
    {
        return roles.Where(role => role.Role is "dirigent" or "muzikant")
            .Select(role => (role.GroupId, Name: NormalizeName(role.FullName)))
            .Where(role => role.Name.Length > 0)
            .GroupBy(role => role.Name, StringComparer.OrdinalIgnoreCase)
            .Where(person => person.Any(role => role.GroupId == affectedGroupId) &&
                person.Select(role => role.GroupId).Distinct().Take(3).Count() == 3)
            .Select(person => person.First(role => role.GroupId == affectedGroupId).Name)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
