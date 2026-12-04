using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Moq;
using StackExchange.Redis;
using Xunit;

public class EnqueueTenantIsolationTests
{
    [Fact]
    public async Task Enqueue_WithMatchingTenantHeaderAndClaim_QueuesJob()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest(CreateToken("tenant-a"));
        request.Headers.Add("X-Tenant-Id", "tenant-a");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        factory.RedisMock.Verify(
            redis => redis.GetDatabase(It.IsAny<int>(), It.IsAny<object?>()),
            Times.Once);
        factory.DatabaseMock.Verify(
            database => database.ListRightPushAsync(
                It.IsAny<RedisKey>(),
                It.IsAny<RedisValue>(),
                It.IsAny<When>(),
                It.IsAny<CommandFlags>()),
            Times.Once);
    }

    [Fact]
    public async Task Enqueue_WithMismatchedTenantHeaderAndClaim_ReturnsProblemWithoutTenantValues()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest(CreateToken("claim-private"));
        request.Headers.Add("X-Tenant-Id", "header-private");

        using var response = await client.SendAsync(request);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("header-private", body);
        Assert.DoesNotContain("claim-private", body);
        AssertRedisWasNotAccessed(factory);
    }

    [Fact]
    public async Task Enqueue_WithoutTenantHeader_ReturnsForbidden()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest(CreateToken("tenant-a"));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        AssertRedisWasNotAccessed(factory);
    }

    [Fact]
    public async Task Enqueue_WithEmptyTenantHeader_ReturnsForbidden()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest(CreateToken("tenant-a"));
        Assert.True(request.Headers.TryAddWithoutValidation("X-Tenant-Id", string.Empty));
        Assert.True(request.Headers.TryGetValues("X-Tenant-Id", out var tenantHeaderValues));
        Assert.Equal(string.Empty, Assert.Single(tenantHeaderValues));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertRedisWasNotAccessed(factory);
    }

    [Fact]
    public async Task Enqueue_WithWhitespaceTenantHeader_ReturnsForbidden()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest(CreateToken("tenant-a"));
        request.Headers.TryAddWithoutValidation("X-Tenant-Id", "  ");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertRedisWasNotAccessed(factory);
    }

    [Fact]
    public async Task Enqueue_WithoutTenantClaim_ReturnsForbidden()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest(CreateToken(null, includeTenantClaim: false));
        request.Headers.Add("X-Tenant-Id", "tenant-a");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertRedisWasNotAccessed(factory);
    }

    [Fact]
    public async Task Enqueue_WithEmptyTenantClaim_ReturnsForbidden()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest(CreateToken(string.Empty));
        request.Headers.Add("X-Tenant-Id", "tenant-a");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertRedisWasNotAccessed(factory);
    }

    [Fact]
    public async Task Enqueue_WithCaseDifferentTenantHeader_ReturnsForbidden()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest(CreateToken("tenant-a"));
        request.Headers.Add("X-Tenant-Id", "Tenant-A");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertRedisWasNotAccessed(factory);
    }

    [Fact]
    public async Task Enqueue_WithoutToken_ReturnsUnauthorized()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest(token: null);
        request.Headers.Add("X-Tenant-Id", "tenant-a");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertRedisWasNotAccessed(factory);
    }

    [Fact]
    public async Task Enqueue_WithInvalidToken_ReturnsUnauthorized()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest("not-a-valid-token");
        request.Headers.Add("X-Tenant-Id", "tenant-a");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertRedisWasNotAccessed(factory);
    }

    [Fact]
    public async Task Enqueue_WithNoTenantHeaderAndNoTenantClaim_ReturnsForbidden()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest(CreateToken(null, includeTenantClaim: false));

        using var response = await client.SendAsync(request);
   
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertRedisWasNotAccessed(factory);
    }

    private static HttpRequestMessage CreateRequest(string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/enqueue")
        {
            Content = new StringContent("{\"text\":\"sample\"}", Encoding.UTF8, "application/json")
        };

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    private static string CreateToken(string? tenantId, bool includeTenantClaim = true)
    {
        var claims = includeTenantClaim
            ? new[] { new Claim("tenantId", tenantId ?? string.Empty) }
            : Array.Empty<Claim>();
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(ApiFactory.SigningKey)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: ApiFactory.Issuer,
            audience: ApiFactory.Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static void AssertRedisWasNotAccessed(ApiFactory factory)
    {
        factory.RedisMock.Verify(
            redis => redis.GetDatabase(It.IsAny<int>(), It.IsAny<object?>()),
            Times.Never);
        factory.DatabaseMock.Verify(
            database => database.ListRightPushAsync(
                It.IsAny<RedisKey>(),
                It.IsAny<RedisValue>(),
                It.IsAny<When>(),
                It.IsAny<CommandFlags>()),
            Times.Never);
    }

    private sealed class ApiFactory : WebApplicationFactory<Program>
    {
        public const string Issuer = "api-tests";
        public const string Audience = "api-tests";
        public const string SigningKey = "api-tests-signing-key-with-at-least-32-bytes";

        public Mock<IDatabase> DatabaseMock { get; } = new();
        public Mock<IConnectionMultiplexer> RedisMock { get; } = new();

        public ApiFactory()
        {
            DatabaseMock
                .Setup(database => database.ListRightPushAsync(
                    It.IsAny<RedisKey>(),
                    It.IsAny<RedisValue>(),
                    It.IsAny<When>(),
                    It.IsAny<CommandFlags>()))
                .ReturnsAsync(1L);
            RedisMock
                .Setup(redis => redis.GetDatabase(It.IsAny<int>(), It.IsAny<object?>()))
                .Returns(DatabaseMock.Object);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IConnectionMultiplexer>();
                services.AddSingleton(RedisMock.Object);
                services.PostConfigure<JwtBearerOptions>(
                    JwtBearerDefaults.AuthenticationScheme,
                    options =>
                    {
                        options.TokenValidationParameters.ValidIssuer = Issuer;
                        options.TokenValidationParameters.ValidAudience = Audience;
                        options.TokenValidationParameters.IssuerSigningKey = new SymmetricSecurityKey(
                            Encoding.UTF8.GetBytes(SigningKey));
                    });
            });
        }
    }
}
