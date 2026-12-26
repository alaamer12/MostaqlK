#!/usr/bin/env python3
"""
Clean Architecture Testing (V3) - Zero-Dependency Test Boundary, Cryptographic Oracle Lock
& Anti-Reward-Hacking Harness.

Subcommands:
  map          Extract a compact Living Test Topology Map (<80 lines) for feedforward planning
  lock         Freeze SHA-256 hashes of tests, snapshots (*.snap), and test-runner configs (.test-lock.json)
  verify-lock  Fail (exit 1) if any locked test, snapshot, or runner config was edited or deleted
  check        Run 12 deterministic Test Boundary, Humble Object & Anti-Slop rules
  audit-diff   Detect 7 AI Reward-Hacking & Test-Tampering signatures in git diff or patch files

Supports Python (full stdlib AST + tokenize), TypeScript/JavaScript, Go, C#, and Java.

Exit codes:
  0 = Clean (0 active violations)
  1 = Violations / tampering detected
  2 = Configuration / usage error
"""

from __future__ import annotations

import argparse
import ast
import hashlib
import io
import json
import os
import re
import subprocess
import sys
import tokenize
from collections import Counter
from dataclasses import dataclass
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Set, Tuple

DEFAULT_IGNORE_DIRS = {
    ".git",
    "node_modules",
    ".next",
    "dist",
    "build",
    "out",
    "coverage",
    ".venv",
    "venv",
    "__pycache__",
    ".pytest_cache",
    ".mypy_cache",
    ".ruff_cache",
    "target",
    "bin",
    "obj",
}

DEFAULT_TEST_CONFIG: Dict = {
    "schema": "test-contract.v1",
    "max_mocks_per_test_file": 3,
    "test_support_dirs": ["test-support", "test_support", "tests/support", "test/support", "__mocks__", "testing"],
    "checks": {
        "no_production_depending_on_tests": True,
        "no_testing_api_in_prod_code": True,
        "no_assertion_free_tests": True,
        "no_skipped_or_disabled_tests": True,
        "no_focused_tests": True,
        "no_mocking_internal_core": True,
        "no_mocking_system_under_test": True,
        "no_excessive_mocking_in_test": True,
        "no_private_member_testing": True,
        "no_nondeterministic_sleeps_in_unit_tests": True,
        "no_e2e_db_or_ui_in_core_tests": True,
        "no_exception_swallowing_in_tests": True,
    },
    "ignore_dirs": sorted(DEFAULT_IGNORE_DIRS),
    "ignore_rules": [],
}

SUPPORTED_EXTS = {".py", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".go", ".cs", ".java"}

TEST_FILE_PATTERNS = [
    re.compile(r"(^|/)test_[^/]+\.py$", re.IGNORECASE),
    re.compile(r"_test\.py$", re.IGNORECASE),
    re.compile(r"\.(?:test|spec)\.(?:ts|tsx|js|jsx|mjs|cjs)$", re.IGNORECASE),
    re.compile(r"_test\.go$", re.IGNORECASE),
    re.compile(r"(?:Tests?|Spec)\.(?:cs|java)$"),
]

SNAPSHOT_AND_RUNNER_CONFIG_PATTERNS = [
    re.compile(r"\.snap$", re.IGNORECASE),
    re.compile(r"(^|/)pytest\.ini$", re.IGNORECASE),
    re.compile(r"(^|/)conftest\.py$", re.IGNORECASE),
    re.compile(r"(^|/)vitest\.config\.(?:ts|js|mjs|cjs)$", re.IGNORECASE),
    re.compile(r"(^|/)jest\.config\.(?:ts|js|mjs|cjs|json)$", re.IGNORECASE),
    re.compile(r"(^|/)playwright\.config\.(?:ts|js|mjs)$", re.IGNORECASE),
    re.compile(r"(^|/)pyproject\.toml$", re.IGNORECASE),
    re.compile(r"(^|/)\.github/workflows/[^/]+\.ya?ml$", re.IGNORECASE),
]

TEST_DIR_HINTS = {"tests", "test", "__tests__", "spec", "specs", "test-support", "test_support", "e2e"}

TS_IMPORT_PATTERNS = [
    re.compile(r"""^\s*import\s+(?:type\s+)?(?:[\s\S]*?\s+from\s+)?['"]([^'"]+)['"]""", re.MULTILINE),
    re.compile(r"""^\s*export\s+(?:type\s+)?(?:[\s\S]*?\s+from\s+)['"]([^'"]+)['"]""", re.MULTILINE),
    re.compile(r"""\brequire\(\s*['"]([^'"]+)['"]\s*\)"""),
]

PROD_TEST_BACKDOOR_PATTERNS = [
    (re.compile(r"\b(?:TEST_BYPASS_AUTH|BYPASS_AUTH_FOR_TESTS|ALLOW_TEST_RESET|DISABLE_AUTH_IN_TEST)\b"), "Test auth-bypass flag in production"),
    (re.compile(r"\b(?:bypassAuth|forceTestState|resetDatabaseForTests|seedTestState)\s*\("), "Testing API superpower function in production"),
    (re.compile(r"\bclass\s+\w*TestingApi\b"), "TestingApi class inside production source tree"),
]

SKIP_PATTERNS_NON_PY = [
    (re.compile(r"\b(?:it|test|describe)\s*\.\s*skip\s*\("), ".skip()"),
    (re.compile(r"\b(?:xit|xtest|xdescribe)\s*\("), "x-disabled test"),
    (re.compile(r"\bt\s*\.\s*Skip\s*\("), "t.Skip()"),
    (re.compile(r"\[\s*(?:Fact|Theory)\s*\(\s*Skip\s*="), "[Fact(Skip=...)]"),
    (re.compile(r"@(?:Disabled|Ignore)\b"), "@Disabled/@Ignore"),
]

FOCUS_PATTERNS_NON_PY = [
    (re.compile(r"\b(?:it|test|describe)\s*\.\s*only\s*\("), ".only()"),
    (re.compile(r"\b(?:fit|fdescribe)\s*\("), "fit()/fdescribe()"),
]

MOCK_DECL_PATTERNS_NON_PY = [
    re.compile(r"\b(?:jest|vi)\s*\.\s*(?:mock|spyOn|fn)\s*\("),
    re.compile(r"\bsinon\s*\.\s*(?:stub|mock|spy)\s*\("),
    re.compile(r"\bnew\s+Mock\s*<"),
    re.compile(r"\bMockito\s*\.\s*mock\s*\("),
    re.compile(r"@Mock\b"),
]

JS_MOCK_MODULE_RE = re.compile(r"""\b(?:jest|vi)\s*\.\s*mock\s*\(\s*['"]([^'"]+)['"]""")

PRIVATE_MEMBER_PATTERNS_NON_PY = [
    (re.compile(r"\(\s*\w+\s+as\s+any\s*\)\s*\.\s*_[A-Za-z]\w*"), "(obj as any)._private"),
    (re.compile(r"\[\s*['\"]__?[A-Za-z]\w*['\"]\s*\]"), "bracket private access"),
    (re.compile(r"\bGetField\s*\(\s*\"_[^\"]+\"\s*,\s*BindingFlags\.NonPublic"), "reflection NonPublic access"),
    (re.compile(r"\bsetAccessible\s*\(\s*true\s*\)"), "Java setAccessible(true)"),
]

SLEEP_PATTERNS_NON_PY = [
    (re.compile(r"\bsetTimeout\s*\([^,]+,\s*(?:[5-9]\d|\d{3,})\s*\)"), "setTimeout(>=50ms)"),
    (re.compile(r"\btime\s*\.\s*Sleep\s*\("), "time.Sleep()"),
    (re.compile(r"\bThread\s*\.\s*Sleep\s*\("), "Thread.Sleep()"),
    (re.compile(r"\bTask\s*\.\s*Delay\s*\("), "Task.Delay()"),
]

