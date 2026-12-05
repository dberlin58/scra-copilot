using Npgsql;

public static class LoanEndpoints
{
    public static void MapLoanEndpoints(this WebApplication app)
    {
        app.MapGet("/borrowers/{borrowerId:int}/loans", GetLoansAsync).RequireAuthorization();
    }

    private static async Task<IResult> GetLoansAsync(
        int borrowerId, HttpContext context, NpgsqlDataSource db, CancellationToken ct)
    {
        var header = context.Request.Headers["X-Tenant-Id"];
        var tenantId = context.User.FindFirst("tenantId")?.Value;
        var clearance = context.User.FindFirst("clearanceLevel")?.Value;

        if (string.IsNullOrWhiteSpace(tenantId) ||
            header.Count != 1 ||
            !string.Equals(header[0], tenantId, StringComparison.Ordinal) ||
            !int.TryParse(clearance, out var clearanceLevel))
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Forbidden");
        }

        await using var connection = await db.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        // Transaction-local settings that the row-level security policies read.
        await using (var setContext = new NpgsqlCommand(
            "SELECT set_config('app.tenant_id', $1, true), set_config('app.clearance_level', $2, true)",
            connection, transaction))
        {
            setContext.Parameters.Add(new NpgsqlParameter { Value = tenantId });
            setContext.Parameters.Add(new NpgsqlParameter { Value = clearanceLevel.ToString() });
            await setContext.ExecuteNonQueryAsync(ct);
        }

        var loans = new List<LoanSummary>();
        await using (var query = new NpgsqlCommand(
            """
            SELECT loan_id, loan_type, disbursement_date, current_interest_rate,
                   principal_balance, servicing_status
            FROM loans
            WHERE tenant_id = $1 AND borrower_id = $2
            ORDER BY loan_id
            """,
            connection, transaction))
        {
            query.Parameters.Add(new NpgsqlParameter { Value = tenantId });
            query.Parameters.Add(new NpgsqlParameter { Value = borrowerId });
            await using var reader = await query.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                loans.Add(new LoanSummary(
                    reader.GetInt32(0), reader.GetString(1), reader.GetFieldValue<DateOnly>(2),
                    reader.GetDecimal(3), reader.GetDecimal(4), reader.GetString(5)));
            }
        }

        await transaction.CommitAsync(ct);

        // The same response whether the borrower is missing or hidden from this caller.
        return loans.Count == 0 ? Results.NotFound() : Results.Ok(loans);
    }
}

public record LoanSummary(
    int LoanId, string LoanType, DateOnly DisbursementDate,
    decimal CurrentInterestRate, decimal PrincipalBalance, string ServicingStatus);
