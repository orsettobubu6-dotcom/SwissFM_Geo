-- SwissFM Geo C# v0.3.1 - proposta di migrazione ADDITIVA, NON ancora integrata nelle API.
-- SOLO database gestionale privato SQLite. NON eseguire contro il GeoPackage REA.
-- Portafoglio / edificio / asset fanno riferimento allo schema v0.3.0.
PRAGMA foreign_keys=ON;

CREATE TABLE IF NOT EXISTS fm_telemetry_devices_v031 (
  id INTEGER PRIMARY KEY,
  portfolio_id INTEGER NOT NULL REFERENCES portfolios(id) ON DELETE RESTRICT,
  building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
  asset_id INTEGER REFERENCES assets(id) ON DELETE RESTRICT,
  device_code TEXT NOT NULL CHECK(length(trim(device_code)) BETWEEN 1 AND 100),
  protocol TEXT NOT NULL CHECK(protocol IN ('BACNET','MODBUS','MQTT','REST','CSV','MANUAL','OTHER')),
  manufacturer TEXT NOT NULL DEFAULT '', model TEXT NOT NULL DEFAULT '',
  serial_number TEXT NOT NULL DEFAULT '',
  status TEXT NOT NULL DEFAULT 'PLANNED' CHECK(status IN ('PLANNED','ACTIVE','OUT_OF_SERVICE','RETIRED')),
  commissioned_on TEXT CHECK(commissioned_on IS NULL OR commissioned_on GLOB '????-??-??'),
  evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
  created_by INTEGER NOT NULL REFERENCES fm_users(id),
  created_at_utc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ','now')),
  UNIQUE(portfolio_id,device_code)
);
CREATE INDEX IF NOT EXISTS idx_fm_tel_devices_v031 ON fm_telemetry_devices_v031(portfolio_id,building_id,asset_id);

-- Un canale descrive una sola grandezza fisica o uno stato di dispositivo.
-- value_milli nelle letture = valore nella unit_code moltiplicato per 1000.
CREATE TABLE IF NOT EXISTS fm_telemetry_points_v031 (
  id INTEGER PRIMARY KEY,
  portfolio_id INTEGER NOT NULL REFERENCES portfolios(id) ON DELETE RESTRICT,
  building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
  asset_id INTEGER REFERENCES assets(id) ON DELETE RESTRICT,
  device_id INTEGER REFERENCES fm_telemetry_devices_v031(id) ON DELETE RESTRICT,
  channel_code TEXT NOT NULL CHECK(length(trim(channel_code)) BETWEEN 1 AND 100),
  label TEXT NOT NULL CHECK(length(trim(label)) BETWEEN 1 AND 200),
  sensor_family INTEGER NOT NULL CHECK(sensor_family BETWEEN 1 AND 20),
  metric_code TEXT NOT NULL CHECK(length(trim(metric_code)) BETWEEN 2 AND 80),
  unit_code TEXT NOT NULL CHECK(unit_code IN ('kWh','kW','W','m3','L','L/h','m3/h','C','K','Pa','ppm','pct','h','count','bool','mm','degdays')),
  reading_kind TEXT NOT NULL CHECK(reading_kind IN ('CUMULATIVE','INSTANT','STATE','EVENT','DAILY_DERIVED')),
  origin TEXT NOT NULL CHECK(origin IN ('SENSOR','METER','MANUAL','FEDERAL_OPEN_DATA','CALCULATED')),
  sampling_seconds INTEGER CHECK(sampling_seconds IS NULL OR sampling_seconds BETWEEN 1 AND 2592000),
  privacy_class TEXT NOT NULL DEFAULT 'BUILDING' CHECK(privacy_class IN ('BUILDING','RESTRICTED')),
  state TEXT NOT NULL DEFAULT 'ACTIVE' CHECK(state IN ('ACTIVE','SUSPENDED','RETIRED')),
  evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
  created_by INTEGER NOT NULL REFERENCES fm_users(id),
  created_at_utc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ','now')),
  UNIQUE(portfolio_id,channel_code),
  CHECK(origin IN ('FEDERAL_OPEN_DATA','CALCULATED','MANUAL') OR device_id IS NOT NULL)
);
CREATE INDEX IF NOT EXISTS idx_fm_tel_points_v031 ON fm_telemetry_points_v031(portfolio_id,building_id,sensor_family,metric_code);

