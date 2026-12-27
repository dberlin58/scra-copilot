-- Enable the pgvector extension to work with embedding vectors
CREATE EXTENSION IF NOT EXISTS vector;

-- Create a table to store your items and their embeddings
CREATE TABLE items (
    id bigserial PRIMARY KEY,
    content text,
    -- Replace 1536 with the specific dimensions of your embedding model (e.g., 384, 768, 1536)
    embedding vector(1536)
);

-- Create an approximate nearest neighbor index for faster similarity searches
-- Choose either IVFFlat or HNSW depending on your performance needs

-- Option A: IVFFlat index (requires the table to have some data first)
--CREATE INDEX ON items USING ivfflat (embedding vector_cosine_ops)
--WITH (lists = 100);

-- Option B: HNSW index (better recall, faster queries, higher memory usage)
CREATE INDEX ON items USING hnsw (embedding vector_cosine_ops);

CREATE EXTENSION IF NOT EXISTS vector;
CREATE TABLE IF NOT EXISTS borrowers (
borrower_id integer PRIMARY KEY,
tenant_id text NOT NULL,
full_name text NOT NULL,
ssn_last4 character(4) NOT NULL,
state_code character(2) NOT NULL,
active_duty_start date,
active_duty_end date,
adjusted_gross_income numeric(10, 2) NOT NULL,
family_size integer NOT NULL,
created_at timestamp with time zone NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS idx_borrowers_tenant ON borrowers (tenant_id);

CREATE TABLE IF NOT EXISTS loans (
loan_id integer PRIMARY KEY,
borrower_id integer NOT NULL REFERENCES borrowers(borrower_id) ON DELETE CASCADE,
tenant_id text NOT NULL,
loan_type text NOT NULL,
disbursement_date date NOT NULL,
current_interest_rate numeric(5, 3) NOT NULL,
principal_balance numeric(12, 2) NOT NULL,
servicing_status text NOT NULL,
security_clearance_level integer NOT NULL DEFAULT 1,
created_at timestamp with time zone NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS idx_loans_borrower ON loans (borrower_id);
CREATE INDEX IF NOT EXISTS idx_loans_tenant_clearance ON loans (tenant_id, security_clearance_level);

CREATE TABLE IF NOT EXISTS policy_documents (
chunk_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
tenant_id text NOT NULL,
document_title text NOT NULL,
section_citation text NOT NULL,
policy_category text NOT NULL,
rule_version text NOT NULL DEFAULT '1.0',
effective_date date NOT NULL,
expiration_date date,
required_clearance_level integer NOT NULL DEFAULT 1,
chunk_index integer NOT NULL DEFAULT 0,
chunk_text text NOT NULL,
chunk_tsv tsvector GENERATED ALWAYS AS (to_tsvector('english', chunk_text)) STORED,
embedding vector(1536) NOT NULL,
created_at timestamp with time zone NOT NULL DEFAULT now(),
CONSTRAINT uq_policy_chunk UNIQUE (tenant_id, section_citation, rule_version, chunk_index)
);
CREATE INDEX IF NOT EXISTS idx_policy_hnsw ON policy_documents USING hnsw (embedding vector_cosine_ops);
CREATE INDEX IF NOT EXISTS idx_policy_tsv ON policy_documents USING gin (chunk_tsv);
CREATE INDEX IF NOT EXISTS idx_policy_temporal ON policy_documents (tenant_id, policy_category, effective_date, expiration_date);

CREATE TABLE IF NOT EXISTS compliance_audit_logs (
audit_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
trace_id text NOT NULL,
tenant_id text NOT NULL,
agent_user_id text NOT NULL,
agent_clearance_level integer NOT NULL,
borrower_id integer NOT NULL,
loan_id integer NOT NULL,
evaluation_date date NOT NULL,
decision_status text NOT NULL,
decision_source text NOT NULL DEFAULT 'RULES_ENGINE',
rule_set_version text NOT NULL,
cited_sections text NOT NULL,
prompt_tokens integer NOT NULL,
completion_tokens integer NOT NULL,
total_latency_ms integer NOT NULL,
created_at timestamp with time zone NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS idx_audit_tenant_borrower ON compliance_audit_logs (tenant_id, borrower_id);
CREATE INDEX IF NOT EXISTS idx_audit_trace ON compliance_audit_logs (trace_id);
CREATE INDEX IF NOT EXISTS idx_audit_tenant_loan ON compliance_audit_logs (tenant_id, loan_id);

CREATE TABLE IF NOT EXISTS review_queue (
review_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
audit_id bigint NOT NULL REFERENCES compliance_audit_logs(audit_id) ON DELETE CASCADE,
tenant_id text NOT NULL,
borrower_id integer NOT NULL,
reason text NOT NULL,
assigned_to text,
status text NOT NULL DEFAULT 'OPEN',
created_at timestamp with time zone NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS idx_review_tenant_status ON review_queue (tenant_id, status);