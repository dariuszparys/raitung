using Blattkern;
using Raitung.Pdf.Internal;

namespace Raitung.Pdf.Tests;

/// <summary>Callers can use a later Blattkern patch, which can report values that this version of Raitung does not know.</summary>
public sealed class LaterEngineTests
{
    [Fact]
    public void Every_known_finding_has_a_kind_of_its_own()
    {
        foreach (var kind in Enum.GetValues<PdfA3FindingKind>())
        {
            Assert.Equal(kind.ToString(), PreflightAdapter.KindOf(kind.ToString()).ToString());
        }
    }

    [Theory]
    [InlineData("ForbiddenTransparency")]
    [InlineData("11")]
    [InlineData("999")]
    public void An_unknown_finding_is_a_problem_instead_of_an_error(string finding) =>
        Assert.Equal(PdfProblemKind.Unreadable, PreflightAdapter.KindOf(finding));

    [Fact]
    public void An_unknown_font_status_is_a_problem_instead_of_an_error()
    {
        var problem = PreflightAdapter.FontProblem(new PdfFontEmbeddingResult("Example", 7, 0, 2, (PdfFontEmbeddingStatus)999));
        Assert.Equal(PdfProblemKind.UnsupportedFont, problem.Kind);
        Assert.Equal("Cannot embed 'Example' (object 7 0, page 2): the PDF engine reported 999.", problem.Message);
    }
}
