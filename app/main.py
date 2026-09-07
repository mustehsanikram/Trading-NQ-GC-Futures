"""FastAPI application factory and route registration."""

from __future__ import annotations

import asyncio
from collections.abc import AsyncIterator
from contextlib import asynccontextmanager

import httpx
import structlog
from fastapi import FastAPI, Response
from sqlalchemy import text

from app.broker import TradovateClient
from app.config import settings
from app.db import SessionFactory, engine
from app.logging import configure_logging, log_requests
from app.poller import run_poller
from app.signals import router as signals_router

# An unreachable host hangs rather than refusing, so the check needs its own
# deadline. Render polls this endpoint; a hanging check reads as a dead service.
_DATABASE_CHECK_TIMEOUT_SECONDS = 3.0


async def _database_reachable() -> bool:
    try:
        async with asyncio.timeout(_DATABASE_CHECK_TIMEOUT_SECONDS):
            async with engine.connect() as connection:
                await connection.execute(text("SELECT 1"))
    except Exception as exc:
        # Deliberately broad: a health check must never be the reason a request
        # fails. A refused connection surfaces as OSError, not SQLAlchemyError,
        # and a timeout as TimeoutError.
        structlog.get_logger("health").warning(
            "database_check_failed",
            error=str(exc),
            error_type=type(exc).__name__,
        )
        return False
    return True


@asynccontextmanager
async def lifespan(_: FastAPI) -> AsyncIterator[None]:
    log = structlog.get_logger("app")
    stop = asyncio.Event()
    task: asyncio.Task[None] | None = None
    http: httpx.AsyncClient | None = None

    if settings.broker_poller_enabled:
        # The lifespan owns the client because something has to: the adapter is
        # handed one and never closes it.
        http = httpx.AsyncClient(base_url=settings.tradovate_base_url)
        task = asyncio.create_task(
            run_poller(
                TradovateClient(http),
                SessionFactory,
                settings.tradovate_account_id,
                settings.broker_poll_interval_seconds,
                stop,
            )
        )
        log.info("broker_poller_started", interval=settings.broker_poll_interval_seconds)
    else:
        log.info("broker_poller_disabled")

    yield

    if task is not None:
        stop.set()
        await task
        log.info("broker_poller_stopped")
    if http is not None:
        await http.aclose()

    # Without this the pool's connections are only released when the process
    # dies. During a rolling deploy the old and new instances overlap, and a
    # small managed Postgres runs out of connection slots before the old one
    # exits.
    await engine.dispose()
    log.info("engine_disposed")


def create_app() -> FastAPI:
    configure_logging(settings.log_level)

    app = FastAPI(
        lifespan=lifespan,
        title="Trading NQ/GC decision service",
        version="0.1.0",
        # Interactive docs describe every endpoint, including the order path.
        # Local only.
        docs_url="/docs" if settings.env == "local" else None,
        redoc_url=None,
    )

    app.middleware("http")(log_requests)
    app.include_router(signals_router)

    @app.get("/health/live")
    async def liveness() -> dict[str, str]:
        """Process is up. Never touches the database, so a database outage
        does not get the container restarted."""
        return {"status": "ok"}

    @app.get("/health")
    async def readiness(response: Response) -> dict[str, object]:
        checks = {"database": "ok" if await _database_reachable() else "fail"}
        healthy = all(result == "ok" for result in checks.values())
        if not healthy:
            response.status_code = 503
        return {"status": "ok" if healthy else "degraded", "checks": checks}

    return app


app = create_app()
