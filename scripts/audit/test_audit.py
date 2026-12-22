"""Tests for audit.py against real reports in tests/fixtures/audit/ (a clean run of this repo and one vulnerable
package each, Newtonsoft.Json 12.0.1 and minimist 1.2.5; grype-parser.json is a Grype report cut down to the fields
audit.py reads; npm-production-picomatch.json is the admin UI's production audit of 2026-11-18). Standard library only:

    python3 -I -m unittest discover -s scripts/audit -v
"""

import json
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
FIXTURES = ROOT / "tests" / "fixtures" / "audit"
SCRIPT = Path(__file__).resolve().parent / "audit.py"
GHSA = "GHSA-xvch-5gv4-984h"

# The check verify.yml's backend job ran inline before audit.py, kept here to show both agree on the fixtures.
OLD_DOTNET = (
    "import json, os; d=json.load(open(os.path.join(os.environ['RUNNER_TEMP'], 'kalla-package-audit.json'))); "
    "p=[p for x in d.get('projects',[]) for f in x.get('frameworks',[]) for k in ('topLevelPackages',"
    "'transitivePackages') for p in f.get(k,[]) if p.get('vulnerabilities')]; "
    "assert not p, 'Vulnerable .NET dependencies detected'"
)


def run(*args: str) -> subprocess.CompletedProcess[str]:
    argv = [sys.executable, "-I", str(SCRIPT), *args]
    return subprocess.run(argv, capture_output=True, text=True, check=False)  # noqa: S603


class Temp(unittest.TestCase):
    def setUp(self) -> None:
        self.dir = Path(self.enterContext(tempfile.TemporaryDirectory()))

    def write(self, name: str, text: str) -> str:
        path = self.dir / name
        path.write_text(text, encoding="utf-8")
        return str(path)


class DotnetTests(Temp):
    def test_clean_report_passes(self) -> None:
        result = run("dotnet", str(FIXTURES / "dotnet-clean.json"))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout, "")

    def test_vulnerable_top_level_package_fails(self) -> None:
        result = run("dotnet", str(FIXTURES / "dotnet-vulnerable.json"))
        self.assertEqual(result.returncode, 1)
        self.assertIn("Vulnerable .NET dependencies detected", result.stderr)
        self.assertIn(
            "Example.csproj (net10.0): Newtonsoft.Json 12.0.1 (top-level): High "
            "https://github.com/advisories/GHSA-5crp-9r3c-p9vr",
            result.stdout,
        )

    def test_vulnerable_transitive_package_fails(self) -> None:
        report = json.loads((FIXTURES / "dotnet-vulnerable.json").read_text(encoding="utf-8"))
        framework = report["projects"][0]["frameworks"][0]
        framework["transitivePackages"] = framework.pop("topLevelPackages")
        result = run("dotnet", self.write("transitive.json", json.dumps(report)))
        self.assertEqual(result.returncode, 1)
        self.assertIn("Newtonsoft.Json 12.0.1 (transitive)", result.stdout)

    def test_error_in_report_fails(self) -> None:
        report = {"version": 1, "projects": [], "problems": [{"level": "error", "text": "No assets file was found"}]}
        result = run("dotnet", self.write("problems.json", json.dumps(report)))
        self.assertEqual(result.returncode, 1)
        self.assertIn("reported 1 error(s)", result.stderr)

    def test_agrees_with_the_old_inline_check(self) -> None:
        for name, expected in (("dotnet-clean.json", 0), ("dotnet-vulnerable.json", 1)):
            with self.subTest(name):
                self.write("kalla-package-audit.json", (FIXTURES / name).read_text(encoding="utf-8"))
                env = {**os.environ, "RUNNER_TEMP": str(self.dir)}
                argv = [sys.executable, "-I", "-c", OLD_DOTNET]
                old = subprocess.run(argv, env=env, capture_output=True, check=False)  # noqa: S603
                self.assertEqual(old.returncode, expected)
                self.assertEqual(run("dotnet", str(FIXTURES / name)).returncode, expected)

    def test_summary(self) -> None:
        summary = self.write("summary.md", "")
        run("dotnet", str(FIXTURES / "dotnet-clean.json"), "--summary", summary)
        run("dotnet", str(FIXTURES / "dotnet-vulnerable.json"), "--summary", summary)
        text = Path(summary).read_text(encoding="utf-8")
        self.assertIn(
            "### .NET packages (21 projects, top-level and transitive packages)\n\nNo vulnerable packages.", text
        )
        self.assertIn("- Example.csproj (net10.0): Newtonsoft.Json 12.0.1 (top-level): High", text)


