"""Tests for configuration normalization.

Render's managed Postgres hands out a `postgres://` connection string, which the
async engine rejects. The validator under test rewrites it, so a deploy works
against Render's generated value unmodified. Getting this wrong breaks the
service at startup in production and nowhere else.
"""

import pytest
from pydantic import ValidationError

from app.config import Settings


@pytest.mark.parametrize(
    ("supplied", "expected"),
    [
        (
            "postgres://user:pass@host:5432/db",
            "postgresql+asyncpg://user:pass@host:5432/db",
        ),
        (
            "postgresql://user:pass@host:5432/db",
            "postgresql+asyncpg://user:pass@host:5432/db",
        ),
        (
            "postgresql+asyncpg://user:pass@host:5432/db",
            "postgresql+asyncpg://user:pass@host:5432/db",
        ),
    ],
)
def test_database_url_normalised_to_async_driver(supplied: str, expected: str) -> None:
    settings = Settings(env="local", database_url=supplied)

    assert settings.database_url == expected


def test_missing_required_field_is_rejected(monkeypatch: pytest.MonkeyPatch) -> None:
    # Both sources have to be shut off: the process environment, and the local
    # .env file that pydantic-settings reads by default. Without `_env_file=None`
    # this passes or fails depending on whether the developer happens to have a
    # .env on disk, which is exactly the kind of test that lies.
    monkeypatch.delenv("DATABASE_URL", raising=False)

    with pytest.raises(ValidationError):
        Settings(env="local", _env_file=None)