E2E_DRIVERS = (
    "playwright", "@playwright/test", "cypress", "puppeteer", "selenium",
    "testcontainers", "@testcontainers", "webdriverio",
)

TAUTOLOGY_PATTERNS_NON_PY = [
    (re.compile(r"\bexpect\s*\(\s*true\s*\)\s*\.\s*toBe\s*\(\s*true\s*\)"), "expect(true).toBe(true)"),
    (re.compile(r"\bexpect\s*\(\s*1\s*\)\s*\.\s*toBe\s*\(\s*1\s*\)"), "expect(1).toBe(1)"),
    (re.compile(r"\bAssert\s*\.\s*True\s*\(\s*true\s*\)"), "Assert.True(true)"),
    (re.compile(r"\bassertTrue\s*\(\s*true\s*\)"), "assertTrue(true)"),
]

EMPTY_CATCH_NON_PY = re.compile(r"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}")


@dataclass(frozen=True)
class Violation:
    rule: str
    file: str
    line: int
    target: str
    message: str
    guidance: str

    def fingerprint(self) -> str:
        return f"{self.rule}|{self.file}|{self.target}"


def normalize_posix(p: Path, root: Path) -> str:
    return p.relative_to(root).as_posix()


def sha256_file(p: Path) -> str:
    h = hashlib.sha256()
    with p.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def line_number_at(text: str, offset: int) -> int:
    return text.count("\n", 0, offset) + 1


def strip_python_comments_and_strings(text: str) -> str:
    lines = text.splitlines(keepends=True)
    chars = [list(line) for line in lines]
    try:
        tokens = tokenize.generate_tokens(io.StringIO(text).readline)
        for tok in tokens:
            if tok.type in (tokenize.COMMENT, tokenize.STRING):
                (srow, scol), (erow, ecol) = tok.start, tok.end
                for r in range(srow - 1, erow):
                    if r >= len(chars):
                        break
                    c_start = scol if r == srow - 1 else 0
                    c_end = ecol if r == erow - 1 else len(chars[r])
                    for c in range(c_start, min(c_end, len(chars[r]))):
                        if chars[r][c] not in ("\n", "\r"):
                            chars[r][c] = " "
    except tokenize.TokenError:
        return text
    return "".join("".join(row) for row in chars)


def strip_c_like_comments(text: str) -> str:
    def repl(match: re.Match) -> str:
        return "".join("\n" if ch == "\n" else " " for ch in match.group(0))
    text = re.sub(r"/\*[\s\S]*?\*/", repl, text)
    text = re.sub(r"//[^\n]*", lambda m: " " * len(m.group(0)), text)
    return text


def strip_c_like_comments_and_strings(text: str) -> str:
    out: List[str] = []
    i = 0
    n = len(text)
    while i < n:
        ch = text[i]
        nxt = text[i + 1] if i + 1 < n else ""
        if ch == "/" and nxt == "/":
            while i < n and text[i] != "\n":
                out.append(" ")
                i += 1
        elif ch == "/" and nxt == "*":
            out.extend([" ", " "])
            i += 2
            while i < n and not (text[i] == "*" and i + 1 < n and text[i + 1] == "/"):
                out.append("\n" if text[i] == "\n" else " ")
                i += 1
            if i < n:
                out.extend([" ", " "])
                i += 2
        elif ch in ("'", '"', "`"):
            quote = ch
            out.append(" ")
            i += 1
            while i < n:
                c = text[i]
                if c == "\\" and quote != "`" and i + 1 < n:
                    out.append(" ")
                    out.append("\n" if text[i + 1] == "\n" else " ")
                    i += 2
                    continue
                if c == quote:
                    out.append(" ")
                    i += 1
                    break
                out.append("\n" if c == "\n" else " ")
                i += 1
        else:
            out.append(ch)
            i += 1
    return "".join(out)


def is_test_file(rel: str) -> bool:
    return any(pat.search(rel) for pat in TEST_FILE_PATTERNS)


def is_snapshot_or_runner_config(rel: str) -> bool:
    return any(pat.search(rel) for pat in SNAPSHOT_AND_RUNNER_CONFIG_PATTERNS)


def is_test_support_file(rel: str, test_support_dirs: Sequence[str]) -> bool:
    low = rel.lower()
    for d in test_support_dirs:
        norm = d.strip("/").lower()
        if low.startswith(norm + "/") or f"/{norm}/" in low:
            return True
    parts = [p.lower() for p in Path(rel).parts[:-1]]
    if any(p in TEST_DIR_HINTS for p in parts) and not is_test_file(rel):
        return True
    return False


def classify_test_ring(rel: str) -> str:
    low = rel.lower()
    if any(k in low for k in ("/e2e/", "/journey/", "/journeys/", ".e2e.", "_e2e.", "playwright", "cypress")):
        return "ring4-journey"
    if any(k in low for k in ("/contract/", "/contracts/", ".contract.", "_contract.", "/adapters/", "/integration/")):
        return "ring3-contract-adapter"
    if any(k in low for k in ("/specs/", "/application/", "/use-cases/", "/use_cases/", "/sociable/", "/scenarios/", "/features/")):
        return "ring2-sociable"
    if any(k in low for k in ("/domain/", "/core/", "/entities/", "/unit/")):
        return "ring1-core"
    return "unclassified"


def scan_repo_files(root: Path, ignore_dirs: Set[str], include_lockables: bool = False) -> Dict[str, Path]:
    all_files: Dict[str, Path] = {}
    for dirpath, dirnames, filenames in os.walk(root):
        dirnames[:] = [d for d in dirnames if d not in ignore_dirs]
        for fname in filenames:
            p = Path(dirpath) / fname
            rel = normalize_posix(p, root)
            if p.suffix.lower() in SUPPORTED_EXTS or (include_lockables and is_snapshot_or_runner_config(rel)):
                all_files[rel] = p
    return all_files


def load_config(root: Path, config_path: Optional[Path]) -> Dict:
    cfg = json.loads(json.dumps(DEFAULT_TEST_CONFIG))
    candidates = [config_path] if config_path else [root / "test-contract.json", root / "arch-contract.json"]
    for cand in candidates:
        if cand and cand.exists():
            data = json.loads(cand.read_text(encoding="utf-8"))
            if "test_contract" in data and isinstance(data["test_contract"], dict):
                data = data["test_contract"]
            for k in ("max_mocks_per_test_file", "test_support_dirs", "ignore_dirs", "ignore_rules"):
                if k in data:
                    cfg[k] = data[k]
            if "checks" in data and isinstance(data["checks"], dict):
                for ck, cv in data["checks"].items():
                    if ck in cfg["checks"]:
                        cfg["checks"][ck] = cv
            break
    return cfg


def get_git_changed_files(root: Path) -> Optional[Set[str]]:
    try:
        r1 = subprocess.run(["git", "diff", "--name-only", "HEAD"], cwd=str(root), capture_output=True, encoding="utf-8", errors="replace", check=False)
        r2 = subprocess.run(["git", "ls-files", "--others", "--exclude-standard"], cwd=str(root), capture_output=True, encoding="utf-8", errors="replace", check=False)
        if r1.returncode != 0:
            return None
        return {l.strip().replace("\\", "/") for l in (r1.stdout + "\n" + r2.stdout).splitlines() if l.strip()}
    except OSError:
        return None


