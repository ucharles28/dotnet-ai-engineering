---
title: Mobile Banking Idempotency 409 Payload Mismatch Guide
institutionType: MicrofinanceBank
channel: MobileBanking
errorCode: ERR_IDEMPOTENCY_PAYLOAD_MISMATCH
documentType: Runbook
---

# Mobile Banking Idempotency 409 Payload Mismatch Guide

## Overview
- **Error Code:** `ERR_IDEMPOTENCY_PAYLOAD_MISMATCH` (`HTTP 409 Conflict`)
- **Component:** `TransferController` + Redis idempotency store

## Why HTTP 409 Occurs
When a mobile client retries `POST /transfers` with the same `Idempotency-Key` header, the gateway computes a deterministic SHA-256 hash of the canonical request body (source account, destination account, amount, currency).
- If the **key and payload hash both match**, the gateway replays the original cached HTTP response safely.
- If the **key matches but the payload hash differs**, the gateway rejects the call with `HTTP 409 Conflict` to prevent accidental double-spending or mutating an already-committed transfer.

## Common Client Bug Pattern
- Mobile app retries after a flaky cellular connection but regenerates `clientTimestamp` inside the hashed payload or reuses a stale `Idempotency-Key` from React/Redux state after the user edits the transfer amount.

## Triage & Resolution Steps
1. Look up the original transfer by `Idempotency-Key` in Redis/PostgreSQL to confirm whether the first attempt already `Settled`.
2. **Do NOT manually debit or reverse** when the original transfer is already `Settled`—the `409` worked as designed to protect the ledger.
3. Return the authoritative status of the original transaction to support and file a bug with the mobile team to scope `Idempotency-Key` strictly per user intent (UUID v4 generated once per checkout confirmation).
