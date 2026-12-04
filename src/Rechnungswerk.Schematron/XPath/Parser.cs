using System.Globalization;
using System.Numerics;

namespace Rechnungswerk.Schematron.XPath;

/// <summary>
/// Recursive descent over the XPath 2.0 grammar. Names are resolved while parsing: prefixes, functions, variables
/// (to frame slots or global indexes). Everything the engine cannot evaluate ends in an
/// <see cref="XPathStaticException"/> with a position, never in an expression that silently returns a value.
/// </summary>
internal sealed class Parser
{
    private static readonly HashSet<string> KindTests = new(StringComparer.Ordinal) { "node", "text", "comment", "processing-instruction", "element", "attribute", "document-node", "schema-element", "schema-attribute" };
    private static readonly HashSet<string> ReservedFunctionNames = new(StringComparer.Ordinal) { "item", "empty-sequence", "typeswitch", "if" };
    private static readonly Dictionary<string, Axis> Axes = new(StringComparer.Ordinal)
    {
        ["child"] = Axis.Child,
        ["descendant"] = Axis.Descendant,
        ["descendant-or-self"] = Axis.DescendantOrSelf,
        ["self"] = Axis.Self,
        ["parent"] = Axis.Parent,
        ["ancestor"] = Axis.Ancestor,
        ["ancestor-or-self"] = Axis.AncestorOrSelf,
        ["attribute"] = Axis.Attribute,
        ["following-sibling"] = Axis.FollowingSibling,
        ["preceding-sibling"] = Axis.PrecedingSibling,
        ["following"] = Axis.Following,
        ["preceding"] = Axis.Preceding,
    };

    private readonly List<Token> _tokens;
    private readonly StaticContext _context;
    private readonly VariableScope _scope;
    private int _index;

    private Parser(List<Token> tokens, StaticContext context, VariableScope scope)
    {
        _tokens = tokens;
        _context = context;
        _scope = scope;
    }

    /// <summary>Compiles an expression; local variables come from and go into <paramref name="scope"/>.</summary>
    public static Expr Parse(string source, StaticContext context, VariableScope scope)
    {
        var parser = new Parser(Lexer.Tokenize(source), context, scope);
        var mark = scope.Mark;
        var expression = parser.ParseExpr();
        scope.Reset(mark);
        if (parser.Current.Kind != TokenKind.End)
        {
            throw parser.Error($"Unexpected \"{parser.Current}\".");
        }

        return expression;
    }

    private Token Current => _tokens[_index];

    private Token Peek(int offset = 1) => _tokens[Math.Min(_index + offset, _tokens.Count - 1)];

    private Token Advance() => _tokens[_index++];

    private XPathStaticException Error(string message) => new(ErrorCodes.XPST0003, message, Current.Position);

    private static XPathStaticException Unsupported(string construct, int position) =>
        new(ErrorCodes.Unsupported, $"The XPath construct {construct} is not supported.", position);

    private void Expect(string symbol)
    {
        if (!Current.IsSymbol(symbol))
        {
            throw Error($"Expected \"{symbol}\", found \"{Current}\".");
        }

        _index++;
    }

    private void ExpectKeyword(string word)
    {
        if (!Current.IsKeyword(word))
        {
            throw Error($"Expected \"{word}\", found \"{Current}\".");
        }

        _index++;
    }

    private bool TryConsumeSymbol(string symbol)
    {
        if (Current.IsSymbol(symbol))
        {
            _index++;
            return true;
        }

        return false;
    }

    private Expr ParseExpr()
    {
        var position = Current.Position;
        var first = ParseExprSingle();
        if (!Current.IsSymbol(","))
        {
            return first;
        }

        var items = new List<Expr> { first };
        while (TryConsumeSymbol(","))
        {
            items.Add(ParseExprSingle());
        }

        return new SequenceExpr(items, position);
    }

