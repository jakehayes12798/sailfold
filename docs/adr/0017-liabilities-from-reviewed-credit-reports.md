# Liabilities are read from credit reports the person has reviewed

- Status: Accepted

## Context

Loans and similar debts have different identity, balance and repayment meaning from bank accounts. Live aggregator coverage for them is uncertain and adds terms and cost.

## Decision

- A person gets their own credit report, uploads one bureau's text PDF through a one-use page, and reviews the redacted extracted text. Only the reviewed text is kept; the PDF is not.
- Liabilities come from confirmed report snapshots behind `ILiabilitySource`, separate from the bank-account source. No live liability provider is used; adding one needs a new decision.
- Every figure carries its bureau, report date, import time and snapshot, and is presented as of that date. A reminder applies when the newest report is at least 90 days past its date.
- A later report adds an observation and does not overwrite earlier ones. A debt is matched automatically only when creditor and visible account ending identify one candidate; otherwise the person or a guardian resolves it.
- Reported balance semantics are preserved; interest is not added twice. Missing fields stay empty.
- Finance access rules apply. Deleting a report removes the observations derived from it.
- Read-only: no payments or repayment changes.

## Consequences

- Data is only as fresh and complete as the latest upload, and depends on the report's layout.
- The household takes on no aggregator terms for liabilities.
