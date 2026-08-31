"""Tests for webhook authentication.

An unauthenticated order-intake endpoint is the worst failure this service can
have, so these cover the ways a request can fail to authenticate as carefully as
the way it succeeds.
"""

import json

import pytest
from fastapi import HTTPException
from starlette.requests import Request

from app.config import settings
from app.security import SECRET_HEADER, verify_webhook_secret

VALID = settings.tradingview_webhook_secret


def _request(headers: dict[str, str] | None = None, body: bytes = b"") -> Request:
    raw_headers = [(k.lower().encode(), v.encode()) for k, v in (headers or {}).items()]
    scope = {
        "type": "http",
        "method": "POST",
        "path": "/signals",
        "raw_path": b"/signals",
        "query_string": b"",
        "headers": raw_headers,
        "scheme": "http",
        "server": ("testserver", 80),
        "root_path": "",
    }

    async def receive() -> dict:
        return {"type": "http.request", "body": body, "more_body": False}

    return Request(scope, receive)


async def test_correct_secret_in_header_passes() -> None:
    await verify_webhook_secret(_request(headers={SECRET_HEADER: VALID}))


async def test_correct_secret_in_body_passes() -> None:
    """TradingView cannot set custom headers, so the body path must work."""
    body = json.dumps({"secret": VALID, "strategy": "NQ-ORB-Fade"}).encode()

    await verify_webhook_secret(_request(body=body))


@pytest.mark.parametrize(
    ("label", "headers", "body"),
    [
        ("no secret anywhere", None, b"{}"),
        ("wrong header", {SECRET_HEADER: "wrong-secret-value-x"}, b"{}"),
        ("wrong body field", None, json.dumps({"secret": "wrong-secret-value-x"}).encode()),
        ("empty secret", {SECRET_HEADER: ""}, b"{}"),
        ("malformed body", None, b"not json at all"),
        ("body is a list", None, b'["not", "a", "dict"]'),
        ("secret is not a string", None, json.dumps({"secret": 12345}).encode()),
    ],
)
async def test_rejected(label: str, headers: dict[str, str] | None, body: bytes) -> None:
    with pytest.raises(HTTPException) as raised:
        await verify_webhook_secret(_request(headers=headers, body=body))

    assert raised.value.status_code == 401, label


async def test_header_wins_over_body() -> None:
    """A correct header is not rescued by a wrong body, or vice versa.

    Checking only one source, or falling back after a failed comparison, would
    let an attacker supply both and pass on whichever the code happened to read.
    """
    body = json.dumps({"secret": VALID}).encode()

    with pytest.raises(HTTPException) as raised:
        await verify_webhook_secret(
            _request(headers={SECRET_HEADER: "wrong-secret-value-x"}, body=body)
        )

    assert raised.value.status_code == 401
