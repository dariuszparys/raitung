using Rechnungswerk.Schematron.XPath;

namespace Rechnungswerk.Schematron.Engine;

/// <summary>A part of an assertion message: literal text, <c>value-of</c> or <c>name</c>.</summary>
internal abstract record MessagePart;

internal sealed record TextPart(string Text) : MessagePart;

internal sealed record ValueOfPart(Expr Select) : MessagePart;

/// <summary><c>name</c>: the name of the context node, or of the node <see cref="Path"/> selects.</summary>
internal sealed record NamePart(Expr? Path) : MessagePart;

internal sealed record CompiledAssertion(
    bool IsReport,
    string? Id,
    string? Flag,
    string? Role,
    Expr Test,
    string TestSource,
    IReadOnlyList<MessagePart> Message);

internal sealed record CompiledRule(
    string? PatternId,
    string ContextSource,
    Expr Match,
    int MatchFrameSize,
    IReadOnlyList<(int Slot, Expr Value)> Lets,
    int FrameSize,
    IReadOnlyList<CompiledAssertion> Assertions);

internal sealed record CompiledPattern(string? Id, IReadOnlyList<CompiledRule> Rules);

/// <summary>A loaded schema: immutable and shared by all validations.</summary>
internal sealed record CompiledSchema(
    string? Title,
    string? SchemaVersion,
    string Phase,
    IReadOnlyList<string> Phases,
    GlobalVariables Globals,
    IReadOnlyList<CompiledPattern> Patterns,
    DocumentSource Documents,
    StaticContext Static);
