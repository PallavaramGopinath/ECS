using System.Globalization;
using System.Xml.Linq;
using Infin8.Coapp.Dto;
using SkiaSharp;
using static Infin8.Coapp.Reporting.MemberRegister;

namespace Infin8.Coapp.Reporting;

/// <summary>
/// Personal register to members (report 84). The PDF is a statement per member on A4 portrait: member and surety,
/// summary of accounts, month-wise receipts and payments, account ledgers and signatures. Every member starts on a
/// new page and pages are numbered within the member, so each statement can be handed out on its own. The workbook
/// is a flat ledger (opening row, one row per line, closing row for every account) for filtering and pivoting.
/// Fonts, colours, amounts and workbook styles come from <see cref="MemberRegister"/>.
/// </summary>
public static class PersonalRegisterExport
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static byte[] Write(string format, string title, string society, string? address, string branch, DateTime from, DateTime to,
        string fromMemNo, string toMemNo, PersonalRegisterStatement statement,
        string? firstSignature, string? secondSignature, string? thirdSignature)
    {
        var heading = Heading.Create(society, address, title, $"For the period {Date(from)} to {Date(to)}", branch,
            firstSignature, secondSignature, thirdSignature);
        var empty = $"No balances or transactions for members {fromMemNo} to {toMemNo} in this period.";
        switch (format)
        {
            case "pdf":
                using (var document = new Document(heading)) return document.Write(statement, empty);
            case "xlsx":
                return Workbook(heading, from, to, statement, empty);
            default:
                throw new ArgumentException("Unsupported register format.", nameof(format));
        }
    }

    private static string Date(DateTime date) => date.ToString("dd-MM-yyyy", Invariant);

    private static string SectionName(PersonalRegisterSection section) =>
        section == PersonalRegisterSection.Deposits ? "Share capital and deposits" : "Loans and dues";

    private static string AccountLabel(PersonalRegisterAccount account) =>
        string.IsNullOrEmpty(account.AccNo) ? account.Name ?? account.Module : $"{account.Name} {account.AccNo}";

    private static string BandLabel(PersonalRegisterAccount account)
    {
        var number = account.Module switch { "LOAN" => "Loan No", "RD" => "RD No", "FD" => "FD No", _ => null };
        return number == null || string.IsNullOrEmpty(account.AccNo) ? AccountLabel(account) : $"{account.Name} · {number} {account.AccNo}";
    }

    private static string OpeningText(PersonalRegisterAccount account)
    {
        var text = $"Opening balance {Amount(account.Opening)}";
        if (Math.Abs(account.IntOpening) >= 0.005)
        {
            var label = account.Module == "SC" ? "dividend payable"
                : account.Section == PersonalRegisterSection.Loans ? "interest due" : "interest payable";
            text += $" · {label} {Amount(account.IntOpening)}";
        }
        if (Math.Abs(account.PenOpening) >= 0.005) text += $" · penal due {Amount(account.PenOpening)}";
        return text;
    }

    // ---------------------------------------------------------------------------------------------
    // PDF
    // ---------------------------------------------------------------------------------------------

    private sealed record Head(int Column, int Span, int Row, int RowSpan, string Label);

    private sealed class Table
    {
        public readonly float[] X;
        public readonly Head[] Heads;
        public readonly float TopHeight = 12, BottomHeight;
        public float Height => TopHeight + BottomHeight;

        public Table(float[] widths, float bottomHeight, params Head[] heads)
        {
            if (Math.Abs(widths.Sum() - TableWidth) > .01f) throw new ArgumentException($"Columns must be {TableWidth} points wide.", nameof(widths));
            X = new float[widths.Length + 1];
            X[0] = Left;
            for (var i = 0; i < widths.Length; i++) X[i + 1] = X[i] + widths[i];
            BottomHeight = bottomHeight;
            Heads = heads;
        }
    }

    /// <summary>
    /// One drawn row. Consecutive items with the same Keep stay on one page when they fit. When an item opens a new
    /// page mid-table, its Repeat items (the column headings, and the account band marked continued) go first.
    /// A Row draws only a light bottom rule; when the next item on the page is not Row or Framed (a heading, band or
    /// total that draws its own top edge), the page closes the table under it with a medium rule.
    /// </summary>
    private sealed class Item(float height, Action<SKCanvas, float> draw)
    {
        public float Height { get; } = height;
        public Action<SKCanvas, float> Draw { get; } = draw;
        public int Keep { get; set; }
        public Item[]? Repeat { get; set; }
        public bool Row { get; init; }
        public bool Framed { get; init; }
    }

    private sealed class Page(PersonalRegisterStatementMember? member, bool first)
    {
        public PersonalRegisterStatementMember? Member { get; } = member;
        public bool First { get; } = first;
        public List<(Item Item, float Y)> Items { get; } = [];
        public int Number { get; set; }
        public int Count { get; set; }
    }

    private sealed class Document : IDisposable
    {
        private const float RowHeight = 13, BandHeight = 15, TotalHeight = 15, TitleHeight = 22, NoteHeight = 14,
            PanelHeight = 64, SignatureHeight = 58, EmptyHeight = 28;
        private readonly Fonts fonts = new();
        private readonly Ink ink = new();
        private readonly Heading heading;
        private readonly List<string> societyLines;
        private readonly Table summary, months, depositLedger, loanLedger;

        public Document(Heading heading)
        {
            this.heading = heading;
            societyLines = ReportFiles.Wrap(heading.Society, TableWidth, fonts.Society);
            summary = new Table([131, 51, 51, 51, 55, 50, 50, 50, 50], 21,
                new(0, 1, 0, 2, "Account"), new(1, 4, 0, 1, "Principal"), new(5, 4, 0, 1, "Interest, dividend and penal"),
                new(1, 1, 1, 1, "Opening"), new(2, 1, 1, 1, "Received"), new(3, 1, 1, 1, "Paid"), new(4, 1, 1, 1, "Closing"),
                new(5, 1, 1, 1, "Opening"), new(6, 1, 1, 1, "Charged /\ncredited"), new(7, 1, 1, 1, "Received /\npaid"),
                new(8, 1, 1, 1, "Closing"));
            months = new Table([67, 74, 74, 74, 78, 86, 86], 21,
                new(0, 1, 0, 2, "Month"), new(1, 4, 0, 1, "Recovered from salary"), new(5, 1, 0, 2, "Other\nreceipts"),
                new(6, 1, 0, 2, "Paid to\nmember"), new(1, 1, 1, 1, "Share and\ndeposits"), new(2, 1, 1, 1, "Loan\nprincipal"),
                new(3, 1, 1, 1, "Interest\nand penal"), new(4, 1, 1, 1, "Total"));
            depositLedger = Ledger("Interest / dividend", "Credited", "Paid");
            loanLedger = Ledger("Interest", "Charged", "Received");
        }

        private static Table Ledger(string interest, string accrued, string settled) =>
            new([48, 102, 66, 52, 52, 55, 41, 41, 41, 41], 13,
                new(0, 1, 0, 2, "Date"), new(1, 1, 0, 2, "Particulars"), new(2, 1, 0, 2, "Voucher"),
                new(3, 3, 0, 1, "Principal"), new(6, 2, 0, 1, interest), new(8, 2, 0, 1, "Penal"),
                new(3, 1, 1, 1, "Received"), new(4, 1, 1, 1, "Paid"), new(5, 1, 1, 1, "Balance"),
                new(6, 1, 1, 1, accrued), new(7, 1, 1, 1, settled), new(8, 1, 1, 1, "Charged"), new(9, 1, 1, 1, "Received"));

        public void Dispose()
        {
            fonts.Dispose();
            ink.Dispose();
        }

        public byte[] Write(PersonalRegisterStatement statement, string empty)
        {
            List<Page> pages = [];
            if (statement.Members.Count == 0)
            {
                var page = new Page(null, true) { Number = 1, Count = 1 };
                page.Items.Add((new Item(EmptyHeight, (c, y) =>
                    Text(c, empty, Left, TableWidth, y + 16, SKTextAlign.Center, fonts.Italic, ink.Muted)), FullHeading(null)));
                pages.Add(page);
            }
            foreach (var member in statement.Members) pages.AddRange(Paginate(member, Items(member)));

            using var stream = new MemoryStream();
            var metadata = SKDocumentPdfMetadata.Default;
            metadata.Title = heading.Title;
            metadata.Author = heading.Society;
            metadata.Creator = "Infin8 Coapp";
            metadata.Creation = DateTime.Now;
            metadata.Modified = DateTime.Now;
            var generated = DateTime.Now.ToString("dd-MM-yyyy HH:mm", Invariant);
            using (var document = SKDocument.CreatePdf(stream, metadata))
            {
                foreach (var page in pages)
                {
                    var canvas = document.BeginPage(PageWidth, PageHeight);
                    if (page.First) FullHeading(canvas); else Strip(canvas, page.Member!);
                    for (var i = 0; i < page.Items.Count; i++)
                    {
                        var (item, y) = page.Items[i];
                        item.Draw(canvas, y);
                        var next = i + 1 < page.Items.Count ? page.Items[i + 1].Item : null;
                        if (item.Row && next is not { Row: true } and not { Framed: true })
                            canvas.DrawLine(Left, y + item.Height, Left + TableWidth, y + item.Height, ink.Medium);
                    }
                    canvas.DrawLine(Left, FooterRule, Left + TableWidth, FooterRule, ink.Medium);
                    canvas.DrawText($"Generated on {generated} · Branch {heading.Branch}", Left, FooterRule + 11, SKTextAlign.Left, fonts.Footer, ink.Muted);
                    var centre = page.Member == null ? heading.Title : $"{heading.Title} — {page.Member.MemberNo}";
                    canvas.DrawText(centre, PageWidth / 2, FooterRule + 11, SKTextAlign.Center, fonts.Footer, ink.Muted);
                    canvas.DrawText($"Page {page.Number} of {page.Count}", Left + TableWidth, FooterRule + 11, SKTextAlign.Right, fonts.Footer, ink.Muted);
                    document.EndPage();
                }
                document.Close();
            }
            return stream.ToArray();
        }

        private List<Page> Paginate(PersonalRegisterStatementMember member, List<Item> items)
        {
            List<Page> pages = [];
            float y = 0;
            void NewPage()
            {
                var first = pages.Count == 0;
                pages.Add(new Page(member, first));
                y = first ? FullHeading(null) : Strip(null, member);
            }
            void Place(Item item)
            {
                pages[^1].Items.Add((item, y));
                y += item.Height;
            }
            void OpenPage(Item next)
            {
                NewPage();
                foreach (var repeat in next.Repeat ?? []) Place(repeat);
            }

            NewPage();
            for (var start = 0; start < items.Count;)
            {
                var end = start;
                while (end < items.Count && items[end].Keep == items[start].Keep) end++;
                var height = items.Skip(start).Take(end - start).Sum(i => i.Height);
                if (pages[^1].Items.Count > 0 && y + height > BodyBottom) OpenPage(items[start]);
                for (var i = start; i < end; i++)
                {
                    // Only a block taller than the rest of a fresh page reaches this split.
                    if (pages[^1].Items.Count > 0 && y + items[i].Height > BodyBottom) OpenPage(items[i]);
                    Place(items[i]);
                }
                start = end;
            }
            for (var i = 0; i < pages.Count; i++)
            {
                pages[i].Number = i + 1;
                pages[i].Count = pages.Count;
            }
            return pages;
        }

        // ------------------------------------------------------------------ one member's items

        private List<Item> Items(PersonalRegisterStatementMember member)
        {
            List<Item> items = [];
            var keep = 0;
            void Add(Item item)
            {
                item.Keep = keep;
                items.Add(item);
            }

            // The member panel and the summary of accounts.
            keep++;
            Add(new Item(PanelHeight, (c, y) => Panel(c, y, member)));
            Add(Title("Summary of accounts"));
            var summaryHead = Header(summary);
            Add(summaryHead);
            foreach (var section in member.Accounts.GroupBy(a => a.Section).OrderBy(g => g.Key))
            {
                var accounts = section.ToList();
                var name = SectionName(section.Key);
                Add(new Item(BandHeight, (c, y) => Band(c, y, BandHeight, name, null)) { Repeat = [summaryHead], Framed = true });
                var continued = new Item(BandHeight, (c, y) => Band(c, y, BandHeight, name + " (continued)", null)) { Framed = true };
                foreach (var account in accounts)
                    Add(new Item(RowHeight, (c, y) => SummaryRow(c, y, account)) { Repeat = [summaryHead, continued], Row = true });
                var label = $"Total ({(accounts.Count == 1 ? "1 account" : accounts.Count + " accounts")})";
                Add(new Item(TotalHeight, (c, y) => Total(c, summary, y, ink.HeaderFill, label, 1, baseline =>
                {
                    double[] sums =
                    [
                        accounts.Sum(a => a.Opening), accounts.Sum(a => a.Received), accounts.Sum(a => a.Paid), accounts.Sum(a => a.Closing),
                        accounts.Sum(a => a.SummaryIntOpening), accounts.Sum(a => a.SummaryIntAccrued),
                        accounts.Sum(a => a.SummaryIntSettled), accounts.Sum(a => a.SummaryIntClosing)
                    ];
                    for (var i = 0; i < sums.Length; i++) Cell(c, summary, i + 1, Amount(Round(sums[i])), baseline, SKTextAlign.Right, fonts.Bold);
                })) { Repeat = [summaryHead, continued], Framed = true });
            }
            // Deposit penal is owed by the member, so it is kept out of the deposits' interest columns and named here.
            var penalDue = member.Accounts
                .Where(a => a.Section == PersonalRegisterSection.Deposits && Math.Abs(a.PenClosing) >= 0.005)
                .Select(a => $"{AccountLabel(a)} {Amount(a.PenClosing)}").ToList();
            if (penalDue.Count > 0) Add(Note($"Penal due on deposits, not included above: {string.Join("; ", penalDue)}."));
            if (member.Accounts.All(a => a.Lines.Count == 0)) Add(Note("No transactions in this period."));

            // Month-wise receipts and payments, with a check against the summary.
            if (member.Months.Count > 0)
            {
                keep++;
                Add(Title("Month-wise receipts and payments"));
                var monthHead = Header(months);
                Add(monthHead);
                foreach (var month in member.Months)
                    Add(new Item(RowHeight, (c, y) => MonthRow(c, y, month)) { Repeat = [monthHead], Row = true });
                var all = member.Months;
                Add(new Item(TotalHeight, (c, y) => Total(c, months, y, ink.GrandFill, "Total", 1, baseline =>
                {
                    double[] sums =
                    [
                        all.Sum(m => m.SalaryDeposits), all.Sum(m => m.SalaryPrincipal), all.Sum(m => m.SalaryInterest),
                        all.Sum(m => m.SalaryTotal), all.Sum(m => m.OtherReceipts), all.Sum(m => m.PaidToMember)
                    ];
                    for (var i = 0; i < sums.Length; i++) Cell(c, months, i + 1, Amount(Round(sums[i])), baseline, SKTextAlign.Right, fonts.Bold);
                })) { Repeat = [monthHead], Framed = true });
                Add(Note(Check(member)));
            }

            // Account ledgers, one table per section; an account band keeps its first two lines.
            foreach (var section in member.Accounts.Where(a => a.Lines.Count > 0).GroupBy(a => a.Section).OrderBy(g => g.Key))
            {
                var table = section.Key == PersonalRegisterSection.Loans ? loanLedger : depositLedger;
                keep++;
                Add(Title("Account ledgers — " + SectionName(section.Key)));
                var head = Header(table);
                Add(head);
                var first = true;
                foreach (var account in section)
                {
                    if (!first) keep++;
                    first = false;
                    var label = BandLabel(account);
                    var opening = OpeningText(account);
                    Add(new Item(BandHeight, (c, y) => Band(c, y, BandHeight, label, opening)) { Repeat = [head], Framed = true });
                    var continued = new Item(BandHeight, (c, y) => Band(c, y, BandHeight, label + " (continued)", null)) { Framed = true };
                    for (var i = 0; i < account.Lines.Count; i++)
                    {
                        if (i >= 2) keep++;
                        var line = account.Lines[i];
                        Add(new Item(RowHeight, (c, y) => LedgerRow(c, table, y, line)) { Repeat = [head, continued], Row = true });
                    }
                }
            }

            // Signatures stay with the last line above them.
            if (heading.Signatures.Any(s => !string.IsNullOrEmpty(s)))
                items.Add(new Item(SignatureHeight, Signatures) { Keep = keep });
            return items;
        }

        private string Check(PersonalRegisterStatementMember member)
        {
            var deposits = member.Accounts.Where(a => a.Section == PersonalRegisterSection.Deposits).ToList();
            var loans = member.Accounts.Where(a => a.Section == PersonalRegisterSection.Loans).ToList();
            double receipts = Round(member.Months.Sum(m => m.SalaryTotal + m.OtherReceipts));
            double payments = Round(member.Months.Sum(m => m.PaidToMember));
            double principalIn = Round(member.Accounts.Sum(a => a.Received));
            double interestIn = Round(loans.Sum(a => a.IntSettled + a.PenSettled) + deposits.Sum(a => a.PenSettled));
            double principalOut = Round(member.Accounts.Sum(a => a.Paid));
            double interestOut = Round(deposits.Sum(a => a.IntSettled));
            static string Is(double a, double b) => Math.Abs(a - b) < 0.005 ? "=" : "≠";
            return $"Check: receipts {Amount(receipts)} {Is(receipts, principalIn + interestIn)} principal {Amount(principalIn)} + interest and penal " +
                   $"{Amount(interestIn)}; payments {Amount(payments)} {Is(payments, principalOut + interestOut)} principal {Amount(principalOut)} + " +
                   $"interest and dividend {Amount(interestOut)}.";
        }

        // ------------------------------------------------------------------ headings

        private float FullHeading(SKCanvas? canvas)
        {
            float baseline = Top + 11;
            foreach (var line in societyLines)
            {
                canvas?.DrawText(line, PageWidth / 2, baseline, SKTextAlign.Center, fonts.Society, ink.Text);
                baseline += 15;
            }
            baseline -= 15;
            if (heading.Address != null)
            {
                baseline += 13;
                canvas?.DrawText(heading.Address, PageWidth / 2, baseline, SKTextAlign.Center, fonts.Small, ink.Muted);
            }
            baseline += 16;
            canvas?.DrawText(heading.Title.ToUpperInvariant(), PageWidth / 2, baseline, SKTextAlign.Center, fonts.Title, ink.Text);
            baseline += 13;
            canvas?.DrawText(heading.Period, PageWidth / 2, baseline, SKTextAlign.Center, fonts.Small, ink.Text);
            canvas?.DrawText("Amounts in Rupees", Left + TableWidth, baseline, SKTextAlign.Right, fonts.SmallItalic, ink.Muted);
            var rule = baseline + 6;
            canvas?.DrawLine(Left, rule, Left + TableWidth, rule, ink.Dark);
            return rule + 4;
        }

        // A member's later pages carry one line instead of the society heading.
        private float Strip(SKCanvas? canvas, PersonalRegisterStatementMember member)
        {
            float baseline = Top + 10;
            if (canvas != null)
            {
                var text = $"{heading.Title.ToUpperInvariant()} · {member.MemberNo} {member.MemberName} (continued)";
                Text(canvas, text, Left, TableWidth - 80, baseline, SKTextAlign.Left, fonts.Bold, ink.Text, 0);
                canvas.DrawText("Amounts in Rupees", Left + TableWidth, baseline, SKTextAlign.Right, fonts.SmallItalic, ink.Muted);
                canvas.DrawLine(Left, baseline + 6, Left + TableWidth, baseline + 6, ink.Dark);
            }
            return baseline + 10;
        }

        private Item Title(string text) => new(TitleHeight, (c, y) =>
        {
            fonts.Bold.Size = 9;
            c.DrawText(text.ToUpperInvariant(), Left, y + 16, SKTextAlign.Left, fonts.Bold, ink.Text);
            fonts.Bold.Size = 8;
        });

        private Item Note(string text) => new(NoteHeight, (c, y) =>
            Text(c, text, Left, TableWidth, y + 10, SKTextAlign.Left, fonts.SmallItalic, ink.Muted, 0));

        private Item Header(Table table) => new(table.Height, (c, y) =>
        {
            c.DrawRect(SKRect.Create(Left, y, TableWidth, table.Height), ink.HeaderFill);
            foreach (var head in table.Heads)
            {
                var top = head.Row == 0 ? y : y + table.TopHeight;
                var height = head.RowSpan == 2 ? table.Height : head.Row == 0 ? table.TopHeight : table.BottomHeight;
                var left = table.X[head.Column];
                var width = table.X[head.Column + head.Span] - left;
                c.DrawRect(SKRect.Create(left, top, width, height), ink.Medium);
                var parts = head.Label.Split('\n');
                var baseline = top + height / 2 - (parts.Length - 1) * Leading / 2 + 3;
                foreach (var part in parts)
                {
                    Text(c, part, left, width, baseline, SKTextAlign.Center, fonts.Bold, ink.Text);
                    baseline += Leading;
                }
            }
        }) { Framed = true };

        // ------------------------------------------------------------------ the member panel

        private void Panel(SKCanvas c, float y, PersonalRegisterStatementMember member)
        {
            const float height = 56, split = 300;
            c.DrawRect(SKRect.Create(Left + split, y, TableWidth - split, height), ink.BandFill);
            c.DrawRect(SKRect.Create(Left, y, TableWidth, height), ink.Medium);
            c.DrawLine(Left + split, y, Left + split, y + height, ink.Medium);

            float x = Left + 8;
            c.DrawText("MEMBER", x, y + 11, SKTextAlign.Left, fonts.Footer, ink.Muted);
            fonts.Bold.Size = 10.5f;
            Text(c, member.MemberName ?? "", x, split - 16, y + 25, SKTextAlign.Left, fonts.Bold, ink.Text, 0);
            fonts.Bold.Size = 8;
            Pairs(c, x, y + 38, ("Member No", member.MemberNo), ("Per No", member.PerNo), ("Token", member.TokenNo));
            Pairs(c, x, y + 50, ("Office", member.OfficeName));

            x = Left + split + 8;
            c.DrawText("SURETY", x, y + 11, SKTextAlign.Left, fonts.Footer, ink.Muted);
            if (member.SuretyShareCapital == null)
            {
                c.DrawText("No surety recorded", x, y + 25, SKTextAlign.Left, fonts.Italic, ink.Muted);
                return;
            }
            fonts.Bold.Size = 9;
            Text(c, member.SuretyName ?? "", x, TableWidth - split - 16, y + 25, SKTextAlign.Left, fonts.Bold, ink.Text, 0);
            fonts.Bold.Size = 8;
            Pairs(c, x, y + 38, ("Member No", member.SuretyMemberNo), ("Per No", member.SuretyPerNo));
            Pairs(c, x, y + 50, ("Share capital", Amount(member.SuretyShareCapital.Value)));
        }

        private void Pairs(SKCanvas c, float x, float baseline, params (string Label, string? Value)[] pairs)
        {
            foreach (var (label, value) in pairs)
            {
                if (string.IsNullOrWhiteSpace(value)) continue;
                c.DrawText(label, x, baseline, SKTextAlign.Left, fonts.Body, ink.Muted);
                x += fonts.Body.MeasureText(label) + 4;
                c.DrawText(value, x, baseline, SKTextAlign.Left, fonts.Bold, ink.Text);
                x += fonts.Bold.MeasureText(value) + 14;
            }
        }

        // ------------------------------------------------------------------ rows

        private void Cell(SKCanvas c, Table t, int column, string text, float baseline, SKTextAlign align, SKFont font, SKPaint? paint = null) =>
            Text(c, text, t.X[column], t.X[column + 1] - t.X[column], baseline, align, font, paint ?? ink.Text);

        private void Rules(SKCanvas c, Table t, float y, float h)
        {
            c.DrawLine(t.X[0], y, t.X[0], y + h, ink.Medium);
            c.DrawLine(t.X[^1], y, t.X[^1], y + h, ink.Medium);
            for (var i = 1; i < t.X.Length - 1; i++) c.DrawLine(t.X[i], y, t.X[i], y + h, ink.Light);
            c.DrawLine(Left, y + h, Left + TableWidth, y + h, ink.Light);
        }

        private void Band(SKCanvas c, float y, float h, string label, string? right)
        {
            c.DrawRect(SKRect.Create(Left, y, TableWidth, h), ink.BandFill);
            c.DrawRect(SKRect.Create(Left, y, TableWidth, h), ink.Medium);
            var rightWidth = right == null ? 0 : Math.Min(fonts.Body.MeasureText(right) + 12, TableWidth * .6f);
            Text(c, label, Left, TableWidth - rightWidth, y + h / 2 + 3, SKTextAlign.Left, fonts.Bold, ink.Text, 5);
            if (right != null) Text(c, right, Left + TableWidth - rightWidth, rightWidth, y + h / 2 + 3, SKTextAlign.Right, fonts.Body, ink.Text, 5);
        }

        private void Total(SKCanvas c, Table t, float y, SKPaint fill, string label, int firstAmount, Action<float> amounts)
        {
            const float h = TotalHeight;
            c.DrawRect(SKRect.Create(Left, y, TableWidth, h), fill);
            c.DrawLine(t.X[0], y, t.X[0], y + h, ink.Medium);
            c.DrawLine(t.X[^1], y, t.X[^1], y + h, ink.Medium);
            for (var i = firstAmount; i < t.X.Length - 1; i++) c.DrawLine(t.X[i], y, t.X[i], y + h, ink.Light);
            c.DrawLine(Left, y, Left + TableWidth, y, ink.Strong);
            c.DrawLine(Left, y + 1.8f, Left + TableWidth, y + 1.8f, ink.Strong);
            c.DrawLine(Left, y + h, Left + TableWidth, y + h, ink.Strong);
            Text(c, label, t.X[0], t.X[firstAmount] - t.X[0], y + h / 2 + 3.5f, SKTextAlign.Left, fonts.Bold, ink.Text, 5);
            amounts(y + h / 2 + 3.5f);
        }

        private void SummaryRow(SKCanvas c, float y, PersonalRegisterAccount a)
        {
            Rules(c, summary, y, RowHeight);
            var baseline = y + 9.2f;
            Cell(c, summary, 0, AccountLabel(a), baseline, SKTextAlign.Left, fonts.Body);
            double?[] values = [a.Opening, a.Received, a.Paid, a.Closing, a.SummaryIntOpening, a.SummaryIntAccrued, a.SummaryIntSettled, a.SummaryIntClosing];
            for (var i = 0; i < values.Length; i++)
            {
                // A closed account's principal closing is nil; the word says why.
                if (i == 3 && a.Closed) Cell(c, summary, 4, "closed", baseline, SKTextAlign.Right, fonts.SmallItalic, ink.Muted);
                else Cell(c, summary, i + 1, Amount(values[i], i is 3 or 7), baseline, SKTextAlign.Right, fonts.Body);
            }
        }

        private void MonthRow(SKCanvas c, float y, PersonalRegisterMonth m)
        {
            Rules(c, months, y, RowHeight);
            var baseline = y + 9.2f;
            Cell(c, months, 0, m.Month.ToString("MMM yyyy", Invariant), baseline, SKTextAlign.Left, fonts.Body);
            double?[] values = [m.SalaryDeposits, m.SalaryPrincipal, m.SalaryInterest, Round(m.SalaryTotal), m.OtherReceipts, m.PaidToMember];
            for (var i = 0; i < values.Length; i++)
                Cell(c, months, i + 1, Amount(values[i], false), baseline, SKTextAlign.Right, i == 3 ? fonts.Bold : fonts.Body);
        }

        private void LedgerRow(SKCanvas c, Table t, float y, PersonalRegisterLine l)
        {
            Rules(c, t, y, RowHeight);
            var baseline = y + 9.2f;
            Cell(c, t, 0, Date(l.Date), baseline, SKTextAlign.Center, fonts.Body);
            Cell(c, t, 1, l.Particulars, baseline, SKTextAlign.Left, fonts.Body);
            Cell(c, t, 2, l.Voucher ?? "", baseline, SKTextAlign.Left, fonts.Body);
            double?[] values = [l.Received, l.Paid, l.Balance, l.IntAccrued, l.IntSettled, l.PenAccrued, l.PenSettled];
            for (var i = 0; i < values.Length; i++)
                Cell(c, t, i + 3, Amount(values[i], i == 2), baseline, SKTextAlign.Right, fonts.Body);
        }

        private void Signatures(SKCanvas c, float y)
        {
            const float h = SignatureHeight;
            float[] centres = [Left + 75, PageWidth / 2, Left + TableWidth - 75];
            for (var s = 0; s < 3; s++)
            {
                if (string.IsNullOrEmpty(heading.Signatures[s])) continue;
                c.DrawLine(centres[s] - 65, y + h - 18, centres[s] + 65, y + h - 18, ink.Strong);
                c.DrawText(heading.Signatures[s], centres[s], y + h - 7, SKTextAlign.Center, fonts.Bold, ink.Text);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Workbook
    // ---------------------------------------------------------------------------------------------

    private static byte[] Workbook(Heading heading, DateTime from, DateTime to, PersonalRegisterStatement statement, string empty)
    {
        string[] labels =
        [
            "Member\nNo", "Per\nNo", "Member Name", "Section", "Account", "Account\nNo", "Date", "Particulars", "Voucher",
            "Principal\nreceived", "Principal\npaid", "Principal\nbalance", "Interest charged\n/ credited", "Interest received\n/ paid",
            "Interest\nbalance", "Penal\ncharged", "Penal\nreceived", "Penal\nbalance"
        ];
        const int firstAmount = 9;
        var layout = new Layout("Personal Register", new float[labels.Length],
            [10, 9, 26, 24, 24, 11, 11, 24, 16, 13, 13, 14, 14, 14, 13, 11, 11, 11], labels,
            labels.Select((_, i) => i >= firstAmount ? SKTextAlign.Right : SKTextAlign.Left).ToArray(),
            FirstAmount: firstAmount, AbstractHeader: [], NoteCell: (15, 3), SignatureCells: [(0, 3), (7, 3), (15, 3)]);
        var sheet = new Sheet(heading, layout);
        if (statement.Members.Count == 0)
        {
            sheet.PutShared(new Line(Kind.Empty, 0) { Label = empty }, (_, _, _, _, _, _) => { });
            return sheet.Build();
        }

        foreach (var member in statement.Members)
            foreach (var account in member.Accounts)
            {
                XElement Start(DateTime date, string particulars, string? voucher)
                {
                    var row = sheet.Row();
                    sheet.Put(row, 0, member.MemberNo, X.Text);
                    sheet.Put(row, 1, member.PerNo, X.Text);
                    sheet.Put(row, 2, member.MemberName, X.Text);
                    sheet.Put(row, 3, SectionName(account.Section), X.Text);
                    sheet.Put(row, 4, account.Name, X.Text);
                    sheet.Put(row, 5, account.AccNo, X.Text);
                    sheet.Put(row, 6, date, X.Date);
                    sheet.Put(row, 7, particulars, X.Text);
                    sheet.Put(row, 8, voucher, X.Text);
                    return row;
                }
                void Amounts(XElement row, X style, params (double Value, bool Always)[] values)
                {
                    for (var i = 0; i < values.Length; i++) sheet.Put(row, firstAmount + i, Sheet.Value(values[i].Value, values[i].Always), style);
                }

                var opening = Start(from.Date, "Opening balance", null);
                Amounts(opening, X.Amount, (0, false), (0, false), (account.Opening, true), (0, false), (0, false),
                    (account.IntOpening, true), (0, false), (0, false), (account.PenOpening, true));
                foreach (var l in account.Lines)
                    Amounts(Start(l.Date, l.Particulars, l.Voucher), X.Amount, (l.Received, false), (l.Paid, false), (l.Balance, true),
                        (l.IntAccrued, false), (l.IntSettled, false), (l.IntBalance, true), (l.PenAccrued, false), (l.PenSettled, false),
                        (l.PenBalance, true));
                Amounts(Start(to.Date, "Closing balance", null), X.SubAmount, (account.Received, true), (account.Paid, true),
                    (account.Closing, true), (account.IntAccrued, true), (account.IntSettled, true), (account.IntClosing, true),
                    (account.PenAccrued, true), (account.PenSettled, true), (account.PenClosing, true));
            }
        return sheet.Build();
    }
}
