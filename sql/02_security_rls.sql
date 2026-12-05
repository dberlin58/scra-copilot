-- 02_security_rls.sql (Hardened for Multi-Tenant + Clearance)
CREATE ROLE copilot_app NOINHERIT LOGIN PASSWORD 'change_me_in_kv';

GRANT SELECT, INSERT, UPDATE ON loans, policy_documents, compliance_audit_logs, review_queue TO copilot_app;
-- Column-level security: prevent copilot_app from reading raw PII outside dedicated scrub views
GRANT SELECT (borrower_id, tenant_id, state_code, active_duty_start, active_duty_end, adjusted_gross_income, family_size) ON borrowers TO copilot_app;

ALTER TABLE policy_documents ENABLE ROW LEVEL SECURITY;
ALTER TABLE policy_documents FORCE ROW LEVEL SECURITY;

CREATE POLICY policy_tenant_and_clearance ON policy_documents
    FOR SELECT
    TO copilot_app
    USING (
        tenant_id = current_setting('app.tenant_id', true)
        AND required_clearance_level <= COALESCE(NULLIF(current_setting('app.clearance_level', true), '')::int, 0)
    );

ALTER TABLE loans ENABLE ROW LEVEL SECURITY;
ALTER TABLE loans FORCE ROW LEVEL SECURITY;

CREATE POLICY loan_tenant_and_clearance ON loans
    FOR SELECT
    TO copilot_app
    USING (
        tenant_id = current_setting('app.tenant_id', true)
        AND security_clearance_level <= COALESCE(NULLIF(current_setting('app.clearance_level', true), '')::int, 0)
    );
