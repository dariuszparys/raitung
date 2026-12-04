"""Regression cases for incomplete validator runs."""
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


class ConformanceSummaryTests(unittest.TestCase):
    def test_invoice_probe_requires_both_reports_and_a_mustang_rejection(self):
        cases = [
            ('true', '<summary status="invalid"/>', 0),
            ('true', None, 1),
            ('true', '<xml><summary status="invalid"/></xml>', 1),
            ('true', '<summary status="error"/>', 1),
            ('false', '<summary status="valid"/>', 1),
            (None, '<summary status="invalid"/>', 1),
        ]
        for compliant, summary, expected in cases:
            with self.subTest(compliant=compliant, summary=summary), tempfile.TemporaryDirectory() as folder:
                root = Path(folder)
                manifest = root / 'manifest.tsv'
                manifest.write_text('probe.pdf\tinvalid\t\n')
                report = root / 'verapdf.xml'
                verdict = f'<validationReport jobEndStatus="normal" isCompliant="{compliant}"/>' if compliant else ''
                report.write_text(f'<report><job><item><name>probe.pdf</name></item>{verdict}</job></report>')
                if summary:
                    (root / 'probe.xml').write_text(f'<validation>{summary}</validation>')
                result = subprocess.run([sys.executable, Path(__file__).with_name('conformance_summary.py'),
                                         manifest, report, root], capture_output=True, text=True)
                self.assertEqual(expected, result.returncode, result.stdout + result.stderr)


if __name__ == '__main__':
    unittest.main()
