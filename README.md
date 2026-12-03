# Rechnungswerk

Rechnungswerk is a working title for a C# library that creates, reads and validates German and
European e-invoices (EN 16931 in the ZUGFeRD / Factur-X hybrid PDF form and as XRechnung XML) on
.NET 10, without native or Java dependencies at run time.

**Status: feasibility spikes.** There is no library code yet. The repository currently holds
throwaway code under `spike/` that answers two questions before any design is fixed:

- `spike/pdf`: can an existing PDF be turned into a valid PDF/A-3 hybrid invoice with a
  permissively licensed, fully managed PDF stack?
- `spike/schematron`: can the official EN 16931 and XRechnung rules run on a small XPath 2.0
  engine written in C#, with the same results as the official validators?

## Requirements

- .NET SDK 10
- Docker, for the external validators (veraPDF, Mustang, KoSIT). They are test tools only.
- [just](https://github.com/casey/just), optional, to run the recipes in `justfile`

## License

MIT. See [LICENSE](LICENSE).
