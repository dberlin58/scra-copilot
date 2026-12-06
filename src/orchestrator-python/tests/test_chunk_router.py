import pytest
from fastapi.testclient import TestClient
from pydantic import ValidationError

from chunk_router import split_into_chunks
from main import app
from models import ChunkRequest


client = TestClient(app)


def test_split_into_chunks_returns_no_chunks_for_empty_input() -> None:
    assert split_into_chunks([], chunk_size=3, overlap=1) == []


def test_split_into_chunks_returns_single_chunk_for_short_input() -> None:
    assert split_into_chunks(["one", "two"], chunk_size=3, overlap=1) == [
        "one two"
    ]


def test_split_into_chunks_handles_exact_chunk_boundary() -> None:
    assert split_into_chunks(
        ["one", "two", "three"], chunk_size=3, overlap=1
    ) == ["one two three"]


def test_split_into_chunks_handles_input_just_over_chunk_boundary() -> None:
    assert split_into_chunks(
        ["one", "two", "three", "four"], chunk_size=3, overlap=1
    ) == ["one two three", "three four"]


def test_split_into_chunks_applies_overlap_between_chunks() -> None:
    assert split_into_chunks(
        ["one", "two", "three", "four"], chunk_size=3, overlap=2
    ) == ["one two three", "two three four"]


def test_split_into_chunks_preserves_non_ascii_words() -> None:
    assert split_into_chunks(
        ["servicemember", "café", "東京"], chunk_size=2, overlap=0
    ) == ["servicemember café", "東京"]


def test_chunk_request_uses_default_chunk_size_and_overlap() -> None:
    request = ChunkRequest(text="some text")

    assert request.chunk_size == 200
    assert request.overlap == 40


@pytest.mark.parametrize(
    ("chunk_size", "overlap"),
    [
        (0, 0),
        (3, -1),
        (3, 3),
        (3, 4),
    ],
)
def test_chunk_request_rejects_invalid_chunk_size_or_overlap(
    chunk_size: int, overlap: int
) -> None:
    with pytest.raises(ValidationError):
        ChunkRequest(text="some text", chunk_size=chunk_size, overlap=overlap)


def test_chunk_route_returns_chunks_and_count() -> None:
    response = client.post("/chunk", json={"text": "alpha beta"})

    assert response.status_code == 200
    assert response.json() == {"chunks": ["alpha beta"], "count": 1}


def test_chunk_route_returns_no_chunks_for_empty_text() -> None:
    response = client.post("/chunk", json={"text": ""})

    assert response.status_code == 200
    assert response.json() == {"chunks": [], "count": 0}


def test_chunk_route_uses_requested_chunk_size_and_overlap() -> None:
    response = client.post(
        "/chunk",
        json={
            "text": "one two three four",
            "chunk_size": 3,
            "overlap": 1,
        },
    )

    assert response.status_code == 200
    assert response.json() == {
        "chunks": ["one two three", "three four"],
        "count": 2,
    }


@pytest.mark.parametrize(
    ("chunk_size", "overlap"),
    [
        (0, 0),
        (3, -1),
        (3, 3),
        (3, 4),
    ],
)
def test_chunk_route_returns_422_for_invalid_chunk_size_or_overlap(
    chunk_size: int, overlap: int
) -> None:
    response = client.post(
        "/chunk",
        json={
            "text": "some text",
            "chunk_size": chunk_size,
            "overlap": overlap,
        },
    )

    assert response.status_code == 422

def test_chunk_route_uses_default_chunk_size_and_overlap() -> None:
    words = [f"word{index}" for index in range(241)]
    response = client.post("/chunk", json={"text": " ".join(words)})

    assert response.status_code == 200
    assert response.json() == {
        "chunks": [" ".join(words[:200]), " ".join(words[160:])],
        "count": 2,
    }
