using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace OrderProcessingEngine.IntegrationTests;

public static class TestJwtTokenGenerator
{
    public const string Issuer = "https://test-issuer.order-processing.local";
    public const string Audience = "order-processing-api";
    private const string SecretKey = "IntegrationTestSymmetricSigningKey_MustBeAtLeast32Bytes!";

    public static SymmetricSecurityKey SigningKey => new(Encoding.UTF8.GetBytes(SecretKey));

    public static string GenerateToken(Guid userId, string username, params string[] roles)
    {
        var claims = new List<Claim>
        {
            new("sub", userId.ToString()),
            new("preferred_username", username)
        };

        foreach (var role in roles)
        {
            claims.Add(new Claim("roles", role));
        }

        var credentials = new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: claims,
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
