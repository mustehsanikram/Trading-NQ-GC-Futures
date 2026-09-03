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


def _complete(**overrides) -> dict:
    base = {
        "env": "local",
        "database_url": "postgresql+asyncpg://u:p@h:5432/d",
        "tradingview_webhook_secret": "a-secret-at-least-16",
        "tradovate_environment": "demo",
        "tradovate_username": "u",
        "tradovate_password": "p",
        "tradovate_app_id": "a",
        "tradovate_cid": "1",
        "tradovate_secret": "s",
        "tradovate_account_id": "ACC1",
    }
    return {**base, **overrides}


@pytest.mark.parametrize(
    "missing",
    [
        "tradovate_environment",
        "tradovate_username",
        "tradovate_password",
        "tradovate_app_id",
        "tradovate_cid",
        "tradovate_secret",
        "tradovate_account_id",
    ],
)
def test_every_tradovate_credential_is_required(
    monkeypatch: pytest.MonkeyPatch, missing: str
) -> None:
    """An observer that silently observes nothing is worse than one that will
    not start: a client returning no positions reads as a flat account."""
    monkeypatch.delenv(missing.upper(), raising=False)
    fields = _complete()
    del fields[missing]

    with pytest.raises(ValidationError) as raised:
        Settings(**fields, _env_file=None)

    assert any(error["loc"][0] == missing for error in raised.value.errors())


def test_base_url_is_derived_from_the_environment() -> None:
    """Derived rather than configured: a free-text URL can be typo'd into
    pointing somewhere unexpected, and this client will place orders later."""
    demo = Settings(**_complete(tradovate_environment="demo"), _env_file=None)
    live = Settings(**_complete(tradovate_environment="live"), _env_file=None)

    assert "demo" in demo.tradovate_base_url
    assert "live" in live.tradovate_base_url
    assert demo.tradovate_base_url != live.tradovate_base_url


def test_an_invalid_environment_is_rejected() -> None:
    with pytest.raises(ValidationError):
        Settings(**_complete(tradovate_environment="production"), _env_file=None)


def test_credentials_do_not_leak_in_a_repr() -> None:
    """`settings` can end up in a log line or a traceback. SecretStr keeps the
    value out of both without anyone having to remember to redact it."""
    settings = Settings(
        **_complete(tradovate_password="hunter2-real", tradovate_secret="sk-real"),
        _env_file=None,
    )

    rendered = repr(settings) + str(settings)

    assert "hunter2-real" not in rendered
    assert "sk-real" not in rendered
    # Still retrievable when actually needed.
    assert settings.tradovate_password.get_secret_value() == "hunter2-real"
