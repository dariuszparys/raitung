using Raitung.Pdf.Internal;

namespace Raitung.Pdf.Tests;

/// <summary>Exercise the selection rules without a PDF reader or writer.</summary>
public sealed class InvoiceSelectionTests
{
    private const string FacturX = "factur-x.xml";
    private const string Zugferd = "ZUGFeRD-invoice.xml";
    private static readonly byte[] s_first = "<first/>"u8.ToArray();
    private static readonly byte[] s_second = "<second/>"u8.ToArray();

    [Fact]
    public void Association_then_the_matching_tree_position_break_ties_between_specifications()
    {
        var later = new InvoiceAttachment(() => s_second)
        {
            NameTreeKeys = [("a", 0), (FacturX, 3)], FileName = "invoice.xml", IsAssociatedFile = true,
        };
        var unassociated = new InvoiceAttachment(() => s_second) { NameTreeKeys = [("b", 1)], FileName = "Factur-X.xml" };
        var earlier = new InvoiceAttachment(() => s_first)
        {
            NameTreeKeys = [("c", 2)], FileName = "FACTUR-X.XML", IsAssociatedFile = true,
        };
        InvoiceAttachment[] files = [later, unassociated, earlier];

        var result = InvoiceSelection.WithXmp(files, () => null);
        Assert.Null(result.Invoice);
        Assert.Equal(["FACTUR-X.XML", FacturX, "Factur-X.xml"], result.CompetingFileNames.ToArray());
    }

    [Theory]
    [InlineData("FACTUR-X.XML", "Factur-X.xml", "FACTUR-X.XML")]
    [InlineData("notes.xml", "Factur-X.xml", "Factur-X.xml")]
    [InlineData("notes.xml", "xrechnung.xml", "factur-x.xml")]
    public void The_earliest_alias_breaks_ties_in_key_then_Unicode_then_filename_order(
        string firstKey, string unicodeName, string expected)
    {
        var aliases = new InvoiceAttachment(() => s_first)
        {
            NameTreeKeys = [(firstKey, 0), ("FACTUR-X.xml", 2)],
            UnicodeFileName = unicodeName,
            FileName = FacturX,
        };
        var other = new InvoiceAttachment(() => s_second) { NameTreeKeys = [("factur-X.xml", 1)] };
        InvoiceAttachment[] files = [other, aliases];

        var result = InvoiceSelection.WithXmp(files, () => null);
        Assert.Equal([expected, "factur-X.xml"], result.CompetingFileNames.ToArray());
    }

    [Theory]
    [InlineData("xrechnung.xml", "XRechnung.xml")]
    [InlineData("invoice-42.xml", "invoice-42.xml")]
    [InlineData("RÉSUMÉ.xml", "résumé.xml")]
    [InlineData("invoice.xml", " invoice.xml ")]
    public void Xmp_can_select_a_lower_ranked_file_by_any_alias(string declared, string expected)
    {
        var reads = 0;
        var first = new InvoiceAttachment(() => s_first) { FileName = FacturX };
        var second = new InvoiceAttachment(() =>
        {
            reads++;
            return s_second;
        })
        {
            NameTreeKeys = [("XRechnung.xml", 0), ("invoice-42.xml", 1)],
            UnicodeFileName = "résumé.xml",
            FileName = " invoice.xml ",
            IsAssociatedFile = true,
            Relationship = AttachmentRelationship.Data,
        };

        var result = InvoiceSelection.WithXmp([second, first], () => declared);
        Assert.Empty(result.CompetingFileNames);
        Assert.NotNull(result.Invoice);
        Assert.Equal(expected, result.Invoice.FileName);
        Assert.Equal(s_second, result.Invoice.Xml.ToArray());
        Assert.True(result.Invoice.IsAssociatedFile);
        Assert.Equal(AttachmentRelationship.Data, result.Invoice.Relationship);
        Assert.Equal(1, reads);
    }

