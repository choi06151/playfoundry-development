const $ = (id) => document.getElementById(id);
// Text only: values come from logs, agents and other studios, so nothing is ever parsed as HTML.
function el(tag, props = {}, ...kids) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) k === "class" ? (e.className = v) : k.startsWith("on") ? e.addEventListener(k.slice(2), v) : v === true ? e.setAttribute(k, "") : v != null && v !== false && e.setAttribute(k, v);
  e.append(...kids.flat(9).filter((x) => x != null && x !== false).map((x) => (x instanceof Node ? x : String(x))));
  return e;
}
async function api(path, body) {
  const r = await fetch("/api/" + path, body === undefined ? {} : { method: "POST", headers: { "content-type": "application/json" }, body: JSON.stringify(body) });
  const d = await r.json().catch(() => ({}));
  if (!r.ok) throw new Error(d.error?.message || `서버 오류 ${r.status}`);
  return d;
}
const op = (name, data = {}) => api("ops/" + name, data);
let toastTimer;
function toast(text) { const t = $("toast"); t.textContent = text; t.hidden = false; clearTimeout(toastTimer); toastTimer = setTimeout(() => (t.hidden = true), 7000); }

const STATUS = { succeeded: ["완료", "ok"], failed: ["실패", "bad"], running: ["실행 중", "run"], cancelled: ["취소됨", "muted"], interrupted: ["중단됨", "warn"], done: ["완료", "ok"], needs_review: ["확인 필요", "warn"], pending: ["대기", "muted"] };
const state = (s) => { const [t, c] = STATUS[s] || [s || "기록 없음", "muted"]; return el("span", { class: c }, t); };
const MODULE = { "Fully Verified": ["모듈 시험과 게임 시험 통과", "ok"], "Partially Verified": ["모듈 시험 통과", "run"], "Needs Recheck": ["소스가 바뀌어 다시 시험해야 함", "warn"], "Implemented but Untested": ["지금 소스는 시험 전", "warn"] };
const passed = (r) => (r ? el("span", { class: r.ok ? "ok" : "bad" }, r.ok ? "통과" : "실패", r.total != null ? ` ${r.passed}/${r.total}` : "", r.platform ? ` ${r.platform}` : "") : el("span", { class: "muted" }, "기록 없음"));
const when = (s) => (s ? new Date(s).toLocaleString("ko-KR", { month: "numeric", day: "numeric", hour: "2-digit", minute: "2-digit" }) : "");
const mb = (b) => (b == null ? "" : (b / 1048576).toFixed(1) + " MB");
const table = (heads, rows, empty = "아직 없습니다") => rows.length ? el("div", { class: "scroll" }, el("table", {}, el("thead", {}, el("tr", {}, heads.map((h) => el("th", { scope: "col" }, h)))), el("tbody", {}, rows.map((r) => el("tr", {}, r.map((c) => el("td", { class: typeof c === "number" ? "n" : null }, c))))))) : el("p", { class: "muted" }, empty);
const json = (x) => el("pre", {}, JSON.stringify(x, null, 2));
const more = (title, ...body) => el("details", {}, el("summary", {}, title), ...body);

function act(label, name, data, confirmText) {
  return el("button", { onclick: async (e) => {
    if (confirmText && !confirm(confirmText)) return;
    const b = e.currentTarget; b.disabled = true;
    try { const r = await op(name, data); toast(r.job ? `${label}: 작업을 시작했습니다` : `${label}: 끝났습니다`); await render(); }
    catch (x) { toast(x.message); } finally { b.disabled = false; }
  } }, label);
}
const OPS = {};
const title = (k) => OPS[k] || k;
const jobsTable = (jobs) => table(["작업", "프로젝트", "상태", "진행", "시작", ""], jobs.map((j) => [el("a", { href: `#/job/${j.id}` }, title(j.kind)), j.project || "", state(j.status), j.progress || "", when(j.created),
  j.status === "running" ? jobButton(j.id, "cancel", "멈추기") : ["failed", "cancelled", "interrupted"].includes(j.status) ? jobButton(j.id, "resume", "이어서 실행") : ""]));
const jobButton = (id, action, label) => el("button", { onclick: async () => { try { await api(`jobs/${id}/${action}`, {}); toast(label); await render(); } catch (e) { toast(e.message); } } }, label);

