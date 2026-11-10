from pydantic import BaseModel

class ChunkRequest(BaseModel):
    text: str

class ChunkResponse(BaseModel):
    chunks: list[str]
    count: int