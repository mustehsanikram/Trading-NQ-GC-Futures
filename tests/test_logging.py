"""Tests for request logging.

Repairs F-01: a handler that raised produced no log line at all, so failures were
invisible to anything reading logs.

The middleware is driven directly rather than over HTTP, which keeps the test
free of an HTTP client dependency, and events are read through
`structlog.testing.capture_logs` rather than stdout, so the assertions do not
depend on how pytest happens to capture stdlib logging.
"""

import json

import pytest
from starlette.requests import Request
from starlette.responses import Response
from structlog.testing import capture_logs

from app.logging import build_processors, log_requests


def _request(path: str = "/boom") -> Request:
    return Request(
        {
            "type": "http",
            "method": "GET",
            "path": path,
            "raw_path": path.encode(),
            "query_string": b"",
            "headers": [],
            "scheme": "http",
            "server": ("testserver", 80),
            "root_path": "",
        }
    )


async def test_failing_handler_is_logged_and_reraised() -> None:
    async def handler(_: Request) -> Response:
        raise RuntimeError("engine exploded")

    with capture_logs() as events:
        with pytest.raises(RuntimeError, match="engine exploded"):
            await log_requests(_request(), handler)

    assert len(events) == 1
    assert events[0]["event"] == "request"
    assert events[0]["status"] == 500
    assert events[0]["error_type"] == "RuntimeError"
    assert events[0]["path"] == "/boom"
    assert events[0]["method"] == "GET"


async def test_successful_handler_is_logged_with_its_status() -> None:
    async def handler(_: Request) -> Response:
        return Response(status_code=204)

    with capture_logs() as events:
        response = await log_requests(_request("/fine"), handler)

    assert len(events) == 1
    assert events[0]["event"] == "request"
    assert events[0]["status"] == 204
    assert response.headers["x-request-id"] == events[0]["request_id"]


def _render_through_real_chain(event_dict: dict) -> dict:
    """Run an event through the configured processor chain and parse the output.

    Repairs F-08: `capture_logs` intercepts events before the processors run, so
    it cannot see what an operator actually greps. This exercises the real chain.
    """
    processors = build_processors()
    for processor in processors[:-1]:
        event_dict = processor(None, "error", event_dict)
    return json.loads(processors[-1](None, "error", event_dict))


def test_rendered_exception_carries_the_traceback() -> None:
    try:
        raise RuntimeError("engine exploded")
    except RuntimeError:
        rendered = _render_through_real_chain(
            {"event": "request", "status": 500, "exc_info": True}
        )

    # F-07 was exactly this field being the boolean True with no trace attached.
    assert "exc_info" not in rendered
    assert "RuntimeError: engine exploded" in rendered["exception"]
    assert "Traceback" in rendered["exception"]


def test_rendered_event_carries_the_fields_an_operator_greps() -> None:
    rendered = _render_through_real_chain({"event": "request", "status": 204})

    assert rendered["event"] == "request"
    assert rendered["status"] == 204
    assert rendered["level"] == "error"
    assert rendered["timestamp"].endswith("Z")
