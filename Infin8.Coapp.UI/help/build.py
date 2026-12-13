"""Build the static operator guide from content.md.

Run from the repository root: python3 Infin8.Coapp.UI/help/build.py
Requires the Python-Markdown package with the tables extension.

A chapter can instead be written as an HTML fragment in chapters/<page>.html
(for worked examples, diagrams and calculators that Markdown cannot carry).
The fragment starts with its <h1>; every <h2 id="..."> becomes an entry in the
"On this page" list, and every <h2>/<h3> with an id becomes a search entry.
"""

from html import escape, unescape
import json
from pathlib import Path
import re

import markdown


HERE = Path(__file__).resolve().parent
OUT = HERE.parent / "wwwroot" / "help"
FRAGMENTS = HERE / "chapters"
SOURCE = (HERE / "content.md").read_text(encoding="utf-8")

CHAPTERS = [
    ("getting-started", "Getting started"),
    ("members", "Members"),
    ("loans", "Loans"),
    ("deposits", "Deposits"),
    ("transactions", "Transactions & accounts"),
    ("demand-recovery", "Demand & recovery"),
    ("payroll", "Payroll"),
    ("reports", "Reports"),
    ("administration", "Administration"),
    ("support", "Support"),
    ("reference", "Reference"),
]
TOP_NAV = [
    ("getting-started.html", "Getting started"),
    ("getting-started.html#roles-at-a-glance", "Your role"),
    ("members.html", "Members"),
    ("loans.html", "Loans"),
    ("deposits.html", "Deposits"),
    ("transactions.html", "Transactions"),
    ("demand-recovery.html", "Demand & recovery"),
    ("transactions.html#content", "Accounts"),
    ("payroll.html", "Payroll"),
    ("reports.html", "Reports"),
    ("administration.html", "Administration"),
    ("support.html", "Support"),
    ("reference.html", "Reference"),
]

parts = re.split(r"(?=^## \d+\. )", SOURCE, flags=re.MULTILINE)[1:]
assert len(parts) == len(CHAPTERS), "Expected one numbered section per guide chapter"


def slug(value):
    return re.sub(r"[^a-z0-9]+", "-", value.lower()).strip("-")


def page(title, active, content, toc):
    nav = "".join(
        f'<a href="{name}.html" class="{"active" if name == active else ""}">{escape(label)}</a>'
        for name, label in CHAPTERS
    )
    toc_html = "".join(
        f'<a href="#{anchor}">{escape(label)}</a>' for anchor, label in toc
    )
    top_nav = "".join(
        f'<a href="{url}" class="{"active" if url.split("#")[0] == active + ".html" and "#" not in url else ""}">{escape(label)}</a>'
        for url, label in TOP_NAV
    )
    return f'''<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <meta name="robots" content="noindex, nofollow, noarchive">
  <title>{escape(title)} · Help &amp; User Guide</title>
  <link rel="stylesheet" href="guide.css">
  <script src="guide.js" defer></script>
</head>
<body>
  <a class="skip" href="#content">Skip to guide content</a>
  <header class="site-header">
    <a class="brand" href="index.html"><span class="brand-mark">?</span><span>Help &amp; User Guide<small>PCARDB / ECS operator guide</small></span></a>
    <div class="header-actions"><a href="/" target="_blank" rel="noopener">Back to application ↗</a></div>
  </header>
  <div class="top-nav"><a href="index.html" class="{"active" if active == "home" else ""}">Home</a>{top_nav}</div>
  <div class="search-bar"><label for="guide-search">Search the guide</label><input id="guide-search" type="search" placeholder="Search tasks, screens or terms…" autocomplete="off"><div id="search-results" class="search-results" hidden></div></div>
  <div class="layout">
    <aside class="sidebar" aria-label="Guide chapters"><h2>Guide chapters</h2><a href="index.html" class="{"active" if active == "home" else ""}">Home</a>{nav}</aside>
    <main id="content" class="content"><div class="eyebrow">Operator guide draft · 29 Nov 2026</div>{content}</main>
    <aside class="toc" aria-label="On this page"><h2>On this page</h2>{toc_html}</aside>
  </div>
  <footer>For operational questions, use <a href="/support-tickets" target="_blank" rel="noopener">My Tickets ↗</a>. Keep passwords and customer financial data out of tickets.</footer>
</body>
</html>'''


def plain_text(html):
    html = re.sub(r"<(script|style)\b.*?</\1>", " ", html, flags=re.DOTALL)
    return unescape(re.sub(r"\s+", " ", re.sub(r"<[^>]+>", " ", html))).strip()


