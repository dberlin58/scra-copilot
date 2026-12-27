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

public class EligibilityEndpointTests
{
    [Fact]
    public async Task Post_WithoutToken_ReturnsUnauthorized()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest(42, "tenant-a", token: null);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Post_WithMismatchedTenant_ReturnsForbidden()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest(42, "tenant-b", CreateToken("tenant-a", 1));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Post_WithInsufficientClearance_ReturnsNotFoundAndWritesNothing()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        await WithSeededLoanAsync(factory, "tenant-a", securityClearanceLevel: 2, async loan =>
        {
            using var request = CreateRequest(
                loan.BorrowerId, "tenant-a", CreateToken("tenant-a", clearanceLevel: 1));

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(0, await CountAsync(factory, "compliance_audit_logs", loan.BorrowerId));
            Assert.Equal(0, await CountAsync(factory, "review_queue", loan.BorrowerId));
        });
    }

    [Fact]
    public async Task Post_ForAnotherTenantsBorrower_ReturnsNotFoundAndWritesNothing()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        await WithSeededLoanAsync(factory, "tenant-b", securityClearanceLevel: 1, async loan =>
        {
            using var request = CreateRequest(
                loan.BorrowerId, "tenant-a", CreateToken("tenant-a", clearanceLevel: 2));

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(0, await CountAsync(factory, "compliance_audit_logs", loan.BorrowerId));
            Assert.Equal(0, await CountAsync(factory, "review_queue", loan.BorrowerId));
        });
    }

    [Fact]
    public async Task Post_WithMissingEvaluationDate_ReturnsBadRequest()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        await WithSeededLoanAsync(factory, "tenant-a", securityClearanceLevel: 2, async loan =>
        {
            using var request = CreateRequest(
                loan.BorrowerId, "tenant-a", CreateToken("tenant-a", clearanceLevel: 2),
                body: new { evaluationDate = (string?)null });

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        });
    }

    [Fact]
    public async Task Post_EligibleLoan_WritesOneAuditRowAndNoReviewRow()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var scenario = new Scenario(
            DisbursementDate: new DateOnly(2021, 8, 15),
            ActiveDutyStart: new DateOnly(2025, 6, 1));

        await WithSeededLoanAsync(factory, "tenant-a", securityClearanceLevel: 1, scenario, async loan =>
        {
            using var request = CreateRequest(
                loan.BorrowerId, "tenant-a", CreateToken("tenant-a", clearanceLevel: 1));

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var decisions = await response.Content.ReadFromJsonAsync<LoanDecision[]>();
            Assert.NotNull(decisions);
            var decision = Assert.Single(decisions);
            Assert.Equal(loan.LoanId, decision.LoanId);
            Assert.Equal("ELIGIBLE", decision.Status);

            var auditCount = await CountAsync(factory, "compliance_audit_logs", loan.BorrowerId);
            Assert.Equal(1, auditCount);

            var reviewCount = await CountAsync(factory, "review_queue", loan.BorrowerId);
            Assert.Equal(0, reviewCount);
        });
    }

    [Fact]
    public async Task Post_IneligibleLoan_WritesOneAuditRowAndNoReviewRow()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var scenario = new Scenario(
            DisbursementDate: new DateOnly(2025, 9, 1),      // after service started
            ActiveDutyStart: new DateOnly(2025, 6, 1));

        await WithSeededLoanAsync(factory, "tenant-a", securityClearanceLevel: 1, scenario, async loan =>
        {
            using var request = CreateRequest(
                loan.BorrowerId, "tenant-a", CreateToken("tenant-a", clearanceLevel: 1));

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var decisions = await response.Content.ReadFromJsonAsync<LoanDecision[]>();
            Assert.NotNull(decisions);
            var decision = Assert.Single(decisions);
            Assert.Equal("INELIGIBLE", decision.Status);

            Assert.Equal(1, await CountAsync(factory, "compliance_audit_logs", loan.BorrowerId));
            Assert.Equal(0, await CountAsync(factory, "review_queue", loan.BorrowerId));
        });
    }

    [Fact]
    public async Task Post_MissingActiveDutyStart_WritesAuditAndReviewRow()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var scenario = new Scenario(
            DisbursementDate: new DateOnly(2020, 5, 10),
            ActiveDutyStart: null);

        await WithSeededLoanAsync(factory, "tenant-a", securityClearanceLevel: 1, scenario, async loan =>
        {
            using var request = CreateRequest(
                loan.BorrowerId, "tenant-a", CreateToken("tenant-a", clearanceLevel: 1));

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var decisions = await response.Content.ReadFromJsonAsync<LoanDecision[]>();
            Assert.NotNull(decisions);
            var decision = Assert.Single(decisions);
            Assert.Equal("NEEDS_DOCUMENTATION", decision.Status);

            Assert.Equal(1, await CountAsync(factory, "compliance_audit_logs", loan.BorrowerId));
            Assert.Equal(1, await CountAsync(factory, "review_queue", loan.BorrowerId));
        });
    }

    [Fact]
    public async Task Post_Twice_WritesTwoAuditRowsButOneOpenReview()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var scenario = new Scenario(
            DisbursementDate: new DateOnly(2020, 5, 10),
            ActiveDutyStart: null);

        await WithSeededLoanAsync(factory, "tenant-a", securityClearanceLevel: 1, scenario, async loan =>
        {
            // A request message cannot be sent twice, so build a new one each time.
            for (var i = 0; i < 2; i++)
            {
                using var request = CreateRequest(
                    loan.BorrowerId, "tenant-a", CreateToken("tenant-a", clearanceLevel: 1));
                using var response = await client.SendAsync(request);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            Assert.Equal(2, await CountAsync(factory, "compliance_audit_logs", loan.BorrowerId));
            Assert.Equal(1, await CountAsync(factory, "review_queue", loan.BorrowerId));
        });
    }

    [Fact]
    public async Task AppRole_CannotUpdateAuditLog()
    {
        await using var factory = new ApiFactory();
        await using var appDb = NpgsqlDataSource.Create(factory.AppConnectionString);
        await using var connection = await appDb.OpenConnectionAsync();
        // WHERE false: if the grant were wrong, this still cannot change any row.
        await using var command = new NpgsqlCommand(
            "UPDATE compliance_audit_logs SET decision_status = 'TAMPERED' WHERE false", connection);

        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());

        Assert.Equal("42501", error.SqlState);   // insufficient_privilege
    }

    private static HttpRequestMessage CreateRequest(
    int borrowerId, string headerTenant, string? token, object? body = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/borrowers/{borrowerId}/scra-eligibility")
        {
            Content = JsonContent.Create(body ?? new { evaluationDate = "2026-10-01" })
        };
        request.Headers.Add("X-Tenant-Id", headerTenant);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    private static string CreateToken(string tenantId, int clearanceLevel, string userName = "test-agent")
    {
        var claims = new[]
         {
            new Claim("tenantId", tenantId),
            new Claim("clearanceLevel", clearanceLevel.ToString()),
            new Claim(JwtRegisteredClaimNames.Sub, userName)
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
    Scenario scenario,
    Func<SyntheticLoan, Task> test)
    {
        var loan = new SyntheticLoan(
            RandomNumberGenerator.GetInt32(1_000_000, int.MaxValue),
            RandomNumberGenerator.GetInt32(1_000_000, int.MaxValue));

        await using (var connection = await factory.AdminDataSource.OpenConnectionAsync())
        {
            await using (var borrowerCommand = new NpgsqlCommand(
                """
                    INSERT INTO borrowers (borrower_id, tenant_id, full_name, ssn_last4, state_code,
                        adjusted_gross_income, family_size, active_duty_start, active_duty_end)
                    VALUES ($1, $2, 'Synthetic Test Borrower', '0000', 'NA', 0, 1, $3, $4)
                """,
                connection))
            {
                borrowerCommand.Parameters.AddWithValue(loan.BorrowerId);
                borrowerCommand.Parameters.AddWithValue(tenantId);
                borrowerCommand.Parameters.AddWithValue((object?)scenario.ActiveDutyStart ?? DBNull.Value);
                borrowerCommand.Parameters.AddWithValue((object?)scenario.ActiveDutyEnd ?? DBNull.Value);
                await borrowerCommand.ExecuteNonQueryAsync();
            }

            await using (var loanCommand = new NpgsqlCommand(
                """
                    INSERT INTO loans (loan_id, borrower_id, tenant_id, loan_type, disbursement_date,
                                        current_interest_rate, principal_balance, servicing_status, security_clearance_level)
                    VALUES ($1, $2, $3, $4, $5, $6, 1000.00, 'Repayment', $7)
                """,
                connection))
            {
                loanCommand.Parameters.AddWithValue(loan.LoanId);
                loanCommand.Parameters.AddWithValue(loan.BorrowerId);             
                loanCommand.Parameters.AddWithValue(tenantId);
                loanCommand.Parameters.AddWithValue(scenario.LoanType);
                loanCommand.Parameters.AddWithValue(scenario.DisbursementDate);    
                loanCommand.Parameters.AddWithValue(scenario.Rate);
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
            await using var cleanupAuditLogCommand = new NpgsqlCommand(
                "DELETE FROM compliance_audit_logs WHERE borrower_id = $1",
                connection);
            cleanupAuditLogCommand.Parameters.AddWithValue(loan.BorrowerId);
            await cleanupAuditLogCommand.ExecuteNonQueryAsync();
            
            await using var cleanupBorrowerCommand = new NpgsqlCommand(
                "DELETE FROM borrowers WHERE borrower_id = $1"  ,
                connection);
            cleanupBorrowerCommand.Parameters.AddWithValue(loan.BorrowerId);
            await cleanupBorrowerCommand.ExecuteNonQueryAsync();
        }
    }

    private sealed record SyntheticLoan(int BorrowerId, int LoanId);

    private sealed class ApiFactory : WebApplicationFactory<Program>
    {
        public const string Issuer = "eligibility-api-tests";
        public const string Audience = "eligibility-api-tests";
        public const string SigningKey = "eligibility-api-tests-signing-key-with-at-least-32-bytes";

        public string AppConnectionString { get; } = GetRequiredConnectionString("SCRA_TEST_SERVICING_DB");

        public NpgsqlDataSource AdminDataSource { get; } =
            NpgsqlDataSource.Create(GetRequiredConnectionString("SCRA_TEST_SERVICING_DB_ADMIN"));

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<NpgsqlDataSource>();
                services.AddSingleton<NpgsqlDataSource>(
                    NpgsqlDataSource.Create(AppConnectionString));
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

    private sealed record Scenario(
        DateOnly DisbursementDate,
        DateOnly? ActiveDutyStart,
        DateOnly? ActiveDutyEnd = null,
        decimal Rate = 6.8m,
        string LoanType = "Direct Unsubsidized");

    private static async Task<long> CountAsync(ApiFactory factory, string table, int borrowerId)
    {
        await using var connection = await factory.AdminDataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            $"SELECT count(*) FROM {table} WHERE borrower_id = $1", connection);
        command.Parameters.AddWithValue(borrowerId);
        return (long)(await command.ExecuteScalarAsync())!;
    }

private static Task WithSeededLoanAsync(
    ApiFactory factory, string tenantId, int securityClearanceLevel,
    Func<SyntheticLoan, Task> test) =>
    WithSeededLoanAsync(factory, tenantId, securityClearanceLevel, DefaultScenario(), test);

private static Scenario DefaultScenario() => new(
    DisbursementDate: DateOnly.FromDateTime(DateTime.UtcNow.AddYears(-1)),
    ActiveDutyStart: DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-6)),
    ActiveDutyEnd: DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(6)));


}
