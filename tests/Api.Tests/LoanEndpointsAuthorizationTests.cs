using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

public class LoanEndpointsAuthorizationTests
{
    [Fact]
    public async Task GetLoans_WithoutToken_ReturnsUnauthorized()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest(42, "tenant-a", token: null);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetLoans_WithMismatchedTenantHeader_ReturnsForbidden()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest(42, "tenant-b", CreateToken("tenant-a", 1));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetLoans_WithInsufficientClearance_ReturnsNotFound()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        await WithSeededLoanAsync(factory, "tenant-a", securityClearanceLevel: 2, async loan =>
        {
            using var request = CreateRequest(
                loan.BorrowerId, "tenant-a", CreateToken("tenant-a", clearanceLevel: 1));

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        });
    }

    [Fact]
    public async Task GetLoans_ForAnotherTenantsBorrower_ReturnsNotFound()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        await WithSeededLoanAsync(factory, "tenant-b", securityClearanceLevel: 1, async loan =>
        {
            using var request = CreateRequest(
                loan.BorrowerId, "tenant-a", CreateToken("tenant-a", clearanceLevel: 2));

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        });
    }

    [Fact]
    public async Task GetLoans_WithMatchingTenantAndSufficientClearance_ReturnsLoan()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        await WithSeededLoanAsync(factory, "tenant-a", securityClearanceLevel: 2, async loan =>
        {
            using var request = CreateRequest(
                loan.BorrowerId, "tenant-a", CreateToken("tenant-a", clearanceLevel: 2));

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var loans = await response.Content.ReadFromJsonAsync<LoanSummary[]>();
            Assert.NotNull(loans);
            var returnedLoan = Assert.Single(loans);
            Assert.Equal(loan.LoanId, returnedLoan.LoanId);
        });
    }

    private static HttpRequestMessage CreateRequest(int borrowerId, string headerTenant, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/borrowers/{borrowerId}/loans");
        request.Headers.Add("X-Tenant-Id", headerTenant);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    private static string CreateToken(string tenantId, int clearanceLevel)
    {
        var claims = new[]
        {
            new Claim("tenantId", tenantId),
            new Claim("clearanceLevel", clearanceLevel.ToString())
        };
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

    private static async Task WithSeededLoanAsync(
        ApiFactory factory,
        string tenantId,
        int securityClearanceLevel,
        Func<SyntheticLoan, Task> test)
    {
        var loan = new SyntheticLoan(
            RandomNumberGenerator.GetInt32(1_000_000, int.MaxValue),
            RandomNumberGenerator.GetInt32(1_000_000, int.MaxValue));

        await using (var connection = await factory.AdminDataSource.OpenConnectionAsync())
        {
            await using (var borrowerCommand = new NpgsqlCommand(
                """
                INSERT INTO borrowers (
                    borrower_id, tenant_id, full_name, ssn_last4, state_code,
                    adjusted_gross_income, family_size)
                VALUES ($1, $2, 'Synthetic Test Borrower', '0000', 'NA', 0, 1)
                """,
                connection))
            {
                borrowerCommand.Parameters.AddWithValue(loan.BorrowerId);
                borrowerCommand.Parameters.AddWithValue(tenantId);
                await borrowerCommand.ExecuteNonQueryAsync();
            }

            await using (var loanCommand = new NpgsqlCommand(
                """
                INSERT INTO loans (
                    loan_id, borrower_id, tenant_id, loan_type, disbursement_date,
                    current_interest_rate, principal_balance, servicing_status,
                    security_clearance_level)
                VALUES ($1, $2, $3, 'DIRECT', DATE '2020-01-01', 5.000, 1000.00, 'IN_REPAYMENT', $4)
                """,
                connection))
            {
                loanCommand.Parameters.AddWithValue(loan.LoanId);
                loanCommand.Parameters.AddWithValue(loan.BorrowerId);
                loanCommand.Parameters.AddWithValue(tenantId);
                loanCommand.Parameters.AddWithValue(securityClearanceLevel);
                await loanCommand.ExecuteNonQueryAsync();
            }
        }

        try
        {
            await test(loan);
        }
        finally
        {
            await using var connection = await factory.AdminDataSource.OpenConnectionAsync();
            await using var cleanupCommand = new NpgsqlCommand(
                "DELETE FROM borrowers WHERE borrower_id = $1",
                connection);
            cleanupCommand.Parameters.AddWithValue(loan.BorrowerId);
            await cleanupCommand.ExecuteNonQueryAsync();
        }
    }

    private sealed record SyntheticLoan(int BorrowerId, int LoanId);

    private sealed class ApiFactory : WebApplicationFactory<Program>
    {
        public const string Issuer = "loan-api-tests";
        public const string Audience = "loan-api-tests";
        public const string SigningKey = "loan-api-tests-signing-key-with-at-least-32-bytes";

        private readonly string _appConnectionString = GetRequiredConnectionString("SCRA_TEST_SERVICING_DB");

        public NpgsqlDataSource AdminDataSource { get; } =
            NpgsqlDataSource.Create(GetRequiredConnectionString("SCRA_TEST_SERVICING_DB_ADMIN"));

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<NpgsqlDataSource>();
                services.AddSingleton<NpgsqlDataSource>(
                    NpgsqlDataSource.Create(_appConnectionString));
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

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                AdminDataSource.Dispose();
            }

            base.Dispose(disposing);
        }

        private static string GetRequiredConnectionString(string name) =>
            Environment.GetEnvironmentVariable(name)
            ?? throw new InvalidOperationException(
                $"Set {name} to the isolated PostgreSQL test database connection string.");
    }
}
