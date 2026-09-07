"""Tests for the Tradovate adapter.

Driven through `httpx.MockTransport`, so the real client code runs against
canned responses rather than a hand-rolled stand-in. No credentials, no network.

The case that matters most is the pair at the bottom: a flat account and a
broken call must produce structurally different results. If both came back as an
empty list, reconciliation would compare flat against flat and report health
while knowing nothing.
"""

from decimal import Decimal

import httpx
import pytest

from app.broker import FailureReason, FetchFailed, FetchOk, TradovateClient

AUTH_OK = {"accessToken": "a-token"}
POSITIONS = [
    {"symbol": "NQZ5", "netPos": 2, "netPrice": "24318.25"},
    {"symbol": "GCZ5", "netPos": -1, "netPrice": "2412.5"},
]


def _client(handler) -> TradovateClient:
    transport = httpx.MockTransport(handler)
    return TradovateClient(httpx.AsyncClient(transport=transport, base_url="http://broker"))


def _responder(*, auth=None, positions=None, auth_status=200, positions_status=200):
    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.path.endswith("accesstokenrequest"):
            return httpx.Response(auth_status, json=auth if auth is not None else AUTH_OK)
        return httpx.Response(
            positions_status, json=positions if positions is not None else POSITIONS
        )

    return handler


async def test_positions_are_mapped() -> None:
    result = await _client(_responder()).fetch_positions()

    assert isinstance(result, FetchOk)
    assert [p.symbol for p in result.positions] == ["NQZ5", "GCZ5"]
    assert result.positions[0].net_quantity == 2
    assert result.positions[0].avg_price == Decimal("24318.25")
    # Signed, so a short is unambiguous without a separate side column.
    assert result.positions[1].net_quantity == -1


async def test_a_flat_account_is_a_success_not_a_failure() -> None:
    result = await _client(_responder(positions=[])).fetch_positions()

    assert isinstance(result, FetchOk)
    assert result.positions == ()


@pytest.mark.parametrize("status", [401, 403])
async def test_rejected_auth_is_reported_as_auth_failure(status: int) -> None:
    result = await _client(_responder(auth_status=status)).fetch_positions()

    assert isinstance(result, FetchFailed)
    assert result.reason is FailureReason.AUTH


async def test_missing_access_token_is_an_auth_failure() -> None:
    """A 200 with no token is not a working session, and must not read as flat."""
    result = await _client(_responder(auth={"detail": "nope"})).fetch_positions()

    assert isinstance(result, FetchFailed)
    assert result.reason is FailureReason.AUTH


async def test_rejected_positions_call_is_an_auth_failure() -> None:
    result = await _client(_responder(positions_status=401)).fetch_positions()

    assert isinstance(result, FetchFailed)
    assert result.reason is FailureReason.AUTH


async def test_timeout_is_reported_as_timeout() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        raise httpx.ReadTimeout("too slow", request=request)

    result = await _client(handler).fetch_positions()

    assert isinstance(result, FetchFailed)
    assert result.reason is FailureReason.TIMEOUT


async def test_transport_error_is_reported_as_transport() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        raise httpx.ConnectError("refused", request=request)

    result = await _client(handler).fetch_positions()

    assert isinstance(result, FetchFailed)
    assert result.reason is FailureReason.TRANSPORT


async def test_server_error_is_reported_as_transport() -> None:
    result = await _client(_responder(positions_status=500)).fetch_positions()

    assert isinstance(result, FetchFailed)
    assert result.reason is FailureReason.TRANSPORT


@pytest.mark.parametrize(
    ("label", "body"),
    [
        ("not a list", {"positions": []}),
        ("item is not an object", ["NQZ5"]),
        ("quantity missing", [{"symbol": "NQZ5", "netPrice": "1"}]),
        ("quantity is not an integer", [{"symbol": "NQZ5", "netPos": "two"}]),
        ("price is not a number", [{"symbol": "NQZ5", "netPos": 1, "netPrice": "abc"}]),
    ],
)
async def test_an_unrecognised_shape_is_malformed_not_empty(label: str, body: object) -> None:
    """A shape change must not degrade into fewer positions or none.

    Silently dropping rows it cannot parse would be the same failure as
    returning nothing, and considerably harder to notice.
    """
    result = await _client(_responder(positions=body)).fetch_positions()

    assert isinstance(result, FetchFailed), label
    assert result.reason is FailureReason.MALFORMED, label


async def test_flat_and_broken_are_structurally_different() -> None:
    """The property the whole sub-feature rests on.

    No caller can treat these the same by accident: one is a FetchOk with no
    positions, the other is not a FetchOk at all.
    """
    flat = await _client(_responder(positions=[])).fetch_positions()
    broken = await _client(_responder(auth_status=401)).fetch_positions()

    assert isinstance(flat, FetchOk)
    assert isinstance(broken, FetchFailed)
    assert type(flat) is not type(broken)
    # And a failure always says why, so the snapshot row can record a reason.
    assert broken.detail


@pytest.mark.parametrize(
    ("label", "item", "expected_symbol", "expected_contract"),
    [
        # The shape Tradovate is documented to return. Before this fix the id was
        # stringified into the symbol field, and reconciliation compares symbols.
        ("contract id only", {"contractId": 2287764, "netPos": 2}, None, "2287764"),
        ("symbol only", {"symbol": "NQZ5", "netPos": 2}, "NQZ5", None),
        ("both", {"symbol": "NQZ5", "contractId": 2287764, "netPos": 2}, "NQZ5", "2287764"),
    ],
)
async def test_each_identifier_is_stored_as_what_it_is(
    label: str, item: dict, expected_symbol: str | None, expected_contract: str | None
) -> None:
    result = await _client(_responder(positions=[item])).fetch_positions()

    assert isinstance(result, FetchOk), label
    position = result.positions[0]
    assert position.symbol == expected_symbol, label
    assert position.contract_id == expected_contract, label


async def test_a_position_with_no_identifier_is_malformed() -> None:
    """Nothing can be reconciled against a position that cannot be named."""
    result = await _client(_responder(positions=[{"netPos": 2}])).fetch_positions()

    assert isinstance(result, FetchFailed)
    assert result.reason is FailureReason.MALFORMED