    private Expr ParseExprSingle()
    {
        if (Current.IsKeyword("for") && Peek().IsSymbol("$"))
        {
            var position = Advance().Position;
            var mark = _scope.Mark;
            var bindings = ParseBindings();
            ExpectKeyword("return");
            var body = ParseExprSingle();
            _scope.Reset(mark);
            return new ForExpr(bindings, body, position);
        }

        if ((Current.IsKeyword("some") || Current.IsKeyword("every")) && Peek().IsSymbol("$"))
        {
            var every = Current.Text == "every";
            var position = Advance().Position;
            var mark = _scope.Mark;
            var bindings = ParseBindings();
            ExpectKeyword("satisfies");
            var body = ParseExprSingle();
            _scope.Reset(mark);
            return new QuantifiedExpr(every, bindings, body, position);
        }

        if (Current.IsKeyword("if") && Peek().IsSymbol("("))
        {
            var position = Advance().Position;
            Expect("(");
            var condition = ParseExpr();
            Expect(")");
            ExpectKeyword("then");
            var then = ParseExprSingle();
            ExpectKeyword("else");
            var otherwise = ParseExprSingle();
            return new IfExpr(condition, then, otherwise, position);
        }

        if (Current.IsKeyword("typeswitch") && Peek().IsSymbol("("))
        {
            throw Unsupported("\"typeswitch\"", Current.Position);
        }

        return ParseOr();
    }

    private List<(int Slot, Expr Sequence)> ParseBindings()
    {
        var bindings = new List<(int, Expr)>();
        do
        {
            Expect("$");
            var name = ParseVariableName();
            if (Current.IsKeyword("as"))
            {
                throw Unsupported("\"as\" on a range variable", Current.Position);
            }

            ExpectKeyword("in");

            // The binding sequence is compiled before the variable becomes visible.
            var sequence = ParseExprSingle();
            bindings.Add((_scope.Declare(name), sequence));
        }
        while (TryConsumeSymbol(","));
        return bindings;
    }

    private Expr ParseOr()
    {
        var left = ParseAnd();
        while (Current.IsKeyword("or"))
        {
            var position = Advance().Position;
            left = new OrExpr(left, ParseAnd(), position);
        }

        return left;
    }

    private Expr ParseAnd()
    {
        var left = ParseComparison();
        while (Current.IsKeyword("and"))
        {
            var position = Advance().Position;
            left = new AndExpr(left, ParseComparison(), position);
        }

        return left;
    }

    private Expr ParseComparison()
    {
        var left = ParseRange();
        var token = Current;
        ComparisonOperator? general = token.Kind != TokenKind.Symbol ? null : token.Text switch
        {
            "=" => ComparisonOperator.Equal,
            "!=" => ComparisonOperator.NotEqual,
            "<" => ComparisonOperator.Less,
            "<=" => ComparisonOperator.LessOrEqual,
            ">" => ComparisonOperator.Greater,
            ">=" => ComparisonOperator.GreaterOrEqual,
            _ => null,
        };
        if (general is { } generalOperator)
        {
            _index++;
            return new GeneralComparisonExpr(generalOperator, left, ParseRange(), token.Position);
        }

        ComparisonOperator? value = token.Kind != TokenKind.Name || token.Prefix is not null ? null : token.Text switch
        {
            "eq" => ComparisonOperator.Equal,
            "ne" => ComparisonOperator.NotEqual,
            "lt" => ComparisonOperator.Less,
            "le" => ComparisonOperator.LessOrEqual,
            "gt" => ComparisonOperator.Greater,
            "ge" => ComparisonOperator.GreaterOrEqual,
            _ => null,
        };
        if (value is { } valueOperator)
        {
            _index++;
            return new ValueComparisonExpr(valueOperator, left, ParseRange(), token.Position);
        }

        NodeComparison? node = token.IsKeyword("is") ? NodeComparison.Is
            : token.IsSymbol("<<") ? NodeComparison.Precedes
            : token.IsSymbol(">>") ? NodeComparison.Follows
            : null;
        if (node is { } nodeOperator)
        {
            _index++;
            return new NodeComparisonExpr(nodeOperator, left, ParseRange(), token.Position);
        }

        return left;
    }

    private Expr ParseRange()
    {
        var left = ParseAdditive();
        if (Current.IsKeyword("to"))
        {
            var position = Advance().Position;
            return new RangeExpr(left, ParseAdditive(), position);
        }

        return left;
    }

