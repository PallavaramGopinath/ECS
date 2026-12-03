using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.VisualBasic;
using Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace Infin8.Coapp.Reporting;

// The catalogue's table and form expressions are read as syntax. Only these report operations
// are evaluated. Report code and external assemblies are never executed.
internal sealed partial class ReportExpressions
{
    internal sealed record Scope(List<Dictionary<string, object?>> Rows, int Serial = 0, int GroupSerial = 0);
    internal Dictionary<string, Scope> Sources { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string, string> Parameters { get; } = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ExpressionSyntax> expressions = new();
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    [GeneratedRegex(@"\b(Fields|Parameters)!(\w+)\.Value\b", RegexOptions.IgnoreCase)]
    private static partial Regex References();

    public object? Value(string? expression, Scope scope)
    {
        if (expression?.StartsWith('=') != true) return expression;
        if (!expressions.TryGetValue(expression, out var syntax))
        {
            var source = References().Replace(expression[1..], "$1(\"$2\")").Replace("\r", " ").Replace("\n", " ");
            syntax = SyntaxFactory.ParseExpression(source);
            if (syntax.ContainsDiagnostics) throw new FormatException($"Unsupported report expression {expression}");
            expressions.Add(expression, syntax);
        }
        return Evaluate(syntax, scope);
    }

    private object? Evaluate(ExpressionSyntax expression, Scope scope)
    {
        switch (expression)
        {
            case LiteralExpressionSyntax literal: return literal.Token.Value;
            case PredefinedCastExpressionSyntax cast when cast.Keyword.Text.Equals("CStr", StringComparison.OrdinalIgnoreCase): return Display(Evaluate(cast.Expression, scope));
            case ParenthesizedExpressionSyntax parenthesis: return Evaluate(parenthesis.Expression, scope);
            case BinaryExpressionSyntax binary:
                var l = Evaluate(binary.Left, scope);
                var r = Evaluate(binary.Right, scope);
                return binary.OperatorToken.Text.ToLowerInvariant() switch
                {
                    "is" => Equals(l, r), "isnot" => !Equals(l, r),
                    "&" => Display(l) + Display(r),
                    "+" when l is string || r is string => Display(l) + Display(r),
                    "+" => Number(l) + Number(r), "-" => Number(l) - Number(r),
                    "*" => Number(l) * Number(r), "/" => Number(l) / Number(r),
                    "=" => Compare(l, r) == 0, "<>" => Compare(l, r) != 0,
                    ">" => Compare(l, r) > 0, "<" => Compare(l, r) < 0,
                    ">=" => Compare(l, r) >= 0, "<=" => Compare(l, r) <= 0,
                    _ => throw new FormatException($"Unsupported report operator {binary.OperatorToken}")
                };
            case UnaryExpressionSyntax unary when unary.OperatorToken.Text == "-": return -Number(Evaluate(unary.Operand, scope));
            case InvocationExpressionSyntax call:
                var args = call.ArgumentList.Arguments.Select(a => ((SimpleArgumentSyntax)a).Expression).ToArray();
                object? Arg(int n) => Evaluate(args[n], scope);
                var name = call.Expression.ToString().ToLowerInvariant();
                if (call.Expression is MemberAccessExpressionSyntax access && access.Expression != null)
                {
                    if (access.Name.Identifier.Text.Equals("ToUpper", StringComparison.OrdinalIgnoreCase))
                        return Display(Evaluate(access.Expression, scope)).ToUpperInvariant();
                    if (access.Name.Identifier.Text.Equals("ToString", StringComparison.OrdinalIgnoreCase))
                        return Display(Evaluate(access.Expression, scope));
                }
                switch (name)
                {
                    case "fields": return scope.Rows.FirstOrDefault()?.GetValueOrDefault((string)Arg(0)!);
                    case "parameters": return Parameters.GetValueOrDefault((string)Arg(0)!);
                    case "first":
                    case "sum":
                        var range = args.Length > 1 ? Sources.GetValueOrDefault((string)Arg(1)!) ?? scope : scope;
                        return name == "first" ? Evaluate(args[0], range)
                            : range.Rows.Sum(row => Number(Evaluate(args[0], new Scope([row]))));
                    case "iif": return Convert.ToBoolean(Arg(0)) ? Arg(1) : Arg(2);
                    case "switch":
                        for (var i = 0; i + 1 < args.Length; i += 2)
                            if (Convert.ToBoolean(Arg(i))) return Arg(i + 1);
                        return null;
                    case "format":
                    case "formatdatetime":
                        var value = Arg(0);
                        if (value is DateTime || value == null) return value;
                        return value is IFormattable formatted ? formatted.ToString(Display(Arg(1)), Culture) : value;
                    case "trim": return Display(Arg(0)).Trim();
                    case "len": return Display(Arg(0)).Length;
                    case "str": case "cstr": return Display(Arg(0));
                    case "chr": return ((char)Convert.ToInt32(Arg(0))).ToString();
                    case "isnothing": return Arg(0) == null;
                    case "monthname": var m = Convert.ToInt32(Arg(0)); return m is >= 1 and <= 12 ? Culture.DateTimeFormat.GetMonthName(m) : "";
                    case "rownumber": return scope.Serial;
                    case "code.getserialno": case "runningvalue": return scope.GroupSerial;
                }
                break;
            case MemberAccessExpressionSyntax newline when newline.ToString().Equals("System.Environment.NewLine", StringComparison.OrdinalIgnoreCase): return "\n";
            case MemberAccessExpressionSyntax member when member.Name.Identifier.Text.Equals("ToUpper", StringComparison.OrdinalIgnoreCase):
                return Display(Evaluate(member.Expression!, scope)).ToUpperInvariant();
        }
        throw new FormatException($"Unsupported report expression {expression}");
    }
    private static int Compare(object? a, object? b) =>
        a is string && b is string ? string.CompareOrdinal((string)a, (string)b) : Number(a).CompareTo(Number(b));
    private static decimal Number(object? value) => value == null ? 0 : Convert.ToDecimal(value, Culture);
    internal static string Display(object? value) => value switch
    {
        DateTime date => date.ToString("dd-MM-yyyy", Culture),
        double or decimal or float => ((IFormattable)value).ToString("#,##0.00####", Culture),
        _ => Convert.ToString(value, Culture)?.Trim() ?? ""
    };
}
