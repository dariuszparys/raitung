# Blattkern 0.7.0 qualification for TrueType aliases

[Issue #71](https://github.com/dariuszparys/raitung/issues/71) needs a way to verify a supplied
font when the carrier uses a family and style instead of a PostScript name. The builds of
`Raitung.Pdf` and `Raitung.Pdf.Rendering` tested here both required Blattkern `[0.7.0]`.
Raitung 1.5.2 remains on `[0.6.4]`.

## Changes for existing callers

- Keep passing the exact carrier name to `HybridPdfOptions.FontResolver`. For example, return
  the Regular face for `Arial` and the Bold face for `Arial,Bold`. The repaired dictionaries
  use `ArialMT` and `Arial-BoldMT`. Reports keep the original names. The engine can share one
  embedded stream when two names resolve to identical programs.
- If you handle `IncompatibleFontMapping`, also handle `FontNameMismatch` and
  `UnsupportedFontEncoding`. The existing mapping problem now covers character and glyph
  mapping failures. Width failures still produce `IncompatibleFontMetrics`. The new problem
  kinds are additive and require a minor release under the [versioning policy](versioning.md).
- `ExtractWithXmp` can report competing direct file specifications without decoding their
  payloads when the stream headers establish that both files are embedded. Selecting a
  corrupt payload still fails. An inconclusive header still requires a payload probe.
- With Blattkern 0.7.0, invalid UTF-16BE in a font's `ToUnicode` map could cause
  `CheckConsistency` to return `NotCheckable` with `PageNotReadable`. Raitung 1.6.0 uses
  [Blattkern 0.8.1 to preserve readable text and identify gaps](blattkern-0.8.1.md).
- The upgrade also includes the [0.6.5 archival checks](https://github.com/dariuszparys/blattkern/releases/tag/v0.6.5).
  Conversion makes inherited resources explicit on pages with content. A retained stream
  without a separate line ending after its declared bytes can prevent an archival update.
  See the [0.7.0 release notes](https://github.com/dariuszparys/blattkern/releases/tag/v0.7.0)
  for additional cross-reference and inline image handling changes.

## Reproduction and safeguards

The synthetic carrier has a blank first page and two indirect, nonsymbolic TrueType fonts
on page two. Each paints one A using WinAnsi code 65. The regular and bold widths are
666.9921875 and 722.16796875 on the PDF's 1000-unit scale. The local comparison used the
Arial fonts installed on macOS. No private receipt or Arial font files are in the repository.

| Input | Blattkern 0.6.4 | Blattkern 0.7.0 |
| --- | --- | --- |
| Exact PostScript names | Both embedded | Both embedded |
| Family and Bold aliases | IncompatibleFontMapping | Both embedded |
| Regular supplied for the Bold alias, with the Regular width | IncompatibleFontMapping | FontNameMismatch |
| Aliases with a custom `/Differences` array | IncompatibleFontMapping | UnsupportedFontEncoding |
| Aliases with widths 693 and 750 | IncompatibleFontMapping | IncompatibleFontMetrics |

The final two rows isolate the two remaining obstacles reported in the receipt.
Blattkern tracks [custom encodings](https://github.com/dariuszparys/blattkern/issues/81)
and [width correction](https://github.com/dariuszparys/blattkern/issues/82) separately.
Removing the remapping can change which characters the codes display. Regenerate a
compatible carrier at the source if possible.

Both `Check` and `CreateWithReport` agreed on each refusal. The alias hybrid preserved the
carrier prefix, the two pages, the visible text `AA` and the exact CII bytes. Two letters
alone are insufficient for a consistency verdict. The alias and exact-name hybrids passed
veraPDF 1.30.4 and Mustang 2.26.0, including its separate PDF and XML verdicts. Poppler 26.07
rendered identical pixels at 144 dpi with the supplied faces available to the original.

## Repeatable checks

The [font tests](../tests/Raitung.Pdf.Tests/FontEmbeddingTests.cs) use Lato Regular and Bold
with advances of 677 and 694.5. The existing QuestPDF test package supplies the Bold face.
The [rendering check](../eng/check_font_embedding.py) verifies the original font substitutions
and compares both pages with the embedded hybrid. The gate includes the alias hybrid.

On macOS arm64 with .NET SDK 10.0.403, packed consumers resolved the two exact engine versions
in separate caches. The four renderer outputs were byte-identical across versions, JIT and
Native AOT. The CII, extracted words, positions and 144 dpi pixels matched on all eight pages.

For all 104 [public hybrids](../tests/Raitung.Pdf.Tests/Expected/hybrid-samples.tsv), both
extraction paths retained the selected filenames, relationships, association flags and XML
hashes. The consistency counts changed from 98 consistent, 3 inconsistent and 3 not checkable
to 91, 3 and 10 respectively. The seven affected files all contain isolated high surrogates
in the Symbola map. The [synthetic regression](../tests/Raitung.Pdf.Tests/ConsistencyTests.cs)
checks that the invoice XML remains extractable in this case.

Run the [upgrade checks](versioning.md#pdf-engine-upgrades) with test inputs available.
Save the baseline renderer output in a separate directory before changing the pin.

```bash
just build
just test
just pack
just publish-sample
python3 -I eng/qualify_renderer.py artifacts/packages artifacts/rendered-candidate \
  --compare-with artifacts/rendered-baseline --aot
just conformance
```