const VIEWS = {
  overview: ["개요", async () => {
    const [p, j, d] = await Promise.all([op("get_project_status"), op("get_development_job_status"), op("doctor")]);
    const bad = d.checks.filter((c) => !c.ok);
    return [el("h1", {}, "개요"), bad.length ? el("p", { class: "warn" }, "확인할 것: ", bad.map((c) => `${c.check} (${c.detail})`).join(", ")) : el("p", { class: "muted" }, "도구가 모두 준비되어 있습니다."),
      el("h2", {}, "게임 프로젝트"), table(["프로젝트", "키트", "Unity", "시험", "빌드", "리뷰", "성능"], p.projects.map((x) => [el("a", { href: "#/project", onclick: () => pick(x.project_id) }, x.title), x.kit || "", x.engine_version, passed(x.test), passed(x.build), passed(x.review), passed(x.profile)])),
      el("h2", {}, "최근 작업"), jobsTable(j.jobs.slice(0, 15))];
  }],
  project: ["프로젝트", async (pid) => {
    const [a, s] = await Promise.all([op("analyze_game_project", { project: pid }), op("get_project_structure", { project: pid })]);
    const list = (x) => (Array.isArray(x) ? x : Object.entries(x || {}).map(([k, v]) => (typeof v === "string" ? `${k} ${v}` : k)));
    return [el("h1", {}, pid), table(["파일 종류", "수"], Object.entries(a.files_by_type || {}).map(([k, v]) => [k, v])), el("h2", {}, "구성"),
      more(`패키지 ${list(a.packages).length}개`, json(a.packages)), more(`어셈블리 ${Object.keys(s.assemblies || {}).length}개`, json(s.assemblies)), more(`컴포넌트 ${(s.components || []).length}개`, json(s.components)), more(`씬 ${(s.scenes || []).length}개`, json(s.scenes)), more(`에셋 연결 ${Object.keys(s.asset_links).length}개`, json(s.asset_links))];
  }],
  board: ["구현", async (pid) => {
    const d = await api("plan/" + pid);
    if (!d.plan) return [el("h1", {}, "구현"), el("p", { class: "muted" }, "이 프로젝트에는 저장된 구현 계획이 없습니다. 기획 명세로 만든 프로젝트에만 있습니다.")];
    const t = Object.fromEntries(d.plan.tasks.map((x) => [x.task_id, x]));
    return [el("h1", {}, "구현"), el("p", { class: "muted" }, "같은 줄의 작업은 함께 진행할 수 있습니다."),
      el("div", { class: "waves" }, d.plan.waves.map((w, i) => el("div", { class: "wave" }, el("strong", {}, i + 1), el("div", {}, w.map((id) => el("div", {}, t[id].description, " ", el("small", {}, t[id].assigned_agent), " ", t[id].feature_id ? state(d.features[t[id].feature_id]?.status || "pending") : "")))))),
      el("h2", {}, "구현한 기능"), table(["기능", "상태", "시험", "독립 리뷰"], Object.entries(d.features).map(([k, f]) => [k, state(f.status), f.tests ? `${f.tests.passed}/${f.tests.total}` : "", f.review || f.error || ""]))];
  }],
  framework: ["Framework", async () => {
    const [m, c] = await Promise.all([op("search_framework_modules"), op("list_module_candidates")]);
    const rows = await Promise.all(m.modules.map((x) => op("get_framework_module", { module: x.module_id })));
    return [el("h1", {}, "Framework 모듈"), el("p", { class: "muted" }, "상태는 지금 소스로 실행한 시험 결과입니다. 소스가 바뀌면 다시 검증해야 합니다."), el("div", { class: "row" }, act("모두 검증", "verify_framework", {})),
      rows.map((x) => more([el("strong", {}, x.module_id), ` ${x.version} `, el("span", { class: (MODULE[x.verification_status] || [])[1] || "muted" }, (MODULE[x.verification_status] || [x.verification_status])[0]), el("br"), el("small", {}, x.description)], json(x))),
      el("h2", {}, "승격 후보"), table(["후보", "제목", "상태"], c.candidates.map((x) => [x.candidate || x.id, x.title, x.status]))];
  }],
  kits: ["Starter Kit", async () => {
    const d = await op("list_starter_kits");
    return [el("h1", {}, "Starter Kit"), d.kits.map((k) => el("section", {}, el("h2", {}, k.name), el("p", {}, k.description), el("p", { class: "muted" }, `${k.dimension}, ${k.platforms.join(", ")}. 모듈: ${k.modules.join(", ")}`), more("기능과 확장 방법", el("ul", {}, k.features.map((f) => el("li", {}, f))), el("ul", {}, k.extend.map((f) => el("li", {}, f))))))];
  }],
  engine: ["엔진", async (pid) => {
    const [e, l] = await Promise.all([op("get_engine_status"), op("get_engine_logs", { project: pid })]);
    return [el("h1", {}, "엔진"), table(["Unity 버전", "빌드 가능한 플랫폼"], Object.entries(e.unity.editors).map(([v, x]) => [v, x.platforms.join(", ")])), el("p", {}, `연결된 에디터 ${e.unity.connected.instances.length}개. 자동 작업은 에디터를 새로 열어 실행하므로 연결이 없어도 됩니다.`), el("p", {}, "Unreal: ", e.unreal.note),
      el("div", { class: "row" }, act("컴파일", "compile_project", { project: pid }), act("씬 다시 조립", "assemble_scene", { project: pid })), el("h2", {}, "최근 로그"), l.logs.map((x) => more(`${x.log.split(/[\\/]/).pop()}: 오류 ${x.errors.length}개, 문제 ${x.problems.length}개`, el("pre", {}, [...x.errors.map((y) => `${y.file}:${y.line} ${y.code} ${y.message}`), ...x.problems.map((y) => (typeof y === "string" ? y : JSON.stringify(y))), "", x.tail].join("\n"))))];
  }],
  quality: ["품질", async (pid) => {
    const [t, r] = await Promise.all([api(`history/${pid}/test`), api(`history/${pid}/review`)]);
    const f = r.records[0]?.data.findings || [];
    return [el("h1", {}, "코드 품질"), el("div", { class: "row" }, act("시험 실행", "run_tests", { project: pid }), act("정적 리뷰", "run_code_review", { project: pid })),
      el("h2", {}, "시험"), table(["때", "결과", "방식", "초"], t.records.map((x) => [when(x.created), passed({ ok: x.ok, ...x.data }), x.data.mode || "", Math.round(x.data.seconds || 0)])),
      el("h2", {}, "리뷰에서 찾은 것"), table(["정도", "위치", "내용"], f.map((x) => [x.severity, `${x.file}:${x.line}`, x.message]), r.records.length ? "찾은 것이 없습니다" : "아직 리뷰하지 않았습니다")];
  }],
  performance: ["성능", async (pid) => {
    const d = await api(`history/${pid}/profile`);
    const v = (x, k) => x.data.report?.values?.[k] ?? x.data.report?.[k];
    const keys = [...new Set(d.records.flatMap((x) => Object.keys(x.data.report?.values || x.data.report || {}).filter((k) => typeof v(x, k) === "number")))];
    return [el("h1", {}, "성능"), el("p", { class: "muted" }, "개발 빌드를 실제로 실행해 잰 값입니다. 왼쪽이 최근입니다."), el("div", { class: "row" }, act("측정", "analyze_performance", { project: pid })), table(["항목", ...d.records.slice(0, 5).map((x) => when(x.created))], d.records.length ? keys.map((k) => [k, ...d.records.slice(0, 5).map((x) => { const n = v(x, k); return n == null ? "" : +n.toFixed(2); })]) : [], "아직 측정하지 않았습니다")];
  }],
  build: ["빌드", async (pid) => {
    const d = await op("get_build_status", { project: pid });
    const pic = (n) => el("img", { src: `/api/picture/${pid}/${n}`, alt: "빌드를 실행한 화면", onerror: (e) => e.target.remove() });
    return [el("h1", {}, "빌드"), el("div", { class: "row" }, ["windows", "webgl", "android"].map((p) => act(p + " 빌드", "build_game", { project: pid, platform: p }))), table(["때", "플랫폼", "크기", "실행 확인", "초"], d.builds.map((x) => [when(x.created), x.data.platform, mb(x.data.bytes), passed(x.data.play), Math.round(x.data.wall_seconds || 0)])), el("h2", {}, "마지막 실행 화면"), el("div", { class: "row" }, pic("play.png"), pic("web.png"))];
  }],
  knowledge: ["지식", async () => {
    const out = el("div"), q = el("input", { type: "search", "aria-label": "검색어", placeholder: "예: async 취소" });
    const go = async () => { const d = await op("search_development_knowledge", { query: q.value || "unity", limit: 30 }); out.replaceChildren(...d.entries.map((x) => more([el("strong", {}, x.title), " ", el("small", {}, { verified_by_run: "실행으로 확인", official_docs: "공식 문서", community: "커뮤니티", candidate: "후보, 확인 전" }[x.verification_status])], el("p", {}, x.description), x.implementation_example ? el("pre", {}, x.implementation_example) : null, el("p", { class: "muted" }, "출처: ", x.source)))); if (!d.entries.length) out.append("찾은 것이 없습니다"); };
    await go();
    return [el("h1", {}, "개발 지식"), el("form", { class: "row", onsubmit: (e) => { e.preventDefault(); go().catch((x) => toast(x.message)); } }, q, el("button", {}, "검색")), out];
  }],
};
async function jobView(id) {
  const j = await op("get_development_job_status", { job: id });
  return [el("h1", {}, title(j.kind)), el("p", {}, state(j.status), ` ${j.progress || ""}`, el("small", {}, ` ${when(j.created)} 시작`)), j.error ? el("p", { class: "bad" }, j.error.message) : null,
    el("h2", {}, "에이전트 호출"), table(["역할", "모델", "결과", "초", "토큰", "정가 기준 USD"], j.agent_calls.map((c) => [c.role, c.model, state(c.ok ? "succeeded" : "failed"), Math.round(c.seconds), (c.input_tokens || 0) + (c.output_tokens || 0), +(c.cost_usd || 0).toFixed(3)]), "에이전트를 쓰지 않았습니다"), el("h2", {}, "입력과 결과"), more("입력", json(j.input)), more("결과", json(j.output || j.error))];
}

