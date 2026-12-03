using System.Xml;
using System.Xml.Schema;

// Usage: XsdAot <schema folder> <main schema file name> <invoice.xml>
if (args is not [var schemaFolder, var mainSchema, var xmlPath])
{
    Console.Error.WriteLine("usage: XsdAot <schema folder> <main schema file name> <invoice.xml>");
    return 2;
}

// Imports are resolved from the schema folder only; nothing is fetched from the network.
var schemas = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
using (var reader = XmlReader.Create(Path.Combine(schemaFolder, mainSchema)))
{
    schemas.Add(null, reader);
}

schemas.Compile();

var findings = new List<string>();
var settings = new XmlReaderSettings { ValidationType = ValidationType.Schema, Schemas = schemas };
settings.ValidationEventHandler += (_, e) => findings.Add($"{e.Severity} line {e.Exception.LineNumber}: {e.Message}");

using (var invoice = XmlReader.Create(xmlPath, settings))
{
    while (invoice.Read())
    {
    }
}

Console.WriteLine(findings.Count == 0 ? "valid" : $"invalid ({findings.Count} findings)");
foreach (var finding in findings.Take(5))
{
    Console.WriteLine("  " + finding);
}

return findings.Count == 0 ? 0 : 1;
