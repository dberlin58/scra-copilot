using System.Diagnostics;
using Npgsql;

public interface IEligibilityService
{
    Task<Result<IReadOnlyList<LoanDecision>>> EvaluateAsync(
        Caller caller, string userId, int borrowerId, DateOnly evaluationDate,
        string traceId, CancellationToken ct);
}

public sealed class EligibilityService(NpgsqlDataSource db) : IEligibilityService
{
    private const string Notice =
        "Informational only. Not legal advice. Eligibility also depends on written notice and " +
        "military orders (50 U.S.C. § 3937(b)), which this check does not model.";

    private sealed record LoanRow(
        int LoanId, string LoanType, DateOnly DisbursementDate, decimal Rate, decimal Balance,
        DateOnly? ActiveDutyStart, DateOnly? ActiveDutyEnd);

    public async Task<Result<IReadOnlyList<LoanDecision>>> EvaluateAsync(
        Caller caller, string userId, int borrowerId, DateOnly evaluationDate,
        string traceId, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();

        await using var connection = await db.OpenConnectionAsync(ct);
        // Everything below is one transaction: if any write fails, nothing is saved or returned.
        await using var transaction = await connection.BeginTransactionAsync(ct);

        await using (var setContext = new NpgsqlCommand(
            "SELECT set_config('app.tenant_id', $1, true), set_config('app.clearance_level', $2, true)",
            connection, transaction))
        {
            setContext.Parameters.Add(new NpgsqlParameter { Value = caller.TenantId });
            setContext.Parameters.Add(new NpgsqlParameter { Value = caller.ClearanceLevel.ToString() });
            await setContext.ExecuteNonQueryAsync(ct);
        }

        // borrowers has no row-level security, so go through loans (which does) and match tenant.
        var loans = new List<LoanRow>();
        await using (var query = new NpgsqlCommand(
            """
            SELECT l.loan_id, l.loan_type, l.disbursement_date, l.current_interest_rate,
                   l.principal_balance, b.active_duty_start, b.active_duty_end
            FROM loans l
            JOIN borrowers b ON b.borrower_id = l.borrower_id AND b.tenant_id = l.tenant_id
            WHERE l.tenant_id = $1 AND l.borrower_id = $2
            ORDER BY l.loan_id
            """,
            connection, transaction))
        {
            query.Parameters.Add(new NpgsqlParameter { Value = caller.TenantId });
            query.Parameters.Add(new NpgsqlParameter { Value = borrowerId });
            await using var reader = await query.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                loans.Add(new LoanRow(
                    reader.GetInt32(0), reader.GetString(1), reader.GetFieldValue<DateOnly>(2),
                    reader.GetDecimal(3), reader.GetDecimal(4),
                    reader.IsDBNull(5) ? null : reader.GetFieldValue<DateOnly>(5),
                    reader.IsDBNull(6) ? null : reader.GetFieldValue<DateOnly>(6)));
            }
        }

        // Same error whether the borrower is missing, in another tenant, or hidden by clearance.
        // Returning here leaves the transaction uncommitted, so nothing is written.
        if (loans.Count == 0)
            return Result<IReadOnlyList<LoanDecision>>.Failure(Errors.LoansNotFound);

        var decisions = new List<LoanDecision>();
        foreach (var loan in loans)
        {
            var decision = ScraRules.Evaluate(new ScraFacts(
                loan.DisbursementDate, loan.ActiveDutyStart, loan.ActiveDutyEnd, evaluationDate,
                loan.Rate, loan.Balance, loan.LoanType));
            var status = StatusText(decision.Status);

            var auditId = await InsertAuditAsync(
                connection, transaction, caller, userId, borrowerId, loan.LoanId, evaluationDate,
                status, decision, traceId, (int)clock.ElapsedMilliseconds, ct);

            if (decision.Status == ScraStatus.NeedsDocumentation)
                await InsertReviewIfNoneOpenAsync(
                    connection, transaction, caller, borrowerId, loan.LoanId, auditId, ct);

            decisions.Add(new LoanDecision(
                loan.LoanId, status, decision.CappedRate, decision.RateReduction,
                decision.Reason, decision.RuleVersion, decision.Citation, Notice));
        }

