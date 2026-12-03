using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Tokens;

namespace Rechnungswerk.Pdf.Internal;

/// <summary>
/// Checks the carrier's content for what PDF/A-3b forbids and an appended update cannot fix. Two passes:
/// <list type="bullet">
/// <item>the pages, with their content streams interpreted far enough to know which fonts, colour spaces, images,
/// forms, patterns and graphics states are used, and their annotations;</item>
/// <item>every object of the file, for features forbidden wherever they appear: LZW and external streams,
/// interpolated and PostScript XObjects, forbidden actions.</item>
/// </list>
/// It is a pre-flight check, not a validator: it does not inspect font programs, ICC profiles or image data.
/// </summary>
internal sealed class ContentCheck
{
    private const int MaxDepth = 32;

    private static readonly HashSet<string> s_standardBlendModes =
    [
        "Normal", "Compatible", "Multiply", "Screen", "Overlay", "Darken", "Lighten", "ColorDodge", "ColorBurn",
        "HardLight", "SoftLight", "Difference", "Exclusion", "Hue", "Saturation", "Color", "Luminosity",
    ];

    private static readonly HashSet<string> s_forbiddenActions =
    [
        "Launch", "Sound", "Movie", "ResetForm", "ImportData", "Hide", "SetOCGState", "Rendition", "Trans", "GoTo3DView",
        "JavaScript",
    ];

    private static readonly HashSet<string> s_allowedNamedActions = ["NextPage", "PrevPage", "FirstPage", "LastPage"];

    private static readonly HashSet<string> s_allowedAnnotations =
    [
        "Text", "Link", "FreeText", "Line", "Square", "Circle", "Polygon", "PolyLine", "Highlight", "Underline",
        "Squiggly", "StrikeOut", "Stamp", "Caret", "Ink", "Popup", "FileAttachment", "Widget", "PrinterMark", "TrapNet",
        "Watermark", "Redact",
    ];

    private readonly PdfObjects _objects;
    private readonly List<PdfProblem> _problems;
    private readonly HashSet<string> _reported = [];
    private readonly HashSet<IndirectReference> _visitedStreams = [];
    private readonly HashSet<IndirectReference> _checkedFonts = [];
    private readonly int _intentComponents;
    private string _location = "the document";

    private ContentCheck(PdfObjects objects, List<PdfProblem> problems)
    {
        _objects = objects;
        _problems = problems;
        _intentComponents = OutputIntentComponents(objects);
    }

    public static void Run(PdfObjects objects, List<PdfProblem> problems)
    {
        var check = new ContentCheck(objects, problems);
        check.CheckCatalog();
        check.CheckPages();
        check.CheckAllObjects();
    }

    /// <summary>
    /// The number of colour components of the output intent the hybrid invoice will have: the carrier's PDF/A intent,
    /// else the profile of its other intents (the update reuses it), else 3 for the bundled sRGB profile.
    /// </summary>
    private static int OutputIntentComponents(PdfObjects objects)
    {
        var catalog = objects.Dictionary(new IndirectReferenceToken(objects.Root));
        var intents = objects.Get<ArrayToken>(catalog, "OutputIntents");
        int? other = null;
        foreach (var entry in intents?.Data ?? [])
        {
            var intent = objects.Dictionary(entry);
            var profile = objects.Dictionary(intent?.Data.GetValueOrDefault("DestOutputProfile"));
            if (profile is null || objects.Get<NumericToken>(profile, "N") is not { } components)
            {
                continue;
            }

            if (objects.Name(intent, "S") == "GTS_PDFA1")
            {
                return components.Int;
            }

            other ??= components.Int;
        }

        return other ?? 3;
    }

    private void Report(PdfProblemKind kind, string message)
    {
        if (_reported.Add($"{kind}|{message}"))
        {
            _problems.Add(new PdfProblem(kind, message));
        }
    }

