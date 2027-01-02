"""Distinguish an exact engine build from another package with the same version."""
import base64
import hashlib
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import xml.etree.ElementTree as ET
from zipfile import ZipFile

from qualify_renderer import configure_feed, verify_engine_archive
from verify_integration import configure_sources, engine_version, isolate_environment, save_reports, select_engine, verify_source


class IntegrationTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.archive = self.root / "Blattkern.1.2.3.nupkg"
        self.sha = "a" * 40
        with ZipFile(self.archive, "w") as archive:
            archive.writestr("Blattkern.nuspec", f"""
                <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
                    <metadata><id>Blattkern</id><version>1.2.3</version>
                    <repository url="https://github.com/dariuszparys/blattkern" commit="{self.sha}" />
                    </metadata>
                </package>""")
        digest = base64.b64encode(hashlib.sha512(self.archive.read_bytes()).digest()).decode()
        self.key = "Blattkern/1.2.3"
        self.assets = {"targets": {"net10.0": {self.key: {"type": "package"}}},
                       "libraries": {self.key: {"sha512": digest}}}

    def test_subprocesses_do_not_inherit_the_callers_index_or_output_locations(self):
        index = self.root / "other-index"
        index.write_bytes(b"untouched")
        overrides = {"GIT_INDEX_FILE": str(index), "NUGET_PACKAGES": str(self.root),
                     "RAITUNG_PDF_EXPORT_DIR": str(self.root), "JUST_DRY_RUN": "true",
                     "JUST_JUSTFILE": str(self.root / "justfile"), "JUST_WORKING_DIRECTORY": str(self.root),
                     "BaseIntermediateOutputPath": str(self.root), "OUTPUTPATH": str(self.root),
                     "PackageOutputPath": str(self.root), "MSBuildProjectExtensionsPath": str(self.root)}
        with patch.dict(os.environ, overrides):
            isolate_environment()
            for name in (*overrides, "GIT_COMMON_DIR"):
                self.assertNotIn(name, os.environ)
            self.assertEqual(index.read_bytes(), b"untouched")

    def test_requires_the_requested_commit(self):
        self.assertEqual(engine_version(self.archive, self.sha), "1.2.3")
        with self.assertRaises(SystemExit):
            engine_version(self.archive, "b" * 40)

    def test_only_diagnostics_and_hashes_survive_cleanup(self):
        destination = self.root / "saved"
        folder = self.root / "candidate/eng/out/pdf/reports"
        folder.mkdir(parents=True)
        for name in ("verapdf.xml", "failed.err", "SHA256SUMS", "sample.pdf", "NuGet.Config", "test.nupkg"):
            (folder / name).write_bytes(b"example")
        (folder.parent / "invoice.xml").write_bytes(b"invoice")
        save_reports(self.root, destination)
        saved = {path.name for path in destination.rglob("*") if path.is_file()}
        self.assertEqual(saved, {"verapdf.xml", "failed.err", "SHA256SUMS"})

    @patch("builtins.print")
    def test_rejects_different_bytes_at_the_same_version(self, _print):
        obj = self.root / "app/obj"
        obj.mkdir(parents=True)
        (obj / "project.assets.json").write_text(json.dumps(self.assets))
        verify_source(self.root, self.archive, "app")
        self.archive.write_bytes(b"other build")
        with self.assertRaisesRegex(SystemExit, "differs"):
            verify_source(self.root, self.archive, "app")

    @patch("builtins.print")
    def test_rejects_missing_or_non_package_native_target(self, _print):
        for native in ({}, {self.key: {"type": "project"}}):
            self.assets["targets"]["net10.0/linux-x64"] = native
            with self.assertRaisesRegex(SystemExit, "linux-x64"):
                verify_engine_archive(self.assets, self.archive)
        with self.assertRaisesRegex(SystemExit, "No restore targets"):
            verify_engine_archive({"targets": {}}, self.archive)

    def test_only_the_explicit_feed_resolves_the_candidate(self):
        def mappings():
            tree = ET.parse(self.root / "NuGet.Config")
            self.assertIsNotNone(tree.find("fallbackPackageFolders/clear"))
            return [node.get("key") for node in tree.findall(".//packageSource")
                    if node.find("package[@pattern='Blattkern']") is not None]

        configure_sources(self.root)
        self.assertEqual(mappings(), [])
        configure_sources(self.root, self.archive.parent)
        self.assertEqual(mappings(), ["engine"])
        with patch("qualify_renderer.subprocess.check_output", return_value=f"global-packages: {self.root}"):
            configure_feed(self.root, self.root / "packages", self.archive)
            self.assertEqual(mappings(), ["engine"])
            configure_feed(self.root, self.root / "packages")
            self.assertEqual(mappings(), [])

    def test_prerelease_engine_only_changes_the_pdf_suffix_and_engine_version(self):
        packages = self.root / "Directory.Packages.props"
        packages.write_text('<Project><PackageVersion Include="Blattkern" Version="[1.0.0, 1.1.0)"/></Project>')
        build = self.root / "Directory.Build.props"
        build.write_text("<Project><PdfVersionSuffix/><VersionPrefix>2.0.0</VersionPrefix></Project>")
        select_engine(self.root, "1.2.3-preview")
        self.assertEqual(ET.parse(packages).find("PackageVersion").get("Version"), "[1.2.3-preview]")
        self.assertEqual(ET.parse(build).findtext("PdfVersionSuffix"), "integration")
        self.assertEqual(ET.parse(build).findtext("VersionPrefix"), "2.0.0")
