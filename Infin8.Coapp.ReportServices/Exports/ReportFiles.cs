using System.Text;
using Infin8.Coapp.Utility;
using SkiaSharp;
using static Infin8.Coapp.Reporting.ReportExpressions;

namespace Infin8.Coapp.Reporting;

internal static class ReportFiles
{
    internal static byte[] Workbook(ReportTable table) => ReportWorkbook.Write(table.Heading, Widths(table), table.Rows);

    private static double[] Widths(ReportTable table) => table.Widths.Count > 0 ? table.Widths.Select(w => Math.Max(.6, w)).ToArray() : [6];

    internal static byte[] Pdf(ReportTable table)
    {
        using var output = new MemoryStream();
        using var document = SKDocument.CreatePdf(output);
        using var regular = new SKFont(SKTypeface.Default, 9);
        using var boldFace = SKTypeface.FromFamilyName(null, SKFontStyle.Bold);
        using var bold = new SKFont(boldFace, 9);
        using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var shade = new SKPaint { Color = new SKColor(231, 237, 242) };
        var weights = Widths(table);
        float width = weights.Sum() > 7.5 || weights.Length > 8 ? 842 : 595;
        float height = width == 842 ? 595 : 842;
        if (table.PageWidth > 0 && table.PageHeight > 0)
            (width, height) = (table.PageWidth, table.PageHeight);
        if (table.Forms.Count > 0)
        {
            foreach (var form in table.Forms)
            {
                var pageCanvas = document.BeginPage(width, height);
                foreach (var item in form)
                {
                    if (item.Image != null)
                    {
                        using var image = SKBitmap.Decode(item.Image);
                        if (image == null) continue;
                        float scale = Math.Min(item.Width / image.Width, item.Height / image.Height);
                        pageCanvas.DrawBitmap(image, SKRect.Create(item.X, item.Y, image.Width * scale, image.Height * scale));
                        continue;
                    }
                    using var font = new SKFont(item.Bold ? boldFace : SKTypeface.Default, item.FontSize);
                    var available = Math.Max(1, item.Width - 2);
                    var lines = Wrap(item.Text, available, font);
                    while (font.Size > 6 && lines.Count * font.Size * 1.08f > item.Height + 1)
                    {
                        font.Size -= .5f;
                        lines = Wrap(item.Text, available, font);
                    }
                    var align = item.Align == "Right" ? SKTextAlign.Right : item.Align == "Center" ? SKTextAlign.Center : SKTextAlign.Left;
                    var x = item.X + (align == SKTextAlign.Right ? available : align == SKTextAlign.Center ? available / 2 : 1);
                    for (int i = 0; i < lines.Count; i++)
                        pageCanvas.DrawText(lines[i], x, item.Y + font.Size + i * font.Size * 1.08f, align, font, ink);
                }
                document.EndPage();
            }
            document.Close();
            return output.ToArray();
        }
        const float lineHeight = 12;
        float margin = table.PageWidth > 0 ? table.LeftMargin : 25;
        float right = table.PageWidth > 0 ? table.RightMargin : 25;
        float usable = width - margin - right;
        // Address labels are positioned for the window of an envelope on an A4 sheet.
        bool positionedLabels = table.TopMargin > height / 2;
        var widths = weights.Select(w => (float)(w / weights.Sum() * usable)).ToArray();
        SKCanvas canvas = null!;
        float y = 0;
        int page = 0;
        void BeginPage()
        {
            if (page++ > 0) document.EndPage();
            canvas = document.BeginPage(width, height);
            y = table.TopMargin > 0 ? table.TopMargin : 25;
            if (positionedLabels) return;
            // Society, report header and title, centred over the table.
            foreach (var title in table.Heading)
                foreach (var line in Wrap(title, usable, bold))
                { y += lineHeight; canvas.DrawText(line, margin + usable / 2, y, SKTextAlign.Center, bold, ink); }
            y += 7;
            canvas.DrawText($"Page {page}", width - right, height - 10, SKTextAlign.Right, regular, ink);
        }
        void Draw(SheetRow row, bool repeatHeaders)
        {
            var font = row.Header || row.Emphasis ? bold : regular;
            var lines = new List<(float X, float Width, bool Right, List<string> Text)>();
            var photos = new List<(float X, float Width, byte[] Data)>();
            float x = margin;
            int col = 0;
            foreach (var c in row.Cells)
            {
                var w = widths.Skip(col).Take(c.Span).Sum();
                bool numeric = c.Value is decimal or float or double or int or long;
                var text = c.NumberFormat != null && c.Value is IFormattable value
                    ? value.ToString(c.NumberFormat, System.Globalization.CultureInfo.InvariantCulture) : Display(c.Value);
                if (c.Image != null) photos.Add((x, w, c.Image));
                lines.Add((x, w, numeric, numeric ? [text] : Wrap(text, Math.Max(3, w - 5), font)));
                x += w; col += c.Span;
            }
            int count = Math.Max(1, lines.Max(l => l.Text.Count));
            if (repeatHeaders && y + count * lineHeight + (photos.Count > 0 ? 55 : 0) + 4 > height - 24)
            {
                BeginPage();
                foreach (var h in table.Rows.Where(r => r.Header)) Draw(h, false);
            }
            foreach (var photo in photos)
            {
                using var bitmap = SKBitmap.Decode(photo.Data);
                if (bitmap == null) continue;
                var scale = Math.Min((photo.Width - 4) / bitmap.Width, 52f / bitmap.Height);
                canvas.DrawBitmap(bitmap, SKRect.Create(photo.X + 2, y, bitmap.Width * scale, bitmap.Height * scale));
            }
            if (photos.Count > 0) y += 55;
            for (int i = 0; i < count; i++)
            {
                if (y + lineHeight + 2 > height - 24) BeginPage();
                if (row.Header) canvas.DrawRect(margin, y, usable, lineHeight + 2, shade);
                foreach (var l in lines.Where(l => i < l.Text.Count))
                {
                    // Keep monetary values together even on wide statutory statements.
                    font.ScaleX = l.Right ? Math.Min(1, Math.Max(1, l.Width - 4) / Math.Max(1, font.MeasureText(l.Text[i]))) : 1;
                    canvas.DrawText(l.Text[i], l.Right ? l.X + l.Width - 2 : l.X + 2, y + 10,
                        l.Right ? SKTextAlign.Right : SKTextAlign.Left, font, ink);
                    font.ScaleX = 1;
                }
                y += lineHeight;
            }
            y += 3;
        }
        BeginPage();
        for (int i = 0; i < table.Rows.Count; i++)
        {
            if (table.PageBreaks.Contains(i))
            {
                BeginPage();
                if (!positionedLabels)
                    foreach (var header in table.Rows.Where(r => r.Header)) Draw(header, false);
            }
            Draw(table.Rows[i], !table.Rows[i].Header);
        }
        document.EndPage(); document.Close();
        return output.ToArray();
    }

    internal static List<string> Wrap(string text, float width, SKFont font)
    {
        var result = new List<string>();
        foreach (var paragraph in text.Replace("\r", "").Split('\n'))
        {
            string line = "";
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var next = line.Length == 0 ? word : line + " " + word;
                if (font.MeasureText(next) <= width) { line = next; continue; }
                if (line.Length > 0) result.Add(line);
                line = "";
                foreach (var ch in word.EnumerateRunes())
                {
                    if (line.Length > 0 && font.MeasureText(line + ch) > width) { result.Add(line); line = ""; }
                    line += ch.ToString();
                }
            }
            result.Add(line);
        }
        return result;
    }
}
