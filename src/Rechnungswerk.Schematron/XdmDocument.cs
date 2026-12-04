using System.Text;
using System.Xml;
using Rechnungswerk.Schematron.XPath;

namespace Rechnungswerk.Schematron;

/// <summary>
/// A parsed, immutable XML document as the XPath data model sees it: elements, attributes, text, comments and
/// processing instructions in document order. Parse a document once and validate it against several schemas; an
/// instance is safe to share across threads.
/// </summary>
/// <remarks>
/// White space, comments and processing instructions are kept, as Saxon keeps them when it validates without a
/// schema; rules that look at <c>text()</c> or at elements containing only white space depend on that. DTDs are
/// rejected and no external resource is ever resolved.
/// </remarks>
public sealed class XdmDocument
{
    private static int s_lastId;

    private XdmDocument(XdmNode root, XdmNode[] nodes, string? baseUri)
    {
        Root = root;
        Nodes = nodes;
        BaseUri = baseUri;
        Id = Interlocked.Increment(ref s_lastId);
    }

    /// <summary>Orders nodes of different documents: stable for the lifetime of the process.</summary>
    internal int Id { get; }

    /// <summary>The URI the document was loaded from, if the caller gave one.</summary>
    public string? BaseUri { get; }

    /// <summary>The document node.</summary>
    internal XdmNode Root { get; }

    /// <summary>All nodes in document order, attributes directly after their element; index = <see cref="XdmNode.Order"/>.</summary>
    internal XdmNode[] Nodes { get; }

    /// <summary>The local name of the root element, or <see langword="null"/> when there is none.</summary>
    public string? RootElementName => Root.FirstElementChild?.LocalName;

    /// <summary>The namespace URI of the root element, or <see langword="null"/> when there is none.</summary>
    public string? RootElementNamespace => Root.FirstElementChild?.NamespaceUri;

    /// <summary>Parses a document from bytes.</summary>
    /// <param name="xml">The XML document.</param>
    /// <param name="baseUri">An optional URI to report for the document.</param>
    /// <returns>The parsed document.</returns>
    /// <exception cref="XmlException">The document is not well-formed or contains a DTD.</exception>
    public static XdmDocument Load(byte[] xml, string? baseUri = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        using var stream = new MemoryStream(xml, writable: false);
        return Load(stream, baseUri);
    }

    /// <summary>Parses a document from a stream.</summary>
    /// <param name="xml">The stream; it is read to the end and not closed.</param>
    /// <param name="baseUri">An optional URI to report for the document.</param>
    /// <returns>The parsed document.</returns>
    /// <exception cref="XmlException">The document is not well-formed or contains a DTD.</exception>
    public static XdmDocument Load(Stream xml, string? baseUri = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        using var reader = XmlReader.Create(xml, ReaderSettings());
        return Load(reader, baseUri);
    }

    /// <summary>Parses a document from a text reader.</summary>
    /// <param name="xml">The reader; it is read to the end and not closed.</param>
    /// <param name="baseUri">An optional URI to report for the document.</param>
    /// <returns>The parsed document.</returns>
    /// <exception cref="XmlException">The document is not well-formed or contains a DTD.</exception>
    public static XdmDocument Load(TextReader xml, string? baseUri = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        using var reader = XmlReader.Create(xml, ReaderSettings());
        return Load(reader, baseUri);
    }

