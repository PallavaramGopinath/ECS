-- Apply to each ECS database before enabling the NEFT statement workflow.
-- Keep the original bank instructions with the committed voucher, including on reprint.
CREATE TABLE IF NOT EXISTS ecs_loan_neft_statement (
    voc_id numeric PRIMARY KEY REFERENCES fin_voucher (voc_id),
    brcode text NOT NULL,
    statement text NOT NULL
);
