# Operator guide

`content.md` is the editable copy for the society operator guide. It began with
`docs/operator-help-user-guide-review.md` and still marks workflows that require
pilot verification. The draft in `specs/ecs-extension/30-help-user-guide.md` is the
content and layout brief.

After editing the content, regenerate the static pages in `wwwroot/help`:

```bash
python3 -m pip install Markdown
python3 Infin8.Coapp.UI/help/build.py
```

The generator expects eleven numbered `##` chapters. It builds the chapter pages,
home page, and local search index. Commit the generated files with source changes.

## Chapters written in HTML

A chapter that needs worked examples, diagrams or a calculator is written as an HTML
fragment in `chapters/<page>.html` (today `chapters/loans.html` and `chapters/deposits.html`). When that file
exists, `build.py` uses it instead of the Markdown section; keep the numbered `##`
heading in `content.md` (the build counts chapters) with a comment pointing to the
fragment. The fragment starts with its `<h1>` inside `<article class="chapter">`.
Each `<h2 id="…">` becomes an entry in **On this page**; each `<h2>`/`<h3>` with an id
becomes a search entry.

Components are styled in `wwwroot/help/guide.css` (the "Chapter components" block):
`lead`, `page-meta` + `chip`, `learn`, `lifecycle` (numbered stages), `callout`
(`info`/`tip`/`warn`/`example`), `formula`, `rules` + `rule`, `worked` +
`sample-badge` + `facts` (worked examples), `table.calc`, `badge` (`pass`/`fail`/`info`),
`verdict`, `split-bar`, `task` (procedure card with `steps` and `checks`), `ui` (screen
buttons and tabs), `glossary`, `<details>` with `details-body`, `calculator`, and `months`
(a strip of instalment months marked `paid`/`late`/`current`; write the status as text too).

All figures in worked examples must be fictitious and labelled **Sample data**, and must
be checked against the code that produces them. `wwwroot/help/loan-calculator.js` repeats
`LoanEligibilityHandler.Calculate` and `EcsLoanInstalment.Calculate`, and
`wwwroot/help/rd-calculator.js` repeats the RD rules in `Utility/EcsRdCreateCalculator`,
`EcsRdReceiptAppropriator`, `EcsRdRefundCalculator` and `EcsRdLoanCalculator`; change them
if those rules change.
The host serves `/help/index.html` as a static page; the application top bar opens
it in a separate tab. No customer or branch records are used in the guide or index.

Before treating the draft as final for a society, review role wording and account
names with operators, walk through the procedures in a development database,
verify menu rows and reports, and mark unavailable report choices. Redact any
screenshots added later. The text is based on `CLAUDE.md`, the routed UI pages,
and the later ECS decisions and departures in `specs/ecs-extension/`.
