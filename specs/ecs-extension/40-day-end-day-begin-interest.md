# 40 — When does ECS calculate interest?

**Use Day End for the month-end calculation.** Day Begin opens the branch's next working date.
There is no need to open December to include 30 November. At Day End on **30-11-2026**, a
day-based calculation with **01-12-2026** as its cutoff includes all 30 days of November.
The branch business date stays **30-11-2026**.

ECS already uses this approach for a loan demand due on 1 December. Fixed deposits (FDs)
and recurring deposits (RDs) have their own payment rules. A general month-end provision
for FD and RD interest is still a proposal.

## Why the same start date can give 29 or 30 days

The ECS loan calculator counts the start date and stops on the calendar day **before**
the cutoff. The day count is the cutoff date minus the start date. Assume interest starts
on 01-11-2026, with no intervening payment, rate change or earlier stop date.

| Calculation | Cutoff passed to the calculator | Days covered, inclusive | Days |
|---|---|---|---:|
| Loan receipt on 30 November | 30-11-2026 | 01-11-2026 to 29-11-2026 | 29 |
| Day End on 30 November, loan demand due 1 December | 01-12-2026 | 01-11-2026 to 30-11-2026 | 30 |
| Loan receipt on 1 December, if November interest is still uncalculated | 01-12-2026 | 01-11-2026 to 30-11-2026 | 30 |

For a loan charging interest on outstanding principal, ₹36,500 at 10% per year on the ECS
365-day basis costs ₹10 a day. A receipt on 30 November gives **₹290**. If the balance
stays unchanged through 30 November, the demand due 1 December gives **₹300**.

**What if the member pays on 30 November?** Suppose the receipt settles ₹290 interest and
half the principal. The remaining ₹18,250 attracts only **₹5** for 30 November. The demand
due 1 December adds that ₹5. If the member repays the entire principal on 30 November,
the outstanding balance for that day is zero. Adding one day to every receipt would overcharge
the member.

## What the application does today

| Process | When and how interest is calculated |
|---|---|
| **Day Begin** | Opens the next unprocessed working day for the branch, or returns the day already open. It runs no interest calculation. |
| **ECS monthly loan demand** | On the last business day of the month, Day End step 7 can calculate and save next month's demand. Loan interest and applicable penal interest run through the day before the **actual demand due date**, subject to any earlier stop. The Demand Calculation page can also calculate it. |
| **Loan receipt** | Calculates fresh interest up to the day before the receipt's business date. Checker approval rechecks the figures. For a loan against an RD, the cutoff is capped at the loan's last due date. |
| **Fixed deposit** | Day End step 5 uses the closing business date to calculate interest for selected deposits, following payout frequency and maturity rules. It records a deposit transaction without a payment voucher. The FD payment, refund and renewal screens also calculate the amount payable for the transaction date. |
| **Recurring deposit** | Day End step 6 is empty. ECS calculates the maturity amount at opening and the interest payable at refund, with a recheck at approval. A fully paid, matured RD uses the contracted maturity amount less receipts. Early or short-paid refunds use eligible instalments and the applicable rate. Monthly RD demand covers instalments and any late-payment penalty. |

### How to check the November loan demand

1. In **ECS Demand Calculation**, check that the due date is **01-12-2026**. ECS follows the
   existing demand schedule. For example, a demand due 02-12-2026 would also include
   01-12-2026. That would cover 31 days from 01-11-2026.
2. Check the demand status after Day End. An existing demand, an unposted previous demand
   or incomplete salary recovery for a previous demand can prevent a new calculation.
3. A saved calculation still requires **Post to ledgers**. Posting rechecks the figures and
   dates the loan demand entry 01-12-2026. For that entry, `IntCalc_Date = 01-12-2026`
   means interest has been covered through **30-11-2026**. The next period starts on
   **01-12-2026**, so November is counted once. Saving the demand at Day End creates
   no November interest voucher in the general ledger.

### What to check for deposits

The current FD selection matches the **day of the month of the value date** and requires
`TDScheme_Id < 11001400`. It can miss a holiday or a shorter month and excludes larger
scheme IDs. It can also select a non-FD scheme below that limit. A successful Day End alone
does not confirm that every deposit's interest has been calculated.

## Recommendation for month-end and year-end

Keep three dates separate when implementing the [proposed deposit provision](36-deposit-interest-calculation.md).
A provision records interest earned by the depositor but still unpaid.

| Purpose | November example | Rule |
|---|---|---|
| Close the books | 30-11-2026, assuming it is a working day | Run at the branch's last business Day End after that day's transactions. Keep the provision in the closing financial year. |
| Count daily interest through calendar month-end | 01-12-2026 | Use the first calendar day of the next month as the exclusive cutoff for day-based accrual, respecting maturity and closure limits. |
| Decide what is payable | Actual FD due date or RD refund date | Apply the scheme's terms. An FD payment due on 01-12-2026 stays due on that date even if November's earnings are included in the provision. |

If 1 December is a holiday and the branch reopens on 2 December, the November cutoff remains
**1 December**. Using 2 December would include one day of December. Likewise, to cover
31 March use **1 April** as the day-count cutoff while closing March.

The [deposit draft, §§5–7](36-deposit-interest-calculation.md) currently uses the process date
for both amounts due and the provision. Before implementation, separate the day-count cutoff
from the due-date check and review the worked examples. Keep completed-month, instalment and
maturity rules intact. **Do not advance the branch date or add one day to every calculation.**

## References

- [Day End steps 5–7](../../Infin8.Coapp.BusinessLogic/Concrete/CalendarHandler.cs) and
  [Day Begin](../../Infin8.Coapp.Repository/Concrete/CalendarRepository.cs).
- [Loan day count](../../Infin8.Coapp.BusinessLogic/Concrete/EcsInterestCalculator.cs),
  [loan receipt §6](11-ecs-loan-recovey-component.md) and [loan against RD](18-rd-loan-receipt.md).
- [Demand calculation and posting](../../Infin8.Coapp.BusinessLogic/Concrete/EcsDemandHandler.cs),
  [demand interest rules](../../Infin8.Coapp.BusinessLogic/Concrete/EcsDemandCalculator.cs) and
  [demand decisions §§14–15](12-ecs-demand-calculation.md).
- [FD selection](../../Infin8.Coapp.Repository/Concrete/TermDepositTrnRepository.cs),
  [FD payable calculation](../../Infin8.Coapp.BusinessLogic/Concrete/TermDepositTrnHandler.cs),
  [RD opening](15-rd-new-account.md) and [RD refund §18](16-rd-refund.md).