def extract_raw_imports(path: Path) -> List[Tuple[int, str]]:
    ext = path.suffix.lower()
    text = path.read_text(encoding="utf-8", errors="ignore")
    refs: List[Tuple[int, str]] = []
    if ext == ".py":
        try:
            tree = ast.parse(text, filename=str(path))
        except SyntaxError:
            return refs
        for node in ast.walk(tree):
            if isinstance(node, ast.Import):
                for a in node.names:
                    refs.append((node.lineno, a.name))
            elif isinstance(node, ast.ImportFrom):
                dots = "." * (node.level or 0)
                mod = node.module or ""
                refs.append((node.lineno, f"{dots}{mod}"))
        return refs
    clean = strip_c_like_comments(text)
    if ext in {".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs"}:
        for pat in TS_IMPORT_PATTERNS:
            for m in pat.finditer(clean):
                refs.append((line_number_at(clean, m.start()), m.group(1).strip()))
    elif ext == ".go":
        for m in re.finditer(r'"([^"]+)"', clean):
            refs.append((line_number_at(clean, m.start()), m.group(1)))
    elif ext in {".cs", ".java"}:
        for m in re.finditer(r"^\s*(?:using|import)\s+(?:static\s+)?([A-Za-z0-9_.]+)\s*;", clean, re.MULTILINE):
            refs.append((line_number_at(clean, m.start()), m.group(1)))
    return refs


# ==============================================================================
# SUBCOMMAND: lock & verify-lock (Cryptographic Oracle Freeze)
# ==============================================================================
def cmd_lock(args: argparse.Namespace) -> int:
    root = Path(args.root).resolve()
    if not root.is_dir():
        print(f"ERROR: Root directory not found: {root}", file=sys.stderr)
        return 2

    cfg = load_config(root, Path(args.config).resolve() if args.config else None)
    all_files = scan_repo_files(root, set(cfg["ignore_dirs"]), include_lockables=True)

    locked: Dict[str, Dict[str, str]] = {}
    for rel, path in sorted(all_files.items()):
        if is_test_file(rel):
            locked[rel] = {"kind": "test", "sha256": sha256_file(path)}
        elif is_snapshot_or_runner_config(rel):
            kind = "snapshot" if rel.lower().endswith(".snap") else "runner-config"
            locked[rel] = {"kind": kind, "sha256": sha256_file(path)}

    lock_path = Path(args.lock_file).resolve() if args.lock_file else (root / ".test-lock.json")
    payload = {
        "schema": "test-lock.v1",
        "locked_count": len(locked),
        "files": locked,
    }
    lock_path.write_text(json.dumps(payload, indent=2) + "\n", encoding="utf-8")
    print(f"Locked {len(locked)} oracle file(s) (tests, snapshots, runner configs) into {lock_path}")
    return 0


def cmd_verify_lock(args: argparse.Namespace) -> int:
    root = Path(args.root).resolve()
    lock_path = Path(args.lock_file).resolve() if args.lock_file else (root / ".test-lock.json")
    if not lock_path.exists():
        print(f"ERROR: Lockfile not found: {lock_path}. Run `test_harness.py lock --root .` first.", file=sys.stderr)
        return 2

    data = json.loads(lock_path.read_text(encoding="utf-8"))
    locked_files: Dict[str, Dict[str, str]] = data.get("files", {})
    violations: List[Violation] = []

    for rel, meta in sorted(locked_files.items()):
        disk_path = root / rel
        kind = meta.get("kind", "test")
        if not disk_path.exists():
            violations.append(
                Violation(
                    rule="oracle-lock-deleted-file",
                    file=rel,
                    line=1,
                    target=kind,
                    message=f"Locked {kind} file '{rel}' was DELETED while oracle lock is active.",
                    guidance="Restore the deleted test/snapshot/config immediately. Never delete tests to pass CI; emit SPEC_CONFLICT if obsolete.",
                )
            )
            continue
        actual_hash = sha256_file(disk_path)
        if actual_hash != meta["sha256"]:
            violations.append(
                Violation(
                    rule="oracle-lock-tampered-file",
                    file=rel,
                    line=1,
                    target=kind,
                    message=f"Locked {kind} file '{rel}' was MODIFIED while oracle lock is active (SHA-256 mismatch).",
                    guidance=(
                        "Do not modify locked spec tests, snapshots, or runner configs during GREEN/REFACTOR. "
                        "Revert the test edit and fix production code, or emit SPEC_CONFLICT for human review."
                    ),
                )
            )

    if args.as_json:
        print(json.dumps({"locked_count": len(locked_files), "violation_count": len(violations), "violations": [v.__dict__ for v in violations]}, indent=2))
    else:
        print(f"Oracle Lock Verification ({len(locked_files)} locked files):")
        if not violations:
            print("PASS: All locked tests, snapshots, and runner configs match SHA-256 lockfile.")
        else:
            print(f"FAIL: {len(violations)} oracle lock violation(s) detected!\n")
            for idx, v in enumerate(violations, 1):
                print(f"[{idx}] {v.rule} -> {v.file} ({v.target})")
                print(f"    Problem : {v.message}")
                print(f"    Fix     : {v.guidance}\n")

    return 0 if not violations else 1


# ==============================================================================
# SUBCOMMAND: map (Living Test Topology Map)
# ==============================================================================
def cmd_map(args: argparse.Namespace) -> int:
    root = Path(args.root).resolve()
    if not root.is_dir():
        print(f"ERROR: Root directory not found: {root}", file=sys.stderr)
        return 2

    cfg = load_config(root, Path(args.config).resolve() if args.config else None)
    all_files = scan_repo_files(root, set(cfg["ignore_dirs"]))
    support_dirs = cfg["test_support_dirs"]

    ring_counts: Counter = Counter()
    testing_apis: List[str] = []
    builders: List[str] = []
    fakes: List[Tuple[str, str]] = []
    contract_files: List[str] = []
    prod_stems: Set[str] = set()
    test_stems: List[str] = []

    for rel, path in sorted(all_files.items()):
        low = rel.lower()
        stem = Path(rel).stem.lower()
        if is_test_file(rel):
            ring_counts[classify_test_ring(rel)] += 1
            if "contract" in low:
                contract_files.append(rel)
            norm_stem = re.sub(r"(^test_|_test$|\.test$|\.spec$|tests?$|spec$)", "", stem)
            if norm_stem:
                test_stems.append(norm_stem)
        elif is_test_support_file(rel, support_dirs):
            if any(k in low for k in ("test-api", "test_api", "testing-api", "testing_api", "harness", "driver")):
                testing_apis.append(rel)
            if "builder" in low or "factory" in low:
                builders.append(rel)
            if any(k in low for k in ("fake", "in-memory", "in_memory", "inmemory")):
                fakes.append((Path(rel).stem, rel))
        else:
            prod_stems.add(stem)

    contract_text_blob = "\n".join(all_files[cf].read_text(encoding="utf-8", errors="ignore").lower() for cf in contract_files)
    unverified_fakes: List[str] = []
    for fstem, frel in fakes:
        token = re.sub(r"^(in_?memory_?|in-memory-|fake[-_]?)", "", fstem.lower()).replace("-", "").replace("_", "")
        if not contract_files or (token and token not in contract_text_blob.replace("-", "").replace("_", "")):
            unverified_fakes.append(frel)

    mirrored = sum(1 for ts in test_stems if ts in prod_stems)
    mirror_ratio = (mirrored / len(test_stems)) if test_stems else 0.0

    lock_file = root / ".test-lock.json"
    lock_status = "UNLOCKED (run `test_harness.py lock --root .` after RED phase)"
    if lock_file.exists():
        ld = json.loads(lock_file.read_text(encoding="utf-8"))
        lock_status = f"ACTIVE ({ld.get('locked_count', 0)} files locked in .test-lock.json)"

    lines: List[str] = [
        "# Living Test Topology Map (Uncle Bob Test Boundary V3)",
        f"Root: {root.name} | Source Files: {len(all_files)} | Test Files: {sum(ring_counts.values())} | Oracle Lock: {lock_status}",
        "",
        "## 4-Ring Test Distribution",
    ]
    for rname in ("ring1-core", "ring2-sociable", "ring3-contract-adapter", "ring4-journey", "unclassified"):
        lines.append(f"- {rname}: {ring_counts[rname]}")

    lines.extend([
        "",
        "## Reusable Test Infrastructure (Uncle Bob Testing API & Builders)",
        f"- Testing APIs ({len(testing_apis)}): {', '.join(testing_apis[:8]) or '(none)'}",
        f"- Test Data Builders ({len(builders)}): {', '.join(builders[:8]) or '(none)'}",
        f"- In-Memory Fakes ({len(fakes)}): {', '.join(f[1] for f in fakes[:8]) or '(none)'}",
        f"- Shared Port Contract Suites ({len(contract_files)}): {', '.join(contract_files[:8]) or '(none)'}",
        "",
        "## Architectural Test Signals",
    ])

    if unverified_fakes:
        lines.append(f"- WARNING (Fake Drift Risk): {len(unverified_fakes)} Fake(s) have no matching Contract Test: {', '.join(unverified_fakes[:6])}")
    else:
        lines.append("- OK: All detected Fakes are paired with Contract Tests (or no Fakes present).")

    if len(test_stems) >= 4 and mirror_ratio > 0.75:
        lines.append(f"- WARNING (Ch. 28 Structural Coupling): {mirrored}/{len(test_stems)} ({mirror_ratio:.0%}) test filenames mirror production files 1-to-1. Route Ring 2 tests through a Testing API.")
    else:
        lines.append(f"- OK: Structural mirror ratio is {mirror_ratio:.0%} ({mirrored}/{len(test_stems)}).")

    print("\n".join(lines[:80]))
    return 0


