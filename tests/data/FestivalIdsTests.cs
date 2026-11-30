using Ubiquitous.Data;

namespace Ubiquitous.Data.Tests;

public sealed class FestivalIdsTests
{
    [Theory]
    [InlineData(FestivalIds.WinterSolstice)]
    [InlineData(FestivalIds.Anniversary)]
    [InlineData(7u)]
    [InlineData(9u)]
    [InlineData(10u)]
    [InlineData(12u)]
    [InlineData(20u)]
    public void ACalendarEvent_IsSeasonal(uint festival)
    {
        Assert.True(FestivalIds.IsSeasonal(festival));
    }

    [Theory]
    [InlineData(FestivalIds.None)]
    [InlineData(FestivalIds.Expansion1)]
    [InlineData(5u)]
    [InlineData(16u)]
    [InlineData(18u)]
    [InlineData(26u)]
    public void NoFestival_OrStandingContent_IsNot(uint festival)
    {
        Assert.False(FestivalIds.IsSeasonal(festival));
    }
}
