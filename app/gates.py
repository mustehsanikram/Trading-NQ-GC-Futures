"""Gate evaluation for the decision path.

Each gate can only reject. A gate returns the gate number that stopped a signal
and why, or `None` when the signal survives it. Keeping this as plain functions
over values, rather than logic inside the route, is what lets the thresholds be
tested at their boundaries without a request.
"""

from __future__ import annotations

from datetime import datetime

GATE_INTAKE = 1


def signal_age_ms(signal_ts: datetime, received_ts: datetime) -> float:
    """Positive means the signal is older than now.

    Negative means the sender's clock is ahead of ours, which the staleness
    threshold does not catch. It is logged on every request so the real
    distribution is visible before anyone tightens the threshold.
    """
    return (received_ts - signal_ts).total_seconds() * 1000


def evaluate_staleness(
    age_ms: float, threshold_ms: int
) -> tuple[int | None, str | None]:
    if age_ms > threshold_ms:
        return GATE_INTAKE, f"stale by {age_ms:.0f}ms, threshold {threshold_ms}ms"
    return None, None