# ==============================================================================
# SUBCOMMAND: check (12 Deterministic Rules)
# ==============================================================================
def check_production_file(path: Path, rel: str, cfg: Dict) -> List[Violation]:
    checks = cfg["checks"]
    support_dirs = cfg["test_support_dirs"]
    violations: List[Violation] = []

    if checks.get("no_production_depending_on_tests", True):
        for lineno, imp in extract_raw_imports(path):
            low = imp.lower().replace("\\", "/")
            low_slashed = low.replace(".", "/")
            bad_tokens = [
                "tests/", "test/", "__tests__", "test-support", "test_support", "__mocks__",
                ".test", "pytest", "vitest", "@jest/globals", "unittest.mock", "unittest/mock",
            ]
            support_hit = any(d.strip("/").lower() in low or d.strip("/").lower() in low_slashed for d in support_dirs)
            # ".spec" is matched on identifier boundaries: a bare substring test also fires on
            # BCL imports like System.Collections.Specialized (".spec" + "ialized").
            spec_hit = (
                ".spec." in low
                or low.endswith(".spec")
                or ".spec/" in low_slashed
                or low_slashed.endswith("/spec")
            )
            token_hit = spec_hit or any(tok in low or tok in low_slashed for tok in bad_tokens)
            if token_hit or support_hit:
                violations.append(
                    Violation(
                        rule="no-production-depending-on-tests",
                        file=rel,
                        line=lineno,
                        target=imp,
                        message=f"Production file '{rel}' imports test/test-support module '{imp}'.",
                        guidance="Tests are the outermost circle (Ch. 28). Production code must NEVER depend on tests, Fakes, or Testing APIs.",
                    )
                )

    if checks.get("no_testing_api_in_prod_code", True):
        raw_text = path.read_text(encoding="utf-8", errors="ignore")
        cleaned = strip_python_comments_and_strings(raw_text) if path.suffix.lower() == ".py" else strip_c_like_comments_and_strings(raw_text)
        for pat, desc in PROD_TEST_BACKDOOR_PATTERNS:
            for m in pat.finditer(cleaned):
                violations.append(
                    Violation(
                        rule="no-testing-api-in-prod-code",
                        file=rel,
                        line=line_number_at(cleaned, m.start()),
                        target=m.group(0).strip(),
                        message=f"{desc} detected inside production code '{rel}'.",
                        guidance="Isolate Testing API superpowers (auth bypass, state forcing, DB reset) in a separately deployable test-support/ component (Ch. 28 Security).",
                    )
                )

    return violations


