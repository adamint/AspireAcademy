from fastapi import FastAPI

app = FastAPI()


@app.get("/health")
def health():
    return {"status": "ok"}


@app.get("/recommendations")
def recommendations():
    return {"productIds": [2, 4]}
