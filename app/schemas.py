"""Request and response shapes for the signal intake endpoint."""

from __future__ import annotations

import uuid
from datetime import datetime

from pydantic import BaseModel, ConfigDict, Field, field_validator


class SignalRequest(BaseModel):
    # Extra keys are kept rather than rejected: TradingView alert bodies carry
    # whatever the Pine script put in them, and the whole body is stored for
    # forensics. Unknown fields are data, not errors.
    model_config = ConfigDict(extra="allow")

    idempotency_key: str = Field(min_length=1, max_length=128)
    strategy_key: str = Field(min_length=1, max_length=64)
    symbol: str = Field(min_length=1, max_length=32)
    side: str = Field(min_length=1, max_length=16)
    signal_ts: datetime

    @field_validator("signal_ts")
    @classmethod
    def _require_timezone(cls, value: datetime) -> datetime:
        """A naive timestamp makes the staleness gate meaningless.

        Without an offset there is no way to know what instant the sender meant,
        so "how old is this signal" becomes unanswerable and the gate would be
        comparing a wall clock against an instant.
        """
        if value.tzinfo is None or value.utcoffset() is None:
            raise ValueError("signal_ts must include a timezone offset")
        return value


class SignalResponse(BaseModel):
    signal_id: uuid.UUID
    accepted: bool
    duplicate: bool
    rejected_at_gate: int | None
    rejection_reason: str | None
