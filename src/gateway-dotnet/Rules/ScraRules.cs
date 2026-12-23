// SCRA interest rate limitation as pure functions: no HTTP, database or clock access.
// Source: 50 U.S.C. § 3937, https://uscode.house.gov/us/usc/t50/s3937/
// Informational only. Not legal advice.
//
// NOT modeled yet: written notice and military orders (§ 3937(b), due no later than 180 days
// after service ends) and court relief (§ 3937(c)). "Eligible" means the date and loan type
// conditions are met, not that the servicer can apply the cap without that notice.

public enum ScraStatus { Eligible, Ineligible, NeedsDocumentation }

// Nullable members are facts that may be missing. A null ActiveDutyEnd means still serving.
public sealed record ScraFacts(
    DateOnly? DisbursementDate,
    DateOnly? ActiveDutyStart,
    DateOnly? ActiveDutyEnd,
    DateOnly EvaluationDate,
    decimal? CurrentRate,        // percent, e.g. 6.8
    decimal? PrincipalBalance,
    string? LoanType);

// CappedRate and RateReduction are set only when Status is Eligible.
public sealed record ScraDecision(
    ScraStatus Status,
    decimal? CappedRate,
    decimal? RateReduction,
    string Reason,
    string RuleVersion,
    string Citation);

public static class ScraRules
{
    public const string RuleVersion = "scra-3937-v1";
    public const decimal RateCap = 6m;   // § 3937(a)(1)

    private const string CapCitation = "50 U.S.C. § 3937(a)(1)";

    // Project scope, not a statutory limit. Other types go to a person.
    private static readonly string[] ModeledLoanTypes =
        ["Direct Subsidized", "Direct Unsubsidized", "Direct PLUS"];

    public static ScraDecision Evaluate(ScraFacts facts)
    {
        if (facts is not
            {
                DisbursementDate: { } disbursed,
                ActiveDutyStart: { } start,
                CurrentRate: { } rate,
                PrincipalBalance: { } balance,
                LoanType: { } loanType
            })
            return Review("A required fact is missing.");

        if (facts.ActiveDutyEnd < start)
            return Review("Active-duty end date is before the start date.");

        if (rate < 0 || balance < 0)
            return Review("Rate or balance is negative.");

        if (!ModeledLoanTypes.Contains(loanType))
            return Review("This loan type is not modeled.");

        // Dates alone cannot show which came first, so a person decides.
        if (disbursed == start)
            return Review("Loan was disbursed on the day active duty began.");

        if (disbursed > start)
            return Ineligible("Loan was disbursed after active duty began.");

        // Start and end dates both count as days of service.
        if (facts.EvaluationDate < start || facts.EvaluationDate > facts.ActiveDutyEnd)
            return Ineligible("Evaluation date is outside the active-duty period.");

        return new(
            ScraStatus.Eligible,
            CappedRate: Math.Min(rate, RateCap),
            RateReduction: Math.Max(rate - RateCap, 0m),
            "Loan predates active duty and the evaluation date is within service.",
            RuleVersion,
            CapCitation);
    }

    private static ScraDecision Review(string reason) =>
        new(ScraStatus.NeedsDocumentation, null, null, reason, RuleVersion, CapCitation);

    private static ScraDecision Ineligible(string reason) =>
        new(ScraStatus.Ineligible, null, null, reason, RuleVersion, CapCitation);
}
