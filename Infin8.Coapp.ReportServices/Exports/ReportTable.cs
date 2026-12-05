using Infin8.Coapp.Utility;
using System.Collections;
using System.Data;
using System.Globalization;
using System.Xml.Linq;
using static Infin8.Coapp.Reporting.ReportExpressions;

namespace Infin8.Coapp.Reporting;

internal sealed class ReportTable
{
    internal List<SheetRow> Rows { get; } = [];
    internal List<string> Heading { get; } = [];
    internal List<double> Widths { get; } = [];
    internal sealed record FormItem(float X, float Y, float Width, float Height, float FontSize, bool Bold, string? Align, string Text, byte[]? Image);
    internal List<List<FormItem>> Forms { get; } = [];
    internal HashSet<int> PageBreaks { get; } = [];
    internal float LeftMargin { get; }
    internal float RightMargin { get; }
    internal float TopMargin { get; }
    internal float PageWidth { get; }
    internal float PageHeight { get; }
    private readonly ReportExpressions expressions = new();
    private readonly Func<object?, byte[]?> readPhoto = _ => null;
    private int serial;
    private int groupSerial;

    internal ReportTable(IEnumerable<string> headings, double[] widths, List<SheetRow> rows)
    {
        Heading.AddRange(headings);
        Widths.AddRange(widths);
        Rows.AddRange(rows);
    }

