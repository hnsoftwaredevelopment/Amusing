using System.Globalization;
using Microsoft.AspNetCore.Components.Forms;

namespace Amusing.Mijn.Services;

public static class ValidationText
{
    internal static bool Validate(EditContext context, string language)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            return context.Validate();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private static string Get(string key) => UiText.Get(key, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

    public static string RequiredChoirName => Get(nameof(RequiredChoirName));
    public static string RequiredChoirCity => Get(nameof(RequiredChoirCity));
    public static string RequiredChoirCountry => Get(nameof(RequiredChoirCountry));
    public static string RequiredChoirGenre => Get(nameof(RequiredChoirGenre));
    public static string RequiredFirstName => Get(nameof(RequiredFirstName));
    public static string RequiredLastName => Get(nameof(RequiredLastName));
    public static string InvalidHeadcount => Get(nameof(InvalidHeadcount));
    public static string RequiredStageType => Get(nameof(RequiredStageType));
    public static string RequiredStagePreference => Get(nameof(RequiredStagePreference));
    public static string ValidationLength => Get(nameof(ValidationLength));
    public static string InvalidChoirEmail => Get(nameof(InvalidChoirEmail));
    public static string InvalidChoirWebsite => Get(nameof(InvalidChoirWebsite));
    public static string InvalidChoirIban => Get(nameof(InvalidChoirIban));
    public static string InvalidLandline => Get(nameof(InvalidLandline));
    public static string InvalidMobile => Get(nameof(InvalidMobile));
}
