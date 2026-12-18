#!/usr/bin/env python3
"""Runs the oracles over the test corpora and writes one expectation file per corpus.

Called by eng/oracle/refresh.sh; see there for usage. Standard library only.

Oracles (all in Docker, image eclipse-temurin:21-jre; no local Java needed):
  - Saxon-HE 12.8 from the KoSIT validator jar runs the Schematron XSLTs (rule sets cen-cii, ferd-*, xr-cii,
    cen-ubl, xr-ubl) through eng/oracle/run-rules.xsl: one JVM per rule set for all selected corpora.
    The rule sets ferd-* are Factur-X 1.09.2 and ferd-1.10-* Factur-X 1.10; the latter run only over the corpora
    that name them (cii-facturx-1.10* and *-facturx-1.10).
  - The KoSIT validator 1.6.3 with the official XRechnung configuration (rule set kosit): one JVM for all documents.
  - Mustang-CLI --action validate over the CII documents of the committed corpora: 2.26.0 as a cross-check of the
    rule sets ferd-*, 2.27.0 of ferd-1.10-*. The comparison is printed. For the corpora cii-facturx-1.10*, the
    verdict of each Mustang version is also written (rule sets mustang-2.26.0 and mustang-2.27.0).

Expectation file format (UTF-8, LF): comment lines start with '#', then tab-separated lines
  <file name> <rule set> <kind> <id> <flag> <location>
kind run (id = number of hits), hit (id, flag, normalised location), abort (id = error code or ?), for the
rule set kosit: kind kosit, id accept|reject|no-scenario|error, flag = scenario name, location xsd-valid|xsd-invalid,
and for the rule sets mustang-*: kind mustang, id valid|invalid, flag = profile, location xsd-valid|xsd-invalid.
Lines are sorted; duplicates stay. Only IDs, flags and locations are written, never message texts.
"""

import argparse
import collections
import concurrent.futures
import datetime
import hashlib
import os
import re
import shutil
import subprocess
import sys
import time
import xml.etree.ElementTree as ET
import zipfile
from dataclasses import dataclass, field
from pathlib import Path, PurePosixPath

REPO = Path(__file__).resolve().parents[2]
WORK = REPO / ".tools" / "oracle" / "work"
IMAGE = "eclipse-temurin:21-jre"
CONTAINER_REPO = PurePosixPath("/w")
CONTAINER_WORK = PurePosixPath("/work")

KOSIT_JAR = ".tools/oracle/kosit/validator-1.6.3-standalone.jar"
KOSIT_CONFIG = ".tools/oracle/kosit/config"
KOSIT_SCENARIOS = KOSIT_CONFIG + "/scenarios.xml"
MUSTANG_JAR = ".tools/oracle/mustang/Mustang-CLI-2.26.0.jar"
FERD = ".tools/oracle/mustang/res/xslt/ZF_250"
MUSTANG_110_JAR = ".tools/oracle/mustang/Mustang-CLI-2.27.0.jar"
FERD_110 = ".tools/oracle/mustang/res-2.27.0/xslt/ZF_260"
DRIVER = "eng/oracle/run-rules.xsl"


@dataclass(frozen=True)
class PeppolLayer:
    release: str
    name: str
    source: str
    digest: str


PEPPOL_LAYERS = {
    "peppol-cen-ubl": PeppolLayer("3.0.22", "cen-ubl", "CEN-EN16931-UBL.sch",
                                  "268d4f7a2688676695e6c69cba6fba69a6802604fee12cb544a6b30ff09555a3"),
    "peppol-ubl": PeppolLayer("3.0.22", "peppol-ubl", "PEPPOL-EN16931-UBL.sch",
                              "f637444fab75a6da7e5004f94a6de8e71383ef5658dafe6c68925103b17ea148"),
    "peppol-3.1.0-cen-ubl": PeppolLayer("3.1.0", "cen-ubl", "CEN-EN16931-UBL.sch",
                                        "a292cf3f33688432e37aa66da1d03aaacb4eaecbdd8ad6040f30e6310d4634d5"),
    "peppol-3.1.0-ubl": PeppolLayer("3.1.0", "peppol-ubl", "PEPPOL-EN16931-UBL.sch",
                                    "6436303f7a2c1a4bf5eddd5c89fb0c60e2d563cd725f2ab12b2fd5ad98680ad6"),
}
ISO_COMPILER = {
    "iso_svrl_for_xslt2.xsl": "a3a497c2e792700575111bce2bc646c435edc5296334c16a29fc7a114c2fa951",
    "iso_schematron_skeleton_for_saxon.xsl": "3fa57d52a633d2f73214e85f22005a40db3a6c9f7d7917c73e3ed5a6973c0787",
}

CII, UBL = "cii", "ubl"

