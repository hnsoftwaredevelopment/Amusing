using Amusing.Services;
using Xunit;

namespace Beheer.Tests;

public sealed class BeheerActionAuthorizationTests
{
    [Theory]
    [InlineData("admin", false, true, true)]
    [InlineData("penningmeester", true, true, false)]
    [InlineData("algemeen", false, false, false)]
    [InlineData("admin,algemeen", false, true, true)]
    [InlineData("", false, false, false)]
    [InlineData("onbekend", false, false, false)]
    public void DefaultsPreserveExistingFinancialAndReviewRules(string roles, bool payment, bool tariff, bool review)
    {
        var allowed = BeheerActionAuthorization.Resolve(roles, true, new Dictionary<BeheerPermissionCell, bool>());
        Assert.Equal(payment, allowed.Contains(BeheerActionAuthorization.Payment));
        Assert.Equal(tariff, allowed.Contains(BeheerActionAuthorization.Tariff));
        Assert.Equal(review, allowed.Contains(BeheerActionAuthorization.Review));
    }

    [Fact]
    public void OverridesChangeEachActionIndependentlyAndMultipleRolesStillCannotEditPayments()
    {
        var allowed = new Dictionary<BeheerPermissionCell, bool>
        {
            [new("algemeen", BeheerActionAuthorization.Payment)] = true,
            [new("algemeen", BeheerActionAuthorization.Availability)] = false,
            [new("algemeen", BeheerActionAuthorization.PlanningExport)] = false,
            [new("admin", BeheerActionAuthorization.Review)] = false,
        };
        var general = BeheerActionAuthorization.Resolve("algemeen", false, allowed);
        Assert.Contains(BeheerActionAuthorization.Payment, general);
        Assert.Contains(BeheerActionAuthorization.Registration, general);
        Assert.DoesNotContain(BeheerActionAuthorization.Availability, general);
        Assert.DoesNotContain(BeheerActionAuthorization.PlanningExport, general);
        Assert.DoesNotContain(BeheerActionAuthorization.Waitlist, general);
        Assert.DoesNotContain(BeheerActionAuthorization.Review, BeheerActionAuthorization.Resolve("admin", true, allowed));
        Assert.DoesNotContain(BeheerActionAuthorization.Payment, BeheerActionAuthorization.Resolve("admin,algemeen", true, allowed));
    }

    [Fact]
    public void PrCanEditOnlyRegistrationDetails()
    {
        var overrides = new Dictionary<BeheerPermissionCell, bool>
        {
            [new("pr", BeheerActionAuthorization.PlanningExport)] = false
        };
        var allowed = BeheerActionAuthorization.Resolve("pr", true, overrides);
        Assert.Equal(BeheerActionAuthorization.Registration, Assert.Single(allowed));
        Assert.DoesNotContain(BeheerActionAuthorization.ForRegistrationEdit(RegistrationEditAction.Confirmation), allowed);
        Assert.DoesNotContain(BeheerActionAuthorization.ForRegistrationEdit(RegistrationEditAction.Cancellation), allowed);
    }
}
