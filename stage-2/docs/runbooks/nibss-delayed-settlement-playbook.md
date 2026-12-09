---
title: NIBSS NIP Inward Delayed Settlement & Credit Posting Playbook
institutionType: PaymentServiceBank
channel: NIP-Inward
errorCode: DELAYED_SETTLEMENT
documentType: Playbook
---

# NIBSS NIP Inward Delayed Settlement & Credit Posting Playbook

## Scenario
Beneficiary customers report not receiving an incoming NIP transfer even though the sending bank shows the transaction debited and confirmed (`DELAYED_SETTLEMENT`).

## Diagnostic Checklist
1. **Verify Inward Advice Receipt:** Search `nip_inward_events` by the 30-digit `SessionId` provided by the sending bank.
2. **Check Kafka Consumer Lag:** Inspect consumer group `nip-inward-credit-worker` for dead-lettered messages (`nip.inward.dlq`) caused by transient core-ledger lock timeouts or account-tier limit checks.
3. **Inspect Account Compliance Status:** Payment Service Bank (PSB) Tier-1 wallets enforce cumulative balance limits; credits exceeding the tier cap are parked in `SUSPENSE_HOLD` rather than credited directly.

## Safe Replay Procedure
- If the message sits in `nip.inward.dlq` with `LedgerLockTimeout` and no credit entry exists in `customer_ledger_entries`, replay the exact Kafka event preserving `SessionId` as the idempotency key.
- If parked in `SUSPENSE_HOLD` due to KYC tier limits, notify Compliance Ops for customer tier upgrade or automated return-to-sender via NIBSS inward return flow.
