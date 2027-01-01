# 46 — Day Begin Process

**Status:** accepted, 24-12-2026, with all six recommendations in section 7. Developed 24-12-2026; section 8 lists what was built differently and how to deploy it.

This document comes from reading the code and from a read-only check of the local `ECS` database. The screens were not run.

## Summary

**The proposal is right: after Day End, nobody should be able to transact until Day Begin is done.** The system does not enforce this today.
When no day is open, login quietly uses the next working day in the calendar and shows the full menu.

| | Today | Proposed |
| --- | --- | --- |
| Login after Day End | Dashboard and full menu, with the next working date | Admin sees only Day Begin. Others see "Day not yet begun" |
| Posting before Day Begin | Accepted by many transactions, refused by a few | Refused by the server for every transaction |
| Day Begin | Optional until something refuses | The only way to open the menu |
| Other users still signed in at Day End | Can keep working | Stopped at their next action |

---

## 1. Why Day Begin is needed

A cooperative society works on a **business date**, which is not always the computer's date. Every voucher, receipt, interest
calculation and report uses it. Day Begin is the Admin's formal act of opening that date. It gives four things:

1. **The correct date.** The Admin sees and confirms the date before any money is recorded. Holidays are skipped.
2. **Protection of the closed day.** Day End fixes the closing balances. A gap between Day End and Day Begin makes it clear which day a
   transaction belongs to.
3. **Control.** The society decides when work starts. A Maker cannot start tomorrow's transactions after today's close.
4. **A clean Day End.** Day End closes a day that was opened. In ECS it refuses a day that was never begun.

Day Begin does **not** calculate interest or demand. Day End does that (specs [40](40-day-end-day-begin-interest.md) and
[41a](41a-day-end-interest-and-demand-technical.md)).

---

## 2. What happens today

Each date in `business_day` has one status:

| Status | Meaning |
| --- | --- |
| `N` | Not processed: a working day not yet begun |
| `B` | Begun: the open day |
| `E` | Ended: closed |
| `H` | Holiday |

### 2.1 Why the system lets the user transact

1. Day End changes the day from `B` to `E`. No day is open now.
2. The Day End page goes to `/login`. It does not actually log out: the session cookies are not cleared.
3. At login, `GetDayBeginInfo` looks for the `B` day. **If there is none, it takes the first `N` day** and puts that date in the
   session ([FinYearMasterRepository.cs:51](../../Infin8.Coapp.Repository/Concrete/FinYearMasterRepository.cs)).
4. The status (`N`) is also read, but it is lost before it reaches the pages. No page can tell "open" from "not begun".
5. The login page goes to the dashboard, and the menu is filtered by role only.

So a day that was never begun looks exactly like an open day. This is the cause of the problem.

### 2.2 Transactions do not follow one rule

| Rule used | Where | Before Day Begin |
| --- | --- | --- |
| Needs a `B` day | FD payment, refund and renewal; RD refund; member cancellation approval; ECS demand; recovery appropriation; ECS Day End | Refused |
| Accepts `B`, else the first `N` | Loan disbursement; loan receipt; RD receipt; RD new account; loan on RD and its receipt | **Accepted** |
| No check of the day | Other Member Transaction lines, and Account Transactions | **Accepted** |

The common save and approve step does have a strict check (`LockWriterAsync` in
[EcsDayEndRepository.cs:99](../../Infin8.Coapp.Repository/Concrete/EcsDayEndRepository.cs)). It applies only to branches enabled for daily
interest (spec 41a). No branch in the local database is enabled, so the check is skipped.

### 2.3 It has already happened in the local database

| Branch | Last closed day | Open day (`B`) | Next day (`N`) | Vouchers dated on that next day |
| --- | --- | --- | --- | --- |
| 11005 | 22-10-2026 | **none** | 23-10-2026 | **4** |
| 1429 | 30-11-2026 | 01-12-2026 | 02-12-2026 | – |

Branch 11005 has 4 vouchers dated 23-10-2026, although that day was never begun. It also has 2 vouchers dated 30-10-2026, later than the
next working day. Check these separately.

