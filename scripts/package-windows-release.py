"""Build the exact Windows update ZIP from a fresh build-only directory.

This command never builds, installs, connects hardware, or publishes a release.
The output directory must be new so an older asset cannot be silently reused.
"""
from __future__ import annotations

import argparse
import hashlib
import importlib.util
import json
from pathlib import Path
import re
import sys
import zipfile


ROOT = Path(__file__).resolve().parents[1]
ASSET = 'AirPodsBuddy-Windows.zip'
EXE = 'AirPodsBuddy.exe'
SHA256 = re.compile(r'[0-9A-F]{64}')
BUNDLE_REQUIRED_FROM = (1, 9, 74)
WORKER_PROVENANCE_REQUIRED_FROM = (1, 9, 84)
BUNDLE_SCRIPT = 'scripts/bundle-usbip-experiment.py'
VERSION = re.compile(r'APP_VERSION\s*:=\s*"([^"]+)"')
STATIC_INPUTS = (
    'airpods_buddy.ahk', 'webui/agent.html', 'webui/agent_built.html', 'webui/index.html', 'webui/index_built.html',
    'webui/pet.html', 'webui/pet_built.html', 'webui/tray.html', 'webui/tray_built.html', 'webui/build_ui.ps1',
    'tools/ahk2exe_stable/Ahk2Exe.exe',
    'tools/ahk_v2_portable/AutoHotkey64.exe', 'scripts/background-worker.ps1',
    'scripts/KsBluetooth.cs', 'scripts/KsBluetooth.psm1',
    'THIRD_PARTY_NOTICES.md', 'scripts/UpdateCore.psm1',
    'scripts/update-swap.ps1', 'scripts/UsbIpSetup.psm1',
)


def digest(path: Path) -> str:
    value = hashlib.sha256()
    with path.open('rb') as source:
        for chunk in iter(lambda: source.read(1024 * 1024), b''):
            value.update(chunk)
    return value.hexdigest().upper()


def expected_inputs(root: Path) -> set[str]:
    names = set(STATIC_INPUTS)
    names.update(path.relative_to(root).as_posix() for path in (root / 'lib').rglob('*')
                 if path.is_file() and path.suffix.lower() in ('.ahk', '.dll'))
    names.update(path.relative_to(root).as_posix() for path in (root / 'assets').glob('*.ico')
                 if path.is_file())
    names.update(path.relative_to(root).as_posix() for path in (root / 'webui/assets').iterdir()
                 if path.is_file())
    return names


def requires_bundle(version: str) -> bool:
    return tuple(int(x) for x in version.split('.')) >= BUNDLE_REQUIRED_FROM