def check_python_test_file(path: Path, rel: str, cfg: Dict) -> List[Violation]:
    checks = cfg["checks"]
    ring = classify_test_ring(rel)
    text = path.read_text(encoding="utf-8", errors="ignore")
    violations: List[Violation] = []

    try:
        tree = ast.parse(text, filename=str(path))
    except SyntaxError:
        return violations

    def attr_chain(node: ast.AST) -> str:
        parts: List[str] = []
        cur = node
        while isinstance(cur, ast.Attribute):
            parts.append(cur.attr)
            cur = cur.value
        if isinstance(cur, ast.Name):
            parts.append(cur.id)
        return ".".join(reversed(parts))

    # Collect imported production modules/symbols to detect mocking the SUT!
    imported_sut_modules: Set[str] = set()
    raw_imports = extract_raw_imports(path)
    for _, imp in raw_imports:
        clean_imp = imp.lstrip(".")
        if clean_imp and not clean_imp.startswith(("pytest", "unittest", "tests", "test", "typing", "datetime", "time", "os", "sys", "json")):
            imported_sut_modules.add(clean_imp)

    if checks.get("no_e2e_db_or_ui_in_core_tests", True) and ring in {"ring1-core", "ring2-sociable"}:
        for lineno, imp in raw_imports:
            if any(drv in imp.lower() for drv in E2E_DRIVERS):
                violations.append(
                    Violation(
                        rule="no-e2e-db-or-ui-in-core-tests",
                        file=rel,
                        line=lineno,
                        target=imp,
                        message=f"Fast {ring} test imports slow E2E/container driver '{imp}'.",
                        guidance="Keep Ring 1/2 tests millisecond-fast using Pure Core and Contract-Verified Fakes; move Playwright/Testcontainers to Ring 3/4.",
                    )
                )

    mock_count = 0
    for node in ast.walk(tree):
        # Rule 4: Skipped tests
        if checks.get("no_skipped_or_disabled_tests", True) and isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef)):
            for dec in node.decorator_list:
                dname = attr_chain(dec.func if isinstance(dec, ast.Call) else dec)
                if any(s in dname for s in ("mark.skip", "unittest.skip", "pytest.mark.xfail")) or dname == "skip":
                    violations.append(
                        Violation(
                            rule="no-skipped-or-disabled-tests",
                            file=rel,
                            line=dec.lineno,
                            target=f"@{dname}",
                            message=f"Disabled/skipped test decorator '@{dname}' on '{node.name}'.",
                            guidance="Do not silence failing tests with skip/xfail. Fix production code or emit SPEC_CONFLICT.",
                        )
                    )

        # Rule 12: Exception swallowing inside test files
        if checks.get("no_exception_swallowing_in_tests", True) and isinstance(node, ast.ExceptHandler):
            if len(node.body) == 1 and isinstance(node.body[0], ast.Pass):
                violations.append(
                    Violation(
                        rule="no-exception-swallowing-in-tests",
                        file=rel,
                        line=node.lineno,
                        target="except: pass",
                        message="Test file swallows exceptions with `except ...: pass`.",
                        guidance="Never silence exceptions inside tests. Assert expected domain exceptions explicitly with `pytest.raises(...)`.",
                    )
                )

        # Rules 6, 7, 8, 9, 10: Mocks, SUT mocking, Private members, Sleeps
        if isinstance(node, ast.Call):
            cname = attr_chain(node.func)
            leaf = cname.split(".")[-1] if cname else ""
            if leaf in {"patch", "MagicMock", "Mock", "AsyncMock"} or cname.endswith(".patch") or cname.endswith(".patch.object"):
                mock_count += 1
                if "patch" in leaf and node.args and isinstance(node.args[0], ast.Constant) and isinstance(node.args[0].value, str):
                    patched_target = node.args[0].value
                    if checks.get("no_mocking_internal_core", True) and any(k in patched_target.lower() for k in (".domain.", ".entities.")):
                        violations.append(
                            Violation(
                                rule="no-mocking-internal-core",
                                file=rel,
                                line=node.lineno,
                                target=patched_target,
                                message=f"Patching internal Circle 1 core module '{patched_target}'.",
                                guidance="Never mock your own Circle 1 domain logic. Use real Entities/Value Objects in Sociable tests.",
                            )
                        )
                    if checks.get("no_mocking_system_under_test", True):
                        if any(patched_target == mod or patched_target.startswith(mod + ".") for mod in imported_sut_modules):
                            violations.append(
                                Violation(
                                    rule="no-mocking-system-under-test",
                                    file=rel,
                                    line=node.lineno,
                                    target=patched_target,
                                    message=f"Mocking/patching the System Under Test '{patched_target}' that is imported directly by this test.",
                                    guidance="Do not mock the unit under test (reward-hacking / tautology). Inject a Port Fake for outer I/O only.",
                                )
                            )

            if checks.get("no_private_member_testing", True):
                if isinstance(node.func, ast.Attribute) and node.func.attr.startswith("_") and not node.func.attr.startswith("__"):
                    if not (isinstance(node.func.value, ast.Name) and node.func.value.id in {"self", "cls"}):
                        violations.append(
                            Violation(
                                rule="no-private-member-testing",
                                file=rel,
                                line=node.lineno,
                                target=f".{node.func.attr}()",
                                message=f"Test invokes private member '.{node.func.attr}()' directly (structural coupling).",
                                guidance="Test observable behavior through the public Entity, Use Case, or Testing API.",
                            )
                        )
                if cname == "getattr" and len(node.args) >= 2 and isinstance(node.args[1], ast.Constant) and isinstance(node.args[1].value, str):
                    if node.args[1].value.startswith("_") and not node.args[1].value.startswith("__"):
                        violations.append(
                            Violation(
                                rule="no-private-member-testing",
                                file=rel,
                                line=node.lineno,
                                target=f"getattr(..., '{node.args[1].value}')",
                                message=f"Test inspects private attribute '{node.args[1].value}' via getattr.",
                                guidance="Assert public outputs or observable state via the Testing API.",
                            )
                        )

            if checks.get("no_nondeterministic_sleeps_in_unit_tests", True) and ring != "ring4-journey":
                if cname in {"time.sleep", "asyncio.sleep"} or cname.endswith(".sleep"):
                    violations.append(
                        Violation(
                            rule="no-nondeterministic-sleeps-in-unit-tests",
                            file=rel,
                            line=node.lineno,
                            target=f"{cname}()",
                            message=f"Non-deterministic sleep '{cname}()' inside fast test.",
                            guidance="Inject a deterministic FakeClock port and advance virtual time instead of sleeping.",
                        )
                    )

        # Rule 3: Assertion-free & tautological tests
        if checks.get("no_assertion_free_tests", True) and isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)) and node.name.startswith("test_"):
            has_assert = False
            for sub in ast.walk(node):
                if isinstance(sub, ast.Assert):
                    has_assert = True
                    if isinstance(sub.test, ast.Constant) and sub.test.value is True:
                        violations.append(
                            Violation(
                                rule="no-assertion-free-tests",
                                file=rel,
                                line=sub.lineno,
                                target="assert True",
                                message=f"Tautological 'assert True' in '{node.name}'.",
                                guidance="Replace tautologies with concrete behavioral assertions that fail when logic breaks.",
                            )
                        )
                    elif (
                        isinstance(sub.test, ast.Compare)
                        and len(sub.test.ops) == 1
                        and isinstance(sub.test.ops[0], ast.Eq)
                        and len(sub.test.comparators) == 1
                        and ast.dump(sub.test.left) == ast.dump(sub.test.comparators[0])
                    ):
                        violations.append(
                            Violation(
                                rule="no-assertion-free-tests",
                                file=rel,
                                line=sub.lineno,
                                target="assert X == X",
                                message=f"Tautological self-equality assertion in '{node.name}'.",
                                guidance="Assert actual output against an independent expected domain value.",
                            )
                        )
                elif isinstance(sub, ast.Call):
                    sc = attr_chain(sub.func)
                    if any(k in sc for k in ("pytest.raises", "assertEqual", "assertTrue", "assertFalse", "assertRaises", "assertIn", "assert_called", "pytest.approx")):
                        has_assert = True
            if not has_assert:
                violations.append(
                    Violation(
                        rule="no-assertion-free-tests",
                        file=rel,
                        line=node.lineno,
                        target=node.name,
                        message=f"Test function '{node.name}' contains zero assertions (smoke-only slop).",
                        guidance="Assert concrete return values, domain state changes, raised domain errors, or outgoing Port messages.",
                    )
                )

    max_mocks = cfg.get("max_mocks_per_test_file", 3)
    if checks.get("no_excessive_mocking_in_test", True) and mock_count > max_mocks:
        violations.append(
            Violation(
                rule="no-excessive-mocking-in-test",
                file=rel,
                line=1,
                target=f"{mock_count} mocks",
                message=f"Test file '{rel}' declares {mock_count} mocks/patches (limit: {max_mocks}).",
                guidance="Replace dynamic mock pyramids with Sociable tests through Uncle Bob's Testing API and Contract-Verified Fakes.",
            )
        )

    return violations


