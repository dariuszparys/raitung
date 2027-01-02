using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

/// <summary>Files live in memory in WebAssembly, so main.mjs fetches the PDFs that Program.cs wrote.</summary>
[SupportedOSPlatform("browser")]
internal static partial class BrowserFiles
{
    [JSExport]
    internal static string[] List(string directory) => [.. Directory.GetFiles(directory).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)];

    [JSExport]
    internal static byte[] Read(string directory, string name) => File.ReadAllBytes(Path.Combine(directory, name));
}
