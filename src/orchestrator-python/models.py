from pydantic import BaseModel, Field, model_validator


class ChunkRequest(BaseModel):
    text: str
    chunk_size: int = Field(default=200, gt=0)
    overlap: int = Field(default=40, ge=0)

    @model_validator(mode="after")
    def overlap_must_be_smaller(self):
        if self.overlap >= self.chunk_size:
            raise ValueError("overlap must be smaller than chunk_size")
        return self


class ChunkResponse(BaseModel):
    chunks: list[str]
    count: int

class EmbedRequest(BaseModel):
    text: str


class EmbedResponse(BaseModel):
    embedding: list[float]
    dimension: int

