// RahVPN stats worker (D1) — KV free plan write limit (1000/day) ran out, so heartbeats/errors moved to D1
// POST /api/v1/heartbeat  {clientId,state:"online"|"connected",protocol,version}
// GET  /api/v1/stats      -> {online, connected, total, protocols, versions}
// POST /api/v1/errors     {clientId,code:"E203",detail,mode,method,version,os}
// GET  /api/v1/errors     -> {total, codes, byVersion, recent}  (۷۲ ساعت اخیر)
// POST /api/v2/events     {v:2, installId, build:"0.11.7w"|"0.11.2a", platform, os, osVersion, arch, net, events:[{code,engine,mode,country,durMs,value,detail,at,last,count}]}
// GET  /api/v2/errors?h=72 -> {total, platforms:{windows,android}, byBuild, byOs, recent}  (v2 events + legacy v1 rows merged)
// GET  /                  -> صفحهٔ آمار
const TTL = 900; // ۱۵ دقیقه؛ heartbeat هر ۱۰ دقیقه می‌آید
const J = (o, s = 200) => new Response(JSON.stringify(o), { status: s, headers: { "content-type": "application/json; charset=utf-8", "access-control-allow-origin": "*" } });

async function stats(env) {
  const now = Date.now();
  const { results } = await env.DB.prepare("SELECT s, p, v, COUNT(*) n FROM hb WHERE t > ? GROUP BY s, p, v").bind(now - TTL * 1000).all();
  let online = 0, connected = 0; const protocols = {}, versions = {}, platforms = {};
  for (const r of results) {
    if (r.s === "connected") { connected += r.n; if (r.p) protocols[r.p] = (protocols[r.p] || 0) + r.n; } else online += r.n;
    if (r.v) versions[r.v] = (versions[r.v] || 0) + r.n;
    const pl = platOfBuild(r.v || "") || "old"; platforms[pl] = (platforms[pl] || 0) + r.n;
  }
  return { online, connected, total: online + connected, protocols, versions, platforms, at: new Date().toISOString() };
}

const ERR_TTL = 72 * 3600; // خطاها ۷۲ ساعت نگه داشته می‌شوند
const CODES = {
  E101: "روشی برای این حالت نیست", E102: "هیچ روشی وصل نشد", E103: "موتور روش بسته شد", E104: "خروجی ایران (رد شد)",
  E105: "IPv6 عمومی نیست", E106: "Psiphon پیدا نشد", E107: "فایل موتور نیست (آنتی‌ویروس)", E108: "پورت‌ها دست پردازش قبلی", E109: "اتصال تک‌روشی دو بار شکست (نسخهٔ قدیمی)",
  E110: "Outline/مستقیم راهبردی پیدا نکرد", E111: "دروازهٔ NAT64 در دسترس نبود", E112: "بدون IPv6 (شاخهٔ NAT64 اجرا نشد)", E113: "پورت موتور Outline آزاد نیست", E114: "موتور ByeDPI اجرا نشد",
  E115: "ترکیبی: IP تمیز گوگل پیدا نشد", E116: "ترکیبی: WARP هنوز آماده نبود/دوباره اجرا شد", E117: "ترکیبی: مستقیم سایت‌های آزمون را باز نکرد", E118: "ترکیبی: نه مستقیم و نه WARP کار کرد",
  E119: "ثبت‌نام WARP جواب نداد", E120: "هیچ دروازهٔ WARP جواب نداد", E121: "تونل WARP باز نشد (احتمالاً مسدود)", E122: "تونل WARP باز شد ولی داده رد نکرد",
  E201: "sing-box بسته شد", E202: "کارت مجازی ساخته نشد", E203: "ترافیک از تونل رد نشد", E204: "نوشتن پیکربندی", E205: "قواعد ایران نیست",
  E301: "تونل داده رد نمی‌کند", E302: "sing-box حین اتصال افتاد", E303: "موتور حین اتصال افتاد", E304: "اتصال دوباره ناموفق",
  E305: "Wi-Fi/کابل قطع شد", E306: "شبکهٔ فیزیکی عوض شد", E307: "اینترنت مستقیم نیست", E308: "اینترنت هنوز آماده نیست",
  E401: "کارت جامانده حذف شد", E402: "اینترنت بعد از قطع برنگشت", E403: "ری‌استارت کارت شبکه هم کمک نکرد", E404: "موتور جامانده بسته شد", E405: "پاک‌سازی دوباره بعد از قطع",
  E310: "قطع بی‌صدا (بدون کد)", E311: "چند ثانیه بی‌داده", E312: "اجرای دوبارهٔ موتور", E313: "اتصال دوبارهٔ خودکار", E314: "DNS از تونل جواب نداد",
  E315: "سرعت کم", E316: "اتصال طولانی", E317: "تاخیر زیاد", E601: "بررسی به‌روزرسانی", E602: "نسخه برای این پردازنده نیست", E603: "دانلود به‌روزرسانی",
  E604: "فایل به‌روزرسانی نامعتبر", E605: "نصب به‌روزرسانی", E701: "گزارش‌های جامانده", E902: "کرش برنامه", E903: "خطای رابط",
  E501: "لغو کاربر", E502: "زمان اتصال تمام شد", E901: "خطای غیرمنتظره",
};
const clean = (x, n) => String(x || "").replace(/[\u0000-\u001f<>]/g, " ").slice(0, n);

