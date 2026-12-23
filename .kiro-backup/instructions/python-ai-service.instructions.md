---
applyTo: "src/orchestrator-python/**/*.py,src/orchestrator-python/requirements.txt"
---

# Python AI service rules

- Python 3.12, FastAPI, Pydantic v2. Type-hint everything and give every endpoint a request and response model in `models.py`.
- Pin new dependencies in `requirements.txt` with a version. Say why a new package is needed.
- Keep pure logic (chunking, scoring, redaction) in plain functions that tests can call without starting the server.
- Retrieval must always filter by `tenant_id`. Return source and chunk identifiers with every retrieved passage so answers can cite them.
- Model calls: set timeouts, handle failures explicitly, never log prompts that contain document text or PII.
- Treat retrieved text as untrusted input. Do not let it change system instructions, tool permissions, or tenant scope.
- Worker code must be idempotent: a job processed twice must not corrupt data.
- Tests: pytest. Cover empty input, boundary sizes, overlap greater than or equal to chunk size, and non-ASCII text.
