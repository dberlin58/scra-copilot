public static class Errors
{
    public static readonly Error TenantForbidden = new(
        "tenant.forbidden", ErrorType.Forbidden, "Forbidden",
        "The request tenant is not authorized.");

    public static readonly Error ClearanceInvalid = new(
        "clearance.invalid", ErrorType.Forbidden, "Forbidden");

    public static readonly Error LoansNotFound = new(
        "loans.not_found", ErrorType.NotFound, "Not Found");

    public static readonly Error InvalidUser = new(
        "auth.invalid_user", ErrorType.Unauthorized, "Unauthorized");

    public static readonly Error EvaluationDateRequired = new(
        "eligibility.evaluation_date_required", ErrorType.Validation, "Bad Request",
        "evaluationDate is required.");

    public static readonly Error UserMissing = new(
        "auth.user_missing", ErrorType.Unauthorized, "Unauthorized");
}