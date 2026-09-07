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
from typing import Any

from sqlalchemy import (
    CheckConstraint,
    DateTime,
    ForeignKey,
    Index,
    Integer,
    Numeric,
    SmallInteger,
    String,
)
from sqlalchemy.dialects.postgresql import JSONB, UUID
from sqlalchemy.orm import DeclarativeBase, Mapped, mapped_column, relationship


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


class Signal(Base):
    """Every signal that arrived, including the ones that never became an order.

    Rejected rows are the point rather than a side effect: "why did it not trade
    today" is a stated success criterion, and it is only answerable if the gate
    that stopped a signal is recorded next to the ones that passed.
    """

    __tablename__ = "signals"

    signal_id: Mapped[uuid.UUID] = mapped_column(
        UUID(as_uuid=True), primary_key=True, default=uuid.uuid4
    )
    # A webhook can be delivered more than once. The unique constraint is what
    # makes a replay a no-op instead of a second position.
    idempotency_key: Mapped[str] = mapped_column(String(128), nullable=False, unique=True)
    strategy_key: Mapped[str] = mapped_column(String(64), nullable=False)
    symbol: Mapped[str] = mapped_column(String(32), nullable=False)
    side: Mapped[str] = mapped_column(String(16), nullable=False)
    # The body exactly as received, for forensics when a signal turns out to have
    # meant something other than what was parsed from it.
    payload: Mapped[dict[str, Any]] = mapped_column(JSONB, nullable=False)

    # signal_ts is the sender's claim; received_ts is ours. Keeping both is what
    # makes the staleness gate measurable rather than merely enforced.
    signal_ts: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False)
    received_ts: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False)

    rejected_at_gate: Mapped[int | None] = mapped_column(SmallInteger, nullable=True)
    rejection_reason: Mapped[str | None] = mapped_column(String(200), nullable=True)

    __table_args__ = (
        # Serves the "what did this strategy do today" query, which is how the
        # rejection record actually gets read.
        Index("ix_signals_strategy_received_ts", "strategy_key", "received_ts"),
    )


class SnapshotStatus(enum.StrEnum):
    OK = "ok"
    FAILED = "failed"


class BrokerPositionSnapshot(Base):
    """One poll of the broker, successful or not.

    A failed poll is a row, not an absence. If a fetch that could not
    authenticate simply wrote nothing, the account would read as flat, and the
    reconciliation this feeds would compare flat against flat and report health
    while knowing nothing. The check constraint below makes that structural
    rather than a convention someone can forget.
    """

    __tablename__ = "broker_position_snapshots"

    snapshot_id: Mapped[uuid.UUID] = mapped_column(
        UUID(as_uuid=True), primary_key=True, default=uuid.uuid4
    )
    account_id: Mapped[str] = mapped_column(String(64), nullable=False)
    fetched_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False)
    status: Mapped[str] = mapped_column(String(16), nullable=False)
    failure_reason: Mapped[str | None] = mapped_column(String(500), nullable=True)

    positions: Mapped[list[BrokerPosition]] = relationship(
        back_populates="snapshot", cascade="all, delete-orphan"
    )

    __table_args__ = (
        # A failure without a reason is unreadable later, and a success carrying
        # one is a contradiction. Enforced here so no code path can write either.
        CheckConstraint(
            "(status = 'failed' AND failure_reason IS NOT NULL)"
            " OR (status = 'ok' AND failure_reason IS NULL)",
            name="ck_snapshot_reason_matches_status",
        ),
        Index("ix_broker_snapshots_account_fetched_at", "account_id", "fetched_at"),
    )


class BrokerPosition(Base):
    """What the broker reported holding, at one instant.

    Append-only alongside its snapshot rather than a mutable current-state row:
    the position history is what the crowding metric and attribution eventually
    read, and overwriting a current row throws that away.
    """

    __tablename__ = "broker_positions"

    position_id: Mapped[uuid.UUID] = mapped_column(
        UUID(as_uuid=True), primary_key=True, default=uuid.uuid4
    )
    # A real foreign key, unlike the deliberately absent ones on trades and
    # signals: both sides of this relationship land in the same migration, so
    # there is no referent that does not exist yet.
    snapshot_id: Mapped[uuid.UUID] = mapped_column(
        ForeignKey("broker_position_snapshots.snapshot_id", ondelete="CASCADE"),
        nullable=False,
    )
    # Both identifiers, kept separate rather than collapsed. Tradovate's position
    # list is documented as returning a contract id and not a symbol, so folding
    # one into the other would put "2287764" in a column named symbol, and
    # reconciliation compares on symbol. Whichever the broker sends is stored as
    # what it is.
    symbol: Mapped[str | None] = mapped_column(String(32), nullable=True)
    contract_id: Mapped[str | None] = mapped_column(String(64), nullable=True)
    # Signed: negative is short. A separate side column would allow a quantity
    # and a side that disagree.
    net_quantity: Mapped[int] = mapped_column(Integer, nullable=False)
    avg_price: Mapped[Decimal | None] = mapped_column(Numeric(18, 4), nullable=True)

    snapshot: Mapped[BrokerPositionSnapshot] = relationship(back_populates="positions")

    __table_args__ = (
        # Both nullable, but not both absent: a position nothing can identify is
        # not a record of anything.
        CheckConstraint(
            "symbol IS NOT NULL OR contract_id IS NOT NULL",
            name="ck_position_has_an_identifier",
        ),
        # Postgres does not index a foreign key column automatically, and every
        # read of this table goes through its snapshot.
        Index("ix_broker_positions_snapshot_id", "snapshot_id"),
    )