    [Fact]
    public void Distinct_specifications_with_equal_bytes_are_one_invoice()
    {
        static InvoiceAttachment File(bool associated, bool known) =>
            new(() => s_first.ToArray()) { FileName = FacturX, IsAssociatedFile = associated, IsKnownEmbedded = known };

        foreach (var known in new[] { false, true })
        {
            foreach (var declared in new[] { FacturX, null })
            {
                var result = InvoiceSelection.WithXmp([File(false, known), File(true, known)], () => declared);

                Assert.Empty(result.CompetingFileNames);
                Assert.Equal(s_first, result.Invoice?.Xml.ToArray());
                Assert.True(result.Invoice!.IsAssociatedFile);
            }
        }
    }

    [Fact]
    public void Equal_files_with_the_declared_name_win_over_another_invoice()
    {
        static InvoiceAttachment File(string name, byte[] bytes) => new(() => bytes) { FileName = name, IsKnownEmbedded = true };

        var result = InvoiceSelection.WithXmp([File(FacturX, s_first), File(Zugferd, s_second), File(Zugferd, s_second)], () => Zugferd);

        Assert.Equal(Zugferd, result.Invoice?.FileName);
        Assert.Equal(s_second, result.Invoice?.Xml.ToArray());
    }

    [Fact]
    public void One_different_or_unreadable_file_keeps_the_selection_ambiguous()
    {
        static InvoiceAttachment File(Func<ReadOnlyMemory<byte>?> read) => new(read) { FileName = FacturX, IsKnownEmbedded = true };

        InvoiceAttachment[] others = [File(() => s_second), File(() => throw new InvalidDataException())];
        foreach (var other in others)
        {
            var result = InvoiceSelection.WithXmp([File(() => s_first), File(() => s_first), other], () => FacturX);

            Assert.Null(result.Invoice);
            Assert.Equal([FacturX, FacturX, FacturX], result.CompetingFileNames.ToArray());
        }
    }

