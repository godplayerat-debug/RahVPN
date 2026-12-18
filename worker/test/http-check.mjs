// HTTP check of a deployed worker (real Workers runtime + real D1). Run: node worker/test/http-check.mjs https://<worker> [full]
// "full" (scratch worker only): v1 + v2 writes, validation, rate limit, counts, scrub, dashboard.
// default (live): read-only v1/v2 checks + one v2 test batch with installId "hark-test-<time>" (delete those rows afterwards).
import assert from "node:assert/strict";
const base = process.argv[2].replace(/\/$/, ""), full = process.argv[3] === "full";
const post = (p, b) => fetch(base + p, { method: "POST", body: JSON.stringify(b), headers: { "content-type": "application/json" } });
const get = async p => { const r = await fetch(base + p); assert.equal(r.status, 200, p); return r.json(); };
const sleep = ms => new Promise(r => setTimeout(r, ms));
// GET /api/v2/errors is cached 60 s per isolate: poll until the condition holds (max 75 s)
async function until(p, ok) { for (let i = 0; i < 16; i++) { const j = await get(p); if (ok(j)) return j; await sleep(5000); } throw new Error("timeout waiting on " + p); }
const run = Date.now().toString(36), testId = "hark-test-" + run;
let n = 0; const ok = m => { n++; console.log("ok", m); };

const s = await get("/api/v1/stats"); assert.ok(Number.isInteger(s.online) && Number.isInteger(s.connected) && s.versions && s.protocols); ok(`v1 stats (total ${s.total}, platforms ${JSON.stringify(s.platforms)})`);
const e1 = await get("/api/v1/errors"); assert.ok(Number.isInteger(e1.total) && e1.codes && e1.byVersion && Array.isArray(e1.recent)); ok(`v1 errors (total ${e1.total})`);
const e2 = await get("/api/v2/errors?h=72"); assert.ok(Number.isInteger(e2.total) && e2.platforms && e2.byBuild && e2.byOs); ok(`v2 errors (total ${e2.total}, windows ${e2.platforms.windows?.total ?? 0}, android ${e2.platforms.android?.total ?? 0})`);
assert.equal((await post("/api/v2/events", { v: 2, installId: testId, build: "0.11.7", platform: "windows", events: [{ code: "E301" }] })).status, 400); ok("v2 rejects build without suffix");
const meta = { v: 2, installId: testId, build: "9.9.9w", platform: "windows", os: "Windows", osVersion: "10.0.99999", arch: "x64", net: "test" };
let r = await post("/api/v2/events", { ...meta, events: [{ code: "E701", engine: "hark-test", count: 2, detail: "test 1.2.3.4 a.b@gmail.com" }] });
assert.equal(r.status, 200, await r.text()); ok("v2 test batch stored");
await until("/api/v2/errors?h=1", j => (j.byBuild["9.9.9w"] || {}).E701 >= 2 && (j.byOs.windows || {})["10.0.99999"]); ok("v2 test batch counted (build 9.9.9w, os 10.0.99999)");
if (full) {
  assert.equal((await post("/api/v1/heartbeat", { clientId: "scratch-" + run, state: "connected", protocol: "wg", version: "0.11.2a" })).status, 200);
  assert.equal((await post("/api/v1/errors", { clientId: "scratch-" + run, code: "E102", version: "0.11.6", os: "Microsoft Windows NT 10.0.22631.0" })).status, 200);
  assert.equal((await post("/api/v1/errors", { clientId: "scratch2-" + run, code: "E203", version: "0.11.7w", os: "Microsoft Windows NT 10.0.26100.0" })).status, 200);
  const s2 = await get("/api/v1/stats"); assert.ok(s2.connected >= 1 && s2.platforms.android >= 1); ok("v1 heartbeat + stats platforms");
  r = await post("/api/v2/events", { ...meta, installId: "and-" + run, build: "0.11.2a", platform: "android", osVersion: "14", arch: "arm64-v8a", events: [{ code: "E301", count: 3 }, { code: "E604" }] });
  assert.equal(r.status, 200); assert.equal((await post("/api/v2/events", { ...meta, platform: "android", events: [{ code: "E301" }] })).status, 400); ok("v2 android + platform mismatch rejected");
  assert.equal((await post("/api/v2/events", { ...meta, events: Array(26).fill({ code: "E301" }) })).status, 400); ok("v2 >25 rejected");
  for (let i = 0; i < 2; i++) assert.equal((await post("/api/v2/events", { ...meta, installId: "rate-" + run, events: Array(25).fill({ code: "E311" }) })).status, 200);
  assert.equal((await post("/api/v2/events", { ...meta, installId: "rate-" + run, events: Array(25).fill({ code: "E311" }) })).status, 429); ok("v2 rate limit 60/h (real D1 index)");
  const j = await until("/api/v2/errors?h=72", j => j.platforms.android?.codes.E301 >= 3 && j.byBuild["0.11.6w"]?.E102 >= 1 && j.byBuild["0.11.7w"]?.E203 >= 1);
  assert.ok(!j.byBuild["0.11.7ww"]); assert.ok(j.byOs.android["14"].E301 >= 3 && j.byOs.windows["10.0.22631"].E102 >= 1); ok("v2 counts per platform / build / Android version / Windows build, legacy merged");
  assert.equal((await post("/api/v2/events", { ...meta, installId: "scrub-" + run, events: [{ code: "E314", detail: "dns 1.2.3.4 a.b@gmail.com [2606:4700::1111]:53 ok" }] })).status, 200);
  const j2 = await until("/api/v2/errors?h=72", j => j.recent.some(x => x.code === "E314"));
  const rec = j2.recent.find(x => x.code === "E314"); assert.ok(!/1\.2\.3\.4|gmail|2606/.test(rec.detail), JSON.stringify(rec)); ok("server-side scrub: " + rec.detail);
  const html = await (await fetch(base + "/")).text(); assert.ok(html.includes("ویندوز") && html.includes("اندروید") && html.includes("0.11.2a") && html.includes("<td>14</td>")); ok("dashboard Windows/Android/per Android version");
}
console.log("ALL OK", n, "testInstallId", testId);
