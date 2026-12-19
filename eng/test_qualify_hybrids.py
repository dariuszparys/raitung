"""The packed hybrid gate must reject incomplete runs, wrong releases and unexpected diagnostics."""
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from hybrid_pages import RENDERED, check_page, supplied_text, words
from qualify_hybrids import CURRENT, DOCUMENTS, PREVIOUS, ROOT, ROUNDING, check_mustang, compare_outputs, detach_invoice


class HybridTests(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.root = Path(work.name)

    def test_exact_matrix_and_identical_nonempty_files(self):
        self.assertEqual(len(DOCUMENTS), 16)
        self.assertEqual(set(CURRENT) & set(PREVIOUS), set(RENDERED))
        self.assertEqual((len(CURRENT), len(PREVIOUS)), (11, 7))
        jit, native = self.root / "jit", self.root / "native"
        for directory in (jit, native):
            directory.mkdir()
            for name in DOCUMENTS:
                for suffix in (".pdf", ".xml") if name in RENDERED else (".pdf", ".xml", ".carrier.pdf"):
                    (directory / (name + suffix)).write_bytes(b"same")
        self.assertEqual(len(compare_outputs(jit, native).splitlines()), 46)
        for replacement in (b"other", b""):
            (native / "price-rounding.xml").write_bytes(replacement)
            with self.assertRaisesRegex(ValueError, "price-rounding.xml"):
                compare_outputs(jit, native)
        for directory in (jit, native):
            (directory / "price-decrease.pdf").unlink()
        with self.assertRaisesRegex(ValueError, "price-decrease.pdf"):
            compare_outputs(jit, native)

    def test_poppler_uses_the_unique_exact_filename_and_its_number(self):
        pdf, xml = self.root / "en16931.pdf", self.root / "invoice.xml"
        for index, files in ((2, ["activity.xml", "factur-x.xml"]), (1, ["factur-x.xml", "activity.xml"])):
            listing = f"2 embedded files\n1: {files[0]}\n2: {files[1]}\n"
            with patch("subprocess.check_output", return_value=listing), patch("subprocess.run") as save:
                detach_invoice(pdf, xml)
                save.assert_called_once_with(["pdfdetach", "-save", str(index), "-o", xml, pdf], check=True)
        for mutation in ("", listing.replace("factur-x", "Factur-X"), listing.replace("2:", "1:"),
                         listing.replace("activity", "factur-x"), listing + "3: unexpected.xml\n"):
            with self.subTest(listing=mutation), patch("subprocess.check_output", return_value=mutation), \
                    self.assertRaisesRegex(ValueError, "unexpected attachments"):
                detach_invoice(pdf, xml)

    def test_page_checks_more_than_totals(self):
        xml = ROOT / "tests/oracle/corpora/cii-facturx-1.10-pricing/price-decrease.xml"
        text = supplied_text(xml.stem, xml)
        for price in ("120.56780", "20.56780", "-100.00", "AAL", "AAK"):
            self.assertIn(price, text)
            with self.subTest(price=price), patch("subprocess.check_output", return_value=text.replace(price, "0")), \
                    self.assertRaisesRegex(ValueError, "expected"):
                check_page(xml.with_suffix(".pdf"), xml, self.root)

    def test_detached_prices_must_still_match_when_the_applied_delta_and_totals_are_unchanged(self):
        source = ROOT / "tests/oracle/corpora/cii-facturx-1.10-pricing/price-decrease.xml"
        visible = supplied_text(source.stem, source)
        for kind in ("Gross", "Net"):
            for label in ("Applied -100.00", "Old (AAL) 120.56780", "New (AAK) 20.56780"):
                self.assertIn(f"{kind} price per 2 hours {label}", words(visible))
        self.assertIn("Effective net price per 2 hours -100.00", words(visible))
        detached = self.root / source.name
        detached.write_bytes(source.read_bytes().replace(b"20.56780", b"20.56781"))
        with patch("subprocess.check_output", return_value=visible), self.assertRaisesRegex(ValueError, "expected"):
            check_page(detached.with_suffix(".pdf"), detached, self.root)

    def test_adjustment_scope_sign_codes_and_inclusive_amounts(self):
        source = ROOT / "tests/oracle/corpora/cii-facturx-1.10-pricing/price-adjustments.xml"
        visible = supplied_text(source.stem, source)
        for phrase in ("Price Discount (95) 10% of 100.00 -10.00 / -11.90", "Price Packing (PC) +1.00 / +1.19",
                       "Price Energy fee (AAE) +1.00 / +1.19", "Line Duty - Energy fee (AAE) +2.00 / +2.38",
                       "Line total 492.00 / 585.48", "Invoice Discount (95) -2.00 / -2.38", "Dispatch +3.00 / +3.57"):
            self.assertIn(phrase, words(visible))
        detached = self.root / source.name
        for field, new in ((b"false", b"true"), (b"98.40", b"98.41"), (b"585.48", b"585.49"),
                           (b"119.00", b"119.01"), (b"2</ram:BasisQuantity>", b"3</ram:BasisQuantity>")):
            detached.write_bytes(source.read_bytes().replace(field, new, 1))
            with self.subTest(field=field), patch("subprocess.check_output", return_value=visible), \
                    self.assertRaisesRegex(ValueError, "expected"):
                check_page(detached.with_suffix(".pdf"), detached, self.root)

    def test_renderer_rejects_missing_or_extra_pages_even_with_a_previous_raster(self):
        name = "rendered-invoice-de"
        (self.root / (name + "-1.pbm")).touch()

        def extra_page(command, **kwargs):
            for i in (1, 2):
                Path(f"{command[-1]}-{i}.pbm").touch()

        for action in (None, extra_page):
            with patch("subprocess.check_output", return_value=" ".join(RENDERED[name])), \
                    patch("subprocess.run", side_effect=action), self.assertRaisesRegex(ValueError, "exactly one"):
                check_page(self.root / (name + ".pdf"), self.root / "invoice.xml", self.root)

    def verify(self, name="basic.pdf", *, change=None, warning="", error="", failed=0):
        valid = '<summary status="valid"/>'
        status = '<summary status="invalid"/>' if failed else valid
        pdf = f'<pdf>{valid}</pdf>' if name.endswith(".pdf") else ""
        report = (f'<validation filename="{name}">{pdf}<xml><info><version>2</version><profile>test</profile>'
                  f'<validator version="2.27.0"/><rules><fired>72</fired><failed>{failed}</failed></rules></info>'
                  f'<messages>{warning}{error}</messages>{status}</xml>{status}</validation>')
        path = self.root / "report.xml"
        path.write_text(report.replace(*change) if change else report, encoding="utf-8")
        check_mustang(path, Path(name), "2.27.0", "test")

    def test_positive_requires_the_correct_validator_profile_and_all_components(self):
        self.verify()
        for change in (("2.27.0", "2.26.0"), ("test", "another"), ("basic.pdf", "other.pdf"),
                       ('<pdf><summary status="valid"/>', '<pdf><summary status="invalid"/>'),
                       ("<fired>72", "<fired>0"), ("<failed>0", "<failed>1"),
                       ("</info>", "</info><exception>aborted</exception>")):
            with self.subTest(change=change), self.assertRaises(ValueError):
                self.verify(change=change)

    def test_negative_requires_the_exact_rule_and_a_valid_pdf(self):
        error = '<error type="4">[BR-FXEXT-14] more than one net price</error>'
        self.verify("duplicate.pdf", failed=1, error=error)
        for change in (("14]", "140]"), (error, ""), (error, error + error),
                       (error, error.replace("error", "exception")), ('type="4"', 'type="1"'),
                       ('<pdf><summary status="valid"/>', '<pdf><summary status="invalid"/>')):
            with self.subTest(change=change), self.assertRaises(ValueError):
                self.verify("duplicate.pdf", failed=1, error=error, change=change)

    def test_rounding_warning_is_required_exactly_once_and_only_on_its_fixture(self):
        warning = f'<warning type="10">{ROUNDING}</warning>'
        for name in ("price-rounding.pdf", "price-rounding.xml"):
            self.verify(name, warning=warning)
            for changed in ("", warning * 2, warning.replace("10", "9"), warning.replace("9.98", "9.97")):
                with self.subTest(name=name, text=changed), self.assertRaises(ValueError):
                    self.verify(name, warning=changed)
        with self.assertRaises(ValueError):
            self.verify("basic.pdf", warning=warning)
        with self.assertRaises(ValueError):
            self.verify("price-rounding.pdf", change=("<pdf>", "<pdf>" + warning))
