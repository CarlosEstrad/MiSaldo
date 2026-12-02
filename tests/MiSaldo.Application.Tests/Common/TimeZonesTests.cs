using MiSaldo.Application.Common;
using Xunit;
namespace MiSaldo.Application.Tests.Common;

/// <summary>Spec 07, task 2: only real IANA zones known to the system are accepted.</summary>
public class TimeZonesTests
{
    [Theory]
    [InlineData("America/Bogota")]
    [InlineData("Europe/Madrid")]
    [InlineData("Asia/Tokyo")]
    [InlineData("America/Argentina/Buenos_Aires")]
    [InlineData(" America/Bogota ")]
    public void A_known_iana_zone_is_accepted(string zone)
    {
        Assert.Equal(zone.Trim(), TimeZones.Resolve(zone));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("America/New York")]
    [InlineData("../../etc/passwd")]
    [InlineData("America/../Bogota")]
    [InlineData("SA Pacific Standard Time")]
    [InlineData("Pacific Standard Time")]
    public void Anything_else_is_refused(string? zone)
    {
        Assert.Null(TimeZones.Resolve(zone));
    }

    [Fact]
    public void A_zone_longer_than_the_column_is_refused()
    {
        Assert.Null(TimeZones.Resolve("America/" + new string('a', 60)));
    }

    [Fact]
    public void The_default_zone_is_available_on_this_host()
    {
        TimeZones.EnsureAvailable();
    }
}
