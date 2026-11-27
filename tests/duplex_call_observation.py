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
    if expected_pid is not None and correlation != 'matched':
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
    assert assess([active,active],[other,other],stereo,mono)['bothDirectionsProcessCorrelation']=='not_observed'
    assert assess([active,active],[active,active],stereo,mono,expected_pid=12345)['bothDirectionsProcessCorrelation']=='matched'
    print('PASS unrelated_or_replaced_sessions_do_not_prove_a_single_call_is_duplex')
    shared = dict(active, sessions=[dict(active['sessions'][0], pidHresult='0x0889000D')])
    unknown = assess([active,active],[active,shared],stereo,mono,expected_pid=12345)
    assert unknown['status']=='call_process_not_correlated'
    assert unknown['bothDirectionsProcessCorrelation']=='unavailable'
    assert '12345' not in json.dumps(unknown)
    print('PASS_shared_session_creator_id_is_not_single_process_evidence')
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


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--render')
    p.add_argument('--capture')
    p.add_argument('--call-pid', type=int, help='require this app process to appear active on both endpoints, before and after')
    p.add_argument('--self-test',action='store_true')
    args=p.parse_args()
    if args.self_test:
        self_test()
        return 0
    try:
        ids=validate_pair(args.render,args.capture)
        if args.call_pid is not None and not 0 < args.call_pid <= 0xffffffff:
            raise ValueError('invalid call process')
        outcome=observe(ids, expected_pid=args.call_pid)
        outcome['windowsBuild']=sys.getwindowsversion().build
        outcome['mixFormatCaveat']='LE Audio channel metadata may be unreliable before Windows build 26100.4484; no transport or acoustic proof'
        print(json.dumps(outcome,separators=(',',':')))
        return 0 if outcome['status'] in ('mono_mix_observed','multichannel_mix_observed_not_proof') else 3
    except (Exception,):
        # Never emit raw endpoint IDs, process/session information or exception strings.
        print(json.dumps({'status':'query_unavailable','readOnly':True,'physicalMicVerified':False,'audibleStereoVerified':False}))
        return 2


if __name__=='__main__':
    sys.exit(main())
