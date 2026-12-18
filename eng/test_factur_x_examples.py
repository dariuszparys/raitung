"""Import of the official Factur-X example invoices from a downloaded package."""
import contextlib
import io
from pathlib import Path
import tempfile
import unittest
import zipfile

import factur_x_examples

FOLDERS = factur_x_examples.CORPORA['ferd'].folders


class FacturXExamplesTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.manifest = self.root / 'examples.sha256'

    def package(self, name, folder, invoice=b'<invoice/>'):
        path = self.root / name
        with zipfile.ZipFile(path, 'w') as archive:
            archive.writestr(f'{folder}/2. BASIC/B01/B01_Einfach.xml', invoice)
            archive.writestr(f'{folder}/2. BASIC/B01/B01_Einfach_fx.pdf', b'%PDF-')
            archive.writestr(f'{folder}/2. BASIC/B01/attachments/Aufmass.pdf', b'%PDF-supporting')
            archive.writestr(f'{folder}/0. MINIMUM/README.txt', b'historical')
            archive.writestr('Schema/EXTENDED/FACTUR-X_EXTENDED_codedb.xml', b'<codedb/>')
        return path

    def run_quietly(self, function, *arguments):
        with contextlib.redirect_stdout(io.StringIO()):
            function(*arguments)

    def write_manifest(self, package, folders=FOLDERS):
        self.run_quietly(factur_x_examples.write_manifest, package, self.manifest, folders, '# header\n')

    def test_either_edition_gives_the_invoices_without_supporting_documents(self):
        self.write_manifest(self.package('de.zip', 'Beispiele'))
        destination = self.root / 'corpus'

        self.run_quietly(factur_x_examples.import_examples, self.package('en.zip', 'Examples'), destination, self.manifest, FOLDERS)

        self.assertEqual(['.sha256', 'B01_Einfach.xml', 'B01_Einfach_fx.pdf'], sorted(path.name for path in destination.iterdir()))

    def test_a_changed_example_is_refused_and_leaves_no_corpus(self):
        self.write_manifest(self.package('de.zip', 'Beispiele'))
        destination = self.root / 'corpus'

        with self.assertRaises(SystemExit) as refused:
            factur_x_examples.import_examples(self.package('changed.zip', 'Examples', b'<changed/>'), destination, self.manifest, FOLDERS)

        self.assertIn('SHA-256 mismatch for B01_Einfach.xml', str(refused.exception))
        self.assertEqual(['changed.zip', 'de.zip', 'examples.sha256'], sorted(path.name for path in self.root.iterdir()))

    def test_an_unpacked_folder_without_an_example_folder_gives_every_invoice(self):
        package = self.root / 'unpacked'
        (package / '4. EXTENDED' / 'sub').mkdir(parents=True)
        (package / '4. EXTENDED' / 'sub' / 'UC1_FX.pdf').write_bytes(b'%PDF-')
        (package / '4. EXTENDED' / 'sub' / 'UC1_FX_CII_Commentee.xml').write_bytes(b'<invoice/>')
        (package / '4. EXTENDED' / 'Icon').write_bytes(b'')
        (package / '.DS_Store').write_bytes(b'')
        self.write_manifest(package, ())
        destination = self.root / 'corpus'

        self.run_quietly(factur_x_examples.import_examples, package, destination, self.manifest, ())

        self.assertEqual(['.sha256', 'UC1_FX.pdf', 'UC1_FX_CII_Commentee.xml'], sorted(path.name for path in destination.iterdir()))


if __name__ == '__main__':
    unittest.main()
