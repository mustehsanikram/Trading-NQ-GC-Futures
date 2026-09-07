"""Tests for the polling loop.

The two properties worth protecting: a failed poll is still a row, and one bad
cycle does not end the polling. A poller that dies quietly looks exactly like a
healthy one that has nothing to report.
"""

import asyncio
from contextlib import asynccontextmanager
from datetime import UTC, datetime
from decimal import Decimal

from sqlalchemy import func, select

from app.broker import FailureReason, FetchFailed, FetchOk, ObservedPosition
from app.models import BrokerPosition, BrokerPositionSnapshot, SnapshotStatus
from app.poller import build_snapshot, poll_once, run_poller

ACCOUNT = "TEST000000"
NOW = datetime(2026, 9, 3, 12, 0, 0, tzinfo=UTC)
POSITIONS = (ObservedPosition("NQZ5", None, 2, Decimal("24318.25")),)


class _FakeClient:
    """Returns queued results, then repeats the last one."""

    def __init__(self, *results) -> None:
        self._results = list(results)
        self.calls = 0

    async def fetch_positions(self):
        self.calls += 1
        if len(self._results) > 1:
            return self._results.pop(0)
        return self._results[0]


def _factory(session):
    @asynccontextmanager
    async def factory():
        yield session

    return factory


def test_success_becomes_an_ok_snapshot_with_positions() -> None:
    snapshot = build_snapshot(FetchOk(POSITIONS), ACCOUNT, NOW)

    assert snapshot.status == SnapshotStatus.OK
    assert snapshot.failure_reason is None
    assert len(snapshot.positions) == 1
    assert snapshot.positions[0].net_quantity == 2


def test_a_flat_account_is_an_ok_snapshot_with_no_positions() -> None:
    snapshot = build_snapshot(FetchOk(()), ACCOUNT, NOW)

    assert snapshot.status == SnapshotStatus.OK
    assert snapshot.positions == []


def test_failure_becomes_a_failed_snapshot_carrying_the_reason() -> None:
    """The row is the point. A poll that wrote nothing would leave a gap that
    reads as "nothing was happening" rather than "we could not see"."""
    snapshot = build_snapshot(
        FetchFailed(FailureReason.AUTH, "auth rejected: 401"), ACCOUNT, NOW
    )

    assert snapshot.status == SnapshotStatus.FAILED
    assert "auth" in snapshot.failure_reason
    assert "401" in snapshot.failure_reason
    assert snapshot.positions == []


def test_a_long_failure_detail_is_truncated_to_fit_the_column() -> None:
    """Otherwise the insert fails and the record of the failure is itself lost."""
    snapshot = build_snapshot(
        FetchFailed(FailureReason.TRANSPORT, "x" * 2000), ACCOUNT, NOW
    )

    assert len(snapshot.failure_reason) <= 500


async def test_poll_once_persists_a_success(db_session) -> None:
    client = _FakeClient(FetchOk(POSITIONS))

    await poll_once(client, db_session, ACCOUNT)

    stored = (
        await db_session.execute(
            select(BrokerPositionSnapshot).where(BrokerPositionSnapshot.account_id == ACCOUNT)
        )
    ).scalar_one()
    assert stored.status == SnapshotStatus.OK
    positions = (
        await db_session.execute(
            select(BrokerPosition).where(BrokerPosition.snapshot_id == stored.snapshot_id)
        )
    ).scalars().all()
    assert [p.symbol for p in positions] == ["NQZ5"]


async def test_poll_once_persists_a_failure(db_session) -> None:
    client = _FakeClient(FetchFailed(FailureReason.TIMEOUT, "too slow"))

    await poll_once(client, db_session, ACCOUNT)

    stored = (
        await db_session.execute(
            select(BrokerPositionSnapshot).where(BrokerPositionSnapshot.account_id == ACCOUNT)
        )
    ).scalar_one()
    assert stored.status == SnapshotStatus.FAILED
    assert "timeout" in stored.failure_reason


