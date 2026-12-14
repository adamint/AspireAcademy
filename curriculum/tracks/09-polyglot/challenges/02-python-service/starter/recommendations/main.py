from fastapi import FastAPI

from telemetry import configure_tracing

app = FastAPI(telemetry={"tracing": False, "auto_configure": False})
configure_tracing()


@app.get("/health")
def health():
    return {"status": "ok"}


@app.get("/recommendations")
async def recommendations():
    return {"productIds": [2, 4]}