-- Esige una membership documentata corrente per l'edificio, non soltanto lo stesso EGID.
CREATE TRIGGER IF NOT EXISTS fm_tel_device_scope_insert_v031
 BEFORE INSERT ON fm_telemetry_devices_v031
 BEGIN
  SELECT CASE WHEN NOT EXISTS (
   SELECT 1 FROM portfolio_buildings p
   WHERE p.portfolio_id=NEW.portfolio_id AND p.building_id=NEW.building_id
   AND p.valid_from <= date('now') AND (p.valid_to IS NULL OR p.valid_to >= date('now'))
  ) THEN RAISE(ABORT,'no active portfolio-building membership') END;
  SELECT CASE WHEN NEW.asset_id IS NOT NULL AND NOT EXISTS (
   SELECT 1 FROM assets a WHERE a.id=NEW.asset_id AND a.building_id=NEW.building_id
  ) THEN RAISE(ABORT,'asset outside building') END;
 END;
CREATE TRIGGER IF NOT EXISTS fm_tel_point_scope_insert_v031
 BEFORE INSERT ON fm_telemetry_points_v031
 BEGIN
  SELECT CASE WHEN NOT EXISTS (
   SELECT 1 FROM portfolio_buildings p
   WHERE p.portfolio_id=NEW.portfolio_id AND p.building_id=NEW.building_id
   AND p.valid_from <= date('now') AND (p.valid_to IS NULL OR p.valid_to >= date('now'))
  ) THEN RAISE(ABORT,'no active portfolio-building membership') END;
  SELECT CASE WHEN NEW.asset_id IS NOT NULL AND NOT EXISTS (
   SELECT 1 FROM assets a WHERE a.id=NEW.asset_id AND a.building_id=NEW.building_id
  ) THEN RAISE(ABORT,'asset outside building') END;
  SELECT CASE WHEN NEW.device_id IS NOT NULL AND NOT EXISTS (
   SELECT 1 FROM fm_telemetry_devices_v031 d WHERE d.id=NEW.device_id
   AND d.portfolio_id=NEW.portfolio_id AND d.building_id=NEW.building_id
  ) THEN RAISE(ABORT,'device outside portfolio/building') END;
 END;
-- Configurazioni si revisionano via applicazione e registro eventi; non riassegnare il punto a un altro scope.
CREATE TRIGGER IF NOT EXISTS fm_tel_point_immutable_scope_v031
 BEFORE UPDATE OF portfolio_id,building_id,device_id,asset_id ON fm_telemetry_points_v031
 BEGIN SELECT RAISE(ABORT,'point scope immutable; retire and recreate'); END;
CREATE TRIGGER IF NOT EXISTS fm_tel_device_immutable_scope_v031
 BEFORE UPDATE OF portfolio_id,building_id,asset_id ON fm_telemetry_devices_v031
 BEGIN SELECT RAISE(ABORT,'device scope immutable; retire and recreate'); END;

-- Append-only: non cambiare misure storiche. Qualita e origini esplicite, senza credenziali o dati personali.
CREATE TABLE IF NOT EXISTS fm_telemetry_samples_v031 (
  id INTEGER PRIMARY KEY,
  point_id INTEGER NOT NULL REFERENCES fm_telemetry_points_v031(id) ON DELETE RESTRICT,
  observed_at_utc TEXT NOT NULL CHECK(observed_at_utc GLOB '????-??-??T??:??:??Z'),
  value_milli INTEGER NOT NULL CHECK(value_milli BETWEEN -9000000000000000 AND 9000000000000000),
  quality TEXT NOT NULL CHECK(quality IN ('VALID','SUSPECT','REJECTED')),
  reset_flag INTEGER NOT NULL DEFAULT 0 CHECK(reset_flag IN (0,1)),
  source_event_id TEXT NOT NULL DEFAULT '' CHECK(length(source_event_id) <= 200),
  evidence_ref TEXT NOT NULL DEFAULT '',
  received_at_utc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ','now')),
  UNIQUE(point_id,observed_at_utc)
);
CREATE INDEX IF NOT EXISTS idx_fm_tel_sample_history_v031 ON fm_telemetry_samples_v031(point_id,observed_at_utc DESC);
CREATE UNIQUE INDEX IF NOT EXISTS idx_fm_tel_source_event_v031
 ON fm_telemetry_samples_v031(point_id,source_event_id) WHERE source_event_id<>'';
