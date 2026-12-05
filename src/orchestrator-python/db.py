import psycopg


def get_loan_ids(tenant_id: str, clearance_level: int) -> list[int]:
    # Reads PGHOST, PGDATABASE, PGUSER and PGPASSWORD from the environment.
    with psycopg.connect() as conn:
        with conn.transaction():
            conn.execute(
                "SELECT set_config('app.tenant_id', %s, true), "
                "set_config('app.clearance_level', %s, true)",
                (tenant_id, str(clearance_level)),
            )
            rows = conn.execute("SELECT loan_id FROM loans").fetchall()
    return [row[0] for row in rows]