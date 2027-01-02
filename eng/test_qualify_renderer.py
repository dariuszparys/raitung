"""The packed renderer and every restore target must agree on one tested PDF engine."""
import base64
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZipFile

from qualify_renderer import ROOT, renderer_requirements, select_framework, verify_pdf_engine, verify_runtime


def target(engine="1.2.3", accepted="[1.2.3, 1.3.0)"):
    return {
        f"Blattkern/{engine}": {"type": "package"},
        "Raitung/2.0.0": {"type": "package"},
        "Raitung.Pdf/2.0.0": {"type": "package", "dependencies": {"Blattkern": accepted}},
        "Raitung.Pdf.Rendering/2.0.0": {"type": "package", "dependencies": {"Blattkern": accepted}},
    }


class ConsumerFrameworkTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.project = self.root / "Consumer.csproj"
        self.project.write_text("<TargetFramework>net10.0</TargetFramework>", encoding="utf-8")

    def test_the_consumer_and_its_sdk_follow_the_framework(self):
        copied = self.root / "global.json"
        select_framework(self.root, "net10.0")
        self.assertEqual(copied.read_bytes(), (ROOT / "global.json").read_bytes())
        self.assertEqual(self.project.read_text(encoding="utf-8"), "<TargetFramework>net10.0</TargetFramework>")
        select_framework(self.root, "net11.0")
        self.assertEqual(json.loads(copied.read_bytes())["sdk"]["version"], "11.0.100")
        self.assertEqual(self.project.read_text(encoding="utf-8"), "<TargetFramework>net11.0</TargetFramework>")
        with self.assertRaises(SystemExit):
            select_framework(self.root, "net11.0")

    def test_a_consumer_built_for_another_version_is_refused(self):
        options = {"tfm": "net11.0", "framework": {"name": "Microsoft.NETCore.App", "version": "11.0.0"}}
        (self.root / "Consumer.runtimeconfig.json").write_text(json.dumps({"runtimeOptions": options}), encoding="utf-8")
        verify_runtime(self.root, "Consumer", "net11.0")
        with self.assertRaises(SystemExit):
            verify_runtime(self.root, "Consumer", "net10.0")
        with patch.dict("os.environ", DOTNET_ROLL_FORWARD="LatestMajor"), self.assertRaises(SystemExit):
            verify_runtime(self.root, "Consumer", "net11.0")


class RendererRestoreTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        (self.root / "obj").mkdir()
        with ZipFile(self.root / "Raitung.Pdf.Rendering.2.0.0.nupkg", "w") as archive:
            archive.writestr("Raitung.Pdf.Rendering.nuspec", """
                <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
                  <metadata><version>2.0.0</version><dependencies><group>
                    <dependency id="Blattkern" version="[1.2.3, 1.3.0)" />
                  </group></dependencies></metadata>
                </package>""")
        self.requirements = renderer_requirements(self.root)
        self.libraries = {}
        for key in ("Raitung/2.0.0", "Raitung.Pdf/2.0.0", "Raitung.Pdf.Rendering/2.0.0"):
            archive = self.root / (key.replace("/", ".") + ".nupkg")
            if not archive.exists():
                archive.write_bytes(key.encode())
            digest = base64.b64encode(hashlib.sha512(archive.read_bytes()).digest()).decode()
            self.libraries[key] = {"sha512": digest}

    def verify(self, targets):
        assets = {"targets": targets, "libraries": self.libraries, "packageFolders": {str(self.root / "cache"): {}}}
        (self.root / "obj/project.assets.json").write_text(json.dumps(assets))
        verify_pdf_engine(self.root, self.root, *self.requirements)

    def test_rejects_same_version_fallback_for_direct_and_transitive_packages(self):
        for key, metadata in self.libraries.items():
            with self.subTest(key=key), self.assertRaisesRegex(SystemExit, "differs"):
                self.libraries[key] = {"sha512": "different-package"}
                self.verify({"net10.0": target()})
            self.libraries[key] = metadata

    def test_signed_release_needs_matching_content_hash_and_archive_bytes(self):
        key = "Raitung.Pdf.Rendering/2.0.0"
        folder = self.root / "cache" / key.lower()
        folder.mkdir(parents=True)
        published = self.root / "Raitung.Pdf.Rendering.2.0.0.nupkg"
        restored = folder / published.name.lower()
        restored.write_bytes(published.read_bytes())
        self.libraries[key] = {"path": key.lower(), "files": [".signature.p7s"], "sha512": "content"}
        (folder / ".nupkg.metadata").write_text(json.dumps({"contentHash": "content"}))
        self.verify({"net10.0": target()})
        self.libraries[key]["sha512"] = "different"
        with self.assertRaisesRegex(SystemExit, "differs"):
            self.verify({"net10.0": target()})
        self.libraries[key]["sha512"] = "content"
        restored.write_bytes(b"other archive")
        with self.assertRaisesRegex(SystemExit, "differs"):
            self.verify({"net10.0": target()})

    def test_jit_and_native_restores_use_the_supplied_release(self):
        self.verify({"net10.0": target()})
        self.verify({"net10.0": target(), "net10.0/linux-x64": target()})
        # The packages accept a later patch, but the checks cover the one that NuGet restores by default.
        with self.assertRaisesRegex(SystemExit, "linux-x64"):
            self.verify({"net10.0": target(), "net10.0/linux-x64": target("1.2.4")})
        # Both packages and the resolved engine agree with each other, but differ from the archive.
        with self.assertRaisesRegex(SystemExit, "linux-x64"):
            self.verify({"net10.0": target(), "net10.0/linux-x64": target("1.2.4", "[1.2.4, 1.3.0)")})
        with self.assertRaisesRegex(SystemExit, "no targets"):
            self.verify({})

    def test_each_consumer_must_declare_the_same_range(self):
        for package in ("Raitung.Pdf/2.0.0", "Raitung.Pdf.Rendering/2.0.0"):
            for accepted in (None, "1.2.3", "[1.2.3]", "[1.2.3, 2.0.0)", "[1.2.4, 1.3.0)"):
                with self.subTest(package=package, accepted=accepted), self.assertRaises(SystemExit):
                    libraries = target()
                    libraries[package]["dependencies"] = {"Blattkern": accepted} if accepted else {}
                    self.verify({"net10.0": libraries})

    def test_each_dependency_must_be_a_restored_package(self):
        for name in target():
            with self.subTest(name=name), self.assertRaises(SystemExit):
                libraries = target()
                libraries[name]["type"] = "project"
                self.verify({"net10.0": libraries})
        with self.assertRaises(SystemExit):
            self.verify({"net10.0": {**target(), "Blattkern/1.2.4": {"type": "package"}}})