class NpmTests(Temp):
    def npm(self, report: str, exceptions: str = "", today: str = "2026-11-01", *extra: str):
        exceptions_file = self.write("exceptions.txt", exceptions)
        return run("npm", str(FIXTURES / report), "--exceptions", exceptions_file, "--today", today, *extra)

    def test_clean_report_passes(self) -> None:
        result = self.npm("npm-clean.json")
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_advisory_without_exception_fails(self) -> None:
        result = self.npm("npm-vulnerable.json")
        self.assertEqual(result.returncode, 1)
        self.assertIn(f"{GHSA}: minimist (critical): FAILS", result.stdout)
        self.assertIn(f"1 advisory(ies) without a current exception: {GHSA}", result.stderr)

    def test_current_exception_passes_through_its_last_day(self) -> None:
        for today in ("2026-11-01", "2026-11-14"):
            with self.subTest(today):
                result = self.npm("npm-vulnerable.json", f"# note\n{GHSA} 2026-11-14 dev-only\n", today)
                self.assertEqual(result.returncode, 0, result.stderr)
                self.assertIn(f"{GHSA}: minimist (critical): excepted until 2026-11-14", result.stdout)

    def test_expired_exception_fails(self) -> None:
        result = self.npm("npm-vulnerable.json", f"{GHSA} 2026-10-31 dev-only, fix not 7 days old\n")
        self.assertEqual(result.returncode, 1)
        self.assertIn(f"{GHSA}: minimist (critical): FAILS", result.stdout)
        self.assertIn("1 advisory(ies) without a current exception", result.stderr)

    def test_exception_for_another_advisory_does_not_apply(self) -> None:
        result = self.npm("npm-vulnerable.json", "GHSA-aaaa-bbbb-cccc 2027-01-01 another package\n")
        self.assertEqual(result.returncode, 1)

    def test_malformed_exception_fails(self) -> None:
        for line in (f"{GHSA} 2026-11-14", f"{GHSA} 14/11/2026 reason", "CVE-2021-44906 2026-11-14 reason"):
            with self.subTest(line):
                result = self.npm("npm-clean.json", line + "\n")
                self.assertEqual(result.returncode, 1)
                self.assertIn("expected '<GHSA id> <YYYY-MM-DD> <reason>'", result.stderr)

    def test_error_report_fails(self) -> None:
        path = self.write("error.json", json.dumps({"error": {"code": "ENOLOCK", "summary": "no lockfile"}}))
        result = run("npm", path, "--exceptions", self.write("exceptions.txt", ""))
        self.assertEqual(result.returncode, 1)
        self.assertIn("npm audit gave no report: {'code': 'ENOLOCK'", result.stderr)

    def test_repository_exceptions_file_parses(self) -> None:
        result = run("npm", str(FIXTURES / "npm-clean.json"))
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_summary(self) -> None:
        summary = self.write("summary.md", "")
        self.npm("npm-clean.json", "", "2026-11-01", "--summary", summary)
        self.npm("npm-vulnerable.json", "", "2026-11-01", "--summary", summary)
        text = Path(summary).read_text(encoding="utf-8")
        self.assertIn("### npm audit, all dependencies (317 packages)\n\nNo advisories.", text)
        self.assertIn(f"### npm audit, all dependencies (1 packages)\n\n- {GHSA}: minimist (critical): FAILS", text)


