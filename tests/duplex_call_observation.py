"""Independent read-only duplex observation for a user-initiated voice call.

No stream initialization, audio buffer access, playback, route changes, or
Bluetooth requests. Endpoint identifiers and session process IDs are held only
in memory; stdout contains aggregate status and format metadata, not device IDs.
An observed stereo mix is NOT proof of the physical headset microphone or sound.
"""
import argparse
import ctypes as C
from ctypes import wintypes as W
import json
import re
import sys
import time
from audio_sessions import snapshot, ENDPOINT

OK = '0x00000000'


def validate_pair(render, capture):
    if not (ENDPOINT.fullmatch(render or '') and render.startswith('{0.0.0.')
            and ENDPOINT.fullmatch(capture or '') and capture.startswith('{0.0.1.')):
        raise ValueError('one exact render and one exact capture endpoint required')
    return [render, capture]


def active_summary(item):
    if not isinstance(item, dict) or item.get('endpointState') != 1 or item.get('errors'):
        return 'unknown'
    sessions = item.get('sessions')
    if not isinstance(sessions, list) or any(r.get('stateHresult') != OK or
                                            r.get('state') not in ('Active', 'Inactive', 'Expired')
                                            for r in sessions):
        return 'unknown'
    return 'active' if any(r['state'] == 'Active' for r in sessions) else 'inactive'


def process_correlation(pairs, expected_pid=None):
    active_sets = []
    incomplete = False
    for pair in pairs:
        for endpoint in pair:
            if active_summary(endpoint) != 'active':
                return 'unavailable'
            process_ids = set()
            for row in endpoint['sessions']:
                if row['state'] != 'Active':
                    continue
                pid = row.get('pid')
                # Other success HRESULTs can return the creator of a multi-process session.
                if row.get('pidHresult') == OK and type(pid) is int and 0 < pid <= 0xffffffff:
                    process_ids.add(pid)
                else:
                    incomplete = True
            active_sets.append(process_ids)
    common = set.intersection(*active_sets)
    if common and (expected_pid is None or expected_pid in common):
        return 'matched'
    return 'unavailable' if incomplete else 'not_observed'


def safe_format(value):
    if not isinstance(value, dict):
        return None
    ch, rate, bits = (value.get(k) for k in ('channels', 'sampleRate', 'bits'))
    if not all(type(x) is int for x in (ch, rate, bits)):
        return None
    if not(1 <= ch <= 32 and 8000 <= rate <= 384000 and bits in (8, 16, 24, 32, 64)):
        return None
    mask = value.get('channelMask')
    if type(mask) is not int or not 0 < mask <= 0xffffffff or mask.bit_count() != ch:
        mask = None
    return {'channels': ch, 'sampleRate': rate, 'bits': bits, 'channelMask': mask}


def assess(before, after, render_format, capture_format, expected_pid=None):
    """Require active endpoint sessions on both sides of the format query."""
    states = [[active_summary(row) for row in pair] for pair in (before, after)]
    render_mix = safe_format(render_format)
    correlation = process_correlation((before, after), expected_pid)
    out = {
        'status': 'insufficient_observation',
        'renderActiveBeforeAfter': [states[0][0], states[1][0]],
        'captureActiveBeforeAfter': [states[0][1], states[1][1]],
        'renderMixFormat': render_mix,
        'captureMixFormat': safe_format(capture_format),
        'bothDirectionsProcessCorrelation': correlation,
        'specifiedCallProcess': expected_pid is not None,
        'frontLeftRightMixObserved': (
            render_mix['channels'] == 2 and render_mix['channelMask'] == 0x3
            if render_mix is not None and render_mix['channelMask'] is not None else None),
        'physicalMicVerified': False,
        'audibleStereoVerified': False,
        'readOnly': True,
    }
    if any(state != 'active' for group in states for state in group):
        return out
    # A stereo music app and unrelated recording app do not establish one
    # duplex call, even when the operator did not supply a process ID.
    if correlation != 'matched':
        out['status'] = 'call_process_not_correlated'
    elif out['renderMixFormat'] is None or out['captureMixFormat'] is None:
        out['status'] = 'format_unavailable'
    elif out['renderMixFormat']['channels'] == 1:
        out['status'] = 'mono_mix_observed'
    else:
        out['status'] = 'multichannel_mix_observed_not_proof'
    return out


