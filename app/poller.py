"""Broker position polling.

One snapshot per cycle, success or failure, never a skipped cycle. A poll that
fails and writes nothing would leave a gap that reads as "nothing was happening"
rather than "we could not see", which is the distinction this whole sub-feature
is built around.

The loop catches inside the cycle rather than around it: one bad poll must not
end the polling.
"""

from __future__ import annotations

import asyncio
import uuid
from datetime import UTC, datetime

import structlog

from app.broker import FetchOk, FetchResult, TradovateClient
from app.models import BrokerPosition, BrokerPositionSnapshot, SnapshotStatus

# failure_reason is varchar(500); a long transport error would otherwise fail
# the insert and lose the very record that says the poll failed.
_MAX_REASON = 500


def build_snapshot(
    result: FetchResult, account_id: str, fetched_at: datetime
) -> BrokerPositionSnapshot:
    """Turn a fetch result into the row that records it.

    The snapshot id is generated here rather than left to the column default, so
    a caller can use it after commit without depending on the session's
    expire-on-commit setting.
    """
    snapshot_id = uuid.uuid4()

    if isinstance(result, FetchOk):
        snapshot = BrokerPositionSnapshot(
            snapshot_id=snapshot_id,
            account_id=account_id,
            fetched_at=fetched_at,
            status=SnapshotStatus.OK,
            failure_reason=None,
        )
        snapshot.positions = [
            BrokerPosition(
                symbol=position.symbol,
                contract_id=position.contract_id,
                net_quantity=position.net_quantity,
                avg_price=position.avg_price,
            )
            for position in result.positions
        ]
        return snapshot

    return BrokerPositionSnapshot(
        snapshot_id=snapshot_id,
        account_id=account_id,
        fetched_at=fetched_at,
        status=SnapshotStatus.FAILED,
        failure_reason=f"{result.reason}: {result.detail}"[:_MAX_REASON],
    )


async def poll_once(client: TradovateClient, session, account_id: str) -> BrokerPositionSnapshot:
    result = await client.fetch_positions()
    snapshot = build_snapshot(result, account_id, datetime.now(UTC))
    session.add(snapshot)
    await session.commit()

    structlog.get_logger("poller").info(
        "broker_snapshot_recorded",
        status=snapshot.status,
        positions=len(snapshot.positions) if snapshot.status == SnapshotStatus.OK else 0,
        failure_reason=snapshot.failure_reason,
    )
    return snapshot


async def run_poller(
    client: TradovateClient,
    session_factory,
    account_id: str,
    interval_seconds: float,
    stop: asyncio.Event,
) -> None:
    """Poll until asked to stop.

    Waits on the stop event with the interval as a timeout, so the loop is both
    paced and immediately interruptible: a shutdown does not have to sit through
    a full interval.
    """
    log = structlog.get_logger("poller")

    while not stop.is_set():
        try:
            async with session_factory() as session:
                await poll_once(client, session, account_id)
        except Exception as exc:
            # Inside the cycle on purpose. A failed write, an unexpected error,
            # anything: the loop has to come back and try again, because a
            # poller that dies quietly looks exactly like a healthy one.
            log.exception(
                "broker_poll_cycle_failed", error=str(exc), error_type=type(exc).__name__
            )

        try:
            await asyncio.wait_for(stop.wait(), timeout=interval_seconds)
        except TimeoutError:
            pass
