using System.Globalization;

namespace KeplerGrid.Data;

/// <summary>Raised for malformed filter expressions. Carries the offending position.</summary>
public sealed class FilterParseException(string message, int position) : FormatException(message)
{
    /// <summary>Zero-based index into the expression where parsing failed; -1 when unknown.</summary>
    public int Position { get; } = position;
}

/// <summary>
/// Parses the filter-row expression language into a <see cref="FilterCriterion"/>.
/// </summary>
/// <remarks>
/// <para>
/// Grammar (precedence low to high: <c>OR</c> &lt; <c>AND</c> &lt; <c>NOT</c> &lt; comparison):
/// </para>
/// <code>
/// expr       := or
/// or         := and ( ("OR" | "||") and )*
/// and        := not ( ("AND" | "&amp;&amp;") not )*
/// not        := ("NOT" | "!") not | primary
/// primary    := "(" expr ")" | comparison
/// comparison := op operand            -- typed comparison: = == &lt;&gt; != &lt; &lt;= &gt; &gt;=
///             | operand                -- bare value: default operator (Contains) on display text
///             | operand "*"            -- StartsWith
///             | "*" operand            -- EndsWith
///             | "NULL" | "NOT NULL" | "EMPTY" | "NOT EMPTY"
/// operand    := '"' ('""' | [^"])* '"' | literal
/// </code>
/// <para>
/// Keywords are case-insensitive. Quoted strings are atomic (never scanned for operators, never
/// trimmed) and escape <c>"</c> by doubling. Bare literals are trimmed. Operands of explicit
/// operators are parsed as <paramref name="dataType"/>; bare values are never type-converted —
/// they match display text, so <c>42</c> in an integer column matches 142 and 420 as well.
/// </para>
/// <para>
/// An <c>operandResolver</c> (the grid passes <see cref="ItemProperty.ResolveFilterOperand"/>) gets
/// the first say on a typed operand: a foreign key's display value typed after an operator resolves
/// to the key it denotes, so <c>=Engineering</c> filters on the key while the cell shows the title.
/// A <see langword="null"/> result defers to the typed conversion; when neither fits, the error
/// names both.
/// </para>
/// </remarks>
public static class FilterParser
{
    private static readonly char[] OperatorStart = { '=', '<', '>', '!' };

    /// <summary>Parses an expression for a column of type <paramref name="dataType"/>.</summary>
    /// <exception cref="FilterParseException">The expression is malformed.</exception>
    public static FilterCriterion Parse(string? expression, Type dataType, FilterOperator defaultOperator = FilterOperator.Contains, Func<string, object?>? operandResolver = null)
    {
        if (TryParse(expression, dataType, out var criterion, out var error, defaultOperator, operandResolver))
        {
            return criterion;
        }

        throw error!;
    }

    /// <summary>Tries to parse without throwing.</summary>
    public static bool TryParse(string? expression, Type dataType, out FilterCriterion criterion, out FilterParseException? error, FilterOperator defaultOperator = FilterOperator.Contains, Func<string, object?>? operandResolver = null)
    {
        ArgumentNullException.ThrowIfNull(dataType);

        if (string.IsNullOrWhiteSpace(expression))
        {
            criterion = Filter.MatchAll;
            error = null;
            return true;
        }

        try
        {
            criterion = new Parser(expression, dataType, defaultOperator, operandResolver).ParseAll();
            error = null;
            return true;
        }
        catch (FilterParseException ex)
        {
            criterion = null!;
            error = ex;
            return false;
        }
    }

    /// <summary>
    /// The typed conversion an explicit operator's operand goes through: a string as is, an enum
    /// by name, dates invariantly, numbers by <see cref="Convert.ChangeType"/>. <see langword="false"/>
    /// when the text does not fit the type (and for <see langword="null"/>).
    /// </summary>
    public static bool TryConvert(string? text, Type dataType, out object? value)
    {
        ArgumentNullException.ThrowIfNull(dataType);
        value = null;
        if (text is null) return false;

        dataType = Nullable.GetUnderlyingType(dataType) ?? dataType;
        try
        {
            if (dataType == typeof(string)) value = text;
            else if (dataType == typeof(bool)) value = bool.Parse(text);
            else if (dataType.IsEnum) value = Enum.Parse(dataType, text, ignoreCase: true);
            else if (dataType == typeof(Guid)) value = Guid.Parse(text);
            else if (dataType == typeof(DateTime)) value = DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces);
            else if (dataType == typeof(DateTimeOffset)) value = DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces);
            else if (dataType == typeof(TimeSpan)) value = TimeSpan.Parse(text, CultureInfo.InvariantCulture);
            else value = Convert.ChangeType(text, dataType, CultureInfo.InvariantCulture);