# Rule set name -> (syntax, stylesheet relative to the repository, origin)
RULESETS = {
    "cen-cii": (CII, KOSIT_CONFIG + "/resources/cii/16b/xsl/EN16931-CII-validation.xsl",
                "CEN EN 16931 1.3.16, KoSIT configuration XRechnung 3.0.2 (2026-08-31)"),
    "ferd-minimum": (CII, FERD + "/FACTUR-X_MINIMUM.xslt", "FeRD/Factur-X 1.09.2 MINIMUM, Mustang-CLI 2.26.0"),
    "ferd-basic-wl": (CII, FERD + "/FACTUR-X_BASIC-WL.xslt", "FeRD/Factur-X 1.09.2 BASIC WL, Mustang-CLI 2.26.0"),
    "ferd-basic": (CII, FERD + "/FACTUR-X_BASIC.xslt", "FeRD/Factur-X 1.09.2 BASIC, Mustang-CLI 2.26.0"),
    "ferd-en16931": (CII, FERD + "/FACTUR-X_EN16931.xslt", "FeRD/Factur-X 1.09.2 EN 16931, Mustang-CLI 2.26.0"),
    "ferd-extended": (CII, FERD + "/FACTUR-X_EXTENDED.xslt", "FeRD/Factur-X 1.09.2 EXTENDED, Mustang-CLI 2.26.0"),
    "xr-cii": (CII, KOSIT_CONFIG + "/resources/xrechnung/3.0.2/xsl/XRechnung-CII-validation.xsl",
               "XRechnung 3.0.2 Schematron 2.6.0, KoSIT configuration XRechnung 3.0.2 (2026-08-31)"),
    "cen-ubl": (UBL, KOSIT_CONFIG + "/resources/ubl/2.1/xsl/EN16931-UBL-validation.xsl",
                "CEN EN 16931 1.3.16, KoSIT configuration XRechnung 3.0.2 (2026-08-31)"),
    "xr-ubl": (UBL, KOSIT_CONFIG + "/resources/xrechnung/3.0.2/xsl/XRechnung-UBL-validation.xsl",
               "XRechnung 3.0.2 Schematron 2.6.0, KoSIT configuration XRechnung 3.0.2 (2026-08-31)"),
}
for key, layer in PEPPOL_LAYERS.items():
    RULESETS[key] = (UBL, f".tools/oracle/work/saxon/{key}.xsl", f"OpenPeppol {layer.release}, {layer.source}")

# Factur-X profile: (rule set suffix, file name part, display name, specification identifiers)
PROFILES = [
    ("minimum", "MINIMUM", "MINIMUM", ("urn:factur-x.eu:1p0:minimum", "urn:zugferd.de:2p0:minimum")),
    ("basic-wl", "BASIC-WL", "BASIC WL", ("urn:factur-x.eu:1p0:basicwl", "urn:zugferd.de:2p0:basicwl")),
    ("basic", "BASIC", "BASIC", ("urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic",
                                 "urn:cen.eu:en16931:2017#compliant#urn:zugferd.de:2p0:basic")),
    ("en16931", "EN16931", "EN 16931", ("urn:cen.eu:en16931:2017",)),
    ("extended", "EXTENDED", "EXTENDED", ("urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended",
                                          "urn:cen.eu:en16931:2017#conformant#urn:zugferd.de:2p0:extended")),
]
FERD_RULESETS = tuple(f"ferd-{suffix}" for suffix, _, _, _ in PROFILES)
FERD_110_RULESETS = tuple(f"ferd-1.10-{suffix}" for suffix, _, _, _ in PROFILES)
# The Factur-X 1.10 rule sets run only over the corpora that name them, so the other expectation files stay as they are.
for suffix, part, display, _ in PROFILES:
    RULESETS[f"ferd-1.10-{suffix}"] = (CII, f"{FERD_110}/FACTUR-X_{part}.xslt",
                                       f"FeRD/Factur-X 1.10 {display}, Mustang-CLI 2.27.0")


@dataclass(frozen=True)
class Mustang:
    version: str
    jar: str
    rulesets: tuple  # the rule sets its Schematron messages are compared with, in the order of PROFILES


MUSTANGS = [Mustang("2.26.0", MUSTANG_JAR, FERD_RULESETS), Mustang("2.27.0", MUSTANG_110_JAR, FERD_110_RULESETS)]

ROOTS = {
    "{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}CrossIndustryInvoice": CII,
    "{urn:oasis:names:specification:ubl:schema:xsd:Invoice-2}Invoice": UBL,
    "{urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2}CreditNote": UBL,
}

COMMITTED_EXPECTED = "tests/oracle/expected"
PRIVATE_EXPECTED = ".tools/oracle/expected"  # EUPL-licensed inputs: their expectations are never committed


@dataclass
class Corpus:
    name: str
    inputs: str
    expected: str
    committed: bool  # inputs are checked in (Mustang cross-check runs over these)
    peppol_release: str = ""  # other corpora use the KoSIT configuration
    rulesets: tuple = ()  # only these rule sets, without the KoSIT validator; empty: every rule set of the syntax
    mustang_verdicts: bool = False  # write the verdict of each Mustang version that checks one of the rule sets
    documents: list = field(default_factory=list)  # [(file name, syntax, path)]