### 2.4 Other effects

- **The problem shows up late.** An ECS user can work all day, and only Day End says "No day is open … Run Day Begin".
- **PCARDB can skip Day Begin completely.** Its Day End changes the date to `E` without checking that it was `B`.
- **Other computers stay signed in.** After Day End, a Maker elsewhere still holds the closed date. Transactions with no day check can
  still be saved to it.
- **No record of who began the day.** `business_day.usr_id` is the user who created the calendar.

---

## 3. Proposed process

```text
Day End succeeds
   │   day: B → E, everyone in the branch is stopped
   ▼
Real logout → Login
   │
   ├─ Is a day open (B)? ── Yes ─► Dashboard + menu ─► Transactions
   │
   └─ No
       ├─ Admin ─────────► Day Begin page only (no menu)
       │                      confirm the date → day: N → B
       │                      ▼
       │                   Dashboard + menu ─► Transactions
       │
       └─ Maker/Checker ─► "Day not yet begun" page (no menu)
                              Check again → opens once the Admin has begun the day
```

### 3.1 Steps

1. **Day End** closes the day, shows its result, and logs the user out by clearing the session.
2. **Login** checks the user name and password as now, then reads the branch's day status **live** from the database.
3. **Day open:** go to the dashboard with the full menu. Nothing changes for the user.
4. **Day not open, Admin:** go to Day Begin, with no menu. The page shows:
   - last closed day, for example *Thursday, 22-10-2026*
   - day to begin, for example *Friday, 23-10-2026*
   - holidays skipped in between
   - financial year
   - a warning if the date differs from today's date. It is a warning only, because a society may be catching up on old days.
5. **The Admin clicks "Begin day"** and confirms. The day becomes `B`, the session takes that date, and the menu opens. No second login is
   needed.
6. **Day not open, Maker or Checker:** show "The business day has not begun. Ask your Admin to run Day Begin", with **Check again** and
   **Logout**.
7. **During the day**, other users log in normally. Day Begin is done once per branch per day, not once per user.

### 3.2 Day states

| State | Condition | What users can do |
| --- | --- | --- |
| Open | Exactly one `B` day | Everything their role allows |
| Closed | No `B` day, and a next `N` day exists | Admin: Day Begin. Others: wait |
| No calendar | No `B` day and no `N` day left | Admin: create the financial year and calendar. Others: wait |
| Error | More than one `B` day | Nobody transacts. Show a message to contact support |

### 3.3 What stays available while the day is closed

| Available | Reason |
| --- | --- |
| Login, logout, change password, help, support tickets | Always needed |
| Day Begin (Admin) | Opens the day |
| Day End result (Admin) | To view the result just produced |
| Create New Financial Year, Calendar (Admin) | See 3.4 |
| Onboarding pages | A society being onboarded has its own gate (spec [37](37-onboarding.md)), which comes first |
| Reports, read-only | Day book and trial balance are often printed after Day End (D2) |

Everything else is blocked, including typing a page address directly.

### 3.4 Year end: 31 March

This case needs care, because a simple block would lock the society out:

- *Create New Financial Year* works only when **no day is open**, so it must run **after** the 31 March Day End.
- If no 1 April row exists at that point, **login itself fails** today, because there is no `B` or `N` day to find.

So login must succeed in the "No calendar" state and take the Admin to *Create New Financial Year*. After that, Day Begin opens the first
working day of April.

---

## 4. Rules

| # | Rule |
| --- | --- |
| R1 | A branch has at most one open day |
| R2 | Only a `B` day accepts transactions. An `N` day is never treated as open |
| R3 | The server enforces R2 for every save, submit and approval. Hiding the menu is not enough |
| R4 | The transaction date must equal the open day. A session with another date must sign in again |
| R5 | Day Begin opens the earliest `N` date after the last closed day. The user cannot choose another date |
| R6 | Day Begin is refused while a day is open. If two Admins click together, the day opens once and both see the same result |
| R7 | Day End closes only a `B` day |
| R8 | Day Begin and Day End record the user and the time |
| R9 | All checks are per branch. One branch's day never affects another |

