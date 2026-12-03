using System.Globalization;
using System.Numerics;

namespace SchematronSpike.XPath;

/// <summary>What must be known when compiling an expression: prefixes, functions and visible variables.</summary>
public sealed class StaticContext
{
    public const string FunctionNamespace = "http://www.w3.org/2005/xpath-functions";
    public const string SchemaNamespace = "http://www.w3.org/2001/XMLSchema";

    public Dictionary<string, string> Namespaces { get; } = new(StringComparer.Ordinal) { ["xs"] = SchemaNamespace, ["fn"] = FunctionNamespace };

    public FunctionLibrary Functions { get; } = FunctionLibrary.CreateStandard();

    /// <summary>If the set is given, any other variable is a load error (XPST0008).</summary>
    public HashSet<string>? KnownVariables { get; set; }
}

/// <summary>
/// Recursive descent over the XPath 2.0 grammar. Everything the engine cannot evaluate ends in an
/// <see cref="XPathStaticException"/> with a position, never in an expression that silently returns "true".
/// </summary>
public sealed class Parser
{
    private static readonly HashSet<string> KindTests = new(StringComparer.Ordinal) { "node", "text", "comment", "processing-instruction", "element", "attribute", "document-node" };
    private static readonly HashSet<string> ReservedFunctionNames = new(StringComparer.Ordinal) { "schema-element", "schema-attribute", "item", "empty-sequence", "typeswitch", "if" };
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
    };

    private readonly List<Token> _tokens;
    private readonly StaticContext _context;
    private readonly List<string> _localVariables = [];
    private int _index;

    private Parser(List<Token> tokens, StaticContext context)
    {
        _tokens = tokens;
        _context = context;
    }

    public static Expr Parse(string source, StaticContext context)
    {
        var parser = new Parser(Lexer.Tokenize(source), context);
        var expr = parser.ParseExpr();
        if (parser.Current.Kind != Tok.End)
        {
            throw parser.Error($"Unexpected token \"{parser.Current}\".");
        }

        return expr;
    }

    private Token Current => _tokens[_index];

    private Token Peek(int offset = 1) => _tokens[Math.Min(_index + offset, _tokens.Count - 1)];

    private Token Advance() => _tokens[_index++];

    private XPathStaticException Error(string message) => new(message, Current.Position);

    private XPathStaticException Unsupported(string construct) => new($"Unsupported XPath construct: {construct}.", Current.Position);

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

    private Expr ParseExpr()
    {
        var position = Current.Position;
        var first = ParseExprSingle();
        if (!Current.IsSymbol(","))
        {
            return first;
        }

        var items = new List<Expr> { first };
        while (Current.IsSymbol(","))
        {
            _index++;
            items.Add(ParseExprSingle());
        }

        return new SequenceExpr(items, position);
    }

    private Expr ParseExprSingle()
    {
        if (Current.IsKeyword("for") && Peek().IsSymbol("$"))
        {
            return ParseFor();
        }

        if ((Current.IsKeyword("some") || Current.IsKeyword("every")) && Peek().IsSymbol("$"))
        {
            return ParseQuantified();
        }

        if (Current.IsKeyword("if") && Peek().IsSymbol("("))
        {
            return ParseIf();
        }

        return ParseOr();
    }

    private List<Binding> ParseBindings()
    {
        var bindings = new List<Binding>();
        do
        {
            Expect("$");
            var name = ParseVariableName();
            ExpectKeyword("in");
            var sequence = ParseExprSingle();
            bindings.Add(new Binding(name, sequence));
            _localVariables.Add(name);
        }
        while (TryConsumeSymbol(","));
        return bindings;
    }

    private Expr ParseFor()
    {
        var position = Advance().Position;
        var depth = _localVariables.Count;
        var bindings = ParseBindings();
        ExpectKeyword("return");
        var body = ParseExprSingle();
        _localVariables.RemoveRange(depth, _localVariables.Count - depth);
        return new ForExpr(bindings, body, position);
    }

    private Expr ParseQuantified()
    {
        var every = Current.Text == "every";
        var position = Advance().Position;
        var depth = _localVariables.Count;
        var bindings = ParseBindings();
        ExpectKeyword("satisfies");
        var body = ParseExprSingle();
        _localVariables.RemoveRange(depth, _localVariables.Count - depth);
        return new QuantifiedExpr(every, bindings, body, position);
    }

    private Expr ParseIf()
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

    private bool TryConsumeSymbol(string symbol)
    {
        if (Current.IsSymbol(symbol))
        {
            _index++;
            return true;
        }

        return false;
    }

    private bool TryConsumeKeyword(string word)
    {
        if (Current.IsKeyword(word))
        {
            _index++;
            return true;
        }

        return false;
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
        if (token.Kind == Tok.Symbol && token.Text is "=" or "!=" or "<" or "<=" or ">" or ">=")
        {
            _index++;
            return new GeneralComparisonExpr(token.Text, left, ParseRange(), token.Position);
        }

        if (token.Kind == Tok.Name && token.Prefix is null && token.Text is "eq" or "ne" or "lt" or "le" or "gt" or "ge")
        {
            _index++;
            return new ValueComparisonExpr(token.Text, left, ParseRange(), token.Position);
        }

        if (token.IsKeyword("is") || token.IsSymbol("<<") || token.IsSymbol(">>"))
        {
            throw Unsupported($"node comparison \"{token.Text}\"");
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
            left = new ArithmeticExpr(token.Text, left, ParseMultiplicative(), token.Position);
        }

        return left;
    }

    private Expr ParseMultiplicative()
    {
        var left = ParseUnion();
        while (Current.IsSymbol("*") || Current.IsKeyword("div") || Current.IsKeyword("idiv") || Current.IsKeyword("mod"))
        {
            var token = Advance();
            left = new ArithmeticExpr(token.Text, left, ParseUnion(), token.Position);
        }

        return left;
    }

    private Expr ParseUnion()
    {
        var left = ParseIntersectExcept();
        while (Current.IsSymbol("|") || Current.IsKeyword("union"))
        {
            var position = Advance().Position;
            left = new UnionExpr(left, ParseIntersectExcept(), position);
        }

        return left;
    }

    private Expr ParseIntersectExcept()
    {
        var left = ParseInstanceOf();
        while (Current.IsKeyword("intersect") || Current.IsKeyword("except"))
        {
            var token = Advance();
            left = new IntersectExceptExpr(token.Text == "except", left, ParseInstanceOf(), token.Position);
        }

        return left;
    }

    private Expr ParseInstanceOf()
    {
        var left = ParseTreat();
        if (Current.IsKeyword("instance") && Peek().IsKeyword("of"))
        {
            throw Unsupported("instance of");
        }

        return left;
    }

    private Expr ParseTreat()
    {
        var left = ParseCastable();
        if (Current.IsKeyword("treat") && Peek().IsKeyword("as"))
        {
            throw Unsupported("treat as");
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
            return new CastExpr(left, type, optional, CastableOnly: true, position);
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
            return new CastExpr(left, type, optional, CastableOnly: false, position);
        }

        return left;
    }

    private (XsType Type, bool Optional) ParseSingleType()
    {
        var token = Current;
        if (token.Kind != Tok.Name)
        {
            throw Error("Expected a type name.");
        }

        _index++;
        var type = ResolveAtomicType(token);
        return (type, TryConsumeSymbol("?"));
    }

    private XsType ResolveAtomicType(Token token)
    {
        if (token.Prefix is null || ResolvePrefix(token.Prefix, token.Position) != StaticContext.SchemaNamespace)
        {
            throw new XPathStaticException($"Unsupported type \"{token}\".", token.Position);
        }

        return token.Text switch
        {
            "string" => XsType.String,
            "untypedAtomic" => XsType.UntypedAtomic,
            "boolean" => XsType.Boolean,
            "integer" => XsType.Integer,
            "decimal" => XsType.Decimal,
            "double" => XsType.Double,
            "date" => XsType.Date,
            _ => throw new XPathStaticException($"Unsupported type \"{token}\".", token.Position),
        };
    }

    private Expr ParseUnary()
    {
        if (Current.IsSymbol("-"))
        {
            var position = Advance().Position;
            return new NegateExpr(ParseUnary(), position);
        }

        if (Current.IsSymbol("+"))
        {
            var position = Advance().Position;
            return new ArithmeticExpr("+", new LiteralExpr(Atomic.Int(BigInteger.Zero), position), ParseUnary(), position);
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
            return ParseRelativePath(new SlashExpr(new RootExpr(position), DescendantOrSelfNode(position), position));
        }

        return ParseRelativePath(null);
    }

    private static AxisStepExpr DescendantOrSelfNode(int position) =>
        new(Axis.DescendantOrSelf, new NodeTest(NodeKind.Any, null, null), [], position);

    private Expr ParseRelativePath(Expr? left)
    {
        var step = ParseStep();
        var current = left is null ? step : new SlashExpr(left, step, step.Position);
        while (true)
        {
            var position = Current.Position;
            if (TryConsumeSymbol("/"))
            {
                current = new SlashExpr(current, ParseStep(), position);
            }
            else if (TryConsumeSymbol("//"))
            {
                current = new SlashExpr(new SlashExpr(current, DescendantOrSelfNode(position), position), ParseStep(), position);
            }
            else
            {
                return current;
            }
        }
    }

    private static bool CanStartStep(Token token) => token.Kind switch
    {
        Tok.End => false,
        Tok.Symbol => token.Text is "(" or "." or ".." or "@" or "*" or "$",
        _ => true,
    };

    private Expr ParseStep()
    {
        var token = Current;
        var position = token.Position;
        if (TryConsumeSymbol(".."))
        {
            return new AxisStepExpr(Axis.Parent, new NodeTest(NodeKind.Any, null, null), ParsePredicates(), position);
        }

        if (TryConsumeSymbol("@"))
        {
            return new AxisStepExpr(Axis.Attribute, ParseNodeTest(), ParsePredicates(), position);
        }

        if (token.Kind == Tok.Name && token.Prefix is null && Peek().IsSymbol("::"))
        {
            if (!Axes.TryGetValue(token.Text, out var axis))
            {
                throw Unsupported($"axis \"{token.Text}\"");
            }

            _index += 2;
            return new AxisStepExpr(axis, ParseNodeTest(), ParsePredicates(), position);
        }

        var isFunctionCall = token.Kind == Tok.Name && Peek().IsSymbol("(") && !(token.Prefix is null && KindTests.Contains(token.Text));
        if (!isFunctionCall && (token.Kind is Tok.Name or Tok.WildLocal or Tok.WildPrefix || token.IsSymbol("*")))
        {
            return new AxisStepExpr(Axis.Child, ParseNodeTest(), ParsePredicates(), position);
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

    private NodeTest ParseNodeTest()
    {
        var token = Advance();
        switch (token.Kind)
        {
            case Tok.Symbol when token.Text == "*":
                return new NodeTest(null, null, null);
            case Tok.WildLocal:
                return new NodeTest(null, null, token.Text);
            case Tok.WildPrefix:
                return new NodeTest(null, ResolvePrefix(token.Text, token.Position), null);
            case Tok.Name when token.Prefix is null && Current.IsSymbol("(") && KindTests.Contains(token.Text):
                _index++;
                if (!Current.IsSymbol(")"))
                {
                    throw Unsupported($"node test \"{token.Text}(…)\" with arguments");
                }

                _index++;
                return new NodeTest(token.Text switch
                {
                    "node" => NodeKind.Any,
                    "text" => NodeKind.Text,
                    "comment" => NodeKind.Comment,
                    "processing-instruction" => NodeKind.ProcessingInstruction,
                    "element" => NodeKind.Element,
                    "attribute" => NodeKind.Attribute,
                    _ => NodeKind.Document,
                }, null, null);
            case Tok.Name:
                return new NodeTest(null, token.Prefix is null ? "" : ResolvePrefix(token.Prefix, token.Position), token.Text);
            default:
                _index--;
                throw Error($"Expected a node test, found \"{token}\".");
        }
    }

    private string ResolvePrefix(string prefix, int position) =>
        _context.Namespaces.TryGetValue(prefix, out var uri)
            ? uri
            : throw new XPathStaticException($"Namespace prefix \"{prefix}\" is not declared.", position);

    private string ParseVariableName()
    {
        var token = Advance();
        if (token.Kind != Tok.Name)
        {
            _index--;
            throw Error("Expected a variable name.");
        }

        return token.Prefix is null ? token.Text : $"{token.Prefix}:{token.Text}";
    }

    private Expr ParsePrimary()
    {
        var token = Current;
        var position = token.Position;
        switch (token.Kind)
        {
            case Tok.Integer:
                _index++;
                return new LiteralExpr(Atomic.Int(BigInteger.Parse(token.Text, CultureInfo.InvariantCulture)), position);
            case Tok.Decimal:
                _index++;
                return new LiteralExpr(Atomic.Dec(Dec.Parse(token.Text)), position);
            case Tok.Double:
                _index++;
                return new LiteralExpr(Atomic.Dbl(double.Parse(token.Text, NumberStyles.Float, CultureInfo.InvariantCulture)), position);
            case Tok.String:
                _index++;
                return new LiteralExpr(Atomic.Str(token.Text), position);
            case Tok.Symbol when token.Text == "$":
                _index++;
                var name = ParseVariableName();
                if (_context.KnownVariables is { } known && !known.Contains(name) && !_localVariables.Contains(name))
                {
                    throw new XPathStaticException($"Variable ${name} is not declared.", position);
                }

                return new VarRefExpr(name, position);
            case Tok.Symbol when token.Text == "(":
                _index++;
                if (TryConsumeSymbol(")"))
                {
                    return new SequenceExpr([], position);
                }

                var inner = ParseExpr();
                Expect(")");
                return inner;
            case Tok.Symbol when token.Text == ".":
                _index++;
                return new ContextItemExpr(position);
            case Tok.Name when Peek().IsSymbol("("):
                return ParseFunctionCall();
            default:
                throw Error($"Expected an expression, found \"{token}\".");
        }
    }

    private Expr ParseFunctionCall()
    {
        var token = Advance();
        if (token.Prefix is null && ReservedFunctionNames.Contains(token.Text))
        {
            _index--;
            throw Unsupported($"\"{token.Text}(\"");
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
            ?? throw new XPathStaticException($"Function {token}#{arguments.Count} is not supported.", token.Position);
        return new FunctionCallExpr(token.ToString(), function, arguments, token.Position);
    }
}
