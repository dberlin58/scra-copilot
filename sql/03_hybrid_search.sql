-- 03_hybrid_search.sql
CREATE OR REPLACE FUNCTION search_policy_hybrid(
    p_query_text text,
    p_query_embedding vector(1536),
    p_evaluation_date date,
    p_category text DEFAULT NULL,
    p_match_count int DEFAULT 5,
    p_rrf_k int DEFAULT 60
)
RETURNS TABLE (
    chunk_id bigint,
    document_title text,
    section_citation text,
    rule_version text,
    chunk_text text,
    rrf_score numeric
)
LANGUAGE sql
STABLE
AS $$
WITH vector_candidates AS (
    SELECT
        p.chunk_id,
        ROW_NUMBER() OVER (ORDER BY p.embedding <=> p_query_embedding) AS rank_ix
    FROM policy_documents p
    WHERE p.tenant_id = NULLIF(current_setting('app.tenant_id', true), '')
      AND p.effective_date <= p_evaluation_date
      AND (p.expiration_date IS NULL OR p.expiration_date >= p_evaluation_date)
      AND (p_category IS NULL OR p.policy_category = p_category)
    ORDER BY p.embedding <=> p_query_embedding
    LIMIT 20
),
keyword_candidates AS (
    SELECT
        p.chunk_id,
        ROW_NUMBER() OVER (ORDER BY ts_rank_cd(p.chunk_tsv, websearch_to_tsquery('english', p_query_text)) DESC, p.chunk_id) AS rank_ix
    FROM policy_documents p
    WHERE p.tenant_id = NULLIF(current_setting('app.tenant_id', true), '')
      AND p.effective_date <= p_evaluation_date
      AND (p.expiration_date IS NULL OR p.expiration_date >= p_evaluation_date)
      AND (p_category IS NULL OR p.policy_category = p_category)
      AND p.chunk_tsv @@ websearch_to_tsquery('english', p_query_text)
    ORDER BY ts_rank_cd(p.chunk_tsv, websearch_to_tsquery('english', p_query_text)) DESC, p.chunk_id
    LIMIT 20
),
fused_scores AS (
    SELECT
        COALESCE(v.chunk_id, k.chunk_id) AS chunk_id,
        COALESCE(1.0 / (p_rrf_k + v.rank_ix), 0.0) +
        COALESCE(1.0 / (p_rrf_k + k.rank_ix), 0.0) AS score
    FROM vector_candidates v
    FULL OUTER JOIN keyword_candidates k ON v.chunk_id = k.chunk_id
)
SELECT
    p.chunk_id,
    p.document_title,
    p.section_citation,
    p.rule_version,
    p.chunk_text,
    ROUND(f.score, 6) AS rrf_score
FROM fused_scores f
JOIN policy_documents p ON p.chunk_id = f.chunk_id
ORDER BY f.score DESC, p.chunk_id
LIMIT p_match_count;
$$;