    private void CheckCatalog()
    {
        var catalog = _objects.Dictionary(new IndirectReferenceToken(_objects.Root));
        if (catalog is null)
        {
            return;
        }

        if (catalog.Data.ContainsKey("AA"))
        {
            Report(PdfProblemKind.ForbiddenAction, "The document catalog has additional actions (/AA).");
        }

        var form = _objects.Dictionary(catalog.Data.GetValueOrDefault("AcroForm"));
        if (form is not null)
        {
            if (_objects.Resolve(form.Data.GetValueOrDefault("NeedAppearances")) is BooleanToken { Data: true })
            {
                Report(PdfProblemKind.ForbiddenFormSetting, "The interactive form sets NeedAppearances to true.");
            }

            if (form.Data.ContainsKey("XFA"))
            {
                Report(PdfProblemKind.ForbiddenFormSetting, "The interactive form contains XFA.");
            }
        }
    }

    private void CheckPages()
    {
        var catalog = _objects.Dictionary(new IndirectReferenceToken(_objects.Root));
        var root = catalog?.Data.GetValueOrDefault("Pages");
        if (root is null)
        {
            return;
        }

        var number = 0;
        var visited = new HashSet<IndirectReference>();
        var pending = new Stack<(IToken Node, DictionaryToken? Resources, int Depth)>();
        pending.Push((root, null, 0));
        while (pending.Count > 0)
        {
            var (token, inherited, depth) = pending.Pop();
            if ((token is IndirectReferenceToken reference && !visited.Add(reference.Data)) || depth > MaxDepth)
            {
                continue;
            }

            var node = _objects.Dictionary(token);
            if (node is null)
            {
                continue;
            }

            var resources = _objects.Dictionary(node.Data.GetValueOrDefault("Resources")) ?? inherited;
            if (_objects.Get<ArrayToken>(node, "Kids") is { } kids)
            {
                for (var i = kids.Length - 1; i >= 0; i--)
                {
                    pending.Push((kids[i], resources, depth + 1));
                }

                continue;
            }

            number++;
            CheckPage(node, resources, number);
        }
    }

    private void CheckPage(DictionaryToken page, DictionaryToken? resources, int number)
    {
        _location = $"Page {number}";
        if (page.Data.ContainsKey("AA"))
        {
            Report(PdfProblemKind.ForbiddenAction, $"{_location} has additional actions (/AA).");
        }

        CheckGroup(page, resources);

        var contents = page.Data.GetValueOrDefault("Contents");
        var parts = _objects.Resolve(contents) switch
        {
            StreamToken stream => [stream],
            ArrayToken array => array.Data.Select(x => _objects.Resolve(x)).OfType<StreamToken>().ToList(),
            _ => new List<StreamToken>(),
        };

        // The streams of a page form one content stream; an operator may even be split across two of them.
        using var content = new MemoryStream();
        foreach (var part in parts)
        {
            if (_objects.Decode(part) is { } bytes)
            {
                content.Write(bytes);
                content.WriteByte((byte)'\n');
            }
        }

        ScanContent(content.ToArray(), resources, 0);

        foreach (var annotation in _objects.Get<ArrayToken>(page, "Annots")?.Data ?? [])
        {
            if (_objects.Dictionary(annotation) is { } dictionary)
            {
                CheckAnnotation(dictionary, resources);
            }
        }
    }

    private void CheckAnnotation(DictionaryToken annotation, DictionaryToken? resources)
    {
        var subtype = _objects.Name(annotation, "Subtype") ?? "(none)";
        if (!s_allowedAnnotations.Contains(subtype))
        {
            Report(PdfProblemKind.ForbiddenAnnotation, $"{_location} has a {subtype} annotation, which PDF/A forbids.");
            return;
        }

        if (subtype != "Popup")
        {
            var flags = _objects.Get<NumericToken>(annotation, "F")?.Int;
            const int invisible = 1, hidden = 2, print = 4, noView = 32, toggleNoView = 256;
            if (flags is not { } value || (value & print) == 0 || (value & (invisible | hidden | noView | toggleNoView)) != 0)
            {
                Report(
                    PdfProblemKind.ForbiddenAnnotation,
                    $"{_location} has a {subtype} annotation whose flags (/F {(flags?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "missing")}) do not set Print or hide it; PDF/A requires printable, visible annotations.");
            }
        }

        if (subtype == "Widget" && (annotation.Data.ContainsKey("A") || annotation.Data.ContainsKey("AA")))
        {
            Report(PdfProblemKind.ForbiddenAction, $"{_location} has a form field widget with an action.");
        }

        var appearance = _objects.Dictionary(annotation.Data.GetValueOrDefault("AP"));
        if (appearance is null)
        {
            if (subtype is not ("Popup" or "Link") && HasArea(annotation))
            {
                Report(PdfProblemKind.ForbiddenAnnotation, $"{_location} has a {subtype} annotation without an appearance stream.");
            }

            return;
        }

        if (appearance.Data.Keys.Any(x => x != "N"))
        {
            Report(PdfProblemKind.ForbiddenAnnotation, $"{_location} has a {subtype} annotation whose appearance has other entries than N.");
        }

        var normal = appearance.Data.GetValueOrDefault("N");
        switch (_objects.Resolve(normal))
        {
            case StreamToken:
                ScanForm(normal!, resources, 0);
                break;
            case DictionaryToken states:
                foreach (var state in states.Data.Values)
                {
                    ScanForm(state, resources, 0);
                }

                break;
        }
    }

