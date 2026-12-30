using System.Globalization;
using System.Text;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Hermetic AIP-160-subset filter parser (contract §7): parses the <c>filter</c> query DSL into
/// an AST of allowlisted predicates and compiles it to <b>parameterized SQL only</b> — zero string
/// interpolation of user input. Max 20 predicates, max depth 4; unknown fields, unindexed fields,
/// external joins, and array indexing (<c>skills[0]</c>) are rejected with structured
/// <see cref="PlatformApiErrorInfo"/> entries.
/// </summary>
public static class HermeticFilterParser
{
    public const int MaxPredicates = 20;
    public const int MaxDepth = 4;

    private enum NodeKind { And, Or }

    private abstract record Node(int Depth = 0);

    private sealed record LogicNode(NodeKind Kind, IReadOnlyList<Node> Children) : Node();

    private sealed record PredicateNode(string Field, string Op, string Value) : Node();

    private enum FieldType { String, Integer, Decimal, IsoInstant }

    /// <summary>Builds a structured filter error: field/reason/suggestion machine channels + human detail.</summary>
    private static PlatformApiErrorInfo Err(
        string? field,
        string reason,
        string detail,
        string? suggestion = null,
        int? offset = null) =>
        new(field, offset, null, reason, suggestion, detail);

    /// <summary>
    /// Field allowlist. <see cref="FieldSpec.SqlTemplate"/> contains exactly one
    /// <c>{0}</c> placeholder that receives the bound parameter name — user input never
    /// reaches the SQL text.
    /// </summary>
    private sealed record FieldSpec(
        string SqlTemplate,
        FieldType Type,
        IReadOnlyList<string> Operators,
        bool ExistsStyle);

    /// <summary>
    /// Allowlisted filter fields (contract §7). <c>categorySlug</c> resolves against
    /// <c>project_skills.name</c> — the only persisted per-project taxonomy today; a dedicated
    /// category column is deferred to the core 3NF track. <c>budgetMin</c>/<c>budgetMax</c>
    /// compare the decimal-exact feed columns via <c>CAST</c>; NULL rows simply never match.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, FieldSpec> Fields =
        new Dictionary<string, FieldSpec>(StringComparer.Ordinal)
        {
            ["sourceId"] = new("p.source_id", FieldType.String, ["="], false),
            ["categorySlug"] = new(
                "EXISTS (SELECT 1 FROM project_skills fs WHERE fs.project_id = p.project_id AND fs.name = {0})",
                FieldType.String, ["="], true),
            ["publishedAtUtc"] = new("COALESCE(p.enriched_at, p.discovered_at)", FieldType.IsoInstant, ["=", "!=", "<", "<=", ">", ">="], false),
            ["proposalCount"] = new("p.proposal_count", FieldType.Integer, ["=", "!=", "<", "<=", ">", ">="], false),
            ["budgetMin"] = new("CAST(f.budget_min AS REAL)", FieldType.Decimal, ["=", "!=", "<", "<=", ">", ">="], false),
            ["budgetMax"] = new("CAST(f.budget_max AS REAL)", FieldType.Decimal, ["=", "!=", "<", "<=", ">", ">="], false),
        };

    /// <summary>
    /// Parses <paramref name="filter"/> and compiles it to a WHERE fragment + parameters.
    /// Returns <see langword="false"/> with populated <paramref name="errors"/> on any violation.
    /// </summary>
    public static bool TryCompile(
        string? filter,
        out string whereSql,
        out List<(string Name, object Value)> parameters,
        out List<PlatformApiErrorInfo> errors)
    {
        whereSql = string.Empty;
        parameters = [];
        errors = [];
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        if (!filter.IsNormalized(NormalizationForm.FormC))
        {
            errors.Add(Err("filter", "non_nfc", "Filter expression must be UTF-8 NFC normalized."));
            return false;
        }

        var parser = new Parser(filter);
        if (!parser.TryParse(out var root, out var parseError, out var predicateCount))
        {
            errors.Add(parseError!);
            return false;
        }

        if (predicateCount > MaxPredicates)
        {
            errors.Add(Err("filter", "too_many_predicates",
                $"At most {MaxPredicates} predicates are allowed."));
            return false;
        }

        var compiler = new Compiler();
        var body = compiler.CompileNode(root!);
        parameters = compiler.Parameters;
        errors = compiler.Errors;
        if (compiler.Errors.Count > 0)
        {
            return false;
        }

        whereSql = $"WHERE {body}";
        return true;
    }