class GrypeTests(Temp):
    REPORT = f"parser={FIXTURES / 'grype-parser.json'}"
    FFMPEG = "CVE-2026-52296 parser ffmpeg {day} FFmpeg in the opencv wheel, unreachable\n"
    PYTHON = "CVE-2026-115557 parser python {day} test\n"

    def grype(self, exceptions: str, *extra: str) -> subprocess.CompletedProcess[str]:
        path = self.write("exceptions.txt", exceptions)
        return run("grype", self.REPORT, "--exceptions", path, "--today", "2026-11-17", *extra)

    def test_fixable_high_or_critical_without_exception_fails(self) -> None:
        result = self.grype(self.FFMPEG.format(day="2026-12-17"))
        self.assertEqual(result.returncode, 1)
        self.assertIn("CVE-2026-115557 Critical python 3.12.15 -> 3.12.16", result.stdout)
        self.assertNotIn("CVE-2026-52296 High", result.stdout)
        self.assertIn("in parser: bump", result.stderr)

    def test_unfixed_and_lower_findings_never_fail(self) -> None:
        result = self.grype(self.FFMPEG.format(day="2026-12-17") + self.PYTHON.format(day="2026-11-17"))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("parser: 2 critical, 1 high (0 failing, 2 excepted)", result.stdout)
        self.assertNotIn("::warning::", result.stdout)

    def test_expired_exception_fails_and_warns(self) -> None:
        result = self.grype(self.FFMPEG.format(day="2026-11-16") + self.PYTHON.format(day="2026-12-17"))
        self.assertEqual(result.returncode, 1)
        self.assertIn("CVE-2026-52296 High ffmpeg 8.1.2 -> 9.0", result.stdout)
        warning = "::warning::image scan exception CVE-2026-52296 (parser, ffmpeg) expired on 2026-11-16"
        self.assertIn(warning, result.stdout)

    def test_exception_applies_only_to_its_image_and_package(self) -> None:
        other = "CVE-2026-52296 renderer ffmpeg 2026-12-17 x\nCVE-2026-52296 parser libavcodec 2026-12-17 x\n"
        result = self.grype(other + self.PYTHON.format(day="2026-12-17"))
        self.assertEqual(result.returncode, 1)
        self.assertIn("CVE-2026-52296 High ffmpeg", result.stdout)

    def test_unused_exception_warns_for_a_scanned_image_only(self) -> None:
        unused = "CVE-2026-1 parser openssl 2026-12-17 x\nCVE-2026-2 renderer openssl 2026-12-17 x\n"
        result = self.grype(self.FFMPEG.format(day="2026-12-17") + self.PYTHON.format(day="2026-12-17") + unused)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("::warning::image scan exception CVE-2026-1 (parser, openssl) matched no finding", result.stdout)
        self.assertNotIn("CVE-2026-2", result.stdout)

    def test_malformed_exception_fails(self) -> None:
        result = self.grype("CVE-2026-52296 parser ffmpeg 17.12.2026 reason\n")
        self.assertEqual(result.returncode, 1)
        self.assertIn("expected '<id> <image> <package> <YYYY-MM-DD> <reason>'", result.stderr)

    def test_repository_exceptions_file_parses(self) -> None:
        result = run("grype", self.REPORT, "--today", "2026-11-17")
        self.assertNotIn("expected", result.stderr)

    def test_summary(self) -> None:
        summary = self.write("summary.md", "")
        self.grype(self.FFMPEG.format(day="2026-12-17"), "--summary", summary, "--title", ", release 0.7.0")
        text = Path(summary).read_text(encoding="utf-8")
        self.assertIn("### Image scan, release 0.7.0", text)
        self.assertIn("| parser | 2 | 1 | 1 | 1 | 1 |", text)
        self.assertIn("<details><summary>parser: High and Critical with a fix</summary>", text)


