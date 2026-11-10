from fastapi import FastAPI
from chunk_router import router as chunk_router

app = FastAPI()
app.include_router(chunk_router)

@app.get("/health")


def health():
    return {"status": "ok"}