class _StopsAfter:
    """Sets the stop event on its nth call.

    The loop is driven by counting cycles rather than by sleeping and hoping:
    a wall-clock assertion here is flaky, because each cycle writes to a real
    database and "0.06 seconds is enough for three cycles" is not something the
    test can know.
    """

    def __init__(self, stop: asyncio.Event, cycles: int, result=None, raise_on=None) -> None:
        self._stop = stop
        self._cycles = cycles
        self._result = result if result is not None else FetchOk(())
        self._raise_on = raise_on
        self.calls = 0

    async def fetch_positions(self):
        self.calls += 1
        if self.calls >= self._cycles:
            self._stop.set()
        if self.calls == self._raise_on:
            raise RuntimeError("broker client blew up")
        return self._result


async def test_the_loop_records_a_snapshot_every_cycle(db_session) -> None:
    stop = asyncio.Event()
    client = _StopsAfter(stop, cycles=3, result=FetchOk(POSITIONS))

    await asyncio.wait_for(
        run_poller(client, _factory(db_session), ACCOUNT, 0.001, stop), timeout=5
    )

    count = (
        await db_session.execute(
            select(func.count()).select_from(BrokerPositionSnapshot)
        )
    ).scalar_one()
    assert client.calls == 3
    assert count == 3, "one snapshot per cycle, no skipped cycles"


async def test_a_failing_cycle_does_not_end_the_loop(db_session) -> None:
    """The failure mode this guards against is silent: a poller that stopped
    looks the same from the outside as one with nothing to report."""
    stop = asyncio.Event()
    client = _StopsAfter(stop, cycles=3, raise_on=1)

    await asyncio.wait_for(
        run_poller(client, _factory(db_session), ACCOUNT, 0.001, stop), timeout=5
    )

    assert client.calls == 3, "the loop stopped after the first failure"


async def test_stopping_does_not_wait_out_the_interval() -> None:
    """A shutdown should not sit through a full poll interval."""
    client = _FakeClient(FetchOk(()))
    stop = asyncio.Event()

    class _NullSession:
        def add(self, _obj): ...
        async def commit(self): ...

    @asynccontextmanager
    async def factory():
        yield _NullSession()

    stop.set()
    started = asyncio.get_running_loop().time()
    await asyncio.wait_for(
        run_poller(client, factory, ACCOUNT, interval_seconds=30, stop=stop), timeout=2
    )

    assert asyncio.get_running_loop().time() - started < 1
    assert client.calls == 0, "a poller asked to stop should not poll first"


async def test_a_failed_snapshot_does_not_read_as_a_flat_account(db_session) -> None:
    """The done-when for this whole sub-feature.

    A failed poll and a genuinely flat account both have zero position rows, so
    anything that counts positions sees the same number for both. Status is what
    separates them, and a reader that filters on it cannot mistake "we could not
    see" for "there is nothing there".
    """
    failed = build_snapshot(FetchFailed(FailureReason.AUTH, "auth rejected: 401"), ACCOUNT, NOW)
    flat = build_snapshot(FetchOk(()), ACCOUNT, NOW)
    db_session.add_all([failed, flat])
    await db_session.flush()

    position_counts = {
        snapshot.snapshot_id: (
            await db_session.execute(
                select(func.count())
                .select_from(BrokerPosition)
                .where(BrokerPosition.snapshot_id == snapshot.snapshot_id)
            )
        ).scalar_one()
        for snapshot in (failed, flat)
    }
    # Counting positions cannot tell them apart. This is the trap.
    assert set(position_counts.values()) == {0}

    usable = (
        (
            await db_session.execute(
                select(BrokerPositionSnapshot.snapshot_id).where(
                    BrokerPositionSnapshot.status == SnapshotStatus.OK
                )
            )
        )
        .scalars()
        .all()
    )

    assert flat.snapshot_id in usable
    assert failed.snapshot_id not in usable, "a failed poll must not be readable as flat"
    assert failed.failure_reason and "auth" in failed.failure_reason


async def test_a_contract_id_reaches_the_column(db_session) -> None:
    """Repairs F-19.

    Every other persistence fixture carries `contract_id=None`, so dropping it
    from `build_snapshot` would leave the suite green while the column stayed
    null for exactly the broker shape it was added for.
    """
    client = _FakeClient(FetchOk((ObservedPosition(None, "2287764", 2, None),)))

    await poll_once(client, db_session, ACCOUNT)

    stored = (
        await db_session.execute(select(BrokerPosition))
    ).scalar_one()
    assert stored.contract_id == "2287764"
    assert stored.symbol is None
