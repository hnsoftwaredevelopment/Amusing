namespace Amusing.Mijn.Services;

internal static class PlanningWarningText
{
    internal static (string Subject, string Body) Render(string language, string choir, IReadOnlyList<string> warnedNames)
    {
        var contact = warnedNames.Count > 0;
        var names = string.Join(", ", warnedNames);
        return language switch
        {
            "de" => ("Hinweis zur Festivalplanung",
                (contact ? $"Für {choir} betrifft der Hinweis folgende Chorleitungen oder Musiker: {names}. Sie sind bei mehr als zwei teilnehmenden Chören aktiv."
                         : $"Sie sind unter anderem bei {choir} und insgesamt bei mehr als zwei teilnehmenden Chören als Chorleitung oder musikalische Begleitung aktiv.") +
                " Überschneidungen lassen sich im Festivalprogramm möglicherweise nicht vermeiden. Bitte stimmen Sie sich mit den beteiligten Chören ab."),
            "en" => ("Festival scheduling notice",
                (contact ? $"This affects the following conductors or musicians from {choir}: {names}. They are involved with more than two participating choirs."
                         : $"You are involved with more than two participating choirs, including {choir}, as a conductor or musician.") +
                " The festival schedule may include overlapping performances. Please coordinate with the choirs involved."),
            _ => ("Waarschuwing festivalplanning",
                (contact ? $"Dit betreft de volgende dirigenten of muzikanten van {choir}: {names}. Zij zijn betrokken bij meer dan twee deelnemende koren."
                         : $"Je bent als dirigent of muzikant betrokken bij meer dan twee deelnemende koren, waaronder {choir}.") +
                " We kunnen overlap in het festivalprogramma niet altijd voorkomen. Stem dit af met de betrokken koren.")
        };
    }
}
