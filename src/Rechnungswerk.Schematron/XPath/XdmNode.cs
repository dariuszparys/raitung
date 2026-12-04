using System.Text;

namespace Rechnungswerk.Schematron.XPath;

internal enum XdmNodeKind
{
    Document,
    Element,
    Attribute,
    Text,
    Comment,
    ProcessingInstruction,
}

/// <summary>An item of an XPath sequence: a node or an atomic value.</summary>
internal abstract class Item;

/// <summary>A node of an <see cref="XdmDocument"/>. Immutable once the document is built.</summary>
internal sealed class XdmNode : Item
{
    private string? _stringValue;

    public XdmNode(XdmNodeKind kind, string localName, string namespaceUri, string prefix, string? value, XdmNode? parent, int line, int column)
    {
        Kind = kind;
        LocalName = localName;
        NamespaceUri = namespaceUri;
        Prefix = prefix;
        _stringValue = value;
        Parent = parent;
        Line = line;
        Column = column;
    }

    public XdmNodeKind Kind { get; }

    public string LocalName { get; }

    public string NamespaceUri { get; }

    public string Prefix { get; }

    public XdmNode? Parent { get; }

    public XdmNode[] Children { get; internal set; } = [];

    public XdmNode[] Attributes { get; internal set; } = [];

    /// <summary>Position in document order; attributes follow their element.</summary>
    public int Order { get; internal set; }

    /// <summary>Order of the last node in this node's subtree (attributes included).</summary>
    public int End { get; internal set; }

    /// <summary>Index among the parent's children (not set for attributes).</summary>
    public int SiblingIndex { get; internal set; }

    public XdmDocument Document { get; internal set; } = null!;

    public int Line { get; }

    public int Column { get; }

    public bool IsElement => Kind == XdmNodeKind.Element;

    public XdmNode? FirstElementChild
    {
        get
        {
            foreach (var child in Children)
            {
                if (child.Kind == XdmNodeKind.Element)
                {
                    return child;
                }
            }

            return null;
        }
    }

    /// <summary>The string value (XDM): the concatenated descendant text for documents and elements.</summary>
    public string StringValue
    {
        get
        {
            // Computing it twice in a race gives the same string, so no lock is needed.
            if (_stringValue is null)
            {
                _stringValue = ComputeStringValue();
            }

            return _stringValue;
        }
    }

    private string ComputeStringValue()
    {
        if (Kind is not (XdmNodeKind.Element or XdmNodeKind.Document))
        {
            return string.Empty;
        }

        var nodes = Document.Nodes;
        string? single = null;
        StringBuilder? builder = null;
        for (var i = Order + 1; i <= End; i++)
        {
            var node = nodes[i];
            if (node.Kind != XdmNodeKind.Text)
            {
                continue;
            }

            if (single is null)
            {
                single = node.StringValue;
            }
            else
            {
                builder ??= new StringBuilder(single);
                builder.Append(node.StringValue);
            }
        }

        return builder?.ToString() ?? single ?? string.Empty;
    }

    /// <summary>The name with the prefix used in the document, as <c>fn:name</c> returns it.</summary>
    public string QualifiedName => Kind switch
    {
        XdmNodeKind.Element or XdmNodeKind.Attribute => Prefix.Length == 0 ? LocalName : Prefix + ":" + LocalName,
        XdmNodeKind.ProcessingInstruction => LocalName,
        _ => string.Empty,
    };

    public XdmNode TreeRoot
    {
        get
        {
            var node = this;
            while (node.Parent is { } parent)
            {
                node = parent;
            }

            return node;
        }
    }

    /// <summary>
    /// A location path such as <c>/rsm:CrossIndustryInvoice[1]/rsm:ExchangedDocument[1]/ram:ID[1]</c>, with the
    /// prefixes of the document; an element in a default namespace is written <c>Q{uri}name[n]</c>.
    /// </summary>
    public string Path
    {
        get
        {
            if (Kind == XdmNodeKind.Document)
            {
                return "/";
            }

            var segments = new List<string>();
            for (var node = this; node is not null && node.Kind != XdmNodeKind.Document; node = node.Parent)
            {
                segments.Add(node.PathStep());
            }

            var builder = new StringBuilder();
            for (var i = segments.Count - 1; i >= 0; i--)
            {
                builder.Append('/').Append(segments[i]);
            }

            return builder.ToString();
        }
    }

    private string PathStep()
    {
        switch (Kind)
        {
            case XdmNodeKind.Element:
                {
                    var index = 1;
                    if (Parent is { } parent)
                    {
                        for (var i = 0; i < SiblingIndex; i++)
                        {
                            var sibling = parent.Children[i];
                            if (sibling.Kind == XdmNodeKind.Element && sibling.LocalName == LocalName && sibling.NamespaceUri == NamespaceUri)
                            {
                                index++;
                            }
                        }
                    }

                    return $"{StepName()}[{index}]";
                }

            case XdmNodeKind.Attribute:
                return "@" + StepName();
            case XdmNodeKind.Text:
                return $"text()[{SameKindIndex()}]";
            case XdmNodeKind.Comment:
                return $"comment()[{SameKindIndex()}]";
            default:
                return $"processing-instruction({LocalName})[{SameKindIndex()}]";
        }
    }

    private string StepName()
    {
        if (Prefix.Length > 0)
        {
            return Prefix + ":" + LocalName;
        }

        return NamespaceUri.Length == 0 ? LocalName : "Q{" + NamespaceUri + "}" + LocalName;
    }

    private int SameKindIndex()
    {
        var index = 1;
        if (Parent is { } parent)
        {
            for (var i = 0; i < SiblingIndex; i++)
            {
                if (parent.Children[i].Kind == Kind)
                {
                    index++;
                }
            }
        }

        return index;
    }
}
