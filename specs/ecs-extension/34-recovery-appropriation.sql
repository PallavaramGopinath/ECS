-- Apply to each ECS database before deploying recovery posting and refunds.
-- Prior vouchers have no snapshots. Their RD penal was credited to the instalment ledger.
CREATE TABLE IF NOT EXISTS ecs_recovery_receipt_ledgers (
    brcode text NOT NULL,
    voc_id numeric NOT NULL,
    receipt_kind text NOT NULL CHECK (receipt_kind IN ('L', 'D', 'R')),
    trn_id numeric NOT NULL,
    principal_led_id numeric NOT NULL,
    interest_led_id numeric NOT NULL,
    penal_led_id numeric NOT NULL,
    PRIMARY KEY (brcode, voc_id, receipt_kind, trn_id)
);
