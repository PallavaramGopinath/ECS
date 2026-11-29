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
The host serves `/help/index.html` as a static page; the application top bar opens
it in a separate tab. No customer or branch records are used in the guide or index.

Before treating the draft as final for a society, review role wording and account
names with operators, walk through the procedures in a development database,
verify menu rows and reports, and mark unavailable report choices. Redact any
screenshots added later. The text is based on `CLAUDE.md`, the routed UI pages,
and the later ECS decisions and departures in `specs/ecs-extension/`.
