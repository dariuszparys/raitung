using System.Text;
using Raitung.Cii;
using Raitung.Tests;
using Raitung.Validation.Tests;

namespace Raitung.Ubl.Tests;

/// <summary>
/// The oracle corpora <c>cii-generated</c> and <c>ubl-generated</c> (tests/oracle/corpora) hold every sample as the
/// writers write it today, so that the KoSIT validator can judge them (eng/oracle/refresh.sh). This test keeps them
/// current: it fails when a writer's output changes, and with <c>RAITUNG_UPDATE_CORPORA=1</c> it rewrites them
/// (the oracle expectations then need a refresh in Docker).
/// </summary>
public sealed class GeneratedCorpusTests
{
    private const string UpdateVariable = "RAITUNG_UPDATE_CORPORA";

    private const string Pricing = "cii-facturx-1.10-pricing";

    public static TheoryData<string> Corpora => new("cii-generated", "ubl-generated", Pricing);

    [Theory]
    [MemberData(nameof(Corpora))]
    public void The_committed_corpus_is_what_the_writer_writes(string corpus)
    {
        var directory = Path.Combine(TestInputs.RepositoryRoot, "tests", "oracle", "corpora", corpus);
        var samples = corpus == Pricing ? TestInvoices.Pricing : UblSamples.All;
        var expected = samples.ToDictionary(
            sample => sample.Key + ".xml",
            sample => corpus switch
            {
                "cii-generated" => CiiWriter.ToBytes(sample.Value()),
                Pricing => CiiWriter.ToBytes(sample.Value(), FacturXRelease.V110),
                _ => UblWriter.ToBytes(sample.Value()),
            },
            StringComparer.Ordinal);

        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            Directory.CreateDirectory(directory);
            foreach (var stale in Directory.GetFiles(directory, "*.xml").Where(path => !expected.ContainsKey(Path.GetFileName(path))))
            {
                File.Delete(stale);
            }

            foreach (var (file, xml) in expected)
            {
                File.WriteAllBytes(Path.Combine(directory, file), xml);
            }
        }

        Assert.True(Directory.Exists(directory), $"{directory} is missing; run the tests with {UpdateVariable}=1.");
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), Directory.GetFiles(directory, "*.xml").Select(Path.GetFileName).Order(StringComparer.Ordinal));
        foreach (var (file, xml) in expected)
        {
            var committed = File.ReadAllBytes(Path.Combine(directory, file));
            Assert.True(
                committed.AsSpan().SequenceEqual(xml),
                $"{corpus}/{file} differs from what the writer writes now; run the tests with {UpdateVariable}=1, then refresh the oracle expectations (just oracle-refresh {corpus}).");
        }

        Assert.All(expected.Values, xml => Assert.DoesNotContain("\r", Encoding.UTF8.GetString(xml), StringComparison.Ordinal));
    }
}
