"""Tests for the database engine configuration.

Repairs F-02. The pool is bounded on purpose: SQLAlchemy's default
`max_overflow` of 10 on top of a pool size of 5 allows 15 connections per
instance, which a small managed Postgres cannot spare when a rolling deploy has
two instances alive at once.
"""

from app.config import Settings
from app.db import engine


def test_pool_is_bounded_below_the_sqlalchemy_default() -> None:
    # _max_overflow is private, and it is the only place the effective value is
    # observable. Asserting on the constant we passed in would prove nothing.
    assert engine.pool._max_overflow < 10
    assert engine.pool._max_overflow == Settings(
        env="local", database_url="postgresql+asyncpg://u:p@h:5432/d"
    ).db_max_overflow


def test_pool_overflow_is_configurable() -> None:
    configured = Settings(
        env="local",
        database_url="postgresql+asyncpg://u:p@h:5432/d",
        db_max_overflow=2,
    )

    assert configured.db_max_overflow == 2