---

## 5. How to build it (for the developer)

Two layers are needed. The **gate** stops screens and requests. The **posting check** protects the books if a request passes the gate just
as Day End runs.

| # | Change | Where |
| --- | --- | --- |
| 1 | One method that returns the branch's state, open date and next date. Every other check uses it | `CalendarRepository` / `CalendarHandler` |
| 2 | Login succeeds in the "Closed" and "No calendar" states and returns the state | `GetDayBeginInfo`, `JwtAuthenticationHandler`, `AuthController.Login` |
| 3 | `api/Auth/me` returns the live state, not the token's | `AuthController.Me`, `UserInfoDto`, `CookieAuthStateProvider` |
| 4 | Server gate after the onboarding gate, with the allow-list in 3.3. Pages redirect; API calls get a clear message | `Program.cs` |
| 5 | The gate also compares the session's date with the open day. On a difference, send the user to login. A silent token refresh is not enough, because an open page keeps the old date | `Program.cs` |
| 6 | Login goes to Day Begin or the waiting page, and the menu is hidden, as onboarding already does | `Login.razor`, `MainLayout.razor` |
| 7 | Day Begin page as in 3.1. After success, reissue the session and reload the dashboard | `DayBegin.razor` |
| 8 | Day Begin takes the branch lock and changes `N` to `B` in one step. It becomes a `POST`, since it changes data | `CalendarRepository.DayBeginProcess`, `BusinessDayController` |
| 9 | Apply the strict check in `LockWriterAsync` to every ECS branch, not only those with daily interest, and show its message to the user | `EcsDayEndRepository` |
| 10 | Replace "`B`, else the first `N`" with "`B` only" | `EcsLoanDisbursementRepository.GetOpenBusinessDayAsync`, `EcsShareCapitalSetupRepository.GetBusinessDateAsync` |
| 11 | Remove `UpdateDayBegin`. No page calls it, and on most branches it can set any date to `B` | `BusinessDayController` |
| 12 | Day End ends the session through `/logout` instead of only opening `/login` | `DayEndProcess.razor` |

**Database.** Only R8 needs a change. Use a small new table (branch, date, action, user, time) instead of new columns on `business_day`,
which every login reads. A missing column there would stop login on any database where the script had not been run.

**Going live.** A branch with no open day will see Day Begin at the first login. For branch 11005 in the local database, Day Begin opens
23-10-2026, the date its 4 vouchers already carry, so they need no correction.

---

## 6. Tests to accept the change

| # | Test | Expected result |
| --- | --- | --- |
| T1 | Day End, then login as Admin | Day Begin page, no menu |
| T2 | Same, login as Maker or Checker | "Day not yet begun", no menu |
| T3 | In T2, type `/member-transactions` in the address bar | Sent back to the waiting page |
| T4 | In T2, send a save request directly to the API | Refused, nothing saved |
| T5 | Admin begins the day | Menu opens with the new date, without a second login |
| T6 | Maker clicks *Check again* after T5 | Menu opens with the new date |
| T7 | Maker has a transaction page open while the Admin runs Day End | Save is refused with a clear message |
| T8 | Maker leaves that page open until the next Day Begin, then saves | Refused; must sign in again |
| T9 | Two Admins click *Begin day* together | One day opens; both see the same date |
| T10 | The next calendar days are holidays | The first working day is offered, and the skipped holidays are listed |
| T11 | Day End on 31 March with no next-year calendar | Admin can log in, create the year and begin the first working day of April |
| T12 | Branch 11005 is closed while 1429 is open | 1429 works normally |
| T13 | Login while a day is open | Same as today |
| T14 | A society that has not finished onboarding | Goes to onboarding, not Day Begin |
| T15 | Login to a PCARDB branch with no open day | Same as today |
| T16 | Open Reports while the day is closed | Reports open, dated to the last closed day. Nothing can be saved |