async function errors(env) {
  const since = Date.now() - ERR_TTL * 1000;
  const { results } = await env.DB.prepare("SELECT c, v, COUNT(*) n FROM er WHERE t > ? GROUP BY c, v").bind(since).all();
  const codes = {}, byVersion = {}; let total = 0;
  for (const r of results) { total += r.n; codes[r.c] = (codes[r.c] || 0) + r.n; (byVersion[r.v] ||= {})[r.c] = ((byVersion[r.v] || {})[r.c] || 0) + r.n; }
  const rec = await env.DB.prepare("SELECT t, c, d, m, x, v FROM er WHERE t > ? ORDER BY t DESC LIMIT 40").bind(since).all();
  const recent = rec.results.map(r => ({ at: r.t, code: r.c, title: CODES[r.c] || "", detail: r.d, mode: r.m, method: r.x, version: r.v }));
  return { total, codes, byVersion, recent, at: new Date().toISOString() };
}

// ───── v2 telemetry (0.11.7w / 0.11.2a) ─────
const EV_KEEP = 14 * 24 * 3600 * 1000, EV_PER_HOUR = 60, EV_DAY_BUDGET = 50000;
const scrub = (x, n) => clean(x, 400).replace(/\b[a-z][a-z0-9+.-]*:\/\/\S+/gi, "<url>").replace(/\b[\w.+-]+@[\w-]+(\.[\w-]+)+\b/g, "<mail>")
  .replace(/\b(\d{1,3}\.){3}\d{1,3}(:\d+)?\b/g, "<ip>").replace(/\[?\b(?:[0-9a-f]{0,4}:){2,7}[0-9a-f]{0,4}\b\]?(:\d+)?/gi, m => /\d/.test(m) ? "<ip>" : m).slice(0, n);
const tok = (x, n) => String(x || "").replace(/[^A-Za-z0-9._-]/g, "").slice(0, n);
const num = x => (Number.isFinite(+x) && +x >= 0 ? Math.min(Math.round(+x), 2e9) : null);
const platOfBuild = b => (/w$/.test(b) ? "windows" : /a$/.test(b) ? "android" : null);
// legacy v1 rows: platform + OS version from the "os" field
function legacyPlat(o) {
  const s = String(o || "");
  let m = s.match(/Android\s*([\d.]+)/i); if (m) return ["android", m[1]];
  m = s.match(/Windows NT\s*(\d+\.\d+\.\d+)/i); if (m) return ["windows", m[1]];
  return /windows/i.test(s) ? ["windows", ""] : ["unknown", ""];
}

// v1 rows carry the plain version ("0.11.6"); a 0.11.7w/0.11.2a heartbeat-era client may already send the suffix: never add it twice
const legacyBuild = (v, pl) => { const s = String(v || "?"); return platOfBuild(s) ? s : s + (pl === "windows" ? "w" : pl === "android" ? "a" : ""); };

