// Local worker test: real worker.js + real SQLite (node:sqlite) behind a small D1-compatible shim (prepare/bind/first/all/run/batch).
// (Miniflare's workerd cannot start in the Hark sandbox.) Run: node --experimental-sqlite worker/test/worker.test.mjs worker
import { DatabaseSync } from "node:sqlite";
import { readFileSync } from "node:fs";
import { pathToFileURL } from "node:url";
import { resolve } from "node:path";
import assert from "node:assert/strict";
const dir = resolve(process.argv[2] || "worker");
const sq = new DatabaseSync(":memory:");
for (const f of ["0001_init.sql", "0002_events.sql"]) sq.exec(readFileSync(dir + "/migrations/" + f, "utf8"));
const stmt = (sql, args = []) => ({
  bind: (...a) => stmt(sql, a),
  first: async col => { const r = sq.prepare(sql).get(...args); return r == null ? null : col ? r[col] : r; },
  all: async () => ({ results: sq.prepare(sql).all(...args) }),
  run: async () => { sq.prepare(sql).run(...args); return { success: true }; },
});
const env = { DB: { prepare: sql => stmt(sql), batch: async list => { sq.exec("BEGIN"); try { for (const s of list) await s.run(); sq.exec("COMMIT"); } catch (e) { sq.exec("ROLLBACK"); throw e; } } } };
const worker = (await import(pathToFileURL(dir + "/worker.js").href)).default;
const ctx = { waitUntil: () => {} };
const call = (p, init) => worker.fetch(new Request("http://x" + p, init), env, ctx);
const post = (p, b) => call(p, { method: "POST", body: JSON.stringify(b), headers: { "content-type": "application/json" } });
const get = async p => (await call(p)).json();
const mf = { dispatchFetch: p => call(p.replace("http://x", "")), dispose: async () => {} };
let ok = 0; const t = (n, f) => { f(); ok++; console.log("ok", n); };
// v1 backward compatibility (0.11.x clients)
t("v1 heartbeat", async () => {}); assert.equal((await post("/api/v1/heartbeat", { clientId: "abcdefgh1", state: "connected", protocol: "wg", version: "0.11.6" })).status, 200);
assert.equal((await post("/api/v1/heartbeat", { clientId: "abcdefgh2", state: "online", version: "0.11.7w" })).status, 200);
assert.equal((await post("/api/v1/errors", { clientId: "abcdefgh1", code: "E301", version: "0.11.0", os: "Android 14" })).status, 200);
assert.equal((await post("/api/v1/errors", { clientId: "abcdefgh3", code: "E102", version: "0.11.6", os: "Microsoft Windows NT 10.0.22631.0" })).status, 200);
// a v1 row whose version already has the hidden suffix (0.11.7w build) must not become "0.11.7ww"
assert.equal((await post("/api/v1/errors", { clientId: "abcdefgh4", code: "E203", version: "0.11.7w", os: "Microsoft Windows NT 10.0.26100.0" })).status, 200);
const s = await get("/api/v1/stats"); assert.equal(s.connected, 1); assert.equal(s.platforms.windows, 1); assert.equal(s.platforms.old, 1); t("v1 stats + platforms", () => {});
const e1 = await get("/api/v1/errors"); assert.equal(e1.total, 3); t("v1 errors unchanged", () => {});
// v2 events
const meta = { v: 2, installId: "inst12345", build: "0.11.7w", platform: "windows", os: "Windows", osVersion: "10.0.22631.4602", arch: "x64", net: "wifi" };
let r = await post("/api/v2/events", { ...meta, events: [{ code: "E301", engine: "wg", mode: "Auto", country: "fi", durMs: 1200, detail: "gw 1.2.3.4 https://a.b/c", count: 3 }, { code: "E310" }] });
assert.equal(r.status, 200); t("v2 stored", () => {});
r = await post("/api/v2/events", { ...meta, installId: "inst22222", build: "0.11.2a", platform: "android", os: "Android", osVersion: "14", arch: "arm64-v8a", events: [{ code: "E301", count: 2 }] });
assert.equal(r.status, 200);
assert.equal((await post("/api/v2/events", { ...meta, build: "0.11.7" , events: [{ code: "E301" }] })).status, 400); assert.equal((await post("/api/v2/events", { ...meta, build: "<b>x</b>w", events: [{ code: "E301" }] })).status, 400);
t("v2 rejects build without suffix", () => {});
assert.equal((await post("/api/v2/events", { ...meta, platform: "android", events: [{ code: "E301" }] })).status, 400); t("v2 rejects platform mismatch", () => {});
assert.equal((await post("/api/v2/events", { ...meta, events: Array(26).fill({ code: "E301" }) })).status, 400); t("v2 rejects >25", () => {});
for (let i = 0; i < 2; i++) assert.equal((await post("/api/v2/events", { ...meta, installId: "rate12345", events: Array(25).fill({ code: "E311" }) })).status, 200);
assert.equal((await post("/api/v2/events", { ...meta, installId: "rate12345", events: Array(25).fill({ code: "E311" }) })).status, 429); t("v2 rate limit 60/h", () => {});
const e2 = await get("/api/v2/errors?h=72");
assert.equal(e2.platforms.windows.codes.E301, 3); assert.equal(e2.platforms.android.codes.E301, 2 + 1);
assert.equal(e2.byBuild["0.11.7w"].E301, 3); assert.equal(e2.byBuild["0.11.0a"].E301, 1); assert.equal(e2.byBuild["0.11.6w"].E102, 1);
assert.equal(e2.byOs.android["14"].E301, 3); assert.equal(e2.byOs.windows["10.0.22631.4602"].E301, 3); assert.equal(e2.byOs.windows["10.0.22631"].E102, 1);
assert.equal(e2.byBuild["0.11.7w"].E203, 1, "REPRO legacy row with suffix: " + JSON.stringify(Object.keys(e2.byBuild))); assert.ok(!e2.byBuild["0.11.7ww"]);
t("v2 counts per platform / build / OS (legacy merged)", () => {});
// a new event shows up in the next read (the 60 s cache is dropped on every write in this isolate)
assert.equal((await post("/api/v2/events", { ...meta, installId: "inst33333", build: "0.11.2a", platform: "android", osVersion: "13", events: [{ code: "E604", count: 4 }] })).status, 200);
const e2b = await get("/api/v2/errors?h=72"); assert.equal(e2b.platforms.android.codes.E604, 4); assert.equal(e2b.byOs.android["13"].E604, 4); assert.equal(e2b.byBuild["0.11.2a"].E604, 4);
t("v2 read after write not stale", () => {});
// daily budget: > 50k rows stored in 24 h → 503 (heartbeats unaffected); counted without scanning the rows
const now0 = Date.now(), ins = sq.prepare("INSERT INTO ev (id, t, c, pl, b, n) VALUES ('bulk0000', ?, 'E311', 'windows', '0.11.7w', 1)");
sq.exec("BEGIN"); for (let i = 0; i < 50001; i++) ins.run(now0 - 1000); sq.exec("COMMIT");
assert.equal((await post("/api/v2/events", { ...meta, installId: "budget123", events: [{ code: "E301" }] })).status, 503);
assert.equal((await post("/api/v1/heartbeat", { clientId: "abcdefgh9", state: "online", version: "0.11.7w" })).status, 200);
sq.exec("UPDATE ev SET t = t - 25 * 3600 * 1000"); // a day later: the window is empty again
assert.equal((await post("/api/v2/events", { ...meta, installId: "budget123", events: [{ code: "E301" }] })).status, 200);
t("v2 daily budget", () => {});
const rec = sq.prepare("SELECT d detail FROM ev WHERE c = 'E301' AND pl = 'windows'").get(); assert.equal(e2.recent.length, 40);
assert.ok(!/1\.2\.3\.4|a\.b\/c/.test(rec.detail), rec.detail);
assert.equal((await post("/api/v2/events", { ...meta, installId: "scrub1234", events: [{ code: "E314", detail: "dns a.b@gmail.com via [2606:4700::1111]:53 ok" }] })).status, 200);
const rec2 = sq.prepare("SELECT d FROM ev WHERE c = 'E314'").get().d; assert.ok(!/gmail|2606/.test(rec2) && /ok$/.test(rec2), rec2);
t("server-side scrub", () => {});
const html = await (await mf.dispatchFetch("http://x/")).text(); assert.ok(html.includes("ویندوز") && html.includes("اندروید") && html.includes("0.11.2a"));
assert.ok(/نسخهٔ اندروید<\/th><th>E\d{3}/.test(html), "android version × code table"); assert.ok(html.includes("<td>14</td>") && html.includes("<td>13</td>")); t("dashboard per platform", () => {});
await mf.dispose(); console.log("ALL OK", ok);
