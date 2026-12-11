# Reference master

The existing `/refer-data` page completes the TSIS `frmReferMaster` / `frmReferMasterCreate`
workflow over `refer_data`. It is available to Admin, with the branch taken from authenticated
claims on both reads and writes. Apply `01-reference-master.sql` to point existing `menu_forms`
row `11005014` (Master Data Setup) to it; the existing menu hierarchy and label are preserved.

Types: 1 Community, 2 Designation, 3 Pay Office, 4 Caste, 5 Occupation, 6 Religion,
7 SRO, 8 Revenue Village, 9 Farmer Type, 12 Jewel Ornament Names. The shared catalogue is
`Utility/ReferenceTypes.cs`. Type 12 is not type 10.

The list filters by type, name/type/notes search and active/deleted status. View is read-only;
modify preserves the type; delete is confirmed and sets `ReferDelete`, retaining history.
Name is required and limited to the actual database width of 50 characters; notes to 255.
Active names are unique within branch/type, ignoring case and surrounding whitespace.
Recovery Through Office maps to `ReferFactoryRecovery` for type 3 only (as in the main TSIS
form and ECS onboarding spec 37, S3). The secondary TSIS create form's type-12 check was a bug.

Deletion refuses references used by non-deleted members (community, designation, office, caste,
occupation, religion, present/permanent area), non-deleted loans (SRO), active demand status
(pay office), or non-deleted jewel ornaments (stored by name). Farmer Type has no corresponding
reference-id field in the current ECS model. Queries are explicitly scoped by branch.

Add/modify/delete run in a unit-of-work transaction. A short table write lock protects the
MAX+1 global primary-key allocation and duplicate checks. No schema changes or book postings
are involved. Deleted references are excluded from the existing dropdown endpoint.

## Local verification (11 December 2026)

- Baseline build: passed, 201 existing warnings, zero errors. Updated solution build:
  passed, zero errors; no warnings in changed reference-master files.
- Isolated `Infin8.Coapp.UI` host on port 5259 against `ecs_test`, branch 11005:
  HTTP checks passed for all ten create/modify/soft-delete flows, immutable types,
  required/length validation, concurrent duplicates, case/whitespace duplicates,
  anonymous access, cross-branch reads/writes, in-use office deletion, authenticated
  page rendering and the menu target. All eleven synthetic rows were removed.
- Branch 1429 in `ecs_test` is onboarding-incomplete and was correctly refused by the
  existing onboarding gate. The checks used branch 11005 without changing that flag.
- Navigation SQL applied to local `ECS` and `ecs_test`; each updated one existing row.
- Browser interaction was not verified: the isolated browser session required sign-in.
  The owner's running development host displayed a hot-reload restart requirement after
  model validation attributes changed; restart that host and reload to load the new build.
