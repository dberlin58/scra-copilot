import sys
from datetime import date

import psycopg

from scripts.ingest_policies import get_embedding


def search(query: str, tenant_id: str, clearance_level: int, eval_date: date) -> list[tuple]:
    # Uses the same offline embedding as ingestion. Pass an Azure client here once ingestion uses one.
    vector = "[" + ",".join(map(str, get_embedding(query, None))) + "]"
    with psycopg.connect() as conn:
        with conn.transaction():
            conn.execute(
                "SELECT set_config('app.tenant_id', %s, true), "
                "set_config('app.clearance_level', %s, true)",
                (tenant_id, str(clearance_level)),
            )
            return conn.execute(
                "SELECT section_citation, rule_version, rrf_score "
                "FROM search_policy_hybrid(%s, %s::vector, %s)",
                (query, vector, eval_date),
            ).fetchall()


if __name__ == "__main__":
    when = date.fromisoformat(sys.argv[2]) if len(sys.argv) > 2 else date(2026, 10, 1)
    for level in (1, 2):
        print(f"--- clearance {level}, as of {when}")
        for citation, version, score in search(sys.argv[1], "demo-tenant", level, when):
            print(f"{score:.4f}  {citation}  (v{version})")
