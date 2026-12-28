"""REST and dashboard for this computer only. Reads answer at once; everything that starts Unity or an agent becomes a job."""
from __future__ import annotations

from pathlib import Path
from typing import Any

from fastapi import Body, FastAPI, Request
from fastapi.responses import FileResponse, JSONResponse
from fastapi.staticfiles import StaticFiles
from pydantic import ValidationError

from .. import jobs, projects
from ..ops import OPS, store
from ..util import OUTPUT, StudioError, inside

WEB = Path(__file__).with_name("dashboard")
HTTP = {"invalid_input": 422, "not_found": 404, "unavailable": 503, "conflict": 409, "budget": 402, "tool_failure": 502}
LOCAL = {"127.0.0.1", "localhost", "[::1]"}
app = FastAPI(title="AI Game Development Studio", docs_url="/api/docs", openapi_url="/api/openapi.json")


@app.middleware("http")
async def only_this_computer(request: Request, call_next: Any) -> Any:
    """There is no login, so pages of other sites must not reach the API: the host name (DNS rebinding), the origin and the content type are checked."""
    host, origin = request.headers.get("host", "").rsplit(":", 1)[0], request.headers.get("origin")
    if host not in LOCAL or (origin and origin.split("://")[-1] != request.headers.get("host")):
        return JSONResponse({"error": {"code": "FORBIDDEN_ORIGIN", "message": "이 컴퓨터의 대시보드에서만 부를 수 있다"}}, 403)
    if request.method == "POST" and not request.headers.get("content-type", "").startswith("application/json"):
        return JSONResponse({"error": {"code": "JSON_ONLY", "message": "application/json만 받는다"}}, 415)
    r = await call_next(request)
    if request.url.path == "/" or request.url.path.startswith("/static"):
        r.headers["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; frame-ancestors 'none'"
        r.headers["Cache-Control"] = "no-cache"
    return r


@app.exception_handler(StudioError)
async def _error(_: Request, e: StudioError) -> JSONResponse:
    return JSONResponse({"error": e.as_dict()}, HTTP.get(e.category, 500))


@app.get("/api/health")
def health() -> dict[str, Any]:
    return {"status": "ok"}


@app.get("/api/ops")
def operations() -> dict[str, Any]:
    return {"operations": [{"name": o.name, "title": o.title, "description": o.description, "effect": o.effect, "group": o.group, "as_job": o.effect in ("engine", "agents"), "input_schema": o.model.model_json_schema()} for o in OPS.values()]}


@app.post("/api/ops/{name}")
def call(name: str, data: dict[str, Any] = Body(default={})) -> Any:
    if name not in OPS:
        raise StudioError("UNKNOWN_OPERATION", f"'{name}' 작업이 없다", "not_found")
    if OPS[name].effect not in ("engine", "agents"):
        return OPS[name].call(data)
    try:
        return jobs.background(jobs.start(name, data))
    except ValidationError as e:
        raise StudioError("BAD_INPUT", "; ".join(f"{'.'.join(map(str, x['loc']))}: {x['msg']}" for x in e.errors()[:8])) from None


@app.post("/api/jobs/{jid}/{action}")
def job_action(jid: str, action: str) -> Any:
    if action == "cancel":
        return jobs.cancel(jid)
    if action == "resume":
        return jobs.background(jobs.resume(jid))
    raise StudioError("UNKNOWN_ACTION", f"'{action}'은 cancel이나 resume이 아니다")


@app.get("/api/plan/{pid}")
def plan(pid: str) -> Any:
    """The stored plan of a project with what really happened to each feature."""
    from ..util import read_json
    f = OUTPUT / projects.check_id(pid) / "design" / "implementation_plan.json"
    done: dict[str, Any] = {}
    for r in reversed(store().records(pid, "feature", 200)):
        d = r["data"]
        done[d["feature_id"]] = {"status": d["status"], "at": r["created"], "tests": d.get("tests"), "review": (d.get("review") or {}).get("summary"), "error": (d.get("error") or {}).get("message")}
    return {"plan": read_json(f) if f.exists() else None, "features": done}


@app.get("/api/history/{pid}/{kind}")
def history(pid: str, kind: str) -> Any:
    return {"records": store().records(pid, kind, 30)}


@app.get("/api/picture/{pid}/{name}")
def picture(pid: str, name: str) -> FileResponse:
    f = inside(OUTPUT / projects.check_id(pid) / name, OUTPUT)
    if f.suffix != ".png" or not f.is_file():
        raise StudioError("PICTURE_NOT_FOUND", "그림이 없다", "not_found")
    return FileResponse(f)


app.mount("/static", StaticFiles(directory=WEB, check_dir=False), name="static")


@app.get("/")
def index() -> FileResponse:
    return FileResponse(WEB / "index.html")


def main(port: int = 8750) -> None:
    import uvicorn
    print(f"http://127.0.0.1:{port}", flush=True)
    uvicorn.run(app, host="127.0.0.1", port=port, log_level="warning")
