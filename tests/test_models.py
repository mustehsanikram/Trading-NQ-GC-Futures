"""Tests for the trade record.

`trades` is read by slippage reporting, the sequential test, frequency drift,
crowding, and attribution. A defect in its constraints or its numeric handling
would not surface as a crash, it would surface as a plausible wrong number in
one of those, which is the worst way to find it.
"""

from datetime import UTC, datetime
from decimal import Decimal

import pytest
from sqlalchemy import func, select
from sqlalchemy.exc import IntegrityError

from app.models import (
    BrokerPosition,
    BrokerPositionSnapshot,
    ExitReason,
    MarketSession,
    SnapshotStatus,
    Trade,
)

NOW = datetime(2026, 9, 3, 12, 0, 0, tzinfo=UTC)


def _trade(**overrides) -> Trade:
    defaults = dict(
        broker_fill_id="fill-0001",
        strategy_key="NQ-ORB-Fade",
        strategy_git_sha="8f2c1ae0000000000000000000000000000000aa",
        account_id="personal",
        regime_label="chop/vol-contracting",
        session=MarketSession.NY,
        minutes_to_event=1068,
        signal_ts=datetime(2026, 8, 29, 15, 31, 4, tzinfo=UTC),
        symbol="NQZ5",
        intended_price=Decimal("24318.2500"),
        intended_size=2,
        fill_ts=datetime(2026, 8, 29, 15, 31, 5, tzinfo=UTC),
        filled_price=Decimal("24318.7500"),
        filled_size=2,
        realized_slippage_ticks=Decimal("2.0000"),
    )
    return Trade(**{**defaults, **overrides})


async def test_duplicate_broker_fill_id_is_rejected(db_session) -> None:
    """A re-delivered fill must not record twice.

    Without this constraint every downstream metric silently doubles, which is
    the failure mode that looks like a profitable strategy.
    """
    db_session.add(_trade(broker_fill_id="fill-dup"))
    await db_session.flush()

    db_session.add(_trade(broker_fill_id="fill-dup"))

    with pytest.raises(IntegrityError):
        await db_session.flush()


async def test_prices_round_trip_as_exact_decimals(db_session) -> None:
    """numeric(18,4) must come back as Decimal, never float.

    A float round-trip loses cents at scale, and every R multiple downstream is
    computed from these two columns.
    """
    db_session.add(
        _trade(
            broker_fill_id="fill-precision",
            intended_price=Decimal("24318.2525"),
            filled_price=Decimal("24318.7575"),
        )
    )
    await db_session.flush()
    db_session.expunge_all()

    stored = (
        await db_session.execute(
            select(Trade).where(Trade.broker_fill_id == "fill-precision")
        )
    ).scalar_one()

    assert isinstance(stored.intended_price, Decimal)
    assert stored.intended_price == Decimal("24318.2525")
    assert stored.filled_price == Decimal("24318.7575")


async def test_outcome_columns_start_empty(db_session) -> None:
    """R multiple, excursions, and exit reason are unknown until close.

    exit_reason in particular has nothing that writes it yet: exit management
    has no build-plan item.
    """
    db_session.add(_trade(broker_fill_id="fill-open"))
    await db_session.flush()
    db_session.expunge_all()

    stored = (
        await db_session.execute(
            select(Trade).where(Trade.broker_fill_id == "fill-open")
        )
    ).scalar_one()

    assert stored.r_multiple is None
    assert stored.mae is None
    assert stored.mfe is None
    assert stored.exit_reason is None


@pytest.mark.parametrize(
    ("enum_type", "valid", "invalid"),
    [
        (MarketSession, "ny", "sydney"),
        (ExitReason, "stop", "vibes"),
    ],
)
def test_enum_rejects_unknown_values(enum_type, valid: str, invalid: str) -> None:
    """Validation is Python-side only.

    Per decision D4 these are stored as varchar so new values need no migration.
    The database will accept any string in the column; this enum is what stops
    one being written.
    """
    assert enum_type(valid).value == valid

    with pytest.raises(ValueError):
        enum_type(invalid)


async def test_a_failed_snapshot_without_a_reason_is_rejected(db_session) -> None:
    """The check constraint, exercised through the ORM rather than psql.

    A failure with no reason is unreadable later, and the point of putting this
    in the schema was that no code path can write one.
    """
    db_session.add(
        BrokerPositionSnapshot(
            account_id="ACC",
            fetched_at=NOW,
            status=SnapshotStatus.FAILED,
            failure_reason=None,
        )
    )

    with pytest.raises(IntegrityError):
        await db_session.flush()


async def test_a_successful_snapshot_carrying_a_reason_is_rejected(db_session) -> None:
    db_session.add(
        BrokerPositionSnapshot(
            account_id="ACC",
            fetched_at=NOW,
            status=SnapshotStatus.OK,
            failure_reason="but why",
        )
    )

    with pytest.raises(IntegrityError):
        await db_session.flush()


async def test_deleting_a_snapshot_removes_its_positions(db_session) -> None:
    """Positions have no meaning without the snapshot that observed them."""
    snapshot = BrokerPositionSnapshot(
        account_id="ACC", fetched_at=NOW, status=SnapshotStatus.OK, failure_reason=None
    )
    snapshot.positions = [BrokerPosition(symbol="NQZ5", net_quantity=1, avg_price=None)]
    db_session.add(snapshot)
    await db_session.flush()

    await db_session.delete(snapshot)
    await db_session.flush()

    remaining = (
        await db_session.execute(select(func.count()).select_from(BrokerPosition))
    ).scalar_one()
    assert remaining == 0
