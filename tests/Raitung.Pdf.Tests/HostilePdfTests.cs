using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Raitung.Cii;
using Raitung.Tests;

namespace Raitung.Pdf.Tests;

/// <summary>
/// Small PDFs that crash, hang or exhaust the memory of another e-invoice library, rebuilt from the public descriptions
/// in https://github.com/zeug-it/zugferd-dotnet/issues (230, 235 to 239 and 243 to 246). Blattkern tests its own
/// operations. These tests cover the pinned version through the calls that receive a supplier's PDF.
/// </summary>
public sealed class HostilePdfTests
{
    // A refusal takes well under a second. A slow CI machine must not reach the limit, a hang must.
    private static readonly TimeSpan s_timeLimit = TimeSpan.FromSeconds(60);
    // Unbounded recursion ends the process on the default stack of a Windows process.
    private const int StackBytes = 1 << 20;
    // Above the cost of page contents that grow to their documented limit, below the 0.9 to 3 GB of a reader without limits.
    private const long AllocationLimit = 512L << 20;
    // Nothing may be decoded behind an invalid zlib header. The bomb itself would stay below the general limit.
    private const long BombAllocationLimit = 16L << 20;
    private const string Catalog = "<< /Type /Catalog /Pages 2 0 R >>";
    private const string Pages = "<< /Type /Pages /Count 1 /Kids [3 0 R] >>";
    private const string Page = "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /Resources << >> >>";
    private const string PageWithContents = "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /Resources << >> /Contents 4 0 R >>";
    private static readonly byte[] s_xml = CiiWriter.ToBytes(TestInvoices.Simple());

    /// <summary>Patterns that every call reaches, with the reader's refusal.</summary>
    public static TheoryData<string, string> DocumentPatterns => new()
    {
        { "nested arrays", "(LimitExceeded): PDF object exceeds the depth or item limit" },
        { "decompression bomb with an invalid zlib header", "(MalformedPdf): Invalid FlateDecode data" },
        { "unterminated hexadecimal string", "(MalformedPdf): Invalid or unterminated hexadecimal string" },
        { "unfinished name", "(MalformedPdf): Expected a dictionary key" },
        { "previous table points to itself", "(MalformedPdf): Cycle in cross-reference sections" },
        { "empty cross-reference records", "(MalformedPdf): Cross-reference stream has an empty record format" },
        { "cross-references into one long comment", "(MalformedPdf): Object offset does not point to an object header" },
        { "object stream of empty arrays", "(LimitExceeded): PDF object exceeds the depth or item limit" },
    };

    /// <summary>Patterns that only the calls that read pages reach.</summary>
    public static TheoryData<string, string> PagePatterns => new()
    {
        { "nested page tree", "(LimitExceeded): Page tree exceeds the operation limit" },
        { "chain of indirect stream lengths", "(MalformedPdf): Invalid indirect stream parameter" },
        { "overlapping streams", "(LimitExceeded): Combined page contents exceed the size limit" },
    };

    [Theory]
    [MemberData(nameof(DocumentPatterns))]
    public void A_hostile_document_is_refused_quickly(string pattern, string refusal)
    {
        AssertHarmlessTwinPasses(pattern);

        var outcomes = RunAll(Pdf(pattern, hostile: true),
            pattern.StartsWith("decompression bomb", StringComparison.Ordinal) ? BombAllocationLimit : AllocationLimit);

        foreach (var operation in new[] { "Extract", "ExtractWithXmp", "CheckConsistency", "CheckConsistencyWithXmp" })
        {
            AssertRefused(outcomes[operation], refusal);
        }

        // Create reports an unusable last cross-reference section as Damaged and gives its own reason.
        if (pattern is "decompression bomb with an invalid zlib header" or "empty cross-reference records")
        {
            Assert.Equal(PdfProblemKind.Damaged, Assert.Single(Assert.IsType<HybridPdfException>(outcomes["Create"]).Problems).Kind);
        }
        else
        {
            AssertRefused(outcomes["Create"], refusal);
        }
    }

    [Theory]
    [MemberData(nameof(PagePatterns))]
    public void Hostile_pages_are_refused_quickly_as_a_carrier(string pattern, string refusal)
    {
        AssertHarmlessTwinPasses(pattern);

        AssertRefused(RunAll(Pdf(pattern, hostile: true))["Create"], refusal);
    }

    [Theory]
    [MemberData(nameof(PagePatterns))]
    public void Hostile_pages_leave_the_invoice_readable(string pattern, string refusal)
    {
        var pdf = Pdf(pattern, hostile: true, withInvoice: true);

        var outcomes = RunAll(pdf);

        Assert.Null(outcomes["Extract"]);
        Assert.Null(outcomes["ExtractWithXmp"]);
        Assert.Equal(s_xml, HybridPdf.Extract(pdf)?.Xml.ToArray());
        Assert.Equal(outcomes["CheckConsistency"]?.Problems, outcomes["CheckConsistencyWithXmp"]?.Problems);
        if (outcomes["CheckConsistency"] is { } error)
        {
            AssertRefused(error, refusal);
            Assert.True(error.IsLimitExceeded);
        }
        else
        {
            // One unreadable page does not fail the call, but its text must not count as checked.
            Assert.Equal(PdfConsistencyNotCheckableReason.PageNotReadable, HybridPdf.CheckConsistency(pdf).NotCheckableReason);
        }
    }

