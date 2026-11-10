from fastapi import APIRouter
from models import ChunkRequest, ChunkResponse

router = APIRouter()

@router.post("/chunk", response_model=ChunkResponse)
async def chunk_text(req: ChunkRequest):
    words = req.text.split()
    chunks = [" ".join(words[i:i+50]) for i in range(0, len(words), 50)]
    return ChunkResponse(chunks=chunks, count=len(chunks))