"""Tests for the rate limiter.

Repairs F-12. `now` is injected rather than read from the clock, so the window
boundary is asserted exactly instead of by sleeping, which would make the test
both slow and flaky.
"""

from app.ratelimit import _MAX_TRACKED_KEYS, FixedWindowLimiter


def test_allows_up_to_the_limit_then_refuses() -> None:
    limiter = FixedWindowLimiter(window_seconds=60)

    allowed = [limiter.allow("1.2.3.4", limit=3, now=100.0) for _ in range(5)]

    assert allowed == [True, True, True, False, False]


def test_window_resets_and_the_caller_is_allowed_again() -> None:
    limiter = FixedWindowLimiter(window_seconds=60)
    for _ in range(3):
        limiter.allow("1.2.3.4", limit=3, now=100.0)

    assert limiter.allow("1.2.3.4", limit=3, now=159.9) is False, "still inside the window"
    assert limiter.allow("1.2.3.4", limit=3, now=160.0) is True, "window elapsed"


def test_callers_are_counted_separately() -> None:
    limiter = FixedWindowLimiter(window_seconds=60)

    for _ in range(3):
        limiter.allow("1.1.1.1", limit=3, now=100.0)

    assert limiter.allow("1.1.1.1", limit=3, now=100.0) is False
    assert limiter.allow("2.2.2.2", limit=3, now=100.0) is True


def test_key_table_is_bounded() -> None:
    """An attacker rotating source addresses must not grow memory without limit.

    Past the cap a new key is refused rather than tracked, so the table stops
    growing instead of becoming the denial of service it was meant to prevent.
    """
    limiter = FixedWindowLimiter(window_seconds=60)

    for index in range(_MAX_TRACKED_KEYS):
        assert limiter.allow(f"key-{index}", limit=10, now=100.0) is True

    assert limiter.allow("one-too-many", limit=10, now=100.0) is False
    # An address already being tracked is unaffected by the table being full.
    assert limiter.allow("key-0", limit=10, now=100.0) is True
