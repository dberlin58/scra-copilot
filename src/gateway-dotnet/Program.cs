using StackExchange.Redis;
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

builder.Services.AddScoped<IEnqueueService, EnqueueService>();
builder.Services.AddScoped<ILoanService, LoanService>();
builder.Services.AddScoped<IEligibilityService, EligibilityService>();   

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


app.UseAuthentication();
app.UseAuthorization();



app.MapGet("/health", () => Results.Ok(new 
{ status = "ok" }));



// Development-only login. The server, not the caller, decides tenant and clearance.
if (app.Environment.IsDevelopment())
{
    app.MapPost("/auth/token", (TokenRequest req, IConfiguration config) =>
        DevAuth.IssueToken(req.UserName, config, jwt, signingKey)
            .ToHttp(token => Results.Ok(new { token })));
}


app.MapPost("/enqueue", async (HttpContext context, IEnqueueService enqueue, ChunkJob job) =>
    await TenantContext.GetTenant(context).Match(
        async _ => (await enqueue.EnqueueAsync(job))
            .ToHttp(length => Results.Ok(new { queued = length })),
        error => Task.FromResult(error.ToProblem())))
    .RequireAuthorization();

app.MapLoanEndpoints();
app.MapEligibilityEndpoints();       

app.Run();

//reference Program class for integration tests
public partial class Program{}


public record ChunkJob(string Text);

record TokenRequest(string UserName);
