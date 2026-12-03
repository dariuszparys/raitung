using System.Text.RegularExpressions;
using SchematronSpike.XPath;

namespace SchematronSpike.Schematron;

/// <summary>Type from <c>as="…"</c>. Atomic null means "any item"; Occurrence is '1', '?', '*' or '+'.</summary>
public sealed partial record SequenceType(XsType? Atomic, char Occurrence)
{
    public static SequenceType? Parse(string? text)
    {
        if (text is null)
        {
            return new SequenceType(null, '*');
        }

        var match = Pattern().Match(text.Trim());
        if (!match.Success)
        {
            return null;
        }

        XsType? atomic = match.Groups[1].Value switch
        {
            "xs:string" => XsType.String,
            "xs:boolean" => XsType.Boolean,
            "xs:integer" => XsType.Integer,
            "xs:decimal" => XsType.Decimal,
            "xs:double" => XsType.Double,
            "xs:date" => XsType.Date,
            _ => null,
        };
        return new SequenceType(atomic, match.Groups[2].Length == 0 ? '1' : match.Groups[2].Value[0]);
    }

    /// <summary>Function conversion rules (XPath 2.0, 3.1.5): atomize, cast untyped values, promote numbers, check the cardinality.</summary>
    public List<object> Convert(List<object> value, string what)
    {
        var result = value;
        if (Atomic is { } target)
        {
            result = [];
            foreach (var item in Conv.Atomize(value))
            {
                if (item.Type == XsType.UntypedAtomic)
                {
                    result.Add(Conv.Cast(item, target));
                }
                else if (item.Type == target || (target == XsType.Decimal && item.Type == XsType.Integer))
                {
                    result.Add(item);
                }
                else if (target == XsType.Double && item.IsNumeric)
                {
                    result.Add(XPath.Atomic.Dbl(Conv.ToDouble(item)));
                }
                else
                {
                    throw new XPathDynamicException("XPTY0004", $"{what}: expected xs:{XPath.Atomic.TypeName(target)}, got xs:{XPath.Atomic.TypeName(item.Type)}.");
                }
            }
        }

        var allowed = Occurrence switch
        {
            '1' => result.Count == 1,
            '?' => result.Count <= 1,
            '+' => result.Count >= 1,
            _ => true,
        };
        return allowed ? result : throw new XPathDynamicException("XPTY0004", $"{what}: cardinality \"{Occurrence}\" violated ({result.Count} values).");
    }

    [GeneratedRegex(@"^(xs:[A-Za-z]+|item\(\)|node\(\)|element\(\))([?*+]?)$")]
    private static partial Regex Pattern();
}

public abstract record Instruction;

/// <summary>Exactly one is set: Select, Text (text content) or Body with Type (instructions plus <c>as</c>).</summary>
public sealed record VariableInstruction(string Name, Expr? Select, string? Text, List<Instruction>? Body = null, SequenceType? Type = null) : Instruction;

public sealed record SequenceInstruction(Expr Select) : Instruction;

public sealed record ChooseInstruction(List<(Expr Test, List<Instruction> Body)> Whens, List<Instruction>? Otherwise) : Instruction;

/// <summary>
/// An <c>xsl:function</c> from the rule file. Only what the XRechnung rules 2.6.0 need is evaluated:
/// xsl:param, xsl:variable (with select, text content or as + instructions), xsl:sequence and xsl:choose/when/otherwise.
/// </summary>
public sealed class UserFunction(string name)
{
    public string Name { get; } = name;
    public List<(string Name, SequenceType Type)> Parameters { get; } = [];
    public SequenceType ReturnType { get; set; } = new(null, '*');
    public List<Instruction>? Body { get; set; }

    public List<object> Invoke(Focus caller, List<object>[] arguments)
    {
        if (Body is null)
        {
            throw new XPathDynamicException("XTSE0010", $"Function {Name} contains unsupported XSLT.");
        }

        var dynamic = caller.Dynamic;
        if (++dynamic.CallDepth > 1000)
        {
            dynamic.CallDepth = 0;
            throw new XPathDynamicException("SXLM0001", $"Function {Name}: recursion too deep.");
        }

        try
        {
            // No context item and no variables of the caller: only global variables and the parameters.
            var focus = new Focus(null, 0, 0, dynamic.Globals, dynamic);
            for (var i = 0; i < Parameters.Count; i++)
            {
                focus = focus.Bind(Parameters[i].Name, Parameters[i].Type.Convert(arguments[i], $"{Name}(${Parameters[i].Name})"));
            }

            return ReturnType.Convert(Execute(Body, focus), $"result of {Name}()");
        }
        finally
        {
            dynamic.CallDepth--;
        }
    }

    private static List<object> Execute(List<Instruction> body, Focus focus)
    {
        var result = new List<object>();
        foreach (var instruction in body)
        {
            switch (instruction)
            {
                case VariableInstruction variable:
                    // Text content yields a temporary tree in XSLT; atomized that is xs:untypedAtomic.
                    focus = focus.Bind(variable.Name, variable switch
                    {
                        { Select: { } select } => Evaluator.Eval(select, focus),
                        { Body: { } nested, Type: { } type } => type.Convert(Execute(nested, focus), $"Variable ${variable.Name}"),
                        _ => Conv.One(Atomic.Untyped(variable.Text ?? "")),
                    });
                    break;
                case SequenceInstruction sequence:
                    result.AddRange(Evaluator.Eval(sequence.Select, focus));
                    break;
                case ChooseInstruction choose:
                    var branch = choose.Whens.FirstOrDefault(w => Conv.EffectiveBoolean(Evaluator.Eval(w.Test, focus))).Body ?? choose.Otherwise;
                    if (branch is not null)
                    {
                        result.AddRange(Execute(branch, focus));
                    }

                    break;
            }
        }

        return result;
    }
}
