# Collection priorities

The Admin page `/collection-priority` ports the list and creation behavior of TSIS
`frmMemberCollectionPriorityCreate`. The requested `mea_collection_priority` table is named
`mem_collection_priority` in the actual PostgreSQL schema and existing ECS recovery code.
No table or column change is required. Apply `38-collection-priority.sql` to connect the existing
`menu_sub.submenu_id = 11005075` placeholder to this route.

The list shows active priorities of the authenticated branch in priority order. Search matches names,
head codes/descriptions, priority numbers, scheme/deposit IDs and ledgers; a type filter narrows the list.

Add New Priority offers active branch products and mapped ledgers:

- Loan scheme: LPI, LI, LP and LP1, using its penal, interest and principal ledgers.
- Deposit: DPI when a penal ledger is mapped, then D, using the selected deposit's own mappings.
- RD: the general RD mapping, falling back to active RD scheme ledgers when that mapping is absent.
- Due to: all ledgers (branch zero ID), or one mapped type-1 suspense ledger.
- Due by / excess recovery: one mapped type-2 suspense ledger (DBY).
- Advance loan collection: LPA.

The creation dialog previews all rows and accepts an insertion position. Existing rows at or after
that position shift down atomically; IDs and other existing fields remain unchanged. By default new
heads are inserted before DBY, which consumes every remaining rupee. DBY itself must be appended.
Duplicate schemes, deposits, global heads, overlapping all/specific DTO heads and multiple DBY heads
are refused on the server. Concurrent saves use a branch advisory transaction lock, branch MAX+1 IDs
and a list-version check. The controller derives branch/user from claims and requires Admin and ECS.
This is configuration only; saving does not post transactions or vouchers.

## Differences from TSIS

- Principal uses LP, the code understood by ECS recovery; TSIS's create form writes P.
- Deposit IDs are not fixed to 1/2/3; mappings belong to the selected branch deposit.
- No CTC-specific ReferId exists in the migrated ECS table.
- Legacy DBD, SCD and RDI rows remain visible. Creation of those heads is not offered: ECS recovery
  currently has no DBD/SCD appropriator and its RD head already handles penal before instalments.
- This change adds listing/search/creation, as requested. It does not replace the entire priority
  configuration, delete priorities, or provide TSIS's move-up/move-down editor.

## Verification

Baseline and final solution builds must pass. Run database checks with connection-local temporary
priority tables, covering multi-row additions, ordering, duplicates, stale versions, branch isolation
and ledger mappings. No persistent priority data should be modified during verification.

Verification on 11 December 2026: the baseline and final solution builds passed with zero errors;
32 PostgreSQL integration assertions passed using temporary priority tables, and 11 component
assertions passed for listing, search, filtering, insertion preview and save feedback (mock HTTP writes).
The navigation SQL was applied to the local ECS database and the route read back successfully.
Priority counts remained 20 for branch 11005 and 33 for branch 1429. No signed-in browser flow was verified;
the browser policy blocked the local-file visual preview.