    /// <summary>Parses a document from a file.</summary>
    /// <param name="path">The file path.</param>
    /// <returns>The parsed document.</returns>
    /// <exception cref="XmlException">The document is not well-formed or contains a DTD.</exception>
    public static XdmDocument LoadFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        using var stream = File.OpenRead(path);
        return Load(stream, new Uri(Path.GetFullPath(path)).AbsoluteUri);
    }

    /// <summary>
    /// Parses a document from an XML reader positioned before the document. The reader's settings decide how white
    /// space, comments and DTDs are treated; prefer the other overloads, which keep white space and reject DTDs.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <param name="baseUri">An optional URI to report for the document.</param>
    /// <returns>The parsed document.</returns>
    public static XdmDocument Load(XmlReader reader, string? baseUri = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var builder = new Builder();
        return builder.Build(reader, baseUri);
    }

    internal static XmlReaderSettings ReaderSettings() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = false,
        IgnoreProcessingInstructions = false,
        IgnoreWhitespace = false,
        CloseInput = false,
    };

    private sealed class Builder
    {
        private readonly List<XdmNode> _nodes = [];

        public XdmDocument Build(XmlReader reader, string? baseUri)
        {
            var root = new XdmNode(XdmNodeKind.Document, string.Empty, string.Empty, string.Empty, null, null, 1, 1) { Attributes = [] };
            var stack = new Stack<(XdmNode Node, List<XdmNode> Children)>();
            var rootChildren = new List<XdmNode>();
            stack.Push((root, rootChildren));
            var lineInfo = reader as IXmlLineInfo;
            StringBuilder? text = null;
            var textLine = 0;
            var textColumn = 0;

            void FlushText()
            {
                if (text is null)
                {
                    return;
                }

                var (parent, children) = stack.Peek();
                children.Add(new XdmNode(XdmNodeKind.Text, string.Empty, string.Empty, string.Empty, text.ToString(), parent, textLine, textColumn));
                text = null;
            }

            while (reader.Read())
            {
                var line = lineInfo?.LineNumber ?? 0;
                var column = lineInfo?.LinePosition ?? 0;
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        {
                            FlushText();
                            var (parent, children) = stack.Peek();
                            var element = new XdmNode(XdmNodeKind.Element, reader.LocalName, reader.NamespaceURI, reader.Prefix, null, parent, line, column);
                            children.Add(element);
                            var attributes = new List<XdmNode>();
                            if (reader.MoveToFirstAttribute())
                            {
                                do
                                {
                                    if (reader.NamespaceURI == "http://www.w3.org/2000/xmlns/")
                                    {
                                        continue;
                                    }

                                    attributes.Add(new XdmNode(
                                        XdmNodeKind.Attribute,
                                        reader.LocalName,
                                        reader.NamespaceURI,
                                        reader.Prefix,
                                        reader.Value,
                                        element,
                                        lineInfo?.LineNumber ?? 0,
                                        lineInfo?.LinePosition ?? 0));
                                }
                                while (reader.MoveToNextAttribute());

                                reader.MoveToElement();
                            }

                            element.Attributes = attributes.Count == 0 ? [] : [.. attributes];
                            if (reader.IsEmptyElement)
                            {
                                element.Children = [];
                            }
                            else
                            {
                                stack.Push((element, []));
                            }

                            break;
                        }

                    case XmlNodeType.EndElement:
                        {
                            FlushText();
                            var (element, children) = stack.Pop();
                            element.Children = children.Count == 0 ? [] : [.. children];
                            break;
                        }

                    case XmlNodeType.Text:
                    case XmlNodeType.CDATA:
                    case XmlNodeType.Whitespace:
                    case XmlNodeType.SignificantWhitespace:
                        if (stack.Count == 1)
                        {
                            // White space outside the root element is not part of the data model.
                            break;
                        }

                        if (text is null)
                        {
                            text = new StringBuilder();
                            textLine = line;
                            textColumn = column;
                        }

                        text.Append(reader.Value);
                        break;

                    case XmlNodeType.Comment:
                        {
                            FlushText();
                            var (parent, children) = stack.Peek();
                            children.Add(new XdmNode(XdmNodeKind.Comment, string.Empty, string.Empty, string.Empty, reader.Value, parent, line, column));
                            break;
                        }

                    case XmlNodeType.ProcessingInstruction:
                        {
                            FlushText();
                            var (parent, children) = stack.Peek();
                            children.Add(new XdmNode(XdmNodeKind.ProcessingInstruction, reader.LocalName, string.Empty, string.Empty, reader.Value, parent, line, column));
                            break;
                        }

                    default:
                        break;
                }
            }

            root.Children = [.. rootChildren];
            Number(root);
            var document = new XdmDocument(root, [.. _nodes], baseUri);
            foreach (var node in document.Nodes)
            {
                node.Document = document;
            }

            return document;
        }

        // Iterative, so that a deeply nested (hostile) document cannot overflow the stack.
        private void Number(XdmNode root)
        {
            var stack = new Stack<(XdmNode Node, int Next)>();
            Enter(root);
            stack.Push((root, 0));
            while (stack.Count > 0)
            {
                var (node, next) = stack.Pop();
                if (next < node.Children.Length)
                {
                    stack.Push((node, next + 1));
                    var child = node.Children[next];
                    child.SiblingIndex = next;
                    Enter(child);
                    stack.Push((child, 0));
                }
                else
                {
                    node.End = _nodes.Count - 1;
                }
            }
        }

        private void Enter(XdmNode node)
        {
            node.Order = _nodes.Count;
            _nodes.Add(node);
            foreach (var attribute in node.Attributes)
            {
                attribute.Order = _nodes.Count;
                attribute.End = attribute.Order;
                _nodes.Add(attribute);
            }
        }
    }
}
