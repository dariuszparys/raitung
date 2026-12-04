"""Verify the assembled NuGet packages before publication."""
from pathlib import Path
import sys
import xml.etree.ElementTree as ET
from zipfile import ZipFile


def verify(folder):
    root = Path(__file__).resolve().parents[1]
    props = ET.parse(root / 'Directory.Build.props')
    prerelease = props.findtext('.//VersionSuffix')
    version = props.findtext('.//VersionPrefix') + ('-' + prerelease if prerelease else '')
    for suffix in ('', '.Ubl', '.Pdf', '.Schematron', '.Validation'):
        package = 'Rechnungswerk' + suffix
        with ZipFile(folder / f'{package}.{version}.nupkg') as archive:
            metadata = ET.fromstring(archive.read(package + '.nuspec')).find('{*}metadata')
            license_tag = metadata.find('{*}license')
            assert license_tag.get('type') == 'expression' and license_tag.text == 'Apache-2.0', package
            assert metadata.findtext('{*}version') == version, package
            assert archive.read('LICENSE') == (root / 'LICENSE').read_bytes(), package
            assert archive.read('NOTICE') == (root / 'NOTICE').read_bytes(), package
            assert archive.read(metadata.findtext('{*}readme')) == (root / 'README.md').read_bytes(), package
            for dependency in metadata.findall('.//{*}dependency'):
                if dependency.get('id').startswith('Rechnungswerk'):
                    assert dependency.get('version') == version, (package, dependency.attrib)
        print(f'Verified {package} {version}')


if __name__ == '__main__':
    verify(Path(sys.argv[1]))
