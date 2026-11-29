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