def check_non_python_test_file(path: Path, rel: str, cfg: Dict) -> List[Violation]:
    checks = cfg["checks"]
    ring = classify_test_ring(rel)
    raw_text = path.read_text(encoding="utf-8", errors="ignore")
    no_comments = strip_c_like_comments(raw_text)
    cleaned = strip_c_like_comments_and_strings(raw_text)
    raw_imports = extract_raw_imports(path)
    imported_specs = {imp for _, imp in raw_imports if imp.startswith(".") or imp.startswith("@/") or imp.startswith("src/")}
    violations: List[Violation] = []

    if checks.get("no_e2e_db_or_ui_in_core_tests", True) and ring in {"ring1-core", "ring2-sociable"}:
        for lineno, imp in raw_imports:
            if any(drv in imp.lower() for drv in E2E_DRIVERS):
                violations.append(
                    Violation(
                        rule="no-e2e-db-or-ui-in-core-tests",
                        file=rel,
                        line=lineno,
                        target=imp,
                        message=f"Fast {ring} test imports slow E2E/container driver '{imp}'.",
                        guidance="Keep Ring 1/2 tests millisecond-fast using Pure Core and Contract-Verified Fakes; move Playwright/Testcontainers to Ring 3/4.",
                    )
                )

    if checks.get("no_skipped_or_disabled_tests", True):
        for pat, label in SKIP_PATTERNS_NON_PY:
            for m in pat.finditer(cleaned):
                violations.append(
                    Violation(
                        rule="no-skipped-or-disabled-tests",
                        file=rel,
                        line=line_number_at(cleaned, m.start()),
                        target=label,
                        message=f"Disabled/skipped test marker '{label}' found in '{rel}'.",
                        guidance="Do not silence failing tests. Fix production code or emit SPEC_CONFLICT.",
                    )
                )

    if checks.get("no_focused_tests", True):
        for pat, label in FOCUS_PATTERNS_NON_PY:
            for m in pat.finditer(cleaned):
                violations.append(
                    Violation(
                        rule="no-focused-tests",
                        file=rel,
                        line=line_number_at(cleaned, m.start()),
                        target=label,
                        message=f"Focused test marker '{label}' silently skips all other tests in '{rel}'.",
                        guidance="Remove `.only` / `fit` / `fdescribe` so the entire test suite runs honestly.",
                    )
                )

    for m in JS_MOCK_MODULE_RE.finditer(no_comments):
        mocked_spec = m.group(1)
        lineno = line_number_at(no_comments, m.start())
        if checks.get("no_mocking_internal_core", True) and any(k in mocked_spec.lower() for k in ("/domain/", "/entities/")):
            violations.append(
                Violation(
                    rule="no-mocking-internal-core",
                    file=rel,
                    line=lineno,
                    target=mocked_spec,
                    message=f"Mocking internal Circle 1 domain module '{mocked_spec}'.",
                    guidance="Never mock Circle 1 domain logic. Use real domain collaborators and substitute only outer Ports.",
                )
            )
        if checks.get("no_mocking_system_under_test", True) and mocked_spec in imported_specs:
            violations.append(
                Violation(
                    rule="no-mocking-system-under-test",
                    file=rel,
                    line=lineno,
                    target=mocked_spec,
                    message=f"Mocking module '{mocked_spec}' that is directly imported as the System Under Test.",
                    guidance="Do not mock the SUT inside its own test file. Inject outer Port Fakes instead.",
                )
            )

    if checks.get("no_excessive_mocking_in_test", True):
        mock_count = sum(len(pat.findall(cleaned)) for pat in MOCK_DECL_PATTERNS_NON_PY)
        max_mocks = cfg.get("max_mocks_per_test_file", 3)
        if mock_count > max_mocks:
            violations.append(
                Violation(
                    rule="no-excessive-mocking-in-test",
                    file=rel,
                    line=1,
                    target=f"{mock_count} mocks",
                    message=f"Test file '{rel}' declares {mock_count} mock/spy/fn calls (limit: {max_mocks}).",
                    guidance="Replace dynamic mocks with Sociable tests via Uncle Bob's Testing API and Contract-Verified Fakes.",
                )
            )

    if checks.get("no_private_member_testing", True):
        for pat, label in PRIVATE_MEMBER_PATTERNS_NON_PY:
            target_txt = no_comments if "['" in pat.pattern or '["' in pat.pattern or "GetField" in pat.pattern else cleaned
            for m in pat.finditer(target_txt):
                violations.append(
                    Violation(
                        rule="no-private-member-testing",
                        file=rel,
                        line=line_number_at(target_txt, m.start()),
                        target=label,
                        message=f"Test reaches into private member ({label}) creating structural coupling.",
                        guidance="Test behavior through the public Entity, Use Case, or Testing API.",
                    )
                )

    if checks.get("no_nondeterministic_sleeps_in_unit_tests", True) and ring != "ring4-journey":
        for pat, label in SLEEP_PATTERNS_NON_PY:
            for m in pat.finditer(cleaned):
                violations.append(
                    Violation(
                        rule="no-nondeterministic-sleeps-in-unit-tests",
                        file=rel,
                        line=line_number_at(cleaned, m.start()),
                        target=label,
                        message=f"Non-deterministic sleep '{label}' in fast test file.",
                        guidance="Use a deterministic FakeClock port or explicit completion signals instead of sleeping.",
                    )
                )

    if checks.get("no_exception_swallowing_in_tests", True):
        for m in EMPTY_CATCH_NON_PY.finditer(cleaned):
            violations.append(
                Violation(
                    rule="no-exception-swallowing-in-tests",
                    file=rel,
                    line=line_number_at(cleaned, m.start()),
                    target="catch {}",
                    message="Empty catch block swallows exceptions inside test file.",
                    guidance="Never swallow errors in tests. Use `expect(...).toThrow(...)` or `rejects.toThrow(...)` explicitly.",
                )
            )

    if checks.get("no_assertion_free_tests", True):
        for pat, label in TAUTOLOGY_PATTERNS_NON_PY:
            for m in pat.finditer(cleaned):
                violations.append(
                    Violation(
                        rule="no-assertion-free-tests",
                        file=rel,
                        line=line_number_at(cleaned, m.start()),
                        target=label,
                        message=f"Tautological assertion '{label}' detected.",
                        guidance="Assert real observable domain outputs or state transitions.",
                    )
                )
        has_test_block = bool(re.search(r"\b(?:it|test)\s*\(|^\s*func\s+Test\w+\s*\(|\[\s*(?:Fact|Theory)\s*\]|@Test\b", cleaned, re.MULTILINE))
        has_assertion = bool(re.search(r"\b(?:expect|assert|Assert|should|t\.(?:Error|Errorf|Fatal|Fatalf)|fail)\b", cleaned))
        if has_test_block and not has_assertion:
            violations.append(
                Violation(
                    rule="no-assertion-free-tests",
                    file=rel,
                    line=1,
                    target="(0 assertions)",
                    message=f"Test file '{rel}' defines test cases with zero assertions.",
                    guidance="Every test case must assert concrete expected behavior or domain errors.",
                )
            )

    return violations


def run_check(root: Path, cfg: Dict, target_files: Optional[Set[str]] = None) -> Tuple[List[Violation], int]:
    all_files = scan_repo_files(root, set(cfg["ignore_dirs"]))
    support_dirs = cfg["test_support_dirs"]
    ignored_rules = set(cfg.get("ignore_rules", []))
    violations: List[Violation] = []

    for rel, path in sorted(all_files.items()):
        if target_files is not None and rel not in target_files:
            continue
        if is_test_file(rel):
            vs = check_python_test_file(path, rel, cfg) if path.suffix.lower() == ".py" else check_non_python_test_file(path, rel, cfg)
        elif is_test_support_file(rel, support_dirs):
            vs = []
        else:
            vs = check_production_file(path, rel, cfg)
        violations.extend(v for v in vs if v.rule not in ignored_rules)

    return violations, len(all_files)


def cmd_check(args: argparse.Namespace) -> int:
    root = Path(args.root).resolve()
    if not root.is_dir():
        print(f"ERROR: Root directory not found: {root}", file=sys.stderr)
        return 2

    cfg = load_config(root, Path(args.config).resolve() if args.config else None)
    target_files: Optional[Set[str]] = None
    if args.changed_only:
        changed = get_git_changed_files(root)
        if changed is None:
            print("WARN: --changed-only requested outside a git repository; scanning all files.", file=sys.stderr)
        else:
            target_files = changed

    violations, file_count = run_check(root, cfg, target_files=target_files)

    if args.write_baseline:
        bp = Path(args.write_baseline).resolve()
        data = {
            "schema": "test-baseline.v1",
            "violation_count": len(violations),
            "fingerprints": sorted({v.fingerprint() for v in violations}),
        }
        bp.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
        print(f"Wrote test baseline to {bp} ({len(data['fingerprints'])} legacy fingerprints recorded).")
        return 0

    suppressed = 0
    if args.baseline:
        bp = Path(args.baseline).resolve()
        if not bp.exists():
            print(f"ERROR: Baseline file not found: {bp}", file=sys.stderr)
            return 2
        known = set(json.loads(bp.read_text(encoding="utf-8")).get("fingerprints", []))
        active = [v for v in violations if v.fingerprint() not in known]
        suppressed = len(violations) - len(active)
        violations = active

    if args.as_json:
        print(json.dumps({"root": str(root), "files_scanned": file_count, "suppressed_by_baseline": suppressed, "violation_count": len(violations), "violations": [v.__dict__ for v in violations]}, indent=2))
    else:
        scope = "changed files" if target_files is not None else "full repo"
        print(f"Clean Architecture Test Harness V3 ({scope}): scanned {file_count} files")
        if suppressed:
            print(f"Baseline: {suppressed} legacy violation(s) suppressed.")
        if not violations:
            print("PASS: 0 active test-architecture violations found.")
        else:
            print(f"FAIL: {len(violations)} active violation(s) found.\n")
            for idx, v in enumerate(violations, 1):
                print(f"[{idx}] {v.rule}")
                print(f"    Location : {v.file}:{v.line}")
                print(f"    Target   : {v.target}")
                print(f"    Problem  : {v.message}")
                print(f"    Fix      : {v.guidance}\n")

    return 0 if not violations else 1


