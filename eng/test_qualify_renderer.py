"""The packed renderer and every restore target must agree on one exact PDF engine."""
import json
from pathlib import Path
import tempfile
import unittest
from zipfile import ZipFile

from qualify_renderer import renderer_requirements, verify_pdf_engine


def target(engine="1.2.3"):
    return {
        f"Blattkern/{engine}": {"type": "package"},
        "Raitung.Pdf/2.0.0": {"type": "package", "dependencies": {"Blattkern": f"[{engine}]"}},
        "Raitung.Pdf.Rendering/2.0.0": {"type": "package", "dependencies": {"Blattkern": f"[{engine}]"}},
    }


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
                    <dependency id="Blattkern" version="[1.2.3]" />
                  </group></dependencies></metadata>
                </package>""")
        self.requirements = renderer_requirements(self.root)

    def verify(self, targets):
        (self.root / "obj/project.assets.json").write_text(json.dumps({"targets": targets}))
        verify_pdf_engine(self.root, *self.requirements)

    def test_jit_and_native_restores_use_the_supplied_release(self):
        self.verify({"net10.0": target()})
        self.verify({"net10.0": target(), "net10.0/linux-x64": target()})
        # Both packages and the resolved engine agree with each other, but differ from the archive.
        with self.assertRaisesRegex(SystemExit, "linux-x64"):
            self.verify({"net10.0": target(), "net10.0/linux-x64": target("1.2.4")})
        with self.assertRaisesRegex(SystemExit, "no targets"):
            self.verify({})

    def test_each_consumer_must_declare_the_exact_pin(self):
        for package in ("Raitung.Pdf/2.0.0", "Raitung.Pdf.Rendering/2.0.0"):
            for pin in (None, "1.2.3", "[1.2.3,2.0.0)", "[1.2.4]"):
                with self.subTest(package=package, pin=pin), self.assertRaises(SystemExit):
                    libraries = target()
                    libraries[package]["dependencies"] = {"Blattkern": pin} if pin else {}
                    self.verify({"net10.0": libraries})

    def test_each_dependency_must_be_a_restored_package(self):
        for name in target():
            with self.subTest(name=name), self.assertRaises(SystemExit):
                libraries = target()
                libraries[name]["type"] = "project"
                self.verify({"net10.0": libraries})
        with self.assertRaises(SystemExit):
            self.verify({"net10.0": {**target(), "Blattkern/1.2.4": {"type": "package"}}})
