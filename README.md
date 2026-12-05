# SCRA Copilot

An AI-assisted compliance copilot for student loan servicing, starting with the Servicemembers Civil Relief Act (SCRA). The goal is a small but enterprise-style system that shows how .NET, Python, and AI fit together: a .NET API for auth and orchestration, a Python service for retrieval-augmented generation (RAG), and a queue and vector store between them.

> **Status: early development.** The platform plumbing (API, auth, queue, worker, chunking service, vector database) is in place. The SCRA rules engine, real embeddings, retrieval, and the agent are planned and not built yet. See [Roadmap](#roadmap).
>
> **Data and scope:** built with synthetic data and public sources only. It contains no employer code, documents, or internal rules, and it is not legal advice.

## Architecture

```mermaid
flowchart LR
    Client([Client]) -->|"POST /auth/token"| Gateway
    Client -->|"POST /enqueue (JWT)"| Gateway
    Gateway[".NET gateway<br/>JWT auth, tenant context"] -->|"push job"| Redis[(Redis<br/>chunk-jobs queue)]
    Redis -->|"blocking pop"| Worker["Python worker"]
    Worker -->|"POST /chunk"| Orchestrator["Python orchestrator<br/>FastAPI"]
    Orchestrator -.->|"planned: embeddings + retrieval"| Pg[(PostgreSQL<br/>+ pgvector)]
```

| Component | Tech | Role |
| --- | --- | --- |
| `src/gateway-dotnet` | ASP.NET Core (.NET 10), JWT bearer auth | Issues tenant-scoped tokens, authenticates requests, queues work |
| `src/orchestrator-python` | Python 3.12, FastAPI, Pydantic | Text chunking and (stub) embedding endpoints |
| `src/orchestrator-python/worker.py` | Python, Redis | Consumes queued jobs and calls the chunking endpoint |
| `redis` | Redis 7 | Job queue between the API and the worker |
| `db` | PostgreSQL 16 with pgvector | Vector store for document chunks (schema in progress) |

## What works today

- **Tenant-scoped authentication.** `POST /auth/token` issues a one-hour JWT carrying a `tenantId` claim. Issuer, audience, signature, and lifetime are validated.
- **Tenant context.** Each request's `X-Tenant-Id` header is captured and logged by middleware. `POST /enqueue` also requires a non-empty header and `tenantId` claim that match exactly, including case; missing or mismatched values return `403` without echoing tenant values.
- **Async job queue.** `POST /enqueue` (requires a token and matching tenant header) pushes a job onto a Redis list. The worker pops it and calls the chunker.
- **Chunking service.** `POST /chunk` splits text into overlapping word windows (default 200 words, 40 overlap) with request validation, such as overlap must be smaller than chunk size.
- **Embedding endpoint stub.** `POST /embed` returns a 1536-dimension placeholder vector so downstream code can be built before a model is connected.
- **Health checks** on both services and containerized builds for each component.

## Run locally

Requires Docker.

```bash
docker compose up --build
```

| Service | URL |
| --- | --- |
| .NET API | http://localhost:8080 |
| AI service | http://localhost:8000 (interactive docs at `/docs`) |
| Postgres | localhost:5432 |
| Redis | localhost:6379 |

### Try it

On Windows PowerShell, use `curl.exe` instead of `curl`, or run these in Git Bash or WSL.

```bash
# 1. Get a token for a tenant
curl -s -X POST http://localhost:8080/auth/token \
  -H "Content-Type: application/json" \
  -d '{"tenantId": "demo-tenant"}'

# 2. Queue a chunking job (replace TOKEN with the token from step 1)
curl -s -X POST http://localhost:8080/enqueue \
  -H "Authorization: Bearer TOKEN" \
  -H "Content-Type: application/json" \
  -H "X-Tenant-Id: demo-tenant" \
  -d '{"text": "Interest on pre-service loans may be capped for servicemembers on active duty."}'

# 3. Watch the worker consume it
docker compose logs -f worker

# 4. Call the chunker directly
curl -s -X POST http://localhost:8000/chunk \
  -H "Content-Type: application/json" \
  -d '{"text": "one two three four five six", "chunk_size": 4, "overlap": 1}'
```

Requests to `/enqueue` without a valid token return `401`. A missing or empty `X-Tenant-Id` header or `tenantId` claim, or mismatched values, returns `403`.

## Roadmap

**Platform**
- [x] .NET API with JWT auth and tenant context
- [x] Redis queue, Python worker, FastAPI chunking service
- [x] Docker Compose for the full stack, pgvector database
- [ ] Commit the vector schema (`chunks` table with `tenant_id`) and migrations
- [x] Enforce tenant match between `X-Tenant-Id` and the token claim on `/enqueue`
- [ ] Filter every query by tenant
- [ ] Move dev secrets to environment variables, then Azure Key Vault

**SCRA domain logic (.NET)**
- [ ] Eligibility rules: active-duty dates, pre-service obligations, documentation
- [ ] Interest rate cap calculation with unit tests
- [ ] Synthetic loan and servicemember dataset

**AI (Python)**
- [ ] Real embeddings through Azure AI Foundry
- [ ] Ingest public SCRA and DoD guidance, store chunks in pgvector
- [ ] Retrieval with citations
- [ ] Agent that calls the .NET rules API as tools

**Guardrails and quality**
- [ ] Human-in-the-loop review step for flagged answers
- [ ] PII redaction and audit logging
- [ ] Evaluation suite: grounded vs. plausible-but-wrong answers, prompt-injection tests
- [ ] GitHub Actions CI (build, test, lint)

**Deployment**
- [ ] Deploy to Azure (Container Apps, Azure SQL or PostgreSQL, Key Vault)
- [ ] Architecture decision records (ADRs) and a short demo video

## Project layout

```
src/gateway-dotnet/      ASP.NET Core API (auth, tenant middleware, queue producer)
src/orchestrator-python/ FastAPI service and Redis worker
docker-compose.yml       Local stack: gateway, orchestrator, worker, redis, pgvector
tests/Api.Tests/         xUnit tests for the API
SCRAcopilot.sln         Visual Studio .NET solution
```

## Configuration

Local development uses placeholder credentials set in `appsettings.json` and `docker-compose.yml`. These are for local use only and will be replaced with environment variables and managed secrets before any deployment.

## Why SCRA?

SCRA gives borrowers on active duty specific protections, including an interest rate cap on qualifying pre-service loans. It is a good test case for AI in regulated work: the rules are precise, mistakes carry real consequences, and every answer needs to be explainable and auditable. That is what this project is designed to demonstrate.