    private bool HasArea(DictionaryToken annotation)
    {
        if (_objects.Get<ArrayToken>(annotation, "Rect") is not { Length: 4 } rect)
        {
            return false;
        }

        double Value(int i) => _objects.Resolve(rect[i]) is NumericToken n ? n.Double : 0;
        return Math.Abs(Value(2) - Value(0)) > 0 && Math.Abs(Value(3) - Value(1)) > 0;
    }

    private void CheckGroup(DictionaryToken owner, DictionaryToken? resources)
    {
        var group = _objects.Dictionary(owner.Data.GetValueOrDefault("Group"));
        if (group is not null && group.Data.TryGetValue("CS", out var space))
        {
            UseColourSpace(space, resources, 0);
        }
    }

    private void ScanForm(IToken token, DictionaryToken? parentResources, int depth)
    {
        if (depth > MaxDepth || (token is IndirectReferenceToken reference && !_visitedStreams.Add(reference.Data)))
        {
            return;
        }

        if (_objects.Resolve(token) is not StreamToken form)
        {
            return;
        }

        var resources = _objects.Dictionary(form.StreamDictionary.Data.GetValueOrDefault("Resources")) ?? parentResources;
        CheckGroup(form.StreamDictionary, resources);
        if (_objects.Decode(form) is { } content)
        {
            ScanContent(content, resources, depth + 1);
        }
    }

