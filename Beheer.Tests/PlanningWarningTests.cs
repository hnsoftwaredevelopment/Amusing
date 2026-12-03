using Amusing.Services;
using Xunit;

namespace Beheer.Tests;

public sealed class PlanningWarningTests
{
    [Fact]
    public void CountsUniqueChoirsAcrossAccountsAndRoles()
    {
        PlanningWarningRole[] roles =
        [
            new(1, "Eva  de Vries", "dirigent"), new(1, "Eva de Vries", "muzikant"),
            new(2, "EVA de Vries", "muzikant"), new(3, "Eva de Vries", "dirigent"),
            new(3, "Mila de Vries", "dirigent"), new(3, "Piet van Dijk", "muzikant")
        ];

        Assert.Empty(PlanningWarnings.Find(roles.Where(role => role.GroupId != 3), 2));
        var warning = Assert.Single(PlanningWarnings.Find(roles, 3));
        Assert.Equal("Eva de Vries", warning);
    }
}