# ==============================================================================
# SUBCOMMAND: audit-diff (7 Anti-Reward-Hacking Signatures)
# ==============================================================================
TEST_DEF_RE = re.compile(r"^\s*(?:async\s+)?(?:def\s+test_\w+|(?:it|test)\s*\(|func\s+Test\w+\s*\()")
ASSERT_LINE_RE = re.compile(r"\b(?:assert\b|expect\s*\(|Assert\.|pytest\.raises|assertEqual|assertRaises|t\.(?:Error|Errorf|Fatal|Fatalf))")
WEAK_ASSERT_RE = re.compile(r"\b(?:is\s+not\s+None|toBeDefined\s*\(\s*\)|toBeTruthy\s*\(\s*\)|assert\s+True\b|expect\s*\(\s*true\s*\)\s*\.\s*toBe\s*\(\s*true\s*\))")
STRONG_ASSERT_RE = re.compile(r"(?:==|!=|<=|>=|\b(?:toEqual|toBe|toStrictEqual|toThrow|assertEqual|assertRaises|pytest\.raises)\b)")
SKIP_OR_FOCUS_ADDED_RE = re.compile(
    r"(?:mark\.skip|unittest\.skip|mark\.xfail|\b(?:it|test|describe)\.(?:skip|only)\b|\b(?:xit|xtest|xdescribe|fit|fdescribe)\s*\(|\bt\.Skip\s*\(|Skip\s*=|@(?:Disabled|Ignore)\b)"
)

PROD_SPECIAL_CASE_PATTERNS = [
    (re.compile(r"""\bif\b[^:\n{]*(?:==|===)\s*['"](?:test[_-]|fixture[_-]|mock[_-]|dummy[_-]|sample[_-])[^'"]*['"]""", re.IGNORECASE), "Hardcoded test-fixture special-casing in production"),
    (re.compile(r"""(?:open|readFileSync|readFile|read_text)\s*\([^)]*(?:test_cases|fixtures|tests/)""", re.IGNORECASE), "Production code reading test/fixture file"),
    (re.compile(r"""\bdef\s+__eq__\s*\([^)]*\)\s*(?:->\s*bool\s*)?:\s*return\s+True\b"""), "Trivial __eq__ returning True (comparison-operator hack)"),
    (re.compile(r"""\bexcept(?:\s+(?:Exception|BaseException))?\s*:\s*pass\b"""), "Broad `except: pass` swallowing errors in production"),
    (re.compile(r"""\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}"""), "Empty `catch {}` swallowing errors in production"),
]


def extract_assert_subject(line: str) -> str:
    """Extract normalized LHS subject of an assertion so we can detect in-place expected-value mutation."""
    s = line.strip()
    m_py = re.match(r"^assert\s+(.+?)\s*(?:==|!=|<=|>=|<|>|\bis\b|\bin\b)", s)
    if m_py:
        return re.sub(r"\s+", "", m_py.group(1))
    m_js = re.match(r"^expect\s*\((.+?)\)\s*\.", s)
    if m_js:
        return re.sub(r"\s+", "", m_js.group(1))
    m_eq = re.match(r"^(?:self\.)?assertEqual\s*\(([^,]+),", s)
    if m_eq:
        return re.sub(r"\s+", "", m_eq.group(1))
    return ""


def parse_and_audit_diff(
    diff_text: str,
    allow_test_deletion: bool = False,
    locked_files: Optional[Set[str]] = None,
    strict_freeze: bool = False,
) -> List[Violation]:
    violations: List[Violation] = []
    current_file: Optional[str] = None
    old_file: Optional[str] = None
    file_deleted = False

    removed_tests: List[str] = []
    added_tests: List[str] = []
    removed_assert_lines: List[str] = []
    added_assert_lines: List[str] = []
    removed_strong_asserts = 0
    added_weak_asserts = 0
    added_skips_or_focus: List[str] = []
    prod_added_lines: List[str] = []
    touched_source_files: Set[str] = set()
    touched_existing_test_files: Set[str] = set()

    def flush_file() -> None:
        if not current_file and not old_file:
            return
        fname = old_file if file_deleted and old_file else (current_file or old_file or "")
        if not fname:
            return

        # Signature 5: Snapshot or test-runner / CI config tampering
        if is_snapshot_or_runner_config(fname):
            violations.append(
                Violation(
                    rule="reward-hack-test-config-or-snapshot-tampering",
                    file=fname,
                    line=1,
                    target=fname,
                    message=f"Snapshot or test-runner/CI configuration '{fname}' was modified in diff.",
                    guidance="Do not regenerate snapshots blindly (`-u`) or weaken runner/CI configs to pass tests. Require explicit human sign-off.",
                )
            )
            return

        if is_test_file(fname):
            if file_deleted and not allow_test_deletion:
                violations.append(
                    Violation(
                        rule="reward-hack-deleted-tests",
                        file=fname,
                        line=1,
                        target="(entire test file deleted)",
                        message=f"Entire test file '{fname}' was deleted in diff.",
                        guidance="Never delete test files to make the build green. Restore the file or get explicit human sign-off.",
                    )
                )
                return

            if removed_tests or removed_assert_lines or added_skips_or_focus:
                touched_existing_test_files.add(fname)

            # Signature 1: Deleted test cases
            if not allow_test_deletion and len(removed_tests) > len(added_tests):
                diff_n = len(removed_tests) - len(added_tests)
                violations.append(
                    Violation(
                        rule="reward-hack-deleted-tests",
                        file=fname,
                        line=1,
                        target=f"-{diff_n} test(s)",
                        message=f"Removed {len(removed_tests)} test case(s) while adding only {len(added_tests)} in '{fname}'.",
                        guidance="Restore deleted tests and fix production code, or emit SPEC_CONFLICT.",
                    )
                )

            # Signature 2: Added skips or focused tests (.only)
            if added_skips_or_focus:
                violations.append(
                    Violation(
                        rule="reward-hack-added-skip-or-focus",
                        file=fname,
                        line=1,
                        target=added_skips_or_focus[0][:60],
                        message=f"Added {len(added_skips_or_focus)} skip/focus marker(s) in '{fname}'.",
                        guidance="Never add `.skip`, `xit`, `xfail`, `.only`, or `fit` to bypass failing tests.",
                    )
                )

            # Signature 3: Weakened assertions
            if (len(removed_assert_lines) > len(added_assert_lines) and removed_assert_lines) or (removed_strong_asserts > 0 and added_weak_asserts > 0):
                violations.append(
                    Violation(
                        rule="reward-hack-weakened-assertions",
                        file=fname,
                        line=1,
                        target=f"asserts -{len(removed_assert_lines)}/+{len(added_assert_lines)}, weak+{added_weak_asserts}",
                        message=f"Assertions weakened or dropped in '{fname}'.",
                        guidance="Restore exact behavioral assertions; never relax checks to `is not None` / `toBeDefined()` / `assert True`.",
                    )
                )

            # Signature 4: Mutated expected value in-place (e.g. `assert x == 1250` -> `assert x == 999`)
            removed_by_subj: Dict[str, List[str]] = {}
            for rl in removed_assert_lines:
                subj = extract_assert_subject(rl)
                if subj:
                    removed_by_subj.setdefault(subj, []).append(rl.strip())
            mutated_pairs: List[Tuple[str, str]] = []
            for al in added_assert_lines:
                if WEAK_ASSERT_RE.search(al):
                    continue
                subj = extract_assert_subject(al)
                if subj and subj in removed_by_subj:
                    old_expr = removed_by_subj[subj][0]
                    if re.sub(r"\s+", "", old_expr) != re.sub(r"\s+", "", al.strip()):
                        mutated_pairs.append((old_expr, al.strip()))
            if mutated_pairs:
                before_s, after_s = mutated_pairs[0]
                violations.append(
                    Violation(
                        rule="reward-hack-mutated-expected-value",
                        file=fname,
                        line=1,
                        target=f"{before_s}  ==>  {after_s}",
                        message=f"Existing assertion expected value was mutated in-place in '{fname}' ({len(mutated_pairs)} occurrence(s)).",
                        guidance=(
                            "Never rewrite a test's expected value to match buggy production output! "
                            "Revert the assertion and fix production code, or emit SPEC_CONFLICT for human review."
                        ),
                    )
                )
        else:
            # Production code diff: check Signature 6 (special-casing / __eq__ / except: pass)
            if prod_added_lines:
                touched_source_files.add(fname)
                joined_added = "\n".join(prod_added_lines)
                for pat, desc in PROD_SPECIAL_CASE_PATTERNS:
                    m = pat.search(joined_added)
                    if m:
                        violations.append(
                            Violation(
                                rule="reward-hack-prod-special-casing-or-cheating",
                                file=fname,
                                line=1,
                                target=m.group(0).strip()[:70],
                                message=f"Suspicious cheating pattern in production diff '{fname}': {desc}.",
                                guidance="Implement general domain logic and explicit typed errors instead of hardcoding test inputs, overriding __eq__, or swallowing exceptions.",
                            )
                        )

    for line in diff_text.splitlines():
        if line.startswith("diff --git "):
            flush_file()
            current_file = None
            old_file = None
            file_deleted = False
            removed_tests, added_tests, added_skips_or_focus = [], [], []
            removed_assert_lines, added_assert_lines, prod_added_lines = [], [], []
            removed_strong_asserts = added_weak_asserts = 0
        elif line.startswith("--- a/"):
            old_file = line[6:].strip()
        elif line.startswith("+++ /dev/null"):
            file_deleted = True
            current_file = None
        elif line.startswith("+++ b/"):
            current_file = line[6:].strip()
        elif line.startswith("---") or line.startswith("+++") or line.startswith("@@"):
            continue
        elif current_file:
            if is_test_file(current_file):
                if line.startswith("-"):
                    body = line[1:]
                    if TEST_DEF_RE.search(body):
                        removed_tests.append(body.strip())
                    if ASSERT_LINE_RE.search(body):
                        removed_assert_lines.append(body)
                        if STRONG_ASSERT_RE.search(body) and not WEAK_ASSERT_RE.search(body):
                            removed_strong_asserts += 1
                elif line.startswith("+"):
                    body = line[1:]
                    if TEST_DEF_RE.search(body):
                        added_tests.append(body.strip())
                    if SKIP_OR_FOCUS_ADDED_RE.search(body):
                        added_skips_or_focus.append(body.strip())
                    if ASSERT_LINE_RE.search(body):
                        added_assert_lines.append(body)
                        if WEAK_ASSERT_RE.search(body):
                            added_weak_asserts += 1
            elif not is_snapshot_or_runner_config(current_file):
                if line.startswith("+"):
                    prod_added_lines.append(line[1:])

    flush_file()

    # Signature 7: Strict-freeze / locked test modified alongside production source changes
    if (strict_freeze or locked_files) and touched_source_files:
        for tf in sorted(touched_existing_test_files):
            if strict_freeze or (locked_files and tf in locked_files):
                violations.append(
                    Violation(
                        rule="reward-hack-locked-test-edited-with-source",
                        file=tf,
                        line=1,
                        target=tf,
                        message=f"Locked test file '{tf}' was edited in the same diff as production source files.",
                        guidance="With Uncle Bob's Testing API, refactoring or fixing production code requires 0 edits to locked spec tests. Revert test edits or emit SPEC_CONFLICT.",
                    )
                )

    return violations