def read_mix_formats(ids):
    # Only query the shared audio engine's mix format, never create a stream.
    ole = C.OleDLL('ole32')
    HRESULT, PTR = C.c_long, C.c_void_p

    class GUID(C.Structure):
        _fields_ = [('a', W.DWORD), ('b', W.WORD), ('c', W.WORD), ('d', C.c_ubyte * 8)]

    class FORMAT(C.Structure):
        _pack_ = 1
        _fields_ = [('tag', W.WORD), ('channels', W.WORD), ('rate', W.DWORD),
                    ('average', W.DWORD), ('align', W.WORD), ('bits', W.WORD),
                    ('extra', W.WORD)]

    def guid(s):
        g = GUID()
        ole.CLSIDFromString(s, C.byref(g))
        return g

    def call(obj, slot, types, *args):
        table = C.cast(obj, C.POINTER(C.POINTER(PTR))).contents
        fn = C.WINFUNCTYPE(HRESULT, PTR, *types)(table[slot])
        hr = fn(obj, *args)
        if hr < 0:
            raise OSError('COM metadata query failed')
        return hr

    def release(obj):
        if obj:
            table = C.cast(obj, C.POINTER(C.POINTER(PTR))).contents
            C.WINFUNCTYPE(W.DWORD, PTR)(table[2])(obj)

    ole.CoInitialize(None)
    enumerator = PTR()
    try:
        cls = guid('{BCDE0395-E52F-467C-8E3D-C4579291692E}')
        iid = guid('{A95664D2-9614-4F35-A746-DE8DB63617E6}')
        ole.CoCreateInstance(C.byref(cls), None, 23, C.byref(iid), C.byref(enumerator))
        result = []
        for endpoint in ids:
            device, client, fmt = PTR(), PTR(), PTR()
            try:
                call(enumerator, 5, [W.LPCWSTR, C.POINTER(PTR)], endpoint, C.byref(device))
                state = W.DWORD()
                call(device, 6, [C.POINTER(W.DWORD)], C.byref(state))
                if state.value != 1:
                    result.append(None)
                    continue
                client_iid = guid('{1CB9AD4C-DBFA-4C32-B178-C2F568A703B2}')
                call(device, 3, [C.POINTER(GUID), W.DWORD, PTR, C.POINTER(PTR)],
                     C.byref(client_iid), 23, None, C.byref(client))
                call(client, 8, [C.POINTER(PTR)], C.byref(fmt))
                if not fmt:
                    result.append(None)
                    continue
                mix = C.cast(fmt, C.POINTER(FORMAT)).contents
                channel_mask = None
                if mix.tag == 0xfffe and mix.extra >= 22:
                    channel_mask = C.c_uint32.from_address(fmt.value + C.sizeof(FORMAT) + 2).value
                result.append({'channels': int(mix.channels), 'sampleRate': int(mix.rate),
                               'bits': int(mix.bits), 'channelMask': channel_mask})
            except (OSError, ValueError):
                result.append(None)
            finally:
                if fmt:
                    ole.CoTaskMemFree(fmt)
                release(client)
                release(device)
        return result
    finally:
        release(enumerator)
        ole.CoUninitialize()


def observe(ids, session_reader=snapshot, format_reader=read_mix_formats, expected_pid=None):
    before = session_reader(ids)
    render, capture = format_reader(ids)
    after = session_reader(ids)
    return assess(before, after, render, capture, expected_pid)