def verify_required_bundle(build_dir: Path, root: Path, exe_hash: str) -> dict:
    # The normal packager must never ship a base-only EXE with the advanced UI.
    receipt_path = build_dir / 'bundled/bundle-receipt.json'
    receipt = json.loads(receipt_path.read_text(encoding='utf-8-sig'))
    if not isinstance(receipt, dict) or receipt.get('experimentSha256') != exe_hash.lower():
        raise ValueError('bundle receipt does not match final EXE')
    spec = importlib.util.spec_from_file_location('usbip_bundle_verifier', root / BUNDLE_SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    hashes = receipt.get('embeddedResources', {})
    if not isinstance(hashes, dict) or any(hashes.get(name) != expected for name, expected in module.RESOURCE_HASHES.items()):
        raise ValueError('bundle receipt lacks pinned USB/IP inputs')
    required = set(module.RESOURCE_HASHES) | {'AIRPODS_RADIO_WORKER_X64',
        'AIRPODS_RADIO_WORKER_SHA256', 'AIRPODS_DOTNET_LICENSE', 'AIRPODS_DOTNET_NOTICES'}
    if set(hashes) != required or any(not isinstance(h, str) or not re.fullmatch(r'[0-9a-f]{64}', h) for h in hashes.values()):
        raise ValueError('bundle receipt lacks complete standalone worker')
    if hashlib.sha256(hashes['AIRPODS_RADIO_WORKER_X64'].encode('ascii')).hexdigest() != hashes['AIRPODS_RADIO_WORKER_SHA256']:
        raise ValueError('worker checksum resource differs from bundled worker hash')
    module.verify_resources(module.resource_api(), build_dir / EXE, hashes)
    return {'receiptSha256': digest(receipt_path), 'embeddedResources': hashes}


def verify_worker_provenance(build_dir: Path, root: Path, expected: str, bundle: dict) -> str:
    receipt_path = build_dir / 'bundled/worker-build-manifest.json'
    if not isinstance(expected, str) or not SHA256.fullmatch(expected) or digest(receipt_path) != expected:
        raise ValueError('worker provenance receipt missing or changed')
    spec = importlib.util.spec_from_file_location('radio_worker_provenance', root / 'scripts/radio-worker-build.py')
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    receipt = module.validate_receipt(root, json.loads(receipt_path.read_text(encoding='utf-8-sig')))
    resources = bundle['embeddedResources']
    for artifact, resource in (('DriverTool.exe','AIRPODS_RADIO_WORKER_X64'),
                               ('dotnet-LICENSE.txt','AIRPODS_DOTNET_LICENSE'),
                               ('dotnet-THIRD-PARTY-NOTICES.txt','AIRPODS_DOTNET_NOTICES')):
        if receipt['artifacts'][artifact].lower() != resources[resource]:
            raise ValueError('bundled worker or runtime license differs from provenance')
    return expected


def verify_build(build_dir: Path, root: Path) -> dict:
    manifest_path = build_dir / 'build-manifest.json'
    manifest = json.loads(manifest_path.read_text(encoding='utf-8-sig'))
    if not isinstance(manifest, dict):
        raise ValueError('invalid build manifest object')
    inputs = manifest.get('inputs')
    if not isinstance(inputs, dict):
        raise ValueError('build manifest has no input snapshot')
    source = (root / 'airpods_buddy.ahk').read_text(encoding='utf-8-sig')
    version = VERSION.search(source)
    if version is None or manifest.get('version') != version.group(1):
        raise ValueError('build manifest version differs from current source')
    expected = expected_inputs(root)
    if requires_bundle(version.group(1)):
        expected.add(BUNDLE_SCRIPT)
    if set(inputs) != expected:
        raise ValueError('build manifest input inventory differs from current source tree')
    if any(not isinstance(value, str) or not SHA256.fullmatch(value) for value in inputs.values()):
        raise ValueError('invalid build input hash')
    for name, expected_hash in inputs.items():
        if digest(root / name) != expected_hash:
            raise ValueError(f'stale build manifest input: {name}')
    source_hash = inputs['airpods_buddy.ahk']
    if manifest.get('source') != source_hash:
        raise ValueError('build manifest source hash differs from input snapshot')
    exe_hash = manifest.get('sha256')
    if not isinstance(exe_hash, str) or not SHA256.fullmatch(exe_hash):
        raise ValueError('invalid build exe hash')
    if digest(build_dir / EXE) != exe_hash:
        raise ValueError('build exe differs from manifest')
    bundle = verify_required_bundle(build_dir, root, exe_hash) if requires_bundle(version.group(1)) else None
    proof = manifest.get('workerProvenanceSha256')
    future_version = tuple(int(x) for x in version.group(1).split('.')) >= WORKER_PROVENANCE_REQUIRED_FROM
    if bundle and (proof is not None or future_version):
        bundle['workerProvenanceSha256'] = verify_worker_provenance(build_dir, root, proof, bundle)
    return {'manifestSha256': digest(manifest_path), 'exeSha256': exe_hash,
            'sourceSha256': source_hash, 'inputs': inputs, 'version': version.group(1), 'bundle': bundle}


def verify_zip(archive_path: Path, expected_exe_hash: str) -> str:
    with zipfile.ZipFile(archive_path) as archive:
        if archive.namelist() != [EXE]:
            raise ValueError('release ZIP must contain only one root AirPodsBuddy.exe')
        if archive.testzip() is not None:
            raise ValueError('release ZIP CRC check failed')
        value = hashlib.sha256()
        with archive.open(EXE) as exe:
            for chunk in iter(lambda: exe.read(1024 * 1024), b''):
                value.update(chunk)
        if value.hexdigest().upper() != expected_exe_hash:
            raise ValueError('ZIP root exe differs from build manifest and source exe')
    return digest(archive_path)


def package(build_dir: Path, output_dir: Path, root: Path = ROOT) -> dict:
    build_dir = build_dir.resolve(strict=True)
    root = root.resolve(strict=True)
    output_dir = output_dir.absolute()
    if output_dir.exists():
        raise ValueError('output directory already exists; choose a new directory')
    before = verify_build(build_dir, root)
    output_dir.mkdir(parents=False, exist_ok=False)
    archive_path = output_dir / ASSET
    try:
        with zipfile.ZipFile(archive_path, 'x', compression=zipfile.ZIP_DEFLATED,
                             compresslevel=9) as archive:
            archive.write(build_dir / EXE, arcname=EXE)
        zip_hash = verify_zip(archive_path, before['exeSha256'])
        after = verify_build(build_dir, root)
        if after != before:
            raise ValueError('build inputs or manifest changed during packaging')
        if verify_zip(archive_path, after['exeSha256']) != zip_hash:
            raise ValueError('release ZIP changed during final verification')
    except Exception:
        archive_path.unlink(missing_ok=True)
        output_dir.rmdir()
        raise
    return {'path': str(archive_path), 'zipSha256': zip_hash, **before}


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--build-dir', type=Path, required=True,
                        help='final build-only dist/build-... directory')
    parser.add_argument('--output-dir', type=Path, required=True,
                        help='new directory for the exact Windows Release asset')
    args = parser.parse_args(argv)
    try:
        result = package(args.build_dir, args.output_dir)
    except (OSError, ValueError, KeyError, json.JSONDecodeError, zipfile.BadZipFile) as exc:
        print(f'PACKAGE_FAIL {exc}')
        return 1
    print(f'PACKAGE_OK asset={result["path"]} version={result["version"]} '
          f'exeSha256={result["exeSha256"]} zipSha256={result["zipSha256"]}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
