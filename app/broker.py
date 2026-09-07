"""Tradovate adapter.

Every Tradovate-specific detail lives here: the endpoint paths, the request
shapes, and the mapping from their response to ours. Nothing outside this module
imports those shapes, so correcting them against the live API is a small diff
rather than a hunt.

> **TODO (confirm).** The paths and response fields below are written from the
> documented API and have never been called. No credentials were used or
> requested. Confirming them against a real demo account is a manual step, and
> until it happens this adapter is correct against a contract rather than
> against the service.

The result type is the point. `fetch_positions` returns `FetchOk` or
`FetchFailed`, never a bare list, so "the account is flat" and "the call did not
work" cannot be confused by any caller. Returning `[]` for both is the failure
this whole sub-feature exists to prevent: reconciliation would compare flat
against flat and report health while knowing nothing.
"""

from __future__ import annotations

import enum
from dataclasses import dataclass
from decimal import Decimal, InvalidOperation
from typing import Any

import httpx
import structlog

from app.config import settings

_AUTH_PATH = "/auth/accesstokenrequest"
_POSITIONS_PATH = "/position/list"
_TIMEOUT_SECONDS = 10.0


class FailureReason(enum.StrEnum):
    AUTH = "auth"
    TIMEOUT = "timeout"
    TRANSPORT = "transport"
    MALFORMED = "malformed"


@dataclass(frozen=True, slots=True)
class ObservedPosition:
    """Whichever identifier the broker sent, stored as what it is.

    Both are optional and at least one is required. Collapsing them put a
    contract id in a field named `symbol`, and reconciliation compares on
    symbol, so every position would have read as a mismatch.
    """

    symbol: str | None
    contract_id: str | None
    # Signed: negative is short.
    net_quantity: int
    avg_price: Decimal | None


@dataclass(frozen=True, slots=True)
class FetchOk:
    """The broker answered. An empty tuple means a genuinely flat account."""

    positions: tuple[ObservedPosition, ...]


@dataclass(frozen=True, slots=True)
class FetchFailed:
    reason: FailureReason
    detail: str


FetchResult = FetchOk | FetchFailed


def _parse_positions(body: Any) -> tuple[ObservedPosition, ...] | None:
    """Map the broker's response, or return None if it is not what we expect.

    None rather than a partial list: a shape change that silently yields fewer
    positions is the same failure as returning none at all, and harder to see.

    > TODO (confirm): field names against the live API.
    """
    if not isinstance(body, list):
        return None

    parsed: list[ObservedPosition] = []
    for item in body:
        if not isinstance(item, dict):
            return None
        raw_symbol = item.get("symbol")
        raw_contract = item.get("contractId")
        symbol = str(raw_symbol) if raw_symbol is not None else None
        contract_id = str(raw_contract) if raw_contract is not None else None

        quantity = item.get("netPos")
        # No fallback between the two. A position nothing can identify is not a
        # record of anything, and guessing which field is which is how a
        # contract id ends up compared against a symbol.
        if (symbol is None and contract_id is None) or not isinstance(quantity, int):
            return None

        raw_price = item.get("netPrice")
        try:
            price = None if raw_price is None else Decimal(str(raw_price))
        except (InvalidOperation, ValueError):
            return None

        parsed.append(
            ObservedPosition(
                symbol=symbol,
                contract_id=contract_id,
                net_quantity=quantity,
                avg_price=price,
            )
        )

    return tuple(parsed)


class TradovateClient:
    """Authenticates and reads positions. Read-only: this class has no method
    that changes anything at the broker."""

    def __init__(self, client: httpx.AsyncClient) -> None:
        self._client = client

    async def fetch_positions(self) -> FetchResult:
        log = structlog.get_logger("broker")
        try:
            # Authenticated per fetch rather than cached. The poll interval is
            # minutes, so the extra call is cheap, and a cached token that has
            # expired fails in a way that looks like an empty account.
            auth = await self._client.post(
                _AUTH_PATH,
                json={
                    "name": settings.tradovate_username,
                    "password": settings.tradovate_password.get_secret_value(),
                    "appId": settings.tradovate_app_id,
                    "cid": settings.tradovate_cid,
                    "sec": settings.tradovate_secret.get_secret_value(),
                },
                timeout=_TIMEOUT_SECONDS,
            )
            if auth.status_code in (401, 403):
                return FetchFailed(FailureReason.AUTH, f"auth rejected: {auth.status_code}")
            auth.raise_for_status()

            token = auth.json().get("accessToken")
            if not isinstance(token, str) or not token:
                return FetchFailed(FailureReason.AUTH, "no access token in auth response")

            response = await self._client.get(
                _POSITIONS_PATH,
                headers={"Authorization": f"Bearer {token}"},
                params={"accountId": settings.tradovate_account_id},
                timeout=_TIMEOUT_SECONDS,
            )
            if response.status_code in (401, 403):
                return FetchFailed(
                    FailureReason.AUTH, f"positions rejected: {response.status_code}"
                )
            response.raise_for_status()

            positions = _parse_positions(response.json())

        except httpx.TimeoutException as exc:
            return FetchFailed(FailureReason.TIMEOUT, f"{type(exc).__name__}: {exc}")
        except httpx.HTTPError as exc:
            return FetchFailed(FailureReason.TRANSPORT, f"{type(exc).__name__}: {exc}")
        except ValueError as exc:
            # Includes JSONDecodeError: a body that is not JSON at all.
            return FetchFailed(FailureReason.MALFORMED, f"{type(exc).__name__}: {exc}")

        if positions is None:
            return FetchFailed(FailureReason.MALFORMED, "response shape not recognised")

        log.info("broker_positions_fetched", count=len(positions))
        return FetchOk(positions)