    internal ReportTable(Stream definition, string title, Dictionary<string, string> parameters, Dictionary<string, object> sources, Func<object?, byte[]?> readPhoto)
    {
        this.readPhoto = readPhoto;
        var root = XElement.Load(definition);
        foreach (var element in root.DescendantsAndSelf()) element.Name = element.Name.LocalName;
        foreach (var (key, value) in parameters) expressions.Parameters[key] = value;
        foreach (var (name, data) in sources)
            expressions.Sources[name] = new Scope(ReadRows(data));
        var main = expressions.Sources.Values.First();
        foreach (var dataset in root.Descendants("DataSet"))
        {
            var scope = expressions.Sources.GetValueOrDefault((string)dataset.Attribute("Name")!) ?? main;
            expressions.Sources.TryAdd((string)dataset.Attribute("Name")!, scope);
            foreach (var field in dataset.Descendants("Field"))
            {
                var alias = (string)field.Attribute("Name")!;
                var key = field.Element("DataField")?.Value;
                if (key == null || alias.Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var row in scope.Rows)
                    if (row.TryGetValue(key, out var value)) row.TryAdd(alias, value);
            }
        }
        var page = root.Descendants("Page").FirstOrDefault();
        LeftMargin = Points(page, "LeftMargin");
        RightMargin = Points(page, "RightMargin");
        TopMargin = Points(page, "TopMargin");
        PageWidth = Points(page, "PageWidth");
        PageHeight = Points(page, "PageHeight");
        var items = root.Descendants("Body").First().Element("ReportItems")!;
        var tablix = items.Descendants("Tablix").FirstOrDefault();
        var source = tablix?.Element("DataSetName")?.Value;
        if (source != null) main = expressions.Sources.GetValueOrDefault(source) ?? main;
        foreach (var box in root.Descendants("PageHeader").Descendants("Textbox").OrderBy(b => Length(b.Element("Top"))))
            AddHeading(Display(Content(box, main)));
        if (Heading.Count == 0) AddHeading(parameters.GetValueOrDefault("paramSocietyName") ?? "");
        if (!Heading.Any(h => h.Contains(title, StringComparison.OrdinalIgnoreCase))) AddHeading(title);
        if (main.Rows.Count == 0) { Rows.Add(new([new("No records for this selection.")])); return; }

        if (tablix == null)
        {
            foreach (var record in main.Rows)
            {
                var scope = new Scope([record]);
                // A form uses First(field, dataset) for the currently selected bond/member.
                foreach (var name in expressions.Sources.Keys.Where(k => expressions.Sources[k] == main).ToList())
                    expressions.Sources[name] = scope;
                List<FormItem> form = [];
                foreach (var item in items.Descendants().Where(i => i.Name == "Textbox" || i.Name == "Image"))
                {
                    float Position(string key) => Points(item, key) + item.Ancestors("Rectangle").Sum(r => Points(r, key));
                    var style = item.Descendants("TextRun").FirstOrDefault()?.Element("Style");
                    var size = Points(style, "FontSize");
                    var value = item.Name == "Textbox" ? Content(item, scope) : Photo(item, scope);
                    if (value == null) continue;
                    var format = style?.Element("Format")?.Value;
                    var text = value is IFormattable number && !string.IsNullOrEmpty(format)
                        ? number.ToString(format, CultureInfo.InvariantCulture) : Display(value);
                    form.Add(new(Points(page, "LeftMargin") + Position("Left"), Points(page, "TopMargin") + Position("Top"),
                        Points(item,"Width"), Points(item,"Height"), size > 0 ? size : 10, style?.Element("FontWeight")?.Value == "Bold",
                        item.Descendants("TextAlign").FirstOrDefault()?.Value, value is byte[] ? "" : text, value as byte[]));
                }
                Forms.Add(form);
                foreach (var item in items.Elements().OrderBy(e => Length(e.Element("Top")))) AddFormItems(item, scope);
                foreach (var name in expressions.Sources.Keys.Where(k => expressions.Sources[k] == scope).ToList())
                    expressions.Sources[name] = main;
            }
            var fields = items.Descendants("Value").SelectMany(v => System.Text.RegularExpressions.Regex.Matches(v.Value,
                @"Fields!(\w+)\.Value", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value))
                .Where(k => !k.Equals("memberphoto", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).Where(k => main.Rows.Any(r => r.GetValueOrDefault(k) is not (null or byte[]))).ToList();
            if (fields.Count > 0)
            {
                Rows.Add(new(fields.Select(k => new SheetCell(k)).ToList(), Header: true));
                foreach (var record in main.Rows) Rows.Add(new(fields.Select(k => new SheetCell(record.GetValueOrDefault(k))).ToList()));
                Widths.AddRange(fields.Select(k => Math.Max(1.2, k.Length / 9d)));
            }
            return;
        }
        var sides = tablix.Element("TablixRowHierarchy")!.Descendants("TablixHeader")
            .GroupBy(h => h.Ancestors("TablixMember").Count()).OrderBy(g => g.Key)
            .Select(g => Length(g.First().Element("Size"))).ToList();
        Widths.AddRange(sides);
        Widths.AddRange(tablix.Element("TablixBody")!.Element("TablixColumns")!.Elements().Select(c => Length(c.Element("Width"))));
        var body = items.Elements().OrderBy(e => Length(e.Element("Top"))).ToList();
        var position = body.IndexOf(tablix);
        AddBands(body.Take(position), main);
        AddTable(tablix, main, sides.Count);
        AddBands(body.Skip(position + 1), main);
        AddBands(root.Descendants("PageFooter").Descendants("Textbox"), main);
    }

    private void AddBands(IEnumerable<XElement> items, Scope scope)
    {
        var boxes = items.SelectMany(i => i.DescendantsAndSelf("Textbox"))
            .Select(b => new { Value = Content(b, scope), Top = Length(b.Element("Top")), Left = Length(b.Element("Left")) })
            .Where(b => Display(b.Value).Length > 0 && !Heading.Contains(Display(b.Value)));
        foreach (var line in boxes.GroupBy(b => Math.Round(b.Top * 24)).OrderBy(g => g.Key))
        {
            List<SheetCell> cells = [];
            var groups = line.OrderBy(b => b.Left).GroupBy(b =>
            {
                int index = 0;
                double start = 0;
                while (index < Widths.Count - 1 && start + Widths[index] / 2 < b.Left)
                    start += Widths[index++];
                return index;
            }).ToList();
            if (groups[0].Key > 0) cells.Add(new(null, groups[0].Key));
            for (int i = 0; i < groups.Count; i++)
            {
                var group = groups[i];
                var end = i + 1 == groups.Count ? Widths.Count : groups[i + 1].Key;
                cells.Add(new(group.Count() == 1 ? group.First().Value : string.Join(" ", group.Select(b => Display(b.Value))), end - group.Key));
            }
            Rows.Add(new(cells));
        }
    }

    private void AddHeading(string text) { if (!string.IsNullOrWhiteSpace(text) && !Heading.Contains(text)) Heading.Add(text); }
    private void AddFormItems(XElement item, Scope scope)
    {
        foreach (var box in item.DescendantsAndSelf("Textbox").OrderBy(e => Length(e.Element("Top"))).ThenBy(e => Length(e.Element("Left"))))
        {
            var value = Content(box, scope);
            if (Display(value).Length > 0) Rows.Add(new([new(value, Math.Max(1, Widths.Count))]));
        }
    }

    private static float Points(XElement? item, string key) => (float)(72 * Length(item?.Element(key)));

    private static double Length(XElement? element)
    {
        var s = element?.Value ?? "0";
        var n = double.Parse(s.TrimEnd('i','n','c','m','p','t'), CultureInfo.InvariantCulture);
        return s.EndsWith("cm") ? n / 2.54 : s.EndsWith("mm") ? n / 25.4 : s.EndsWith("pt") ? n / 72 : n;
    }

    private byte[]? Photo(XElement image, Scope scope)
    {
        var value = expressions.Value(image.Element("Value")?.Value, scope);
        return readPhoto(value ?? scope.Rows.FirstOrDefault()?.GetValueOrDefault("MemberPhoto"));
    }

    private object? Content(XElement? node, Scope scope)
    {
        if (node == null) return null;
        if (node.Descendants("Textbox").Skip(1).Any())
            return string.Join("\n", node.Descendants("Textbox").OrderBy(b => Length(b.Element("Top")))
                .ThenBy(b => Length(b.Element("Left"))).Select(b => Display(Content(b, scope))).Where(t => t.Length > 0));
        var runs = node.Descendants("TextRun").Select(run => run.Element("Value")?.Value)
            .Where(s => !string.IsNullOrWhiteSpace(s) && !s.Contains("Globals!")).ToList();
        if (runs.Count == 1) return expressions.Value(runs[0], scope);
        return string.Join(" ", runs.Select(s => Display(expressions.Value(s, scope))).Where(s => s.Length > 0));
    }

    private void AddTable(XElement table, Scope main, int sideColumns)
    {
        var members = table.Element("TablixRowHierarchy")!.Element("TablixMembers")!;
        var leaves = members.Descendants("TablixMember").Where(m => m.Element("TablixMembers") == null).ToList();
        var templates = table.Descendants("TablixBody").First().Element("TablixRows")!.Elements().ToList();
        var byMember = leaves.Zip(templates).ToDictionary(p => p.First, p => p.Second);
        bool beforeDetails = true;
        void Visit(XElement member, Scope parent, List<SheetCell> sides)
        {
            var group = member.Element("Group");
            var key = group?.Descendants("GroupExpression").FirstOrDefault()?.Value;
            IEnumerable<Scope> groups = [parent];
            if (group != null)
            {
                beforeDetails = false;
                var ordered = Sort(member, parent.Rows);
                groups = key == null ? ordered.Select(r => new Scope([r], ++serial, parent.GroupSerial))
                    : ordered.GroupBy(r => expressions.Value(key, new Scope([r])))
                        .Select(g => new Scope(g.ToList(), serial + 1, ++groupSerial));
            }
            bool firstGroup = true;
            foreach (var scope in groups)
            {
                var pageBreak = group?.Element("PageBreak")?.Element("BreakLocation")?.Value;
                if (!firstGroup && pageBreak is "Between" or "End" or "Start" or "StartAndEnd") PageBreaks.Add(Rows.Count);
                firstGroup = false;
                if (group?.Attribute("Name") is {} name) expressions.Sources[name.Value] = scope;
                var next = new List<SheetCell>(sides);
                if (member.Element("TablixHeader") is {} side) next.Add(new(Content(side, scope)));
                if (member.Element("TablixMembers") is {} children)
                {
                    foreach (var child in children.Elements()) Visit(child, scope, next);
                }
                else
                {
                    while (next.Count < sideColumns) next.Add(new(null));
                    int covered = 0;
                    foreach (var col in byMember[member].Element("TablixCells")!.Elements())
                    {
                        if (covered > 0) { covered--; continue; }
                        var content = col.Element("CellContents");
                        var span = (int?)content?.Element("ColSpan") ?? 1;
                        covered = span - 1;
                        var value = Content(content, scope);
                        var numberFormat = content?.Descendants("TextRun").Count() == 1
                            ? content.Descendants("Format").FirstOrDefault()?.Value : null;
                        var image = content?.Descendants("Image").FirstOrDefault(e => e.Element("Source")?.Value == "Database");
                        var photo = image == null ? null : Photo(image, scope);
                        next.Add(new(value, span, numberFormat, photo));
                    }
                    if (next.Any(c => Display(c.Value).Length > 0))
                        Rows.Add(new(next, beforeDetails, group == null));
                }
            }
        }
        foreach (var member in members.Elements()) Visit(member, main with { Rows = Sort(table, main.Rows).ToList() }, []);
    }
    private IEnumerable<Dictionary<string, object?>> Sort(XElement node, List<Dictionary<string,object?>> rows)
    {
        IOrderedEnumerable<Dictionary<string, object?>>? sorted = null;
        foreach (var sort in node.Element("SortExpressions")?.Elements() ?? [])
        {
            object? Key(Dictionary<string, object?> r) => expressions.Value(sort.Element("Value")?.Value, new Scope([r]));
            bool descending = sort.Element("Direction")?.Value == "Descending";
            sorted = sorted == null ? descending ? rows.OrderByDescending(Key) : rows.OrderBy(Key)
                : descending ? sorted.ThenByDescending(Key) : sorted.ThenBy(Key);
        }
        return sorted ?? rows.AsEnumerable();
    }

    private static List<Dictionary<string, object?>> ReadRows(object data)
    {
        if (data is DataTable table)
            return table.Rows.Cast<DataRow>().Select(r => table.Columns.Cast<DataColumn>().ToDictionary(c => c.ColumnName,
                c => r.IsNull(c) ? null : r[c], StringComparer.OrdinalIgnoreCase)).ToList();
        return ((IEnumerable)data).Cast<object>().Select(row => row.GetType().GetProperties().ToDictionary(
            p => p.Name, p => p.GetValue(row), StringComparer.OrdinalIgnoreCase)).ToList();
    }
}
