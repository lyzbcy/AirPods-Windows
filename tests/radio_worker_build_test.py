"""Offline build receipt tests; fixtures do not run a worker or touch hardware."""
from pathlib import Path
import importlib.util
import json
import shutil
import tempfile

ROOT = Path(__file__).resolve().parents[1]
def load(name, path):
    spec=importlib.util.spec_from_file_location(name,path)
    module=importlib.util.module_from_spec(spec);spec.loader.exec_module(module)
    return module
builder=load('worker_builder',ROOT/'scripts/radio-worker-build.py')
packager=load('worker_packager',ROOT/'scripts/package-windows-release.py')

def rejected(fn):
    try: fn()
    except (ValueError,OSError,KeyError): return True
    return False

with tempfile.TemporaryDirectory() as tmp:
    root=Path(tmp)/'source';root.mkdir()
    out=Path(tmp)/'worker';out.mkdir()
    build=Path(tmp)/'build';(build/'bundled').mkdir(parents=True)
    def put(name,data):
        p=root/name;p.parent.mkdir(parents=True,exist_ok=True);p.write_bytes(data)
    tool,transport=builder.PROJECTS
    linked='beta/AirPodsBuddy.Beta/Protocol.cs'
    put(tool,b'<Project><ItemGroup><ProjectReference Include="../AirPodsBuddy.Transport/AirPodsBuddy.Transport.csproj" /></ItemGroup></Project>')
    put(transport,b'<Project><ItemGroup><Compile Include="../../beta/AirPodsBuddy.Beta/Protocol.cs" /></ItemGroup></Project>')
    put(linked,b'linked source')
    put('advanced/DriverTool/Nested/Tool.cs',b'nested')
    put('advanced/DriverTool/obj/Generated.cs',b'generated')
    put('Directory.Build.props',b'<Project/>')
    source=builder.source_hashes(root)
    assert set(source)=={tool,transport,linked,'advanced/DriverTool/Nested/Tool.cs','Directory.Build.props'}
    print('PASS receipt_covers_linked_nested_and_inherited_inputs_not_generated_output')
    for p in builder.PROJECTS:
        put(str((Path(p).parent/'obj/project.assets.json').as_posix()),b'fixture restore')
    for name,data in zip(builder.ARTIFACTS,(b'MZ fixture',b'license',b'notices')):
        (out/name).write_bytes(data)
    receipt={'schemaVersion':1,'target':'win-x64','sdkVersion':'8.0.428','runtimeVersion':'8.0.34',
             'publishArgs':builder.PUBLISH_ARGS,'sourceHashes':source,'restoreAssetsHashes':builder.assets_hashes(root),
             'artifacts':{name:builder.digest(out/name) for name in builder.ARTIFACTS}}
    (out/builder.RECEIPT).write_text(json.dumps(receipt),encoding='utf-8')
    assert builder.verify_directory(root,out)==receipt
    print('PASS source_and_actual_artifact_receipt_verifies')
    put(linked,b'changed linked source')
    assert rejected(lambda:builder.verify_directory(root,out))
    put(linked,b'linked source')
    print('PASS changed_linked_source_rejected')
    put('advanced/DriverTool/Added.cs',b'new')
    assert rejected(lambda:builder.verify_directory(root,out))
    (root/'advanced/DriverTool/Added.cs').unlink()
    print('PASS changed_source_inventory_rejected')
    (out/'DriverTool.exe').write_bytes(b'MZ different worker')
    assert rejected(lambda:builder.verify_directory(root,out))
    (out/'DriverTool.exe').write_bytes(b'MZ fixture')
    (out/'dotnet-LICENSE.txt').write_bytes(b'wrong license')
    assert rejected(lambda:builder.verify_directory(root,out))
    (out/'dotnet-LICENSE.txt').write_bytes(b'license')
    print('PASS changed_worker_or_license_rejected')
    original=(root/transport).read_bytes()
    put(transport,b'<Project><ItemGroup><Compile Include="../../beta/**/*.cs" /></ItemGroup></Project>')
    assert rejected(lambda:builder.source_hashes(root))
    put(transport,original)
    print('PASS unreviewed_dynamic_include_fails_closed')
    (root/'scripts').mkdir()
    shutil.copyfile(ROOT/'scripts/radio-worker-build.py',root/'scripts/radio-worker-build.py')
    proof=build/'bundled'/builder.RECEIPT
    shutil.copyfile(out/builder.RECEIPT,proof)
    digest=builder.digest(proof)
    bundle={'embeddedResources':{
        'AIRPODS_RADIO_WORKER_X64':receipt['artifacts']['DriverTool.exe'].lower(),
        'AIRPODS_DOTNET_LICENSE':receipt['artifacts']['dotnet-LICENSE.txt'].lower(),
        'AIRPODS_DOTNET_NOTICES':receipt['artifacts']['dotnet-THIRD-PARTY-NOTICES.txt'].lower()}}
    assert packager.verify_worker_provenance(build,root,digest,bundle)==digest
    assert rejected(lambda:packager.verify_worker_provenance(build,root,None,bundle))
    print('PASS future_package_gate_requires_matching_receipt_digest')
    changed={'embeddedResources':dict(bundle['embeddedResources'],AIRPODS_RADIO_WORKER_X64='0'*64)}
    assert rejected(lambda:packager.verify_worker_provenance(build,root,digest,changed))
    print('PASS package_gate_compares_actual_embedded_worker_hash')
    put(linked,b'changed after desktop build')
    assert rejected(lambda:packager.verify_worker_provenance(build,root,digest,bundle))
    print('PASS package_gate_rechecks_live_worker_source_after_build')
print('RESULT failures=0 tests=9')