    private void ScanContent(byte[] content, DictionaryToken? resources, int depth)
    {
        var operands = new List<IToken>();
        try
        {
            var scanner = new CoreTokenScanner(new MemoryInputBytes(content), new StackDepthGuard(256), useLenientParsing: true);
            while (scanner.MoveNext())
            {
                switch (scanner.CurrentToken)
                {
                    case OperatorToken operation:
                        Operate(operation.Data, operands, resources, depth);
                        operands.Clear();
                        break;
                    case InlineImageDataToken:
                        operands.Clear();
                        break;
                    case { } operand:
                        operands.Add(operand);
                        break;
                }
            }
        }
#pragma warning disable CA1031 // Content the tokenizer cannot read is not judged; the check reports what it can see.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    private void Operate(string operation, List<IToken> operands, DictionaryToken? resources, int depth)
    {
        var name = operands.Count > 0 ? operands[^1] as NameToken : null;
        switch (operation)
        {
            case "k" or "K":
                UseDevice("DeviceCMYK", resources);
                break;
            case "rg" or "RG":
                UseDevice("DeviceRGB", resources);
                break;
            case "cs" or "CS" when name is not null:
                UseColourSpace(name, resources, 0);
                break;
            case "scn" or "SCN" when name is not null:
                UsePattern(Resource(resources, "Pattern", name.Data), resources, depth);
                break;
            case "sh" when name is not null:
                UseShading(Resource(resources, "Shading", name.Data), resources);
                break;
            case "Do" when name is not null:
                UseXObject(Resource(resources, "XObject", name.Data), resources, depth);
                break;
            case "Tf" when operands.Count > 0 && operands[0] is NameToken font:
                UseFont(Resource(resources, "Font", font.Data), resources, depth);
                break;
            case "gs" when name is not null:
                UseGraphicsState(Resource(resources, "ExtGState", name.Data), resources, depth);
                break;
            case "ID":
                UseInlineImage(operands, resources);
                break;
        }
    }

    private IToken? Resource(DictionaryToken? resources, string category, string name)
        => _objects.Dictionary(resources?.Data.GetValueOrDefault(category))?.Data.GetValueOrDefault(name);

    private void UseDevice(string device, DictionaryToken? resources)
    {
        var covered = device switch
        {
            "DeviceRGB" => _intentComponents == 3 || HasDefault(resources, "DefaultRGB"),
            "DeviceCMYK" => _intentComponents == 4 || HasDefault(resources, "DefaultCMYK"),
            _ => true,
        };

        if (!covered)
        {
            var intent = _intentComponents switch
            {
                3 => "RGB",
                4 => "CMYK",
                1 => "grey",
                _ => $"{_intentComponents}-component",
            };
            Report(
                PdfProblemKind.DeviceColourNotCovered,
                $"{_location} uses {device}, which the {intent} output intent does not cover.");
        }
    }

    private bool HasDefault(DictionaryToken? resources, string key)
        => _objects.Dictionary(resources?.Data.GetValueOrDefault("ColorSpace"))?.Data.ContainsKey(key) == true;

    private void UseColourSpace(IToken? token, DictionaryToken? resources, int depth)
    {
        if (depth > MaxDepth)
        {
            return;
        }

        switch (_objects.Resolve(token))
        {
            case NameToken name:
                switch (name.Data)
                {
                    case "DeviceRGB" or "RGB":
                        UseDevice("DeviceRGB", resources);
                        break;
                    case "DeviceCMYK" or "CMYK":
                        UseDevice("DeviceCMYK", resources);
                        break;
                    case "DeviceGray" or "G" or "Pattern":
                        break;
                    default:
                        if (Resource(resources, "ColorSpace", name.Data) is { } named)
                        {
                            UseColourSpace(named, resources, depth + 1);
                        }

                        break;
                }

                break;
            case ArrayToken { Length: > 0 } array:
                var family = (_objects.Resolve(array[0]) as NameToken)?.Data;
                switch (family)
                {
                    case "Indexed" or "I" when array.Length > 1:
                        UseColourSpace(array[1], resources, depth + 1);
                        break;
                    case "Separation" or "DeviceN" when array.Length > 2:
                        UseColourSpace(array[2], resources, depth + 1);
                        break;
                    case "Pattern" when array.Length > 1:
                        UseColourSpace(array[1], resources, depth + 1);
                        break;
                }

                break;
        }
    }

    private void UsePattern(IToken? token, DictionaryToken? resources, int depth)
    {
        var dictionary = _objects.Dictionary(token);
        if (dictionary is null)
        {
            return;
        }

        if (_objects.Get<NumericToken>(dictionary, "PatternType")?.Int == 1)
        {
            ScanForm(token!, resources, depth);
        }
        else
        {
            UseShading(dictionary.Data.GetValueOrDefault("Shading"), resources);
        }
    }

    private void UseShading(IToken? token, DictionaryToken? resources)
    {
        var shading = _objects.Dictionary(token);
        if (shading is not null)
        {
            UseColourSpace(shading.Data.GetValueOrDefault("ColorSpace"), resources, 0);
        }
    }

    private void UseXObject(IToken? token, DictionaryToken? resources, int depth)
    {
        if (_objects.Resolve(token) is not StreamToken xobject)
        {
            return;
        }

        var dictionary = xobject.StreamDictionary;
        switch (_objects.Name(dictionary, "Subtype"))
        {
            case "Image":
                if (_objects.Resolve(dictionary.Data.GetValueOrDefault("ImageMask")) is not BooleanToken { Data: true })
                {
                    UseColourSpace(dictionary.Data.GetValueOrDefault("ColorSpace"), resources, 0);
                }

                break;
            case "Form":
                ScanForm(token!, resources, depth);
                break;
        }
    }

    private void UseFont(IToken? token, DictionaryToken? resources, int depth)
    {
        if (token is IndirectReferenceToken reference && !_checkedFonts.Add(reference.Data))
        {
            return;
        }

        var font = _objects.Dictionary(token);
        if (font is null)
        {
            return;
        }

        var subtype = _objects.Name(font, "Subtype");
        if (subtype == "Type3")
        {
            var fontResources = _objects.Dictionary(font.Data.GetValueOrDefault("Resources")) ?? resources;
            foreach (var glyph in _objects.Dictionary(font.Data.GetValueOrDefault("CharProcs"))?.Data.Values ?? [])
            {
                ScanForm(glyph, fontResources, depth + 1);
            }

            return;
        }

        var described = font;
        if (subtype == "Type0" && _objects.Get<ArrayToken>(font, "DescendantFonts") is { Length: > 0 } descendants)
        {
            described = _objects.Dictionary(descendants[0]) ?? font;
        }

        var descriptor = _objects.Dictionary(described.Data.GetValueOrDefault("FontDescriptor"));
        var embedded = descriptor is not null
            && (descriptor.Data.ContainsKey("FontFile") || descriptor.Data.ContainsKey("FontFile2") || descriptor.Data.ContainsKey("FontFile3"));
        if (!embedded)
        {
            var baseFont = _objects.Name(font, "BaseFont") ?? "(unnamed)";
            Report(PdfProblemKind.FontNotEmbedded, $"{_location} uses the font {baseFont}, which is not embedded.");
        }
    }

    private void UseGraphicsState(IToken? token, DictionaryToken? resources, int depth)
    {
        var state = _objects.Dictionary(token);
        if (state is null)
        {
            return;
        }

        var blend = _objects.Resolve(state.Data.GetValueOrDefault("BM"));
        var modes = blend switch
        {
            NameToken mode => [mode.Data],
            ArrayToken array => array.Data.Select(x => (_objects.Resolve(x) as NameToken)?.Data ?? "(invalid)").ToList(),
            _ => new List<string>(),
        };
        foreach (var mode in modes.Where(x => !s_standardBlendModes.Contains(x)))
        {
            Report(PdfProblemKind.ForbiddenGraphicsState, $"{_location} uses the blend mode {mode}, which is not a standard one.");
        }

        if (state.Data.ContainsKey("TR"))
        {
            Report(PdfProblemKind.ForbiddenGraphicsState, $"{_location} uses a transfer function (/TR).");
        }

        if (state.Data.TryGetValue("TR2", out var transfer) && (_objects.Resolve(transfer) as NameToken)?.Data != "Default")
        {
            Report(PdfProblemKind.ForbiddenGraphicsState, $"{_location} uses a transfer function (/TR2).");
        }

        if (_objects.Dictionary(state.Data.GetValueOrDefault("SMask")) is { } mask && mask.Data.TryGetValue("G", out var group))
        {
            ScanForm(group, resources, depth);
        }
    }

    private void UseInlineImage(List<IToken> operands, DictionaryToken? resources)
    {
        var entries = new Dictionary<string, IToken>();
        for (var i = 0; i + 1 < operands.Count; i += 2)
        {
            if (operands[i] is NameToken key)
            {
                entries[key.Data] = operands[i + 1];
            }
        }

        var isMask = (entries.GetValueOrDefault("IM") ?? entries.GetValueOrDefault("ImageMask")) is BooleanToken { Data: true };
        var space = entries.GetValueOrDefault("CS") ?? entries.GetValueOrDefault("ColorSpace");
        if (!isMask && space is not null)
        {
            UseColourSpace(space, resources, 0);
        }

        var filters = (entries.GetValueOrDefault("F") ?? entries.GetValueOrDefault("Filter")) switch
        {
            NameToken filter => [filter.Data],
            ArrayToken array => array.Data.OfType<NameToken>().Select(x => x.Data).ToList(),
            _ => new List<string>(),
        };
        if (filters.Any(x => x is "LZW" or "LZWDecode"))
        {
            Report(PdfProblemKind.ForbiddenFilter, $"{_location} has an inline image compressed with LZW.");
        }

        if ((entries.GetValueOrDefault("I") ?? entries.GetValueOrDefault("Interpolate")) is BooleanToken { Data: true })
        {
            Report(PdfProblemKind.ForbiddenXObject, $"{_location} has an inline image with interpolation switched on.");
        }
    }

    /// <summary>Checks every object of the file, also those no page refers to: validators check them too.</summary>
    private void CheckAllObjects()
    {
        _location = "the document";
        var references = _objects.Document.Structure.CrossReferenceTable.ObjectOffsets.Keys.OrderBy(x => x.ObjectNumber).ToList();
        foreach (var reference in references)
        {
            var token = _objects.Get(reference);
            Visit(token, reference, 0);
        }
    }

    private void Visit(IToken? token, IndirectReference owner, int depth)
    {
        if (depth > MaxDepth)
        {
            return;
        }

        switch (token)
        {
            case StreamToken stream:
                CheckStream(stream.StreamDictionary, owner);
                Visit(stream.StreamDictionary, owner, depth + 1);
                break;
            case DictionaryToken dictionary:
                CheckDictionary(dictionary, owner);
                foreach (var value in dictionary.Data.Values)
                {
                    if (value is DictionaryToken or ArrayToken)
                    {
                        Visit(value, owner, depth + 1);
                    }
                }

                break;
            case ArrayToken array:
                foreach (var value in array.Data)
                {
                    if (value is DictionaryToken or ArrayToken)
                    {
                        Visit(value, owner, depth + 1);
                    }
                }

                break;
        }
    }

    private void CheckStream(DictionaryToken dictionary, IndirectReference owner)
    {
        var filters = _objects.Resolve(dictionary.Data.GetValueOrDefault("Filter")) switch
        {
            NameToken filter => [filter.Data],
            ArrayToken array => array.Data.Select(x => (_objects.Resolve(x) as NameToken)?.Data).OfType<string>().ToList(),
            _ => new List<string>(),
        };
        if (filters.Any(x => x is "LZWDecode" or "LZW"))
        {
            Report(PdfProblemKind.ForbiddenFilter, $"The stream {Describe(owner)} is compressed with LZW.");
        }

        if (dictionary.Data.ContainsKey("F") || dictionary.Data.ContainsKey("FFilter") || dictionary.Data.ContainsKey("FDecodeParms"))
        {
            Report(PdfProblemKind.ForbiddenFilter, $"The stream {Describe(owner)} refers to an external file.");
        }

        var subtype = _objects.Name(dictionary, "Subtype");
        if (subtype == "Image")
        {
            if (_objects.Resolve(dictionary.Data.GetValueOrDefault("Interpolate")) is BooleanToken { Data: true })
            {
                Report(PdfProblemKind.ForbiddenXObject, $"The image {Describe(owner)} has interpolation switched on.");
            }

            if (dictionary.Data.ContainsKey("Alternates") || dictionary.Data.ContainsKey("OPI"))
            {
                Report(PdfProblemKind.ForbiddenXObject, $"The image {Describe(owner)} has alternate images or OPI information.");
            }
        }
        else if (subtype == "PS")
        {
            Report(PdfProblemKind.ForbiddenXObject, $"The XObject {Describe(owner)} is a PostScript XObject.");
        }
        else if (subtype == "Form")
        {
            if (_objects.Name(dictionary, "Subtype2") == "PS" || dictionary.Data.ContainsKey("PS"))
            {
                Report(PdfProblemKind.ForbiddenXObject, $"The form {Describe(owner)} carries PostScript.");
            }

            if (dictionary.Data.ContainsKey("Ref") || dictionary.Data.ContainsKey("OPI"))
            {
                Report(PdfProblemKind.ForbiddenXObject, $"The form {Describe(owner)} is a reference XObject or has OPI information.");
            }
        }
    }

    private void CheckDictionary(DictionaryToken dictionary, IndirectReference owner)
    {
        var action = _objects.Name(dictionary, "S");
        if (action is not null)
        {
            // Structure elements also have /S, but always a parent (/P); actions never do.
            var isAction = _objects.Name(dictionary, "Type") == "Action" || !dictionary.Data.ContainsKey("P");
            if (isAction && s_forbiddenActions.Contains(action))
            {
                Report(PdfProblemKind.ForbiddenAction, $"The object {Describe(owner)} is a {action} action.");
            }
            else if (isAction && action == "Named" && _objects.Name(dictionary, "N") is { } named && !s_allowedNamedActions.Contains(named))
            {
                Report(PdfProblemKind.ForbiddenAction, $"The object {Describe(owner)} is the named action {named}.");
            }
        }

        if (dictionary.Data.ContainsKey("FT") && dictionary.Data.ContainsKey("AA"))
        {
            Report(PdfProblemKind.ForbiddenAction, $"The form field {Describe(owner)} has additional actions (/AA).");
        }
    }

    private static string Describe(IndirectReference reference) => $"{reference.ObjectNumber} {reference.Generation} R";
}
