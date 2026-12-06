"""Verify the assembled NuGet packages before publication."""
from pathlib import Path
import sys
import xml.etree.ElementTree as ET
from zipfile import ZipFile


def pinned_pdfpig(root):
    """The PdfPig version range of Directory.Packages.props, which must name one exact version, like [1.2.3]."""
    packages = ET.parse(root / 'Directory.Packages.props')
    pin = packages.find(".//PackageVersion[@Include='PdfPig']").get('Version')
    assert pin.startswith('[') and pin.endswith(']') and ',' not in pin, f'PdfPig must be pinned to one exact version, not {pin}'
    return pin


def verify(folder):
    root = Path(__file__).resolve().parents[1]
    pdfpig = pinned_pdfpig(root)
    props = ET.parse(root / 'Directory.Build.props')
    prerelease = props.findtext('.//VersionSuffix')
    version = props.findtext('.//VersionPrefix') + ('-' + prerelease if prerelease else '')
    repository_url = props.findtext('.//RepositoryUrl')
    project_url = props.findtext('.//PackageProjectUrl')
    assert repository_url and project_url, 'RepositoryUrl and PackageProjectUrl must be set in Directory.Build.props'
    for suffix in ('', '.Ubl', '.Pdf', '.Schematron', '.Validation'):
        package = 'Raitung' + suffix
        with ZipFile(folder / f'{package}.{version}.nupkg') as archive:
            metadata = ET.fromstring(archive.read(package + '.nuspec')).find('{*}metadata')
            license_tag = metadata.find('{*}license')
            assert license_tag.get('type') == 'expression' and license_tag.text == 'Apache-2.0', package
            assert metadata.findtext('{*}version') == version, package
            assert metadata.findtext('{*}projectUrl') == project_url, package
            repository = metadata.find('{*}repository')
            assert repository is not None and repository.get('type') == 'git', package
            assert repository.get('url', '').removesuffix('.git') == repository_url, (package, repository.attrib)
            assert repository.get('commit'), (package, repository.attrib)
            assert archive.read('LICENSE') == (root / 'LICENSE').read_bytes(), package
            assert archive.read('NOTICE') == (root / 'NOTICE').read_bytes(), package
            assert archive.read(metadata.findtext('{*}readme')) == (root / 'README.md').read_bytes(), package
            for dependency in metadata.findall('.//{*}dependency'):
                if dependency.get('id').startswith('Raitung'):
                    assert dependency.get('version') == version, (package, dependency.attrib)
            if package == 'Raitung.Pdf':
                # A consumer's restore must not pick another PdfPig than the one this package was tested with.
                declared = [d.get('version') for d in metadata.findall('.//{*}dependency') if d.get('id') == 'PdfPig']
                assert declared == [pdfpig], (package, declared)
        with ZipFile(folder / f'{package}.{version}.snupkg') as symbols:
            assert f'lib/net10.0/{package}.pdb' in symbols.namelist(), package
        print(f'Verified {package} {version}')


if __name__ == '__main__':
    verify(Path(sys.argv[1]))
