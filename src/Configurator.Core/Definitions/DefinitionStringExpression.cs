namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text;
using System.Text.Json;
using Configurator.Core.Composition;

/// <summary>One operation's allowance; every intermediate, not only published results, consumes it.</summary>
public sealed class DefinitionExpressionBudget
{
    private int _steps = CompositionLimits.DefaultParserEvents;
    private int _bytes = CompositionLimits.DefaultAggregateSourceBytes;
    internal void Charge(int bytes)
    {
        if (--_steps < 0 || bytes > 8192 || (_bytes -= bytes) < 0)
            throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionLimit);
    }
}

/// <summary>Closed expression syntax; evaluation only consumes the explicitly supplied scalar operands.</summary>
public sealed class DefinitionStringExpression
{
    private enum Kind { Literal, Ref, Concat, Lower, Upper, Slug, Host, Origin }
    private readonly Kind _kind;
    private readonly DefinitionStringExpression[] _children;
    private readonly DefinitionPath? _path;
    private readonly JsonElement _literal;
    private DefinitionStringExpression(Kind kind, DefinitionStringExpression[] children, DefinitionPath? path, JsonElement literal)
    {
        _kind = kind;
        _children = children;
        _path = path;
        _literal = literal;
        References = Array.AsReadOnly((path is null ? children.SelectMany(x => x.References) : [path]).Distinct().ToArray());
    }
    public IReadOnlyList<DefinitionPath> References { get; }
    internal static DefinitionStringExpression Read(JsonElement value)
    {
        int nodes = 0;
        return Visit(value, 1);
        DefinitionStringExpression Visit(JsonElement node, int depth)
        {
            if (++nodes > 32 || depth > 8) throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionLimit);
            Kind kind = Operation(node);
            JsonElement arg = Argument(node, kind);
            if (kind == Kind.Ref) return new(kind, [], Reference(arg), default);
            if (kind == Kind.Literal)
            {
                _ = Scalar(arg);
                return new(kind, [], null, arg.Clone());
            }
            if (arg.ValueKind != JsonValueKind.Array || arg.GetArrayLength() is < 1 or > 16
                || kind != Kind.Concat && arg.GetArrayLength() != 1) throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionArity);
            return new(kind, arg.EnumerateArray().Select(child => Visit(child, depth + 1)).ToArray(),
                path: null, literal: default);
        }
    }

    private static Kind Operation(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty("op", out var tag)
            || tag.ValueKind != JsonValueKind.String) throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionShape);
        return tag.GetString() switch
        {
            "literal" => Kind.Literal,
            "ref" => Kind.Ref,
            "concat" => Kind.Concat,
            "lower" => Kind.Lower,
            "upper" => Kind.Upper,
            "slug" => Kind.Slug,
            "url-host" => Kind.Host,
            "url-origin" => Kind.Origin,
            _ => throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionOperation)
        };
    }

    private static JsonElement Argument(JsonElement node, Kind kind)
    {
        string key = kind switch { Kind.Literal => "value", Kind.Ref => "reference", _ => "operands" };
        if (node.EnumerateObject().Count() != 2 || !node.TryGetProperty(key, out var arg))
            throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionShape);
        return arg;
    }

    private static DefinitionPath Reference(JsonElement arg)
    {
        if (arg.ValueKind != JsonValueKind.Object || arg.EnumerateObject().Count() != 2
            || !arg.TryGetProperty("scope", out var scope) || !scope.ValueEquals("root")
            || !arg.TryGetProperty("path", out var pointer) || pointer.ValueKind != JsonValueKind.String)
            throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionReference);
        return DefinitionPath.Parse(pointer.GetString()!);
    }

    internal void Bind(DefinitionNode root)
    {
        if (Type(this) != DefinitionNodeType.Text) throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionType);
        DefinitionNodeType Type(DefinitionStringExpression expression)
        {
            if (expression._kind == Kind.Ref) return expression.ReferenceType(root);
            if (expression._kind == Kind.Literal)
                return expression._literal.ValueKind switch
                {
                    JsonValueKind.String => DefinitionNodeType.Text,
                    JsonValueKind.Number => DefinitionNodeType.Number,
                    _ => DefinitionNodeType.Boolean
                };
            foreach (var child in expression._children)
                if (Type(child) != DefinitionNodeType.Text && expression._kind != Kind.Concat)
                    throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionType);
            return DefinitionNodeType.Text;
        }
    }

    private DefinitionNodeType ReferenceType(DefinitionNode node)
    {
        foreach (string segment in _path!.Segments)
            if (!node.Properties.TryGetValue(segment, out node!)) throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionReference);
        if (node.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence || node.IsNullable)
            throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionType);
        return node.Type;
    }

    public string Evaluate(Func<DefinitionPath, JsonElement> readOperand, DefinitionExpressionBudget budget)
    {
        ArgumentNullException.ThrowIfNull(readOperand);
        ArgumentNullException.ThrowIfNull(budget);
        return Visit(this);
        string Visit(DefinitionStringExpression e)
        {
            string result;
            switch (e._kind)
            {
                case Kind.Literal: result = Scalar(e._literal); break;
                case Kind.Ref: result = Scalar(readOperand(e._path!)); break;
                case Kind.Concat:
                    var joined = new StringBuilder();
                    int count = 0;
                    foreach (var child in e._children)
                    {
                        string part = Visit(child);
                        count += Encoding.UTF8.GetByteCount(part);
                        if (count > 8192) throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionLimit);
                        joined.Append(part);
                    }
                    result = joined.ToString();
                    break;
                default:
                    string operand = Visit(e._children[0]);
                    result = e._kind switch
                    {
                        // This expression emits lowercase text; it does not normalize a comparison key.
                        Kind.Lower => CultureInfo.InvariantCulture.TextInfo.ToLower(operand),
                        Kind.Upper => operand.ToUpperInvariant(),
                        Kind.Slug => Slug(operand),
                        Kind.Host or Kind.Origin => Url(operand, e._kind == Kind.Host),
                        _ => throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionOperation)
                    };
                    break;
            }
            budget.Charge(Encoding.UTF8.GetByteCount(result));
            return result;
        }
    }
    private static string Scalar(JsonElement value)
    {
        string result = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()!,
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Number when value.TryGetDecimal(out decimal d) => d.ToString("G29", CultureInfo.InvariantCulture),
            _ => throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionType)
        };
        if (result.Length > 8192 || Encoding.UTF8.GetByteCount(result) > 8192) throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionLimit);
        return result;
    }
    private static string Slug(string text)
    {
        var result = new StringBuilder();
        bool gap = false;
        foreach (char ch in text)
            if (char.IsAsciiLetterOrDigit(ch))
            {
                if (gap) result.Append('-');
                result.Append(char.ToLowerInvariant(ch));
                gap = false;
            }
            else gap = result.Length != 0;
        return result.Length != 0 ? result.ToString() : throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionInvalid);
    }
    private static string Url(string text, bool host)
    {
        int split = text.IndexOf("://", StringComparison.Ordinal);
        if (split <= 0 || text.Any(char.IsWhiteSpace) || text.Contains('\\', StringComparison.Ordinal)
            || !Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.IsFile || uri.Host.Length == 0
            || !uri.IsWellFormedOriginalString() || HasUserInfo(uri, text.AsSpan(split + 3)))
            throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionInvalid);
        return host ? uri.Host : uri.GetLeftPart(UriPartial.Authority);
    }

    private static bool HasUserInfo(Uri uri, ReadOnlySpan<char> authority)
    {
        if (uri.UserInfo.Length != 0) return true;
        int end = authority.IndexOfAny(value0: '/', value1: '?', value2: '#');
        return (end < 0 ? authority : authority[..end]).Contains('@');
    }

    public override string ToString() => nameof(DefinitionStringExpression);
}
