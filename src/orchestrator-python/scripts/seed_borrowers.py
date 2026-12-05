import os
import random
from datetime import date, timedelta
import psycopg
from faker import Faker

fake = Faker()
Faker.seed(42)
random.seed(42)

DATABASE_URL = os.getenv(
    "PG_CONNECTION_STRING",
    "postgresql://rag:ragpass@localhost:5432/ragdb"
)

def build_golden_cases() -> tuple[list[tuple], list[tuple]]:
    """Deterministic edge cases for unit tests and live demos."""
    borrowers = [
        # 4092: Classic ELIGIBLE case (disbursed before active duty, rate > 6%)
        (4092, "demo-tenant", "Marcus Vance", "4821", "PA", date(2025, 6, 1), None, 62000.00, 2),
        # 4093: INELIGIBLE (post-service loan disbursed AFTER active duty started)
        (4093, "demo-tenant", "Elena Rostova", "9104", "VA", date(2024, 1, 15), None, 58000.00, 1),
        # 4094: NEEDS_DOCUMENTATION (high rate, but active_duty_start is NULL)
        (4094, "demo-tenant", "Devon Brooks", "3319", "TX", None, None, 71000.00, 3),
        # 4095: ELIGIBLE but requires Clearance Level 2 (Auditor-only restricted loan)
        (4095, "demo-tenant", "Sarah Jenkins", "7740", "NC", date(2025, 1, 10), None, 84000.00, 2),
        # 4096: Cross-tenant isolation test (belongs to 'other-tenant')
        (4096, "other-tenant", "David Miller", "1102", "CA", date(2025, 3, 1), None, 65000.00, 1),
    ]

    loans = [
        (1001, 4092, "demo-tenant", "Direct Unsubsidized", date(2021, 8, 15), 6.800, 28500.00, "Repayment", 1),
        (1002, 4093, "demo-tenant", "Direct Subsidized", date(2024, 9, 1), 6.530, 19200.00, "Repayment", 1),
        (1003, 4094, "demo-tenant", "Direct Unsubsidized", date(2020, 5, 10), 7.050, 41000.00, "Repayment", 1),
        (1004, 4095, "demo-tenant", "Direct Unsubsidized", date(2019, 11, 20), 7.600, 52000.00, "MilitaryDeferment", 2),
        (1005, 4096, "other-tenant", "Direct Subsidized", date(2022, 1, 12), 6.500, 15000.00, "Repayment", 1),
    ]
    return borrowers, loans

def generate_bulk_records(count: int = 500) -> tuple[list[tuple], list[tuple]]:
    borrowers = []
    loans = []
    loan_types = ["Direct Subsidized", "Direct Unsubsidized", "FFELP", "Perkins"]
    statuses = ["Repayment", "Forbearance", "MilitaryDeferment"]

    for i in range(count):
        b_id = 5000 + i
        tenant = "demo-tenant" if i % 5 != 0 else "other-tenant"
        has_service = random.random() < 0.35
        ad_start = fake.date_between(start_date="-4y", end_date="-30d") if has_service else None
        ad_end = (ad_start + timedelta(days=random.randint(180, 730))) if (ad_start and random.random() < 0.4) else None

        borrowers.append((
            b_id,
            tenant,
            fake.name(),
            f"{random.randint(1000, 9999)}",
            fake.state_abbr(),
            ad_start,
            ad_end,
            round(random.uniform(28000, 125000), 2),
            random.randint(1, 5),
        ))

        num_loans = random.randint(1, 3)
        for j in range(num_loans):
            l_id = 10000 + (i * 3) + j
            clearance = 2 if random.random() < 0.1 else 1
            loans.append((
                l_id,
                b_id,
                tenant,
                random.choice(loan_types),
                fake.date_between(start_date="-8y", end_date="-60d"),
                round(random.uniform(3.75, 8.25), 3),
                round(random.uniform(3500, 65000), 2),
                random.choice(statuses),
                clearance,
            ))
    return borrowers, loans

def main() -> None:
    golden_b, golden_l = build_golden_cases()
    bulk_b, bulk_l = generate_bulk_records(count=500)

    all_borrowers = golden_b + bulk_b
    all_loans = golden_l + bulk_l

    with psycopg.connect(DATABASE_URL) as conn:
        with conn.cursor() as cur:
            cur.executemany(
                """
                INSERT INTO borrowers (
                    borrower_id, tenant_id, full_name, ssn_last4, state_code,
                    active_duty_start, active_duty_end, adjusted_gross_income, family_size
                ) VALUES (%s, %s, %s, %s, %s, %s, %s, %s, %s)
                ON CONFLICT (borrower_id) DO NOTHING;
                """,
                all_borrowers,
            )
            cur.executemany(
                """
                INSERT INTO loans (
                    loan_id, borrower_id, tenant_id, loan_type, disbursement_date,
                    current_interest_rate, principal_balance, servicing_status, security_clearance_level
                ) VALUES (%s, %s, %s, %s, %s, %s, %s, %s, %s)
                ON CONFLICT (loan_id) DO NOTHING;
                """,
                all_loans,
            )
        conn.commit()
    print(f"Seeded {len(all_borrowers)} borrowers and {len(all_loans)} loans.")

if __name__ == "__main__":
    main()
