# Spec 41a Phase 4 verification

Run `dotnet run --file specs/ecs-extension/41a-final-demand-checks.cs` from the repository root. Append `-- --ecs-test` to exercise the local PostgreSQL queries using PGUSER, PGPASSWORD and PGPORT. The database checks expect the pre-enrolment test snapshot, a manually posted target and pending recovery in each test branch. They read the last completed business date in a repeatable-read, read-only transaction and roll it back.

## Cutover inputs

- The enabled ECS branch must have reached its cutover date. The Day End transaction holds the branch lock while it accrues interest, finalises demand, records the summary and closes the business date.
- Spec 41a §8 requires explicit authorisation for future-dated demand entries. Phase 4 reads the JSON boolean `future_dated_demand` from the branch's existing cutover evidence. Only an explicitly approved true value permits finalisation. Review this with the branch sign-off before enrolment. This change does not create or update enrolment records.
- Review live demand dates, next dates, active office records and all prior recoveries. A manual posting for the target is a conflict. A zero close advances the schedule without a master. Confirm the due date has exactly one active branch calendar entry and the correct year, including holidays.
- Confirm all 41a interest openings, deposit rules, office mappings and debtor ledger classifications. Only an active preliminary version for the scheduled date supplies sundry lines. Missing preliminary data produces no sundry entries. The balance comparison for carried keys must never become a source of requested amounts.

## Posting rehearsal before rollout

These checks do not execute the enabled branch writer. On an authorised disposable environment exercise the following cases inside the actual Day End flow.

1. Save two preliminary versions separated by deletion. Include a stopped debtor, a ₹500.37 request and a receipt after calculation. Reconcile the final request to the active version, its linked member transaction and unchanged debtor balance. Verify the retired master, details and office statuses together.
2. Compare a fully accrued EMI, a partial collection, a new issue, a closed loan, an RD with unpaid instalments and a deposit with an existing penalty. Reconcile principal, contractual periods, gross, exclusions and salary. Confirm ordinary and penal interest are not booked twice.
3. Test no preliminary, no eligible lines and all stopped separately. Include one prior office with an unsaved nil recovery. Confirm conflicts stop the close without advancing the schedule.
4. Exercise the last working day of March with a holiday on 1 April and a separate 5 April due date. Check the closing schedule, year ownership, four projected days for the later date and zero new vouchers.
5. Force a failure after retiring a preliminary and another after saving account rows. Compare all demand versions, statuses, coverage, account rows, voucher numbering, summary and calendar to their starting state after rollback. Retry under concurrent writers.
