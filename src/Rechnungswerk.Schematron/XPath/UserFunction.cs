using System.Runtime.CompilerServices;

namespace Rechnungswerk.Schematron.XPath;

internal enum ItemTypeKind
{
    AnyItem,
    Node,
    Atomic,
}

/// <summary>A sequence type from an <c>as</c> attribute: item type plus occurrence ('1', '?', '*' or '+').</summary>
internal sealed record SequenceType(ItemTypeKind Kind, AtomicType Atomic, char Occurrence)
{
    public static SequenceType AnySequence { get; } = new(ItemTypeKind.AnyItem, default, '*');

    /// <summary>Parses <c>xs:T</c>, <c>item()</c>, <c>node()</c>, <c>element()</c> or <c>attribute()</c> with an occurrence indicator.</summary>
    public static SequenceType? Parse(string? text, Func<string, string?> resolvePrefix)
    {
        if (text is null)
        {
            return AnySequence;
        }

        text = text.Trim();
        var occurrence = '1';
        if (text.Length > 0 && text[^1] is '?' or '*' or '+')
        {
            occurrence = text[^1];
            text = text[..^1].TrimEnd();
        }

        switch (text)
        {
            case "item()":
                return new SequenceType(ItemTypeKind.AnyItem, default, occurrence);
            case "node()" or "element()" or "attribute()":
                return new SequenceType(ItemTypeKind.Node, default, occurrence);
        }

        var colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon > 0
            && resolvePrefix(text[..colon]) == StaticContext.SchemaNamespace
            && AtomicTypes.TryParse(text[(colon + 1)..], out var atomic))
        {
            return new SequenceType(ItemTypeKind.Atomic, atomic, occurrence);
        }

        return null;
    }

    /// <summary>The function conversion rules (XPath 2.0, 3.1.5): atomize, cast untyped values, promote numbers, check the cardinality.</summary>
    public Sequence Convert(Sequence value, string what)
    {
        var result = value;
        switch (Kind)
        {
            case ItemTypeKind.Atomic:
                {
                    var converted = new List<Item>(value.Count);
                    foreach (var item in value)
                    {
                        converted.Add(ConvertAtomic(Values.Atomize(item), what));
                    }

                    result = Sequence.Of(converted);
                    break;
                }

            case ItemTypeKind.Node:
                foreach (var item in value)
                {
                    if (item is not XdmNode)
                    {
                        throw new XPathException(ErrorCodes.XPTY0004, $"{what}: expected a node, got an atomic value.");
                    }
                }

                break;
        }

        var allowed = Occurrence switch
        {
            '1' => result.Count == 1,
            '?' => result.Count <= 1,
            '+' => result.Count >= 1,
            _ => true,
        };
        return allowed ? result : throw new XPathException(ErrorCodes.XPTY0004, $"{what}: expected {Describe()}, got {result.Count} items.");
    }

    private AtomicValue ConvertAtomic(AtomicValue item, string what)
    {
        if (item.Type == AtomicType.UntypedAtomic)
        {
            return Values.Cast(item, Atomic);
        }

        if (item.Type == Atomic || (Atomic == AtomicType.Decimal && item.Type == AtomicType.Integer))
        {
            return item;
        }

        if (Atomic == AtomicType.Double && item.IsNumeric)
        {
            return new DoubleValue(Values.ToDouble(item));
        }

        throw new XPathException(ErrorCodes.XPTY0004, $"{what}: expected {AtomicValue.TypeName(Atomic)}, got {AtomicValue.TypeName(item.Type)}.");
    }

    private string Describe()
    {
        var item = Kind switch
        {
            ItemTypeKind.AnyItem => "item()",
            ItemTypeKind.Node => "node()",
            _ => AtomicValue.TypeName(Atomic),
        };
        return Occurrence == '1' ? item : item + Occurrence;
    }
}

/// <summary>Converts the value of an expression to a declared type, for <c>xsl:variable as="..."</c>.</summary>
internal sealed class TypedExpr(Expr inner, SequenceType type, string what) : Expr(inner.Position)
{
    public override IEnumerable<Expr> Children => [inner];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context) => type.Convert(inner.Evaluate(focus, frame, context), what);
}

