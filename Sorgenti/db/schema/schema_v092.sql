-- v0.9.2: Reject overlapping measurement periods at database level.
-- Period bounds are inclusive: an ending day cannot also be the next period's start.
CREATE TRIGGER IF NOT EXISTS trg_meter_no_overlap_insert
BEFORE INSERT ON fm_meter_consumption
WHEN EXISTS(SELECT 1 FROM fm_meter_consumption old
   WHERE old.meter_id=NEW.meter_id
     AND old.period_start<=NEW.period_end AND old.period_end>=NEW.period_start)
BEGIN SELECT RAISE(ABORT,'Periodo contatore sovrapposto'); END;
CREATE TRIGGER IF NOT EXISTS trg_meter_no_overlap_update
BEFORE UPDATE OF meter_id,period_start,period_end ON fm_meter_consumption
WHEN EXISTS(SELECT 1 FROM fm_meter_consumption old
   WHERE old.id<>NEW.id AND old.meter_id=NEW.meter_id
     AND old.period_start<=NEW.period_end AND old.period_end>=NEW.period_start)
BEGIN SELECT RAISE(ABORT,'Periodo contatore sovrapposto'); END;
