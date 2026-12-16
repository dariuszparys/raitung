"""Regression cases for incomplete validator runs."""
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


class ConformanceSummaryTests(unittest.TestCase):
    def check_result(self, expectation, compliant, summary, expected, clauses='', rules='', profile='PDF/A-3b',
                     jobs=1, filename='probe.pdf'):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            manifest = root / 'manifest.tsv'
            manifest.write_text(f'probe.pdf\t{expectation}\t{clauses}\n')
            report = root / 'verapdf.xml'
            verdict = (f'<validationReport jobEndStatus="normal" profileName="{profile} validation profile" '
                       f'isCompliant="{compliant}">{rules}</validationReport>') if compliant else ''
            job = f'<job><item><name>probe.pdf</name></item>{verdict}</job>'
            report.write_text(f'<report>{job * jobs}</report>')
            if summary:
                (root / 'probe.xml').write_text(f'<validation filename="{filename}">{summary}</validation>')
            result = subprocess.run([sys.executable, Path(__file__).with_name('conformance_summary.py'),
                                     manifest, report, root], capture_output=True, text=True)
            self.assertEqual(expected, result.returncode, result.stdout + result.stderr)

    def test_valid_invoice_requires_each_mustang_component(self):
        valid = '<summary status="valid"/>'
        invalid = '<summary status="invalid"/>'
        for pdf, xml, extra, expected in [
            (valid, valid, '', 0),
            (invalid, valid, '', 1),
            (valid, invalid, '', 1),
            ('', valid, '', 1),
            (valid, '', '', 1),
            (valid + invalid, valid, '', 1),
            (valid, valid, '<error/>', 1),
            (valid, valid, '<warning/>', 1),
        ]:
            with self.subTest(pdf=pdf, xml=xml, extra=extra):
                self.check_result('valid', 'true', f'<pdf>{pdf}</pdf><xml>{xml}{extra}</xml>{valid}', expected)

    def test_requires_a_single_matching_report_for_the_carrier(self):
        valid = '<summary status="valid"/>'
        summary = f'<pdf>{valid}</pdf><xml>{valid}</xml>{valid}'
        self.check_result('valid', 'true', summary, 1, profile='PDF/A-2b')
        self.check_result('valid', 'true', summary, 1, jobs=2)
        self.check_result('valid', 'true', summary, 1, filename='control.pdf')

    def test_exact_rule_requires_only_that_failure_and_the_expected_components(self):
        valid = '<summary status="valid"/>'
        invalid = '<summary status="invalid"/>'
        for clause, number in [('6.1.2', 1), ('6.1.3', 2), ('6.1.9', 1)]:
            rule = f'<rule status="failed" clause="{clause}" testNumber="{number}"/>'
            wrong = f'<rule status="failed" clause="{clause}" testNumber="{number + 1}"/>'
            exact = f'{clause}-{number}'
            self.check_result('invalid', 'false', None, 1, exact, rule)
            for rules, pdf, xml, expected in [
                (rule, invalid, valid, 0),
                (wrong, invalid, valid, 1),
                (rule + wrong, invalid, valid, 1),
                (rule, valid, valid, 1),
                (rule, invalid, invalid, 1),
                (rule, '', '', 1),
            ]:
                with self.subTest(rules=rules, pdf=pdf, xml=xml):
                    summary = f'<pdf>{pdf}</pdf><xml>{xml}</xml>{valid}'
                    self.check_result('invalid', 'false', summary, expected, exact, rules)

    def test_encrypted_probe_requires_a_completed_mustang_pdf_check(self):
        rule = '<rule status="failed" clause="6.1.3" testNumber="2"/>'
        for message in ['<error type="23">Not a PDF/A-3</error>', '<warning/>']:
            with self.subTest(message=message):
                # The bundled parser can reject a correct empty password without checking any PDF/A rule.
                summary = (f'<pdf><messages>{message}</messages><summary status="invalid"/></pdf>'
                           '<xml><summary status="valid"/></xml><summary status="valid"/>')
                self.check_result('invalid', 'false', summary, 1, '6.1.3-2', rule)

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
            with self.subTest(compliant=compliant, summary=summary):
                self.check_result('invalid', compliant, summary, expected)


if __name__ == '__main__':
    unittest.main()
