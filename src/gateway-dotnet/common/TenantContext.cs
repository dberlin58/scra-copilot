    public sealed record Caller(string TenantId, int ClearanceLevel);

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
        
}

public static class TenantContext
{
    public static Result<string> GetTenant(HttpContext context)
    {
        var header = context.Request.Headers["X-Tenant-Id"];
        var claim = context.User.FindFirst("tenantId")?.Value;

        return header.Count == 1
        && !string.IsNullOrWhiteSpace(claim)
        && string.Equals(header[0], claim, StringComparison.Ordinal)
            ? Result<string>.Success(claim)
            : Result<string>.Failure(Errors.TenantForbidden);
    }

    public static Result<Caller> GetCaller(HttpContext context) =>
        GetTenant(context).Match(
            tenantId => int.TryParse(context.User.FindFirst("clearanceLevel")?.Value, out var level)
                ? Result<Caller>.Success(new Caller(tenantId, level))
                : Result<Caller>.Failure(Errors.ClearanceInvalid),
            error => Result<Caller>.Failure(error));
}