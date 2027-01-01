# ECS brochure (A5, 28 pages)

A print-ready product brochure for the ECS edition, built from plain HTML and CSS.

| File | What it is |
|---|---|
| `index.html` | All 28 pages, one `<section class="page">` each. Edit the text here. |
| `brochure.css` | Page size, safe area, colours (one accent per section), type. |
| `fonts/` | Plus Jakarta Sans, static TrueType (see `fonts/README.md`). |
| `img/shot-*.jpg` | Screenshots placed in the pages (JPEG q92, no chroma subsampling). |
| `img/src/shot-*.png` | The original 3× screenshots. |
| `img/logo-infin8.png` | The Infin8 Software logo on both covers, taken from the hand-edited `ECS-Brochure-A5 Final.pdf`. |
| `tools/export.mjs` | Prints the PDFs with headless Chrome and checks them. |
| `tools/pdf-boxes.mjs` | Sets the exact A5 page box (Chrome rounds it) and the trim/bleed boxes. |
| `tools/render-pages.swift` | Renders PDF pages to PNG for proofing (macOS). |
| `tools/capture.mjs` | Takes screenshots from a running copy of the app over the Chrome DevTools protocol. |
| `tools/to-jpeg.py` | Converts new screenshots in `img/src/` to `img/`. |
| `tools/anonymise.sql` | Makes the fictitious-data copy of the database used for screenshots. |

## Export

```bash
node docs/brochure/tools/export.mjs
```

This writes two files next to `index.html`:

- `ECS-Brochure-A5.pdf`: 148 × 210 mm, for proofing and office printing.
- `ECS-Brochure-A5-bleed.pdf`: 154 × 216 mm with 3 mm bleed and a TrimBox, for a commercial press.

The export stops with a list of failures if any check fails:

- a page is not the right size;
- anything sits within 8 mm of the trim (12 mm on the binding edge is the design margin);
- text overflows or is clipped;
- an image is under 300 dpi;
- a font did not load or is not embedded;
- the PDF does not have 28 pages (a stapled booklet needs a multiple of 4).

Any remaining `.ph` placeholder and the "confirm" marks are listed under "placeholders still to fill", but they do
not stop the export. The logo and contacts are filled in and all wording is confirmed, so none are listed now.

The PDFs are RGB. Ask the press to convert to CMYK, or convert with Acrobat or Ghostscript before sending.

## Proof

```bash
swift docs/brochure/tools/render-pages.swift docs/brochure/ECS-Brochure-A5.pdf /tmp/brochure-pages 150
```

## Editing

- **Placeholders.** Each is a `<div class="ph">` or `<span class="ph">` box. Replace it with the real content:
  - for the logo, an `<img>` of at least 300 dpi at its printed size;
  - otherwise, plain text.
- **Text that needs confirming.** Wording to confirm is wrapped in `<span class="confirm">`. Remove the span once it
  is agreed.
- **Accuracy.** Describe only features that exist in the code. Every bullet was checked against the code when it
  was written.
- **Page layout.**
  - A page's figures are in `<div class="figs">`.
  - `style="--w:80%"` on a `<figure>` sets its width.
  - When a page overflows, narrow a figure or shorten a bullet, then run the export again to confirm it passes.

## Screenshots

All data in the screenshots is fictitious:

- The shots were taken from `ecs_brochure`, a local copy of the ECS database made fictitious by
  `tools/anonymise.sql`: names, member, account and loan numbers, addresses, phones, IDs and the society names
  are all replaced.
- Every money figure on the page is multiplied by one random factor per screenshot, and table totals are
  recomputed.
- E-mail addresses (some user names are e-mails) are masked.
- A few shots keep the sample amounts as entered (`--keep-amounts`) so their sums stay right: the RD loan
  receipt, the voucher print (matched to the Checker Dashboard shot), the two Fixed Deposit shots, the four
  Jewel Loan and Locker shots (pages 17–20), where the weight × rate arithmetic must stay right, and the Savings
  Bank and Member Account Portfolio shots (pages 8, 9 and 26), whose figures are the sample entries listed below.
- The Society Dashboard shot (page 25) shows the society's own totals, so every rupee figure on it was scaled in the
  page by one random factor (not recorded) before the shot. The tool's own scaling misses figures such as
  "₹49.62 L" and whole-rupee amounts. Income on the surplus tile was then set so that income − expenditure =
  surplus. The charts are left out: their round axis labels cannot be scaled.
- Most shots come from the MODEL society (branch 1429). The Fixed Deposit shots (pages 6 and 15) come from DEMO
  (11005): FD screens fail in 1429 because its scheme ids overflow `DtoTermDepositCommon.Tdscheme_Id` (an `int`).

Sample data added to `ecs_brochure` (MODEL, 1429) for the Jewel Loan and Locker shots. None of it exists in a live
database:

- a jewel loan scheme: `loan_schemes` 15 "JEWEL LOAN" (a copy of the deleted 14290000006) on a new ledger
  `fin_ledger` 14290000185, with a rate row `loan_roi_template` 14290000013 (9.5 % / 2 % penal);
- `jl_max_limit` 14290000001 (₹5,00,000) and `jl_loaneligible` 14290000001 (75 %), both from 1 Apr 2024;
- one jewel loan for member 51505, approved, and a placeholder row with id 0 in `jl_details` and `jl_ornments`
  (the app's MAX+1 allocator fails on an empty table);
- locker sizes `locker_size_master` 14290000001–3 (Small, Medium, Large), lockers 101–103, 201–203, 301–302,
  `locker_settings` id 3, and term-deposit scheme 60001 "Locker Deposit" for 1429 (allotment approval needs it);
- locker 201 allotted to member 51506 and approved;
- for the Savings Bank pages, all for member 51505 and approved: SB account 58990 opened with ₹5,000 (CR/40), a
  ₹2,500 deposit (CR/41), a ₹1,500 withdrawal (VR/509), and a second jewel loan of ₹50,000 paid into the account
  (acc 54, AR/441 · VR/510), which credits ₹49,850 after the appraisal fee and charges.

DEMO (11005) also got a rate row `loan_roi_template` 110050000016 for its jewel scheme 3.

Two shots are touched up beyond amounts: the locker allotment's interest rate was typed in (the app drops it from
the size, see `LockerController.GetAvailableLockers`), and the rent receipt's locker box, labelled "Select loan
product" in the app, was relabelled "Select Locker".

Two shots were corrected after capture, because the narrow capture window wrapped their buttons. A re-capture would
bring the old look back, so repeat these changes (or capture at a wider window):

- **Fixed deposit opening (page 6):** "Get Rate of Interest" and "Get Maturity Details" are one-line buttons, each on
  its own row beside the fields it fills. The two rows were rendered from the app's own markup and CSS; on a wide
  screen the app shows all five items in one row. 56 px of blank margin came off the top to make room.
- **Checker Dashboard (page 10):** Approve, Reject and Review stand in one row with equal gaps, and the other columns
  of that row are closer together. Only the original pixels were moved.

Layout-only changes before a shot:

- On the SB withdrawal shot, the Select Account box was widened so the account name is not cut off.
- On the portfolio and register shots, the member's personal details (PAN, Aadhaar, mobile, bank) and the
  "View ledger" links are hidden, as on their printed copies.
- The portfolio shot is cropped above its empty term-deposit section.

`ecs_brochure` is kept for later re-captures. Its `anon` working schema, which holds the original names the script
checks against, has been dropped. If you run `anonymise.sql` again, finish with `DROP SCHEMA anon CASCADE;`.

Never take screenshots from a live database.