let project = localStorage.getItem("project") || "", drawn = "";
function pick(p) { project = p; localStorage.setItem("project", p); $("project").value = p; }
async function render(quiet) {
  const [view, arg] = location.hash.slice(2).split("/"), key = VIEWS[view] || view === "job" ? view : "overview", me = location.hash + project;
  for (const a of $("nav").querySelectorAll("a")) a.hash === "#/" + key ? a.setAttribute("aria-current", "page") : a.removeAttribute("aria-current");
  if (!quiet) $("busy").textContent = "읽는 중";
  try {
    const body = key === "job" ? await jobView(arg) : await VIEWS[key][1](project);
    if (location.hash + project !== me) return;                                     // the person moved on meanwhile
    $("main").replaceChildren(...body.flat(9).filter((x) => x != null)); $("busy").textContent = "";
    if (drawn !== me && drawn) $("main").focus();
    drawn = me;
  } catch (e) { $("busy").textContent = ""; $("main").replaceChildren(el("h1", {}, "불러오지 못했습니다"), el("p", { class: "bad" }, e.message)); }
}
async function start() {
  const [o, p] = await Promise.all([api("ops"), op("get_project_status")]);
  for (const x of o.operations) OPS[x.name] = x.title;
  $("nav").append(...Object.entries(VIEWS).map(([k, [t]]) => el("li", {}, el("a", { href: "#/" + k }, t))));
  $("project").append(...p.projects.map((x) => el("option", { value: x.project_id }, x.title)));
  if (!p.projects.some((x) => x.project_id === project)) project = p.projects[0]?.project_id || "";
  $("project").value = project;
  $("project").onchange = (e) => { pick(e.target.value); render(); };
  addEventListener("hashchange", () => render());
  await render();
  // only the views that show running work refresh themselves, and never while something is open or typed
  setInterval(() => { const v = location.hash.slice(2).split("/")[0]; if (!document.hidden && (!v || ["overview", "job", "board"].includes(v)) && !$("main").querySelector("details[open]")) render(true); }, 8000);
}
start().catch((e) => toast(e.message));
