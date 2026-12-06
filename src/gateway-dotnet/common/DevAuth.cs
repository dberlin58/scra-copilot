using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;

public static class DevAuth
{
    public static Result<string> IssueToken(
        string userName,
        IConfiguration config,
        IConfigurationSection jwt,
        SymmetricSecurityKey signingKey)
    {
        var user = config.GetSection("DevUsers").GetChildren()
            .FirstOrDefault(u => u.Key == userName);
        var tenantId = user?["TenantId"];
        var clearanceLevel = user?["ClearanceLevel"];

        if (string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(clearanceLevel))
        {
            return Result<string>.Failure(Errors.InvalidUser);
        }

        var claims = new[]
        {
            new Claim("tenantId", tenantId),
            new Claim("clearanceLevel", clearanceLevel),
            new Claim(JwtRegisteredClaimNames.Sub, userName),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        var creds = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: jwt["Issuer"],
            audience: jwt["Audience"],
            claims: claims,
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: creds);

        return Result<string>.Success(new JwtSecurityTokenHandler().WriteToken(token));
    }
}