    /// <summary>Closest-match suggestion for unknown fields (drives the <c>suggestion</c> error field).</summary>
    public static string? SuggestField(string unknown)
    {
        var best = Fields.Keys
            .Select(candidate => (Candidate: candidate, Distance: EditDistance(unknown, candidate)))
            .Where(pair => pair.Distance <= 3)
            .OrderBy(pair => pair.Distance)
            .FirstOrDefault();
        return best.Candidate;
    }

    private static int EditDistance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) previous[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                current[j] = a[i - 1] == b[j - 1]
                    ? previous[j - 1]
                    : 1 + Math.Min(previous[j - 1], Math.Min(previous[j], current[j - 1]));
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }

    // ---------------- Parser ----------------

    private sealed class Parser
    {
        // Longest-first ordering is load-bearing: multi-char operators must win over their prefixes.
        private static readonly string[] Operators = ["!=", "<=", ">=", "=", "<", ">"];

        private readonly string _input;
        private int _pos;

        public Parser(string input) => _input = input;

        public bool TryParse(out Node? root, out PlatformApiErrorInfo? error, out int predicateCount)
        {
            root = null;
            error = null;
            predicateCount = 0;
            var node = ParseOr(0, ref predicateCount, ref error);
            if (error is not null)
            {
                return false;
            }

            SkipWhitespace();
            if (_pos != _input.Length)
            {
                error = SyntaxError("Unexpected trailing input.");
                return false;
            }

            root = node;
            return true;
        }

        private Node? ParseOr(int depth, ref int predicateCount, ref PlatformApiErrorInfo? error)
        {
            var parts = new List<Node> { ParseAnd(depth, ref predicateCount, ref error)! };
            if (error is not null) return null;
            while (true)
            {
                SkipWhitespace();
                if (!MatchKeyword("OR")) break;
                var right = ParseAnd(depth, ref predicateCount, ref error);
                if (error is not null) return null;
                parts.Add(right!);
            }

            return parts.Count == 1 ? parts[0] : new LogicNode(NodeKind.Or, parts);
        }

        private Node? ParseAnd(int depth, ref int predicateCount, ref PlatformApiErrorInfo? error)
        {
            var parts = new List<Node> { ParsePrimary(depth, ref predicateCount, ref error)! };
            if (error is not null) return null;
            while (true)
            {
                SkipWhitespace();
                if (!MatchKeyword("AND") && !MatchOperator("&&")) break;
                var right = ParsePrimary(depth, ref predicateCount, ref error);
                if (error is not null) return null;
                parts.Add(right!);
            }

            return parts.Count == 1 ? parts[0] : new LogicNode(NodeKind.And, parts);
        }

        private Node? ParsePrimary(int depth, ref int predicateCount, ref PlatformApiErrorInfo? error)
        {
            SkipWhitespace();
            if (Peek() == '(')
            {
                if (depth + 1 > MaxDepth)
                {
                    error = Err("filter", "max_depth_exceeded",
                        $"Filter nesting may not exceed {MaxDepth} levels.", offset: _pos);
                    return null;
                }

                _pos++;
                var inner = ParseOr(depth + 1, ref predicateCount, ref error);
                if (error is not null) return null;
                SkipWhitespace();
                if (Peek() != ')')
                {
                    error = SyntaxError("Expected ')'");
                    return null;
                }

                _pos++;
                return inner;
            }

            return ParsePredicate(ref predicateCount, ref error);
        }

        private Node? ParsePredicate(ref int predicateCount, ref PlatformApiErrorInfo? error)
        {
            SkipWhitespace();
            var fieldStart = _pos;
            var field = ReadIdentifier();
            if (field is null)
            {
                error = SyntaxError("Expected a field name");
                return null;
            }

            // Array indexing, dotted paths, and joins are all banned shapes.
            if (Peek() is '[' or '.')
            {
                error = Err(field, "field_not_allowlisted",
                    $"Field '{field}' does not support indexing or path traversal.", offset: fieldStart);
                return null;
            }

            SkipWhitespace();
            var op = ReadOperator();
            if (op is null)
            {
                error = SyntaxError($"Expected a comparison operator after '{field}'");
                return null;
            }

            SkipWhitespace();
            var value = ReadValue();
            if (value is null)
            {
                error = SyntaxError($"Expected a value after '{field} {op}'");
                return null;
            }

            predicateCount++;
            return new PredicateNode(field, op, value);
        }

        private string? ReadIdentifier()
        {
            var start = _pos;
            while (_pos < _input.Length && (char.IsLetterOrDigit(_input[_pos]) || _input[_pos] == '_'))
            {
                _pos++;
            }

            return _pos > start ? _input[start.._pos] : null;
        }

        private string? ReadOperator()
        {
            // Longest-first ordering is load-bearing: "!=" must win over "=".
            var match = Operators.FirstOrDefault(op => _input.AsSpan(_pos).StartsWith(op, StringComparison.Ordinal));
            if (match is null)
            {
                return null;
            }

            _pos += match.Length;
            return match;
        }

        private string? ReadValue()
        {
            SkipWhitespace();
            if (_pos >= _input.Length) return null;
            var c = _input[_pos];
            if (c is '"' or '\'')
            {
                var quote = c;
                _pos++;
                var sb = new StringBuilder();
                while (_pos < _input.Length && _input[_pos] != quote)
                {
                    if (_input[_pos] == '\\' && _pos + 1 < _input.Length)
                    {
                        _pos++;
                    }

                    sb.Append(_input[_pos++]);
                }

                if (_pos >= _input.Length) return null;
                _pos++;
                return sb.ToString();
            }

            var start = _pos;
            while (_pos < _input.Length && !char.IsWhiteSpace(_input[_pos])
                && _input[_pos] is not ('(' or ')' or '&'))
            {
                if (IsKeywordAhead()) break;
                _pos++;
            }

            return _pos > start ? _input[start.._pos] : null;
        }

        private bool IsKeywordAhead()
        {
            var rest = _input.AsSpan(_pos);
            return rest.StartsWith("AND", StringComparison.OrdinalIgnoreCase)
                && (rest.Length == 3 || char.IsWhiteSpace(rest[3]) || rest[3] == '(');
        }

        private bool MatchKeyword(string keyword)
        {
            var rest = _input.AsSpan(_pos);
            if (!rest.StartsWith(keyword, StringComparison.OrdinalIgnoreCase)) return false;
            var end = _pos + keyword.Length;
            if (end < _input.Length && (char.IsLetterOrDigit(_input[end]) || _input[end] == '_')) return false;
            _pos = end;
            return true;
        }

        private bool MatchOperator(string op)
        {
            if (!_input.AsSpan(_pos).StartsWith(op, StringComparison.Ordinal)) return false;
            _pos += op.Length;
            return true;
        }

        private char Peek() => _pos < _input.Length ? _input[_pos] : '\0';

        private void SkipWhitespace()
        {
            while (_pos < _input.Length && char.IsWhiteSpace(_input[_pos])) _pos++;
        }

        private PlatformApiErrorInfo SyntaxError(string reason) =>
            Err("filter", "syntax_error", reason, offset: _pos);
    }

    // ---------------- Compiler ----------------

    private sealed class Compiler
    {
        public List<(string Name, object Value)> Parameters { get; } = [];
        public List<PlatformApiErrorInfo> Errors { get; } = [];

        public string CompileNode(Node node)
        {
            return node switch
            {
                PredicateNode p => CompilePredicate(p),
                LogicNode n => CompileLogic(n),
                _ => string.Empty,
            };
        }

        private string CompileLogic(LogicNode node)
        {
            var joiner = node.Kind == NodeKind.And ? " AND " : " OR ";
            var parts = node.Children.Select(CompileNode).Where(s => s.Length > 0).ToList();
            return string.Join(joiner, parts.Select(s => $"({s})"));
        }

        private string CompilePredicate(PredicateNode predicate)
        {
            if (!Fields.TryGetValue(predicate.Field, out var spec))
            {
                Errors.Add(Err(predicate.Field, "not_allowlisted",
                    $"Filter field '{predicate.Field}' is not allowlisted.",
                    SuggestField(predicate.Field)));
                return string.Empty;
            }

            if (spec.ExistsStyle)
            {
                if (!string.Equals(predicate.Op, "=", StringComparison.Ordinal))
                {
                    Errors.Add(Err(predicate.Field, "operator_not_allowed",
                        $"Operator '{predicate.Op}' is not allowed on '{predicate.Field}'."));
                    return string.Empty;
                }

                return CompileValue(predicate, spec, existsStyle: true);
            }

            if (!spec.Operators.Contains(predicate.Op, StringComparer.Ordinal))
            {
                Errors.Add(Err(predicate.Field, "operator_not_allowed",
                    $"Operator '{predicate.Op}' is not allowed on '{predicate.Field}'."));
                return string.Empty;
            }

            return CompileValue(predicate, spec, existsStyle: false);
        }

        private string CompileValue(PredicateNode predicate, FieldSpec spec, bool existsStyle)
        {
            var paramName = $"@f{Parameters.Count}";
            switch (spec.Type)
            {
                case FieldType.String:
                    Parameters.Add((paramName, predicate.Value));
                    break;
                case FieldType.Integer:
                    var intText = TextNormalization.ToAsciiDigits(PlainString.From(predicate.Value)).Value;
                    if (!long.TryParse(intText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intValue))
                    {
                        Errors.Add(Err(predicate.Field, "type_mismatch",
                            $"'{predicate.Value}' is not an integer."));
                        return string.Empty;
                    }

                    Parameters.Add((paramName, intValue));
                    break;
                case FieldType.Decimal:
                    var decText = TextNormalization.ToAsciiDigits(PlainString.From(predicate.Value)).Value;
                    if (!double.TryParse(decText, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var realValue)
                        || !double.IsFinite(realValue)
                        || realValue < 0)
                    {
                        Errors.Add(Err(predicate.Field, "type_mismatch",
                            $"'{predicate.Value}' is not a non-negative decimal."));
                        return string.Empty;
                    }

                    // Bind as double (SQLite REAL) — Microsoft.Data.Sqlite binds decimal as TEXT,
                    // which silently breaks numeric range comparisons against CAST(... AS REAL).
                    Parameters.Add((paramName, realValue));
                    break;
                case FieldType.IsoInstant:
                    if (!CanonicalTimestamp.TryParseUtc(predicate.Value, out var parsedInstant))
                    {
                        Errors.Add(Err(predicate.Field, "type_mismatch",
                            $"'{predicate.Value}' is not an ISO-8601 UTC instant."));
                        return string.Empty;
                    }

                    Parameters.Add((paramName, CanonicalTimestamp.FormatUtc(UtcInstant.From(parsedInstant))));
                    break;
            }

            if (existsStyle)
            {
                // EXISTS-style: the template embeds {0} as the comparison target inside the
                // subquery — equality is the only allowed operator.
                return string.Format(CultureInfo.InvariantCulture, spec.SqlTemplate, paramName);
            }

            var expression = string.Format(CultureInfo.InvariantCulture, spec.SqlTemplate, paramName);
            return $"{expression} {predicate.Op} {paramName}";
        }
    }
}
