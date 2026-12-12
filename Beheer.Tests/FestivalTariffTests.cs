using Amusing.Services;
using Xunit;

namespace Beheer.Tests;

public class FestivalTariffTests
{
    [Fact]
    public void EveryParticipantCountHasExactlyOneTier()
    {
        Assert.Null(FestivalTariffService.Validate(21m, [new(1, 0m), new(15, 80.25m)]));
        Assert.NotNull(FestivalTariffService.Validate(21m, []));
        Assert.NotNull(FestivalTariffService.Validate(21m, [new(2, 60m)]));
        Assert.NotNull(FestivalTariffService.Validate(21m, [new(1, 60m), new(1, 70m)]));
        Assert.NotNull(FestivalTariffService.Validate(21m, [new(0, 60m), new(1, 70m)]));
    }

    [Fact]
    public void AmountsAndVatMustFitStorageWithoutRounding()
    {
        Assert.Null(FestivalTariffService.Validate(0m, [new(1, 0m)]));
        Assert.Null(FestivalTariffService.Validate(100m, [new(1, 99_999_999.99m)]));
        Assert.NotNull(FestivalTariffService.Validate(-1m, [new(1, 60m)]));
        Assert.NotNull(FestivalTariffService.Validate(100.01m, [new(1, 60m)]));
        Assert.NotNull(FestivalTariffService.Validate(21.001m, [new(1, 60m)]));
        Assert.NotNull(FestivalTariffService.Validate(21m, [new(1, -0.01m)]));
        Assert.NotNull(FestivalTariffService.Validate(21m, [new(1, 60.001m)]));
        Assert.NotNull(FestivalTariffService.Validate(21m, [new(1, 100_000_000m)]));
    }
}
