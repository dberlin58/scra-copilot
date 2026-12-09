public sealed record Caller(string TenantId, int ClearanceLevel);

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