---
name: scra-rules
description: Domain guide for SCRA (Servicemembers Civil Relief Act) logic in this project. Use when writing or reviewing eligibility rules, interest rate cap calculations, test cases, or any answer that explains SCRA benefits.
---

# SCRA rules guide

Purpose: keep SCRA logic accurate, sourced, and testable. This is engineering guidance for a synthetic-data portfolio project, not legal advice.

## Starting points to verify before coding

These are summaries to check against the primary sources, not rules to hard-code blindly:

- The statute is 50 U.S.C. section 3937 (interest rate limitation). Read the current text and current Department of Defense and other official guidance.
- In broad terms, the cap applies to obligations taken on **before** the servicemember began military service, and only while on active duty.
- Interest above the cap is generally **forgiven**, not deferred, and the periodic payment is adjusted accordingly.
- The benefit generally requires **notice** with a copy of military orders, with a deadline relative to the end of service. Retroactive effect depends on when notice is given.
- Federal and private student loans can be treated differently. Do not assume one rule fits both; check the source for the loan type being modeled.

If anything above cannot be confirmed in a primary source, say so in the code comment or the answer, and do not hard-code it.

## How to implement

1. Put each rule in a small, pure function or class with no HTTP or database dependency.
2. Name inputs explicitly: loan origination date, service start and end dates, notice date, balance, contract rate, loan type.
3. Return a result object that includes the decision, the amounts, and **which rule and source** produced it, so every outcome is explainable and auditable.
4. Handle missing information by returning "needs review" instead of guessing.
5. Keep rates and thresholds in configuration with a source note, not scattered literals.

## Test cases to always include

- Loan originated one day before and one day after service start.
- Service start and end dates exactly on the boundary; active duty ending the same day as a payment.
- Notice given on time, late, and not at all.
- Contract rate below, equal to, and above the cap.
- Zero balance, tiny balance, very large balance; rounding of interest to the cent.
- Leap-year dates and month-end dates.
- Missing or contradictory documentation.

## Answers shown to users

- Cite the source for each statement.
- Include: "Informational only. Not legal advice. Verify with an official source or a qualified professional."
- Never state certainty beyond what the retrieved sources support.
- Use synthetic data in all examples.
