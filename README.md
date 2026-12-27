# SCRA Copilot
 
An AI-assisted compliance copilot for student loan servicing, starting with the Servicemembers Civil Relief Act (SCRA). The goal is a small but enterprise-style system that shows how .NET, Python, and AI fit together: a .NET gateway for auth and orchestration, a Python service for retrieval-augmented generation (RAG), and a queue and vector store between them.
 
> **Status: early development.** The platform plumbing (gateway, auth, tenant isolation, queue, worker, chunking service, Postgres schema with row-level security) is in place. The SCRA rules engine and eligibility endpoint work, without the notice and military-orders checks, and CI builds and tests every push. Real embeddings, the retrieval API, and the agent are planned and not built yet. See [Roadmap](#roadmap).
>
> **Data and scope:** built with synthetic data and public sources only. It contains no employer code, documents, or internal rules, and it is not legal advice.
 
For the target design, see [ARCHITECTURE.md](ARCHITECTURE.md). That document describes where the project is going; this README describes what runs today.
 
## Architecture (today)
 
```mermaid
flowchart LR
    Client([Client]) -->|"POST /auth/token (dev only)"| Gateway
    Client -->|"POST /enqueue (JWT)"| Gateway
    Client -->|"GET /borrowers/{id}/loans (JWT)"| Gateway
    Client -->|"POST /borrowers/{id}/scra-eligibility (JWT)"| Gateway
    Gateway[".NET gateway<br/>JWT auth, tenant checks"] -->|"push job"| Redis[(Redis<br/>chunk-jobs queue)]
    Gateway -->|"tenant + clearance set per transaction"| Pg[(PostgreSQL<br/>+ pgvector, RLS)]
    Redis -->|"blocking pop"| Worker["Python worker"]
    Worker -->|"POST /chunk"| Orchestrator["Python orchestrator<br/>FastAPI"]
    Orchestrator -.->|"planned: embeddings + retrieval"| Pg
```
 
| Component | Tech | Role |
| --- | --- | --- |
| `src/gateway-dotnet` | ASP.NET Core (.NET 10), JWT bearer auth, Npgsql | Authenticates requests, enforces tenant match, serves loan data, checks SCRA eligibility, queues work |
| `src/orchestrator-python` | Python 3.12, FastAPI, Pydantic | Text chunking and (stub) embedding endpoints; internal to the Compose network |
| `src/orchestrator-python/worker.py` | Python, Redis | Consumes queued jobs and calls the chunking endpoint |
| `redis` | Redis 7 | Job queue between the gateway and the worker |
| `db` | PostgreSQL 16 with pgvector | Borrowers, loans, policy chunks, audit log, review queue (`sql/`) |
 
## What works today
 
- **Dev login.** `POST /auth/token` takes a `userName` and issues a one-hour JWT. The server, not the caller, decides the tenant and clearance level from the `DevUsers` section of `appsettings.json`. The endpoint exists only in the Development environment. Issuer, audience, signature, and lifetime are validated on every request.
- **Tenant isolation at the gateway.** `/enqueue`, `/borrowers/{id}/loans` and `/borrowers/{id}/scra-eligibility` require a non-empty `X-Tenant-Id` header and `tenantId` claim that match exactly, including case. Missing or mismatched values return `403` without echoing tenant values.
- **Row-level security.** Postgres policies on `loans` and `policy_documents` filter by tenant and clearance level, set per transaction. The app connects as a dedicated non-superuser role, `copilot_app`, so the policies apply (`sql/02_security_rls.sql`).
- **Loan lookup.** `GET /borrowers/{id}/loans` returns a borrower's loans. A missing borrower and a borrower hidden by tenant or clearance return the same `404`.
- **SCRA eligibility check.** `POST /borrowers/{id}/scra-eligibility` applies the rules engine to each visible loan and writes an audit row per loan. Loans that need documentation are added to the review queue.
- **Async job queue.** `POST /enqueue` pushes a job onto a Redis list. The worker pops it and calls the chunker, with a 30-second timeout. Failed jobs go to `chunk-jobs:failed`.
- **Chunking service.** `POST /chunk` splits text into overlapping word windows (default 200 words, 40 overlap) with request validation, such as overlap must be smaller than chunk size.
- **Embedding stub.** `POST /embed` returns a 1536-dimension placeholder vector so downstream code can be built before a model is connected.
- **Database scripts.** `sql/` holds the schema, the security policies, and a hybrid (full-text plus vector) search function. `src/orchestrator-python/scripts/` holds a synthetic-data seed script and a policy ingestion script. A command-line search script exists. They use offline placeholder embeddings by default. The ingestion script calls Azure OpenAI if its environment variables are set (see [Ingest policy text](#ingest-policy-text)); this has not been run against Azure yet.
- **Tests.** xUnit tests for the gateway and pytest tests for the chunker (see [Tests](#tests)).
- **CI.** GitHub Actions builds the solution, runs both test suites against a fresh database, and builds the Docker images (`.github/workflows/ci.yml`).
 
## Run locally
 
Requires Docker.
 
1. Choose a local dev password for the `copilot_app` database role and set it. Docker Compose passes it to the database, which creates the role with it:
 
   ```powershell
   $env:COPILOT_APP_PASSWORD = "<choose-a-dev-password>"
   ```
 
2. Start the stack:
 
   ```bash
   docker compose up --build
   ```
 
   The SQL scripts in `sql/` run only when the database volume is empty. If you change them, remove the volume (`docker compose down -v`, which erases local data) and start again.
 
| Service | URL |
| --- | --- |
| .NET gateway | http://localhost:8080 (bound to localhost only) |
| Postgres | localhost:5432 |
| Redis | localhost:6379 |
 
The Python orchestrator is reachable only inside the Compose network.
 
### Reset the local database
 
Erases all local data, including the `scra_test` database. Set `COPILOT_APP_PASSWORD` first.
 
```powershell
docker compose down -v
docker compose up -d --build
docker compose ps    # db should show (healthy)
docker compose exec db psql -U rag -d ragdb -c "\dt" -c "\du"    # expect the copilot_app role
```
 
Reload the test data:
 
```powershell
pip install "psycopg[binary]" faker
$env:PG_CONNECTION_STRING = "postgresql://rag:ragpass@127.0.0.1:5432/ragdb?connect_timeout=10"
python src/orchestrator-python/scripts/seed_borrowers.py
```
 
Recreate the test database (only needed for `dotnet test`):
 
```powershell
docker compose exec db psql -U rag -d ragdb -c "CREATE DATABASE scra_test"
foreach ($f in "01_schema.sql","02_security_rls.sql","03_hybrid_search.sql") {
  docker compose exec db psql -U rag -d scra_test -v ON_ERROR_STOP=1 -f "/docker-entrypoint-initdb.d/$f"
}
```
 
If setup fails partway, fix the script and run `down -v` again. A restart alone won't rerun it.
 
### Ingest policy text
 
With the stack running:
 
```powershell
pip install "psycopg[binary]" openai
$env:PG_CONNECTION_STRING = "postgresql://rag:ragpass@127.0.0.1:5432/ragdb?connect_timeout=10"
python src/orchestrator-python/scripts/ingest_policies.py
```
 
For Azure embeddings, also set `AZURE_OPENAI_ENDPOINT` and `AZURE_OPENAI_API_KEY`. `AZURE_OPENAI_EMBEDDING_DEPLOYMENT` defaults to `text-embedding-3-small`. Running the script again updates existing rows.
 
A database created before the `chunk_index` column was added needs this once (or a reset, above):
 
```powershell
docker compose exec db psql -U rag -d ragdb -c "ALTER TABLE policy_documents ADD COLUMN chunk_index integer NOT NULL DEFAULT 0, DROP CONSTRAINT uq_policy_chunk, ADD CONSTRAINT uq_policy_chunk UNIQUE (tenant_id, section_citation, rule_version, chunk_index);"
```
 
### Try it
 
On Windows PowerShell, use `curl.exe` instead of `curl`, or run these in Git Bash or WSL. The `Api.http` file in `src/gateway-dotnet` has the same requests for Visual Studio or VS Code.
 
```bash
# 1. Get a dev token (users "agent" and "auditor" are defined in appsettings.json)
curl -s -X POST http://localhost:8080/auth/token \
  -H "Content-Type: application/json" \
  -d '{"userName": "agent"}'
 
# 2. Queue a chunking job (replace TOKEN with the token from step 1)
curl -s -X POST http://localhost:8080/enqueue \
  -H "Authorization: Bearer TOKEN" \
  -H "Content-Type: application/json" \
  -H "X-Tenant-Id: demo-tenant" \
  -d '{"text": "Interest on pre-service loans may be capped for servicemembers on active duty."}'
 
# 3. Watch the worker consume it
docker compose logs -f worker
 
# 4. List a borrower's loans (needs seeded data; see the seed script)
curl -s http://localhost:8080/borrowers/4092/loans \
  -H "Authorization: Bearer TOKEN" \
  -H "X-Tenant-Id: demo-tenant"
 
# 5. Check SCRA eligibility (writes an audit row; needs seeded data)
curl -s -X POST http://localhost:8080/borrowers/4092/scra-eligibility \
  -H "Authorization: Bearer TOKEN" \
  -H "X-Tenant-Id: demo-tenant" \
  -H "Content-Type: application/json" \
  -d '{"evaluationDate": "2026-10-01"}'
 
```
 
Requests without a valid token return `401`. A missing, empty, or mismatched `X-Tenant-Id` header or `tenantId` claim returns `403`.
Each eligibility check writes one audit row per loan. A `NEEDS_DOCUMENTATION` result also opens a review row, unless one is already open for that loan. Eligibility data is informational only. Not legal advice.
 
## Tests
 
```bash
# Gateway tests (xUnit)
dotnet test
 
# Chunker tests (pytest)
cd src/orchestrator-python
pip install -r requirements-dev.txt
pytest
```
 
The gateway tests for `/enqueue` and the dev login need no external services. The loan and eligibility endpoint tests run against a real Postgres database and need two environment variables that point at a **separate, throwaway database** with the `sql/` scripts applied:
 
- `SCRA_TEST_SERVICING_DB`: connection string for the `copilot_app` role, which is subject to row-level security.
- `SCRA_TEST_SERVICING_DB_ADMIN`: connection string for an admin user, which the tests use to arrange data.
 
Never point these at a database you care about.
 
## Roadmap
 
**Platform**
- [x] .NET gateway with JWT auth and tenant context
- [x] Redis queue, Python worker, FastAPI chunking service
- [x] Docker Compose for the full stack, pgvector database
- [x] Postgres schema, row-level security, and hybrid search function as init scripts
- [x] Enforce tenant match between `X-Tenant-Id` and the token claim
- [ ] Filter every query by tenant (loans done; remaining endpoints as they are built)
- [ ] Database migrations tooling (today the schema is plain init scripts)
- [ ] Move dev secrets to environment variables, then Azure Key Vault
- [ ] Result pattern for expected errors, with central exception handling (in progress)
 
**SCRA domain logic (.NET)**
- [x] Eligibility rules: active-duty dates, pre-service obligations, documentation
- [x] Interest rate cap calculation with unit tests
- [x] Synthetic borrower and loan seed data
- [ ] Notice and military-orders requirement (50 U.S.C. § 3937(b))
 
**AI (Python)**
- [ ] Real embeddings through Azure AI Foundry
- [ ] Ingest public SCRA and DoD guidance with real embeddings (a policy ingestion script exists)
- [ ] Retrieval with citations exposed through an API
- [ ] Agent that calls the .NET rules API as tools
 
**Guardrails and quality**
- [ ] Human-in-the-loop review step for flagged answers
- [x] Audit logging of eligibility decisions
- [ ] PII redaction
- [ ] Evaluation suite: grounded vs. plausible-but-wrong answers, prompt-injection tests
- [x] GitHub Actions CI (build and test)
- [ ] Linting in CI
 
**Deployment**
- [ ] Deploy to Azure (Container Apps, PostgreSQL, Key Vault)
- [ ] Architecture decision records (ADRs) and a short demo video
 
## Project layout
 
```
src/gateway-dotnet/      ASP.NET Core gateway (auth, tenant checks, loan and eligibility endpoints, queue producer)
src/orchestrator-python/ FastAPI service, Redis worker, seed and ingestion scripts, pytest tests
sql/                     Postgres schema, row-level security, hybrid search function
tests/Api.Tests/         xUnit tests for the gateway
docker-compose.yml       Local stack: gateway, orchestrator, worker, redis, pgvector
ARCHITECTURE.md          Target design (some parts not built yet)
SCRAcopilot.sln          Visual Studio .NET solution
```
 
## Configuration
 
Local development uses placeholder credentials in `appsettings.json` and `docker-compose.yml`. These are for local use only and will be replaced with environment variables and managed secrets before any deployment. The database password the services use is read from `COPILOT_APP_PASSWORD`.
 
## Why SCRA?
 
SCRA gives borrowers on active duty specific protections, including an interest rate cap on qualifying pre-service loans. It is a good test case for AI in regulated work: the rules are precise, mistakes carry real consequences, and every answer needs to be explainable and auditable. That is what this project is designed to demonstrate.