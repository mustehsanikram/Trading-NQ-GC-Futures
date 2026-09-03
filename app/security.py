"""Webhook authentication.

The secret can arrive in a header or in the JSON body. Both are supported
because TradingView's alert webhooks cannot set custom HTTP headers, so a
header-only check would be unusable with the sender this endpoint exists for.
Relays that can set headers (TradersPost) should use the header.

The secret is never logged, at any level.
"""

from __future__ import annotations

import hmac

from fastapi import HTTPException, Request, status

from app.config import settings

SECRET_HEADER = "x-webhook-secret"
_BODY_FIELD = "secret"


async def enforce_body_limit(request: Request) -> None:
    """Reject an oversized body before anything parses it.

    Authentication has to read the body, because the secret can travel there, so
    without this the cheapest request for an attacker to make is the one that has
    not authenticated yet. Ordering this after the credential check would leave
    the finding in place.

    Residual: `Content-Length` is absent on chunked requests, so those are only
    caught after Starlette has buffered them. Every sender this endpoint exists
    for declares a length.
    """
    limit = settings.max_signal_body_bytes

    declared = request.headers.get("content-length")
    if declared is not None and declared.isdigit() and int(declared) > limit:
        raise HTTPException(
            status_code=status.HTTP_413_CONTENT_TOO_LARGE,
            detail=f"body exceeds {limit} bytes",
        )

    if len(await request.body()) > limit:
        raise HTTPException(
            status_code=status.HTTP_413_CONTENT_TOO_LARGE,
            detail=f"body exceeds {limit} bytes",
        )


async def _supplied_secret(request: Request) -> str | None:
    header_value = request.headers.get(SECRET_HEADER)
    if header_value is not None:
        return header_value

    try:
        body = await request.json()
    except Exception:
        # A malformed body is an authentication failure here, not a 422. The
        # endpoint never runs, so it cannot leak whether the secret was right.
        return None

    if not isinstance(body, dict):
        return None
    value = body.get(_BODY_FIELD)
    return value if isinstance(value, str) else None


async def verify_webhook_secret(request: Request) -> None:
    supplied = await _supplied_secret(request)

    if supplied is None:
        raise HTTPException(
            status_code=status.HTTP_401_UNAUTHORIZED, detail="missing webhook secret"
        )

    # Encoded because compare_digest rejects non-ASCII str, and a caller controls
    # this value. Constant time so a wrong secret cannot be discovered by timing.
    if not hmac.compare_digest(
        supplied.encode("utf-8"), settings.tradingview_webhook_secret.encode("utf-8")
    ):
        raise HTTPException(
            status_code=status.HTTP_401_UNAUTHORIZED, detail="invalid webhook secret"
        )
