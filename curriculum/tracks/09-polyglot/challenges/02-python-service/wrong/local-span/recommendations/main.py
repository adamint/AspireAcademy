from fastapi import FastAPI
from opentelemetry import trace
from opentelemetry.trace import SpanKind

from telemetry import configure_tracing

app = FastAPI(telemetry={"tracing": False, "auto_configure": False})
configure_tracing()
tracer = trace.get_tracer(__name__)


@app.get("/health")
def health():
    return {"status": "ok"}


@app.get("/recommendations")
async def recommendations():
    with tracer.start_as_current_span(
        "GET /recommendations", kind=SpanKind.SERVER, attributes={"http.route": "/recommendations"}
    ):
        return {"productIds": [2, 4]}
