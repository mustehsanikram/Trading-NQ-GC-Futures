"""Typed application configuration.

Settings are read once at import, and a missing required variable stops the
process instead of falling back to a default. A trading service that silently
connects to the wrong database writes fills to the wrong place and stays wrong
until someone reads the ledger, so failing at startup is the cheap outcome.
"""

from __future__ import annotations

import sys
from functools import lru_cache
from typing import Literal

from pydantic import Field, ValidationError, field_validator
from pydantic_settings import BaseSettings, SettingsConfigDict


class Settings(BaseSettings):
    model_config = SettingsConfigDict(
        env_file=".env",
        env_file_encoding="utf-8",
        extra="ignore",
    )

    env: Literal["local", "dev", "prod"]
    database_url: str
    log_level: str = "INFO"
    db_pool_size: int = Field(default=5, ge=1, le=20)
    # Bounded deliberately. SQLAlchemy defaults this to 10, which with the pool
    # size above allows 15 connections per instance; a small managed Postgres
    # plan does not have that to spare once a rolling deploy overlaps two of them.
    db_max_overflow: int = Field(default=5, ge=0, le=20)
    # An unauthenticated order-intake endpoint is the worst failure this service
    # can have, so the secret is required rather than optional: the process will
    # not start without one.
    tradingview_webhook_secret: str = Field(min_length=16)
    # Measured before it is enforced. A fixed window against a third party's
    # clock rejects everything if there is skew, so the observed delta is logged
    # on every request and this threshold is meant to be tuned from that data.
    signal_staleness_ms: int = Field(default=2000, ge=0)
    # The one endpoint exposed to the internet parses its body before any
    # credential is checked, because the secret can travel in it. A TradingView
    # alert body is well under 8KB.
    max_signal_body_bytes: int = Field(default=8192, ge=512)
    # In-process and per instance. See app/ratelimit.py for what that does and
    # does not protect against.
    signal_rate_limit_per_minute: int = Field(default=60, ge=1)

    @field_validator("database_url")
    @classmethod
    def _require_async_driver(cls, value: str) -> str:
        """Render hands out `postgres://...`, which the async engine rejects.

        Normalising here means the deployed service works with Render's
        generated connection string unmodified.
        """
        for prefix in ("postgresql://", "postgres://"):
            if value.startswith(prefix):
                return "postgresql+asyncpg://" + value[len(prefix) :]
        return value


@lru_cache(maxsize=1)
def get_settings() -> Settings:
    """Build settings from the environment. Cached so the process reads once."""
    # Required fields come from the environment, which the type checker cannot see.
    return Settings()  # type: ignore[call-arg]


def _load_or_exit() -> Settings:
    try:
        return get_settings()
    except ValidationError as exc:
        print("Configuration error. Fix these environment variables:", file=sys.stderr)
        for error in exc.errors():
            variable = str(error["loc"][0]).upper()
            print(f"  {variable}: {error['msg']}", file=sys.stderr)
        raise SystemExit(1) from exc


settings = _load_or_exit()
