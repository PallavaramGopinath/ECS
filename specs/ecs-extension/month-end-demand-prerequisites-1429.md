# ECS 1429 month-end prerequisites

[Standalone psql script](month-end-demand-prerequisites-1429.sql) for the fresh installation baseline found in the live preview. **Prepared only. No database execution or release approval is implied.**

## Scope and limits

- Branch 1429 must be an ECS society. The schema, demand routing triggers, historical precision inventory and conversion of every member ledger row are **database-wide**. Schedule an outage for all users of this database, including any other branches and PCARDB clients. A branch-only schema change is impossible on these shared tables.
- The script creates the empty receipt ledger table from [34](34-recovery-appropriation.sql) and the empty schedule, rule and viewer tables from [36](36-deposit-interest-calculation.sql). It excludes rule seeding, FD configuration and menu changes. Do not enable deposit interest workflows on the strength of these empty tables.
- It embeds the installation and verification body of [41a.2](41a-day-end-interest-and-demand-technical.sql) to keep all prerequisites in one transaction. Source SHA-256 values appear in the script. Do not also run the separate installers. The shared model and deployment check require these objects even with daily interest off.
- The reviewed source type is integer. The destination is numeric(18,2). Before and after the conversion the installer compares every branch, transaction ID, demand amount, payment and receipt in both directions, retaining nulls and duplicates. The conversion cannot restore fractions already lost in historical integer storage.
- No enrolment, opening balances, daily accrual, Day End, demand regeneration, recovery, suspense edits or office deactivation. Only precision evidence and the installation receipt are populated in new permanent tables. No automatic grants.
- This is a fresh-install script. An existing receipt, partial installation, unexpected source type, incompatible scope or enabled cutover stops execution. After success use deployment preview for verification. Never remove a receipt to force a rerun.

## Before the outage

1. Check the exact server, port, database, role and release checksum independently. Database names alone cannot distinguish production from a restore. Use the schema owner with a trusted public schema. Run from the repository root with PostgreSQL 14+ in a new psql session without an outer transaction. Replace the example service names with verified connections. Capture output, errors and exit status securely.
2. Run the read-only baseline preview only when authorized. It checks the source schema and dependencies, reports size, totals and orphan office counts. It skips DDL and cannot prove that the full migration succeeds.

```sh
script=specs/ecs-extension/month-end-demand-prerequisites-1429.sql
psql -X -d 'service=ecs_production' -v expected_db=ECS -v mode=preview -f "$script"
```

3. Restore a recent backup to an isolated database named ecs_restore. Confirm recovery time, available disk, temporary space, WAL capacity, application compatibility and downtime for the table rewrite. Rehearsal performs real DDL and locks on the restore only, verifies the installation, then rolls back. Check exit status zero, matching totals and the final ROLLBACK. Investigate any failure before continuing.

```sh
psql -X -d 'service=ecs_restore' -v expected_db=ecs_restore -v mode=rehearse -f "$script"
```

4. For persistent end-to-end testing use an isolated disposable **server** with its restored database named ECS and a verified clone-only service. Use the apply arguments below against that service. Test the released UI, host and permissions there first. Reconcile the current preliminary demand and prior recoveries. Review the nine previously observed orphan office statuses for demand 14290000094 independently. Never reuse the ecs_test repair on production.

## Production only after separate authorization

Stop all writers, readers and background jobs. Verify backup and recovery point. Repeat the preview immediately before installation. The following command commits the shared schema. It does not deploy the application.

```sh
psql -X -d 'service=ecs_production' -v expected_db=ECS -v mode=apply \
  -v confirm=ECS_1429_SHARED_SCHEMA -f "$script"
```

- Require a successful COMMIT, one matching 41a.2 receipt, equal member totals and row counts, no enabled branches and no activity in the new interest tables. Review historical exception summaries separately. A successful install does not resolve those exceptions.
- Verify least privilege for the actual application roles. All demand writers need SELECT on ecs41_cutover(brcode,enabled) for the routing trigger. Check required model reads and recovery receipt inserts. Keep cutover administration, schema ownership and history modification away from application roles.
- Follow the [deployment checklist](month-end-demand-deployment.md) with a compatible decimal host and client before reopening. Its [mapping script](month-end-demand-deployment.sql) checks **both** branches. The earlier 1429 preview found both mappings correct. Do not apply the four-mapping script as part of this prerequisite migration. Separate any 11005 findings from the 1429 review.
- On error psql stops and disconnect rolls back any uncommitted transaction. On uncertain commit inspect the receipt and catalog before taking further action. Keep users offline if checks fail. After commit use a reviewed forward fix or coordinated restore with any required replay. Never downcast the ledger or delete posted history.
