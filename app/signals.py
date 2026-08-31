"""Signal intake: gate 1 of the decision path.

Persist first, decide second. A signal that arrived and was never recorded is
the failure the `signals` table exists to prevent, so the row is written before
anything reasons about whether to act on it.
"""

from __future__ import annotations

from datetime import UTC, datetime
from typing import Annotated, Any

from fastapi import APIRouter, Depends, Request, status
from sqlalchemy.ext.asyncio import AsyncSession

from app.db import get_session
from app.models import Signal
from app.schemas import SignalRequest, SignalResponse
from app.security import verify_webhook_secret

router = APIRouter()

# The secret travels in the body for senders that cannot set headers, and the
# body is stored verbatim for forensics. Storing it unfiltered would write the
# webhook secret into the database in plaintext.
_NEVER_STORED = frozenset({"secret"})


def _storable(body: Any) -> dict[str, Any]:
    if not isinstance(body, dict):
        return {}
    return {key: value for key, value in body.items() if key not in _NEVER_STORED}


@router.post(
    "/signals",
    status_code=status.HTTP_202_ACCEPTED,
    dependencies=[Depends(verify_webhook_secret)],
    response_model=SignalResponse,
)
async def receive_signal(
    payload: SignalRequest,
    request: Request,
    session: Annotated[AsyncSession, Depends(get_session)],
) -> SignalResponse:
    signal = Signal(
        idempotency_key=payload.idempotency_key,
        strategy_key=payload.strategy_key,
        symbol=payload.symbol,
        side=payload.side,
        payload=_storable(await request.json()),
        signal_ts=payload.signal_ts,
        # Server clock, never the payload. A sender that lies about its own
        # timestamp must not be able to defeat the staleness gate.
        received_ts=datetime.now(UTC),
    )
    session.add(signal)
    await session.commit()

    return SignalResponse(
        signal_id=signal.signal_id,
        accepted=True,
        duplicate=False,
        rejected_at_gate=None,
        rejection_reason=None,
    )
