-- 02_security_rls.sql (Hardened for Multi-Tenant + Clearance)


GRANT SELECT ON loans TO copilot_app;
GRANT SELECT ON policy_documents TO copilot_app;
GRANT SELECT, INSERT ON compliance_audit_logs TO copilot_app;
GRANT SELECT, INSERT ON review_queue TO copilot_app;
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

ALTER TABLE compliance_audit_logs ENABLE ROW LEVEL SECURITY;
ALTER TABLE compliance_audit_logs FORCE ROW LEVEL SECURITY;
CREATE POLICY audit_read ON compliance_audit_logs FOR SELECT TO copilot_app
    USING (tenant_id = current_setting('app.tenant_id', true));
CREATE POLICY audit_write ON compliance_audit_logs FOR INSERT TO copilot_app
    WITH CHECK (tenant_id = current_setting('app.tenant_id', true));

ALTER TABLE review_queue ENABLE ROW LEVEL SECURITY;
ALTER TABLE review_queue FORCE ROW LEVEL SECURITY;
CREATE POLICY review_read ON review_queue FOR SELECT TO copilot_app
    USING (tenant_id = current_setting('app.tenant_id', true));
CREATE POLICY review_write ON review_queue FOR INSERT TO copilot_app
    WITH CHECK (tenant_id = current_setting('app.tenant_id', true));
