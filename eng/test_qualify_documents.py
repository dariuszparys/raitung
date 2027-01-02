"""The packed reader gate must fail on missing coverage and unexpected packages."""
import base64
from dataclasses import replace
import hashlib
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

from qualify_documents import Outcome, input_paths, refresh, run, supporting_coverage, verify_restore
from test_packages import EXPECTED_DEPENDENCIES


class InputTests(unittest.TestCase):
    def test_incomplete_corpora_fail_even_without_a_committed_digest(self):
        for name in ("cii-generated", "cii-cen-examples"):
            corpus = next(c for c in refresh.CORPORA if c.name == name)
            documents = refresh.list_documents(corpus)[:-1] if corpus.committed else []
            with self.subTest(name=name), patch.object(refresh, "CORPORA", [corpus]), \
                    patch.object(refresh, "list_documents", return_value=documents), self.assertRaisesRegex(SystemExit, name):
                input_paths()


class ResultTests(unittest.TestCase):
    def setUp(self):
        self.rows = ["one.xml\tXml\tUblCreditNote\t381\tValid\t1\t1\t1",
                     "two.pdf\tPdf\tCii\trejected\tInvalid\t0\t0\t0"]

    def verify(self, rows):
        result = subprocess.CompletedProcess([], 0, stdout="\n".join(rows))
        with patch("subprocess.run", return_value=result):
            return run([], ["one.xml", "two.pdf"])

    def test_exact_fixtures_required(self):
        self.assertEqual(len(self.verify(self.rows)), 2)
        for rows in (self.rows[:1], self.rows + self.rows, [self.rows[0], self.rows[1].replace("two.pdf", "other.pdf")]):
            with self.subTest(rows=rows), self.assertRaises(SystemExit):
                self.verify(rows)

    def test_files_are_not_silently_created(self):
        def write_file(command, **kwargs):
            (kwargs["cwd"].parent / "delivery.pdf").write_bytes(b"unexpected")
            return subprocess.CompletedProcess(command, 0, stdout="")

        with patch("subprocess.run", side_effect=write_file), self.assertRaisesRegex(SystemExit, "wrote files"):
            run([], [])

    def test_supporting_documents_required_in_each_container_and_syntax(self):
        rows = {name: Outcome("Xml", name, "380", "Valid", 1, 1, 1)
                for name in ("Cii", "UblInvoice", "UblCreditNote")}
        rows["hybrid"] = Outcome("Pdf", "Cii", "380", "Valid", 1, 1, 1)
        self.assertEqual(len(list(supporting_coverage(rows))), 4)
        for key in rows:
            broken = {**rows, key: replace(rows[key], files=0)}
            with self.subTest(key=key), self.assertRaises(SystemExit):
                list(supporting_coverage(broken))

    def test_expected_scenarios_required(self):
        for name in ("381", "rejected"):
            with self.subTest(name=name), self.assertRaises(SystemExit):
                self.verify([row.replace(name, "380") for row in self.rows])


class PackageTests(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.root = Path(work.name)
        (self.root / "obj").mkdir()
        self.target = {"Blattkern/1.2.3": {"type": "package"}}
        self.versions = {name: "2.0.0" for name in EXPECTED_DEPENDENCIES}
        self.assets = {"targets": {"net10.0": self.target}, "libraries": {}}
        for name, dependencies in EXPECTED_DEPENDENCIES.items():
            if name == "Raitung.Pdf.Rendering":
                continue
            archive = self.root / f"{name}.2.0.0.nupkg"
            archive.write_bytes(name.encode())
            digest = base64.b64encode(hashlib.sha512(archive.read_bytes()).digest()).decode()
            self.assets["libraries"][f"{name}/2.0.0"] = {"sha512": digest}
            refs = {dep: "[1.2.3, 1.3.0)" if dep == "Blattkern" else "2.0.0" for dep in dependencies}
            self.target[f"{name}/2.0.0"] = {"type": "package", "dependencies": refs}

    def verify(self, *, renderer=False):
        (self.root / "obj/project.assets.json").write_text(json.dumps(self.assets), encoding="utf-8")
        verify_restore(self.root, self.root, self.versions, "[1.2.3, 1.3.0)", renderer=renderer)

    def test_packed_hybrid_consumer_requires_the_renderer_with_the_same_engine_and_hash(self):
        key = "Raitung.Pdf.Rendering/2.0.0"
        with self.assertRaisesRegex(SystemExit, "missing or unexpected"):
            self.verify(renderer=True)
        archive = self.root / "Raitung.Pdf.Rendering.2.0.0.nupkg"
        archive.write_bytes(b"renderer")
        digest = base64.b64encode(hashlib.sha512(archive.read_bytes()).digest()).decode()
        self.assets["libraries"][key] = {"sha512": digest}
        refs = {"Blattkern": "[1.2.3, 1.3.0)", "Raitung.Pdf": "2.0.0"}
        self.target[key] = {"type": "package", "dependencies": refs}
        self.verify(renderer=True)
        archive.write_bytes(b"other")
        with self.assertRaisesRegex(SystemExit, "differs"):
            self.verify(renderer=True)
        archive.write_bytes(b"renderer")
        refs["Blattkern"] = "[1.2.4, 1.3.0)"
        with self.assertRaisesRegex(SystemExit, "wrong PDF engine range"):
            self.verify(renderer=True)

    def test_same_version_from_another_source_is_detected(self):
        self.verify()
        (self.root / "Raitung.Documents.2.0.0.nupkg").write_bytes(b"other")
        with self.assertRaisesRegex(SystemExit, "differs"):
            self.verify()

    def test_validation_must_not_supply_a_missing_dependency(self):
        del self.target["Raitung.Documents/2.0.0"]["dependencies"]["Raitung.Pdf"]
        with self.assertRaisesRegex(SystemExit, "unexpected dependencies"):
            self.verify()

    def test_wrong_engine_range_is_rejected(self):
        self.target["Raitung.Pdf/2.0.0"]["dependencies"]["Blattkern"] = "1.2.3"
        with self.assertRaisesRegex(SystemExit, "wrong PDF engine range"):
            self.verify()

    def test_native_target_must_use_the_packed_reader(self):
        self.assets["targets"]["net10.0/linux-x64"] = {**self.target, "Raitung.Documents/2.0.0": {"type": "project"}}
        with self.assertRaisesRegex(SystemExit, "must come from NuGet"):
            self.verify()
