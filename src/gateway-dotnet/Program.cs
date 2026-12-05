using StackExchange.Redis;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Npgsql;


var builder = WebApplication.CreateBuilder(args);

var jwt = builder.Configuration.GetSection("Jwt");
var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt["Key"]!));

// Validate the token's issuer, audience, signature, and lifetime.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt["Issuer"],
            ValidateAudience = true,
            ValidAudience = jwt["Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            ValidateLifetime = true
        };
    });
builder.Services.AddAuthorization();


// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
    ConnectionMultiplexer.Connect(builder.Configuration["Redis:ConnectionString"] ?? "redis:6379"));

builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(
    builder.Configuration.GetConnectionString("ServicingDb")
    ?? throw new InvalidOperationException("ConnectionStrings:ServicingDb is not set.")));

var app = builder.Build();

app.Use(async (context, next) =>
{
    var tenantId = context.Request.Headers["X-Tenant-Id"].FirstOrDefault() ?? "(none)";
    context.Items["TenantId"] = tenantId; // Make the tenant available to downstream handlers.
    app.Logger.LogInformation("Request {Method} {Path} tenant={TenantId}",
        context.Request.Method, context.Request.Path, tenantId);
    await next();
});


// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

// var summaries = new[]
// {
//     "Freezing", "Bracing", "Chilly", "Cool", "Mild", "Warm", "Balmy", "Hot", "Sweltering", "Scorching"
// };

app.UseAuthentication();
app.UseAuthorization();


// app.MapGet("/weatherforecast", () =>
// {
//     var forecast =  Enumerable.Range(1, 5).Select(index =>
//         new WeatherForecast
//         (
//             DateOnly.FromDateTime(DateTime.Now.AddDays(index)),
//             Random.Shared.Next(-20, 55),
//             summaries[Random.Shared.Next(summaries.Length)]
//         ))
//         .ToArray();
//     return forecast;
// })
// .WithName("GetWeatherForecast");

app.MapGet("/health", () => Results.Ok(new 
{ status = "ok" }));



// Development-only login. The server, not the caller, decides tenant and clearance.
if (app.Environment.IsDevelopment())
{
    app.MapPost("/auth/token", (TokenRequest req, IConfiguration config) =>
    {
        var user = config.GetSection("DevUsers").GetChildren()
            .FirstOrDefault(u => u.Key == req.UserName);
        var tenantId = user?["TenantId"];
        var clearanceLevel = user?["ClearanceLevel"];
        if (string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(clearanceLevel))
        {
            return Results.Unauthorized();
        }

        var claims = new[]
        {
            new Claim("tenantId", tenantId),
            new Claim("clearanceLevel", clearanceLevel),
            new Claim(JwtRegisteredClaimNames.Sub, req.UserName),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        var creds = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: jwt["Issuer"],
            audience: jwt["Audience"],
            claims: claims,
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: creds);
        return Results.Ok(new { token = new JwtSecurityTokenHandler().WriteToken(token) });
    });
}


app.MapPost("/enqueue", async (HttpContext context, IConnectionMultiplexer redis, ChunkJob job) =>
{
    var tenantHeader = context.Request.Headers["X-Tenant-Id"];
    var headerTenantId = tenantHeader.Count == 1 ? tenantHeader[0] : null;
    var claimTenantId = context.User.FindFirst("tenantId")?.Value;
            if (string.IsNullOrWhiteSpace(headerTenantId) ||
        string.IsNullOrWhiteSpace(claimTenantId) ||
        !string.Equals(headerTenantId, claimTenantId, StringComparison.Ordinal))
    {
        return (IResult)Results.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "Forbidden",
            detail: "The request tenant is not authorized.");
    }
    var db = redis.GetDatabase();
    var payload = System.Text.Json.JsonSerializer.Serialize(job);
    var length = await db.ListRightPushAsync("chunk-jobs", payload); // Append the job and get the updated queue length.

    return (IResult)Results.Ok(new { queued = length });
}).RequireAuthorization();

app.MapLoanEndpoints();

app.Run();

public partial class Program { }

// record WeatherForecast(DateOnly Date, int TemperatureC, string? Summary)
// {
//     public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
// }

public record ChunkJob(string Text);

record TokenRequest(string UserName);
