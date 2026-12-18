"""Corpus selection for the oracle refresh, without starting Docker."""
import contextlib
import io
import unittest

from oracle import refresh


class OracleRefreshTests(unittest.TestCase):
    def test_no_mustang_skips_only_corpora_requiring_verdicts_by_default(self):
        _, default = refresh.parse_args([])
        required = {"cii-facturx-1.10", "cii-facturx-1.10-receipt", "cii-facturx-1.10-pricing"}
        available = {c.name for c in default}
        self.assertTrue(required <= available)
        self.assertIn("cii-generated-facturx-1.10", available)

        with contextlib.redirect_stderr(io.StringIO()) as notice:
            _, selected = refresh.parse_args(["--no-mustang"])

        self.assertEqual(available - required, {c.name for c in selected})
        self.assertIn("cii-facturx-1.10, cii-facturx-1.10-receipt, cii-facturx-1.10-pricing", notice.getvalue())

    def test_no_mustang_rejects_an_explicit_request_for_required_verdicts(self):
        with contextlib.redirect_stderr(io.StringIO()) as error, self.assertRaises(SystemExit) as refused:
            refresh.parse_args(["--no-mustang", "cii-generated", "cii-facturx-1.10-receipt"])

        self.assertEqual(2, refused.exception.code)
        self.assertIn("cii-facturx-1.10-receipt", error.getvalue())
        self.assertIn("--no-mustang", error.getvalue())
