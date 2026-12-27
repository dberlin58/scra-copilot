using Npgsql;

public static class LoanEndpoints
{
    public static void MapLoanEndpoints(this WebApplication app)
    {
        app.MapGet("/borrowers/{borrowerId:int}/loans", GetLoansAsync).RequireAuthorization();
    }

    private static async Task<IResult> GetLoansAsync(
        int borrowerId, HttpContext context, ILoanService loans, CancellationToken ct) =>
        await TenantContext.GetCaller(context).Match(
            async caller => (await loans.GetLoansAsync(caller, borrowerId, ct))
                .ToHttp(list => Results.Ok(list)),
            error => Task.FromResult(error.ToProblem()));
}

public record LoanSummary(
    int LoanId, string LoanType, DateOnly DisbursementDate,
    decimal CurrentInterestRate, decimal PrincipalBalance, string ServicingStatus);
