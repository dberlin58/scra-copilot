using Npgsql;

public interface ILoanService
{
    Task<Result<IReadOnlyList<LoanSummary>>> GetLoansAsync(
        Caller caller, int borrowerId, CancellationToken ct);
}

public sealed class LoanService(NpgsqlDataSource db) : ILoanService
{
    public async Task<Result<IReadOnlyList<LoanSummary>>> GetLoansAsync(
        Caller caller, int borrowerId, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        // Transaction-local settings that the row-level security policies read.
        await using (var setContext = new NpgsqlCommand(
            "SELECT set_config('app.tenant_id', $1, true), set_config('app.clearance_level', $2, true)",
            connection, transaction))
        {
            setContext.Parameters.Add(new NpgsqlParameter { Value = caller.TenantId });
            setContext.Parameters.Add(new NpgsqlParameter { Value = caller.ClearanceLevel.ToString() });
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
            query.Parameters.Add(new NpgsqlParameter { Value = caller.TenantId });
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

        // Same error whether the borrower is missing or hidden by row-level security.
        return loans.Count == 0
            ? Result<IReadOnlyList<LoanSummary>>.Failure(Errors.LoansNotFound)
            : Result<IReadOnlyList<LoanSummary>>.Success(loans);
    }
}