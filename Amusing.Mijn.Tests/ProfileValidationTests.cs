using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Amusing.Mijn.Services;
using Xunit;
namespace Amusing.Mijn.Tests;
public class ProfileValidationTests
{
    [Theory]
    [InlineData("<p>Wat een leuk koor</p>", "Wat een leuk koor")]
    [InlineData("<p>Een <strong>koor</strong> &amp; orkest</p><p>Regel 2<br />Regel 3</p>", "Een koor & orkest\nRegel 2\nRegel 3")]
    [InlineData("Van 4 < 10 naar 12 > 10", "Van 4 < 10 naar 12 > 10")]
    [InlineData("<p>Hallo</p><script>alert(1)</script>", "Hallo")]
    public void DescriptionFromBeheerIsShownAsText(string stored, string expected)
        => Assert.Equal(expected, ChoirDescription.ToPlainText(stored));

    [Theory]
    [InlineData("",true)]
    [InlineData("NL91 ABNA 0417 1643 00",true)]
    [InlineData("NL90ABNA0417164300",false)]
    [InlineData("not-an-iban",false)]
    public void IbanChecksumIsValidated(string iban,bool expected)
    {
        var input=new ChoirProfileInput{Name="Koor",City="Hengelo",Country="NL",GenreId=1,Version="test",BankAccount=iban};
        input.Normalize();
        Assert.Equal(expected,Validator.TryValidateObject(input,new ValidationContext(input),new List<ValidationResult>(),true));
    }
    [Theory]
    [InlineData("nl", "Vul de koornaam in.", "Vul een geldig vast telefoonnummer in.", "Kies een niet-leeg afbeeldingsbestand.")]
    [InlineData("de", "Gib den Chornamen ein.", "Gib eine gültige Festnetznummer ein.", "Wähle eine Bilddatei, die nicht leer ist.")]
    [InlineData("en", "Enter the choir name.", "Enter a valid landline number.", "Choose an image file that is not empty.")]
    public void FormAndImageValidationUseTheSelectedLanguage(string language, string choirError, string phoneError, string imageError)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var profile = new ChoirProfileInput();
            var contact = new PersonalContactInput { FirstName = "Test", LastName = "Contact", Phone = "123" };
            var errors = new List<ValidationResult>();

            Assert.False(Validator.TryValidateObject(profile, new ValidationContext(profile), errors, true));
            Assert.Contains(errors, error => error.ErrorMessage == choirError);
            errors.Clear();
            Assert.False(Validator.TryValidateObject(contact, new ValidationContext(contact), errors, true));
            Assert.Contains(errors, error => error.ErrorMessage == phoneError);
            Assert.Equal(imageError, Assert.Throws<InvalidDataException>(() => ChoirImageProcessor.Prepare([], "foto", language)).Message);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact] public void EmptyOptionalFieldsAreSafe()
    {
        var input=new ChoirProfileInput{Name="Koor",City="Hengelo",Country="NL",GenreId=1,Version="test",BankAccount=null!,Website=null!};
        Assert.True(Validator.TryValidateObject(input,new ValidationContext(input),new List<ValidationResult>(),true));
    }
}
