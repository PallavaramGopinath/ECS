# Locker master

`/locker-master` (`Pages/Lockers/LockerMaster.razor`) maintains the branch's lockers (`lockers`) and locker sizes
(`locker_size_master`). It is available to Admin. The branch and user come from the authenticated claims on every
read and write; a branch code in a request body is ignored. Apply `01-locker-master.sql` to point the existing
`menu_forms` row `11005015` (Administration › Masters) at it. In `ECS` the row already pointed there; in `ecs_test`
it was the "Refer Area" placeholder.

API: `api/lockermaster/Data` (GET), `AddLocker`, `EditLocker` (POST), `DeleteLocker/{id}` (DELETE), `AddSize`,
`EditSize` (POST). Every write returns the refreshed page data (lockers, sizes, statuses).

## Statuses

`locker_status_master` has no `brcode`: it is shared by every branch, so the page only reads it. The code depends
on two literals (`Utility/LockerStatuses.cs`):

- `Vacant`: the allotment screen offers only these lockers.
- `Allotted`: set when an acc 55 (Locker Allotment) staging line is approved.

`Allotted` is never chosen by hand. Approving a Locker Closure (acc 57) sets the locker back to `Vacant`
(`02-locker-closure.md`); before that existed, nothing did. So the seeded lockers 101–103 of branch 11005 are
"Allotted" with no `locker_allotments` row. The page flags such a locker as *Marked Allotted, no active allotment*, and the Admin may set
it to another status.

## Lockers

- **In use** = an `Active` `locker_allotments` row, or a pending (`I`/`M` on detail and master) acc 55 staging line.
  The pending line is found by reading `LockerId` from its `Related_Account_Data` JSON. A locker in use cannot be
  modified or deleted, because a new size would change the rent charged on the allotment.
- **Create.** Number is required, trimmed, at most 10 characters, and unique in the branch, ignoring case. The
  database's unique key (`locker_number`, `brcode`) is case-sensitive, so the page checks too. Size must be an active
  size of the branch. Status defaults to Vacant; any active status except Allotted may be chosen.
  With no active size, **Add New Locker** stays enabled. It opens Add New Size first; once that size is saved,
  the Add New Locker dialog opens with it selected.
- **Modify.** Number, size and status. An inactive size or a stale Allotted status may be kept, but not chosen anew.
- **Delete** is a hard delete, because `lockers` has no soft-delete column. It is allowed only for a locker with no
  `locker_allotments` row of any status and no pending acc 55 line. Otherwise the message says to mark it Under
  Maintenance.

## Sizes

- Name is required (≤ 50) and unique among the branch's active sizes, ignoring case. Code ≤ 20 (blank stores null).
- Deposit and annual rent run from 0 to 999999999. Interest runs from 0 to 100 (% p.a.). Display order 0 means the
  next one after the highest.
- No delete: clearing **Active** retires a size. Its lockers keep it, but it cannot be chosen for another locker.
- A size's `rent_amount` is read **live** by rent receipts of lockers already allotted (`LockerRentAdjustmentsRepository`).
  Deposit and interest are copied into the allotment when it is staged, so they affect new allotments only. The
  dialog says so.

## Ids and concurrency

Ids follow the seeded data: `brCode` + a 7-digit running number per branch (`110050000001`, `14290000001`). This is
MAX + 1 over the ids inside the branch's number range, whichever branch the row is tagged with, seeded at `brCode0000000` (`Repository/Concrete/BranchSequence.cs`). It refuses:

- a non-numeric branch code;
- a running number past 9999999, or past `numeric(12)`.

A branch's row numbered outside its range is ignored, and an id in the range used by another branch is skipped.

Each write is one unit-of-work transaction. It takes `LOCK TABLE lockers` (or `locker_size_master`) `IN SHARE ROW
EXCLUSIVE MODE` before the checks, the id and the save, as Reference Master does.

## Not changed

- `GetAvailableLockerList` (allotment) still lists a Vacant locker that already has a pending allotment.
- Closure still does not free a locker.
- The 11005 size row "Under Maintenance" is a status entered as a size; the Admin can deactivate it on the Sizes tab.

## Local verification (13 December 2026)

- **Build.** The baseline and the change both have zero errors and 223 warnings; none of the warnings are in the
  changed files.
- **Host.** A separate host ran on port 5291 against `ecs_test`, signed in as an Admin of branch 1429. Its
  onboarding gate was lifted for the test and then restored.
  - Anonymous API calls return 401, and the page redirects to `/login`.
  - The menu link resolves to `locker-master`.
- **Checked in the browser:**
  - Add a size: id `14290000001`, display order 1.
  - Add a locker: number trimmed, size details shown.
  - The empty form shows its validation messages.
  - Modify number, size and status.
  - Deactivate a size; its locker keeps it.
  - Set a stale Allotted locker to Vacant, then delete it.
  - The View dialog of an allotted locker is read-only.
  - Search and the status filter.
- **Checked through the API:**
  - Duplicate size names and locker numbers are refused, ignoring case, including three concurrent identical adds;
    concurrent different adds got sequential ids.
  - Range and length limits are enforced.
  - A size of another branch, an inactive size, Allotted, or an unknown status is refused.
  - A locker of another branch returns 404, and a `brCode` in the body is ignored.
  - Modify and delete are refused for an `Active` allotment and a pending acc 55 line. Delete is also refused for a
    closed allotment, which can still be modified.
- **Cleanup.** All synthetic rows (sizes, lockers, allotments, staging) were removed. `01-locker-master.sql` was
  applied to `ecs_test` and is already true in `ECS`.
- **Not checked:** a non-Admin user (403), and a real allotment approval against the page.