CORPORA = [
    Corpus("cii-testdata", "tests/oracle/corpora/cii-testdata", COMMITTED_EXPECTED, True),
    Corpus("cii-random", "tests/oracle/corpora/cii-random", COMMITTED_EXPECTED, True),
    Corpus("ubl-testdata", "tests/oracle/corpora/ubl-testdata", COMMITTED_EXPECTED, True),
    Corpus("ubl-random", "tests/oracle/corpora/ubl-random", COMMITTED_EXPECTED, True),
    # Written by the library itself (tests/Raitung.Ubl.Tests/GeneratedCorpusTests.cs): EN 16931 and XRechnung.
    Corpus("cii-generated", "tests/oracle/corpora/cii-generated", COMMITTED_EXPECTED, True),
    Corpus("ubl-generated", "tests/oracle/corpora/ubl-generated", COMMITTED_EXPECTED, True),
    Corpus("cii-xr-testsuite", ".tools/corpora/cii-xr-testsuite", COMMITTED_EXPECTED, False),
    Corpus("ubl-xr-testsuite", ".tools/corpora/ubl-xr-testsuite", COMMITTED_EXPECTED, False),
    Corpus("cii-xr-mutants", ".tools/corpora/cii-xr-mutants", COMMITTED_EXPECTED, False),
    Corpus("ubl-xr-mutants", ".tools/corpora/ubl-xr-mutants", COMMITTED_EXPECTED, False),
    Corpus("cii-cen-examples", ".tools/corpora/cii-cen-examples", PRIVATE_EXPECTED, False),
    Corpus("ubl-cen-examples", ".tools/corpora/ubl-cen-examples", PRIVATE_EXPECTED, False),
    Corpus("peppol-billing", "tests/oracle/corpora/peppol-billing", COMMITTED_EXPECTED, True, "3.0.22"),
    Corpus("peppol-billing-3.1.0", "tests/oracle/corpora/peppol-billing", COMMITTED_EXPECTED, True, "3.1.0"),
    Corpus("peppol-examples", ".tools/corpora/peppol-examples", PRIVATE_EXPECTED, False, "3.0.22"),
    Corpus("peppol-examples-3.1.0", ".tools/corpora/peppol-examples-3.1.0", PRIVATE_EXPECTED, False, "3.1.0"),
    # Factur-X 1.10 next to 1.09.2: fixtures for what the release changes, with both rule releases and both Mustangs.
    Corpus("cii-facturx-1.10", "tests/oracle/corpora/cii-facturx-1.10", COMMITTED_EXPECTED, True,
           rulesets=FERD_RULESETS + FERD_110_RULESETS, mustang_verdicts=True),
    Corpus("cii-facturx-1.10-receipt", "tests/Raitung.Documents.Tests/Fixtures/factur-x-1.10", COMMITTED_EXPECTED, True,
           rulesets=FERD_RULESETS + FERD_110_RULESETS, mustang_verdicts=True),
    Corpus("cii-facturx-1.10-pricing", "tests/oracle/corpora/cii-facturx-1.10-pricing", COMMITTED_EXPECTED, True,
           rulesets=FERD_RULESETS + FERD_110_RULESETS, mustang_verdicts=True),
    # The committed CII corpora again, with the Factur-X 1.10 rules only.
    Corpus("cii-testdata-facturx-1.10", "tests/oracle/corpora/cii-testdata", COMMITTED_EXPECTED, True,
           rulesets=FERD_110_RULESETS),
    Corpus("cii-random-facturx-1.10", "tests/oracle/corpora/cii-random", COMMITTED_EXPECTED, True,
           rulesets=FERD_110_RULESETS),
    Corpus("cii-generated-facturx-1.10", "tests/oracle/corpora/cii-generated", COMMITTED_EXPECTED, True,
           rulesets=FERD_110_RULESETS),
]

# Error codes that point at the set-up, not at the document: static errors, unreadable resources, fn:transform itself.
INFRASTRUCTURE_ERRORS = ("XTSE", "XPST", "XQST", "FODC", "FOXT", "SXXP", "SXRD", "NODOC", "no-svrl")

LOCATION = re.compile(
    r"^/$|^(/[^/\[\]@()\s]+\[[1-9][0-9]*\])+"
    r"(/(@[^/\[\]@()\s]+|text\(\)\[[1-9][0-9]*\]|comment\(\)\[[1-9][0-9]*\]))?$")
