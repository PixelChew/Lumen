using Xunit;

namespace Lumen.Services.Tests;

public sealed class GreetingTests
{
    [Theory]
    [InlineData(0, 0, "Good evening")]
    [InlineData(4, 59, "Good evening")]
    [InlineData(5, 0, "Good morning")]
    [InlineData(11, 59, "Good morning")]
    [InlineData(12, 0, "Good afternoon")]
    [InlineData(17, 59, "Good afternoon")]
    [InlineData(18, 0, "Good evening")]
    [InlineData(23, 59, "Good evening")]
    public void ReturnsExpectedGreetingForTimeOnly(int hour, int minute, string expected)
    {
        Assert.Equal(expected, Greeting.ForTime(new TimeOnly(hour, minute)));
    }

    [Fact]
    public void UsesWallClockHourForDateTimeAndDateTimeOffset()
    {
        Assert.Equal("Good morning", Greeting.ForTime(new DateTime(2026, 12, 28, 9, 15, 0)));
        Assert.Equal("Good afternoon", Greeting.ForTime(new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.FromHours(11))));
        Assert.Equal("Good evening", Greeting.ForTime(new DateTimeOffset(2026, 12, 28, 20, 30, 0, TimeSpan.FromHours(-5))));
    }
}
