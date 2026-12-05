from fastapi import FastAPI
from chunk_router import router as chunk_router
from models import EmbedRequest, EmbedResponse

app = FastAPI()
app.include_router(chunk_router)

@app.get("/health")


def health():
    return {"status": "ok"}

@app.post("/embed", response_model=EmbedResponse)
def embed_text(request: EmbedRequest):
    return EmbedResponse(embedding=[0.0] * 1536, dimension=1536)