CREATE TRIGGER IF NOT EXISTS fm_tel_samples_no_update_v031 BEFORE UPDATE ON fm_telemetry_samples_v031
 BEGIN SELECT RAISE(ABORT,'append-only telemetry'); END;
CREATE TRIGGER IF NOT EXISTS fm_tel_samples_no_delete_v031 BEFORE DELETE ON fm_telemetry_samples_v031
 BEGIN SELECT RAISE(ABORT,'append-only telemetry'); END;

-- Regole d'allarme: soglia/soggiorno/isteresi configurabili e approvati; NON azionamenti OT automatici.
CREATE TABLE IF NOT EXISTS fm_telemetry_rules_v031 (
 id INTEGER PRIMARY KEY,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id) ON DELETE RESTRICT,
 point_id INTEGER NOT NULL REFERENCES fm_telemetry_points_v031(id) ON DELETE RESTRICT,
 rule_code TEXT NOT NULL CHECK(length(trim(rule_code)) BETWEEN 1 AND 100),
 comparator TEXT NOT NULL CHECK(comparator IN ('GT','GE','LT','LE','EQ','NE','STALE')),
 threshold_milli INTEGER,
 persistence_seconds INTEGER NOT NULL DEFAULT 0 CHECK(persistence_seconds BETWEEN 0 AND 604800),
 hysteresis_milli INTEGER NOT NULL DEFAULT 0 CHECK(hysteresis_milli BETWEEN 0 AND 9000000000000000),
 severity TEXT NOT NULL CHECK(severity IN ('INFO','WARNING','HIGH','CRITICAL')),
 enabled INTEGER NOT NULL DEFAULT 0 CHECK(enabled IN (0,1)),
 procedure_ref TEXT NOT NULL CHECK(length(trim(procedure_ref))>0),
 approved_by INTEGER REFERENCES fm_users(id),
 created_by INTEGER NOT NULL REFERENCES fm_users(id),
 UNIQUE(portfolio_id,point_id,rule_code),
 CHECK(comparator = 'STALE' OR threshold_milli IS NOT NULL),
 CHECK(enabled = 0 OR (approved_by IS NOT NULL AND approved_by<>created_by))
);
CREATE TRIGGER IF NOT EXISTS fm_tel_rules_scope_v031 BEFORE INSERT ON fm_telemetry_rules_v031 BEGIN
 SELECT CASE WHEN NOT EXISTS (SELECT 1 FROM fm_telemetry_points_v031 p
 WHERE p.id=NEW.point_id AND p.portfolio_id=NEW.portfolio_id)
 THEN RAISE(ABORT,'rule outside portfolio') END;
END;

CREATE TABLE IF NOT EXISTS fm_telemetry_alert_events_v031 (
 id INTEGER PRIMARY KEY,
 rule_id INTEGER NOT NULL REFERENCES fm_telemetry_rules_v031(id) ON DELETE RESTRICT,
 sample_id INTEGER REFERENCES fm_telemetry_samples_v031(id) ON DELETE RESTRICT,
 status TEXT NOT NULL CHECK(status IN ('RAISED','ACKNOWLEDGED','RESOLVED','FALSE_POSITIVE')),
 event_at_utc TEXT NOT NULL CHECK(event_at_utc GLOB '????-??-??T??:??:??Z'),
 actor_id INTEGER REFERENCES fm_users(id),
 note TEXT NOT NULL DEFAULT '',
 correlation_id TEXT NOT NULL CHECK(length(trim(correlation_id))>0)
);
CREATE INDEX IF NOT EXISTS idx_fm_tel_alert_history_v031 ON fm_telemetry_alert_events_v031(rule_id,correlation_id,event_at_utc);
CREATE TRIGGER IF NOT EXISTS fm_tel_alerts_no_update_v031 BEFORE UPDATE ON fm_telemetry_alert_events_v031 BEGIN
 SELECT RAISE(ABORT,'append-only telemetry alerts'); END;