BRACED_NAMESPACE = re.compile(r"Q\{[^}]*\}")
ISO_STEP = re.compile(r"\*:([^\[/]+)\[namespace-uri\(\)='[^']*'\]")
ISO_ATTRIBUTE = re.compile(r"@\*\[local-name\(\)='([^']+)' and namespace-uri\(\)='[^']*'\]")
MUSTANG_ID = re.compile(r"\[ID ([^\]]+)\] from /xslt/")
KOSIT_ROW = re.compile(r"^\|\S*?(\d{5})\.xml\s*\|\s*([YN]?)\s*\|\s*([YN]?)\s*\|\s*([A-Z]+)\s*\|")

REP = "{http://www.xoev.de/de/validator/varl/1}"
SCN = "{http://www.xoev.de/de/validator/framework/1/scenarios}"


class InfrastructureError(Exception):
    pass


def normalize_location(location):
    """SchXslt writes Q{ns}Name[n], the ISO skeleton *:Name[namespace-uri()='ns'][n] and
    @*[local-name()='x' and namespace-uri()='']; all become /Name[n]/@x."""
    location = BRACED_NAMESPACE.sub("", location)
    location = ISO_STEP.sub(r"\1", location)
    return ISO_ATTRIBUTE.sub(r"@\1", location)


