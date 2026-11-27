"""Embed the pinned upstream USB/IP package in a local AirPods Buddy build."""

import argparse
import ctypes
from ctypes import wintypes
import hashlib
import json
from pathlib import Path
import shutil
import tempfile


EXPERIMENT_EXE = 'AirPodsBuddy-USBIP-experiment.exe'
RESOURCE_HASHES = {
    'AIRPODS_USBIP_0981_X64':
        '38cad6d4432b52d5bb9409d9ad03b72fdffc4ada4cd3a48fbeca1a2752a8518a',
    'AIRPODS_USBIP_LICENSE':
        '723572b1487231edcc3a2594da30961c693da7a0d7b676ca718fe3391920b8ca',
}
RT_RCDATA = 10


def digest(data):
    return hashlib.sha256(data).hexdigest()


def resource_api():
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    ptr = ctypes.c_void_p
    for name, restype, argtypes in (
        ('BeginUpdateResourceW', ptr, [wintypes.LPCWSTR, wintypes.BOOL]),
        ('UpdateResourceW', wintypes.BOOL,
         [ptr, ptr, wintypes.LPCWSTR, wintypes.WORD, ptr, wintypes.DWORD]),
        ('EndUpdateResourceW', wintypes.BOOL, [ptr, wintypes.BOOL]),
        ('LoadLibraryExW', ptr, [wintypes.LPCWSTR, ptr, wintypes.DWORD]),
        ('FreeLibrary', wintypes.BOOL, [ptr]),
        ('FindResourceW', ptr, [ptr, wintypes.LPCWSTR, ptr]),
        ('SizeofResource', wintypes.DWORD, [ptr, ptr]),
        ('LoadResource', ptr, [ptr, ptr]),
        ('LockResource', ptr, [ptr]),
    ):
        fn = getattr(kernel, name)
        fn.restype, fn.argtypes = restype, argtypes
    return kernel


def checked(value):
    if not value:
        raise ctypes.WinError(ctypes.get_last_error())
    return value


def write_resources(kernel, exe, resources):
    update = checked(kernel.BeginUpdateResourceW(str(exe), False))
    try:
        for name, data in resources.items():
            buffer = ctypes.create_string_buffer(data)
            checked(kernel.UpdateResourceW(update, RT_RCDATA, name, 0, buffer, len(data)))
    except BaseException:
        kernel.EndUpdateResourceW(update, True)
        raise
    checked(kernel.EndUpdateResourceW(update, False))


def verify_resources(kernel, exe, expected_hashes):
    # LOAD_LIBRARY_AS_DATAFILE reads the PE resources without executing the image.
    module = checked(kernel.LoadLibraryExW(str(exe), None, 2))
    try:
        for name, sha256 in expected_hashes.items():
            resource = checked(kernel.FindResourceW(module, name, RT_RCDATA))
            length = checked(kernel.SizeofResource(module, resource))
            data = checked(kernel.LockResource(checked(kernel.LoadResource(module, resource))))
            if digest(ctypes.string_at(data, length)) != sha256:
                raise ValueError(f'Embedded resource hash mismatch: {name}')
    finally:
        kernel.FreeLibrary(module)


def bundle(build, installer, license_file, output_dir, worker_dir=None):
    selected = (installer.read_bytes(), license_file.read_bytes())
    resources = dict(zip(RESOURCE_HASHES, selected))
    for name, data in resources.items():
        if digest(data) != RESOURCE_HASHES[name]:
            raise ValueError(f'Pinned upstream hash mismatch: {name}')

    if worker_dir is not None:
        worker = (worker_dir / 'DriverTool.exe').read_bytes()
        pe_header = int.from_bytes(worker[0x3c:0x40], 'little')
        if (not worker.startswith(b'MZ') or worker[pe_header:pe_header + 6] != b'PE\0\0\x64\x86'
                or len(worker) > 50 * 1024 * 1024):
            raise ValueError('Expected a published Windows x64 worker under 50 MiB')
        runtime_license = (worker_dir / 'dotnet-LICENSE.txt').read_bytes()
        runtime_notices = (worker_dir / 'dotnet-THIRD-PARTY-NOTICES.txt').read_bytes()
        if not runtime_license.strip() or not runtime_notices.strip():
            raise ValueError('The runtime licence and third-party notices must be present')
        resources.update({
            'AIRPODS_RADIO_WORKER_X64': worker,
            'AIRPODS_RADIO_WORKER_SHA256': digest(worker).encode('ascii'),
            'AIRPODS_DOTNET_LICENSE': runtime_license,
            'AIRPODS_DOTNET_NOTICES': runtime_notices,
        })
    expected_hashes = {name: digest(data) for name, data in resources.items()}

    manifest = json.loads((build / 'build-manifest.json').read_text(encoding='utf-8-sig'))
    output_dir.mkdir()  # Use a new directory so no existing build can be overwritten.
    output = output_dir / EXPERIMENT_EXE
    kernel = resource_api()
    with tempfile.TemporaryDirectory(dir=output_dir) as temporary:
        staged = Path(temporary) / EXPERIMENT_EXE
        shutil.copyfile(build / 'AirPodsBuddy.exe', staged)
        base_digest = digest(staged.read_bytes())
        if base_digest != manifest['sha256'].lower():
            raise ValueError('Base EXE hash differs from its build manifest')
        write_resources(kernel, staged, resources)
        verify_resources(kernel, staged, expected_hashes)
        receipt = {
            'baseVersion': manifest['version'],
            'baseSha256': base_digest,
            'experimentSha256': digest(staged.read_bytes()),
            'embeddedResources': expected_hashes,
        }
        staged.rename(output)
    (output_dir / 'usbip-win2-LICENSE.txt').write_bytes(selected[1])
    if worker_dir is not None:
        (output_dir / 'dotnet-LICENSE.txt').write_bytes(resources['AIRPODS_DOTNET_LICENSE'])
        (output_dir / 'dotnet-THIRD-PARTY-NOTICES.txt').write_bytes(resources['AIRPODS_DOTNET_NOTICES'])
    (output_dir / 'bundle-receipt.json').write_text(json.dumps(receipt, indent=2) + '\n',
                                                   encoding='utf-8')
    return output


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--build-dir', type=Path, required=True)
    parser.add_argument('--installer', type=Path, required=True)
    parser.add_argument('--license', type=Path, required=True)
    parser.add_argument('--output-dir', type=Path, required=True)
    parser.add_argument('--worker-dir', type=Path)
    args = parser.parse_args()
    print(bundle(args.build_dir.resolve(), args.installer, args.license, args.output_dir.resolve(), args.worker_dir))


if __name__ == '__main__':
    main()