            return true;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or InvalidCastException or ArgumentException)
        {
            return false;
        }
    }

    private sealed class Parser
    {
        private readonly string _text;
        private readonly Type _dataType;
        private readonly FilterOperator _defaultOperator;
        private readonly Func<string, object?>? _operandResolver;
        private int _pos;

        public Parser(string text, Type dataType, FilterOperator defaultOperator, Func<string, object?>? operandResolver)
        {
            _text = text;
            _dataType = Nullable.GetUnderlyingType(dataType) ?? dataType;
            _defaultOperator = defaultOperator;
            _operandResolver = operandResolver;
        }

        public FilterCriterion ParseAll()
        {
            var criterion = ParseOr();
            SkipWhitespace();
            if (!AtEnd)
            {
                throw Fail("Unexpected text after the end of the expression.");
            }

            return criterion;
        }

        // ---- Grammar ------------------------------------------------------------------------

        private FilterCriterion ParseOr()
        {
            var operands = new List<FilterCriterion> { ParseAnd() };
            while (true)
            {
                var save = _pos;
                SkipWhitespace();
                if (!ConsumeKeyword("OR") && !ConsumeSymbol("||")) { _pos = save; break; }
                operands.Add(ParseAnd());
            }

            return operands.Count == 1 ? operands[0] : Filter.Or(operands);
        }

        private FilterCriterion ParseAnd()
        {
            var operands = new List<FilterCriterion> { ParseNot() };
            while (true)
            {
                var save = _pos;
                SkipWhitespace();
                if (!ConsumeKeyword("AND") && !ConsumeSymbol("&&")) { _pos = save; break; }
                operands.Add(ParseNot());
            }

            return operands.Count == 1 ? operands[0] : Filter.And(operands);
        }

        private FilterCriterion ParseNot()
        {
            SkipWhitespace();
            if (ConsumeKeyword("NOT") || (!PeekIsNotEquals() && ConsumeSymbol("!")))
            {
                SkipWhitespace();
                return Filter.Not(ParseNot());
            }

            return ParsePrimary();
        }

        private FilterCriterion ParsePrimary()
        {
            SkipWhitespace();
            if (AtEnd) throw Fail("Expected an operand.");

            if (Peek == '(')
            {
                _pos++;
                var inner = ParseOr();
                SkipWhitespace();
                if (AtEnd || Peek != ')') throw Fail("Missing closing parenthesis.");
                _pos++;
                return inner;
            }

            // Canonical function form emitted by ToExpression: Contains("x") / StartsWith("x") / EndsWith("x").
            var function = TryReadTextFunction();
            if (function is not null) return function;

            return ParseComparison();
        }

        private FilterCriterion? TryReadTextFunction()
        {
            foreach (var (name, create) in new (string, Func<string, FilterCriterion>)[]
                     {
                         ("Contains", Filter.Contains),
                         ("StartsWith", Filter.StartsWith),
                         ("EndsWith", Filter.EndsWith),
                     })
            {
                var end = _pos + name.Length;
                if (string.Compare(_text, _pos, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) != 0) continue;
                if (end >= _text.Length || _text[end] != '(') continue;

                _pos = end + 1;
                SkipWhitespace();
                if (AtEnd || Peek != '"') throw Fail($"{name}(...) takes a quoted string.");
                var pattern = ReadQuoted();
                SkipWhitespace();
                if (AtEnd || Peek != ')') throw Fail($"Missing closing parenthesis after {name}(....");
                _pos++;
                return create(pattern);
            }

            return null;
        }

        private FilterCriterion ParseComparison()
        {
            SkipWhitespace();
            var start = _pos;

            // Explicit operator → typed operand.
            var op = TryReadOperator();
            if (op is not null)
            {
                SkipWhitespace();
                var typed = ParseTypedOperand();
                return new ComparisonCriterion(op.Value, typed);
            }

            // Prefix/suffix wildcards on a bare value, and the null/empty keywords.
            var leadingStar = Peek == '*';
            if (leadingStar)
            {
                _pos++;
                SkipWhitespace();
            }

            // A lone '*' (nothing else) means "match everything".
            SkipWhitespace();
            if (leadingStar && (AtEnd || Peek == ')'))
            {
                return Filter.Contains("");
            }

            var operand = ReadRawOperand();

            SkipWhitespace();
            var trailingStar = !AtEnd && Peek == '*';
            if (trailingStar) _pos++;

            if (operand.IsKeyword)
            {
                var keyword = operand.Text.ToUpperInvariant();
                if (leadingStar || trailingStar) throw Fail("'*' cannot be combined with a keyword.", start);

                switch (keyword)
                {
                    case "NULL": return Filter.IsNull;
                    case "EMPTY": return Filter.IsEmpty;
                }
            }

            if (leadingStar && trailingStar) return Filter.Contains(operand.Text);
            if (leadingStar) return Filter.EndsWith(operand.Text);
            if (trailingStar) return Filter.StartsWith(operand.Text);

            // Bare value: the default operator, matching display text, never type-converted.
            return _defaultOperator == FilterOperator.Contains
                ? Filter.Contains(operand.Text)
                : Filter.FromOperator(_defaultOperator, ConvertOperand(operand.Text));
        }

        // ---- Tokens -------------------------------------------------------------------------

        private ComparisonKind? TryReadOperator()
        {
            if (AtEnd) return null;
            var c = Peek;
            if (Array.IndexOf(OperatorStart, c) < 0) return null;

            var two = _text.Length - _pos >= 2 ? _text.Substring(_pos, 2) : string.Empty;
            ComparisonKind? kind = two switch
            {
                "<=" => ComparisonKind.LessThanOrEqual,
                ">=" => ComparisonKind.GreaterThanOrEqual,
                "<>" => ComparisonKind.DifferentThan,
                "!=" => ComparisonKind.DifferentThan,
                "==" => ComparisonKind.EqualTo,
                _ => null
            };

            if (kind is not null) { _pos += 2; return kind; }

            kind = c switch
            {
                '=' => ComparisonKind.EqualTo,
                '<' => ComparisonKind.LessThan,
                '>' => ComparisonKind.GreaterThan,
                _ => null
            };

            if (kind is not null) _pos++;
            return kind;
        }

        private bool ConsumeKeyword(string keyword)
        {
            if (_pos + keyword.Length > _text.Length) return false;
            if (string.Compare(_text, _pos, keyword, 0, keyword.Length, StringComparison.OrdinalIgnoreCase) != 0) return false;

            // Must be a whole word.
            var end = _pos + keyword.Length;
            if (end < _text.Length && (char.IsLetterOrDigit(_text[end]) || _text[end] == '_')) return false;

            // "NOT NULL"/"NOT EMPTY" are handled by the keyword path, so a NOT here is a negation.
            _pos = end;
            return true;
        }

        private bool PeekIsNotEquals() => !AtEnd && Peek == '!' && _pos + 1 < _text.Length && _text[_pos + 1] == '=';

        private bool ConsumeSymbol(string symbol)
        {
            if (string.CompareOrdinal(_text, _pos, symbol, 0, symbol.Length) == 0)
            {
                _pos += symbol.Length;
                return true;
            }

            return false;
        }

        /// <summary>Reads an operand: a quoted string (atomic) or a bare literal up to whitespace / ')' / '*'.</summary>
        private (string Text, bool IsKeyword) ReadRawOperand()
        {
            if (AtEnd) throw Fail("Expected an operand.");

            if (Peek == '"')
            {
                return (ReadQuoted(), false);
            }

            var start = _pos;
            while (!AtEnd && !char.IsWhiteSpace(Peek) && Peek != ')' && Peek != '*')
            {
                _pos++;
            }

            if (_pos == start) throw Fail("Expected an operand.");

            var text = _text[start.._pos].Trim();
            return (text, IsKeywordWord(text));
        }

        private string ReadQuoted()
        {
            _pos++;   // opening quote
            var sb = new System.Text.StringBuilder();
            while (true)
            {
                if (AtEnd) throw Fail("Missing closing quotes.");

                var c = Peek;
                if (c == '"')
                {
                    if (_pos + 1 < _text.Length && _text[_pos + 1] == '"')
                    {
                        sb.Append('"');
                        _pos += 2;
                        continue;
                    }

                    _pos++;
                    return sb.ToString();
                }

                sb.Append(c);
                _pos++;
            }
        }

        private static bool IsKeywordWord(string text) =>
            text.Equals("NULL", StringComparison.OrdinalIgnoreCase) || text.Equals("EMPTY", StringComparison.OrdinalIgnoreCase);

        /// <summary>Parses a typed operand following an explicit operator.</summary>
        private object? ParseTypedOperand()
        {
            SkipWhitespace();
            if (AtEnd) throw Fail("Expected an operand after the operator.");

            if (Peek == '"')
            {
                var quoted = ReadQuoted();
                return _dataType == typeof(string) ? quoted : ConvertOperand(quoted);
            }

            var start = _pos;
            while (!AtEnd && !char.IsWhiteSpace(Peek) && Peek != ')' && Peek != '*') _pos++;

            var text = _text[start.._pos].Trim();
            if (text.Length == 0) throw Fail("Expected an operand after the operator.");

            if (text.Equals("NULL", StringComparison.OrdinalIgnoreCase)) return null;

            return ConvertOperand(text);
        }

        private object? ConvertOperand(string text)
        {
            // A resolver (foreign keys) gets the first say: a display value becomes its key. A null
            // result defers to the typed conversion; when neither fits, the error names both.
            if (_operandResolver?.Invoke(text) is { } resolved)
            {
                return resolved;
            }

            if (!TryConvert(text, _dataType, out var value))
            {
                throw Fail(_operandResolver is not null
                    ? $"'{text}' is neither a key nor a display value. (Quote a value with spaces.)"
                    : $"'{text}' is not a valid {_dataType.Name} value.");
            }

            return value;
        }

        // ---- Helpers ------------------------------------------------------------------------

        private bool AtEnd => _pos >= _text.Length;

        private char Peek => _text[_pos];

        private void SkipWhitespace()
        {
            while (!AtEnd && char.IsWhiteSpace(Peek)) _pos++;
        }

        private FilterParseException Fail(string message, int? position = null) =>
            new($"{message} (at position {position ?? _pos})", position ?? _pos);
    }
}
