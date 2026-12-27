using System.Security.Claims;

public static class EligibilityEndpoints
{
    public static void MapEligibilityEndpoints(this WebApplication app)
    {
        app.MapPost("/borrowers/{borrowerId:int}/scra-eligibility", CheckEligibilityAsync)
            .RequireAuthorization();
    }

    private static async Task<IResult> CheckEligibilityAsync(
        int borrowerId, EligibilityRequest request, HttpContext context,
        IEligibilityService eligibility, CancellationToken ct) =>
        await TenantContext.GetCaller(context).Match(
            caller => EvaluateAsync(caller, borrowerId, request, context, eligibility, ct),
            error => Task.FromResult(error.ToProblem()));

    private static async Task<IResult> EvaluateAsync(
        Caller caller, int borrowerId, EligibilityRequest request, HttpContext context,
        IEligibilityService eligibility, CancellationToken ct)
    {
        // The token's "sub" claim. ASP.NET may rename it to NameIdentifier, so accept both.
        var userId = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                     ?? context.User.FindFirst("sub")?.Value;
        if (string.IsNullOrWhiteSpace(userId))
            return Errors.UserMissing.ToProblem();

        if (request.EvaluationDate is not { } evaluationDate)
            return Errors.EvaluationDateRequired.ToProblem();

        var result = await eligibility.EvaluateAsync(
            caller, userId, borrowerId, evaluationDate, context.TraceIdentifier, ct);
        return result.ToHttp(decisions => Results.Ok(decisions));
    }
}

// EvaluationDate is nullable so a missing value is a 400, not 0001-01-01.
public record EligibilityRequest(DateOnly? EvaluationDate);

// Status is ELIGIBLE, INELIGIBLE or NEEDS_DOCUMENTATION, the same text stored in the audit log.
public record LoanDecision(
    int LoanId,
    string Status,
    decimal? CappedRate,
    decimal? RateReduction,
    string Reason,
    string RuleVersion,
    string Citation,
    string Notice);