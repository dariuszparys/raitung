namespace Raitung.Validation.Tests;

/// <summary>
/// Raitung.Validation must not depend on the PDF package or PdfPig, so that it can be released as stable while
/// PdfPig is a prerelease. PDF validation lives in Raitung.Validation.Pdf.
/// </summary>
public sealed class PackageDependencyTests
{
    [Fact]
    public void The_validation_assembly_references_neither_the_pdf_package_nor_PdfPig()
    {
        var references = typeof(InvoiceValidator).Assembly.GetReferencedAssemblies().Select(name => name.Name).ToList();

        Assert.Contains("Raitung", references);
        Assert.DoesNotContain("Raitung.Pdf", references);
        Assert.DoesNotContain(references, name => name is not null && name.StartsWith("UglyToad.PdfPig", StringComparison.Ordinal));
    }
}
