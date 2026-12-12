namespace Amusing.Shared;

public sealed record FestivalReviewSettings(bool Enabled, string? Dutch, string? German, string? English)
{
    public const int MaxQuestionLength = 250;

    public string? Question(string language) => language switch
    {
        "de" => German,
        "en" => English,
        _ => Dutch
    };
}
