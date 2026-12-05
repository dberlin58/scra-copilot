from fastapi import APIRouter

from models import ChunkRequest, ChunkResponse

router = APIRouter()


def split_into_chunks(words: list[str], chunk_size: int, overlap: int) -> list[str]:
    step = chunk_size - overlap
    chunks = []
    for start in range(0, len(words), step):
        chunk = words[start:start + chunk_size]
        if not chunk:
            break
        chunks.append(" ".join(chunk))
        if start + chunk_size >= len(words):
            break
    return chunks


@router.post("/chunk", response_model=ChunkResponse)
def chunk_text(request: ChunkRequest):
    words = request.text.split()
    chunks = split_into_chunks(words, request.chunk_size, request.overlap)
    return ChunkResponse(chunks=chunks, count=len(chunks))
