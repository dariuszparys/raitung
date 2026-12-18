namespace Raitung.Documents.Tests;

/// <summary>Checks the output of the quick start with the invoice linked from the README.</summary>
public sealed class ReadmeExampleTests
{
    [Fact]
    public async Task The_sample_invoice_prints_its_format_and_number()
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "cii", "full.xml"));
        var document = await InvoiceReader.OpenAsync(input, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("Xml / Cii", $"{document.Container} / {document.Syntax}");
        Assert.Equal("RE-2026-0042", document.ReadInvoice().Number);
    }
}
