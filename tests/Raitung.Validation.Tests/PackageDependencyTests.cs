namespace Raitung.Validation.Tests;

/// <summary>
/// XML validation has no PDF dependencies. PDF validation lives in Raitung.Validation.Pdf.
/// </summary>
public sealed class PackageDependencyTests
{
    [Fact]
    public void The_validation_assembly_has_no_pdf_dependencies()
    {
        var references = typeof(InvoiceValidator).Assembly.GetReferencedAssemblies().Select(name => name.Name).ToList();

        Assert.Contains("Raitung", references);
        Assert.DoesNotContain("Raitung.Pdf", references);
        Assert.DoesNotContain("Blattkern", references);
        Assert.DoesNotContain(references, name => name is not null && name.StartsWith("UglyToad.PdfPig", StringComparison.Ordinal));
    }
}
