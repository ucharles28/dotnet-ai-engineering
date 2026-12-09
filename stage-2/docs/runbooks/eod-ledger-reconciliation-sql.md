---
title: End-of-Day Core Ledger Reconciliation SQL Playbook
institutionType: MicrofinanceBank
channel: CoreLedger
errorCode: LEDGER_IMBALANCE
documentType: Runbook
---

# End-of-Day Core Ledger Reconciliation SQL Playbook

## Scope
Used by Core Banking Operations when the End-of-Day (EOD) GL trial balance detects a variance between `customer_ledger_entries` and `settlement_clearing_batches` (`LEDGER_IMBALANCE`).

## Pre-Check Rules
- Never post manual balancing journal entries until unmatched `NIP-Outward` TSQ callbacks and `MemoHoldActive` expirations have been resolved.
- Every compensating entry must carry a deterministic `idempotency_key` (`recon:<batch_date>:<transfer_id>`).

## Step 1: Identify Unmatched Debits Without Settlement Confirmation
```sql
SELECT l.transfer_id, l.account_no, l.amount, l.posted_at_utc, s.settlement_status
FROM customer_ledger_entries l
LEFT JOIN settlement_clearing_batches s ON s.transfer_id = l.transfer_id
WHERE l.entry_type = 'DEBIT'
  AND l.business_date = CURRENT_DATE
  AND (s.settlement_status IS NULL OR s.settlement_status = 'UNKNOWN')
ORDER BY l.posted_at_utc ASC;
```

## Step 2: Detect Duplicate Posting by Idempotency Key
```sql
SELECT idempotency_key, COUNT(*) AS entry_count, SUM(amount) AS total_amount
FROM customer_ledger_entries
WHERE business_date = CURRENT_DATE
GROUP BY idempotency_key
HAVING COUNT(*) > 1;
```

## Escalation Threshold
If unexplained variance exceeds **100,000 NGN** or involves more than **5 transactions**, freeze automated EOD close, notify the Reconciliation Lead, and attach the query outputs above to the P1 incident ticket.
