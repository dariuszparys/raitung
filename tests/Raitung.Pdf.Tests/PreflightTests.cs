using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;

namespace Raitung.Pdf.Tests;

public sealed class PreflightTests
{
    [Theory]
    [MemberData(nameof(CarrierFactory.AcceptedNames), MemberType = typeof(CarrierFactory))]
    public void Accepted_carriers_pass_the_check(string name)
    {
        var problems = HybridPdf.Check(CarrierFactory.Get(name).Create());

        Assert.Empty(problems);
    }

    [Theory]
    [MemberData(nameof(CarrierFactory.RejectedNames), MemberType = typeof(CarrierFactory))]
    public void Rejected_carriers_are_reported_with_the_expected_problems(string name)
    {
        var carrier = CarrierFactory.Get(name);

        var problems = HybridPdf.Check(carrier.Create());

        Assert.Equal(carrier.Expected.Order(), problems.Select(x => x.Kind).Distinct().Order());
        Assert.All(problems, x => Assert.False(string.IsNullOrWhiteSpace(x.Message)));
    }

    [Theory]
    [MemberData(nameof(CarrierFactory.RejectedNames), MemberType = typeof(CarrierFactory))]
    public void Rejected_carriers_cannot_be_embedded_into(string name)
    {
        var carrier = CarrierFactory.Get(name);

        var exception = Assert.Throws<HybridPdfException>(() => HybridPdf.Create(carrier.Create(), TestInvoices.Simple()));

        Assert.Equal(carrier.Expected.Order(), exception.Problems.Select(x => x.Kind).Distinct().Order());
    }

    [Fact]
    public void An_empty_signature_widget_in_the_field_tree_is_unsigned()
    {
        var carrier = CarrierFactory.SignatureWidget(inFieldTree: true);
        Assert.Empty(HybridPdf.Check(carrier));
        Assert.Empty(HybridPdf.CreateWithReport(carrier, TestInvoices.Simple()).AppliedRepairs);
    }

    [Fact]
    public void A_carrier_that_needs_a_password_is_reported_as_encrypted()
    {
        var carrier = CarrierFactory.Encrypted(userPassword: "secret");

        var exception = Assert.Throws<HybridPdfException>(() => HybridPdf.Create(carrier, TestInvoices.Simple()));

        Assert.Equal(PdfProblemKind.Encrypted, Assert.Single(exception.Problems).Kind);
        Assert.Equal(PdfProblemKind.Encrypted, Assert.Single(HybridPdf.Check(carrier)).Kind);
        Assert.Throws<HybridPdfException>(() => HybridPdf.Extract(carrier));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a pdf")]
    [InlineData("%PDF-1.7\n%garbage without objects")]
    public void Bytes_that_are_not_a_pdf_are_reported_as_unreadable(string text)
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes(text);

        var exception = Assert.Throws<HybridPdfException>(() => HybridPdf.Create(bytes, TestInvoices.Simple()));

        Assert.Equal(PdfProblemKind.Unreadable, Assert.Single(exception.Problems).Kind);
        Assert.Equal(PdfProblemKind.Unreadable, Assert.Single(HybridPdf.Check(bytes)).Kind);
    }
}
