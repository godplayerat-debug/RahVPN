-- live schema as of 2026-12-18 (created by fix/worker-d1); kept for local tests and new databases
CREATE TABLE IF NOT EXISTS hb (id TEXT PRIMARY KEY, s TEXT, p TEXT, v TEXT, t INTEGER);
CREATE INDEX IF NOT EXISTS hb_t ON hb(t);
CREATE TABLE IF NOT EXISTS er (k INTEGER PRIMARY KEY AUTOINCREMENT, id TEXT, c TEXT, t INTEGER, d TEXT, m TEXT, x TEXT, v TEXT, o TEXT);
CREATE INDEX IF NOT EXISTS er_t ON er(t);
CREATE INDEX IF NOT EXISTS er_id_t ON er(id, t);
