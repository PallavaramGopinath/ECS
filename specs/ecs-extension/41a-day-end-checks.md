# Phase 6 Day End verification

Run `dotnet build Infin8.Coapp.sln` and `dotnet run --file specs/ecs-extension/41a-day-end-checks.cs`. Append `-- --ecs-test` to the latter with local PostgreSQL credentials in the environment for the pre-activation checks. The database checks use read-only transactions, expect both branches to remain disabled, and use unique test identifiers for the transaction lock exercise.

## Close protocol

The Admin preview at `GET api/BusinessDay/day-end/preview` uses the authenticated session. A managed preview contains a five-minute single-use confirmation scoped to the current application instance. Route preview and Continue to the same instance. On expiry, application restart, changed facts or failure, request a fresh preview. Continue uses the existing `POST api/BusinessDay/day-end` route. On a lost response, repeat preview or use `GET api/BusinessDay/day-end/result/yyyy-MM-dd` for the authenticated branch. Only the persisted summary supplies a completed result. The recovery snapshot and member details remain server-side.

## Remaining enabled-branch acceptance

Use a separately authorised isolated fixture for these checks. No cutover is part of this test file.

- T20–T21. Submit two confirmed closes simultaneously. Drop the first response after commit. Compare both results with the lookup, including original operator, completion time, totals and IDs. Check one close, one calendar transition and one set of account postings. Repeat against a waiting Checker, draft, stop and cancellation.
- T22–T23. Hold a draft, a submitted payment and a mismatched detail. Confirm all blockers and unchanged balances. Inject failures after each flush and after the calendar update before commit. Compare account rows, coverage, allocations, annual schedule, demand, office flags, history, balances and calendar to the original snapshot. Retry with a new preview.
- T24. Exercise the authenticated page for an ordinary day, month-end with and without a preliminary demand, and March with a holiday. Verify Cancel focus, Escape and dismissal send no POST. Check the completion totals and return to login.
- T27–T30. Confirm module-specific pending statuses with the branch, cross-branch isolation and unchanged legacy behaviour. Measure full close duration, query plans and lock wait with representative data. Reconcile annual loan and deposit totals before rollout.