def build_fragment(filename, short_title, title, fragment):
    """A chapter written in HTML: TOC from <h2 id>, search entries per <h2>/<h3> with an id."""
    toc = [("content", title)]
    toc += [(anchor, plain_text(label)) for anchor, label in re.findall(r'<h2 id="([^"]+)"[^>]*>(.*?)</h2>', fragment, re.DOTALL)]
    (OUT / f"{filename}.html").write_text(page(title, filename, fragment, toc), encoding="utf-8")
    search.append({"title": short_title, "url": f"{filename}.html", "text": plain_text(fragment)})
    pieces = re.split(r'(?=<h[23] id=")', fragment)[1:]
    for piece in pieces:
        heading = re.match(r'<h[23] id="([^"]+)"[^>]*>(.*?)</h[23]>', piece, re.DOTALL)
        search.append({"title": f"{short_title} · {plain_text(heading.group(2))}", "url": f"{filename}.html#{heading.group(1)}", "text": plain_text(piece[heading.end():])})


search = []
for (filename, short_title), section in zip(CHAPTERS, parts):
    heading = re.search(r"^## \d+\. (.+)$", section, re.MULTILINE)
    title = heading.group(1)
    fragment = FRAGMENTS / f"{filename}.html"
    if fragment.exists():
        build_fragment(filename, short_title, title, fragment.read_text(encoding="utf-8").strip())
        continue
    section = section.replace(heading.group(0), f"# {title}", 1)
    toc = [("content", title)]
    for subheading in re.findall(r"^### (.+)$", section, re.MULTILINE):
        toc.append((slug(subheading), subheading))
    html = markdown.markdown(section, extensions=["tables", "sane_lists"])
    html = re.sub(
        r"<h3>(.*?)</h3>",
        lambda m: f'<h3 id="{slug(re.sub("<[^>]+>", "", m.group(1)))}">{m.group(1)}</h3>',
        html,
    )
    (OUT / f"{filename}.html").write_text(page(title, filename, html, toc), encoding="utf-8")
    plain = unescape(re.sub(r"\s+", " ", re.sub(r"<[^>]+>", " ", html))).strip()
    search.append({"title": short_title, "url": f"{filename}.html", "text": plain})
    subsections = re.split(r"(?=^### )", section, flags=re.MULTILINE)[1:]
    for subsection in subsections:
        subheading = re.match(r"### (.+)", subsection).group(1)
        subtext = re.sub(r"\s+", " ", re.sub(r"[#*|]", " ", subsection)).strip()
        search.append({"title": f"{short_title} · {subheading}", "url": f"{filename}.html#{slug(subheading)}", "text": subtext})

cards = "".join(
    f'<a class="chapter-card" href="{name}.html"><span>{i:02d}</span><strong>{escape(label)}</strong><b aria-hidden="true">→</b></a>'
    for i, (name, label) in enumerate(CHAPTERS, 1)
)
home = f'''<div class="hero"><p class="hero-label">SOCIETY OPERATIONS</p><h1>Find the next step with confidence.</h1><p>Practical guidance for Makers, Checkers and Society Admins across PCARDB and ECS workflows.</p><div class="hero-actions"><a href="getting-started.html">Start here →</a><a href="support.html">Get help with a problem</a></div></div>
<div class="notice"><strong>Before using this guide</strong><p>Available screens depend on your role, society type and branch setup. Some older screens and reports still need a live pilot. Verify amounts against the application and your society's approved procedure.</p></div>
<h2 id="chapters">Browse by topic</h2><div class="chapter-grid">{cards}</div>
<div class="quick-links"><h2 id="common-tasks">Common tasks</h2><a href="getting-started.html">Sign in and check the business date →</a><a href="getting-started.html#standard-maker-checker-procedure">Initiate and approve a transaction →</a><a href="loans.html#eligibility">Check a member's loan eligibility →</a><a href="deposits.html#procedures">Process an RD receipt or refund →</a><a href="deposits.html#practice-calculator">Work out an RD's dues, penal or refund →</a><a href="demand-recovery.html#monthly-demand-admin">Run ECS monthly demand →</a><a href="support.html">Raise a support ticket →</a></div>'''
(OUT / "index.html").write_text(page("Home", "home", home, [("chapters", "Browse by topic"), ("common-tasks", "Common tasks")]), encoding="utf-8")
(OUT / "search-index.json").write_text(json.dumps(search, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
