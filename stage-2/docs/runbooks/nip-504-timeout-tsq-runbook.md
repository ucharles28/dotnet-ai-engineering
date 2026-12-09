---
title: NIP Outward HTTP 504 Timeout & TSQ Verification Runbook
institutionType: CommercialBank
channel: NIP-Outward
errorCode: HTTP-504
documentType: Runbook
---

# NIP Outward HTTP 504 Timeout & TSQ Verification Runbook

## Symptoms & Trigger Conditions
- `OutwardTransferWorker` logs `Ledger debit posted` followed by `NipHttpClient: HTTP 504 Gateway Timeout after 30012ms`.
- Settlement status in the local outbox remains `UNKNOWN`.
- Customer account has been debited, while beneficiary credit confirmation has not yet arrived.

## Immediate Guardrail: Never Blindly Retry or Reverse
- **Do NOT issue an automatic reversal** on `HTTP 504` or `SocketTimeoutException`. NIBSS NIP frequently processes the credit internally even when the HTTP response times out at 30 seconds.
- **Do NOT generate a new `SessionId` or retry `FundTransferSingleCredit`** while the original session is `UNKNOWN`; doing so risks a double-debit / duplicate payout.

## Mandatory Transaction Status Query (TSQ) Procedure
1. Wait **at least 60 seconds** after the initial timeout to let NIBSS finish asynchronous posting.
2. Invoke `TransactionStatusQuery` using the exact original `SessionId` (e.g., `000014261208...`).
3. Interpret the TSQ `ResponseCode`:
   - `00` (`ConfirmedCredited`): Mark local settlement `ConfirmedCredited`, close the incident, and **do not reverse**.
   - `25` (`Unable to locate record`): Verify no retry batch is queued, then initiate the idempotent reversal workflow.
   - `09` / `96` (`Pending` / `System Malfunction`): Re-run TSQ after 5 minutes; escalate to NIBSS Ops if unresolved after 15 minutes.

## Diagnostic SQL Verification
```sql
SELECT transfer_id, external_reference, ledger_debit_status, upstream_settlement_status, updated_at_utc
FROM outward_transfers
WHERE transfer_id = @transferId
   OR external_reference = @sessionId;
```