// rows stored in the last 24 h, without scanning them (D1 bills rows read): k is AUTOINCREMENT, t <= arrival time,
// so the first row (by t) inside the window was stored inside it and every row after it has a larger k
async function evToday(env, t) {
  const first = await env.DB.prepare("SELECT k FROM ev WHERE t > ? ORDER BY t LIMIT 1").bind(t - 24 * 3600 * 1000).first("k");
  if (first == null) return 0;
  const last = await env.DB.prepare("SELECT MAX(k) m FROM ev").first("m");
  return last - first + 1;
}

// GET /api/v2/errors and the dashboard read every ev row of the window: keep the answer for a minute per isolate
const E2_CACHE_MS = 60 * 1000; let e2cache = {};
const e2dirty = () => { e2cache = {}; };

async function postEvents(env, b) {
  const id = String(b.installId || "").replace(/[^a-zA-Z0-9-]/g, "").slice(0, 40);
  const build = String(b.build || "");
  const pl = platOfBuild(build);
  if (id.length < 8 || !/^\d+(\.\d+){1,3}[wa]$/.test(build) || !pl || (b.platform && b.platform !== pl)) return J({ ok: false, error: "bad" }, 400);
  const evs = Array.isArray(b.events) ? b.events : [];
  if (evs.length < 1 || evs.length > 25) return J({ ok: false, error: "bad" }, 400);
  const t = Date.now();
  const used = await env.DB.prepare("SELECT COUNT(*) n FROM ev WHERE id = ? AND t > ?").bind(id, t - 3600 * 1000).first("n");
  if (used + evs.length > EV_PER_HOUR) return J({ ok: false, error: "rate" }, 429);
  if (await evToday(env, t) > EV_DAY_BUDGET) return J({ ok: false, error: "budget" }, 503);
  const osv = tok(b.osVersion, 24), ar = tok(b.arch, 16), nt = tok(b.net, 12);
  const st = [];
  for (const e of evs) {
    const c = String((e && e.code) || "").toUpperCase();
    if (!/^E\d{3}$/.test(c)) continue;
    const at = num(e.at); const when = at && at * 1000 <= t && at * 1000 > t - 7 * 86400 * 1000 ? at * 1000 : t;
    st.push(env.DB.prepare("INSERT INTO ev (id, t, c, pl, b, osv, ar, nt, en, md, cc, du, va, n, d) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)")
      .bind(id, when, c, pl, build, osv, ar, nt, tok(e.engine, 32), tok(e.mode, 24), tok(e.country, 4).toUpperCase(), num(e.durMs), num(e.value), Math.max(1, Math.min(num(e.count) || 1, 10000)), scrub(e.detail, 120)));
  }
  if (!st.length) return J({ ok: false, error: "bad" }, 400);
  await env.DB.batch(st); e2dirty();
  return J({ ok: true, stored: st.length });
}

async function errorsV2(env, hours) {
  const c = e2cache[hours]; if (c && Date.now() - c.ms < E2_CACHE_MS) return c.v;
  const v = await errorsV2Read(env, hours); e2cache[hours] = { ms: Date.now(), v }; return v;
}
async function errorsV2Read(env, hours) {
  const since = Date.now() - hours * 3600 * 1000;
  const platforms = {}, byBuild = {}, byOs = {}; let total = 0;
  const add = (pl, b, osv, c, n) => {
    total += n;
    const P = (platforms[pl] ||= { total: 0, codes: {} }); P.total += n; P.codes[c] = (P.codes[c] || 0) + n;
    const B = (byBuild[b] ||= {}); B[c] = (B[c] || 0) + n;
    const O = ((byOs[pl] ||= {})[osv || "?"] ||= {}); O[c] = (O[c] || 0) + n;
  };
  const v2 = await env.DB.prepare("SELECT pl, b, osv, c, SUM(n) n FROM ev WHERE t > ? GROUP BY pl, b, osv, c").bind(since).all();
  for (const r of v2.results) add(r.pl, r.b, r.osv, r.c, r.n);
  const v1 = await env.DB.prepare("SELECT v, o, c, COUNT(*) n FROM er WHERE t > ? GROUP BY v, o, c").bind(since).all();
  for (const r of v1.results) { const [pl, osv] = legacyPlat(r.o); add(pl, legacyBuild(r.v, pl), osv, r.c, r.n); }
  const rec = await env.DB.prepare("SELECT t, c, pl, b, osv, en, cc, du, n, d FROM ev WHERE t > ? ORDER BY t DESC LIMIT 40").bind(since).all();
  const recent = rec.results.map(r => ({ at: r.t, code: r.c, title: CODES[r.c] || "", platform: r.pl, build: r.b, os: r.osv, engine: r.en, country: r.cc, durMs: r.du, count: r.n, detail: r.d }));
  return { hours, total, platforms, byBuild, byOs, recent, at: new Date().toISOString() };
}

