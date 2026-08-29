"""Structured JSON logging and one log line per request."""

from __future__ import annotations

import logging
import sys
import time
import uuid
from collections.abc import Awaitable, Callable

import structlog
from starlette.requests import Request
from starlette.responses import Response


def build_processors() -> list:
    """The rendering chain, exposed so tests can drive it directly.

    `format_exc_info` is load-bearing: without it `JSONRenderer` serialises
    `exc_info=True` as the literal boolean and the traceback is discarded, so the
    log line advertises exception detail it does not carry.
    """
    return [
        structlog.contextvars.merge_contextvars,
        structlog.processors.add_log_level,
        structlog.processors.TimeStamper(fmt="iso", utc=True),
        structlog.processors.format_exc_info,
        structlog.processors.JSONRenderer(),
    ]


def configure_logging(log_level: str) -> None:
    logging.basicConfig(format="%(message)s", stream=sys.stdout, level=log_level)
    structlog.configure(
        processors=build_processors(),
        logger_factory=structlog.stdlib.LoggerFactory(),
        cache_logger_on_first_use=True,
    )


async def log_requests(
    request: Request,
    call_next: Callable[[Request], Awaitable[Response]],
) -> Response:
    request_id = uuid.uuid4().hex
    started = time.perf_counter()
    log = structlog.get_logger("request")

    def elapsed_ms() -> float:
        return round((time.perf_counter() - started) * 1000, 2)

    try:
        response = await call_next(request)
    except Exception as exc:
        # Without this the failing requests, the ones worth seeing, are the only
        # ones that emit nothing. Same event name and fields as the success path
        # so one log query covers both.
        log.exception(
            "request",
            request_id=request_id,
            method=request.method,
            path=request.url.path,
            status=500,
            duration_ms=elapsed_ms(),
            error_type=type(exc).__name__,
        )
        # Re-raised so the framework still produces its own 500. Swallowing here
        # would turn an error into a silent success.
        raise

    log.info(
        "request",
        request_id=request_id,
        method=request.method,
        path=request.url.path,
        status=response.status_code,
        duration_ms=elapsed_ms(),
    )
    # Echoed so a caller can correlate their request with a log line.
    response.headers["x-request-id"] = request_id
    return response