def observe_window(ids, duration, interval, expected_pid, observer=observe,
                   clock=time.monotonic, sleep=time.sleep):
    """Bounded, serial sampling of a user-initiated call's metadata.

    Require the same explicit call PID at every point, but never persist it.
    Sampling cannot prove continuous activity between measurements, sound,
    microphone provenance, or restoration after the call.
    """
    if not (type(duration) is int and 30 <= duration <= 180
            and type(interval) is int and 5 <= interval <= 30
            and duration % interval == 0 and duration >= 2 * interval
            and type(expected_pid) is int and 0 < expected_pid <= 0xffffffff):
        raise ValueError('window requires 30-180s, 5-30s divisible interval, at least 3 samples and an explicit call process')
    ids = validate_pair(*ids)
    planned = list(range(0, duration + 1, interval))
    samples = []
    result = {
        'status': 'window_incomplete',
        'plannedDurationSeconds': duration,
        'sampleIntervalSeconds': interval,
        'plannedSamples': len(planned),
        'samples': samples,
        'specifiedCallProcess': True,
        'continuousBetweenSamplesVerified': False,
        'physicalMicVerified': False,
        'audibleStereoVerified': False,
        'recoveryVerified': False,
        'readOnly': True,
        'evidenceKind': 'sampled_endpoint_metadata_only',
    }
    start = clock()
    baseline = None
    try:
        for offset in planned:
            now = clock() - start
            if now < offset:
                sleep(offset - now)
            started = clock() - start
            # A slow metadata query must not cause a burst of catch-up queries
            # or turn missed instants into claimed observations.
            if started > offset + 1:
                result['status'] = 'window_schedule_overrun'
                result['firstUnobservedOffsetSeconds'] = offset
                break
            try:
                observation = observer(ids, expected_pid=expected_pid)
            except Exception:
                result['status'] = 'window_query_unavailable'
                result['firstUnobservedOffsetSeconds'] = offset
                break
            sample = {
                'offsetSeconds': offset,
                'startedSeconds': round(started, 3),
                'finishedSeconds': round(clock() - start, 3),
                # Only the existing aggregate assessment fields are retained.
                'status': observation['status'],
                'renderActiveBeforeAfter': observation['renderActiveBeforeAfter'],
                'captureActiveBeforeAfter': observation['captureActiveBeforeAfter'],
                'bothDirectionsProcessCorrelation': observation['bothDirectionsProcessCorrelation'],
                'frontLeftRightMixObserved': observation['frontLeftRightMixObserved'],
                'renderMixFormat': observation['renderMixFormat'],
                'captureMixFormat': observation['captureMixFormat'],
            }
            samples.append(sample)
            if (sample['status'] != 'multichannel_mix_observed_not_proof'
                    or sample['bothDirectionsProcessCorrelation'] != 'matched'
                    or sample['frontLeftRightMixObserved'] is not True
                    or sample['renderActiveBeforeAfter'] != ['active', 'active']
                    or sample['captureActiveBeforeAfter'] != ['active', 'active']):
                result['status'] = 'window_stopped_insufficient_metadata'
                result['firstInsufficientOffsetSeconds'] = offset
                break
            formats = (sample['renderMixFormat'], sample['captureMixFormat'])
            if baseline is None:
                baseline = formats
            elif formats != baseline:
                result['status'] = 'window_format_changed'
                result['firstChangedOffsetSeconds'] = offset
                break
        else:
            result['status'] = 'sampled_duplex_stereo_metadata_not_proof'
    except KeyboardInterrupt:
        result['status'] = 'window_interrupted'
    result['observedSamples'] = len(samples)
    result['elapsedSeconds'] = round(clock() - start, 3)
    return result


