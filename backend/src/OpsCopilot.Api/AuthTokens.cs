using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using OpsCopilot.Domain;

namespace OpsCopilot.Api;

public static class AuthTokens
{
    public const string CookieName = "ops_refresh";

    public static string Access(Member member, string signingKey, int minutes = 15)
    {
        var claims = new[] { new Claim(JwtRegisteredClaimNames.Sub, member.Id.ToString()),
            new Claim("workspace", member.WorkspaceId.ToString()), new Claim(ClaimTypes.Role, member.Role) };
        var token = new JwtSecurityToken("OpsCopilot", "OpsCopilot.Web", claims, expires: DateTime.UtcNow.AddMinutes(minutes),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public static string NewRefreshToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static void SetCookie(HttpResponse response, string token, bool secure) => response.Cookies.Append(CookieName, token,
        new CookieOptions { HttpOnly = true, Secure = secure, SameSite = SameSiteMode.Strict, Path = "/api/auth", Expires = DateTimeOffset.UtcNow.AddDays(7) });
    public static void ClearCookie(HttpResponse response, bool secure) => response.Cookies.Delete(CookieName,
        new CookieOptions { HttpOnly = true, Secure = secure, SameSite = SameSiteMode.Strict, Path = "/api/auth" });
}
