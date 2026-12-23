using Xunit;

public class ScraRulesTests
{
    private static DateOnly D(string value) => DateOnly.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private static readonly DateOnly Start = D("2025-06-01");
    private static readonly DateOnly End = D("2026-05-31");

    // A qualifying loan; each test changes only what it is about.
    private static ScraFacts Facts() => new(
        D("2021-08-15"), Start, End, D("2025-12-01"), 6.8m, 28500m, "Direct Unsubsidized");

    // Golden borrowers, matching scripts/seed_borrowers.py, evaluated on 2026-10-01.
    [Theory]
    [InlineData("2021-08-15", "2025-06-01", 6.80, "Direct Unsubsidized", ScraStatus.Eligible)]           // 4092
    [InlineData("2024-09-01", "2024-01-15", 6.53, "Direct Subsidized", ScraStatus.Ineligible)]           // 4093
    [InlineData("2020-05-10", null, 7.05, "Direct Unsubsidized", ScraStatus.NeedsDocumentation)]         // 4094
    public void Golden_borrowers(string disbursed, string? start, double rate, string loanType, ScraStatus expected)
    {
        var facts = new ScraFacts(
            D(disbursed), start is null ? null : D(start), null, D("2026-10-01"), (decimal)rate, 20000m, loanType);

        Assert.Equal(expected, ScraRules.Evaluate(facts).Status);
    }

    [Theory]
    [InlineData("2025-05-31", ScraStatus.Ineligible)]
    [InlineData("2025-06-01", ScraStatus.Eligible)]
    [InlineData("2026-05-31", ScraStatus.Eligible)]
    [InlineData("2026-06-01", ScraStatus.Ineligible)]
    public void Evaluation_date_boundaries(string evaluation, ScraStatus expected) =>
        Assert.Equal(expected, ScraRules.Evaluate(Facts() with { EvaluationDate = D(evaluation) }).Status);

    [Theory]
    [InlineData("2025-05-31", ScraStatus.Eligible)]
    [InlineData("2025-06-01", ScraStatus.NeedsDocumentation)]
    [InlineData("2025-06-02", ScraStatus.Ineligible)]
    public void Disbursement_date_boundaries(string disbursed, ScraStatus expected) =>
        Assert.Equal(expected, ScraRules.Evaluate(Facts() with { DisbursementDate = D(disbursed) }).Status);

    [Theory]
    [InlineData(5.999, 5.999, 0)]
    [InlineData(6.000, 6.000, 0)]
    [InlineData(6.001, 6.000, 0.001)]
    [InlineData(7.600, 6.000, 1.600)]
    public void Rate_is_capped_at_six_percent(double rate, double capped, double reduction)
    {
        var decision = ScraRules.Evaluate(Facts() with { CurrentRate = (decimal)rate });

        Assert.Equal(ScraStatus.Eligible, decision.Status);
        Assert.Equal((decimal)capped, decision.CappedRate);
        Assert.Equal((decimal)reduction, decision.RateReduction);
    }

    [Fact]
    public void Leap_day_service_start_is_counted()
    {
        var facts = Facts() with
        {
            DisbursementDate = D("2024-02-28"), ActiveDutyStart = D("2024-02-29"),
            ActiveDutyEnd = null, EvaluationDate = D("2024-02-29")
        };

        Assert.Equal(ScraStatus.Eligible, ScraRules.Evaluate(facts).Status);
    }

    public static TheoryData<ScraFacts> UnclearFacts => new()
    {
        Facts() with { DisbursementDate = null },
        Facts() with { ActiveDutyStart = null },
        Facts() with { CurrentRate = null },
        Facts() with { PrincipalBalance = null },
        Facts() with { LoanType = null },
        Facts() with { ActiveDutyEnd = D("2025-05-01") },
        Facts() with { CurrentRate = -1m },
        Facts() with { PrincipalBalance = -1m },
        Facts() with { LoanType = "FFELP" },
    };

    [Theory]
    [MemberData(nameof(UnclearFacts))]
    public void Unclear_facts_go_to_review_without_amounts(ScraFacts facts)
    {
        var decision = ScraRules.Evaluate(facts);

        Assert.Equal(ScraStatus.NeedsDocumentation, decision.Status);
        Assert.Null(decision.CappedRate);
        Assert.Null(decision.RateReduction);
    }

    [Fact]
    public void Every_decision_names_its_rule_and_source()
    {
        var decision = ScraRules.Evaluate(Facts());

        Assert.Equal("scra-3937-v1", decision.RuleVersion);
        Assert.Equal("50 U.S.C. § 3937(a)(1)", decision.Citation);
    }
}
