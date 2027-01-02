"""The PDF packages accept the tested Blattkern and its later patches, but no release of another minor version."""
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

from test_packages import blattkern_range, tested_engine


class BlattkernRangeTests(unittest.TestCase):
    def read(self, accepted):
        with tempfile.TemporaryDirectory() as directory:
            packages = Path(directory) / "Directory.Packages.props"
            packages.write_text(f'<Project><PackageVersion Include="Blattkern" Version="{accepted}"/></Project>')
            return blattkern_range(Path(directory))

    def test_later_patches_or_one_exact_version_are_accepted(self):
        for accepted in ("[1.2.3, 1.3.0)", "[0.12.2, 0.13.0)", "[1.2.3]", "[1.2.3-preview]"):
            with self.subTest(accepted=accepted):
                self.assertEqual(self.read(accepted), accepted)

    def test_other_ranges_are_rejected(self):
        for accepted in ("1.2.3", "[1.2.3, 1.4.0)", "[1.2.3, 2.0.0)", "[1.2.3, 1.3.0]", "(1.2.3, 1.3.0)", "[1.2.3, )",
                         "[1.2, 1.3.0)", "[1.2.*, 1.3.0)"):
            with self.subTest(accepted=accepted), self.assertRaises(AssertionError):
                self.read(accepted)

    def test_the_checks_use_the_lowest_version(self):
        self.assertEqual(tested_engine("[1.2.3, 1.3.0)"), "1.2.3")
        self.assertEqual(tested_engine("[1.2.3]"), "1.2.3")


class IsolatedModeTests(unittest.TestCase):
    def test_every_script_finds_its_helpers(self):
        eng = Path(__file__).resolve().parent
        for name in ("qualify_renderer.py", "qualify_documents.py", "qualify_hybrids.py", "verify_integration.py"):
            with self.subTest(name=name):
                result = subprocess.run([sys.executable, "-I", "-B", str(eng / name), "--help"], capture_output=True, text=True)
                self.assertEqual(result.returncode, 0, result.stderr)


if __name__ == "__main__":
    unittest.main()