    private Expr ParseAdditive()
    {
        var left = ParseMultiplicative();
        while (Current.IsSymbol("+") || Current.IsSymbol("-"))
        {
            var token = Advance();
            var op = token.Text == "+" ? ArithmeticOperator.Add : ArithmeticOperator.Subtract;
            left = new ArithmeticExpr(op, token.Text, left, ParseMultiplicative(), token.Position);
        }

        return left;
    }

    private Expr ParseMultiplicative()
    {
        var left = ParseUnion();
        while (true)
        {
            var token = Current;
            ArithmeticOperator? op = token.IsSymbol("*") ? ArithmeticOperator.Multiply
                : token.IsKeyword("div") ? ArithmeticOperator.Divide
                : token.IsKeyword("idiv") ? ArithmeticOperator.IntegerDivide
                : token.IsKeyword("mod") ? ArithmeticOperator.Modulo
                : null;
            if (op is null)
            {
                return left;
            }

            _index++;
            left = new ArithmeticExpr(op.Value, token.Text, left, ParseUnion(), token.Position);
        }
    }

    private Expr ParseUnion()
    {
        var left = ParseIntersectExcept();
        while (Current.IsSymbol("|") || Current.IsKeyword("union"))
        {
            var position = Advance().Position;
            left = new SetExpr(SetOperator.Union, left, ParseIntersectExcept(), position);
        }

        return left;
    }

    private Expr ParseIntersectExcept()
    {
        var left = ParseInstanceOf();
        while (Current.IsKeyword("intersect") || Current.IsKeyword("except"))
        {
            var token = Advance();
            left = new SetExpr(token.Text == "except" ? SetOperator.Except : SetOperator.Intersect, left, ParseInstanceOf(), token.Position);
        }

        return left;
    }

    private Expr ParseInstanceOf()
    {
        var left = ParseTreat();
        if (Current.IsKeyword("instance") && Peek().IsKeyword("of"))
        {
            throw Unsupported("\"instance of\"", Current.Position);
        }

        return left;
    }

    private Expr ParseTreat()
    {
        var left = ParseCastable();
        if (Current.IsKeyword("treat") && Peek().IsKeyword("as"))
        {
            throw Unsupported("\"treat as\"", Current.Position);
        }

        return left;
    }

    private Expr ParseCastable()
    {
        var left = ParseCast();
        if (Current.IsKeyword("castable") && Peek().IsKeyword("as"))
        {
            var position = Current.Position;
            _index += 2;
            var (type, optional) = ParseSingleType();
            return new CastExpr(left, type, optional, castableOnly: true, position);
        }

        return left;
    }

    private Expr ParseCast()
    {
        var left = ParseUnary();
        if (Current.IsKeyword("cast") && Peek().IsKeyword("as"))
        {
            var position = Current.Position;
            _index += 2;
            var (type, optional) = ParseSingleType();
            return new CastExpr(left, type, optional, castableOnly: false, position);
        }

        return left;
    }

    private (AtomicType Type, bool Optional) ParseSingleType()
    {
        var token = Current;
        if (token.Kind != TokenKind.Name)
        {
            throw Error("Expected a type name.");
        }

        _index++;
        var type = ResolveAtomicType(token);
        return (type, TryConsumeSymbol("?"));
    }

    private AtomicType ResolveAtomicType(Token token) =>
        token.Prefix is not null && _context.ResolvePrefix(token.Prefix) == StaticContext.SchemaNamespace && AtomicTypes.TryParse(token.Text, out var type)
            ? type
            : throw new XPathStaticException(ErrorCodes.Unsupported, $"The type \"{token}\" is not supported.", token.Position);

    private Expr ParseUnary()
    {
        if (Current.IsSymbol("-") || Current.IsSymbol("+"))
        {
            var token = Advance();
            return new UnaryExpr(token.Text == "-", ParseUnary(), token.Position);
        }

        return ParsePath();
    }

    private Expr ParsePath()
    {
        var position = Current.Position;
        if (TryConsumeSymbol("/"))
        {
            var root = new RootExpr(position);
            return CanStartStep(Current) ? ParseRelativePath(root) : root;
        }

        if (TryConsumeSymbol("//"))
        {
            return ParseRelativePath(new PathExpr(new RootExpr(position), DescendantOrSelfNode(position), position));
        }

        return ParseRelativePath(null);
    }

