using MiSaldo.Application.Common;
using Xunit;
namespace MiSaldo.Application.Tests.Common;

/// <summary>Spec 07, task 4: a notice names the new address only masked (design H11).</summary>
public class EmailMaskTests
{
    [Theory]
    [InlineData("ana.nueva@gmail.com", "a***@gmail.com")]
    [InlineData("  Luis@example.org ", "L***@example.org")]
    [InlineData("x@misaldo.co", "x***@misaldo.co")]
    public void Only_the_first_letter_and_the_domain_are_shown(string email, string masked)
    {
        Assert.Equal(masked, EmailMask.Mask(email));
    }

    [Theory]
    [InlineData("")]
    [InlineData("no-at-sign")]
    [InlineData("@example.com")]
    [InlineData("ana@")]
    public void Something_that_is_not_an_address_shows_nothing(string email)
    {
        Assert.Equal("***", EmailMask.Mask(email));
    }
}
