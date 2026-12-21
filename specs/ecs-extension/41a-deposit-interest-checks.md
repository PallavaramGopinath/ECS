# 41a Phase 3 verification and opening inputs

Run `dotnet run --file specs/ecs-extension/41a-deposit-interest-checks.cs` from the repository root. Append `-- --ecs-test` for the local read-only comparisons with PGUSER, PGPASSWORD and PGPORT set outside source control. The database checks assume an empty 41a interest history with no active branches. They do not run Day End or post a payment.

## Opening reconciliation

Use one reviewed ordinary payable coverage stream per account under rule version `deposit-41a-v1`. Verify branch, account, member, scheme, opening dates, mappings and all legacy amounts before enrolment. Retain original verified rows. Link opening events only for unpaid portions with actual due dates. Reconcile opening due as of the opening date and count subsequent payments from that date. No scheme is enabled by these checks.

- For FD, CC and RD the anchor is the original value date. The posted target is lifetime net calculated interest including settled amounts. The contractual schedule governs release. A new verified term issue on the business day can start at zero. An older account requires reconciled coverage.
- For D use the member and deposit master ID together. Record the exact carry and already posted target for the current credit period. A new member deposit also requires a reviewed rule and coverage. Rates come from active, effective branch deposit ROI rows. Do not infer the rate from the contribution or welfare percentages.
- The following example illustrates the JSON shape only. It does not select a policy for either test branch.

```json
{
  "rule": {
    "Basis": "closing",
    "Days": 365,
    "Precision": 2,
    "Months": 6,
    "CreditAnchor": "2026-04-01",
    "QualifiesFrom": "2026-04-01",
    "StopExclusive": null,
    "Closure": "through_previous_day"
  }
}
```

Supported bases are opening or closing balance. Days can be 360, 365 or 366. Precision is 0 or 2 with midpoint rounding away from zero. Months must match the master's 1, 3, 6 or 12 month credit interval. CreditAnchor is a contractual boundary on or before the first uncovered day. QualifiesFrom is inclusive and StopExclusive excludes the stop date. Other scheme methods require implementation and review before use.

## Test boundaries

Member deposit comparisons apply an illustrative daily closing balance at 365 days and two decimals to actual effective rates and balances. They do not validate the choice of scheme terms. RD examples use verified receipts and the completed-month entitlement in spec 36. Daily checkpoints can carry zero. Early or short refunds use the existing refund calculator. The existing demand paths retain responsibility for monthly penalties.

Before rollout exercise transaction rollback, event guards, correction links, annual snapshots, stale Checker approvals and voucher preview/reprint in an authorised posting environment. The read-only checks cannot verify those writes.