internal abstract record Instruction;

/// <summary><c>xsl:variable</c>: either an expression (evaluated lazily) or a constant (text content).</summary>
internal sealed record VariableInstruction(int Slot, Expr? Select, Sequence Constant) : Instruction;

/// <summary><c>xsl:variable as="..."</c> with a sequence constructor as content.</summary>
internal sealed record VariableBodyInstruction(int Slot, IReadOnlyList<Instruction> Body, SequenceType Type, string What) : Instruction;

internal sealed record SequenceInstruction(Expr Select) : Instruction;

internal sealed record ChooseInstruction(IReadOnlyList<(Expr Test, IReadOnlyList<Instruction> Body)> Whens, IReadOnlyList<Instruction>? Otherwise) : Instruction;

/// <summary>
/// An <c>xsl:function</c> from a rule file: <c>xsl:param</c>, then <c>xsl:variable</c>, <c>xsl:sequence</c> and
/// <c>xsl:choose</c>. The body sees its parameters and the global variables, never the caller's focus or variables.
/// </summary>
internal sealed class UserFunction(string name, IReadOnlyList<SequenceType> parameters, SequenceType returnType) : IFunction
{
    /// <summary>Calls deeper than this are an error instead of a stack overflow.</summary>
    public const int MaxCallDepth = 256;

    public string Name { get; } = name;

    public IReadOnlyList<SequenceType> Parameters { get; } = parameters;

    public SequenceType ReturnType { get; } = returnType;

    /// <summary>Set once the body is compiled; calls can be compiled before that (recursion, forward references).</summary>
    public IReadOnlyList<Instruction>? Body { get; set; }

    public int FrameSize { get; set; }

    public Sequence Invoke(FunctionCallExpr call, Focus focus, DynamicContext context, Sequence[] arguments)
    {
        var body = Body ?? throw new InvalidOperationException($"The function {Name} is not compiled.");
        if (context.CallDepth >= MaxCallDepth || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            throw new XPathException(ErrorCodes.RecursionLimit, $"The function {Name} recurses too deeply.");
        }

        context.CallDepth++;
        try
        {
            var frame = new Frame(FrameSize, Focus.None);
            for (var i = 0; i < arguments.Length; i++)
            {
                frame.Set(i, Parameters[i].Convert(arguments[i], $"Argument {i + 1} of {Name}()"));
            }

            var result = new List<Item>();
            Execute(body, frame, context, result);
            return ReturnType.Convert(Sequence.Of(result), $"The result of {Name}()");
        }
        finally
        {
            context.CallDepth--;
        }
    }

    private static void Execute(IReadOnlyList<Instruction> body, Frame frame, DynamicContext context, List<Item> result)
    {
        foreach (var instruction in body)
        {
            switch (instruction)
            {
                case VariableInstruction { Select: { } select } variable:
                    frame.SetLazy(variable.Slot, select);
                    break;
                case VariableInstruction variable:
                    frame.Set(variable.Slot, variable.Constant);
                    break;
                case VariableBodyInstruction variable:
                    {
                        var content = new List<Item>();
                        Execute(variable.Body, frame, context, content);
                        frame.Set(variable.Slot, variable.Type.Convert(Sequence.Of(content), variable.What));
                        break;
                    }

                case SequenceInstruction sequence:
                    foreach (var item in sequence.Select.Evaluate(Focus.None, frame, context))
                    {
                        result.Add(item);
                    }

                    break;
                case ChooseInstruction choose:
                    {
                        var branch = choose.Otherwise;
                        foreach (var (test, whenBody) in choose.Whens)
                        {
                            if (test.EvaluateBoolean(Focus.None, frame, context))
                            {
                                branch = whenBody;
                                break;
                            }
                        }

                        if (branch is not null)
                        {
                            Execute(branch, frame, context, result);
                        }

                        break;
                    }
            }
        }
    }
}