CREATE TRIGGER IF NOT EXISTS fm_tel_alerts_no_delete_v031 BEFORE DELETE ON fm_telemetry_alert_events_v031 BEGIN
 SELECT RAISE(ABORT,'append-only telemetry alerts'); END;

-- Provenienza meteo e algoritmo versionato: gradi-giorno ≠ misura diretta dell'edificio.
CREATE TABLE IF NOT EXISTS fm_weather_degree_days_v031 (
 id INTEGER PRIMARY KEY,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id) ON DELETE RESTRICT,
 building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
 weather_date TEXT NOT NULL CHECK(weather_date GLOB '????-??-??'),
 station_code TEXT NOT NULL CHECK(length(trim(station_code)) BETWEEN 2 AND 20),
 temp_avg_milli_c INTEGER NOT NULL,
 base_temp_milli_c INTEGER NOT NULL,
 heating_degree_days_milli INTEGER NOT NULL CHECK(heating_degree_days_milli>=0),
 method_version TEXT NOT NULL CHECK(length(trim(method_version))>0),
 source_ref TEXT NOT NULL CHECK(length(trim(source_ref))>0),
 computed_at_utc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ','now')),
 UNIQUE(portfolio_id,building_id,weather_date,station_code,method_version)
);
CREATE INDEX IF NOT EXISTS idx_fm_hdd_v031 ON fm_weather_degree_days_v031(portfolio_id,building_id,weather_date);
CREATE TRIGGER IF NOT EXISTS fm_hdd_no_update_v031 BEFORE UPDATE ON fm_weather_degree_days_v031 BEGIN
 SELECT RAISE(ABORT,'append-only degree days; new method version'); END;
CREATE TRIGGER IF NOT EXISTS fm_hdd_no_delete_v031 BEFORE DELETE ON fm_weather_degree_days_v031 BEGIN
 SELECT RAISE(ABORT,'append-only degree days'); END;

-- Ulteriori confini di ownership, consistenza e immutabilita.
CREATE TRIGGER IF NOT EXISTS fm_tel_rules_immutable_config_v031
 BEFORE UPDATE OF portfolio_id,point_id,rule_code,comparator,threshold_milli,persistence_seconds,hysteresis_milli,severity,procedure_ref,approved_by,created_by
 ON fm_telemetry_rules_v031 BEGIN
 SELECT RAISE(ABORT,'rule config immutable; create a new version'); END;
CREATE TRIGGER IF NOT EXISTS fm_tel_alert_sample_consistency_v031
 BEFORE INSERT ON fm_telemetry_alert_events_v031 BEGIN
 SELECT CASE WHEN NEW.sample_id IS NOT NULL AND NOT EXISTS (
  SELECT 1 FROM fm_telemetry_rules_v031 r JOIN fm_telemetry_samples_v031 s
  ON s.point_id=r.point_id WHERE r.id=NEW.rule_id AND s.id=NEW.sample_id
 ) THEN RAISE(ABORT,'alert sample outside rule point') END;
 SELECT CASE WHEN NEW.status IN ('ACKNOWLEDGED','RESOLVED','FALSE_POSITIVE') AND NEW.actor_id IS NULL
 THEN RAISE(ABORT,'manual alert transition requires actor') END;
END;
CREATE TRIGGER IF NOT EXISTS fm_hdd_scope_v031 BEFORE INSERT ON fm_weather_degree_days_v031 BEGIN
 SELECT CASE WHEN NOT EXISTS (
  SELECT 1 FROM portfolio_buildings p WHERE p.portfolio_id=NEW.portfolio_id
  AND p.building_id=NEW.building_id AND p.valid_from <= NEW.weather_date
  AND (p.valid_to IS NULL OR p.valid_to >= NEW.weather_date)
 ) THEN RAISE(ABORT,'degree days outside historical portfolio membership') END;
END;
