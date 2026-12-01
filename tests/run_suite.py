"""Run offline regressions; this runner never connects devices or deploys the app."""
from pathlib import Path
import argparse, json, os, subprocess, sys

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument('--output', type=Path, default=root/'verification/2026-09-26-ks/offline')
args = parser.parse_args()
args.output.mkdir(parents=True, exist_ok=True)
sys.stdout.reconfigure(encoding='utf-8')
env = {k: v for k, v in os.environ.items() if k.lower() != 'psmodulepath'}
commands = [
    ('behavior', ['python', 'tests/run_behavior.py', 'airpods_buddy.ahk']),
    ('device_classifier', ['python', 'tests/device_classifier_test.py']),
    ('live_audio_extractor', ['python', 'tests/live_audio_extractor_test.py']),
    ('feedback_consent', ['python', 'tests/feedback_consent_test.py']),
    ('feedback_relay_worker', ['powershell','-NoProfile','-ExecutionPolicy','Bypass','-File','tests/feedback_relay_worker_test.ps1']),
    ('private_diagnostics', ['python', 'tests/diagnostics_test.py']),
    ('standards_logging', ['python', 'tests/standards_logging_test.py']),
    ('call_audio', ['python', 'tests/call_audio_test.py']),
    ('state', ['python', 'tests/run_state_tests.py']),
    ('resource_identity', ['python', 'tests/resource_identity_test.py']),
    ('ks_retry', ['python', 'tests/ks_retry_behavior.py']),
    ('p0_timeline', ['python', 'tests/p0_timeline.py', '--self-test']),
    ('strict_gate', ['python', 'tests/strict_gate.py', '--self-test']),
    ('release_precheck', ['python', 'tests/release_precheck_test.py']),
    ('package_windows_release', ['python', 'tests/package_windows_release_test.py']),
    ('candidate_source_audit', ['python', 'tests/candidate_source_audit_test.py']),
    ('radio_worker_build', ['python', 'tests/radio_worker_build_test.py']),
    ('audio_sessions', ['python', 'tests/audio_sessions.py', '--self-test']),
    ('duplex_call_observation', ['python', 'tests/duplex_call_observation.py', '--self-test']),
    ('motion_intent', ['python', 'tests/motion_intent_test.py']),
    ('motion_preview', ['python', 'tests/motion_preview_test.py']),
    ('radio_wait_state', ['python', 'tests/run_ahk.py', 'tests/radio_wait_state_test.ahk']),
    ('wpods_stereo_capture', ['python', 'tests/run_ahk.py', 'tests/wpods_stereo_capture_test.ahk']),
    ('target_endpoint', ['python', 'tests/target_endpoint_test.py']),
    ('audio', ['python', 'tests/run_ahk.py', 'tests/audio_routing_test.ahk']),
    ('background', ['python', 'tests/run_ahk.py', 'tests/background_job_test.ahk']),
    ('rpc', ['node', 'tests/rpc_test.cjs']),
    ('agent_help', ['node', 'tests/agent_help_test.cjs']),
    ('tray_popup', ['node', 'tests/tray_popup_test.cjs']),
    ('tray_popup_host', ['python', 'tests/tray_popup_host_test.py']),
    ('pet_popup', ['node', 'tests/pet_popup_test.cjs']),
    ('pet_lifecycle', ['python', 'tests/pet_lifecycle_test.py']),
    ('pet_ready_race', ['python', 'tests/pet_ready_race_test.py']),
    ('pet_reentrancy', ['python', 'tests/pet_reentrancy_test.py']),
]
for name, script in [('windows','windows_regression.ps1'), ('update_health','update_health_test.ps1'), ('ks_backend','ks_backend_test.ps1'), ('mic_migration','mic_migration_test.ps1'), ('adapter_event_summary','adapter_event_summary_test.ps1'), ('os_battery_probe','os_battery_probe_test.ps1'), ('radio_driver_compatibility','radio_driver_compatibility_test.ps1'), ('wpods_setup','wpods_setup_test.ps1'), ('usbip_setup','usbip_setup_test.ps1')]:
    commands.append((name, ['powershell','-NoProfile','-ExecutionPolicy','Bypass','-File','tests/'+script]))
records = []
for name, command in commands:
    p = subprocess.run(command, cwd=root, env=env, capture_output=True, timeout=120)
    output = (p.stdout+p.stderr).decode('utf-8-sig', errors='replace')
    (args.output/(name+'.txt')).write_text(output, encoding='utf-8')
    record = {'name':name, 'command':subprocess.list2cmdline(command), 'input':command[-1], 'exit':p.returncode,
              'passes':sum(line.startswith('PASS ') for line in output.splitlines()), 'output':output}
    records.append(record)
    (args.output/'results.json').write_text(json.dumps(records, ensure_ascii=False, indent=2), encoding='utf-8')
    print(name, 'PASS='+str(record['passes']), 'EXIT='+str(p.returncode), flush=True)
    if p.returncode:
        print(output)
        raise SystemExit(p.returncode)
print('OFFLINE_PASS assertions='+str(sum(r['passes'] for r in records))+' suites='+str(len(records)))
