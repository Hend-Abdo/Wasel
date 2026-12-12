using Wasel.Api.Auth;
using Xunit;

namespace Wasel.Api.Tests;

/// <summary>
/// The password hasher is the only thing between an attacker with the database and every account, so
/// its behaviour is pinned here: a correct password verifies, a wrong one never does, two hashes of the
/// same password differ (a per-password salt), and a malformed or empty stored hash fails closed.
/// </summary>
public class PasswordHasherTests
{
    [Fact]
    public void A_correct_password_verifies()
    {
        var stored = PasswordHasher.Hash("WaselDemo!2026");
        Assert.True(PasswordHasher.Verify("WaselDemo!2026", stored));
    }

    [Theory]
    [InlineData("waseldemo!2026")]
    [InlineData("WaselDemo!202")]
    [InlineData("WaselDemo!2026 ")]
    [InlineData("")]
    public void A_wrong_password_never_verifies(string attempt)
    {
        var stored = PasswordHasher.Hash("WaselDemo!2026");
        Assert.False(PasswordHasher.Verify(attempt, stored));
    }

    [Fact]
    public void The_same_password_hashes_differently_each_time()
    {
        var first = PasswordHasher.Hash("SamePassword1");
        var second = PasswordHasher.Hash("SamePassword1");
        Assert.NotEqual(first, second);
        Assert.True(PasswordHasher.Verify("SamePassword1", first));
        Assert.True(PasswordHasher.Verify("SamePassword1", second));
    }

    [Fact]
    public void The_stored_format_records_the_algorithm_and_the_work_factor()
    {
        var parts = PasswordHasher.Hash("Format!2026").Split('$');
        Assert.Equal(4, parts.Length);
        Assert.Equal("pbkdf2-sha256", parts[0]);
        Assert.True(int.Parse(parts[1]) >= 210_000);
        Assert.NotEmpty(Convert.FromBase64String(parts[2]));
        Assert.NotEmpty(Convert.FromBase64String(parts[3]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("pbkdf2-sha256$notanumber$c2FsdA==$aGFzaA==")]
    [InlineData("pbkdf2-sha256$210000$***$***")]
    [InlineData("bcrypt$210000$c2FsdA==$aGFzaA==")]
    public void A_malformed_stored_hash_fails_closed(string? stored)
    {
        Assert.False(PasswordHasher.Verify("WaselDemo!2026", stored));
    }

    [Fact]
    public void An_empty_password_cannot_be_hashed()
    {
        Assert.ThrowsAny<ArgumentException>(() => PasswordHasher.Hash("   "));
    }
}