class NpmProductionTests(Temp):
    REPORT = str(FIXTURES / "npm-production-picomatch.json")
    PICOMATCH = "GHSA-fc5q-39xc-vjpf picomatch {day} vue-router's build-time plugin only\n"

    def modules(self, *packages: str) -> str:
        sources = ["../src/main.ts"] + [f"../node_modules/{p}/dist/index.js" for p in packages]
        directory = self.dir / "modules" / "assets"
        directory.mkdir(parents=True, exist_ok=True)
        (directory / "index.js.map").write_text(json.dumps({"version": 3, "sources": sources}), encoding="utf-8")
        return str(self.dir / "modules")

    def prod(self, exceptions: str, modules: str, *extra: str) -> subprocess.CompletedProcess[str]:
        path = self.write("prod-exceptions.txt", exceptions)
        args = [self.REPORT, "--modules", modules, "--exceptions", path, "--today", "2026-11-18", *extra]
        return run("npm-production", *args)

    def test_advisory_without_exception_fails(self) -> None:
        result = self.prod("", self.modules("vue-router", "@vue/shared"))
        self.assertEqual(result.returncode, 1)
        self.assertIn("GHSA-fc5q-39xc-vjpf: picomatch (high): FAILS", result.stdout)

    def test_current_exception_for_a_package_outside_the_bundle_passes(self) -> None:
        result = self.prod(self.PICOMATCH.format(day="2026-11-18"), self.modules("vue-router", "@vue/shared"))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("excepted until 2026-11-18, not in the bundle", result.stdout)

    def test_exception_for_a_bundled_package_fails(self) -> None:
        result = self.prod(self.PICOMATCH.format(day="2026-12-18"), self.modules("vue-router", "picomatch"))
        self.assertEqual(result.returncode, 1)
        self.assertIn("FAILS: excepted, but the package is in the bundle", result.stdout)

    def test_expired_exception_fails_and_warns(self) -> None:
        result = self.prod(self.PICOMATCH.format(day="2026-11-17"), self.modules("vue-router"))
        self.assertEqual(result.returncode, 1)
        self.assertIn("::warning::npm production exception GHSA-fc5q-39xc-vjpf (picomatch) expired", result.stdout)

    def test_unused_exception_warns(self) -> None:
        unused = "GHSA-aaaa-bbbb-cccc minimist 2026-12-18 x\n"
        result = self.prod(self.PICOMATCH.format(day="2026-12-18") + unused, self.modules("vue-router"))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn(
            "::warning::npm production exception GHSA-aaaa-bbbb-cccc (minimist) matched no advisory", result.stdout
        )

    def test_no_source_maps_fails(self) -> None:
        (self.dir / "empty").mkdir()
        result = self.prod(self.PICOMATCH.format(day="2026-12-18"), str(self.dir / "empty"))
        self.assertEqual(result.returncode, 1)
        self.assertIn("no source maps below", result.stderr)

    def test_malformed_exception_fails(self) -> None:
        result = self.prod("GHSA-fc5q-39xc-vjpf 2026-12-18 no package\n", self.modules("vue-router"))
        self.assertEqual(result.returncode, 1)
        self.assertIn("expected '<GHSA id> <package> <YYYY-MM-DD> <reason>'", result.stderr)

    def test_production_exception_applies_to_the_all_dependencies_audit(self) -> None:
        prod = self.write("prod-exceptions.txt", self.PICOMATCH.format(day="2026-12-18"))
        dev = self.write("dev-exceptions.txt", "")
        args = ["--exceptions", dev, "--production-exceptions", prod, "--today", "2026-11-18"]
        result = run("npm", self.REPORT, *args)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("GHSA-fc5q-39xc-vjpf: picomatch (high): excepted until 2026-12-18", result.stdout)

    def test_repository_exceptions_file_parses(self) -> None:
        # The file may hold no exception (picomatch's went when its advisory was withdrawn): then the fixture's advisory
        # fails, and what this shows is that no line of the file is malformed.
        result = run("npm-production", self.REPORT, "--modules", self.modules("vue-router"), "--today", "2026-11-18")
        self.assertNotIn("expected", result.stderr)


