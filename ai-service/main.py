from fastapi import FastAPI
from pydantic import BaseModel

app = FastAPI()

@app.get("/health")

class ChunkRequest(BaseModel):
    text: str

@app.post("/chunk")
def chunk(req: ChunkRequest):
    words = req.text.split()
    chunks = [" ".join(words[i:i + 50]) for i in range(0, len(words), 50)]
    return {"chunks": chunks, "count": len(chunks)}


def health():
    return {"status": "ok"}