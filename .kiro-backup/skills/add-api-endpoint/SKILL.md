---
name: add-api-endpoint
description: Step-by-step workflow for adding a new endpoint to the .NET API in this repo, including auth, tenant checks, tests, and the Api.http entry. Use when adding or changing an HTTP endpoint in src/gateway-dotnet.
---

# Add an API endpoint

Follow these steps in order. Do not skip the tests or the tenant check.

1. **Define the contract.** Write request and response records. Decide the route, method, status codes, and error shapes. Keep names consistent with existing endpoints.
2. **Put logic outside the endpoint.** Create a plain class or function for the business rule. The endpoint should only validate, call it, and map the result.
3. **Secure it.** Add `.RequireAuthorization()`. Read the `tenantId` claim from the validated token and compare it with `X-Tenant-Id`. Return `403` on mismatch.
4. **Validate input.** Reject empty, oversized, and malformed values with a clear `400`.
5. **If it touches the queue or the worker,** check the JSON shape on both sides. The API serializes with PascalCase; update `worker.py` if a field changes.
6. **Write tests first or alongside.** Cover success, missing token (401), wrong tenant (403), invalid input (400), and boundary values. Make sure each test would fail if the behavior broke.
7. **Add a request to `Api.http`** so the endpoint can be tried quickly.
8. **Update the README** roadmap or "what works today" list if it changes.
9. **Verify.** Build, run tests, and if Docker is available, `docker compose up --build` and call the endpoint with a real token.
10. **Summarize.** What changed, what was verified, what was not, and anything out of scope you noticed.
