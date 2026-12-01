-- Reviewed status IDs for branch 1429, demand due 2026-12-01.
-- Locks keep the evidence stable between the checks, update, and index creation.
BEGIN;
LOCK TABLE mem_demand_status, mem_demand IN SHARE ROW EXCLUSIVE MODE;

CREATE TEMP TABLE reviewed_recovery_status (office_id numeric, keep_id numeric, copy1 numeric, copy2 numeric) ON COMMIT DROP;
INSERT INTO reviewed_recovery_status VALUES
 (14290000006,14290000957,14290000966,14290000975),
 (14290000007,14290000958,14290000967,14290000976),
 (14290000009,14290000959,14290000968,14290000977),
 (14290000010,14290000960,14290000969,14290000978),
 (14290000012,14290000961,14290000970,14290000979),
 (14290000013,14290000962,14290000971,14290000980),
 (14290000019,14290000963,14290000972,14290000981),
 (14290000020,14290000964,14290000973,14290000982),
 (14290000021,14290000965,14290000974,14290000983);

DO $$
BEGIN
 IF EXISTS (SELECT 1 FROM mem_demand_status s JOIN reviewed_recovery_status r USING (office_id)
            WHERE s.brcode='1429' AND s.demand_id=14290000097 AND s.is_active AND s.id IN (r.copy1,r.copy2)) THEN
   IF NOT EXISTS (SELECT 1 FROM mem_demand_master WHERE brcode='1429' AND demand_id=14290000097
                  AND demanddate='2026-12-01' AND isdemandupdated AND NOT demandmaster_delete)
      OR EXISTS (SELECT 1 FROM mem_demand WHERE brcode='1429' AND demand_id=14290000097 AND is_active
                 AND (is_appropriated OR is_recovery_saved OR total_collection<>0 OR voc_id NOT IN (0,14290000000)))
      OR EXISTS (SELECT 1 FROM reviewed_recovery_status r
                 LEFT JOIN mem_demand_status s ON s.office_id=r.office_id AND s.brcode='1429'
                   AND s.demand_id=14290000097 AND s.is_active
                 GROUP BY r.office_id,r.keep_id,r.copy1,r.copy2
                 HAVING count(s.id)<>3 OR count(s.id) FILTER (WHERE s.id IN (r.keep_id,r.copy1,r.copy2))<>3
                   OR count(DISTINCT (to_jsonb(s)-'id'))<>1
                   OR bool_or(s.is_appropriated OR s.is_recovery_saved OR s.voc_id<>14290000000
                     OR s.appropriated_by IS NOT NULL OR s.appropriated_on IS NOT NULL
                     OR s.rejected_by IS NOT NULL OR s.rejected_on IS NOT NULL OR s.reject_reason IS NOT NULL))
   THEN RAISE EXCEPTION 'Recovery status or line evidence has changed. Review this demand before reconciling.';
   END IF;
   UPDATE mem_demand_status s SET is_active=false FROM reviewed_recovery_status r
   WHERE s.brcode='1429' AND s.demand_id=14290000097 AND s.office_id=r.office_id
     AND s.id IN (r.copy1,r.copy2) AND s.is_active;
 END IF;
END $$;

-- Other duplicate groups require their own review. An index failure rolls back the entire repair.
CREATE UNIQUE INDEX IF NOT EXISTS ux_mem_demand_status_active_office
 ON mem_demand_status (brcode,demand_id,office_id) WHERE is_active;
COMMIT;
