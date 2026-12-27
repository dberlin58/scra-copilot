import hashlib
import math
import os
from datetime import date
import psycopg
from openai import AzureOpenAI

DATABASE_URL = os.getenv(
    "PG_CONNECTION_STRING",
    "postgresql://rag:ragpass@localhost:5432/ragdb"
)
AZURE_ENDPOINT = os.getenv("AZURE_OPENAI_ENDPOINT")
AZURE_API_KEY = os.getenv("AZURE_OPENAI_API_KEY")
EMBEDDING_DEPLOYMENT = os.getenv("AZURE_OPENAI_EMBEDDING_DEPLOYMENT", "text-embedding-3-small")

POLICY_CHUNKS = [
    {
        "tenant_id": "demo-tenant",
        "document_title": "Servicemembers Civil Relief Act (SCRA)",
        "section_citation": "50 U.S.C. § 3937(a)(1)",
        "policy_category": "SCRA",
        "rule_version": "2026.1",
        "effective_date": date(2008, 8, 14),
        "expiration_date": None,
        "required_clearance_level": 1,
        "chunk_text": (
            "Maximum rate of interest on debts incurred before military service: "
            "An obligation or liability bearing interest at a rate in excess of 6 percent per year "
            "that is incurred by a servicemember, or the servicemember and the servicemember's spouse jointly, "
            "before the servicemember enters military service shall not bear interest at a rate in excess of "
            "6 percent during the period of military service."
        ),
    },
    {
        "tenant_id": "demo-tenant",
        "document_title": "Servicemembers Civil Relief Act (SCRA)",
        "section_citation": "50 U.S.C. § 3937(a)(2)",
        "policy_category": "SCRA",
        "rule_version": "2026.1",
        "effective_date": date(2008, 8, 14),
        "expiration_date": None,
        "required_clearance_level": 1,
        "chunk_text": (
            "Forgiveness of interest in excess of 6 percent: Interest at a rate in excess of 6 percent per year "
            "that would otherwise be incurred but for the prohibition in paragraph (1) is forgiven. "
            "The amount of any periodic payment due from a servicemember under the terms of the instrument "
            "that created an obligation or liability covered by this section shall be reduced by the amount "
            "of the interest forgiven that is allocable to the period for which such payment is made."
        ),
    },
    {
        "tenant_id": "demo-tenant",
        "document_title": "Federal Direct Loan Program Regulations",
        "section_citation": "34 CFR § 685.202(a)(11)",
        "policy_category": "SCRA",
        "rule_version": "2026.1",
        "effective_date": date(2014, 7, 1),
        "expiration_date": None,
        "required_clearance_level": 1,
        "chunk_text": (
            "Direct Loan SCRA verification: A loan holder must use the official Defense Manpower Data Center (DMDC) "
            "database to verify active-duty military service dates when applying the 6 percent interest rate cap "
            "for Direct Subsidized, Direct Unsubsidized, and Direct PLUS loans disbursed prior to the borrower's "
            "active-duty start date. If DMDC records are incomplete, written military orders are required."
        ),
    },
    {
        "tenant_id": "demo-tenant",
        "document_title": "Superseded Servicing Bulletin (Historical Test)",
        "section_citation": "FSA-GEN-04-02 (Superseded)",
        "policy_category": "SCRA",
        "rule_version": "2004.1",
        "effective_date": date(2004, 1, 1),
        "expiration_date": date(2008, 8, 13),
        "required_clearance_level": 1,
        "chunk_text": (
            "LEGACY RULE (EXPIRED): Prior to the Higher Education Opportunity Act of 2008, borrowers were required "
            "to submit a formal written request and copy of orders within 180 days of release from active duty; "
            "DMDC automated matching was not authorized under this superseded bulletin."
        ),
    },
    {
        "tenant_id": "demo-tenant",
        "document_title": "CFPB Supervisory Audit Escalation Playbook",
        "section_citation": "AUD-SOP-902(c)",
        "policy_category": "CFPB_Audit",
        "rule_version": "2026.2",
        "effective_date": date(2025, 1, 1),
        "expiration_date": None,
        "required_clearance_level": 2,
        "chunk_text": (
            "RESTRICTED AUDITOR GUIDANCE (Clearance Level 2): Any SCRA rate-cap recalculation involving retroactive "
            "refunds exceeding $5,000 or loans currently in MilitaryDeferment status must be routed to Compliance "
            "Quality Assurance for secondary ledger verification prior to borrower notification."
        ),
    },
]

def get_embedding(text: str, client: AzureOpenAI | None) -> list[float]:
    if client:
        response = client.embeddings.create(input=[text], model=EMBEDDING_DEPLOYMENT)
        return response.data[0].embedding

    # Deterministic 1536-dim fallback vector for offline/CI testing
    digest = hashlib.sha256(text.encode("utf-8")).digest()
    raw = [((digest[i % len(digest)] / 255.0) - 0.5) for i in range(1536)]
    norm = math.sqrt(sum(x * x for x in raw))
    return [round(x / norm, 6) for x in raw]

def main() -> None:
    client = None
    if AZURE_ENDPOINT and AZURE_API_KEY:
        client = AzureOpenAI(
            azure_endpoint=AZURE_ENDPOINT,
            api_key=AZURE_API_KEY,
            api_version="2024-06-01",
        )
        print("Using Azure OpenAI for real embeddings...")
    else:
        print("AZURE_OPENAI credentials not set; using deterministic offline embeddings...")

    # Chunks seen so far for each version of a section.
    counts: dict[tuple[str, str, str], int] = {}

    with psycopg.connect(DATABASE_URL) as conn:
        with conn.cursor() as cur:
            for item in POLICY_CHUNKS:
                emb = get_embedding(item["chunk_text"], client)
                emb_str = "[" + ",".join(map(str, emb)) + "]"

                key = (item["tenant_id"], item["section_citation"], item["rule_version"])
                chunk_index = counts.get(key, 0)
                counts[key] = chunk_index + 1

                cur.execute(
                    """
                    INSERT INTO policy_documents (
                        tenant_id, document_title, section_citation, policy_category,
                        rule_version, effective_date, expiration_date,
                        required_clearance_level, chunk_index, chunk_text, embedding
                    ) VALUES (%s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s::vector)
                    ON CONFLICT (tenant_id, section_citation, rule_version, chunk_index)
                    DO UPDATE SET
                        document_title = EXCLUDED.document_title,
                        policy_category = EXCLUDED.policy_category,
                        effective_date = EXCLUDED.effective_date,
                        expiration_date = EXCLUDED.expiration_date,
                        required_clearance_level = EXCLUDED.required_clearance_level,
                        chunk_text = EXCLUDED.chunk_text,
                        embedding = EXCLUDED.embedding;
                    """,
                    (
                        item["tenant_id"],
                        item["document_title"],
                        item["section_citation"],
                        item["policy_category"],
                        item["rule_version"],
                        item["effective_date"],
                        item["expiration_date"],
                        item["required_clearance_level"],
                        chunk_index,
                        item["chunk_text"],
                        emb_str,
                    ),
                )

            # Drop leftover chunks if a section now has fewer than before.
            for key, count in counts.items():
                cur.execute(
                    """
                    DELETE FROM policy_documents
                    WHERE tenant_id = %s AND section_citation = %s
                      AND rule_version = %s AND chunk_index >= %s
                    """,
                    (*key, count),
                )
        conn.commit()
    print(f"Ingested {len(POLICY_CHUNKS)} policy chunks.")

if __name__ == "__main__":
    main()
