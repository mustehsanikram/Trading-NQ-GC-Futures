"""Tests for gate evaluation.

The staleness threshold is tested at its boundary rather than well inside it,
because an off-by-one here means either every signal is rejected or none are,
and both look like the system working until you read the signals table.
"""

from datetime import UTC, datetime, timedelta

import pytest

from app.gates import GATE_INTAKE, evaluate_staleness, signal_age_ms

NOW = datetime(2026, 8, 30, 12, 0, 0, tzinfo=UTC)


@pytest.mark.parametrize(
    ("age_ms", "expected_gate"),
    [
        (0, None),
        (1999, None),
        (2000, None),  # exactly at threshold is not "exceeds"
        (2001, GATE_INTAKE),
        (5000, GATE_INTAKE),
    ],
)
def test_staleness_boundary(age_ms: float, expected_gate: int | None) -> None:
    gate, reason = evaluate_staleness(age_ms, threshold_ms=2000)

    assert gate == expected_gate
    assert (reason is None) == (expected_gate is None)


def test_rejection_reason_names_both_numbers() -> None:
    """The reason is read by a human asking why a signal did not trade."""
    _, reason = evaluate_staleness(5000, threshold_ms=2000)

    assert "5000ms" in reason
    assert "2000ms" in reason


def test_age_is_positive_when_signal_is_older_than_now() -> None:
    sent = NOW - timedelta(seconds=3)

    assert signal_age_ms(sent, NOW) == pytest.approx(3000)


def test_age_is_negative_when_sender_clock_runs_ahead() -> None:
    """A future-dated signal produces a negative age.

    The staleness threshold does not catch this: a sender whose clock is ahead,
    or one that lies, never trips the gate. The age is logged on every request
    so the case is visible rather than silent.
    """
    sent = NOW + timedelta(seconds=30)

    age = signal_age_ms(sent, NOW)

    assert age == pytest.approx(-30000)
    assert evaluate_staleness(age, threshold_ms=2000) == (None, None)
