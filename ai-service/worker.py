import json
import os
import redis  

r = redis.Redis(host=os.environ.get("REDIS_HOST", "redis"), port=6379, decode_responses=True)

print("Worker started, waiting for jobs...", flush=True)
while True:
    try:
        result = r.blpop("chunk-jobs", timeout=5)
    except redis.exceptions.TimeoutError:
        continue
    if result is None:
        continue
    job = json.loads(result[1])
    print(f"Consumed job: {job['Text']}", flush=True)
