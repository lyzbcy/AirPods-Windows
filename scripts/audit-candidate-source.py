"""Read-only audit of an actual candidate and committed development source.

A matching checkout is not a bit-reproducible build proof, especially for the
self-contained worker. Never builds, installs, changes Git, or publishes.
"""
from __future__ import annotations

import argparse
import importlib.util
import io
import json
import os
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
LOCAL_TOOLS = {'tools/ahk2exe_stable/Ahk2Exe.exe', 'tools/ahk_v2_portable/AutoHotkey64.exe'}
TEXT_SUFFIXES = {'.ahk', '.ps1', '.psm1', '.cs', '.py', '.md', '.html', '.json', '.txt', '.csproj', '.props', '.targets'}
WORKER_DIRS = ('advanced/AirPodsBuddy.Transport', 'advanced/DriverTool', 'beta/AirPodsBuddy.Beta')


def git(worktree: Path, *args, data=None) -> bytes:
    return subprocess.run(['git', '-C', str(worktree), *args], input=data,
                          capture_output=True, check=True, timeout=30).stdout


def commit_tree(worktree: Path) -> tuple[str, set[str]]:
    commit = git(worktree, 'rev-parse', 'HEAD').decode('ascii').strip()
    names = git(worktree, 'ls-tree', '-r', '-z', '--name-only', commit).decode('utf-8')
    return commit, set(names.rstrip('\0').split('\0'))


def committed_blobs(worktree: Path, commit: str, names: set[str]) -> dict[str, bytes]:
    ordered = sorted(names)
    if not ordered:
        return {}
    if any('\n' in name or '\r' in name for name in ordered):
        raise ValueError('invalid Git source path')
    stream = io.BytesIO(git(worktree, 'cat-file', '--batch',
                            data=''.join(f'{commit}:{name}\n' for name in ordered).encode('utf-8')))
    out = {}
    for name in ordered:
        fields = stream.readline().split()
        if len(fields) != 3 or fields[1] != b'blob':
            raise ValueError(f'missing committed blob: {name}')
        size = int(fields[2])
        value = stream.read(size)
        if len(value) != size or stream.read(1) != b'\n':
            raise ValueError('incomplete Git blob read')
        out[name] = value
    if stream.read(1):
        raise ValueError('unexpected trailing Git data')
    return out


def worker_inventory(root: Path, committed_names: set[str]) -> set[str]:
    def is_worker(name):
        p = Path(name)
        for source_dir in WORKER_DIRS:
            base = Path(source_dir)
            if p.is_relative_to(base):
                relative = p.relative_to(base)
                return not any(part.lower() in ('bin', 'obj') for part in relative.parts[:-1]) and p.suffix in (
                    '.cs', '.csproj', '.props', '.targets')
        return False
    actual = set()
    for folder in WORKER_DIRS:
        for directory, dirs, files in os.walk(root / folder, followlinks=False):
            dirs[:] = [name for name in dirs if name.lower() not in ('bin', 'obj')]
            for filename in files:
                p = Path(directory) / filename
                name = p.relative_to(root).as_posix()
                if is_worker(name):
                    actual.add(name)
    # Include committed-only files as well. A locally deleted source must not
    # silently disappear from the comparison.
    return actual | {name for name in committed_names if is_worker(name)}


def compare(root: Path, expected: set[str], committed: dict[str, bytes],
            local_tools: set[str] = frozenset()) -> dict:
    result = {k: [] for k in ('exact', 'lineEndingsOnly', 'localTools', 'missingCommitted',
                             'missingLocal', 'different')}
    for name in sorted(expected):
        path = root / name
        if not path.is_file():
            result['missingLocal'].append(name)
            continue
        if name not in committed:
            result['localTools' if name in local_tools else 'missingCommitted'].append(name)
            continue
        local, blob = path.read_bytes(), committed[name]
        if local == blob:
            result['exact'].append(name)
        elif (path.suffix.lower() in TEXT_SUFFIXES and
              local.replace(b'\r\n', b'\n') == blob.replace(b'\r\n', b'\n')):
            result['lineEndingsOnly'].append(name)
        else:
            result['different'].append(name)
    return result


