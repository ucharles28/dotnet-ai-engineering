---
title: POS Acquiring ISO-8583 DE39=91 Switch Inoperative Postmortem
institutionType: CommercialBank
channel: POS-Acquiring
errorCode: DE39-91
documentType: Postmortem
---

# POS Acquiring ISO-8583 DE39=91 Switch Inoperative Postmortem

## Incident Summary
- **Channel:** `POS-Acquiring` (`Switch-B`)
- **Error Code:** ISO-8583 `0210` response `DE39=91` (*Issuer or switch inoperative*)
- **Impact:** Local memo-holds (`HLD-*`) remained active on customer accounts when upstream reversals (`0420`/`0430`) failed to arrive during a 12-minute switch outage.

## Root Cause Analysis
1. `CardSwitchRouter` places a local `MemoHoldActive` lock on the customer's ledger balance before dispatching the `0200` authorization message.
2. When Switch-B returned `DE39=91`, the timeout/reversal listener expected an explicit `0420` confirmation before releasing the hold.
3. Because Switch-B dropped connections immediately after `DE39=91`, affected memo-holds stayed orphaned until nightly EOD sweep.

## Manual Hold Release Procedure
1. Confirm the `0210` log shows `DE39=91` and **zero** settlement clearing rows exist for the `RRN` and `STAN`.
2. Check switch heartbeat metrics; do not release holds while a `0220` advice is still in flight.
3. Run the idempotent hold-release command referencing the exact `hold_id` (`HLD-*`) and `correlation_id`:
   ```sql
   SELECT hold_id, transfer_id, status, amount, created_at_utc
   FROM ledger_memo_holds
   WHERE hold_id = @holdId AND status = 'MemoHoldActive';
   ```
4. Once confirmed un-cleared, mark the hold `ReleasedByOps` with an audit ticket ID so available balance is restored immediately.
