using System.Text;
using System.Xml.Linq;
using Raitung;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.Documents;
using Raitung.Ubl;
using Raitung.Validation;
using static ReaderCases;

internal static class ConversionCases
{
    internal static void Verify(InvoiceDocument opened, InvoiceDocument streamed, byte[] original, Invoice? expected)
    {
        var a = opened.AssessConversion();
        var b = streamed.AssessConversion();
        Check(a.Import?.Invoice == expected && b.Import?.Invoice == expected, "Conversion source model");
        Check(a.Status == b.Status && a.Failure == b.Failure && a.HasChanges == b.HasChanges
            && a.TargetSyntax == b.TargetSyntax && a.TargetSpecificationIdentifier == b.TargetSpecificationIdentifier
            && a.Groups == b.Groups && a.PrecisionFindings == b.PrecisionFindings && a.Differences == b.Differences
            && a.TargetXml.Span.SequenceEqual(b.TargetXml.Span), "Conversion must be repeatable");
        Check(a.Source.Xml.Span.SequenceEqual(original) && b.Source.Xml.Span.SequenceEqual(original), "Conversion changed the original XML");
        Check(a.TargetXml.IsEmpty == (a.Status == ConversionStatus.Blocked), "Missing or unexpected conversion output");
        if (expected is null)
        {
            Check(a.Failure == ConversionFailure.SourceRead, "Conversion after a model rejection");
        }
        else if (a.ReadBack is { } result)
        {
            Check(a.Differences == InvoiceComparer.Compare(expected, result), "Conversion comparison");
        }
    }

    internal static void VerifyExamples(string root, InvoiceValidator validator)
    {
        var simple = CiiReader.Read(File.ReadAllBytes(Path.Combine(root, "tests/oracle/corpora/cii-generated/simple.xml")));
        foreach (var type in new[] { "380", "381" })
        {
            var model = simple with { TypeCode = type };
            var cii = CiiWriter.ToBytes(model);
            var ubl = UblWriter.ToBytes(model);
            var forward = InvoiceReader.Open(cii).AssessConversion();
            var reverse = InvoiceReader.Open(ubl).AssessConversion(targetRelease: FacturXRelease.V110);
            Check(forward.Status == ConversionStatus.NoChangesWithinScope && forward.TargetXml.Span.SequenceEqual(ubl)
                && reverse.Status == ConversionStatus.NoChangesWithinScope
                && reverse.TargetXml.Span.SequenceEqual(CiiWriter.ToBytes(model, FacturXRelease.V110)), "Lossless conversion");

            var project = model with { Project = new ProjectReference { Id = "P", Name = "Office" } };
            var changed = InvoiceReader.Open(CiiWriter.ToBytes(project)).AssessConversion();
            var group = changed.Groups.Single();
            Check(changed.Status == ConversionStatus.ChangesDetected && group.Field?.Path == "Project.Name"
                && group.Predictions.Single().Effect == ExportEffect.Normalized
                && group.Observations.Single().Kind == InvoiceDifferenceKind.Changed
                && validator.Validate(changed.TargetXml.ToArray()).IsValid, "Valid UBL with a changed project name");

            var dated = XElement.Load(new MemoryStream(ubl));
            dated.Element(XName.Get("IssueDate", UblNamespaces.Cbc))!.Value += "Z";
            var imported = InvoiceReader.Open(Encoding.UTF8.GetBytes(dated.ToString())).AssessConversion();
            Check(imported.Status == ConversionStatus.ChangesDetected && imported.Groups.Single().Imports.Single().Field?.Term == "BT-2"
                && imported.Differences.Count == 0 && validator.Validate(imported.TargetXml.ToArray()).IsValid, "Loss during UBL import");
        }

        var line = simple.Lines[0];
        var repeated = simple with { Lines = [line, line] };
        var incomplete = InvoiceReader.Open(CiiWriter.ToBytes(repeated)).AssessConversion();
        Check(incomplete.Status == ConversionStatus.Incomplete && incomplete.Differences.Count == 4
            && incomplete.Differences.All(d => d.Kind == InvoiceDifferenceKind.Ambiguous), "Unmatched occurrences");

        var discount = simple with { Lines = [line with { Price = line.Price with { PriceDiscount = 1m } }] };
        var blocked = InvoiceReader.Open(UblWriter.ToBytes(discount)).AssessConversion();
        Check(blocked.Status == ConversionStatus.Blocked && blocked.Export!.HasWriteBlocker && blocked.TargetXml.IsEmpty,
            "Unsupported discount without a gross price");

        var prepaid = InvoiceCalculator.Calculate(simple with { Totals = simple.Totals with { PrepaidAmount = 10.000m } });
        var precision = InvoiceReader.Open(CiiWriter.ToBytes(prepaid)).AssessConversion();
        Check(precision.Status == ConversionStatus.NoChangesWithinScope && precision.PrecisionFindings.Single().Field.Term == "BT-113"
            && precision.PrecisionFindings[0].EmittedDecimalPlaces == 3, "Amount precision must remain separate");
    }
}
