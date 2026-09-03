"""Signal intake: gate 1 of the decision path.

Persist first, decide second. A signal that arrived and was never recorded is
the failure the `signals` table exists to prevent, so the row is written before
anything reasons about whether to act on it.
"""

from __future__ import annotations

import uuid
from datetime import UTC, datetime
from typing import Annotated, Any

import structlog
from fastapi import APIRouter, Depends, Request, status
from sqlalchemy import select
from sqlalchemy.exc import IntegrityError
from sqlalchemy.ext.asyncio import AsyncSession

from app.config import settings
from app.db import get_session
from app.gates import evaluate_staleness, signal_age_ms
from app.models import Signal
from app.ratelimit import enforce_rate_limit
from app.schemas import SignalRequest, SignalResponse
from app.security import enforce_body_limit, verify_webhook_secret

router = APIRouter()

# The body is stored verbatim for forensics, and credentials travel in it: the
# webhook secret for senders that cannot set headers, and a passphrase or token
# for relays configured that way. Anything stored here persists for as long as
# the row does, which is longer than a leaked log line.
#
# Matched case-insensitively and across spellings, because filtering one exact
# key left `Secret`, `passphrase` and `apiKey` written out in plaintext.
_NEVER_STORED = frozenset(
    {"secret", "passphrase", "password", "token", "api_key", "apikey", "auth", "authorization"}
)
_REDACTED = "[redacted]"


def _storable(body: Any) -> dict[str, Any]:
    if not isinstance(body, dict):
        return {}
    # Redacted rather than dropped, so the record still shows that a credential
    # field arrived without keeping what it held.
    return {
        key: (_REDACTED if key.lower() in _NEVER_STORED else value)
        for key, value in body.items()
    }


@router.post(
    "/signals",
    status_code=status.HTTP_202_ACCEPTED,
    # Cheapest check first, and the size guard ahead of authentication: a dict
    # lookup, then a bounded body read, then the comparison. Authentication has
    # to read the body, so ordering it earlier would make the unauthenticated
    # path the expensive one.
    dependencies=[
        Depends(enforce_rate_limit),
        Depends(enforce_body_limit),
        Depends(verify_webhook_secret),
    ],
    response_model=SignalResponse,
)
async def receive_signal(
    payload: SignalRequest,
    request: Request,
    session: Annotated[AsyncSession, Depends(get_session)],
) -> SignalResponse:
    # Server clock, never the payload. A sender that lies about its own
    # timestamp must not be able to defeat the staleness gate.
    received_ts = datetime.now(UTC)
    age_ms = signal_age_ms(payload.signal_ts, received_ts)

    # Logged whether or not the gate rejects. The threshold is meant to be tuned
    # from this distribution, and a negative age means the sender's clock runs
    # ahead of ours, which the threshold does not catch.
    structlog.get_logger("signals").info(
        "signal_received",
        strategy_key=payload.strategy_key,
        symbol=payload.symbol,
        signal_age_ms=round(age_ms, 1),
        staleness_threshold_ms=settings.signal_staleness_ms,
    )

    gate, reason = evaluate_staleness(age_ms, settings.signal_staleness_ms)

    # Generated here rather than left to the column default so the id is known
    # before the insert. Reading it off the instance after commit works only
    # while the session is configured not to expire on commit, and the handler
    # should not depend on a setting it does not own.
    signal_id = uuid.uuid4()

    signal = Signal(
        signal_id=signal_id,
        idempotency_key=payload.idempotency_key,
        strategy_key=payload.strategy_key,
        symbol=payload.symbol,
        side=payload.side,
        payload=_storable(await request.json()),
        signal_ts=payload.signal_ts,
        received_ts=received_ts,
        # A rejected signal is still recorded. The row is the answer to "why did
        # it not trade today", so dropping it would defeat the table's purpose.
        rejected_at_gate=gate,
        rejection_reason=reason,
    )
    session.add(signal)
    try:
        await session.commit()
    except IntegrityError:
        # Relying on the unique constraint rather than checking first is what
        # makes this correct under concurrency: two identical webhooks racing
        # would both pass a prior SELECT and both insert.
        await session.rollback()
        return await _already_seen(session, payload.idempotency_key)

    return SignalResponse(
        signal_id=signal_id,
        accepted=gate is None,
        duplicate=False,
        rejected_at_gate=gate,
        rejection_reason=reason,
    )


async def _already_seen(session: AsyncSession, idempotency_key: str) -> SignalResponse:
    """Report the stored signal without creating a second one.

    A retried webhook is not an error, so this is a 202. The response carries the
    original signal's id and outcome, so a caller that retried can see what
    happened to the delivery that landed first.
    """
    existing = (
        await session.execute(
            select(Signal).where(Signal.idempotency_key == idempotency_key)
        )
    ).scalar_one()

    structlog.get_logger("signals").info(
        "signal_duplicate",
        idempotency_key=idempotency_key,
        original_signal_id=str(existing.signal_id),
    )

    return SignalResponse(
        signal_id=existing.signal_id,
        accepted=False,
        duplicate=True,
        rejected_at_gate=existing.rejected_at_gate,
        rejection_reason=existing.rejection_reason,
    )
