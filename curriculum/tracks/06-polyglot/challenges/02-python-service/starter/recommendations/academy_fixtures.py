import asyncio
import os
from typing import Literal

from fastapi import FastAPI, Response
from fastapi.responses import StreamingResponse


def add_fixture_routes(app: FastAPI):
    app.state.fixture_mode = None
    if (
        os.getenv("BAZAAR_ENVIRONMENT", "").lower() != "development"
        or os.getenv("BAZAAR_ACADEMY_RECOMMENDATIONS_FIXTURES") != "true"
    ):
        return

    @app.post("/development/mode/{new_mode}", status_code=204)
    async def set_mode(new_mode: Literal["unavailable", "invalid", "slow", "changed"]):
        app.state.fixture_mode = new_mode


def fixture_response(app: FastAPI):
    match app.state.fixture_mode:
        case "unavailable":
            return Response(status_code=503)
        case "invalid":
            return {"productIds": [0, "2"]}
        case "slow":
            return StreamingResponse(delayed_json(), media_type="application/json")
        case "changed":
            return {"productIds": [5, 1]}
    return None


async def delayed_json():
    yield b'{"productIds":'
    await asyncio.sleep(5)
    yield b'[5,1]}'
