using System.Globalization;
using System.Xml.Linq;
using Infin8.Coapp.Dto;
using SkiaSharp;
using static Infin8.Coapp.Reporting.MemberRegister;

namespace Infin8.Coapp.Reporting;

/// <summary>
/// Personal register to members (report 84) and for the society (report 85). The PDF is a statement per member:
/// member and surety, summary of accounts, month-wise receipts and payments, account ledgers and signatures. Report 84
/// is A4 portrait. Report 85 is the office copy on A4 landscape: it adds the loan position of the member, the surety
/// and the members this member stands surety for, gives penal columns of its own, and carries interest and penal
/// balances on the ledger lines. Every member starts on a
/// new page and pages are numbered within the member, so each statement can be handed out on its own. The workbook
/// is a flat ledger (opening row, one row per line, closing row for every account) for filtering and pivoting.
/// Fonts, colours, amounts and workbook styles come from <see cref="MemberRegister"/>.
/// </summary>
public static class PersonalRegisterExport
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static byte[] Write(string format, string title, string society, string? address, string branch, DateTime from, DateTime to,
        string fromMemNo, string toMemNo, PersonalRegisterStatement statement,
        string? firstSignature, string? secondSignature, string? thirdSignature, bool forSociety = false)
    {
        var heading = Heading.Create(society, address, title, $"For the period {Date(from)} to {Date(to)}", branch,
            firstSignature, secondSignature, thirdSignature);
        var empty = $"No balances or transactions for members {fromMemNo} to {toMemNo} in this period.";
        switch (format)
        {
            case "pdf":
                using (var document = new Document(heading, forSociety, to.Date)) return document.Write(statement, empty);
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

        public Table(float width, float[] widths, float bottomHeight, params Head[] heads)
        {
            if (Math.Abs(widths.Sum() - width) > .01f) throw new ArgumentException($"Columns must be {width} points wide.", nameof(widths));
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
            SignatureHeight = 58, EmptyHeight = 28;
        private readonly Fonts fonts = new();
        private readonly Ink ink = new();
        private readonly Heading heading;
        private readonly List<string> societyLines;
        private readonly Table summary, months, depositLedger, loanLedger;
        // Report 85 (for the society): A4 landscape, the loan position, penal in columns of its own, and balances of
        // interest and penal on every ledger line. Report 84 (to members) is A4 portrait.
        private readonly bool society;
        private readonly DateTime asOn;
        private readonly Table? loanPosition;
        private readonly float pageWidth, pageHeight, tableWidth, footerRule, bodyBottom, panelHeight;

        public Document(Heading heading, bool society, DateTime asOn)
        {
            this.heading = heading;
            this.society = society;
            this.asOn = asOn;
            pageWidth = society ? MemberRegister.PageHeight : MemberRegister.PageWidth;
            pageHeight = society ? MemberRegister.PageWidth : MemberRegister.PageHeight;
            tableWidth = society ? 786 : MemberRegister.TableWidth;
            // The same bottom margin and footer gap in both orientations.
            footerRule = pageHeight - (MemberRegister.PageHeight - MemberRegister.FooterRule);
            bodyBottom = footerRule - (MemberRegister.FooterRule - MemberRegister.BodyBottom);
            panelHeight = society ? 76 : 64;
            societyLines = ReportFiles.Wrap(heading.Society, tableWidth, fonts.Society);
            if (society)
            {
                summary = new Table(tableWidth, [162, 52, 52, 52, 52, 52, 52, 52, 52, 52, 52, 52, 52], 21,
                    new(0, 1, 0, 2, "Account"), new(1, 4, 0, 1, "Principal"), new(5, 4, 0, 1, "Interest and dividend"),
                    new(9, 4, 0, 1, "Penal"),
                    new(1, 1, 1, 1, "Opening"), new(2, 1, 1, 1, "Received"), new(3, 1, 1, 1, "Paid"), new(4, 1, 1, 1, "Closing"),
                    new(5, 1, 1, 1, "Opening"), new(6, 1, 1, 1, "Charged /\ncredited"), new(7, 1, 1, 1, "Received /\npaid"),
                    new(8, 1, 1, 1, "Closing"),
                    new(9, 1, 1, 1, "Opening"), new(10, 1, 1, 1, "Charged"), new(11, 1, 1, 1, "Received"), new(12, 1, 1, 1, "Closing"));
                months = Months([102, 114, 114, 114, 114, 114, 114]);
                loanPosition = new Table(tableWidth, [70, 186, 62, 44, 56, 66, 66, 54, 66, 60, 56], 13,
                    new(0, 1, 0, 2, "Loan No"), new(1, 1, 0, 2, "Scheme"), new(2, 1, 0, 2, "Sanctioned"),
                    new(3, 1, 0, 2, "Period\n(months)"), new(4, 1, 0, 2, "Instalment"), new(5, 1, 0, 2, "Disbursed"),
                    new(6, 1, 0, 2, "Outstanding"), new(7, 1, 0, 2, "Instalments\ndemanded"), new(8, 1, 0, 2, "Principal\noverdue"),
                    new(9, 1, 0, 2, "Interest\ndue"), new(10, 1, 0, 2, "Penal\ndue"));
            }
            else
            {
                summary = new Table(tableWidth, [131, 51, 51, 51, 55, 50, 50, 50, 50], 21,
                    new(0, 1, 0, 2, "Account"), new(1, 4, 0, 1, "Principal"), new(5, 4, 0, 1, "Interest, dividend and penal"),
                    new(1, 1, 1, 1, "Opening"), new(2, 1, 1, 1, "Received"), new(3, 1, 1, 1, "Paid"), new(4, 1, 1, 1, "Closing"),
                    new(5, 1, 1, 1, "Opening"), new(6, 1, 1, 1, "Charged /\ncredited"), new(7, 1, 1, 1, "Received /\npaid"),
                    new(8, 1, 1, 1, "Closing"));
                months = Months([67, 74, 74, 74, 78, 86, 86]);
            }
            depositLedger = Ledger("Interest / dividend", "Credited", "Paid");
            loanLedger = Ledger("Interest", "Charged", "Received");
        }

        private Table Months(float[] widths) =>
            new(tableWidth, widths, 21,
                new(0, 1, 0, 2, "Month"), new(1, 4, 0, 1, "Recovered from salary"), new(5, 1, 0, 2, "Other\nreceipts"),
                new(6, 1, 0, 2, "Paid to\nmember"), new(1, 1, 1, 1, "Share and\ndeposits"), new(2, 1, 1, 1, "Loan\nprincipal"),
                new(3, 1, 1, 1, "Interest\nand penal"), new(4, 1, 1, 1, "Total"));

        private Table Ledger(string interest, string accrued, string settled) => society
            ? new(tableWidth, [56, 143, 92, 55, 55, 55, 55, 55, 55, 55, 55, 55], 13,
                new(0, 1, 0, 2, "Date"), new(1, 1, 0, 2, "Particulars"), new(2, 1, 0, 2, "Voucher"),
                new(3, 3, 0, 1, "Principal"), new(6, 3, 0, 1, interest), new(9, 3, 0, 1, "Penal"),
                new(3, 1, 1, 1, "Received"), new(4, 1, 1, 1, "Paid"), new(5, 1, 1, 1, "Balance"),
                new(6, 1, 1, 1, accrued), new(7, 1, 1, 1, settled), new(8, 1, 1, 1, "Balance"),
                new(9, 1, 1, 1, "Charged"), new(10, 1, 1, 1, "Received"), new(11, 1, 1, 1, "Balance"))
            : new(tableWidth, [48, 102, 66, 52, 52, 55, 41, 41, 41, 41], 13,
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
                    Text(c, empty, Left, tableWidth, y + 16, SKTextAlign.Center, fonts.Italic, ink.Muted)), FullHeading(null)));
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
                    var canvas = document.BeginPage(pageWidth, pageHeight);
                    if (page.First) FullHeading(canvas); else Strip(canvas, page.Member!);
                    for (var i = 0; i < page.Items.Count; i++)
                    {
                        var (item, y) = page.Items[i];
                        item.Draw(canvas, y);
                        var next = i + 1 < page.Items.Count ? page.Items[i + 1].Item : null;
                        if (item.Row && next is not { Row: true } and not { Framed: true })
                            canvas.DrawLine(Left, y + item.Height, Left + tableWidth, y + item.Height, ink.Medium);
                    }
                    canvas.DrawLine(Left, footerRule, Left + tableWidth, footerRule, ink.Medium);
                    canvas.DrawText($"Generated on {generated} · Branch {heading.Branch}", Left, footerRule + 11, SKTextAlign.Left, fonts.Footer, ink.Muted);
                    var centre = page.Member == null ? heading.Title : $"{heading.Title} — {page.Member.MemberNo}";
                    canvas.DrawText(centre, pageWidth / 2, footerRule + 11, SKTextAlign.Center, fonts.Footer, ink.Muted);
                    canvas.DrawText($"Page {page.Number} of {page.Count}", Left + tableWidth, footerRule + 11, SKTextAlign.Right, fonts.Footer, ink.Muted);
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
                if (pages[^1].Items.Count > 0 && y + height > bodyBottom) OpenPage(items[start]);
                for (var i = start; i < end; i++)
                {
                    // Only a block taller than the rest of a fresh page reaches this split.
                    if (pages[^1].Items.Count > 0 && y + items[i].Height > bodyBottom) OpenPage(items[i]);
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
            if (society)
            {
                Add(new Item(panelHeight, (c, y) => SocietyPanel(c, y, member)));
                foreach (var item in LoanItems(member)) Add(item);
            }
            else Add(new Item(panelHeight, (c, y) => Panel(c, y, member)));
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
                    var values = accounts.Select(SummaryValues).ToList();
                    for (var i = 0; i < values[0].Length; i++)
                        Cell(c, summary, i + 1, Amount(Round(values.Sum(v => v[i]))), baseline, SKTextAlign.Right, fonts.Bold);
                })) { Repeat = [summaryHead, continued], Framed = true });
            }
            // Report 84: deposit penal is owed by the member, so it is kept out of the deposits' interest columns and
            // named here. Report 85 has penal columns of its own.
            var penalDue = member.Accounts
                .Where(a => a.Section == PersonalRegisterSection.Deposits && Math.Abs(a.PenClosing) >= 0.005)
                .Select(a => $"{AccountLabel(a)} {Amount(a.PenClosing)}").ToList();
            if (!society && penalDue.Count > 0) Add(Note($"Penal due on deposits, not included above: {string.Join("; ", penalDue)}."));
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
                    var showInterest = HasInterest(account);
                    var showPenal = HasPenal(account);
                    Add(new Item(BandHeight, (c, y) => Band(c, y, BandHeight, label, opening)) { Repeat = [head], Framed = true });
                    var continued = new Item(BandHeight, (c, y) => Band(c, y, BandHeight, label + " (continued)", null)) { Framed = true };
                    for (var i = 0; i < account.Lines.Count; i++)
                    {
                        if (i >= 2) keep++;
                        var line = account.Lines[i];
                        Add(new Item(RowHeight, (c, y) => LedgerRow(c, table, y, line, showInterest, showPenal)) { Repeat = [head, continued], Row = true });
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
                canvas?.DrawText(line, pageWidth / 2, baseline, SKTextAlign.Center, fonts.Society, ink.Text);
                baseline += 15;
            }
            baseline -= 15;
            if (heading.Address != null)
            {
                baseline += 13;
                canvas?.DrawText(heading.Address, pageWidth / 2, baseline, SKTextAlign.Center, fonts.Small, ink.Muted);
            }
            baseline += 16;
            canvas?.DrawText(heading.Title.ToUpperInvariant(), pageWidth / 2, baseline, SKTextAlign.Center, fonts.Title, ink.Text);
            baseline += 13;
            canvas?.DrawText(heading.Period, pageWidth / 2, baseline, SKTextAlign.Center, fonts.Small, ink.Text);
            canvas?.DrawText("Amounts in Rupees", Left + tableWidth, baseline, SKTextAlign.Right, fonts.SmallItalic, ink.Muted);
            var rule = baseline + 6;
            canvas?.DrawLine(Left, rule, Left + tableWidth, rule, ink.Dark);
            return rule + 4;
        }

        // A member's later pages carry one line instead of the society heading.
        private float Strip(SKCanvas? canvas, PersonalRegisterStatementMember member)
        {
            float baseline = Top + 10;
            if (canvas != null)
            {
                var text = $"{heading.Title.ToUpperInvariant()} · {member.MemberNo} {member.MemberName} (continued)";
                Text(canvas, text, Left, tableWidth - 80, baseline, SKTextAlign.Left, fonts.Bold, ink.Text, 0);
                canvas.DrawText("Amounts in Rupees", Left + tableWidth, baseline, SKTextAlign.Right, fonts.SmallItalic, ink.Muted);
                canvas.DrawLine(Left, baseline + 6, Left + tableWidth, baseline + 6, ink.Dark);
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
            Text(c, text, Left, tableWidth, y + 10, SKTextAlign.Left, fonts.SmallItalic, ink.Muted, 0));

        private Item Header(Table table) => new(table.Height, (c, y) =>
        {
            c.DrawRect(SKRect.Create(Left, y, tableWidth, table.Height), ink.HeaderFill);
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
            c.DrawRect(SKRect.Create(Left + split, y, tableWidth - split, height), ink.BandFill);
            c.DrawRect(SKRect.Create(Left, y, tableWidth, height), ink.Medium);
            c.DrawLine(Left + split, y, Left + split, y + height, ink.Medium);

            float x = Left + 8;
            c.DrawText("MEMBER", x, y + 11, SKTextAlign.Left, fonts.Footer, ink.Muted);
            fonts.Bold.Size = 10.5f;
            Text(c, member.MemberName ?? "", x, split - 16, y + 25, SKTextAlign.Left, fonts.Bold, ink.Text, 0);
            fonts.Bold.Size = 8;
            Pairs(c, x, y + 38, Left + split - 8, ("Member No", member.MemberNo), ("Per No", member.PerNo), ("Token", member.TokenNo));
            Pairs(c, x, y + 50, Left + split - 8, ("Office", member.OfficeName));

            x = Left + split + 8;
            c.DrawText("SURETY", x, y + 11, SKTextAlign.Left, fonts.Footer, ink.Muted);
            if (member.SuretyShareCapital == null)
            {
                c.DrawText("No surety recorded", x, y + 25, SKTextAlign.Left, fonts.Italic, ink.Muted);
                return;
            }
            fonts.Bold.Size = 9;
            Text(c, member.SuretyName ?? "", x, tableWidth - split - 16, y + 25, SKTextAlign.Left, fonts.Bold, ink.Text, 0);
            fonts.Bold.Size = 8;
            Pairs(c, x, y + 38, Left + tableWidth - 8, ("Member No", member.SuretyMemberNo), ("Per No", member.SuretyPerNo));
            Pairs(c, x, y + 50, Left + tableWidth - 8, ("Share capital", Amount(member.SuretyShareCapital.Value)));
        }

        // Report 85: member, surety, and the members who name this member as surety, each with their loans outstanding.
        private void SocietyPanel(SKCanvas c, float y, PersonalRegisterStatementMember member)
        {
            const float height = 68, first = 280, second = 540;
            c.DrawRect(SKRect.Create(Left + first, y, second - first, height), ink.BandFill);
            c.DrawRect(SKRect.Create(Left, y, tableWidth, height), ink.Medium);
            c.DrawLine(Left + first, y, Left + first, y + height, ink.Medium);
            c.DrawLine(Left + second, y, Left + second, y + height, ink.Medium);

            float x = Left + 8, right = Left + first - 8;
            c.DrawText("MEMBER", x, y + 11, SKTextAlign.Left, fonts.Footer, ink.Muted);
            fonts.Bold.Size = 10.5f;
            Text(c, member.MemberName ?? "", x, right - x, y + 25, SKTextAlign.Left, fonts.Bold, ink.Text, 0);
            fonts.Bold.Size = 8;
            Pairs(c, x, y + 38, right, ("Member No", member.MemberNo), ("Per No", member.PerNo), ("Token", member.TokenNo));
            Pairs(c, x, y + 50, right, ("Office", member.OfficeName));
            var capital = Round(member.Accounts.Where(a => a.Module == "SC").Sum(a => a.Closing));
            Pairs(c, x, y + 62, right, ("Share capital", Amount(capital)), ("Loans outstanding", Outstanding(member.MemberLoans)));

            x = Left + first + 8;
            right = Left + second - 8;
            c.DrawText("SURETY", x, y + 11, SKTextAlign.Left, fonts.Footer, ink.Muted);
            if (member.SuretyShareCapital == null) c.DrawText("No surety recorded", x, y + 25, SKTextAlign.Left, fonts.Italic, ink.Muted);
            else
            {
                fonts.Bold.Size = 9;
                Text(c, member.SuretyName ?? "", x, right - x, y + 25, SKTextAlign.Left, fonts.Bold, ink.Text, 0);
                fonts.Bold.Size = 8;
                Pairs(c, x, y + 38, right, ("Member No", member.SuretyMemberNo), ("Per No", member.SuretyPerNo));
                Pairs(c, x, y + 50, right, ("Share capital", Amount(member.SuretyShareCapital.Value)));
                Pairs(c, x, y + 62, right, ("Loans outstanding", Outstanding(member.SuretyLoans)));
            }

            x = Left + second + 8;
            right = Left + tableWidth - 8;
            c.DrawText("STANDS SURETY FOR", x, y + 11, SKTextAlign.Left, fonts.Footer, ink.Muted);
            if (member.SuretyFor.Count == 0)
            {
                c.DrawText("No member names this member as surety", x, y + 25, SKTextAlign.Left, fonts.Italic, ink.Muted);
                return;
            }
            fonts.Bold.Size = 9;
            c.DrawText(member.SuretyFor.Count == 1 ? "1 member" : $"{member.SuretyFor.Count} members", x, y + 25, SKTextAlign.Left, fonts.Bold, ink.Text);
            fonts.Bold.Size = 8;
            var numbers = member.SuretyFor.Select(d => d.MemberNo ?? "").ToList();
            c.DrawText(Fit(numbers, right - x, fonts.Body), x, y + 38, SKTextAlign.Left, fonts.Body, ink.Text);
            Pairs(c, x, y + 50, right, ("Their loans outstanding", Outstanding(member.GuaranteedLoans)));
        }

        private static string Outstanding(List<PersonalRegisterLoanPosition> loans) => loans.Count == 0
            ? "nil"
            : $"{Amount(Round(loans.Sum(l => l.Outstanding)))} ({(loans.Count == 1 ? "1 loan" : loans.Count + " loans")})";

        // As many values as fit in the width, then "+n more".
        private static string Fit(List<string> values, float width, SKFont font)
        {
            for (var shown = values.Count; shown > 0; shown--)
            {
                var text = string.Join(", ", values.Take(shown)) + (shown < values.Count ? $" +{values.Count - shown} more" : "");
                if (font.MeasureText(text) <= width) return text;
            }
            return $"{values.Count} members";
        }

        // Label and value pairs on one line; a value that would cross the right edge is narrowed to fit.
        private void Pairs(SKCanvas c, float x, float baseline, float right, params (string Label, string? Value)[] pairs)
        {
            foreach (var (label, value) in pairs)
            {
                if (string.IsNullOrWhiteSpace(value)) continue;
                c.DrawText(label, x, baseline, SKTextAlign.Left, fonts.Body, ink.Muted);
                x += fonts.Body.MeasureText(label) + 4;
                var width = fonts.Bold.MeasureText(value);
                Text(c, value, x, Math.Max(1, Math.Min(width, right - x)), baseline, SKTextAlign.Left, fonts.Bold, ink.Text, 0);
                x += width + 14;
            }
        }

        // ------------------------------------------------------------------ report 85: loan position

        /// <summary>
        /// Open loans as on the to-date: the member's, the surety's, and those of the members this member stands surety
        /// for (the borrower printed before the scheme). A band with no open loan says so.
        /// </summary>
        private List<Item> LoanItems(PersonalRegisterStatementMember member)
        {
            var table = loanPosition!;
            List<Item> items = [Title($"Loan position as on {Date(asOn)}")];
            var head = Header(table);
            items.Add(head);
            void Group(string label, List<PersonalRegisterLoanPosition> list, bool borrower, string? none)
            {
                items.Add(new Item(BandHeight, (c, y) => Band(c, y, BandHeight, label, null)) { Repeat = [head], Framed = true });
                var continued = new Item(BandHeight, (c, y) => Band(c, y, BandHeight, label + " (continued)", null)) { Framed = true };
                foreach (var loan in list)
                    items.Add(new Item(RowHeight, (c, y) => LoanRow(c, table, y, loan, borrower)) { Repeat = [head, continued], Row = true });
                if (none != null)
                    items.Add(new Item(RowHeight, (c, y) => SpanRow(c, table, y, none)) { Repeat = [head, continued], Row = true });
            }

            Group("Member's loans", member.MemberLoans, false, member.MemberLoans.Count == 0 ? "No loan outstanding." : null);
            if (member.SuretyMem_Id > 0)
                Group($"Surety's loans · {member.SuretyMemberNo} {member.SuretyName}", member.SuretyLoans, false,
                    member.SuretyLoans.Count == 0 ? "No loan outstanding." : null);
            if (member.SuretyFor.Count > 0)
            {
                var borrowers = member.GuaranteedLoans.Select(l => l.Mem_Id).ToHashSet();
                var without = member.SuretyFor.Where(d => !borrowers.Contains(d.Mem_Id)).ToList();
                string? none = without.Count == 0 ? null
                    : without.Count <= 3 ? $"No loan outstanding: {string.Join("; ", without.Select(d => $"{d.MemberNo} {d.MemberName}"))}."
                    : $"No loan outstanding: {Fit(without.Select(d => d.MemberNo ?? "").ToList(), table.X[^1] - table.X[0] - 120, fonts.Italic)}.";
                Group("Loans this member stands surety for", member.GuaranteedLoans, true, none);
            }
            return items;
        }

        private void LoanRow(SKCanvas c, Table t, float y, PersonalRegisterLoanPosition l, bool borrower)
        {
            Rules(c, t, y, RowHeight);
            var baseline = y + 9.2f;
            Cell(c, t, 0, l.LoanNo ?? "", baseline, SKTextAlign.Left, fonts.Body);
            Cell(c, t, 1, borrower ? $"{l.MemberNo} {l.MemberName} · {l.SchemeName}" : l.SchemeName ?? "", baseline, SKTextAlign.Left, fonts.Body);
            Cell(c, t, 2, Date(l.SanctionDate), baseline, SKTextAlign.Center, fonts.Body);
            Cell(c, t, 3, l.Period > 0 ? l.Period.ToString(Invariant) : "", baseline, SKTextAlign.Right, fonts.Body);
            Cell(c, t, 4, Amount(l.Instalment, false), baseline, SKTextAlign.Right, fonts.Body);
            Cell(c, t, 5, Amount(l.Disbursed, true), baseline, SKTextAlign.Right, fonts.Body);
            Cell(c, t, 6, Amount(l.Outstanding, true), baseline, SKTextAlign.Right, fonts.Bold);
            Cell(c, t, 7, l.Demanded.ToString(Invariant), baseline, SKTextAlign.Right, fonts.Body);
            Cell(c, t, 8, Amount(l.PrincipalOverdue, false), baseline, SKTextAlign.Right, fonts.Body);
            Cell(c, t, 9, Amount(l.InterestDue, false), baseline, SKTextAlign.Right, fonts.Body);
            Cell(c, t, 10, Amount(l.PenalDue, false), baseline, SKTextAlign.Right, fonts.Body);
        }

        private void SpanRow(SKCanvas c, Table t, float y, string text)
        {
            c.DrawLine(t.X[0], y, t.X[0], y + RowHeight, ink.Medium);
            c.DrawLine(t.X[^1], y, t.X[^1], y + RowHeight, ink.Medium);
            c.DrawLine(t.X[0], y + RowHeight, t.X[^1], y + RowHeight, ink.Light);
            Text(c, text, t.X[0], t.X[^1] - t.X[0], y + 9.2f, SKTextAlign.Left, fonts.Italic, ink.Muted);
        }

        // ------------------------------------------------------------------ rows

        private void Cell(SKCanvas c, Table t, int column, string text, float baseline, SKTextAlign align, SKFont font, SKPaint? paint = null) =>
            Text(c, text, t.X[column], t.X[column + 1] - t.X[column], baseline, align, font, paint ?? ink.Text);

        private void Rules(SKCanvas c, Table t, float y, float h)
        {
            c.DrawLine(t.X[0], y, t.X[0], y + h, ink.Medium);
            c.DrawLine(t.X[^1], y, t.X[^1], y + h, ink.Medium);
            for (var i = 1; i < t.X.Length - 1; i++) c.DrawLine(t.X[i], y, t.X[i], y + h, ink.Light);
            c.DrawLine(Left, y + h, Left + tableWidth, y + h, ink.Light);
        }

        private void Band(SKCanvas c, float y, float h, string label, string? right)
        {
            c.DrawRect(SKRect.Create(Left, y, tableWidth, h), ink.BandFill);
            c.DrawRect(SKRect.Create(Left, y, tableWidth, h), ink.Medium);
            var rightWidth = right == null ? 0 : Math.Min(fonts.Body.MeasureText(right) + 12, tableWidth * .6f);
            Text(c, label, Left, tableWidth - rightWidth, y + h / 2 + 3, SKTextAlign.Left, fonts.Bold, ink.Text, 5);
            if (right != null) Text(c, right, Left + tableWidth - rightWidth, rightWidth, y + h / 2 + 3, SKTextAlign.Right, fonts.Body, ink.Text, 5);
        }

        private void Total(SKCanvas c, Table t, float y, SKPaint fill, string label, int firstAmount, Action<float> amounts)
        {
            const float h = TotalHeight;
            c.DrawRect(SKRect.Create(Left, y, tableWidth, h), fill);
            c.DrawLine(t.X[0], y, t.X[0], y + h, ink.Medium);
            c.DrawLine(t.X[^1], y, t.X[^1], y + h, ink.Medium);
            for (var i = firstAmount; i < t.X.Length - 1; i++) c.DrawLine(t.X[i], y, t.X[i], y + h, ink.Light);
            c.DrawLine(Left, y, Left + tableWidth, y, ink.Strong);
            c.DrawLine(Left, y + 1.8f, Left + tableWidth, y + 1.8f, ink.Strong);
            c.DrawLine(Left, y + h, Left + tableWidth, y + h, ink.Strong);
            Text(c, label, t.X[0], t.X[firstAmount] - t.X[0], y + h / 2 + 3.5f, SKTextAlign.Left, fonts.Bold, ink.Text, 5);
            amounts(y + h / 2 + 3.5f);
        }

        // Report 84 adds loan penal into the interest columns; report 85 gives penal columns of its own.
        private double[] SummaryValues(PersonalRegisterAccount a) => society
            ? [a.Opening, a.Received, a.Paid, a.Closing, a.IntOpening, a.IntAccrued, a.IntSettled, a.IntClosing,
               a.PenOpening, a.PenAccrued, a.PenSettled, a.PenClosing]
            : [a.Opening, a.Received, a.Paid, a.Closing, a.SummaryIntOpening, a.SummaryIntAccrued, a.SummaryIntSettled, a.SummaryIntClosing];

        private static bool HasInterest(PersonalRegisterAccount a) =>
            a.IntOpening != 0 || a.IntAccrued != 0 || a.IntSettled != 0 || a.IntClosing != 0;

        private static bool HasPenal(PersonalRegisterAccount a) =>
            a.PenOpening != 0 || a.PenAccrued != 0 || a.PenSettled != 0 || a.PenClosing != 0;

        private void SummaryRow(SKCanvas c, float y, PersonalRegisterAccount a)
        {
            Rules(c, summary, y, RowHeight);
            var baseline = y + 9.2f;
            Cell(c, summary, 0, AccountLabel(a), baseline, SKTextAlign.Left, fonts.Body);
            var values = SummaryValues(a);
            var penal = HasPenal(a);
            for (var i = 0; i < values.Length; i++)
            {
                // A closed account's principal closing is nil; the word says why. Penal closing prints only where there is penal.
                if (i == 3 && a.Closed) Cell(c, summary, 4, "closed", baseline, SKTextAlign.Right, fonts.SmallItalic, ink.Muted);
                else Cell(c, summary, i + 1, Amount(values[i], i is 3 or 7 || (i == 11 && penal)), baseline, SKTextAlign.Right, fonts.Body);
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

        // Report 85 also prints the interest and penal balances, where the account has any interest or penal.
        private void LedgerRow(SKCanvas c, Table t, float y, PersonalRegisterLine l, bool showInterest, bool showPenal)
        {
            Rules(c, t, y, RowHeight);
            var baseline = y + 9.2f;
            Cell(c, t, 0, Date(l.Date), baseline, SKTextAlign.Center, fonts.Body);
            Cell(c, t, 1, l.Particulars, baseline, SKTextAlign.Left, fonts.Body);
            Cell(c, t, 2, l.Voucher ?? "", baseline, SKTextAlign.Left, fonts.Body);
            double?[] values = society
                ? [l.Received, l.Paid, l.Balance, l.IntAccrued, l.IntSettled, showInterest ? l.IntBalance : null,
                   l.PenAccrued, l.PenSettled, showPenal ? l.PenBalance : null]
                : [l.Received, l.Paid, l.Balance, l.IntAccrued, l.IntSettled, l.PenAccrued, l.PenSettled];
            for (var i = 0; i < values.Length; i++)
                Cell(c, t, i + 3, Amount(values[i], i == 2 || (society && i is 5 or 8)), baseline, SKTextAlign.Right, fonts.Body);
        }

        private void Signatures(SKCanvas c, float y)
        {
            const float h = SignatureHeight;
            float[] centres = [Left + 75, pageWidth / 2, Left + tableWidth - 75];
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
