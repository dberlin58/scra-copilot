import json
import os
import redis  
import urllib.request


r = redis.Redis(host=os.environ.get("REDIS_HOST", "redis"), port=6379, decode_responses=True)

print("Worker started, waiting for jobs...", flush=True)

def call_chunker(text):
    payload = json.dumps({"text": text}).encode()
    req = urllib.request.Request(
        "http://python-orchestrator:8000/chunk",
        data=payload,
        headers={"Content-Type": "application/json"},
    )
    with urllib.request.urlopen(req, timeout=30) as resp:
        return json.loads(resp.read())


while True:
    try:
        result = r.blpop("chunk-jobs", timeout=5)
    except redis.exceptions.TimeoutError:
        continue
    if result is None:
        continue

    try:
        job = json.loads(result[1])
        print(f"Consumed job: {len(job['Text'])}", flush=True)
        result = call_chunker(job["Text"])
        print(f"Chunked job into {result['count']} chunks", flush=True)
    except json.JSONDecodeError:
        print("Invalid JSON in job", flush=True)
        r.rpush("chunk-jobs:failed", result[1])
    except Exception as e:
        print(f"Error processing job: {type(e).__name__}", flush=True)
        r.rpush("chunk-jobs:failed", result[1])