def sha256(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def root_syntax(path):
    with open(path, "rb") as stream:
        for _, element in ET.iterparse(stream, events=("start",)):
            return ROOTS.get(element.tag)
    return None


def container_uri(relative):
    return (CONTAINER_REPO / relative).as_uri()


def list_documents(corpus):
    directory = REPO / corpus.inputs
    files = sorted((p for p in directory.iterdir() if p.is_file() and p.suffix.lower() == ".xml"),
                   key=lambda p: p.name)
    documents = []
    for path in files:
        syntax = root_syntax(path)
        if syntax is None:
            raise InfrastructureError(f"{path}: unknown root element")
        documents.append((path.name, syntax, path))
    return documents


def docker(arguments, log):
    command = ["docker", "run", "--rm", "-v", f"{REPO}:{CONTAINER_REPO}:ro", "-v", f"{WORK}:{CONTAINER_WORK}",
               "-w", str(CONTAINER_WORK), IMAGE] + arguments
    with open(log, "w", encoding="utf-8") as out:
        return subprocess.run(command, stdout=out, stderr=subprocess.STDOUT, check=False).returncode


# --- Saxon over the rule sets ---

def compile_peppol(releases):
    """Compile both raw upstream schemas independently of the managed Schematron engine."""
    compiler = WORK / "compiler"
    compiler.mkdir()
    with zipfile.ZipFile(REPO / MUSTANG_JAR) as jar:
        for name, digest in ISO_COMPILER.items():
            contents = jar.read("external/schematron/20100710-xslt2/" + name)
            if hashlib.sha256(contents).hexdigest() != digest:
                raise InfrastructureError(f"unexpected ISO Schematron compiler bytes: {name}")
            (compiler / name).write_bytes(contents)
    for key, layer in PEPPOL_LAYERS.items():
        if layer.release not in releases:
            continue
        source = Path(".tools/rules") / f"peppol-{layer.release}" / layer.source
        if not (REPO / source).is_file() or sha256(REPO / source) != layer.digest:
            raise InfrastructureError(f"{source} is missing or differs from {layer.release}; run just fetch-oracles")
        log = WORK / "saxon" / f"{key}.compile.log"
        code = docker(["java", "-cp", str(CONTAINER_REPO / KOSIT_JAR), "net.sf.saxon.Transform",
                       f"-s:{CONTAINER_REPO / source.as_posix()}",
                       f"-xsl:{CONTAINER_WORK}/compiler/iso_svrl_for_xslt2.xsl",
                       f"-o:{CONTAINER_WORK}/saxon/{key}.xsl", "allow-foreign=true"], log)
        if code:
            raise InfrastructureError(f"compilation of {source} failed; see {log}")


def applies(ruleset, corpus):
    if corpus.rulesets:
        return ruleset in corpus.rulesets
    if ruleset in PEPPOL_LAYERS:
        return corpus.peppol_release == PEPPOL_LAYERS[ruleset].release
    return not corpus.peppol_release and ruleset not in FERD_110_RULESETS


def layer_name(ruleset):
    return PEPPOL_LAYERS[ruleset].name if ruleset in PEPPOL_LAYERS else ruleset


def saxon_task(ruleset, corpora):
    syntax, stylesheet, _ = RULESETS[ruleset]
    jobs = []
    for corpus in corpora:
        if not applies(ruleset, corpus):
            continue
        for name, doc_syntax, path in corpus.documents:
            if doc_syntax == syntax:
                relative = path.relative_to(REPO).as_posix()
                jobs.append("\t".join([corpus.name, ruleset, container_uri(stylesheet), container_uri(relative), name]))
    if not jobs:
        return None
    job_file = WORK / "saxon" / f"{ruleset}.jobs.tsv"
    job_file.write_text("\n".join(jobs) + "\n", encoding="utf-8")

    def run():
        code = docker(["java", "-Xmx2g", "-cp", str(CONTAINER_REPO / KOSIT_JAR), "net.sf.saxon.Transform",
                       f"-xsl:{CONTAINER_REPO / DRIVER}", "-it", f"-o:{CONTAINER_WORK}/saxon/{ruleset}.xml",
                       f"jobs={CONTAINER_WORK}/saxon/{ruleset}.jobs.tsv"],
                      WORK / "saxon" / f"{ruleset}.log")
        if code != 0 or not (WORK / "saxon" / f"{ruleset}.xml").exists():
            raise InfrastructureError(f"Saxon run for {ruleset} failed (exit {code}), see {WORK}/saxon/{ruleset}.log")
        return len(jobs)
    return run


def read_saxon(ruleset, rows, problems):
    """rows: dict (corpus, file) -> list of tuples. Returns per-corpus run/abort counters."""
    tree = ET.parse(WORK / "saxon" / f"{ruleset}.xml")
    aborts_per_corpus = collections.Counter()
    runs_per_corpus = collections.Counter()
    for run in tree.getroot():
        corpus, file = run.get("corpus"), run.get("file")
        runs_per_corpus[corpus] += 1
        abort = run.get("abort")
        target = rows.setdefault((corpus, file), [])
        if abort is not None:
            aborts_per_corpus[corpus] += 1
            if abort.startswith(INFRASTRUCTURE_ERRORS):
                problems.append(f"{ruleset} on {corpus}/{file}: {abort} {run.get('description', '')[:300]}")
            target.append((file, layer_name(ruleset), "abort", abort or "?", "", ""))
            continue
        hits = list(run)
        target.append((file, layer_name(ruleset), "run", str(len(hits)), "", ""))
        for hit in hits:
            location = normalize_location(hit.get("location", ""))
            if not LOCATION.match(location):
                problems.append(f"{ruleset} on {corpus}/{file}: unexpected location {hit.get('location')!r}")
            target.append((file, layer_name(ruleset), "hit", hit.get("id") or "(no id)", hit.get("flag", ""), location))
    for corpus, count in runs_per_corpus.items():
        if count > 1 and aborts_per_corpus[corpus] == count:
            problems.append(f"{ruleset} aborted on every document of {corpus}")


# --- KoSIT validator ---

def stage(documents, directory):
    """Copies the documents to short, unique names (NNNNN.xml). Returns {staged name: (corpus, file)}."""
    directory.mkdir(parents=True)
    mapping = {}
    for index, (corpus, name, path) in enumerate(documents, start=1):
        staged = f"{index:05d}"
        shutil.copyfile(path, directory / f"{staged}.xml")
        mapping[staged] = (corpus, name)
    return mapping


def kosit_task(corpora):
    documents = [(c.name, name, path) for c in corpora for name, _, path in c.documents]
    mapping = stage(documents, WORK / "kosit" / "in")
    (WORK / "kosit" / "out").mkdir(parents=True)

    def run():
        files = sorted(f"{staged}.xml" for staged in mapping)
        # The table on stdout lists every file with its own outcome; UNDEFINED marks a processing error.
        code = docker(["sh", "-c", 'cd kosit/in && exec java -Xmx3g -jar "$@"', "kosit",
                       str(CONTAINER_REPO / KOSIT_JAR), "-s", str(CONTAINER_REPO / KOSIT_SCENARIOS),
                       "-r", str(CONTAINER_REPO / KOSIT_CONFIG), "-o", f"{CONTAINER_WORK}/kosit/out"] + files,
                      WORK / "kosit" / "log.txt")
        reports = list((WORK / "kosit" / "out").glob("*-report.xml"))
        if len(reports) != len(mapping):
            raise InfrastructureError(f"KoSIT validator wrote {len(reports)} reports for {len(mapping)} documents "
                                      f"(exit {code}), see {WORK}/kosit/log.txt")
        return len(mapping)
    return run, mapping


def read_kosit(mapping, rows, problems):
    table = {}
    for line in (WORK / "kosit" / "log.txt").read_text(encoding="utf-8", errors="replace").splitlines():
        match = KOSIT_ROW.match(line)
        if match:
            table[match.group(1)] = match.group(4)
    for staged, (corpus, file) in mapping.items():
        report_file = WORK / "kosit" / "out" / f"{staged}-report.xml"
        if not report_file.exists():
            problems.append(f"KoSIT: no report for {corpus}/{file}")
            continue
        report = ET.parse(report_file).getroot()
        acceptance = table.get(staged)
        if acceptance is None:
            problems.append(f"KoSIT: no result row for {corpus}/{file}")
            continue
        matched = report.find(f"{REP}scenarioMatched")
        if matched is None:
            if report.find(f"{REP}noScenarioMatched") is None:
                problems.append(f"KoSIT: report for {corpus}/{file} has neither a scenario nor noScenarioMatched")
            row = (file, "kosit", "kosit", "no-scenario", "", "")
        else:
            scenario = matched.findtext(f"{SCN}scenario/{SCN}name", "").strip()
            xsd = "xsd-invalid"
            for step in matched.iter(f"{REP}validationStepResult"):
                if step.get("id") == "val-xsd" and step.get("valid") == "true":
                    xsd = "xsd-valid"
            assessment = report.find(f"{REP}assessment")
            accepted = assessment is not None and assessment.find(f"{REP}accept") is not None
            if acceptance == "UNDEFINED":
                outcome = "error"
            else:
                outcome = "accept" if accepted else "reject"
                if (acceptance == "ACCEPTABLE") != accepted:
                    problems.append(f"KoSIT: {corpus}/{file}: table says {acceptance}, report says {outcome}")
            row = (file, "kosit", "kosit", outcome, scenario, xsd)
        rows.setdefault((corpus, file), []).append(row)


# --- Mustang cross-check ---

def mustang_task(mustang, corpora):
    """Runs one Mustang version over the committed CII documents of the corpora that use one of its rule sets."""
    documents = [(c.name, name, path) for c in corpora if c.committed and any(applies(r, c) for r in mustang.rulesets)
                 for name, syntax, path in c.documents if syntax == CII]
    if not documents:
        return None, {}
    work = WORK / f"mustang-{mustang.version}"
    mapping = stage(documents, work / "in")
    (work / "out").mkdir(parents=True)
    script = ('cd "$3/in" && ls | xargs -P "$1" -I{} sh -c '
              '\'java -Xmx1g -jar "$0" --action validate --no-notices --source "{}" '
              '> "../out/{}" 2> "../out/{}.err"; echo "$?" > "../out/{}.exit"\' "$2"')

    def run():
        workers = str(max(2, min(8, (os.cpu_count() or 4) // 2)))
        docker(["sh", "-c", script, "mustang", workers, str(CONTAINER_REPO / mustang.jar), work.name],
               work / "log.txt")
        outputs = list((work / "out").glob("*.xml"))
        if len(outputs) != len(mapping):
            raise InfrastructureError(f"Mustang {mustang.version} wrote {len(outputs)} results for {len(mapping)} documents")
        return len(mapping)
    return run, mapping


def read_mustang(mustang, mapping, corpora, rows, problems):
    """Compares Mustang's Schematron messages (type 4) with the hits of the profile's rule set, and records its
    verdict for the corpora that ask for it. Returns per-corpus counters."""
    result = collections.defaultdict(collections.Counter)
    profiles = {identifier: ruleset for ruleset, (_, _, _, identifiers) in zip(mustang.rulesets, PROFILES)
                for identifier in identifiers}
    verdicts = {c.name for c in corpora if c.mustang_verdicts}
    label = f"Mustang {mustang.version}"
    for staged, (corpus, file) in sorted(mapping.items()):
        counter = result[corpus]
        try:
            root = ET.parse(WORK / f"mustang-{mustang.version}" / "out" / f"{staged}.xml").getroot()
        except ET.ParseError as error:
            problems.append(f"{label}: unreadable result for {corpus}/{file}: {error}")
            continue
        messages = list(root.find("xml/messages")) if root.find("xml/messages") is not None else []
        profile = root.findtext("xml/info/profile", "").strip()
        schema_error = any(m.get("type") == "18" for m in messages)
        if corpus in verdicts:
            status = root.find("summary").get("status") if root.find("summary") is not None else None
            if status not in ("valid", "invalid"):
                problems.append(f"{label}: no verdict for {corpus}/{file}")
                continue
            rows.setdefault((corpus, file), []).append(
                (file, f"mustang-{mustang.version}", "mustang", status, profile,
                 "xsd-invalid" if schema_error else "xsd-valid"))
        if schema_error:
            counter["schema error"] += 1
            continue
        ruleset = profiles.get(profile)
        if ruleset is None:
            counter["other profile"] += 1
            continue
        found = collections.Counter()
        for message in messages:
            if message.get("type") == "4":
                match = MUSTANG_ID.search(message.text or "")
                found[(match.group(1) if match else "(no id)", normalize_location(message.get("location", "")))] += 1
        saxon = rows.get((corpus, file), [])
        if any(r[1] == ruleset and r[2] == "abort" for r in saxon):
            counter["disagree"] += 1
            print(f"  {label} vs {ruleset}: {corpus}/{file}: the XSLT aborted, Mustang did not")
            continue
        oracle = collections.Counter((r[3], r[5]) for r in saxon if r[1] == ruleset and r[2] == "hit")
        if found == oracle:
            counter["agree"] += 1
        else:
            counter["disagree"] += 1
            print(f"  {label} vs {ruleset}: {corpus}/{file}: only Mustang {dict(found - oracle)}, "
                  f"only XSLT {dict(oracle - found)}")
    return result


# --- Expectation files ---

def corpus_digest(corpus):
    digest = hashlib.sha256()
    for name, _, path in corpus.documents:
        digest.update(name.encode("utf-8") + b"\0" + hashlib.sha256(path.read_bytes()).digest())
    return digest.hexdigest()


def header(corpus, generated):
    syntaxes = sorted({syntax for _, syntax, _ in corpus.documents})
    lines = [
        f"# Oracle expectations for the corpus {corpus.name}: {len(corpus.documents)} documents in {corpus.inputs}/",
        f"# Input digest (sha256 over file names and contents): {corpus_digest(corpus)}",
        "# Generated by eng/oracle/refresh.sh. Do not edit. Only rule IDs, flags and locations are recorded.",
        f"# Saxon-HE 12.8 from {KOSIT_JAR} via {DRIVER}, Docker image {IMAGE}.",
    ]
    for name, (syntax, stylesheet, origin) in RULESETS.items():
        if syntax in syntaxes and applies(name, corpus):
            lines.append(f"# Rule set {layer_name(name)}: {stylesheet} (sha256 {sha256(REPO / stylesheet)}; {origin})")
    if corpus.rulesets:
        for mustang in MUSTANGS:
            if corpus.mustang_verdicts and any(applies(r, corpus) for r in mustang.rulesets):
                lines.append(f"# Rule set mustang-{mustang.version}: Mustang-CLI {mustang.version} --action validate "
                             f"--no-notices, {mustang.jar} (sha256 {sha256(REPO / mustang.jar)}); id = verdict, "
                             "flag = profile, location = result of the XSD step")
    elif corpus.peppol_release:
        for layer in PEPPOL_LAYERS.values():
            if layer.release == corpus.peppol_release:
                lines.append(f"# Source {layer.name}: {layer.source} (sha256 {layer.digest})")
        lines.append("# ISO Schematron 20100710-xslt2 from Mustang 2.26.0, allow-foreign=true: "
                     + ", ".join(f"{name} (sha256 {digest})" for name, digest in ISO_COMPILER.items()))
    else:
        lines.append(f"# Rule set kosit: KoSIT validator 1.6.3, -s {KOSIT_SCENARIOS} (sha256 "
                     f"{sha256(REPO / KOSIT_SCENARIOS)}) -r {KOSIT_CONFIG}; id = recommendation, flag = scenario, "
                     "location = result of the XSD step")
    kinds = "# Kinds: run (id = number of hits), hit, abort (id = error code)"
    if corpus.rulesets:
        lines.append(kinds + (", mustang." if corpus.mustang_verdicts else "."))
    else:
        lines.append(kinds + ("." if corpus.peppol_release else ", kosit."))
    lines.append(f"# Generated: {generated}")
    lines.append("# " + "\t".join(["file", "ruleset", "kind", "id", "flag", "location"]))
    return lines


def write_expectations(corpus, rows):
    body = sorted(row for (name, _), entries in rows.items() if name == corpus.name for row in entries)
    for row in body:
        if any("\t" in value or "\n" in value for value in row):
            raise InfrastructureError(f"{corpus.name}: a value contains a tab or line break: {row!r}")
    target = REPO / corpus.expected / f"{corpus.name}.tsv"
    today = datetime.date.today().isoformat()
    lines = header(corpus, today) + ["\t".join(row) for row in body]
    text = "\n".join(lines) + "\n"
    if target.exists():
        old = target.read_text(encoding="utf-8")
        strip = lambda t: [l for l in t.splitlines() if not l.startswith("# Generated: ")]  # noqa: E731
        if strip(old) == strip(text):
            return target, False
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_bytes(text.encode("utf-8"))
    return target, True


def summarize(corpus, rows, mustang):
    entries = [row for (name, _), items in rows.items() if name == corpus.name for row in items]
    kinds = collections.Counter(row[2] for row in entries)
    kosit = collections.Counter(row[3] for row in entries if row[2] == "kosit")
    rulesets = sorted({row[1] for row in entries if row[2] not in ("kosit", "mustang")})
    parts = [f"{len(corpus.documents)} files", f"{len(rulesets)} rule sets", f"{kinds['run']} runs",
             f"{kinds['hit']} hits", f"{kinds['abort']} aborts"]
    if kosit:
        parts.append("KoSIT " + ", ".join(f"{key} {kosit[key]}" for key in ("accept", "reject", "no-scenario", "error")
                                          if kosit[key] or key in ("accept", "reject")))
    for version, counters in mustang.items():
        if corpus.name in counters:
            counter = counters[corpus.name]
            comparable = counter["agree"] + counter["disagree"]
            parts.append(f"Mustang {version} agrees {counter['agree']}/{comparable}"
                         + "".join(f", {key} {counter[key]}" for key in ("other profile", "schema error") if counter[key]))
    return f"{corpus.name}: " + ", ".join(parts)


def parse_args(argv):
    parser = argparse.ArgumentParser(prog="refresh.sh", description=__doc__.split("\n")[0])
    parser.add_argument("corpus", nargs="*", help="corpora to refresh (default: all whose inputs exist)")
    parser.add_argument("--jobs", type=int, default=max(2, min(10, os.cpu_count() or 4)),
                        help="parallel Docker containers")
    parser.add_argument("--no-mustang", action="store_true",
                        help="skip the Mustang cross-check and omit corpora requiring Mustang verdicts by default")
    args = parser.parse_args(argv)

    known = {c.name: c for c in CORPORA}
    unknown = [name for name in args.corpus if name not in known]
    if unknown:
        parser.error(f"unknown corpus {', '.join(unknown)}; known: {', '.join(known)}")
    selected = [known[name] for name in args.corpus] if args.corpus else \
        [c for c in CORPORA if (REPO / c.inputs).is_dir() and any((REPO / c.inputs).iterdir())]
    if args.no_mustang:
        required = [c.name for c in selected if c.mustang_verdicts]
        if required:
            if args.corpus:
                parser.error(f"cannot use --no-mustang with {', '.join(required)} (Mustang verdicts required)")
            print(f"refresh: --no-mustang skips {', '.join(required)} (Mustang verdicts required)", file=sys.stderr)
            selected = [c for c in selected if not c.mustang_verdicts]
    return args, selected


def main(argv):
    args, selected = parse_args(argv)
    missing = [c.name for c in selected if not (REPO / c.inputs).is_dir()]
    if missing:
        print(f"refresh: inputs missing for {', '.join(missing)} (run eng/fetch-test-inputs.sh)", file=sys.stderr)
        return 2
    regular = [c for c in selected if not c.peppol_release and not c.rulesets]
    tools = [KOSIT_JAR, MUSTANG_JAR, DRIVER]
    if regular:
        tools.append(KOSIT_SCENARIOS)
    tools.extend(rule[1] for key, rule in RULESETS.items()
                 if key not in PEPPOL_LAYERS and any(applies(key, c) for c in selected))
    if not args.no_mustang:
        tools.extend(m.jar for m in MUSTANGS if any(applies(r, c) for c in selected for r in m.rulesets))
    for tool in tools:
        if not (REPO / tool).exists():
            print(f"refresh: {tool} is missing (run eng/oracle/fetch-oracles.sh)", file=sys.stderr)
            return 2
    if shutil.which("docker") is None:
        print("refresh: docker is not on the PATH", file=sys.stderr)
        return 2

    started = time.monotonic()
    try:
        for corpus in selected:
            corpus.documents = list_documents(corpus)
        print("Corpora: " + ", ".join(f"{c.name} ({len(c.documents)})" for c in selected))
        if WORK.exists():
            shutil.rmtree(WORK)
        (WORK / "saxon").mkdir(parents=True)
        if any(c.peppol_release for c in selected):
            compile_peppol({c.peppol_release for c in selected if c.peppol_release})

        tasks = {}
        for ruleset in RULESETS:
            task = saxon_task(ruleset, selected)
            if task:
                tasks[ruleset] = task
        kosit_mapping = {}
        if regular:
            kosit_run, kosit_mapping = kosit_task(regular)
            tasks["kosit"] = kosit_run
        mustang_mappings = {}
        if not args.no_mustang:
            for version in MUSTANGS:
                mustang_run, mapping = mustang_task(version, selected)
                if mustang_run:
                    tasks[f"mustang-{version.version}"] = mustang_run
                    mustang_mappings[version.version] = mapping

        failures = []
        with concurrent.futures.ThreadPoolExecutor(max_workers=args.jobs) as pool:
            futures = {pool.submit(task): name for name, task in tasks.items()}
            for future in concurrent.futures.as_completed(futures):
                name = futures[future]
                try:
                    count = future.result()
                    print(f"  {name}: {count} documents, {time.monotonic() - started:.0f} s")
                except InfrastructureError as error:
                    failures.append(str(error))
        if failures:
            raise InfrastructureError("; ".join(failures))

        rows, problems = {}, []
        for ruleset in RULESETS:
            if ruleset in tasks:
                read_saxon(ruleset, rows, problems)
        if kosit_mapping:
            read_kosit(kosit_mapping, rows, problems)
        mustang = {version.version: read_mustang(version, mustang_mappings[version.version], selected, rows, problems)
                   for version in MUSTANGS if version.version in mustang_mappings}
        if problems:
            for problem in problems:
                print("refresh: " + problem, file=sys.stderr)
            raise InfrastructureError(f"{len(problems)} problems, no expectation file written")

        for corpus in selected:
            target, changed = write_expectations(corpus, rows)
            print(summarize(corpus, rows, mustang))
            print(f"  {'wrote' if changed else 'unchanged'} {target.relative_to(REPO)}")
    except InfrastructureError as error:
        print(f"refresh: infrastructure failure: {error}", file=sys.stderr)
        return 1
    print(f"Done in {time.monotonic() - started:.0f} s.")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
