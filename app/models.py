"""Database models.

`Trade` is the foundation of the decay machinery: slippage reporting, the
sequential test, frequency drift, crowding, and attribution all read from it.
Its shape is locked here rather than grown later, because those items compare
live values against a baseline and a column added halfway through leaves a gap
no backfill can honestly close.
"""

from __future__ import annotations

import enum
import uuid
from datetime import datetime
from decimal import Decimal

from sqlalchemy import DateTime, Index, Integer, Numeric, String
from sqlalchemy.dialects.postgresql import UUID
from sqlalchemy.orm import DeclarativeBase, Mapped, mapped_column


class Base(DeclarativeBase):
    pass


class MarketSession(enum.StrEnum):
    ASIA = "asia"
    LONDON = "london"
    NY = "ny"


class ExitReason(enum.StrEnum):
    """Nothing populates this yet.

    Exit management has no build-plan item (see the feature spec, D2). The
    column exists because every decay metric needs to distinguish a stop from a
    target, and values will be added as exits are built.
    """

    STOP = "stop"
    TARGET = "target"
    TIME = "time"
    SIGNAL = "signal"
    HALT = "halt"
    MANUAL = "manual"


class Trade(Base):
    __tablename__ = "trades"

    # identity
    trade_id: Mapped[uuid.UUID] = mapped_column(
        UUID(as_uuid=True), primary_key=True, default=uuid.uuid4
    )
    # The broker is the source of truth, and a fill can be delivered twice.
    # Without this constraint every downstream metric silently doubles.
    broker_fill_id: Mapped[str] = mapped_column(String(64), nullable=False, unique=True)
    strategy_key: Mapped[str] = mapped_column(String(64), nullable=False)
    strategy_git_sha: Mapped[str] = mapped_column(String(40), nullable=False)
    account_id: Mapped[str] = mapped_column(String(64), nullable=False)

    # context, captured at decision time rather than at fill, so a later
    # question about why a trade happened is answerable
    regime_label: Mapped[str] = mapped_column(String(64), nullable=False)
    session: Mapped[str] = mapped_column(String(16), nullable=False)
    minutes_to_event: Mapped[int | None] = mapped_column(Integer, nullable=True)

    # intent
    signal_ts: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False)
    symbol: Mapped[str] = mapped_column(String(32), nullable=False)
    intended_price: Mapped[Decimal] = mapped_column(Numeric(18, 4), nullable=False)
    intended_size: Mapped[int] = mapped_column(Integer, nullable=False)

    # execution
    fill_ts: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False)
    filled_price: Mapped[Decimal] = mapped_column(Numeric(18, 4), nullable=False)
    filled_size: Mapped[int] = mapped_column(Integer, nullable=False)
    realized_slippage_ticks: Mapped[Decimal] = mapped_column(Numeric(10, 4), nullable=False)

    # outcome, null until the position closes
    r_multiple: Mapped[Decimal | None] = mapped_column(Numeric(10, 4), nullable=True)
    mae: Mapped[Decimal | None] = mapped_column(Numeric(18, 4), nullable=True)
    mfe: Mapped[Decimal | None] = mapped_column(Numeric(18, 4), nullable=True)
    exit_reason: Mapped[str | None] = mapped_column(String(32), nullable=True)

    __table_args__ = (
        # Attribution and the sequential test both slice by strategy over time.
        Index("ix_trades_strategy_signal_ts", "strategy_key", "signal_ts"),
        Index("ix_trades_account_signal_ts", "account_id", "signal_ts"),
    )