    private static StepExpr DescendantOrSelfNode(int position) => new(Axis.DescendantOrSelf, NodeTest.AnyNode, [], position);

    private Expr ParseRelativePath(Expr? left)
    {
        var step = ParseStep();
        var current = left is null ? step : new PathExpr(left, step, step.Position);
        while (true)
        {
            var position = Current.Position;
            if (TryConsumeSymbol("/"))
            {
                current = new PathExpr(current, ParseStep(), position);
            }
            else if (TryConsumeSymbol("//"))
            {
                current = new PathExpr(new PathExpr(current, DescendantOrSelfNode(position), position), ParseStep(), position);
            }
            else
            {
                return current;
            }
        }
    }

    private static bool CanStartStep(Token token) => token.Kind switch
    {
        TokenKind.End => false,
        TokenKind.Symbol => token.Text is "(" or "." or ".." or "@" or "*" or "$",
        TokenKind.Name => !(token.Prefix is null && token.Text is "and" or "or" or "div" or "idiv" or "mod" or "eq" or "ne" or "lt" or "le" or "gt" or "ge"
            or "is" or "to" or "union" or "intersect" or "except" or "instance" or "treat" or "castable" or "cast" or "return" or "satisfies" or "then" or "else"),
        _ => true,
    };

    private Expr ParseStep()
    {
        var token = Current;
        var position = token.Position;
        if (TryConsumeSymbol(".."))
        {
            return new StepExpr(Axis.Parent, NodeTest.AnyNode, ParsePredicates(), position);
        }

        if (TryConsumeSymbol("@"))
        {
            return new StepExpr(Axis.Attribute, ParseNodeTest(Axis.Attribute), ParsePredicates(), position);
        }

        if (token.Kind == TokenKind.Name && token.Prefix is null && Peek().IsSymbol("::"))
        {
            if (!Axes.TryGetValue(token.Text, out var axis))
            {
                throw Unsupported($"axis \"{token.Text}\"", position);
            }

            _index += 2;
            return new StepExpr(axis, ParseNodeTest(axis), ParsePredicates(), position);
        }

        var isFunctionCall = token.Kind == TokenKind.Name && Peek().IsSymbol("(") && !(token.Prefix is null && KindTests.Contains(token.Text));
        if (!isFunctionCall && (token.Kind is TokenKind.Name or TokenKind.WildLocal or TokenKind.WildPrefix || token.IsSymbol("*")))
        {
            return new StepExpr(Axis.Child, ParseNodeTest(Axis.Child), ParsePredicates(), position);
        }

        var primary = ParsePrimary();
        var predicates = ParsePredicates();
        return predicates.Count == 0 ? primary : new FilterExpr(primary, predicates, position);
    }

    private List<Expr> ParsePredicates()
    {
        var predicates = new List<Expr>();
        while (TryConsumeSymbol("["))
        {
            predicates.Add(ParseExpr());
            Expect("]");
        }

        return predicates;
    }

    private NodeTest ParseNodeTest(Axis axis)
    {
        var token = Advance();
        switch (token.Kind)
        {
            case TokenKind.Symbol when token.Text == "*":
                return new NodeTest(KindTest.None, null, null);
            case TokenKind.WildLocal:
                return new NodeTest(KindTest.None, null, token.Text);
            case TokenKind.WildPrefix:
                return new NodeTest(KindTest.None, ResolvePrefix(token.Text, token.Position), null);
            case TokenKind.Name when token.Prefix is null && Current.IsSymbol("(") && KindTests.Contains(token.Text):
                _index++;
                if (!Current.IsSymbol(")"))
                {
                    throw Unsupported($"kind test \"{token.Text}(...)\" with arguments", token.Position);
                }

                _index++;
                return new NodeTest(
                    token.Text switch
                    {
                        "node" => KindTest.AnyNode,
                        "text" => KindTest.Text,
                        "comment" => KindTest.Comment,
                        "processing-instruction" => KindTest.ProcessingInstruction,
                        "element" => KindTest.Element,
                        "attribute" => KindTest.Attribute,
                        "document-node" => KindTest.Document,
                        _ => throw Unsupported($"kind test \"{token.Text}()\"", token.Position),
                    },
                    null,
                    null);
            case TokenKind.Name:
                // Unprefixed names in paths are in no namespace (the default element namespace is not set in Schematron).
                return new NodeTest(KindTest.None, token.Prefix is null ? string.Empty : ResolvePrefix(token.Prefix, token.Position), token.Text);
            default:
                _index--;
                throw Error($"Expected a node test after the {axis.ToString().ToLowerInvariant()} axis, found \"{token}\".");
        }
    }

