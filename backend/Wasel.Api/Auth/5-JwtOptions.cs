using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace Wasel.Api.Auth;

/// <summary>
/// JWT settings, read from configuration or the environment. The signing key never has a compiled-in
/// default: with none set, the API generates a random key for the life of the process and says so,
/// so a deployment without WASEL_JWT_KEY cannot be mistaken for one with a shared secret.
/// </summary>
public sealed class JwtOptions
{
    public string Key { get; set; } = string.Empty;
    public string Issuer { get; set; } = "wasel-api";
    public string Audience { get; set; } = "wasel-app";
    public int ExpiryMinutes { get; set; } = 480;
    public bool GeneratedKey { get; set; }

    /// <summary>
    /// The signing key, derived to exactly 256 bits so any configured passphrase is usable and a short
    /// one cannot weaken HS256.
    /// </summary>
    public SymmetricSecurityKey SigningKey => new(SHA256.HashData(Encoding.UTF8.GetBytes(Key)));
}
