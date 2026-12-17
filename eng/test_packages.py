"""Verify the assembled NuGet packages before publication."""
from pathlib import Path
import sys
import xml.etree.ElementTree as ET
from zipfile import ZipFile

# These depend on Blattkern and take their prerelease suffix from PdfVersionSuffix in Directory.Build.props.
PDF_PACKAGES = ('Raitung.Documents', 'Raitung.Pdf', 'Raitung.Validation.Pdf', 'Raitung.Pdf.Rendering')
PACKAGES = ('Raitung', 'Raitung.Ubl', 'Raitung.Schematron', 'Raitung.Validation') + PDF_PACKAGES

# Opening incoming invoices must not bring validation rules, or add PDF dependencies to XML-only callers.
EXPECTED_DEPENDENCIES = {
    'Raitung': set(),
    'Raitung.Ubl': {'Raitung'},
    'Raitung.Schematron': set(),
    'Raitung.Validation': {'Raitung', 'Raitung.Schematron'},
    'Raitung.Pdf': {'Raitung', 'Blattkern'},
    'Raitung.Pdf.Rendering': {'Raitung.Pdf', 'Blattkern'},
    'Raitung.Validation.Pdf': {'Raitung.Pdf', 'Raitung.Validation'},
    'Raitung.Documents': {'Raitung', 'Raitung.Ubl', 'Raitung.Pdf'},
}


def expected_versions(props):
    """The version each package must have: the shared prefix with the suffix of its group."""
    shared = props.find('./PropertyGroup[VersionPrefix]')
    versions = {}
    for package in PACKAGES:
        suffix = shared.findtext('PdfVersionSuffix' if package in PDF_PACKAGES else 'VersionSuffix')
        versions[package] = shared.findtext('VersionPrefix') + ('-' + suffix if suffix else '')
    return versions


def is_prerelease(version):
    """Whether a version, or any bound of a version range like [1.0.0-alpha.1] or [1.0.0, 2.0.0-beta), is a prerelease."""
    return any('-' in bound for bound in version.strip('[]()').split(','))


def pinned_blattkern(root):
    """The Blattkern version range of Directory.Packages.props, which must name one exact version, like [1.2.3]."""
    packages = ET.parse(root / 'Directory.Packages.props')
    pin = packages.find(".//PackageVersion[@Include='Blattkern']").get('Version')
    assert pin.startswith('[') and pin.endswith(']') and ',' not in pin, f'Blattkern must be pinned to one exact version, not {pin}'
    return pin


def verify(folder):
    root = Path(__file__).resolve().parents[1]
    blattkern = pinned_blattkern(root)
    props = ET.parse(root / 'Directory.Build.props')
    versions = expected_versions(props)
    repository_url = props.findtext('.//RepositoryUrl')
    project_url = props.findtext('.//PackageProjectUrl')
    assert repository_url and project_url, 'RepositoryUrl and PackageProjectUrl must be set in Directory.Build.props'
    for package, version in versions.items():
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
            assert metadata.findtext('{*}icon') == 'raitung-icon.png', package
            assert archive.read('raitung-icon.png') == (root / 'assets' / 'raitung-icon.png').read_bytes(), package
            dependencies = metadata.findall('.//{*}dependency')
            actual = {dependency.get('id') for dependency in dependencies}
            assert actual == EXPECTED_DEPENDENCIES[package], (package, actual, EXPECTED_DEPENDENCIES[package])
            for dependency in dependencies:
                name = dependency.get('id')
                # PdfPig is test tooling only: no shipped package may depend on it.
                assert name != 'PdfPig', (package, dependency.attrib)
                if name.startswith('Raitung'):
                    # A Raitung dependency carries the version of the package it names, not of the depending one.
                    assert dependency.get('version') == versions[name], (package, dependency.attrib)
                # nuget.org refuses a stable package with a prerelease dependency.
                assert is_prerelease(version) or not is_prerelease(dependency.get('version')), (package, dependency.attrib)
            if package in ('Raitung.Pdf', 'Raitung.Pdf.Rendering'):
                # A consumer's restore must not pick another Blattkern than the one this package was tested with.
                declared = [d.get('version') for d in dependencies if d.get('id') == 'Blattkern']
                assert declared == [blattkern], (package, declared)
            if package == 'Raitung.Pdf.Rendering':
                resources = root / 'src' / package / 'Resources'
                font = (resources / 'Lato-Regular.ttf').read_bytes()
                assert font in archive.read(f'lib/net10.0/{package}.dll'), 'Packed renderer lacks the pinned font'
                assert archive.read('licenses/Lato/OFL.txt') == (resources / 'OFL.txt').read_bytes(), package
                assert archive.read('THIRD-PARTY-NOTICES') == (root / 'THIRD-PARTY-NOTICES').read_bytes(), package
        with ZipFile(folder / f'{package}.{version}.snupkg') as symbols:
            assert f'lib/net10.0/{package}.pdb' in symbols.namelist(), package
        print(f'Verified {package} {version}')


if __name__ == '__main__':
    verify(Path(sys.argv[1]))
