"""The packed hybrid gate must reject incomplete runs, wrong releases and unexpected diagnostics."""
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from hybrid_pages import RENDERED, check_page, supplied_text
from qualify_hybrids import CURRENT, DOCUMENTS, PREVIOUS, ROOT, ROUNDING, check_mustang, compare_outputs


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

    def test_page_checks_more_than_totals(self):
        xml = ROOT / "tests/oracle/corpora/cii-facturx-1.10-pricing/price-decrease.xml"
        (self.root / xml.name).write_bytes(xml.read_bytes())
        text = supplied_text(xml.stem, xml)
        for price in ("120.56780", "20.56780", "-100.00", "AAL", "AAK"):
            self.assertIn(price, text)
            with self.subTest(price=price), patch("subprocess.check_output", return_value=text.replace(price, "0")), \
                    self.assertRaisesRegex(ValueError, "expected"):
                check_page(xml.with_suffix(".pdf"), self.root, self.root)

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
