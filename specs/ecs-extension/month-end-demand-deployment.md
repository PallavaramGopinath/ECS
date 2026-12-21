# Month-end demand deployment checklist

**Prepared for 11005 and 1429. Production verification and deployment are pending.** Keep daily interest disabled throughout. The application runs the existing calculation inside branch Day End on the last working day and posts next month's demand. There is no separate scheduler or per-branch demand switch. Every ECS society on this build is affected.

[Deployment SQL](month-end-demand-deployment.sql) configures recovery ledgers only. It never runs Day End, posts transactions, changes priority order, enrols a branch or switches interest on or off. Preview is read-only. Apply inserts missing rows in one transaction and preserves exact matches. Both interest fields must be zero.

| Branch | Ledger ID | Ledger name | Suspense type | Recovery use |
|---|---:|---|---|---|
| 11005 | 110050000018 | SUNDRY DR GENERAL | 1 | DTO debtor |
| 11005 | 110050000040 | SUNDRY CR EXCESS RECOVERY | 2 | DBY excess |
| 1429 | 14290000018 | SUNDRY DEBTOR GENERAL | 1 | DTO debtor |
| 1429 | 14290000040 | SUNDRY CR EXCESS RECOVERY | 2 | DBY excess |

## 1. Prepare the release and restore rehearsal

- [ ] Record change owner, release revision, artifact and SQL checksums, database server and exact database name, outage window, rollback owner and branch reviewers. Retain the previous compatible application and configuration. Keep credentials outside the package.
- [ ] Package the reviewed application source including all new dependencies. The local implementation includes working-tree files. Verify the release contains the CalendarHandler Day End call, EcsDemandHandler, recovery logic, EF mappings, endpoints and matching Blazor client. Build from a clean release checkout with the pinned .NET 10 SDK.

```sh
dotnet build Infin8.Coapp.sln -c Release
dotnet publish Infin8.Coapp.UI/Infin8.Coapp.UI.csproj -c Release -o ./release/month-end
```

- [ ] Deploy the UI host and its client together. Exclude developer appsettings and test harnesses. Preserve environment-specific secrets and verify the configured database independently. Check every instance and any shared PCARDB deployment.
- [ ] Restore a recent production backup to a separately named, isolated PostgreSQL 14+ clone. Disable external integrations. Confirm recovery time, free disk, WAL capacity and lock duration. Use the same schema, roles and artifacts planned for production.
- [ ] Compare the public schema with the release model, including demand, recovery receipts (34), term deposit schedules (36), onboarding (37) and member cancellation (39). Review missing dependencies individually. Avoid replaying historical seed or repair scripts.
- [ ] Check for the 41a.2 receipt and catalog match with preview below. The build uses shared mapped columns and numeric(18,2) mem_trn.demand_amt even with daily interest disabled. **If missing, stop the mapping rollout.** Review the [separate schema installer](41a-day-end-interest-and-demand-technical.sql) on the clone first. It has its own commit, can rewrite financial data types and requires a separately planned maintenance step. Compare original values, rounding exceptions, row counts and balances before and after. Resolve earlier revisions, drift or orphan rows independently. Never run the ecs_test nine-office repair on production. Skip all daily enrolment, opening balances and activation steps.
- [ ] Test application-role permissions including SELECT on ecs41_cutover(brcode,enabled) for trigger callers, model reads and normal posting writes. Keep DDL and cutover administration outside the application role. Inspect custom triggers, rules, row security and replication on the mapping table before write tests.

## 2. Run the checks on the clone

Run each command from the repository root in a fresh psql session with an approved connection service. Replace service and database names with verified values. Verify host, port, database and role independently before connecting for writes. The database-name guard cannot distinguish servers. Keep stdout, stderr and exit status in the restricted release record. Stop on any error. Do not wrap these files in another transaction.

```sh
script=specs/ecs-extension/month-end-demand-deployment.sql
psql -X -d 'service=ecs_restore' -v expected_db=ecs_restore -f "$script"
psql -X -d 'service=ecs_restore' -v expected_db=ecs_restore -v mode=rehearse -f "$script"
```

- [ ] Expect ROLLBACK for each. Review each ledger, existing and missing counts. Investigate any unapproved ECS society, enabled daily flag, wrong name, ownership, group, duplicate, interest setting or priority conflict. Require a single matching DTO before DBY. In ecs_test the positions are 14 and 20 for 11005, 24 and 32 for 1429. The DBD row at 33 in 1429 is ignored by EcsDemandAppropriator. Check all other priority and receipt ledger assignments with accounts.
- [ ] For persistent UI testing on the disposable clone, repeat with the clone service and expected_db, replacing mode=rehearse with mode=apply and adding `-v confirm=INSERT_FOUR_MAPPINGS`. Repeat preview and expect four existing, zero missing. Run the UI checks in section 5 on both branches, including failure and retry. Discard the isolated test copy after retaining evidence.

