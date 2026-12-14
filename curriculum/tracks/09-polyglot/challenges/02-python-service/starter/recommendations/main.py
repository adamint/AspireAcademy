from fastapi import FastAPI

from academy_fixtures import add_fixture_routes, fixture_response

app = FastAPI()
add_fixture_routes(app)


@app.get("/health")
def health():
    return {"status": "ok"}


@app.get("/recommendations")
async def recommendations():
    return fixture_response(app) or {"productIds": [2, 4]}