def audit(build: Path, archive: Path, root: Path, worktree: Path, worker_dir: Path | None = None) -> dict:
    spec = importlib.util.spec_from_file_location('candidate_packager', root / 'scripts/package-windows-release.py')
    packager = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(packager)
    verified = packager.verify_build(build, root)
    if archive.name != packager.ASSET:
        raise ValueError('unexpected candidate ZIP filename')
    zip_hash = packager.verify_zip(archive, verified['exeSha256'])
    commit, available = commit_tree(worktree)
    inputs = set(verified['inputs'])
    workers = worker_inventory(root, available) if verified['bundle'] else set()
    blobs = committed_blobs(worktree, commit, (inputs | workers) & available)
    desktop = compare(root, inputs, blobs, LOCAL_TOOLS)
    worker = compare(root, workers, blobs)
    failures = any(group[key] for group in (desktop, worker)
                   for key in ('missingCommitted', 'missingLocal', 'different'))
    local_rebuild_matches = False
    if worker_dir is not None:
        if not verified['bundle']:
            raise ValueError('candidate has no embedded worker to compare')
        spec = importlib.util.spec_from_file_location('audit_worker_build', root/'scripts/radio-worker-build.py')
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        receipt = module.verify_directory(root,worker_dir)
        resources = verified['bundle']['embeddedResources']
        local_rebuild_matches = all(receipt['artifacts'][artifact].lower()==resources[resource]
            for artifact,resource in (('DriverTool.exe','AIRPODS_RADIO_WORKER_X64'),
                                      ('dotnet-LICENSE.txt','AIRPODS_DOTNET_LICENSE'),
                                      ('dotnet-THIRD-PARTY-NOTICES.txt','AIRPODS_DOTNET_NOTICES')))
        failures = failures or not local_rebuild_matches
    return {
        'status': 'candidate_source_mismatch' if failures else 'candidate_source_parity',
        'version': verified['version'], 'commit': commit, 'zipSha256': zip_hash,
        'exeSha256': verified['exeSha256'], 'buildInventoryVerified': True,
        'desktop': desktop, 'worker': worker, 'workerSourcesCompared': bool(workers),
        # The packager verifies the actual worker resource hash, but the
        # current receipt does not independently bind that binary to Git.
        'workerBuildReceiptVerified': bool(verified['bundle'] and verified['bundle'].get('workerProvenanceSha256')),
        'workerLocalRebuildMatchesEmbedded': local_rebuild_matches,
        'workerBinarySourceProvenanceProven': False,
        'bitReproducibilityProven': False, 'hardwareAcceptanceProven': False,
        'readOnly': True,
    }


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--build-dir', type=Path, required=True)
    p.add_argument('--zip', type=Path, required=True)
    p.add_argument('--worktree', type=Path, required=True)
    p.add_argument('--source-root', type=Path, default=ROOT)
    p.add_argument('--worker-dir', type=Path, help='optional separately rebuilt worker plus local source receipt')
    args = p.parse_args()
    try:
        result = audit(args.build_dir.resolve(), args.zip.resolve(), args.source_root.resolve(),
                       args.worktree.resolve(), args.worker_dir.resolve() if args.worker_dir else None)
        print(json.dumps(result, ensure_ascii=True, indent=2))
        return 0 if result['status'] == 'candidate_source_parity' else 3
    except (ValueError, OSError, KeyError, subprocess.SubprocessError):
        # Avoid displaying user path or raw process/COM diagnostics.
        print(json.dumps({'status': 'candidate_audit_unavailable', 'readOnly': True}))
        return 2


if __name__ == '__main__':
    sys.exit(main())
