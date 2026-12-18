// Worker mutation check: each mutant in worker/test/mutants.txt must make worker.test.mjs fail. Run from repo root: node worker/test/mutants.mjs
import { readFileSync, writeFileSync, mkdtempSync, cpSync } from "node:fs";
import { spawnSync } from "node:child_process";
import { tmpdir } from "node:os";
import { join } from "node:path";
const src = readFileSync("worker/worker.js", "utf8");
let n = 0, bad = 0;
for (const line of readFileSync("worker/test/mutants.txt", "utf8").split("\n")) {
  if (!line.trim() || line.startsWith("#")) continue;
  const [name, pat, rep] = line.split(" ||| ").map((x, i) => (i === 0 ? x.trim() : x));
  n++;
  if (!src.includes(pat)) { console.log(`MUTANT ${name}: pattern not found`); bad++; continue; }
  const d = mkdtempSync(join(tmpdir(), "wmut-"));
  cpSync("worker/migrations", join(d, "migrations"), { recursive: true });
  writeFileSync(join(d, "worker.js"), src.replace(pat, rep ?? ""));
  const r = spawnSync(process.execPath, ["--experimental-sqlite", "--no-warnings", "worker/test/worker.test.mjs", d], { encoding: "utf8" });
  if (r.status === 0) { console.log(`MUTANT ${name} SURVIVED`); bad++; }
  else console.log(`mutant ${name} killed (after: ${(r.stdout.trim().split("\n").pop() || "start").slice(0, 60)})`);
}
console.log(`${n} mutants, ${bad} problems`); process.exit(bad ? 1 : 0);
