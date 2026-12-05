# SCRA Copilot: repository instructions

Portfolio project: an AI-assisted compliance copilot for student loan servicing, starting with the Servicemembers Civil Relief Act (SCRA). It shows .NET, Python, and AI working together in an enterprise-style design. It is early-stage; see README.md for status and roadmap.

## Architecture

- `src/gateway-dotnet`: ASP.NET Core on .NET 10. JWT bearer auth, tenant middleware, and `/enqueue`, which pushes jobs onto the Redis list `chunk-jobs`.
- `src/orchestrator-python`: Python 3.12, FastAPI, Pydantic. Endpoints: `/health`, `/chunk`, `/embed` (embed is a stub that returns a zero vector).
- `src/orchestrator-python/worker.py`: pops jobs from Redis and calls `/chunk`.
- Postgres with pgvector holds document chunks. Every row carries `tenant_id`.
- `docker-compose.yml` runs the full stack. Gateway on 8080; the orchestrator listens on 8000 internally.

## Commands

- Run everything: `docker compose up --build`
- Build the API: `dotnet build RagPortfolio.sln`
- Run API tests (once they exist): `dotnet test`
- Run Python tests (once they exist): `cd src/orchestrator-python && pytest`

## Rules that always apply

1. **Synthetic data and public sources only.** Never add employer code, documents, internal rules, real borrower data, or anything that looks like a real person's PII.
2. **No secrets in the repo.** Use configuration or environment variables. Existing dev placeholders stay clearly labeled as dev-only.
3. **Tenant isolation.** Every query and every job must be scoped by tenant. Never trust a tenant ID from a header without matching it to the token claim.
4. **Not legal advice.** Any user-facing answer about SCRA must cite its source and carry an informational-only notice. Never hard-code a legal rule you cannot cite.
5. **Do not weaken tests to make them pass.** If a test fails, fix the code or explain why the test is wrong. Never delete, skip, or loosen an assertion silently.
6. **Stay in scope.** Make the smallest change that does what was asked. List anything else you noticed instead of changing it.
7. **Do not invent APIs or packages.** If you are unsure a method or package exists, say so and check the docs or the installed version first.

## Conventions

- C#: nullable enabled, minimal APIs, records for request and response types, `async` all the way, no blocking calls on async code.
- Python: type hints, Pydantic models for every request and response, small modules, no global mutable state.
- JSON between services: note the API serializes `ChunkJob` with PascalCase (`Text`); the worker reads `job["Text"]`. Keep both sides in sync when changing a payload.
- Log with structured fields (tenant, request ID). Never log tokens or full document text.
- Prefer small commits with clear messages.

## Definition of done

- Builds and passes tests, with new behavior covered by tests that would fail if the behavior broke.
- README roadmap checkbox updated if a roadmap item changed.
- A short summary of what changed, what was verified, and what was not.
