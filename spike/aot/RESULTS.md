# AOT spike results (M0)

As of 2026-12-03. Run it with `./spike/aot/run.sh` after `./spike/pdf/run.sh` (needs .NET SDK 10 and
the Xcode command line tools).

## Question

Is the promise "AOT compatible" consistent with XSD validation in the core package and with PdfPig
in the PDF package?

## Answer

**Yes, for both.** Tested on macOS (arm64) with .NET SDK 10.0.403.

| Subject | `PublishAot` warnings | Behaviour of the native program |
|---|---|---|
| XSD validation with `XmlSchemaSet` (`XsdAot`) | 0 | valid invoice: "valid"; invoice with an unknown element: 1 error with line number |
| PDF spike with the PdfPig nightly (`PdfSpike`) | 0 | output byte-identical to the normal build; extraction finds `factur-x.xml` |

The script downloads the schema files (Factur-X 1.09.2, EN 16931 profile, Apache-2.0) from the
Mustang repository into `.tools/`; they are not checked in.

## Consequence for the plan

XSD validation can stay in the core package. The fallback in the plan, moving it to
`Rechnungswerk.Validation`, is not needed.

## Not checked

- Only one profile and one platform. Linux and Windows were not built.
- The schemas were loaded from files, not from embedded resources.