        await transaction.CommitAsync(ct);
        return Result<IReadOnlyList<LoanDecision>>.Success(decisions);
    }

    // The audit log stores this exact text; it is not the C# enum name.
    private static string StatusText(ScraStatus status) => status switch
    {
        ScraStatus.Eligible => "ELIGIBLE",
        ScraStatus.Ineligible => "INELIGIBLE",
        ScraStatus.NeedsDocumentation => "NEEDS_DOCUMENTATION",
        _ => throw new ArgumentOutOfRangeException(nameof(status))
    };

    private static async Task<long> InsertAuditAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Caller caller, string userId,
        int borrowerId, int loanId, DateOnly evaluationDate, string status, ScraDecision decision,
        string traceId, int elapsedMs, CancellationToken ct)
    {
        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO compliance_audit_logs (
                trace_id, tenant_id, agent_user_id, agent_clearance_level, borrower_id, loan_id,
                evaluation_date, decision_status, rule_set_version, cited_sections,
                prompt_tokens, completion_tokens, total_latency_ms)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, 0, 0, $11)
            RETURNING audit_id
            """,
            connection, transaction);
        insert.Parameters.Add(new NpgsqlParameter { Value = traceId });
        insert.Parameters.Add(new NpgsqlParameter { Value = caller.TenantId });
        insert.Parameters.Add(new NpgsqlParameter { Value = userId });
        insert.Parameters.Add(new NpgsqlParameter { Value = caller.ClearanceLevel });
        insert.Parameters.Add(new NpgsqlParameter { Value = borrowerId });
        insert.Parameters.Add(new NpgsqlParameter { Value = loanId });
        insert.Parameters.Add(new NpgsqlParameter { Value = evaluationDate });
        insert.Parameters.Add(new NpgsqlParameter { Value = status });
        insert.Parameters.Add(new NpgsqlParameter { Value = decision.RuleVersion });
        insert.Parameters.Add(new NpgsqlParameter { Value = decision.Citation });
        insert.Parameters.Add(new NpgsqlParameter { Value = elapsedMs });
        return (long)(await insert.ExecuteScalarAsync(ct))!;
    }

    private static async Task InsertReviewIfNoneOpenAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Caller caller,
        int borrowerId, int loanId, long auditId, CancellationToken ct)
    {
        // Serialize concurrent requests for the same loan so they cannot both add a review row.
        await using (var lockCommand = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock($1)", connection, transaction))
        {
            lockCommand.Parameters.Add(new NpgsqlParameter { Value = (long)loanId });
            await lockCommand.ExecuteNonQueryAsync(ct);
        }

        // review_queue has no loan_id, so find the loan through its audit rows.
        await using (var exists = new NpgsqlCommand(
            """
            SELECT 1
            FROM review_queue r
            JOIN compliance_audit_logs a ON a.audit_id = r.audit_id
            WHERE r.tenant_id = $1 AND a.loan_id = $2
              AND r.reason = 'NEEDS_DOCUMENTATION' AND r.status = 'OPEN'
            LIMIT 1
            """,
            connection, transaction))
        {
            exists.Parameters.Add(new NpgsqlParameter { Value = caller.TenantId });
            exists.Parameters.Add(new NpgsqlParameter { Value = loanId });
            if (await exists.ExecuteScalarAsync(ct) is not null)
                return;
        }

        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO review_queue (audit_id, tenant_id, borrower_id, reason)
            VALUES ($1, $2, $3, 'NEEDS_DOCUMENTATION')
            """,
            connection, transaction);
        insert.Parameters.Add(new NpgsqlParameter { Value = auditId });
        insert.Parameters.Add(new NpgsqlParameter { Value = caller.TenantId });
        insert.Parameters.Add(new NpgsqlParameter { Value = borrowerId });
        await insert.ExecuteNonQueryAsync(ct);
    }
}