    [Fact]
    public void An_invoice_that_no_specification_can_read_reports_the_read_error()
    {
        var failure = new InvalidDataException();
        InvoiceAttachment[] files = [.. Enumerable.Range(0, 2).Select(_ => new InvoiceAttachment(() => throw failure) { FileName = FacturX, IsKnownEmbedded = true })];

        Assert.Same(failure, Assert.Throws<InvalidDataException>(() => InvoiceSelection.WithXmp(files, () => FacturX)));
        Assert.Same(failure, Assert.Throws<InvalidDataException>(() => InvoiceSelection.WithXmp(files, () => null)));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 8)]
    public void Only_a_few_of_many_competing_files_are_decoded(bool known, int expected)
    {
        var reads = 0;
        var files = Enumerable.Range(0, 9).Select(_ => new InvoiceAttachment(() =>
        {
            reads++;
            return s_first;
        })
        { FileName = FacturX, IsKnownEmbedded = known });

        Assert.Equal(9, InvoiceSelection.WithXmp(files, () => null).CompetingFileNames.Count);
        Assert.Equal(expected, reads);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    public void External_references_never_compete_with_the_only_embedded_invoice(int position)
    {
        var files = Enumerable.Range(0, 13).Select(index =>
            new InvoiceAttachment(() => index == position ? s_first : default(ReadOnlyMemory<byte>?)) { FileName = FacturX }).ToArray();

        Assert.Equal(s_first, InvoiceSelection.WithXmp(files, () => null).Invoice?.Xml.ToArray());
        Assert.Equal(s_first, InvoiceSelection.WithXmp(files, () => FacturX).Invoice?.Xml.ToArray());
        var none = InvoiceSelection.WithXmp(files.Where((_, index) => index != position), () => null);
        Assert.Null(none.Invoice);
        Assert.Empty(none.CompetingFileNames);
    }

    [Fact]
    public void Xmp_and_unrecognized_payloads_are_skipped_for_fewer_than_two_candidates()
    {
        var other = new InvoiceAttachment(() => throw new InvalidOperationException()) { FileName = "notes.xml" };
        var invoice = new InvoiceAttachment(() => ReadOnlyMemory<byte>.Empty)
        {
            NameTreeKeys = [(Zugferd, 0), (FacturX, 1)], UnicodeFileName = FacturX, FileName = FacturX,
        };

        var empty = InvoiceSelection.WithXmp([other], () => throw new InvalidOperationException());
        Assert.Null(empty.Invoice);
        Assert.Empty(empty.CompetingFileNames);
        var result = InvoiceSelection.WithXmp([other, invoice], () => throw new InvalidOperationException());
        Assert.NotNull(result.Invoice);
        Assert.Equal(FacturX, result.Invoice.FileName);
        Assert.True(result.Invoice.Xml.IsEmpty);
        Assert.Null(result.Invoice.Relationship);
        Assert.False(result.Invoice.IsAssociatedFile);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(FacturX)]
    [InlineData(Zugferd)]
    public void A_preferred_external_reference_is_skipped(string? declared)
    {
        var external = new InvoiceAttachment(() => null) { FileName = FacturX };
        var invoice = new InvoiceAttachment(() => s_second) { FileName = Zugferd };

        var result = InvoiceSelection.WithXmp([external, invoice], () => declared);
        Assert.Empty(result.CompetingFileNames);
        Assert.Equal(s_second, result.Invoice?.Xml.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_read_error_is_final_and_an_unselected_payload_can_stay_unread(bool knownEmbedded)
    {
        var failure = new InvalidDataException();
        var broken = new InvoiceAttachment(() => throw failure) { FileName = FacturX, IsKnownEmbedded = knownEmbedded };
        var other = new InvoiceAttachment(() => s_second) { FileName = Zugferd, IsKnownEmbedded = knownEmbedded };
        InvoiceAttachment[] files = [broken, other];

        Assert.Same(failure, Assert.Throws<InvalidDataException>(() => InvoiceSelection.WithXmp(files, () => FacturX)));
        Assert.Equal(s_second, InvoiceSelection.WithXmp(files, () => Zugferd).Invoice?.Xml.ToArray());

        if (knownEmbedded)
        {
            var result = InvoiceSelection.WithXmp(files, () => null);
            Assert.Equal([FacturX, Zugferd], result.CompetingFileNames.ToArray());
        }
        else
        {
            Assert.Same(failure, Assert.Throws<InvalidDataException>(() => InvoiceSelection.WithXmp(files, () => null)));
        }
    }

    [Fact]
    public void A_confirmed_stream_cannot_turn_into_an_external_file_during_selection()
    {
        var missing = new InvoiceAttachment(() => null) { FileName = Zugferd, IsKnownEmbedded = true };
        var other = new InvoiceAttachment(() => throw new InvalidOperationException()) { FileName = FacturX };
        var failure = Assert.Throws<HybridPdfException>(() => InvoiceSelection.WithXmp([missing, other], () => Zugferd));
        Assert.Equal(PdfProblemKind.Unreadable, Assert.Single(failure.Problems).Kind);
    }

    [Fact]
    public void The_decoded_attachment_limit_applies_even_when_the_reader_supplies_more_bytes()
    {
        var bytes = new byte[PdfStreamInput.MaximumAttachmentBytes + 1];
        var atLimit = new InvoiceAttachment(() => bytes.AsMemory(0, bytes.Length - 1)) { FileName = FacturX };
        var overLimit = new InvoiceAttachment(() => bytes) { FileName = Zugferd };
        Assert.Equal(PdfStreamInput.MaximumAttachmentBytes, InvoiceSelection.WithXmp([atLimit], () => null).Invoice?.Xml.Length);
        var error = Assert.Throws<HybridPdfException>(() => InvoiceSelection.WithXmp([atLimit, overLimit], () => Zugferd));
        Assert.Equal(PdfProblemKind.Unreadable, Assert.Single(error.Problems).Kind);
    }
}
