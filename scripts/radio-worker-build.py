"""Build and verify a local self-contained radio worker receipt.

Records actual build inputs before/after publish. This is local provenance, not
an independent signature or bit-reproducibility proof. Never installs drivers.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
RECEIPT = 'worker-build-manifest.json'
PROJECTS = ('advanced/DriverTool/DriverTool.csproj',
            'advanced/AirPodsBuddy.Transport/AirPodsBuddy.Transport.csproj')
ARTIFACTS = ('DriverTool.exe', 'dotnet-LICENSE.txt', 'dotnet-THIRD-PARTY-NOTICES.txt')
PUBLISH_ARGS = ['-c','Release','-r','win-x64','--self-contained','true',
                '-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true',
                '-p:EnableCompressionInSingleFile=true','-p:DebugType=None',
                '-p:UseSharedCompilation=false','--no-restore']
CONFIG_NAMES = ('Directory.Build.props','Directory.Build.targets','Directory.Packages.props',
                'NuGet.Config','nuget.config','global.json','packages.lock.json')
HASH = re.compile(r'^[A-F0-9]{64}$')
VERSION = re.compile(r'^\d+\.\d+\.\d+(?:[-+][\w.-]+)?$')


def digest(path: Path) -> str:
    value = hashlib.sha256()
    with path.open('rb') as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b''):
            value.update(chunk)
    return value.hexdigest().upper()


def source_inventory(root: Path) -> set[str]:
    root = root.resolve()
    names = set()
    for rel in PROJECTS:
        project = root / rel
        if not project.is_file():
            raise ValueError('worker project missing')
        # SDK-default source files, excluding compiler output directories.
        for directory, dirs, files in os.walk(project.parent, followlinks=False):
            dirs[:] = [d for d in dirs if d.lower() not in ('bin','obj')]
            for filename in files:
                path = Path(directory) / filename
                if path.suffix.lower() in ('.cs','.csproj','.props','.targets','.json'):
                    names.add(path.relative_to(root).as_posix())
        # Explicit linked source and project references must stay inside the
        # repository and be literal. New generated/dynamic includes require review.
        try:
            xml = ET.parse(project)
        except ET.ParseError as exc:
            raise ValueError('invalid worker project XML') from exc
        for element in xml.iter():
            tag = element.tag.rsplit('}',1)[-1]
            if tag not in ('Compile','ProjectReference') or 'Include' not in element.attrib:
                continue
            value = element.attrib['Include']
            if any(c in value for c in '*?$;') or not value:
                raise ValueError('nonliteral worker include is outside receipt scope')
            path = (project.parent / value.replace('\\','/')).resolve()
            if not path.is_relative_to(root) or not path.is_file():
                raise ValueError('worker include is absent or outside source root')
            name = path.relative_to(root).as_posix()
            if tag == 'ProjectReference' and name not in PROJECTS:
                raise ValueError('new worker project reference requires inventory review')
            names.add(name)
        # Include repository-local inherited build configuration, if present.
        for folder in (project.parent, *project.parent.parents):
            if not folder.is_relative_to(root):
                break
            for filename in CONFIG_NAMES:
                path = folder / filename
                if path.is_file():
                    names.add(path.relative_to(root).as_posix())
    return names


def source_hashes(root: Path) -> dict[str, str]:
    return {name: digest(root / name) for name in sorted(source_inventory(root))}


def assets_hashes(root: Path) -> dict[str, str]:
    names = [str((Path(p).parent / 'obj/project.assets.json').as_posix()) for p in PROJECTS]
    return {name: digest(root / name) for name in names}


def runtime_pack(root: Path) -> tuple[str, Path]:
    assets_path = root / Path(PROJECTS[0]).parent / 'obj/project.assets.json'
    data = json.loads(assets_path.read_text(encoding='utf-8-sig'))
    if 'net8.0/win-x64' not in data['targets']:
        raise ValueError('restore win-x64 before local worker build')
    downloads = data['project']['frameworks']['net8.0'].get('downloadDependencies', [])
    match = [d for d in downloads if d.get('name') == 'Microsoft.NETCore.App.Runtime.win-x64']
    if len(match) != 1:
        raise ValueError('runtime pack resolution unavailable')
    version = re.fullmatch(r'\[(\d+\.\d+\.\d+),\s*\1\]', match[0]['version'])
    if not version:
        raise ValueError('runtime pack is not pinned')
    resolved = version[1]
    paths = [Path(folder) / 'microsoft.netcore.app.runtime.win-x64' / resolved
             for folder in data['packageFolders']]
    paths = [p for p in paths if (p/'LICENSE.TXT').is_file() and (p/'THIRD-PARTY-NOTICES.TXT').is_file()]
    if len(paths) != 1:
        raise ValueError('runtime license pack not unique')
    return resolved, paths[0]


def validate_receipt(root: Path, receipt: dict) -> dict:
    if (not isinstance(receipt, dict) or receipt.get('schemaVersion') != 1
            or receipt.get('target') != 'win-x64' or receipt.get('publishArgs') != PUBLISH_ARGS
            or not isinstance(receipt.get('sdkVersion'), str) or not VERSION.fullmatch(receipt['sdkVersion'])
            or not isinstance(receipt.get('runtimeVersion'), str) or not VERSION.fullmatch(receipt['runtimeVersion'])):
        raise ValueError('invalid worker build receipt')
    current = source_hashes(root)
    if receipt.get('sourceHashes') != current:
        raise ValueError('worker source inventory or content differs from build receipt')
    restore = receipt.get('restoreAssetsHashes')
    expected_assets = {str((Path(p).parent/'obj/project.assets.json').as_posix()) for p in PROJECTS}
    if (not isinstance(restore, dict) or set(restore) != expected_assets
            or any(not isinstance(h, str) or not HASH.fullmatch(h) for h in restore.values())):
        raise ValueError('worker restore receipt unavailable')
    artifacts = receipt.get('artifacts')
    if (not isinstance(artifacts, dict) or set(artifacts) != set(ARTIFACTS)
            or any(not isinstance(h, str) or not HASH.fullmatch(h) for h in artifacts.values())):
        raise ValueError('worker artifact receipt unavailable')
    return receipt


def verify_directory(root: Path, output: Path) -> dict:
    receipt = validate_receipt(root, json.loads((output / RECEIPT).read_text(encoding='utf-8-sig')))
    if any(digest(output / name) != receipt['artifacts'][name] for name in ARTIFACTS):
        raise ValueError('worker executable or runtime license differs from receipt')
    with (output / 'DriverTool.exe').open('rb') as exe:
        if exe.read(2) != b'MZ':
            raise ValueError('worker is not a PE executable')
    return receipt


def build(root: Path, dotnet: Path, output: Path) -> dict:
    if output.exists():
        raise ValueError('new worker output directory required')
    source_before, restore_before = source_hashes(root), assets_hashes(root)
    runtime, pack = runtime_pack(root)
    sdk = subprocess.run([str(dotnet),'--version'], cwd=root, check=True,
                         capture_output=True, text=True, timeout=15).stdout.strip()
    if not VERSION.fullmatch(sdk):
        raise ValueError('unrecognized .NET SDK version')
    output.mkdir(parents=False)
    subprocess.run([str(dotnet),'publish',str(root/PROJECTS[0]),*PUBLISH_ARGS,'-o',str(output)],
                   cwd=root, check=True, timeout=180)
    # A restore or source edit during compilation invalidates the receipt.
    if source_hashes(root) != source_before or assets_hashes(root) != restore_before:
        raise ValueError('worker source or restore metadata changed during build')
    shutil.copyfile(pack/'LICENSE.TXT', output/'dotnet-LICENSE.txt')
    shutil.copyfile(pack/'THIRD-PARTY-NOTICES.TXT', output/'dotnet-THIRD-PARTY-NOTICES.txt')
    receipt = {'schemaVersion':1,'target':'win-x64','sdkVersion':sdk,'runtimeVersion':runtime,
               'publishArgs':PUBLISH_ARGS,'sourceHashes':source_before,
               'restoreAssetsHashes':restore_before,
               'artifacts':{name:digest(output/name) for name in ARTIFACTS}}
    with (output/RECEIPT).open('x',encoding='utf-8') as f:
        json.dump(receipt,f,indent=2,sort_keys=True)
    return verify_directory(root,output)


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('mode',choices=('build','verify'))
    p.add_argument('--worker-dir',type=Path,required=True)
    p.add_argument('--dotnet',type=Path)
    p.add_argument('--source-root',type=Path,default=ROOT)
    args=p.parse_args()
    try:
        root=args.source_root.resolve(); output=args.worker_dir.resolve()
        if args.mode=='build':
            if not args.dotnet:
                raise ValueError('explicit SDK executable required')
            result=build(root,args.dotnet.resolve(),output)
        else:
            result=verify_directory(root,output)
        print(f"WORKER_RECEIPT_OK sources={len(result['sourceHashes'])} sdk={result['sdkVersion']} runtime={result['runtimeVersion']} sha256={result['artifacts']['DriverTool.exe']}")
        return 0
    except (OSError, ValueError, KeyError, ET.ParseError, subprocess.SubprocessError) as e:
        print('WORKER_RECEIPT_FAIL '+type(e).__name__)
        return 1


if __name__=='__main__':
    sys.exit(main())
