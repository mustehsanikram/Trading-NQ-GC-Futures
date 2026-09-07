# Fix: Store the position identifier deliberately

**Type:** Fix
**Fixes:** F-17, F-18, F-19
**Status:** verified

## The problem

`app/broker.py:84` reads `item.get("symbol") or item.get("contractId")` and
stringifies whichever it finds, so a contract id ends up in a column named
`symbol`:

    {"contractId": 2287764, "netPos": 2}  ->  ObservedPosition(symbol='2287764', ...)

Tradovate's position list is documented as returning `contractId`; a symbol needs
a separate contract lookup. So the fallback is probably the live path, and 4b
compares observed positions against expected ones by symbol. Two sides holding
different identifiers do not error: every position reads as a mismatch, and a
loop whose job is halting on mismatch halts on every poll, with populated-looking
data throughout.

## The fix

Keep both identifiers instead of collapsing them, and refuse a position that
carries neither.

**Not chosen:** resolving `contractId` to a symbol through the contract endpoint.
That means a second endpoint this project cannot verify without credentials, plus
a cache and its staleness. Storing what the broker actually sent loses no
information and adds no unverified surface; 4b can join on whichever identifier
turns out to be reliable once the contract is confirmed.

**Must not break:** the failed-versus-flat property from 4a, and the existing
snapshot check constraint.

## Build steps

- [x] **Step 1 - Schema carries both identifiers** - add `contract_id`, make `symbol` nullable, and a check constraint requiring at least one. *Done when:* the migration applies, round-trips, and Postgres rejects a position with neither identifier.

- [x] **Step 2 - Parse both, fall back to neither** - `ObservedPosition` carries `symbol` and `contract_id`, both optional, and a position with neither is MALFORMED rather than silently identified by the wrong field. *Done when:* a contractId-only response produces a position with `contract_id` set and `symbol` None, a symbol-only response the reverse, and a response with neither is rejected.

- [x] **Step 3 - Tests** - cover the shape Tradovate is documented to return, which currently has no coverage at all. *Done when:* `uv run pytest` passes with a test per identifier combination.

## Verify

`uv run pytest` green, `uv run ruff check .` clean, and the migration proven to
round-trip without disturbing `trades`, `signals` or the snapshot constraint.

- [x] **Step 4 - Repair F-18: wire the poller behind a flag** - `broker_poller_enabled`, default false. When on, the lifespan starts the loop and owns the `httpx.AsyncClient`; on shutdown it stops the loop, awaits the task, and closes the client. Default off so enabling it on more than one process is a deliberate act rather than an accident of scaling. *Done when:* with the flag off no poller task is created, with it on one is started and stopped cleanly, and the client is closed either way.

- [x] **Step 5 - Repair F-19: assert contract_id reaches the column** - one persistence test with a position carrying a contract id. *Done when:* removing `contract_id=position.contract_id` from `build_snapshot` fails a test.

## Findings

Resolved with this fix. IDs are prefixed with the archive name.

### position-identifier-and-poller-wiring/F-17 [P2] closed - A contract id can be stored in the symbol column, and 4b compares on symbol

**File:** app/broker.py:84
**Found:** 2026-09-03 by /audit (scope: full; lens: quality, tests)
**Why it matters:** `symbol = item.get("symbol") or item.get("contractId")` falls
back to the contract id and then stringifies it. Measured:

    {"contractId": 2287764, "netPos": 2}  ->  ObservedPosition(symbol='2287764', ...)
    {"symbol": "NQZ5",      "netPos": 2}  ->  ObservedPosition(symbol='NQZ5', ...)

Tradovate's position list is documented as returning `contractId`, not a symbol;
resolving one to the other needs a separate contract lookup. So the fallback is
likely the live path rather than the fallback, and `broker_positions.symbol`
would hold `"2287764"` while `trades.symbol` holds `"NQZ5"`.

4b compares observed positions against expected ones by symbol. Two sides using
different identifiers do not raise an error: every position reads as a mismatch,
and a reconciliation loop whose whole job is halting on mismatch would halt on
every poll. The data looks populated throughout, which is what makes this worth
catching before 4b rather than during it.

Every test in `tests/test_broker.py` supplies a `symbol` key, so the branch that
is probably the real one has no coverage at all.
**Suggested fix:** Decide the identifier deliberately rather than by fallback.
Either resolve `contractId` to a symbol through the contract endpoint and store
that, or store both and have 4b join on the id. Then cover the chosen path with
a test using a response shaped the way Tradovate actually returns one. This is
the first thing to settle when the contract is confirmed against a live account.
**Resolution:** Repaired. `ObservedPosition` and `broker_positions` now carry `symbol` and `contract_id` separately, both nullable, with a check constraint requiring at least one; a position carrying neither is MALFORMED rather than identified by the wrong field. Resolving the contract endpoint was considered and not chosen: it adds a second endpoint this project cannot verify without credentials, plus a cache and its staleness, whereas storing what the broker sent loses nothing and lets 4b join on whichever identifier proves reliable. Verified: a contractId-only response now yields `symbol=None, contract_id='2287764'` instead of `symbol='2287764'`, Postgres rejects a position with neither, and restoring the collapsing fallback fails 2 of the new tests. Suite: 113 passed.

Noted on the migration: its downgrade restores NOT NULL on `symbol` and will fail once any contract-id-only row exists. Left to fail loudly rather than deleting rows to make a reversal succeed.

**Closed 2026-09-03 (scope: current; all lenses).** Re-verified: a contractId-only response yields `symbol=None, contract_id='2287764'`, a symbol-only response the reverse, a response with neither is MALFORMED, and Postgres rejects a row with no identifier. Restoring the collapsing fallback fails 2 of the new tests. The repair introduced no defect; two gaps found alongside it are recorded as F-19 and F-20, both P3, and neither is a wrong assertion in what was shipped.

