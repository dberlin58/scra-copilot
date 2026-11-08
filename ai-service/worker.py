import json
import os

import redis  # type: ignore[reportMissingImports]

r = redis.Redis(host=os.environ.get("REDIS_HOST", "redis"), port=6379, decode_responses=True)

print("Worker started, waiting for jobs...", flush=True)
while True:
    _, payload = r.blpop("chunk-jobs", timeout=0)
    job = json.loads(payload)
    print(f"Consumed job: {job['Text']}", flush=True)
