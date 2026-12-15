using System.ComponentModel.DataAnnotations;
using Amusing.Facturatie;
using Amusing.Models;
using Amusing.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Beheer.Tests;

public sealed class IbanValidationTests
{
    [Theory]
    [InlineData("nl91 abna 0417 1643 00", "NL91ABNA0417164300")]
    [InlineData("de89 3704 0044 0532 0130 00", "DE89370400440532013000")]
    [InlineData("be68 5390 0754 7034", "BE68539007547034")]
    [InlineData(" \t", "")]
    [InlineData(null, "")]
    public void NormalizesValidOptionalIban(string? input, string expected)
    {
        Assert.True(IbanValidation.TryNormalizeOptional(input, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("NL90ABNA0417164300")] // Incorrect checksum.
    [InlineData("NL12123A0123456789")] // Correct checksum, incorrect Dutch bank-code format.
    [InlineData("NL91ABNA041716430")]
    [InlineData("NL91-ABNA0417164300")]
    [InlineData("1234567890")]
    public void RejectsInvalidIban(string input) => Assert.False(IbanValidation.TryNormalizeOptional(input, out _));

    [Fact]
    public async Task BeheerRejectsAnInvalidNewChoirIbanBeforeOpeningTheDatabase()
    {
        var service = new GroupService(new GenericDataService(new ConfigurationBuilder().Build()));
        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            service.AddGroupAsync(new GroupModel { BankAccount = "NL12123A0123456789" }));
        Assert.Equal(GroupService.InvalidIbanMessage, error.Message);
    }
}