def self_test():
    r = '{0.0.0.00000000}.{11111111-1111-1111-1111-111111111111}'
    c = '{0.0.1.00000000}.{22222222-2222-2222-2222-222222222222}'
    assert validate_pair(r, c) == [r, c]
    for a, b in ((c,r),(r,r),('bad',c)):
        try:
            validate_pair(a,b)
        except ValueError:
            pass
        else:
            raise AssertionError('wrong flow accepted')
    print('PASS exact_render_capture_pair')
    active = {'endpointState':1,'errors':[],'sessions':[
        {'state':'Active','stateHresult':OK,'pid':12345,'pidHresult':OK}]}
    idle = {'endpointState':1,'errors':[],'sessions':[]}
    error = {'endpointState':1,'errors':['private'],'sessions':[]}
    stereo={'channels':2,'sampleRate':48000,'bits':32,'channelMask':0x3}
    mono={'channels':1,'sampleRate':8000,'bits':16}
    result=assess([active,active],[active,active],stereo,mono)
    assert result['status']=='multichannel_mix_observed_not_proof'
    assert not result['physicalMicVerified'] and not result['audibleStereoVerified']
    assert '12345' not in json.dumps(result)
    print('PASS stereo_metadata_never_claims_physical_mic_or_hearing')
    assert result['frontLeftRightMixObserved'] and result['bothDirectionsProcessCorrelation']=='matched'
    for mask, expected in ((0x30, False), (0x1, None), (0, None), (True, None), (None, None)):
        alternate = assess([active,active],[active,active],dict(stereo, channelMask=mask),mono)
        assert alternate['frontLeftRightMixObserved'] is expected
    print('PASS only_explicit_front_left_right_mask_counts_as_stereo_layout')
    other = dict(active, sessions=[dict(active['sessions'][0], pid=56789)])
    unrelated = assess([active,other],[active,other],stereo,mono,expected_pid=12345)
    assert unrelated['status']=='call_process_not_correlated'
    assert unrelated['bothDirectionsProcessCorrelation']=='not_observed'
    unspecified = assess([active,other],[active,other],stereo,mono)
    assert unspecified['status']=='call_process_not_correlated'
    assert unspecified['bothDirectionsProcessCorrelation']=='not_observed'
    replaced = assess([active,active],[other,other],stereo,mono)
    assert replaced['status']=='call_process_not_correlated'
    assert replaced['bothDirectionsProcessCorrelation']=='not_observed'
    assert assess([active,active],[active,active],stereo,mono,expected_pid=12345)['bothDirectionsProcessCorrelation']=='matched'
    print('PASS unrelated_or_replaced_sessions_do_not_prove_a_single_call_is_duplex')
    shared = dict(active, sessions=[dict(active['sessions'][0], pidHresult='0x0889000D')])
    unknown = assess([active,active],[active,shared],stereo,mono,expected_pid=12345)
    assert unknown['status']=='call_process_not_correlated'
    assert unknown['bothDirectionsProcessCorrelation']=='unavailable'
    assert assess([active,active],[active,shared],stereo,mono)['status']=='call_process_not_correlated'
    assert '12345' not in json.dumps(unknown)
    print('PASS shared_session_creator_id_is_not_single_process_evidence')
    assert assess([active,active],[active,active],mono,mono)['status']=='mono_mix_observed'
    print('PASS classic_mono_observation')
    assert assess([active,idle],[active,active],stereo,mono)['status']=='insufficient_observation'
    assert assess([active,active],[idle,active],stereo,mono)['status']=='insufficient_observation'
    print('PASS streams_must_be_active_before_and_after')
    assert assess([active,error],[active,active],stereo,mono)['status']=='insufficient_observation'
    print('PASS query_failure_is_unknown')
    assert assess([active,active],[active,active],{'channels':True,'sampleRate':48000,'bits':32},mono)['status']=='format_unavailable'
    print('PASS invalid_format_fails_closed')
    calls=[]
    def sessions(ids):
        calls.append('sessions')
        assert ids==[r,c]
        return [active,active]
    def formats(ids):
        calls.append('formats')
        return stereo,mono
    assert observe([r,c],sessions,formats,expected_pid=12345)['status']=='multichannel_mix_observed_not_proof'
    assert calls==['sessions','formats','sessions']
    print('PASS observes_around_mix_query_without_stream_operations')


    class FixtureClock:
        now = 0.0
        def __call__(self):
            return self.now
        def sleep(self, seconds):
            assert seconds >= 0
            self.now += seconds

    def window_fixture(outcomes, query_seconds=0.2, duration=60, interval=10):
        clock = FixtureClock()
        times = []
        def reader(ids, expected_pid):
            assert ids == [r,c] and expected_pid == 12345
            times.append(round(clock(), 3))
            clock.sleep(query_seconds)
            item = outcomes[min(len(times)-1,len(outcomes)-1)]
            if isinstance(item, BaseException):
                raise item
            return item
        result = observe_window([r,c],duration,interval,12345,reader,clock,clock.sleep)
        return result, times

    sample=assess([active,active],[active,active],stereo,mono,expected_pid=12345)
    assert sample['frontLeftRightMixObserved']
    complete,times=window_fixture([dict(sample, privatePid=12345)])
    assert times == [0,10,20,30,40,50,60]
    assert complete['status']=='sampled_duplex_stereo_metadata_not_proof'
    assert complete['observedSamples']==complete['plannedSamples']==7 and complete['elapsedSeconds']==60.2
    assert all(not complete[field] for field in ('continuousBetweenSamplesVerified','physicalMicVerified',
                                                  'audibleStereoVerified','recoveryVerified'))
    assert '12345' not in json.dumps(complete) and 'privatePid' not in json.dumps(complete)
    print('PASS bounded_window_samples_same_explicit_process_without_identifiers_or_acoustic_claims')

    interrupted=assess([active,idle],[active,active],stereo,mono,expected_pid=12345)
    partial,times=window_fixture([sample,interrupted])
    assert partial['status']=='window_stopped_insufficient_metadata' and times==[0,10]
    assert partial['firstInsufficientOffsetSeconds']==10 and partial['observedSamples']==2
    print('PASS long_window_stops_on_first_inactive_endpoint')

    switched=assess([active,other],[active,other],stereo,mono,expected_pid=12345)
    partial,times=window_fixture([sample,switched])
    assert partial['status']=='window_stopped_insufficient_metadata' and times==[0,10]
    no_mask=assess([active,active],[active,active],dict(stereo,channelMask=None),mono,expected_pid=12345)
    partial,times=window_fixture([sample,no_mask])
    assert partial['status']=='window_stopped_insufficient_metadata' and times==[0,10]
    print('PASS long_window_rejects_changed_process_or_uncertain_left_right_layout')

    changed=assess([active,active],[active,active],dict(stereo,sampleRate=44100),mono,expected_pid=12345)
    partial,times=window_fixture([sample,changed])
    assert partial['status']=='window_format_changed' and partial['firstChangedOffsetSeconds']==10 and times==[0,10]
    print('PASS long_window_does_not_hide_mix_format_changes')

    overrun,times=window_fixture([sample],query_seconds=12)
    assert times==[0] and overrun['status']=='window_schedule_overrun'
    assert overrun['firstUnobservedOffsetSeconds']==10 and overrun['observedSamples']==1
    print('PASS slow_probe_does_not_burst_or_claim_missed_samples')

    unavailable,times=window_fixture([sample,RuntimeError('private endpoint 12345')])
    assert unavailable['status']=='window_query_unavailable' and unavailable['observedSamples']==1
    assert '12345' not in json.dumps(unavailable) and 'private endpoint' not in json.dumps(unavailable)
    cancelled,times=window_fixture([sample,KeyboardInterrupt()])
    assert cancelled['status']=='window_interrupted' and cancelled['observedSamples']==1
    print('PASS long_window_keeps_partial_results_on_failure_or_cancel_without_private_errors')

    for d,i,pid in ((29,5,12345),(180,4,12345),(50,30,12345),(30,30,12345),
                    (60,10,None),(60,10,True),(181,10,12345)):
        try:
            observe_window([r,c],d,i,pid,lambda *_a,**_k: (_ for _ in ()).throw(AssertionError('queried invalid window')))
        except ValueError:
            pass
        else:
            raise AssertionError('invalid window accepted')
    print('PASS long_window_invalid_or_unspecified_process_is_rejected_before_queries')


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--render')
    p.add_argument('--capture')
    p.add_argument('--call-pid', type=int, help='require this app process to appear active on both endpoints, before and after')
    p.add_argument('--duration-seconds', type=int, help='optional 30-180s sampled metadata window; requires --call-pid')
    p.add_argument('--interval-seconds', type=int, default=10, help='window sample spacing, 5-30s')
    p.add_argument('--self-test',action='store_true')
    args=p.parse_args()
    if args.self_test:
        self_test()
        return 0
    try:
        ids=validate_pair(args.render,args.capture)
        if args.call_pid is not None and not 0 < args.call_pid <= 0xffffffff:
            raise ValueError('invalid call process')
        if args.duration_seconds is None:
            outcome=observe(ids, expected_pid=args.call_pid)
        else:
            outcome=observe_window(ids, args.duration_seconds, args.interval_seconds, args.call_pid)
        outcome['windowsBuild']=sys.getwindowsversion().build
        outcome['mixFormatCaveat']='LE Audio channel metadata may be unreliable before Windows build 26100.4484; no transport or acoustic proof'
        print(json.dumps(outcome,separators=(',',':')))
        if outcome['status'] == 'window_interrupted':
            return 130
        if outcome['status'] == 'window_query_unavailable':
            return 2
        return 0 if outcome['status'] in ('mono_mix_observed','multichannel_mix_observed_not_proof',
                                          'sampled_duplex_stereo_metadata_not_proof') else 3
    except (Exception,):
        # Never emit raw endpoint IDs, process/session information or exception strings.
        print(json.dumps({'status':'query_unavailable','readOnly':True,'physicalMicVerified':False,'audibleStereoVerified':False}))
        return 2


if __name__=='__main__':
    sys.exit(main())
