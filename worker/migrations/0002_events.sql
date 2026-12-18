-- 0.11.7w / 0.11.2a telemetry events (POST /api/v2/events). Additive only: v1 tables untouched.
CREATE TABLE IF NOT EXISTS ev (k INTEGER PRIMARY KEY AUTOINCREMENT, id TEXT, t INTEGER, c TEXT, pl TEXT, b TEXT, osv TEXT, ar TEXT, nt TEXT,
  en TEXT, md TEXT, cc TEXT, du INTEGER, va INTEGER, n INTEGER, d TEXT);
CREATE INDEX IF NOT EXISTS ev_t ON ev(t);
CREATE INDEX IF NOT EXISTS ev_id_t ON ev(id, t);
