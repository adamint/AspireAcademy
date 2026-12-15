from fastapi import FastAPI
from opentelemetry.instrumentation.fastapi import FastAPIInstrumentor

from telemetry import configure_tracing

app = FastAPI(telemetry={"tracing": False, "auto_configure": False})
configure_tracing()
FastAPIInstrumentor.instrument_app(app)


@app.get("/health")
def health():
    return {"status": "ok"}


@app.get("/recommendations")
async def recommendations():
    return {"productIds": [2, 4]}
