using Rechnungswerk.Cii;

namespace Rechnungswerk.Tests;

/// <summary>
/// Writes every generated sample to the folder named by <c>RECHNUNGSWERK_EXPORT_DIR</c>, so that
/// <c>eng/mustang-validate.sh</c> can check them with an external validator. Skipped when the variable is not set.
/// </summary>
public sealed class SampleExportTests
{
    public const string Variable = "RECHNUNGSWERK_EXPORT_DIR";

    [Fact]
    public void Export_generated_samples()
    {
        var folder = Environment.GetEnvironmentVariable(Variable);
        Assert.SkipWhen(string.IsNullOrEmpty(folder), $"{Variable} is not set.");

        Directory.CreateDirectory(folder!);
        foreach (var (name, create) in TestInvoices.Generated)
        {
            File.WriteAllBytes(Path.Combine(folder!, $"{name}.xml"), CiiWriter.ToBytes(create()));
        }

        File.Copy(TestInvoices.FixturePath("full-en16931.xml"), Path.Combine(folder!, "fixture-full-en16931.xml"), overwrite: true);
    }
}
