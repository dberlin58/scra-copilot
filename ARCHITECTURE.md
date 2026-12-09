# Student Loan Compliance & Servicing Copilot — Target Architecture

> **Status: target design.** This document describes where the project is going; the [README](README.md) describes what runs today. Built so far: the .NET gateway with JWT auth and tenant checks, the Postgres schema with row-level security, a hybrid search SQL function, the Redis queue and worker, and a chunking service. Not built yet: the rules engine, the LangGraph agent, PII redaction, real embeddings, audit logging, and Azure deployment.

**Stack:** .NET 10 ASP.NET Core gateway · Python FastAPI/LangGraph orchestrator · PostgreSQL 16 + pgvector (relational + vector + full-text in one store) · Azure OpenAI · Bicep IaC.

## Design decisions

1. **Deterministic decision layer.** Eligibility status and all arithmetic (e.g., SCRA rate-cap adjustment) are computed by versioned rules code/tools, never by the LLM. The LLM retrieves, explains, and cites.
2. **.NET 10 gateway** for auth, tenant checks, and audit.
3. **Local development.** docker-compose includes a database service using the `pgvector/pgvector:pg16` image, so the full data layer runs locally.
4. **Row-level security** on both `policy_documents` and `loans`, with explicitly named constraints and no superuser-bypass concession in the policy design (the app connects as a non-owner role; `FORCE ROW LEVEL SECURITY` is set).
5. **Human review queue.** `NEEDS_DOCUMENTATION` and all exception outcomes land in a review queue; no automated denial path exists.
6. **Cost guardrails.** Per-query token caps and a monthly budget alert are part of the design, not an afterthought.
7. **Zero-trust consistency.** Azure OpenAI honors the same private-access toggle as the database.
8. **Phasing.** Phase 1 = agent compliance copilot (this document's build scope). Phase 2 = borrower modes. Phase 3 = forms & submission pipeline.
9. **PostgreSQL + pgvector data layer** (rationale in §8 / ADR-002). Azure SQL is documented as the enterprise variant.

## 1. Product scope and phases

**Phase 1 — Agent compliance copilot (build now).** Servicing agents ask compliance/eligibility questions against a borrower's record ("Verify SCRA 6% interest rate cap eligibility for Borrower #4092 as of 2026-10-01"). Output is direct, structured, and cited — agent tone, not consumer chat. Every decision is audit-logged.

**Phase 2 — Borrower modes (designed, not built).** (a) Anonymous: general eligibility information and options for federal Direct Loans, no personal data. (b) Authenticated borrower: the same engine scoped to the borrower's own loans via borrower-level authorization, conversational tone, plain-language explanations.

**Phase 3 — Forms & submission pipeline (designed, not built).** Form retrieval, assisted completion, electronic submission, and straight-through processing **only** for applications that meet all deterministic rules with no documentation outstanding. Exceptions route to the human review queue. Denials are never fully automated.

**Scope guardrail:** federal Direct Loans (Title IV) only. Private loans are out of scope — lender rules are not public and cannot be grounded.

## 2. Repository structure

Planned layout. Today the repository contains `src/gateway-dotnet`, `src/orchestrator-python`, `sql/`, `tests/Api.Tests`, and `docker-compose.yml`; the other files and folders are planned.

```
student-loan-compliance-copilot/
├── .github/workflows/ai-eval-ci.yml        # RAGAS & grounding eval in CI
├── docs/
│   ├── ARCHITECTURE.md                     # this document
│   ├── SCOPING_AND_ROI.md                  # business case (handle-time figures are TARGETS)
│   ├── EVALUATION_REPORT.md                # benchmark results
│   ├── SECURITY_MODEL.md                   # Entra ID, Postgres RLS, Presidio, zero-trust
│   └── adr/
│       ├── 001-hybrid-dotnet-python.md
│       ├── 002-postgres-pgvector-over-azure-sql.md
│       └── 003-deterministic-decision-layer.md
├── infra/
│   ├── main.bicep                          # Bicep IaC, private-access toggle
│   └── parameters.dev.json
├── src/
│   ├── gateway-dotnet/                     # .NET 10 ASP.NET Core: auth, RBAC, audit, rate limit
│   │   ├── Controllers/ComplianceController.cs
│   │   ├── Middleware/AuditLoggingMiddleware.cs
│   │   └── Services/AiOrchestratorClient.cs
│   └── orchestrator-python/                # FastAPI (internal ingress only)
│       ├── app/
│       │   ├── main.py
│       │   ├── agent.py                    # deterministic LangGraph workflow
│       │   ├── rules_engine.py             # versioned eligibility rules + calculations
│       │   ├── pii_guard.py                # Microsoft Presidio scrubber
│       │   ├── schemas.py                  # Pydantic structured outputs
│       │   └── tools/
│       │       ├── sql_lookup.py           # parameterized borrower/loan queries
│       │       └── hybrid_search.py        # tsvector rank + pgvector cosine + temporal filter
│       ├── scripts/
│       │   ├── seed_borrowers.py           # Faker, 10,000+ synthetic borrowers
│       │   └── ingest_policies.py          # Docling / Document Intelligence parsing
│       └── tests/
│           ├── golden_dataset.json         # 50 SCRA / IDR / PSLF / CFPB cases
│           └── evaluation/eval.py          # faithfulness & context recall
├── sql/
│   ├── 01_schema.sql                       # Borrowers, Loans, PolicyDocuments, AuditLogs, ReviewQueue
│   ├── 02_security_rls.sql                 # Postgres RLS policies: PolicyDocuments AND Loans
│   └── 03_hybrid_search.sql                # RRF hybrid temporal search (SQL function)
└── docker-compose.yml                      # gateway + orchestrator + pgvector/pgvector:pg16
```

## 3. High-level architecture (target C4 container view)

```mermaid
flowchart TB
    subgraph ClientLayer ["Client Layer"]
        UI["Servicing Agent Portal<br/>(React / TypeScript)"]
    end
    subgraph AzureVNet ["Azure Virtual Network (Zero-Trust)"]
        subgraph ContainerApps ["Azure Container Apps Environment"]
            Gateway[".NET 10 Enterprise API Gateway<br/>(ASP.NET Core, Entra ID JWT, Rate Limiting, Audit)"]
            Orchestrator["Python AI Orchestrator<br/>(FastAPI, LangGraph, Rules Engine, Presidio)"]
        end
        subgraph DataLayer ["Data & Retrieval Layer (Private Access)"]
            PG[("Azure Database for PostgreSQL Flexible Server<br/>Relational State + pgvector(1536) + RLS")]
        end
    end
    subgraph AzureAIServices ["Azure AI & Governance (Managed Identity)"]
        AOAI["Azure OpenAI Service<br/>(GPT-4o + text-embedding-3-small)"]
        DocIntel["Azure AI Document Intelligence<br/>(Regulatory PDF Parsing)"]
        Safety["Azure AI Content Safety"]
        KV["Azure Key Vault"]
        OTel["Azure Monitor / Application Insights<br/>(OpenTelemetry)"]
    end
    UI -->|"HTTPS + Entra ID JWT"| Gateway
    Gateway -->|"Internal mTLS / VNet HTTP<br/>(Verified Claims + ClearanceLevel)"| Orchestrator
    Gateway -->|"Write Audit Logs"| PG
    Orchestrator -->|"Managed Identity / Entra auth<br/>(set_config app.clearance_level per txn)"| PG
    Orchestrator -->|"PII-Scrubbed Prompts"| Safety
    Safety --> AOAI
    DocIntel -.->|"Offline Ingestion Pipeline"| PG
    Gateway -.-> OTel
    Orchestrator -.-> OTel
    Gateway -.-> KV
```

## 4. Request & security sequence

1. **Authentication & claim extraction (.NET Gateway).** ASP.NET Core validates the Entra ID JWT, extracts `ClearanceLevel` (1 = Standard Agent, 2 = Compliance Auditor), enforces rate limits and per-user token budgets, and generates a distributed `TraceId`.
2. **Internal delegation.** The gateway forwards the sanitized payload and verified claims over the private Container Apps network. The orchestrator accepts traffic **only** from the gateway (internal ingress + mTLS) and treats forwarded claims as trusted only on that path.
3. **Deterministic workflow (LangGraph, 4 steps):**

   * **Step A — SQL state lookup & PII scrubbing.** Parameterized queries fetch loan types, disbursement dates, active-duty orders. Presidio strips FullName, SSN, and contact details before anything enters an LLM context window.
   * **Step B — Temporal & RBAC hybrid retrieval.** Each transaction opens with `SELECT set_config('app.clearance_level', $1, true)` so Postgres RLS filters policy chunks by clearance; hybrid search (full-text rank + cosine) is filtered by `effective_date <= @evaluation_date` and `(expiration_date IS NULL OR expiration_date >= @evaluation_date)`.
   * **Step C — Deterministic decision (rules engine).** Versioned rules code evaluates the borrower's facts against the retrieved rule set and computes the outcome: `eligibility_status`, any `calculated_rate_adjustment` (arithmetic is code, e.g., SCRA cap = min(current rate, 6%)), and the list of satisfied/failed conditions with the rule version used. **The LLM has no write path into these fields.**
   * **Step D — Grounded explanation (LLM).** Azure OpenAI drafts the explanation of the Step C decision in a strict Pydantic schema (`step_by_step_reasoning`, exact regulatory citations from Step B chunks). It may not introduce facts, figures, or a different status.
4. **Review routing.** Outcomes of `NEEDS_DOCUMENTATION` — and any case where Step B returns no governing rule — are written to the **ReviewQueue** for a human, alongside the audit log. There is no automated denial.
5. **Audit & response (.NET Gateway).** The gateway logs decision, rule version, token usage, latency, and citations to `ComplianceAuditLogs` before returning the response.

## 5. Decision layer (ADR-003 summary)

* Rules live as **versioned data + code**: each rule carries its citation, effective/expiration dates, and a version; the audit log records the version behind every decision.
* Hard gates (dates, loan type, status) and all arithmetic are deterministic. Worked example — SCRA: active-duty window covers the evaluation date AND loan disbursed before active duty → eligible; adjustment = current rate − 6% if positive. Both checks and the subtraction are code.
* The LLM's contract: explain Step C's output using Step B's citations only. Eval gates this: the golden dataset asserts status and figures come from the rules engine, and faithfulness scoring checks the explanation against them.

## 6. Schema (sql/01_schema.sql, 02_security_rls.sql) — PostgreSQL

> Simplified for readability. The committed scripts in `sql/` are authoritative: they add a `tenant_id` column to the tenant-scoped tables, and the policies filter on tenant as well as clearance. In the built system the gateway sets the per-transaction values for the loan endpoint; the orchestrator will do the same once retrieval is wired in.

```sql
CREATE EXTENSION IF NOT EXISTS vector;

CREATE TABLE borrowers (
    borrower_id          int PRIMARY KEY,
    full_name            text NOT NULL,        -- stripped by Presidio before LLM calls
    ssn_last4            char(4) NOT NULL,     -- stripped by Presidio before LLM calls
    state_code           char(2) NOT NULL,
    active_duty_start    date,
    active_duty_end      date,
    adjusted_gross_income numeric(10,2) NOT NULL,
    family_size          int NOT NULL,
    created_at           timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE loans (
    loan_id              int PRIMARY KEY,
    borrower_id          int NOT NULL REFERENCES borrowers(borrower_id),
    loan_type            text NOT NULL,        -- 'Direct Subsidized', 'Direct Unsubsidized', 'FFELP', 'Perkins'
    disbursement_date    date NOT NULL,
    current_interest_rate numeric(5,3) NOT NULL,
    principal_balance    numeric(12,2) NOT NULL,
    servicing_status     text NOT NULL,        -- 'Repayment', 'Forbearance', 'MilitaryDeferment', 'Default'
    security_clearance_level int NOT NULL DEFAULT 1
);

CREATE TABLE policy_documents (
    chunk_id             bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    document_title       text NOT NULL,
    section_citation     text NOT NULL,        -- e.g. '50 U.S.C. § 3937(a)(1)'
    policy_category      text NOT NULL,        -- 'SCRA', 'IDR', 'PSLF', 'Forbearance', 'CFPB_Audit'
    effective_date       date NOT NULL,
    expiration_date      date,
    required_clearance_level int NOT NULL DEFAULT 1,
    chunk_text           text NOT NULL,
    chunk_tsv            tsvector GENERATED ALWAYS AS (to_tsvector('english', chunk_text)) STORED,
    embedding            vector(1536) NOT NULL  -- text-embedding-3-small
);
CREATE INDEX idx_policy_hnsw   ON policy_documents USING hnsw (embedding vector_cosine_ops);
CREATE INDEX idx_policy_tsv    ON policy_documents USING gin (chunk_tsv);
CREATE INDEX idx_policy_temporal ON policy_documents (policy_category, effective_date, expiration_date);

CREATE TABLE compliance_audit_logs (
    audit_id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    trace_id          text NOT NULL,
    agent_user_id     text NOT NULL,
    agent_clearance_level int NOT NULL,
    borrower_id       int NOT NULL,
    evaluation_date   date NOT NULL,
    decision_status   text NOT NULL,           -- 'ELIGIBLE', 'INELIGIBLE', 'NEEDS_DOCUMENTATION'
    decision_source   text NOT NULL DEFAULT 'RULES_ENGINE',
    rule_set_version  text NOT NULL,
    cited_sections    text NOT NULL,
    prompt_tokens     int NOT NULL,
    completion_tokens int NOT NULL,
    total_latency_ms  int NOT NULL,
    created_at        timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE review_queue (
    review_id   bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    audit_id    bigint NOT NULL REFERENCES compliance_audit_logs(audit_id),
    borrower_id int NOT NULL,
    reason      text NOT NULL,                 -- 'NEEDS_DOCUMENTATION', 'NO_GOVERNING_RULE', 'LOW_CONFIDENCE'
    assigned_to text,
    status      text NOT NULL DEFAULT 'OPEN',  -- OPEN / IN_REVIEW / RESOLVED
    created_at  timestamptz NOT NULL DEFAULT now()
);
```

**RLS (02_security_rls.sql):** row-level security on `policy_documents` and `loans`, driven by a per-transaction setting the orchestrator sets from the gateway's verified claims:

```sql
ALTER TABLE policy_documents ENABLE ROW LEVEL SECURITY;
ALTER TABLE policy_documents FORCE ROW LEVEL SECURITY;
CREATE POLICY policy_clearance ON policy_documents
    USING (required_clearance_level <= current_setting('app.clearance_level')::int);

ALTER TABLE loans ENABLE ROW LEVEL SECURITY;
ALTER TABLE loans FORCE ROW LEVEL SECURITY;
CREATE POLICY loan_clearance ON loans
    USING (security_clearance_level <= current_setting('app.clearance_level')::int);
```

The app connects as a dedicated non-owner role (`copilot_app`) so policies apply; there is no bypass branch in the policy. Borrowers is reachable only through loans-scoped queries in the orchestrator; direct borrowers access for `copilot_app` is limited by column-level grants (no `ssn_last4` outside the PII-scrub path), detailed in SECURITY_MODEL.md.

**Azure note:** on Azure Database for PostgreSQL Flexible Server, pgvector must be allowlisted first (`azure.extensions = VECTOR`) before `CREATE EXTENSION`.

## 7. Hybrid temporal retrieval (sql/03_hybrid_search.sql)

One SQL function using Reciprocal Rank Fusion (k=60) over two top-20 branches — vector branch ordered by `embedding <=> @query_vector` (cosine; served by the HNSW index), keyword branch ordered by `ts_rank_cd(chunk_tsv, plainto_tsquery(...))` — both branches carrying the temporal filter (`effective_date <= @evaluation_date AND (expiration_date IS NULL OR expiration_date >= @evaluation_date)`) and the optional category filter. RLS applies automatically inside the function because it runs in the caller's transaction with `app.clearance_level` set. The function also returns the top chunks' document versions so Step C can pin the rule version it evaluated against.

## 8. Data-layer decision (ADR-002)

**Decision: PostgreSQL + pgvector.** Reasons, in order of weight:

1. **Already in place.** The Compose stack and the `sql/` scripts use Postgres with pgvector, so the project builds on them instead of changing platforms.
2. **Local development.** One official image (`pgvector/pgvector:pg16`) runs the full data layer locally: relational, vector, full-text, and row-level security.
3. **Cost.** Azure Database for PostgreSQL Flexible Server has a low-cost Burstable tier suited to a demo. Check current Azure pricing and free-offer terms before relying on a cost estimate.
4. **Maturity.** pgvector (HNSW/IVFFlat) is widely used, and Postgres row-level security covers the clearance design natively.

**When Azure SQL would be the right call:** the employer's estate is already SQL Server/.NET, or Always Encrypted or ledger tables are hard requirements. Porting `03_hybrid_search.sql` to Azure SQL (`VECTOR_DISTANCE` + full-text + RRF in a stored procedure) would be a reasonable standalone exercise, not a re-platforming.

## 9. Infrastructure (planned, infra/main.bicep)

* **.NET 10** container images for the gateway.
* **Azure Database for PostgreSQL Flexible Server**, Burstable B1ms (low-cost demo tier), with VNet/private access toggled by the `enablePrivateEndpoints` parameter; `azure.extensions` includes VECTOR.
* **Azure OpenAI honors the toggle:** `publicNetworkAccess: enablePrivateEndpoints ? 'Disabled' : 'Enabled'`.
* **Budget guardrails in code:** the gateway enforces a per-user daily token budget; the orchestrator enforces a per-request max-token cap; the audit log is the metering source. A monthly budget alert (50% / 90% thresholds) applies to the resource group.

## 10. Local development

See `docker-compose.yml` and the README's "Run locally" section; the committed Compose file is authoritative. It runs the database, gateway, orchestrator, worker, and Redis on an internal network. The orchestrator is not published outside that network, and the gateway is bound to localhost.

## 11. Security model (summary; full detail in SECURITY_MODEL.md)

* Entra ID JWT at the gateway only; the orchestrator is unreachable from outside the VNet/compose network.
* Clearance enforced at three layers: gateway RBAC, forwarded verified claims, and Postgres RLS via a transaction-local setting — a compromised orchestrator still cannot read above its session clearance.
* Presidio scrubbing before any LLM context; Content Safety on prompts and completions; Key Vault for secrets; Managed Identity / Entra auth for Azure data-plane access.
* Full audit: TraceId, agent, clearance, borrower, evaluation date, decision, rule version, citations, tokens, latency.

## 12. Evaluation

Golden dataset (50 cases across SCRA, IDR, PSLF, CFPB audit) will run in CI: rules-engine assertions on status/figures, RAGAS faithfulness and context recall on explanations, temporal-filter tests (a rule effective after the evaluation date must never be retrieved). Results will be tracked in `EVALUATION_REPORT.md`. Any handle-time improvement figures in the business case are **targets to validate against this harness, not results**.

## 13. Open items

* Phase 2 authorization design (borrower identity → loan scoping) is a design task before it is a build task.
* Column-level grants on `borrowers` for `copilot_app`: the committed scripts grant only non-PII columns; extend them as the PII-scrub path is built.

