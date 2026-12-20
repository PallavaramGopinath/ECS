# ECS deposit interest test results

The setup script committed to local `ecs_test` only. The database identity was checked before execution. There was one menu link, no contracts marked for review, no saved schedules and no Maker grants after setup. The TVS recovery mapping changed from zero to existing ledger `14290000058`.

The checks used an isolated schema inside `ecs_test`, synthetic deposits and temporary logins. Neither shared branch had an open day. Browser checks used Chrome and the actual Blazor host. Test sessions signed in via the application login API. The tests below distinguish browser actions from handler checks. A pass at handler level does not certify every UI path.

## Findings and retests

- The RD refund preview and approval read the next unprocessed date. Both now use the branch's open day. The 30 May test returned ₹390 and the posting builder produced one calculation and one corresponding payment.
- The unauthorised Maker initially saw a menu link while the API denied access. The menu now checks the same normalised route it renders. Retesting confirmed the link was hidden and the API returned HTTP 403.
- The empty test ledger balance list returned HTTP 404 as designed by the controller. The Day End screen still submitted successfully. No production balances were tested.
- The post-fix solution build completed with zero errors and 16 warnings. The build still reports package advisories.

## Scenario results

| Spec §16 | Result | Evidence |
|---|---|---|
| 1 | Pass | The 2 March catch-up recorded ₹600 applied on 28 February and linked the run. |
| 2 | Pass | No additional memo, calendar or schedule on a day with no dues. |
| 3 | Pass | Five ₹600 rows in one run on 30 June. |
| 4 | Pass | 10 April preview returned ₹1,200 and zero fresh interest. Maker API submission and Checker UI approval succeeded. |
| 5 | Pass | The pending FD disappeared from the eligible list. A duplicate API submission was rejected. |
| 6 | Pass | Changing prior payment after quoting led to a rejection naming QA-A. |
| 7 | Pass | Browser Day End saved ₹1,220 + ₹1,503 + ₹455 = ₹3,178. Recorded dues were ₹1,200. No close voucher. |
| 8 | Pass | Browser April closes left one schedule and one payment voucher. 30 April added only ₹600. |
| 9 | Handler pass | RD refund preview and approval calculation returned ₹390. The test saved the deposit movement and closed the account within a rolled-back transaction. March was unchanged. The complete RD browser posting was not verified. |
| 10 | Pass | Missing interest mapping blocked March with the account and field. Correction and retry succeeded. |
| 11 | Pass | Missing principal mapping warned on an ordinary day, blocked settlement and blocked April month-end. |
| 12 | Partial | Simulated bank types 1 and 2 were denied by the ECS access service. Browser Day End completed without an extra schedule or voucher. No reference comparison using actual PCARDB or housing portfolios. |
| 13 | Pass | Original March figures remained unchanged after April settlement. Admin and Checker reopened them and downloaded PDF and Excel. |
| 14 | Pass | Maturity recorded ₹8,583 once. Refund quote added zero new interest. |
| 15 | Pass | All 31 March days earned ₹310 with 1 April a holiday. |
| 16 | Pass | November produced no run. 1 December recorded ₹600. |
| 17 | Pass | No February accrual or schedule on 27 February. |
| 18 | Pass | 30 March close included 31 March earnings. 2 April recorded the original 31 March due date. |
| 19 | Pass | Eleven instalments yielded ₹385. An April receipt did not alter the result. |
| 20 | Pass | 1 April maturity earned ₹7,200 without early recognition. A closed deposit was excluded. |
| 21 | Pass | Forced schedule failure and rollback left the day open. Retry and duplicate attempt left one schedule, one run and two dues. |
| 22 | Pass | No February schedule. March included 60 days and ₹600. |
| 23 | Pass | RD-only March saved one schedule without a run, new transaction or voucher. |
| 24 | Pass | Cash Certificate history retained ₹8,583 after maturity without another calculation. |
| 25 | Pass | ₹3,000 recovery reduced cash to ₹97,000. Missing mapping blocked the posting. |
| 26 | Pass | Unreconciled history blocked processing. Reconciled calculation produced ₹316 and the following period ₹600. |
| 27 | Pass | Legacy and new 18-month monthly methods returned ₹12,596 and ₹12,705 respectively. |
| 28 | Pass | Admin and Checker downloaded both formats. Granted Maker could only view. Ungranted Maker had no link or API access. Printable voucher preview was tested without sending a print job. |
| 29 | Pass | Checker approved one ₹1,200 payment. Voucher preview opened automatically, showed the deposit and amount, and the GL reconciliation matched. |
| 30 | Pass | Two schemes generated distinct ₹1,200 and ₹1,000 ledger splits. A foreign ledger and a foreign deposit were rejected. |

The final additional click-through of the Maker entry forms was not run. The FD approval used the real staging endpoints followed by Checker approval in Chrome. The RD test used the application handlers. No PR, commit or push was made.

The temporary host was stopped and the isolated QA schema removed. Only the requested setup remains in the shared test database.
