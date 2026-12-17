-- Release configuration for the Member Deposit Payment entry on Member Transaction.
INSERT INTO account_transactions
    (acc_id, acc_name, acc_type, acc_status, acc_belongsto, acc_delete, component_name, view_component_name)
VALUES
    (27, 'Member Deposit Payment', 'P', 'DP', 'M', false, 'Member_Deposit_Payment', 'Member_Deposit_Payment')
ON CONFLICT (acc_id) DO UPDATE SET
    acc_name = EXCLUDED.acc_name,
    acc_type = EXCLUDED.acc_type,
    acc_status = EXCLUDED.acc_status,
    acc_belongsto = EXCLUDED.acc_belongsto,
    acc_delete = EXCLUDED.acc_delete,
    component_name = EXCLUDED.component_name,
    view_component_name = EXCLUDED.view_component_name;