---

## 7. Decisions (accepted 24-12-2026)

| # | Question | Decision |
| --- | --- | --- |
| D1 | Who can run Day Begin? | **Admin only**, as today. If the Admin may be absent, create a second Admin user |
| D2 | Should reports be available while the day is closed? | **Yes, read-only**, through one "Reports" link. Day book and trial balance are often printed after Day End. Dates must default to the last closed day |
| D3 | Apply to PCARDB too? | **ECS first.** PCARDB is live, and its branches may be working without Day Begin. Extend after checking them |
| D4 | Spec [39](39-member-cancellation.md) lets a Maker prepare a member cancellation before Day Begin. Keep it? | **No.** Prepare it after Day Begin, so there is one rule for everything |
| D5 | What if the next working day turns out to be an unplanned holiday? | Let the Admin mark it as a holiday, with a reason, on the Day Begin page. I found no screen for this today. **Later change** |
| D6 | Can a day begun by mistake be reversed? | **Not in this change.** Run Day End for that day with no transactions |

Build sections 3 to 5 for ECS societies. D5 (unplanned holiday) and PCARDB (D3) are later changes.

---

## 8. As built (24-12-2026)

### 8.1 Where it is

| Part | File |
| --- | --- |
| Day state, Day Begin, log | `CalendarRepository.GetDayStateAsync`, `DayBeginProcess`, `LogDayAsync`; `Dto/BusinessDayState.cs` |
| Server gate and its allow-lists | `Infin8.Coapp.UI/Authentication/BusinessDayGate.cs`, called in `Program.cs` after the onboarding gate |
| Posting check | `EcsDayEndRepository.LockWriterAsync` / `LockStagingAsync`; the message is a `BusinessDayException` |
| Screens | `DayBegin.razor`, `DayClosed.razor` (`/day-closed`), `ClosedDayReports.razor` |
| Endpoints | `GET api/BusinessDay/state`, `POST api/BusinessDay/day-begin` (Admin) |
| Table | `business_day_log`, from `46-day-begin-process.sql` |

### 8.2 Departures from sections 3 to 5

1. **The session of a closed branch is dated on the last closed day**, with that day's financial year. Reports then default to the right date,
   and the Admin can sign in after 31 March before the next year exists. No posting can use that date, because the day is not open.
2. **The state is not in `api/Auth/me` or the login reply.** The server reads it live on every request and redirects. Login still opens `/`,
   and the gate sends the user to the right page.
3. **An open page is told by a response header.** A refused API call returns 409 with `X-Business-Day-Redirect`; the browser then opens that
   page. If the day has moved on, that is the login page with a message.
4. **A silent token refresh does not move to a new date.** Only Day Begin and *Check again* do, because they reload the application.
5. **Stale lines.** A line staged on an earlier day cannot be approved, but it can be deleted or rejected on any open day. Branches with
   daily interest keep their stricter rule.
6. **Two open days** stop everyone, the Admin included, until support corrects the calendar.
7. **Cancellation drafting before Day Begin is removed** (D4). This replaces the rule in spec 39.
8. **Create New Financial Year** had to be corrected for T11: the page and the server each added a year, so it would have created the year
   after next. The page now sends the year being followed. The endpoint is now Admin only and limited to the user's own branch. PCARDB uses
   the same page.

### 8.3 Limits

- Screens that post directly without a staging line (dividend, payroll, jewel loan and similar) are protected by the gate, not by the posting check.
  A request that passes the gate just as Day End runs is not caught there.
- Other societies keep today's behaviour: Day Begin stays optional for them.

### 8.4 Deploying

1. Run `46-day-begin-process.sql` on each database. Without it the code works, but Day Begin and Day End are not logged.
2. Deploy the code. Tell each ECS society that its Admin must run Day Begin before others can work.

### 8.5 Checks

`46-day-begin-checks.cs` runs T1 to T16 over HTTP against a disposable `*_test` copy; its header has the commands. The specs 43 and 45 checks were also run.
