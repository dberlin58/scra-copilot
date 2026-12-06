---
applyTo: "src/**/*.cs,src/**/*.csproj,src/**/*.json"
---

# .NET API rules

- Target .NET 10 with nullable reference types on. Do not add packages without saying why.
- Protect every business endpoint with `.RequireAuthorization()`. Only `/health` and `/auth/token` may be anonymous, and `/auth/token` is dev-only.
- Read the tenant from the validated token claim `tenantId`. Compare it to `X-Tenant-Id` and return `403` on mismatch.
- Use request and response records, validate input, and return `Results.Problem` or typed results with correct status codes.
- Put business rules in plain classes (for example `ScraRateCap`) with no HTTP dependencies, so they can be unit tested.
- Do not put configuration secrets in `appsettings.json`. Bind options from configuration and read secrets from environment variables.
- Add or update an entry in `Api.http` for every new endpoint.
- Remove template leftovers when you see them (for example `/weatherforecast`) and tell the user.
- Tests: xUnit, one assertion theme per test, names that state behavior. Cover boundary dates and amounts for any rule code.