// پاک‌سازی ردیف‌های کهنه (گاه‌به‌گاه، تا نوشتن‌ها کم بماند)
async function prune(env) {
  const now = Date.now();
  await env.DB.batch([
    env.DB.prepare("DELETE FROM hb WHERE t < ?").bind(now - 24 * 3600 * 1000),
    env.DB.prepare("DELETE FROM er WHERE t < ?").bind(now - ERR_TTL * 1000),
    env.DB.prepare("DELETE FROM ev WHERE t < ?").bind(now - EV_KEEP),
  ]);
}

// داشبورد: خطاها جدا برای ویندوز و اندروید، هر کد به تفکیک نسخه، نسخهٔ اندروید و بیلد ویندوز
function dash2(e2) {
  const esc = x => String(x).replace(/[<>&]/g, " ");
  const plat = pl => {
    const P = e2.platforms[pl] || { total: 0, codes: {} };
    const builds = Object.keys(e2.byBuild).filter(b => platOfBuild(b) === pl).sort();
    const codes = Object.entries(P.codes).sort((a, b) => b[1] - a[1]).map(x => x[0]);
    const os = e2.byOs[pl] || {};
    const osT = Object.entries(os).map(([v, c]) => [v, Object.values(c).reduce((a, b) => a + b, 0)]).sort((a, b) => b[1] - a[1]);
    return `<h3>${pl === "windows" ? "ویندوز" : "اندروید"} • ${P.total}</h3><table style="font-size:12px"><tr><th>کد</th>${builds.map(b => `<th>${esc(b)}</th>`).join("")}<th>جمع</th></tr>` +
      codes.map(c => `<tr><td>${c} ${CODES[c] || ""}</td>${builds.map(b => `<td>${(e2.byBuild[b] || {})[c] || ""}</td>`).join("")}<td>${P.codes[c]}</td></tr>`).join("") + `</table>` +
      `<table style="font-size:12px"><tr><th>${pl === "windows" ? "بیلد ویندوز" : "نسخهٔ اندروید"}</th>${codes.slice(0, 6).map(c => `<th>${c}</th>`).join("")}<th>خطا</th></tr>` +
      osT.map(([v, n]) => `<tr><td>${esc(v)}</td>${codes.slice(0, 6).map(c => `<td>${os[v][c] || ""}</td>`).join("")}<td>${n}</td></tr>`).join("") + `</table>`;
  };
  return plat("windows") + plat("android");
}

