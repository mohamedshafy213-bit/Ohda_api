using Entities.Models.Tables;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace Service_API.Helpers;

public interface IJwtTokenGenerator
{
    (string Token, DateTime ExpiresAt) GenerateToken(User user);
}

public class JwtTokenGenerator : IJwtTokenGenerator
{
    private readonly IConfiguration _configuration;

    public JwtTokenGenerator(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public (string Token, DateTime ExpiresAt) GenerateToken(User user)
    {
        var jwtSettings = _configuration.GetSection("JwtSettings");
        var secretKey = jwtSettings["SecretKey"] ?? "SuperSecretKeyForOhdaInventoryApiSystem2026!";
        var issuer = jwtSettings["Issuer"] ?? "OhdaInventoryApi";
        var audience = jwtSettings["Audience"] ?? "OhdaInventoryUsers";
        var expiryMinutes = int.TryParse(jwtSettings["ExpiryMinutes"], out var mins) ? mins : 1440;

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        string roleStr = user.Role.ToString();
        string roleInt = ((int)user.Role).ToString();

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Role, roleStr),
            new Claim(ClaimTypes.Role, roleInt),
            new Claim("role", roleStr),
            new Claim("role", roleInt),
            new Claim("Role", roleStr),
            new Claim("sub", user.Id.ToString()),
            new Claim("nameid", user.Id.ToString()),
            new Claim("user_id", user.Id.ToString()),
            new Claim("id", user.Id.ToString())
        };

        if (!string.IsNullOrEmpty(user.Email))
        {
            claims.Add(new Claim(ClaimTypes.Email, user.Email));
        }

        if (!string.IsNullOrEmpty(user.PersonName))
        {
            claims.Add(new Claim("person_name", user.PersonName));
        }

        if (user.BranchId.HasValue)
        {
            claims.Add(new Claim("branch_id", user.BranchId.Value.ToString()));
            claims.Add(new Claim("BranchId", user.BranchId.Value.ToString()));
        }

        if (user.UserGroupId.HasValue)
        {
            claims.Add(new Claim("user_group_id", user.UserGroupId.Value.ToString()));
        }

        var expiresAt = DateTime.UtcNow.AddMinutes(expiryMinutes);

        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Expires = expiresAt,
            Issuer = issuer,
            Audience = audience,
            SigningCredentials = credentials
        };

        var tokenHandler = new JwtSecurityTokenHandler();
        var token = tokenHandler.CreateToken(tokenDescriptor);

        return (tokenHandler.WriteToken(token), expiresAt);
    }
}