    private string ResolvePrefix(string prefix, int position) =>
        _context.ResolvePrefix(prefix) ?? throw new XPathStaticException(ErrorCodes.XPST0081, $"The namespace prefix \"{prefix}\" is not declared.", position);

    private string ParseVariableName()
    {
        var token = Advance();
        if (token.Kind != TokenKind.Name)
        {
            _index--;
            throw Error("Expected a variable name.");
        }

        return token.QualifiedName;
    }

    private Expr ParsePrimary()
    {
        var token = Current;
        var position = token.Position;
        switch (token.Kind)
        {
            case TokenKind.Integer:
                _index++;
                return new LiteralExpr(IntegerValue.Of(BigInteger.Parse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture)), position);
            case TokenKind.Decimal:
                _index++;
                return new LiteralExpr(new DecimalValue(BigDecimal.TryParse(token.Text, out var parsed) ? parsed : throw Error("Invalid decimal literal.")), position);
            case TokenKind.Double:
                _index++;
                return new LiteralExpr(new DoubleValue(double.Parse(token.Text, NumberStyles.Float, CultureInfo.InvariantCulture)), position);
            case TokenKind.String:
                _index++;
                return new LiteralExpr(StringValue.Of(token.Text), position);
            case TokenKind.Symbol when token.Text == "$":
                {
                    _index++;
                    var name = ParseVariableName();
                    if (_scope.TryResolve(name, out var slot))
                    {
                        return new LocalVariableExpr(name, slot, position);
                    }

                    if (_context.Globals is { } globals && globals.TryGetValue(name, out var index))
                    {
                        return new GlobalVariableExpr(name, index, position);
                    }

                    throw new XPathStaticException(ErrorCodes.XPST0008, $"The variable ${name} is not declared.", position);
                }

            case TokenKind.Symbol when token.Text == "(":
                {
                    _index++;
                    if (TryConsumeSymbol(")"))
                    {
                        return new SequenceExpr([], position);
                    }

                    var inner = ParseExpr();
                    Expect(")");
                    return inner;
                }

            case TokenKind.Symbol when token.Text == ".":
                _index++;
                return new ContextItemExpr(position);
            case TokenKind.Name when Peek().IsSymbol("("):
                return ParseFunctionCall();
            default:
                throw Error($"Expected an expression, found \"{token}\".");
        }
    }

    private FunctionCallExpr ParseFunctionCall()
    {
        var token = Advance();
        if (token.Prefix is null && ReservedFunctionNames.Contains(token.Text))
        {
            throw Unsupported($"\"{token.Text}(\"", token.Position);
        }

        Expect("(");
        var arguments = new List<Expr>();
        if (!TryConsumeSymbol(")"))
        {
            do
            {
                arguments.Add(ParseExprSingle());
            }
            while (TryConsumeSymbol(","));
            Expect(")");
        }

        var uri = token.Prefix is null ? StaticContext.FunctionNamespace : ResolvePrefix(token.Prefix, token.Position);
        var function = _context.Functions.Find(uri, token.Text, arguments.Count)
            ?? throw new XPathStaticException(ErrorCodes.XPST0017, $"The function {token}#{arguments.Count} is not supported.", token.Position);
        return Functions.Bind(function, arguments, token.Position, _context.BaseUri);
    }
}

internal static class AtomicTypes
{
    public static bool TryParse(string localName, out AtomicType type)
    {
        switch (localName)
        {
            case "string": type = AtomicType.String; return true;
            case "untypedAtomic": type = AtomicType.UntypedAtomic; return true;
            case "boolean": type = AtomicType.Boolean; return true;
            case "integer": type = AtomicType.Integer; return true;
            case "decimal": type = AtomicType.Decimal; return true;
            case "double": type = AtomicType.Double; return true;
            case "date": type = AtomicType.Date; return true;
            default: type = default; return false;
        }
    }
}
