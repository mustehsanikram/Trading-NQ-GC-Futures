"""In-process rate limiting for the signal endpoint.

Two deliberate limitations, recorded rather than implied away:

**It is per process.** Render can run more than one instance, and each keeps its
own counter, so the effective ceiling is the configured limit times the instance
count. This is real protection against one noisy sender and none against a
distributed one.

**It keys on the direct peer, not `X-Forwarded-For`.** Behind a proxy that
collapses to a single key, making the limit effectively global rather than
per-client. That is the better trade here: this endpoint has one legitimate
sender, and a per-client limit keyed on a spoofable header would be bypassed by
rotating the value, which is worse than a global limit that cannot be.
"""

from __future__ import annotations

import time
from collections import defaultdict

from fastapi import HTTPException, Request, status

from app.config import settings

WINDOW_SECONDS = 60.0

# A cap on distinct keys, so an attacker rotating source addresses grows memory
# by a bounded amount rather than without limit.
_MAX_TRACKED_KEYS = 10_000


class FixedWindowLimiter:
    """Counts hits per key inside a fixed window.

    `now` is a parameter rather than read inside, so the boundaries can be tested
    exactly instead of by sleeping.
    """

    def __init__(self, window_seconds: float = WINDOW_SECONDS) -> None:
        self._window = window_seconds
        self._counts: dict[str, int] = defaultdict(int)
        self._window_start: float = 0.0

    def allow(self, key: str, limit: int, now: float) -> bool:
        if now - self._window_start >= self._window:
            self._counts.clear()
            self._window_start = now

        if key not in self._counts and len(self._counts) >= _MAX_TRACKED_KEYS:
            # Refuse rather than grow without bound. A caller arriving after the
            # table is full waits for the next window.
            return False

        self._counts[key] += 1
        return self._counts[key] <= limit


_limiter = FixedWindowLimiter()


async def enforce_rate_limit(request: Request) -> None:
    key = request.client.host if request.client else "unknown"
    limit = settings.signal_rate_limit_per_minute

    if not _limiter.allow(key, limit, time.monotonic()):
        raise HTTPException(
            status_code=status.HTTP_429_TOO_MANY_REQUESTS,
            detail=f"rate limit exceeded: {limit} requests per minute",
        )
