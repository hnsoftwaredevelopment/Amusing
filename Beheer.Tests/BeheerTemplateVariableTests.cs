using Amusing.Services;
using Xunit;

namespace Beheer.Tests;

public class BeheerTemplateVariableTests
{
    private readonly FieldMappingService mapping = new();

    [Fact]
    public void VariablesMatchTheSelectedQueryAndCanBeReplaced()
    {
        var labels = mapping.GetAvailableLabels(
            ["Firstname", "GroupName", "Email", "Kleedkamer", "PersonId", "GroupActive", "EMAIL"]);

        Assert.Equal(["{Voornaam}", "{Groepsnaam}", "{E-mailadres}"], labels);
        Assert.Equal("{Firstname}", mapping.ReplaceLabelsWithKeys(labels[0]));
        Assert.Equal("{Email}", mapping.ReplaceLabelsWithKeys(labels[2]));
        Assert.Contains("contactpersoon", mapping.ExplainLabel(labels[2], groupRecipients: true));
        Assert.Contains("persoon", mapping.ExplainLabel(labels[2], groupRecipients: false));
    }

    [Theory]
    [InlineData("Dressingroom", "{Kleedkamer}", "kleedkamer")]
    [InlineData("Judgement", "{Beoordeling}", "beoordeling")]
    [InlineData("Volunteer", "{Vrijwilliger}", "vrijwilliger")]
    [InlineData("FullName", "{FullName}", "voornaam")]
    [InlineData("PersonEmail", "{PersonEmail}", "gekoppelde persoon")]
    [InlineData("AcapellaBattle", "{AcapellaBattle}", "a-capellabattle")]
    public void AvailableAliasesUseTheExistingTokenWithAnExplanation(string column, string token, string text)
    {
        Assert.Equal(token, Assert.Single(mapping.GetAvailableLabels([column])));
        Assert.Contains(text, mapping.ExplainLabel(token, groupRecipients: true));
    }
}
