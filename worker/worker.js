// RahVPN stats worker
// POST /api/v1/heartbeat  {clientId,state:"online"|"connected",protocol,version}
// GET  /api/v1/stats      -> {online, connected, total, protocols, versions}
// POST /api/v1/errors     {clientId,code:"E203",detail,mode,method,version,os}  (v0.10.6)
// GET  /api/v1/errors     -> {total, codes:{E203:n}, byVersion:{"0.10.6":{E203:n}}, recent:[...]}  (۷۲ ساعت اخیر)
// GET  /                  -> صفحهٔ آمار
const TTL = 900; // ۱۵ دقیقه؛ heartbeat هر ۱۰ دقیقه می‌آید
const J = (o, s = 200) => new Response(JSON.stringify(o), { status: s, headers: { "content-type": "application/json; charset=utf-8", "access-control-allow-origin": "*" } });

async function stats(env) {
  let online = 0, connected = 0, protocols = {}, versions = {}, cursor;
  do {
    const r = await env.HB.list({ prefix: "hb:", cursor });
    for (const k of r.keys) {
      const m = k.metadata || {};
      if (m.s === "connected") { connected++; if (m.p) protocols[m.p] = (protocols[m.p] || 0) + 1; } else online++;
      if (m.v) versions[m.v] = (versions[m.v] || 0) + 1;
    }
    cursor = r.list_complete ? null : r.cursor;
  } while (cursor);
  return { online, connected, total: online + connected, protocols, versions, at: new Date().toISOString() };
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
  E501: "لغو کاربر", E502: "زمان اتصال تمام شد", E901: "خطای غیرمنتظره",
};
const clean = (x, n) => String(x || "").replace(/[\u0000-\u001f<>]/g, " ").slice(0, n);

async function errors(env) {
  const codes = {}, byVersion = {}, recent = []; let total = 0, cursor;
  do {
    const r = await env.HB.list({ prefix: "er:", cursor });
    for (const k of r.keys) {
      const m = k.metadata || {}; total++;
      codes[m.c] = (codes[m.c] || 0) + 1;
      (byVersion[m.v] ||= {})[m.c] = ((byVersion[m.v] || {})[m.c] || 0) + 1;
      recent.push({ at: m.t, code: m.c, title: CODES[m.c] || "", detail: m.d, mode: m.m, method: m.x, version: m.v });
    }
    cursor = r.list_complete ? null : r.cursor;
  } while (cursor);
  recent.sort((a, b) => b.at - a.at);
  return { total, codes, byVersion, recent: recent.slice(0, 40), at: new Date().toISOString() };
}

export default {
  async fetch(req, env) {
    const u = new URL(req.url);
    if (req.method === "POST" && u.pathname === "/api/v1/heartbeat") {
      let b; try { b = await req.json(); } catch { return J({ ok: false }, 400); }
      const id = String(b.clientId || "").replace(/[^a-zA-Z0-9-]/g, "").slice(0, 40);
      if (id.length < 8) return J({ ok: false }, 400);
      const s = b.state === "connected" ? "connected" : "online";
      await env.HB.put("hb:" + id, "1", { expirationTtl: TTL, metadata: { s, p: String(b.protocol || "").slice(0, 24), v: String(b.version || "").slice(0, 16) } });
      return J({ ok: true });
    }
    if (req.method === "POST" && u.pathname === "/api/v1/errors") {
      let b; try { b = await req.json(); } catch { return J({ ok: false }, 400); }
      const id = String(b.clientId || "").replace(/[^a-zA-Z0-9-]/g, "").slice(0, 40);
      const code = String(b.code || "").toUpperCase();
      if (id.length < 8 || !/^E\d{3}$/.test(code)) return J({ ok: false }, 400);
      // حداکثر ۳۰ گزارش در ساعت برای هر کاربر
      const rk = "rl:" + id, n = parseInt(await env.HB.get(rk) || "0", 10);
      if (n >= 30) return J({ ok: false, error: "rate" }, 429);
      await env.HB.put(rk, String(n + 1), { expirationTtl: 3600 });
      const t = Date.now();
      // متادیتای KV حداکثر ۱۰۲۴ بایت است
      await env.HB.put(`er:${t}:${id.slice(0, 8)}:${Math.random().toString(36).slice(2, 6)}`, "1", { expirationTtl: ERR_TTL,
        metadata: { c: code, t, d: clean(b.detail, 160), m: clean(b.mode, 40), x: clean(b.method, 24), v: clean(b.version, 16), o: clean(b.os, 40) } });
      return J({ ok: true });
    }
    if (u.pathname === "/api/v1/errors") return J(await errors(env));
    if (u.pathname === "/api/v1/stats") return J(await stats(env));
    if (u.pathname === "/") {
      const s = await stats(env), e = await errors(env);
      const rows = o => Object.entries(o).sort((a, b) => b[1] - a[1]).map(([k, v]) => `<tr><td>${k || "—"}</td><td>${v}</td></tr>`).join("");
      return new Response(`<!doctype html><html dir="rtl" lang="fa"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><meta http-equiv="refresh" content="60"><title>آمار راه</title>
<style>body{font-family:Tahoma,sans-serif;background:#10141c;color:#e8ecf3;max-width:560px;margin:40px auto;padding:0 16px}.c{display:flex;gap:12px}.b{flex:1;background:#1a2130;border-radius:14px;padding:18px;text-align:center}.n{font-size:38px;font-weight:bold}.g{color:#3ddc97}.y{color:#f5b942}table{width:100%;margin-top:18px;border-collapse:collapse}td{padding:6px;border-bottom:1px solid #232c3d}</style>
<h2>آمار لحظه‌ای راه</h2><div class="c"><div class="b"><div class="n g">${s.connected}</div>متصل</div><div class="b"><div class="n y">${s.online}</div>فقط آنلاین</div><div class="b"><div class="n">${s.total}</div>کل</div></div>
<table><tr><th>روش اتصال</th><th>تعداد</th></tr>${rows(s.protocols)}</table><table><tr><th>نسخه</th><th>تعداد</th></tr>${rows(s.versions)}</table>
<h3 style="margin-top:28px">کدهای خطا (۷۲ ساعت اخیر) • ${e.total}</h3>
<table><tr><th>کد</th><th>معنی</th><th>تعداد</th></tr>${Object.entries(e.codes).sort((a, b) => b[1] - a[1]).map(([k, v]) => `<tr><td>${k}</td><td>${CODES[k] || ""}</td><td>${v}</td></tr>`).join("")}</table>
<table style="font-size:12px"><tr><th>زمان</th><th>کد</th><th>نسخه</th><th>روش</th><th>جزئیات</th></tr>${e.recent.slice(0, 15).map(r => `<tr><td>${new Date(r.at).toISOString().slice(5, 16).replace("T", " ")}</td><td>${r.code}</td><td>${r.version}</td><td>${r.method || "—"}</td><td>${r.detail || ""}</td></tr>`).join("")}</table><p style="color:#7a869a;font-size:12px">کاربرانی که در ۱۵ دقیقهٔ اخیر پیام داده‌اند • ${s.at}</p></html>`, { headers: { "content-type": "text/html; charset=utf-8" } });
    }
    return J({ error: "not found" }, 404);
  },
};
