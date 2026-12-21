# Branch 1429 office status reconciliation

[Standalone PostgreSQL script](month-end-demand-reconcile-offices-1429.sql) for the 1 December 2026 demand. Prepared for review. Run before the [shared prerequisite migration](month-end-demand-prerequisites-1429.md) and before further processing of this demand. Use only with the reviewed live baseline. The earlier test-only and posted-demand repairs assume different states.

| Demand | Required state | Active before | Deactivate | Active after |
|---|---|---:|---:|---:|
| 14290000094 | Deleted, 2,741 inactive details | 9 | 9 | 0 |
| 14290000097 | Preliminary, 2,740 active details, ₹54,94,197 | 27 | 18 | 9 |

The SQL manifest identifies each office, deleted-demand row, retained row and two copies. Retain IDs 14290000957 through 14290000965. The preliminary amount and detail rows must remain unchanged. No payroll, VPF, ledger, master, detail, application or daily interest change is included. The script stops if it detects 41a installation or cutover objects.

The unique index covers **all branches** on (brcode, demand_id, office_id) where is_active. It prevents additional active copies for the same demand and office. It cannot prevent statuses remaining active when a master is deleted. Continue to check deletion and regeneration in the application. Only the reviewed 1429 rows are eligible for deactivation.

## Operating procedure

Run each command in its own fresh psql session from the repository root using a trusted database owner and secure connection service. Substitute verified service names. Check server identity independently because another server can also have a database named ECS. Keep the output and error stream with the change record. Do not wrap the file in an outer transaction.

1. Run the default read-only preview. Expect nine office notices and ROLLBACK. Reconcile the printed IDs, master states, office list and pending amounts with the reviewed evidence. Legacy member transactions and voucher headers lack direct demand links. Review any intervening activity independently. Stop on discrepancies, including newly saved sundry amounts, changed dates, approvals or other duplicate groups.

```sh
script=specs/ecs-extension/month-end-demand-reconcile-offices-1429.sql
psql -X -d 'service=ecs_production' -v expected_db=ECS -v mode=preview -f "$script"
```

2. Rehearse on an isolated, separately named restore before production. Require exit status zero, the verification notice and ROLLBACK. Verify the original 36 active rows and absence of new audit and index objects after rollback. The unrelated 11005 payroll foreign key issue can prevent a complete restore. Check restore errors and resolve or document any clone-only accommodation separately.

```sh
psql -X -d 'service=ecs_restore' -v expected_db=ecs_restore -v mode=rehearse -f "$script"
```

3. Only after separate authorization, verify a recoverable backup, stop application writers across the shared database and repeat preview. The script takes table locks and builds the index in the repair transaction. Set REVIEW_REF to the approved change reference. This command **commits** on success.

```sh
psql -X -d 'service=ecs_production' -v expected_db=ECS -v mode=apply \
  -v confirm=RECONCILE_1429_27 -v review_ref="${REVIEW_REF:?approved reference required}" -f "$script"
```

4. Require COMMIT. Immediately rerun preview before reopening or installing 41a. Require the verification notice with previously completed true, followed by ROLLBACK. The audit table public.ecs_1429_office_repair_audit must have 27 rows with before and after images, database user, timestamp and review reference. Keep access restricted to authorized reviewers. Confirm the preliminary report still shows nine offices and the same total. Repeat the prerequisite preview before proceeding with deployment.
5. On failure, stop. Disconnect rolls back an uncommitted repair and index build. For an uncertain commit use preview to check the audit, rows and index. Do not force reactivation, drop the index or relax the checks. After a commit use a separately reviewed recovery plan that accounts for any subsequent business activity.
