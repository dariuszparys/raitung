using System.Text;
using System.Xml.Linq;
using SchematronSpike;
using SchematronSpike.Schematron;
using SchematronSpike.XPath;

Console.OutputEncoding = Encoding.UTF8;
if (args.Length == 0)
{
    Console.Error.WriteLine("""
        Usage:
          schematron-spike xpath <cases.txt> <context.xml> [rules.sch]  evaluate expressions (same format as the Saxon oracle);
                                                                        with a rule file its functions and global variables are visible
          schematron-spike inventory <rules.sch> …                      compile all expressions, list the gaps
          schematron-spike validate <rules.sch> <invoice.xml> …         run the rules, findings as TSV
          schematron-spike compare <set> <directory-with-xml>           compare the spike with the oracle output in out/<set>/ (run from spike/schematron)
        """);
    return 2;
}

switch (args[0])
{
    case "xpath":
        return Commands.XPathCases(args[1], args[2], args.Length > 3 ? args[3] : null);
    case "inventory":
        return Commands.Inventory(args[1..]);
    case "validate":
        return Commands.Validate(args[1], args[2..]);
    case "compare":
        return Comparison.Run(args[1], args[2]);
    default:
        Console.Error.WriteLine($"Unknown command \"{args[0]}\".");
        return 2;
}

namespace SchematronSpike
{
    public static class Commands
    {
        /// <summary>One line per expression: <c>expression ⇥ =&gt; ⇥ result</c>, typed, so that integer/decimal/double can be told apart.</summary>
        public static int XPathCases(string casesFile, string contextFile, string? schemaFile)
        {
            var document = XDocument.Load(contextFile, LoadOptions.PreserveWhitespace);
            var schema = schemaFile is null ? null : Schema.Load(schemaFile);
            var context = schema?.Static ?? new StaticContext();
            foreach (var attribute in document.Root!.Attributes().Where(a => a.IsNamespaceDeclaration && a.Name.Namespace == XNamespace.Xmlns))
            {
                context.Namespaces[attribute.Name.LocalName] = attribute.Value;
            }

            var dynamic = new DynamicContext();
            var globals = schema is null ? null : Runner.BindGlobals(schema, document, dynamic, []);
            foreach (var line in File.ReadLines(casesFile))
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
                {
                    continue;
                }

                string result;
                try
                {
                    var expr = Parser.Parse(line, context);
                    result = Describe(Evaluator.Eval(expr, new Focus(document.Root, 1, 1, globals, dynamic)));
                }
                catch (XPathDynamicException e)
                {
                    result = "ERROR " + e.Code;
                }
                catch (XPathStaticException e)
                {
                    result = "STATIC " + e.Message;
                }

                Console.WriteLine($"{line}\t=>\t{result}");
            }

            return 0;
        }

        public static string Describe(List<object> sequence) =>
            sequence.Count == 0
                ? "()"
                : string.Join(" | ", sequence.Select(item => item switch
                {
                    XElement e => $"element({e.Name.LocalName})={e.Value}",
                    XAttribute a => $"attribute({a.Name.LocalName})={a.Value}",
                    XText t => $"text()={t.Value}",
                    XDocument => "document()",
                    Atomic a => a.ToString(),
                    _ => item.ToString() ?? "",
                }));

        public static int Inventory(string[] files)
        {
            var failed = false;
            foreach (var file in files)
            {
                var schema = Schema.Load(file);
                Console.WriteLine($"{Path.GetFileName(file)}: {schema.Patterns.Count} patterns, {schema.RuleCount} rules, {schema.AssertCount} assert/report, {schema.LetCount} let, {schema.Functions.Count} xsl:function, {schema.Errors.Count} not loadable");
                foreach (var note in schema.Notes)
                {
                    Console.WriteLine("  Note: " + note);
                }

                foreach (var group in schema.Errors.GroupBy(e => e.Message).OrderByDescending(g => g.Count()))
                {
                    Console.WriteLine($"  {group.Count(),4}× {group.Key}");
                    foreach (var error in group.Take(3))
                    {
                        Console.WriteLine("        " + error);
                    }
                }

                failed |= schema.Errors.Count > 0;
            }

            return failed ? 1 : 0;
        }

        public static int Validate(string schemaFile, string[] files)
        {
            var schema = Schema.Load(schemaFile);
            if (schema.Errors.Count > 0)
            {
                Console.Error.WriteLine($"{schema.Errors.Count} expressions not loadable; affected rules appear as \"Unsupported\", never as passed.");
            }

            foreach (var file in files)
            {
                var findings = Runner.Run(schema, XDocument.Load(file, LoadOptions.PreserveWhitespace));
                foreach (var finding in findings)
                {
                    Console.WriteLine($"{Path.GetFileName(file)}\t{finding.Kind}\t{finding.Id}\t{finding.Flag ?? "-"}\t{finding.Location}\t{(finding.Kind is FindingKind.DynamicError or FindingKind.Unsupported ? finding.Detail : "")}");
                }

                if (findings.Count == 0)
                {
                    Console.WriteLine($"{Path.GetFileName(file)}\tOK");
                }
            }

            return 0;
        }
    }
}