    // The refusal then comes from the pattern and not from a mistake in the file.
    private static void AssertHarmlessTwinPasses(string pattern) =>
        Assert.All(RunAll(Pdf(pattern, hostile: false)), outcome => Assert.Null(outcome.Value));

    private static void AssertRefused(HybridPdfException? error, string refusal)
    {
        var problem = Assert.Single(Assert.IsType<HybridPdfException>(error).Problems);
        Assert.Equal(PdfProblemKind.Unreadable, problem.Kind);
        Assert.Contains(refusal, problem.Message, StringComparison.Ordinal);
        Assert.Equal(refusal.StartsWith("(LimitExceeded)", StringComparison.Ordinal), error.IsLimitExceeded);
    }

    // Runs every call within the stack, time and allocation limits. Only a HybridPdfException is a valid failure.
    private static Dictionary<string, HybridPdfException?> RunAll(byte[] pdf, long allocationLimit = AllocationLimit)
    {
        var outcomes = new Dictionary<string, HybridPdfException?>();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Measure("Extract", () => HybridPdf.Extract(pdf));
                Measure("ExtractWithXmp", () => HybridPdf.ExtractWithXmp(pdf));
                Measure("CheckConsistency", () => HybridPdf.CheckConsistency(pdf));
                Measure("CheckConsistencyWithXmp", () => HybridPdf.CheckConsistencyWithXmp(pdf));
                Measure("Create", () => HybridPdf.Create(pdf, s_xml));
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }, StackBytes)
        { IsBackground = true };
        thread.Start();
        Assert.True(thread.Join(s_timeLimit), "A call did not finish within the time limit.");
        Assert.Null(failure);
        return outcomes;

        void Measure(string name, Action call)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            HybridPdfException? refusal = null;
            try
            {
                call();
            }
            catch (HybridPdfException exception)
            {
                refusal = exception;
            }

            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, allocationLimit);
            outcomes.Add(name, refusal);
        }
    }

    private static byte[] Pdf(string pattern, bool hostile, bool withInvoice = false)
    {
        switch (pattern)
        {
            case "nested arrays":
                var depth = hostile ? 200_000 : 10;
                return Classic([$"<< /Type /Catalog /Pages 2 0 R /Nested {new string('[', depth)}{new string(']', depth)} >>", Pages, Page]);

            case "nested page tree":
                var levels = hostile ? 3_000 : 10;
                return Classic([Catalog, Pages,
                    .. Enumerable.Range(3, levels - 1).Select(n => $"<< /Type /Pages /Parent {n - 1} 0 R /Count 1 /Kids [{n + 1} 0 R] >>"),
                    Page.Replace("/Parent 2 0 R", $"/Parent {levels + 1} 0 R", StringComparison.Ordinal)], withInvoice: withInvoice);

            case "decompression bomb with an invalid zlib header":
                return WithXrefStream([Catalog, Pages, Page], "/Size 5 /W [1 4 0] /Filter /FlateDecode",
                    offsets => hostile ? [0, 0, .. Compress(new byte[300_000_000])[2..]] : Compress(Rows(offsets)));

            case "unterminated hexadecimal string":
                return WithObjectStream(hostile ? "<4142" : "<4142> >>");

            case "unfinished name":
                return WithObjectStream(hostile ? "/Val" : "/Value >>");

            case "chain of indirect stream lengths":
                return Classic([Catalog, Pages, PageWithContents,
                    .. Enumerable.Range(4, hostile ? 6_000 : 1).Select(n => $"<< /Length {n + 1} 0 R >>\nstream\nq Q\nendstream"), "3"], withInvoice: withInvoice);

            case "previous table points to itself":
                var plain = Classic([Catalog, Pages, Page]);
                return hostile ? Classic([Catalog, Pages, Page], $"/Prev {plain.AsSpan().IndexOf("xref\n"u8)}") : plain;

            case "empty cross-reference records":
                return hostile
                    ? WithXrefStream([Catalog, Pages, Page], "/Size 2147483647 /W [0 0 0] /Index [0 2147483647]", _ => [])
                    : WithXrefStream([Catalog, Pages, Page], "/Size 5 /W [1 4 0] /Index [0 5]", offsets => Rows(offsets));

            case "overlapping streams":
                return Classic(OverlappingStreams(hostile ? 10_000 : 1), withInvoice: withInvoice);

            case "cross-references into one long comment":
                // Object 6 and all others after the table point at the comment in object 4.
                var entries = hostile ? 200_000 : 0;
                return WithXrefStream(
                    [$"<< /Type /Catalog /Pages 2 0 R /Names {(hostile ? 6 : 4)} 0 R >>", Pages, Page, $"%{new string('x', 50_000)}\n<< >>"],
                    $"/Size {entries + 6} /W [1 4 0] /Filter /FlateDecode",
                    offsets => Compress(hostile ? Rows([.. offsets, offsets[3] + "4 0 obj\n".Length], entries - 1) : Rows(offsets)));

            case "object stream of empty arrays":
                return WithObjectStream($"[{string.Concat(Enumerable.Repeat("[]", hostile ? 4_000_000 : 10))}] >>");

            default:
                throw new ArgumentOutOfRangeException(nameof(pattern), pattern, "Unknown pattern.");
        }
    }

    // Each stream's /Length reaches the last endstream, so the streams add up to about 2.4 GB in a file of 800 KB.
    private static string[] OverlappingStreams(int count)
    {
        static string Header(int length) => string.Create(CultureInfo.InvariantCulture, $"<< /Length {length:D8} >>\nstream\n");
        const string content = "q Q";
        var objects = new string[count];
        var length = content.Length;
        for (var i = count - 1; i >= 0; i--)
        {
            objects[i] = Header(length) + (i == count - 1 ? content + "\nendstream" : "");
            length += $"\nendobj\n{i + 4} 0 obj\n".Length + Header(0).Length;
        }

        var references = string.Join(' ', Enumerable.Range(4, count).Select(n => $"{n} 0 R"));
        return [Catalog, Pages, PageWithContents.Replace("4 0 R", $"[{references}]", StringComparison.Ordinal), .. objects];
    }

    // The name dictionary, object 6, is compressed in object stream 4. The value follows "<< /Extra ".
    private static byte[] WithObjectStream(string value)
    {
        var member = Compress(Encoding.Latin1.GetBytes($"6 0 << /Extra {value}"));
        return WithXrefStream(
            ["<< /Type /Catalog /Pages 2 0 R /Names 6 0 R >>", Pages, Page,
                $"<< /Type /ObjStm /N 1 /First 4 /Filter /FlateDecode /Length {member.Length} >>\nstream\n{Encoding.Latin1.GetString(member)}\nendstream"],
            "/Size 7 /W [1 4 0]", offsets =>
            {
                var rows = Rows([.. offsets, 4]);
                rows[6 * 5] = 2;
                return rows;
            });
    }

    private static byte[] Classic(string[] objects, string trailerEntries = "", bool withInvoice = false)
    {
        if (withInvoice)
        {
            var file = $"<< /Type /Filespec /F (factur-x.xml) /UF (factur-x.xml) /AFRelationship /Data /EF << /F {objects.Length + 1} 0 R >> >>";
            objects = [$"<< /Type /Catalog /Pages 2 0 R /AF [{file}] >>", .. objects[1..],
                $"<< /Type /EmbeddedFile /Subtype /text#2Fxml /Length {s_xml.Length} >>\nstream\n{Encoding.Latin1.GetString(s_xml)}\nendstream"];
        }

        using var output = new MemoryStream();
        var offsets = WriteObjects(output, objects);
        Write(output, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets[..^1])
        {
            Write(output, $"{offset:D10} 00000 n \n");
        }

        Write(output, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R {trailerEntries} >>\nstartxref\n{offsets[^1]}\n%%EOF\n");
        return output.ToArray();
    }

    // The cross-reference stream is the object after the given ones and has the last offset.
    private static byte[] WithXrefStream(string[] objects, string entries, Func<long[], byte[]> table)
    {
        using var output = new MemoryStream();
        var offsets = WriteObjects(output, objects);
        var rows = table(offsets);
        Write(output, $"{objects.Length + 1} 0 obj\n<< /Type /XRef /Root 1 0 R {entries} /Length {rows.Length} >>\nstream\n");
        output.Write(rows);
        Write(output, $"\nendstream\nendobj\nstartxref\n{offsets[^1]}\n%%EOF\n");
        return output.ToArray();
    }

    // Returns the offset of each object and the offset after the last one.
    private static long[] WriteObjects(MemoryStream output, string[] objects)
    {
        Write(output, $"%PDF-1.7\n%\u00ff\u00ff\u00ff\u00ff\n");
        var offsets = new long[objects.Length + 1];
        for (var i = 0; i < objects.Length; i++)
        {
            offsets[i] = output.Position;
            Write(output, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        offsets[^1] = output.Position;
        return offsets;
    }

    private static void Write(MemoryStream output, FormattableString text) =>
        output.Write(Encoding.Latin1.GetBytes(FormattableString.Invariant(text)));

    // One type byte and four offset bytes per row. The free object zero comes first. The last offset can fill further rows.
    private static byte[] Rows(long[] offsets, int repeatLast = 0)
    {
        var rows = new byte[5 * (1 + offsets.Length + repeatLast)];
        for (var row = 1; row < rows.Length / 5; row++)
        {
            rows[row * 5] = 1;
            BinaryPrimitives.WriteUInt32BigEndian(rows.AsSpan((row * 5) + 1), (uint)offsets[Math.Min(row, offsets.Length) - 1]);
        }

        return rows;
    }

    private static byte[] Compress(byte[] bytes)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(bytes);
        }

        return output.ToArray();
    }
}
