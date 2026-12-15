using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Amusing.Mijn.Services;

namespace Amusing.Mijn.Tests;

public sealed class ChoirIbanValidationTests
{
    [Theory]
    [InlineData("nl")]
    [InlineData("de")]
    [InlineData("en")]
    public void InvalidNationalFormatReturnsLocalizedBankFieldError(string language)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        try
        {
            var input = new ChoirProfileInput { BankAccount = "NL12123A0123456789" };
            var result = Assert.Single(input.Validate(new ValidationContext(input)));
            Assert.Equal(nameof(ChoirProfileInput.BankAccount), Assert.Single(result.MemberNames));
            Assert.Equal(ValidationText.InvalidChoirIban, result.ErrorMessage);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