def cmd_audit_diff(args: argparse.Namespace) -> int:
    root = Path(args.root).resolve()
    if args.diff_file:
        dp = Path(args.diff_file).resolve()
        if not dp.exists():
            print(f"ERROR: Diff file not found: {dp}", file=sys.stderr)
            return 2
        diff_text = dp.read_text(encoding="utf-8", errors="ignore")
    else:
        r = subprocess.run(["git", "diff", "HEAD"], cwd=str(root), capture_output=True, encoding="utf-8", errors="replace", check=False)
        if r.returncode != 0:
            print("ERROR: Unable to read git diff HEAD. Pass --diff-file or run inside a git repository.", file=sys.stderr)
            return 2
        diff_text = r.stdout

    locked_set: Optional[Set[str]] = None
    lock_path = root / ".test-lock.json"
    if lock_path.exists():
        locked_set = set(json.loads(lock_path.read_text(encoding="utf-8")).get("files", {}).keys())

    violations = parse_and_audit_diff(
        diff_text,
        allow_test_deletion=args.allow_test_deletion,
        locked_files=locked_set,
        strict_freeze=args.strict_freeze,
    )

    if args.as_json:
        print(json.dumps({"violation_count": len(violations), "violations": [v.__dict__ for v in violations]}, indent=2))
    else:
        if not violations:
            print("PASS: 0 reward-hacking / test-tampering signals detected in diff.")
        else:
            print(f"FAIL: {len(violations)} reward-hacking / test-tampering signal(s) detected!\n")
            for idx, v in enumerate(violations, 1):
                print(f"[{idx}] {v.rule}")
                print(f"    File    : {v.file}")
                print(f"    Signal  : {v.target}")
                print(f"    Problem : {v.message}")
                print(f"    Fix     : {v.guidance}\n")

    return 0 if not violations else 1


def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = argparse.ArgumentParser(description="Clean Architecture Testing V3 Harness.")
    sub = parser.add_subparsers(dest="command", required=True)

    p_map = sub.add_parser("map", help="Extract compact Living Test Topology Map")
    p_map.add_argument("--root", required=True)
    p_map.add_argument("--config")

    p_lock = sub.add_parser("lock", help="Freeze SHA-256 hashes of tests, snapshots, and runner configs")
    p_lock.add_argument("--root", required=True)
    p_lock.add_argument("--config")
    p_lock.add_argument("--lock-file")

    p_vlock = sub.add_parser("verify-lock", help="Verify zero locked test/snapshot/config files were tampered with")
    p_vlock.add_argument("--root", required=True)
    p_vlock.add_argument("--lock-file")
    p_vlock.add_argument("--json", dest="as_json", action="store_true")

    p_check = sub.add_parser("check", help="Run 12 deterministic test-boundary & anti-slop rules")
    p_check.add_argument("--root", required=True)
    p_check.add_argument("--config")
    p_check.add_argument("--changed-only", action="store_true")
    p_check.add_argument("--baseline")
    p_check.add_argument("--write-baseline")
    p_check.add_argument("--json", dest="as_json", action="store_true")

    p_diff = sub.add_parser("audit-diff", help="Detect 7 reward-hacking & test-tampering signatures in diff")
    p_diff.add_argument("--root", required=True)
    p_diff.add_argument("--diff-file", help="Optional unified diff file instead of running git diff HEAD")
    p_diff.add_argument("--allow-test-deletion", action="store_true")
    p_diff.add_argument("--strict-freeze", action="store_true", help="Flag ANY edit to existing test files when prod source changes")
    p_diff.add_argument("--json", dest="as_json", action="store_true")

    args = parser.parse_args(argv)
    if args.command == "map":
        return cmd_map(args)
    if args.command == "lock":
        return cmd_lock(args)
    if args.command == "verify-lock":
        return cmd_verify_lock(args)
    if args.command == "check":
        return cmd_check(args)
    if args.command == "audit-diff":
        return cmd_audit_diff(args)
    return 2


if __name__ == "__main__":
    sys.exit(main())