## 3. Check each branch before enabling access

Preview reports the latest active demand only. A successful configuration check does not establish operational readiness. Review the preceding demand separately when the latest is preliminary.

- [ ] Verify onboarding and branch access. Check the entire active calendar through the due date, holidays, open business date and financial years. A missing later working day can trigger early closing. Require one correct open day at Day End. Check March close with the April financial year.
- [ ] Confirm the next due date and reconcile all active demands, prior recovery totals and office statuses including nil offices. Complete any pending approvals and previous office recoveries through the application. Do not force flags, dates or onboarding. Resolve duplicate targets, future demands, skipped periods and preliminary records already touched by recovery.
- [ ] Capture preliminary lines by member, debtor ledger, arrear and current amount, office totals, stop list, existing posted targets, ledger balances and voucher counts. If next month is already posted, reconcile it and expect no repost. With no preliminary, there are no saved sundry amounts to carry.
- [ ] Confirm zero enabled rows in public.ecs41_cutover before and after release. Missing branch rows mean disabled. Leave them absent. Verify no competing scheduled posting job or legacy writer remains.

## 4. Production window after approval only

- [ ] Drain sessions and stop all writers, old nodes and background jobs before Day End. Take and verify a consistent backup and record the recovery point. If a separate schema change was approved and rehearsed, complete it now and recheck balances, grants and receipt. Stop if any clone or branch check fails.
- [ ] Run **only the preview first** and compare with the signed manifest and pre-change records. The example assumes the exact database name ECS and a preconfigured ecs_production service.

```sh
script=specs/ecs-extension/month-end-demand-deployment.sql
psql -X -d 'service=ecs_production' -v expected_db=ECS -f "$script"
```

- [ ] After authorization, apply only if mappings are missing. Require COMMIT and the predicted insert count. Any timeout, unexpected count or lost connection requires a fresh preview before deciding on a retry.

```sh
psql -X -d 'service=ecs_production' -v expected_db=ECS -v mode=apply -v confirm=INSERT_FOUR_MAPPINGS -f "$script"
psql -X -d 'service=ecs_production' -v expected_db=ECS -f "$script"
```

- [ ] Require four existing, zero missing and daily interest disabled. Deploy the reviewed host and client to all nodes, refresh cached clients and sign in again. Verify branch identity, business date, access and manual posting restrictions before reopening. Monitor server logs for failed commands, concurrent operations and transaction errors.

## 5. Acceptance and first real close

Perform synthetic tests only on the clone. In production observe the corresponding authorized business events. Never advance dates or create artificial recoveries to test a release.

- [ ] Verify preliminary save, report and reprint without ledger posting. Manual posting and deletion of posted demand must be blocked for operators and administrators, including server enforcement. Ordinary Day End creates no monthly demand.
- [ ] On the last non-holiday working day verify successful Day End and exactly one active posted next-month master where demand is due. Reconcile a legitimate empty result separately. The old preliminary must be inactive and its positive sundry amounts preserved. Match recalculated loan, deposit and RD amounts to closing facts.
- [ ] Reconcile loan_trn, deposit_trn, termdeposit_trn and mem_trn by branch, demand reference where present, member, ledger, due date and due financial year. Confirm sundry demand rows have type 1, status D, valid voucher status, exact demand_amt and zero receipt/payment. No cash movement or recovery voucher at demand posting. Verify no daily accruals or activation.
- [ ] On the clone force a posting failure and confirm the day stays open with no partial posting or lost preliminary. Correct the cause and retry through the application. Verify an already posted period produces no duplicate rows.
- [ ] After Day Begin verify recovery preview, approval and balanced vouchers for each pay office. For example, with ₹500 and ₹123.45 saved and intervening payments of ₹200 and ₹123.45, the original demand remains ₹623.45. With that amount available and no other eligible heads, recover ₹300 to debtors and ₹323.45 to creditors. Both debtor balances end at zero.
- [ ] Record results separately for 11005 and 1429. Retain business date, due date, demand IDs, account counts and totals, office statuses, voucher references, daily flag check, discrepancies and reviewer acceptance.

## 6. Stop and recover

- [ ] On failure freeze affected operations and preserve logs. An aborted mapping transaction rolls back on disconnect. If commit is uncertain, preview again and compare to the baseline.
- [ ] Before business writes, restore the compatible prior application if needed. Review newly inserted mappings against the saved baseline and dependencies before any separately approved reversal. Preserve all pre-existing mappings. Application rollback may restore manual posting, so restrict access until reconciled.
- [ ] After posting or recovery, block further processing and reconcile committed work first. Use an approved accounting correction or coordinated restore with replay of subsequent valid activity. Never delete posted records, reset office flags, downcast demand amounts or toggle daily interest to reverse this release.