export default {
  async fetch(req, env, ctx) {
    const u = new URL(req.url);
    try {
      if (req.method === "POST" && u.pathname === "/api/v1/heartbeat") {
        let b; try { b = await req.json(); } catch { return J({ ok: false }, 400); }
        const id = String(b.clientId || "").replace(/[^a-zA-Z0-9-]/g, "").slice(0, 40);
        if (id.length < 8) return J({ ok: false }, 400);
        const s = b.state === "connected" ? "connected" : "online";
        await env.DB.prepare("INSERT INTO hb (id, s, p, v, t) VALUES (?1, ?2, ?3, ?4, ?5) ON CONFLICT(id) DO UPDATE SET s = ?2, p = ?3, v = ?4, t = ?5")
          .bind(id, s, String(b.protocol || "").slice(0, 24), String(b.version || "").slice(0, 16), Date.now()).run();
        if (Math.random() < 0.01) ctx.waitUntil(prune(env).catch(() => {}));
        return J({ ok: true });
      }
      if (req.method === "POST" && u.pathname === "/api/v1/errors") {
        let b; try { b = await req.json(); } catch { return J({ ok: false }, 400); }
        const id = String(b.clientId || "").replace(/[^a-zA-Z0-9-]/g, "").slice(0, 40);
        const code = String(b.code || "").toUpperCase();
        if (id.length < 8 || !/^E\d{3}$/.test(code)) return J({ ok: false }, 400);
        const t = Date.now();
        // حداکثر ۳۰ گزارش در ساعت برای هر کاربر
        const n = await env.DB.prepare("SELECT COUNT(*) n FROM er WHERE id = ? AND t > ?").bind(id, t - 3600 * 1000).first("n");
        if (n >= 30) return J({ ok: false, error: "rate" }, 429);
        await env.DB.prepare("INSERT INTO er (id, c, t, d, m, x, v, o) VALUES (?, ?, ?, ?, ?, ?, ?, ?)")
          .bind(id, code, t, clean(b.detail, 160), clean(b.mode, 40), clean(b.method, 24), clean(b.version, 16), clean(b.os, 40)).run();
        e2dirty();
        return J({ ok: true });
      }
      if (req.method === "POST" && u.pathname === "/api/v2/events") {
        let b; try { b = await req.json(); } catch { return J({ ok: false }, 400); }
        const r = await postEvents(env, b);
        if (Math.random() < 0.01) ctx.waitUntil(prune(env).catch(() => {}));
        return r;
      }
      if (u.pathname === "/api/v2/errors") return J(await errorsV2(env, Math.max(1, Math.min(+u.searchParams.get("h") || 72, 14 * 24))));
      if (u.pathname === "/api/v1/errors") return J(await errors(env));
      if (u.pathname === "/api/v1/stats") return J(await stats(env));
      if (u.pathname === "/") {
      const s = await stats(env), e = await errors(env), e2 = await errorsV2(env, 72);
      const rows = o => Object.entries(o).sort((a, b) => b[1] - a[1]).map(([k, v]) => `<tr><td>${k || "—"}</td><td>${v}</td></tr>`).join("");
      return new Response(`<!doctype html><html dir="rtl" lang="fa"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><meta http-equiv="refresh" content="60"><title>آمار راه</title>
<style>body{font-family:Tahoma,sans-serif;background:#10141c;color:#e8ecf3;max-width:560px;margin:40px auto;padding:0 16px}.c{display:flex;gap:12px}.b{flex:1;background:#1a2130;border-radius:14px;padding:18px;text-align:center}.n{font-size:38px;font-weight:bold}.g{color:#3ddc97}.y{color:#f5b942}table{width:100%;margin-top:18px;border-collapse:collapse}td{padding:6px;border-bottom:1px solid #232c3d}</style>
<h2>آمار لحظه‌ای راه</h2><div class="c"><div class="b"><div class="n g">${s.connected}</div>متصل</div><div class="b"><div class="n y">${s.online}</div>فقط آنلاین</div><div class="b"><div class="n">${s.total}</div>کل</div></div>
<table><tr><th>روش اتصال</th><th>تعداد</th></tr>${rows(s.protocols)}</table><table><tr><th>نسخه</th><th>تعداد</th></tr>${rows(s.versions)}</table>
<h3 style="margin-top:28px">کدهای خطا (۷۲ ساعت اخیر) • ${e.total}</h3>
<table><tr><th>کد</th><th>معنی</th><th>تعداد</th></tr>${Object.entries(e.codes).sort((a, b) => b[1] - a[1]).map(([k, v]) => `<tr><td>${k}</td><td>${CODES[k] || ""}</td><td>${v}</td></tr>`).join("")}</table>
${dash2(e2)}
<table style="font-size:12px"><tr><th>زمان</th><th>کد</th><th>نسخه</th><th>روش</th><th>جزئیات</th></tr>${e.recent.slice(0, 15).map(r => `<tr><td>${new Date(r.at).toISOString().slice(5, 16).replace("T", " ")}</td><td>${r.code}</td><td>${r.version}</td><td>${r.method || "—"}</td><td>${r.detail || ""}</td></tr>`).join("")}</table><p style="color:#7a869a;font-size:12px">کاربرانی که در ۱۵ دقیقهٔ اخیر پیام داده‌اند • ${s.at}</p></html>`, { headers: { "content-type": "text/html; charset=utf-8" } });
    }
      return J({ error: "not found" }, 404);
    } catch (e) {
      return J({ ok: false, error: "server" }, 503);
    }
  },
};