class PipTests(Temp):
    EXCEPTION = "CVE-2026-1 pillow {day} not reached\n"

    def pip(
        self, exceptions: str, fixed: tuple[str, ...] = (), report: dict | None = None, status: int = 1
    ) -> subprocess.CompletedProcess[str]:
        vuln = {"id": "GHSA-aaaa-bbbb-cccc", "aliases": ["CVE-2026-1"], "fix_versions": list(fixed), "description": "x"}
        packages = [
            {"name": "Pillow", "version": "13.0.0", "vulns": [vuln]},
            {"name": "numpy", "version": "2.0.0", "vulns": []},
            {"name": "torch", "skip_reason": "not found on PyPI"},
        ]
        path = self.write("pip.json", json.dumps(report if report is not None else {"dependencies": packages}))
        args = ["--status", str(status), "--exceptions", self.write("e.txt", exceptions), "--today", "2026-12-22"]
        return run("pip", path, *args)

    def test_advisory_without_exception_fails(self) -> None:
        result = self.pip("")
        self.assertEqual(result.returncode, 1)
        self.assertIn("GHSA-aaaa-bbbb-cccc: pillow 13.0.0 (fixed in: none): FAILS", result.stdout)
        self.assertIn("torch: not audited", result.stdout)

    def test_current_exception_by_an_alias_passes(self) -> None:
        result = self.pip(self.EXCEPTION.format(day="2026-12-22"))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("excepted until 2026-12-22, no fixed version", result.stdout)

    def test_expired_exception_fails(self) -> None:
        result = self.pip(self.EXCEPTION.format(day="2026-12-21"))
        self.assertEqual(result.returncode, 1)
        self.assertIn("FAILS: its exception ended 2026-12-21", result.stdout)

    def test_exception_ends_when_there_is_a_fixed_version(self) -> None:
        result = self.pip(self.EXCEPTION.format(day="2027-01-31"), fixed=("13.0.1",))
        self.assertEqual(result.returncode, 1)
        self.assertIn("FAILS: excepted, but there is a fixed version", result.stdout)

    def test_exception_for_another_package_does_not_apply_and_warns(self) -> None:
        result = self.pip("CVE-2026-1 numpy 2027-01-31 x\n")
        self.assertEqual(result.returncode, 1)
        self.assertIn("::warning::pip exception CVE-2026-1 (numpy) matched no advisory", result.stdout)

    def test_no_report_fails(self) -> None:
        for status in (0, 1):
            self.assertEqual(self.pip("", report={"dependencies": []}, status=status).returncode, 1)
            self.assertEqual(self.pip("", report={}, status=status).returncode, 1)
            result = run("pip", str(self.dir / "missing.json"), "--status", str(status))
            self.assertEqual(result.returncode, 1)
            self.assertIn("gave no report", result.stderr)

    def test_exit_code_that_disagrees_with_the_report_fails(self) -> None:
        clean = {"dependencies": [{"name": "a", "version": "1", "vulns": []}]}
        self.assertEqual(self.pip("", report=clean, status=0).returncode, 0)
        self.assertEqual(self.pip("", report=clean, status=1).returncode, 1)
        self.assertEqual(self.pip("", report=clean, status=2).returncode, 1)
        self.assertEqual(self.pip(self.EXCEPTION.format(day="2027-01-31"), status=0).returncode, 1)

    def test_changed_schema_fails(self) -> None:
        no_vulns = {"dependencies": [{"name": "pillow", "version": "1", "vulnerabilities": [{"id": "CVE-2026-1"}]}]}
        no_fixes = {
            "dependencies": [{"name": "pillow", "version": "1", "vulns": [{"id": "CVE-2026-1", "aliases": []}]}]
        }
        for report in (no_vulns, no_fixes):
            result = self.pip(self.EXCEPTION.format(day="2027-01-31"), report=report)
            self.assertEqual(result.returncode, 1)

    def test_skipped_package_fails_unless_it_is_not_on_pypi(self) -> None:
        clean = {"name": "a", "version": "1", "vulns": []}
        for name, code in (("torch", 0), ("pillow", 1)):
            report = {"dependencies": [clean, {"name": name, "skip_reason": "x"}]}
            self.assertEqual(self.pip("", report=report, status=0).returncode, code, name)

    def test_day_in_another_iso_form_is_refused(self) -> None:
        # Compared as text, 20270131 would hold for all of 2027.
        for command, line in (
            ("pip", "CVE-2026-1 pillow 20270131 x\n"),
            ("npm", f"{GHSA} 20270131 x\n"),
            ("npm-production", f"{GHSA} minimist 20270131 x\n"),
            ("grype", "CVE-2026-1 parser pillow 2027-W05-7 x\n"),
        ):
            path = self.write("e.txt", line)
            report = self.write("r.json", '{"vulnerabilities": {}, "dependencies": [], "matches": []}')
            extra = {"pip": ["--status", "0"], "npm-production": ["--modules", str(self.dir)]}.get(command, [])
            result = run(command, f"parser={report}" if command == "grype" else report, "--exceptions", path, *extra)
            self.assertEqual(result.returncode, 1, command)
            self.assertIn("YYYY-MM-DD", result.stderr, command)

    def test_malformed_exception_fails(self) -> None:
        result = self.pip("CVE-2026-1 pillow soon x\n")
        self.assertEqual(result.returncode, 1)
        self.assertIn("expected '<advisory id>", result.stderr)

    def test_repository_exceptions_file_parses(self) -> None:
        path = self.write("pip.json", json.dumps({"dependencies": [{"name": "a", "version": "1", "vulns": []}]}))
        self.assertEqual(run("pip", path, "--status", "0").returncode, 0)


if __name__ == "__main__":
    unittest.main()
