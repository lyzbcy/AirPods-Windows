"""Offline tests for committed candidate source parity; no build or hardware."""
from pathlib import Path
import importlib.util
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('audit_source', ROOT / 'scripts/audit-candidate-source.py')
audit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(audit)

with tempfile.TemporaryDirectory() as tmp:
    base = Path(tmp)
    repo = base / 'git'; repo.mkdir()
    local = base / 'build-source'; local.mkdir()
    def put(folder, name, data):
        path = folder / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
    def run(*args):
        subprocess.run(['git', '-C', str(repo), '-c', 'core.autocrlf=false', *args],
                       check=True, capture_output=True, timeout=15)
    run('init')
    source = 'advanced/AirPodsBuddy.Transport/Existing.cs'
    gone = 'advanced/AirPodsBuddy.Transport/Gone.cs'
    new = 'advanced/AirPodsBuddy.Transport/Nested/New.cs'
    for name, data in [('lib/exact.ahk', b'one\n'),
                       ('lib/eol.ahk', b'two\n'),
                       ('assets/binary.png', b'bytes\n'),
                       ('lib/changed.ahk', b'old\n'),
                       ('lib/committed-only.ahk', b'committed\n'),
                       (source, b'source\n'), (gone, b'gone\n')]:
        put(repo, name, data)
    run('add', '.')
    run('-c', 'user.name=Offline fixture', '-c', 'user.email=fixture@example.invalid',
        'commit', '-m', 'synthetic audit fixture')
    commit, names = audit.commit_tree(repo)
    assert len(commit) == 40 or len(commit) == 64
    # A dirty checkout must not replace the authoritative committed blob.
    put(repo, 'lib/changed.ahk', b'new\n')
    blobs = audit.committed_blobs(repo, commit, names)
    assert blobs['lib/changed.ahk'] == b'old\n'
    print('PASS reads_commit_objects_not_dirty_checkout')
    for name, data in [('lib/exact.ahk', b'one\n'),
                       ('lib/eol.ahk', b'two\r\n'),
                       ('assets/binary.png', b'bytes\r\n'),
                       ('lib/changed.ahk', b'new\n'),
                       ('lib/uncommitted.ahk', b'private\n'),
                       ('tools/ahk2exe_stable/Ahk2Exe.exe', b'fixture'),
                       ('tools/unexpected.exe', b'fixture'),
                       (source, b'source\n'), (new, b'new\n'),
                       ('advanced/AirPodsBuddy.Transport/obj/generated.cs', b'exclude\n')]:
        put(local, name, data)
    expected = set(blobs) | {'lib/uncommitted.ahk', 'tools/ahk2exe_stable/Ahk2Exe.exe', 'tools/unexpected.exe'}
    report = audit.compare(local, expected, blobs, audit.LOCAL_TOOLS)
    assert 'lib/exact.ahk' in report['exact'] and 'lib/eol.ahk' in report['lineEndingsOnly']
    print('PASS exact_and_text_newline_only_are_distinguished')
    assert 'assets/binary.png' in report['different'] and 'lib/changed.ahk' in report['different']
    print('PASS binary_newline_differences_and_source_drift_are_not_ignored')
    assert report['localTools'] == ['tools/ahk2exe_stable/Ahk2Exe.exe']
    assert 'tools/unexpected.exe' in report['missingCommitted']
    print('PASS only_the_two_known_local_compilers_are_exempt')
    assert 'lib/uncommitted.ahk' in report['missingCommitted']
    assert 'lib/committed-only.ahk' in report['missingLocal']
    print('PASS missing_git_and_missing_local_sources_are_independent')
    assert audit.worker_inventory(local, names) == {source, gone, new}
    worker = audit.compare(local, audit.worker_inventory(local, names), blobs)
    assert worker['exact'] == [source] and worker['missingCommitted'] == [new] and worker['missingLocal'] == [gone]
    print('PASS worker_inventory_compares_both_sides_and_excludes_build_outputs')
    try:
        audit.committed_blobs(repo, commit, {'does-not-exist.cs'})
    except ValueError:
        pass
    else:
        raise AssertionError('missing committed file accepted')
    print('PASS missing_git_blob_cannot_be_silently_ignored')

print('RESULT failures=0 tests=7')
