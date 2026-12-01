# Advanced Bluetooth transport

`recover-status` reads the protected journal and checks the exact device
without changing its driver or deleting the journal. A successful status
requires the original driver identity and a started, healthy PnP device.

`confirm-recovered` checks whether Windows already restored the exact saved
driver and started device, for example after the owner reconnects a USB radio.
It takes the same session lease as the worker and removes the physical recovery
record only after exact readback, with no pending virtual cleanup. It never
binds a driver. The advanced panel can run it through a local authenticated
pipe without an earbud address. Actual recovery and readback remain distinct.

The experimental `radio-export` diagnostic uses the same protected recovery
journal as `radio-probe`. It requires the exact radio instance and a 12-digit
hexadecimal Windows Bluetooth address through `AIRPODS_BUDDY_RADIO` and
`AIRPODS_BUDDY_TARGET`. It verifies the interface, publishes a loopback port
and bus ID for up to 45 seconds, and restores the saved driver after the server
exits. A pending recovery journal prevents takeover. Native export and Windows
virtual enumeration are still unverified. The loopback TCP test uses a
synthetic physical backend and exercises the real import and release paths.

With `radio-export anc`, `radio-export transparency`, `radio-export adaptive 55`,
or `radio-export off`, the diagnostic waits for the first import and selected
encrypted link, then reports requested and observed values separately. The
adaptive level is sent only after the peer reports Adaptive mode. The operator
must attach the local export with the installed USB/IP client. The diagnostic
is bounded by the export deadline. It selects identifiers and a local CID
that avoid observed Windows requests and channel allocations. Coexistence
has not been tested on hardware.

`usbip-client-check` locates the installed 0.9.8.1 x64 client through its
machine-wide installer record, checks the pinned executable hash, and reads
its version without touching the radio. `radio-auto [mode [level]]` uses that
client to attach only the current loopback export and detach the reported
virtual port before physical-driver recovery. The command uses one-shot
attach and does not register a persistent import. Attach and detach remain
unverified on the physical radio.

`radio-session` uses the same automatic import and accepts sequential commands
on standard input for the lifetime of one AAP channel and the same 45-second
export. After the `channel-open` message, `status` returns a `radio-state` record
with the latest subscribed mode and adaptive level without writing to the
earbuds. The value is null until the earbuds have reported it. Leaving
Adaptive clears the level until a new report is received in Adaptive mode.
Send one line at a time and wait for the result before sending
`anc`, `transparency`, `adaptive`, `off` or
`level 55`. Values from 0 through 100 are accepted for `level` after the peer
reports Adaptive mode. Results contain requested and observed values separately,
including a missing or different readback. Send `quit` or close input to
detach and restore the original driver. The opening message only confirms
the channel is ready to receive requests. The repeated-command test uses a
synthetic peer, and the command is not part of the installed UI.

`radio-session --pipe <nonce>` exposes the same command interface to one
Windows named-pipe client. Supply a freshly generated, 32-character GUID in
N format. The pipe name is `AirPodsBuddy-Radio-` plus the lowercase nonce.
It allows the process owner's Windows account and explicitly denies network
access. Connect locally with identification-level impersonation. Send each
command as a newline-terminated ASCII line of up to 24 bytes, and read JSON
lines in response. A truncated command on EOF has no effect. A client
disconnect ends the session and returns control to the normal cleanup path.
The offline test exercises a real same-account pipe with simulated USB and
AAP traffic. A UAC split-token client connection still needs verification.

The desktop-side `radio-client <nonce> <worker-pid>` relays commands
and responses between standard streams and this pipe. It checks the
actual server process ID before forwarding even a read-only request.
Launchers must pass the PID of the specific worker they launched and
keep its process handle for the lifetime of the client. The relay does
not start the worker or open a Bluetooth device. To include the separate
client process in the offline test, build DriverTool and pass the absolute
dotnet host and DriverTool.dll paths as the two test arguments after `--`.

The AutoHotkey host can use `lib/RadioControlPipe.ahk` directly. It checks
the server PID, polls without waiting for pipe data, rejects commands with
embedded line breaks, and allows one outstanding request. To include the
real AutoHotkey process in the test, run from the repository root and append
the absolute AutoHotkey64.exe path as a third argument. The test starts the
host's real native tray submenu without showing it and checks the selected
mode, observed level, and removal on stop.

For a separately launched diagnostic session, start the desktop application
with `/radio-session <nonce> <worker-pid>`. The application pins that process,
waits for a valid status response, and then adds the native tray submenu.
A right-click on the visible pet opens the same native menu. The controls
are removed when the session closes. Launching this way uses
the application's normal single-instance behavior. The tray does not
start a driver takeover, and the normal launch path does not attach to a
diagnostic session.

`radio-preflight` checks the protected recovery state and the currently present
PnP route of the headset selected through `AIRPODS_BUDDY_TARGET`. It outputs
only the check result and changes no device state. The resolver follows the
exact `BTHENUM` instance's parents to a started USB radio using `BTHUSB`. It
rejects ambiguous target nodes and radios beneath the USB/IP controller.
The 1.9.79 candidate additionally queries the exact radio's compatible-driver
list with SetupAPI, restricted to the in-box `winusb.inf`. A single generic
WINUSB match and an unchanged healthy original snapshot are required.
`NoCompatibleWinUsb` and `WinUsbCompatibilityUnavailable` respectively mean
no matching generic driver and an unavailable/ambiguous observation. Both stop
before creating a binding recovery journal or setting any device class.
This check is repeated before any WinUSB binding; restoration of the original
driver is still allowed independently of WinUSB compatibility.
[Microsoft compatible-driver list](https://learn.microsoft.com/en-us/windows/win32/api/setupapi/nf-setupapi-setupdibuilddriverinfolist)
and [in-box WinUSB matching](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/automatic-installation-of-winusb).
The current Windows 10 USB radio returns `NoCompatibleWinUsb`; before/after
readbacks remain healthy BTHUSB. A compatible result is only a prerequisite
for subsequent authorized hardware testing.
`radio-session --selected --pipe <nonce>` and `radio-mic --selected <vid> <pid>`
repeat this lookup before the normal recovery-protected takeover. These CLI
options remove the need to provide a raw radio instance to a future desktop
launcher. [Windows PnP device relations](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/retrieving-device-relations)

`radio-session --desktop <nonce> <owner-pid>` receives the selected address
from the desktop over the same private pipe. The worker pins the announced
desktop process, checks the actual named-pipe client PID, and requests one
fixed-length selection frame before any driver operation. The desktop checks
the worker PID before answering. A failed recovery or device preflight returns
only a fixed startup status and exits. After a successful selection the pipe
becomes the existing control stream when the AAP channel opens. This protocol
is exercised by the AutoHotkey menu test. The bundled desktop launcher is
available through the explicit advanced-panel action in 1.9.68 when the app
runs as an administrator. It verifies the embedded file and the protected
Program Files copy, starts it with a dedicated runtime cache and explicit
environment, and tracks the PID it started. The desktop command has a bounded
startup. Once ready it remains open until the owner closes the pipe, sends
`quit`, or the AAP session ends. The experimental command-line variants retain
their bounded import. Closing the desktop pipe during startup cancels pending
import or channel setup. A worker lease serializes the radio takeover and
ordinary recovery. Split-token UAC launch and physical Bluetooth recovery have
yet to be validated.

Once the desktop has received `channel-open`, ending control sends `quit`
after the outstanding reply. It keeps the pipe open to receive `radio-ended`.
The worker reports `Restored` only when the original driver was read back and
no physical or virtual recovery records remain. A pending journal, an attempt without proof, and
no binding attempt yield separate results. The desktop waits for worker exit
before displaying the result. A missing receipt cannot imply restoration.

This component implements the local USB/IP export handshake and URB dispatch used by the signed usbip-win2 client. Wire layout follows the [Linux USB/IP protocol](https://docs.kernel.org/usb/usbip_protocol.html). The implementation is independent of WPods source code.

Build and run the transport tests with a .NET 8 SDK.

```powershell
dotnet run --project advanced/tests/TransportTests.csproj -c Release
```

The tests use local TCP connections and a synthetic device. They cover fragmented requests, malformed input, device matching, exclusive import, transfer cancellation, and sequence reuse. They do not load drivers or send Bluetooth commands.

The server binds only IPv4 loopback and exports exactly the descriptor passed by its owner. Control, bulk and interrupt transfer behavior is unchanged. An isochronous IN request preserves each packet's offset and size. A backend implementing `IUsbIsoInputDevice` returns compact input bytes and per-packet completion status. Other backends return a per-packet unsupported result, and isochronous OUT is unsupported. The TCP tests use synthetic data and do not validate the signed Windows client's interpretation. WinUsbRadio still supports control, bulk and interrupt transfers and does not execute isochronous requests.

`UsbAudioMicrophone` provides a separate, full-speed USB Audio 1.0 capture device on bus ID `1-2`. It describes mono PCM16 at 48 kHz and uses [the USB-IF Audio 1.0 microphone topology](https://www.usb.org/sites/default/files/audio10.pdf). The owner supplies its USB IDs and its audio source. Control transfers select the zero-bandwidth or streaming interface, and source data is accepted only for the active stream generation. Capture waits according to the number of one-millisecond frames in the transfer. `PcmCaptureBuffer` provides a bounded in-memory input queue, drops older PCM on overflow, and is cleared when the USB stream is reconfigured. Missing input is reported per packet. Loopback and deterministic clock tests use synthetic PCM. Windows class-driver binding, actual capture timing with the signed USB/IP client, and the physical earbud audio source are still pending.

`AacEldMatroska` preserves the exact AAC-ELD AudioSpecificConfig and wraps
access units for a streaming decoder using the [Matroska AAC mapping](https://www.matroska.org/technical/codec_specs.html).
The runtime `FfmpegAacEldDecoder` uses a caller-supplied, trusted local FFmpeg
executable and feeds the bounded PCM buffer used by the USB microphone.
Stopping its owner terminates the owned decoder and clears queued samples.
The optional probe uses already installed FFmpeg and ffprobe and a local
[FATE AAC-ELD sample](https://fate-suite.ffmpeg.org/aac/er_eld2000np_48_ep0.mp4).
It wraps the 16 public sample frames in synthetic AAP microphone packets,
requires streamed PCM before input EOF, and compares the virtual
microphone's USB/IP payload byte-for-byte with direct decoding.
Run from the repository root:

```powershell
dotnet run --project advanced/tests -c Release -- --aac-eld-probe <ffmpeg.exe> <ffprobe.exe> <sample.mp4>
```

FFmpeg 9.0.1 on the development machine returned 8,192 mono samples at 48 kHz
through the USB capture backend. The earlier 32-frame decoder comparison
also verified the Matroska path; LATM failed on those frames. The test does
not bundle or redistribute FFmpeg or the sample. The test uses the sample's
codec configuration. The separately documented AirPods configuration and
actual capture frames have not been decoded from the physical radio.

The H2-enabled AAP session can explicitly start a capture and deliver its
access units on a bounded queue while other AAP commands continue. Ordinary
sessions never start the microphone. Cancellation and timeout send STOP;
if STOP cannot be delivered, the channel is closed. The frame layout and
command bytes follow [publicly documented AACP mic behavior](https://github.com/librepods-org/librepods/pull/655).
This path still needs hardware verification of virtual endpoint enumeration
and on-device duplex audio.

The hardware entry point is `radio-mic [--selected] <vid> <pid> [--audio-class2] [--pipe <nonce>]`.
The optional flag selects the high-speed USB Audio 2.0 profile for the actual
earbud-to-USB diagnostic path. The hardware entry point uses the same
explicit radio and target selection as `radio-auto`. The operator supplies
the virtual microphone's authorized four-digit hexadecimal USB IDs and a
trusted local FFmpeg executable via `AIRPODS_BUDDY_FFMPEG` and
`AIRPODS_BUDDY_FFMPEG_SHA256`. Its exact contents are checked before
takeover. This is a diagnostic command, outside the installed UI. Pending
physical recovery or either virtual recovery record prevents startup.

The radio and microphone are separately imported on loopback under
`1-1` and `1-2`, with an independent persistent cleanup entry for each.
The microphone starts capture only after the host selects its streaming
interface. Returning to zero bandwidth stops earbud capture and keeps the
session ready for the next stream. Detaching the microphone or expiration of
the 45-second diagnostic ends the session. The command changes no default audio
routes. Receipts distinguish virtual port attachment, selection
of the streaming alternate setting, decoder output, and the first nonempty
PCM reply written to the USB/IP connection. The last receipt reports a byte
count, with no microphone data. Windows capture-client receipt or audible
stereo still requires a separate real call observation.

With `--pipe`, use the existing `radio-client <nonce> <worker-pid>` or attach
the diagnostic desktop menu to the same worker. This shares the H2 AAP session
between the microphone stream and mode/level requests, so the radio is not
attached twice. The control pipe stays open while Windows closes or reopens
its recording stream. Quitting the controls stops capture. If the diagnostic
ends first, the control pipe closes and the same recovery path runs. This is a bounded
diagnostic, and real earbuds and call audio still need hardware validation.

Decoded PCM is accepted only while the USB stream generation that started the
decoder remains active. If Windows closes and reopens the stream while the
previous capture is winding down, late writes, cleanup and USB requests from the old
generation cannot enqueue, clear or consume the new stream's samples.

`mic-enumerate-test <vid> <pid>` briefly attaches an isolated synthetic USB
microphone using explicitly authorized test IDs. It counts imports, control and
descriptor requests, stalls, and input requests. The receipt includes up to 32
control setup headers and reply statuses and lengths for this synthetic device.
It also samples the system-wide PnP install queue and counts present USB nodes
with the test VID/PID under an installed USB/IP controller, before attachment
and across ten snapshots afterward. The receipt contains counts only. An
existing match makes the count ambiguous. A pending installation can belong
to another device, and an empty queue alone does not prove enumeration.
It uses no radio or decoder,
changes no default audio routes, and recovers only the microphone bus entry.
On the Windows 10 test host, USBHUB3 reported successful descriptor enumeration
with a validation warning. Kernel-PnP queued re-enumeration of the virtual root
hub. No matching node appeared in 44 native PnP snapshots or as a capture
endpoint, and the host did not send `SET_CONFIGURATION`. A high-speed comparison
observed the same five control requests. The virtual port detached successfully.

`mic-enumerate-test <vid> <pid> --vendor-control` uses the same slot and
observations with a full-speed control-only test device. It advertises one
vendor-specific interface with zero data endpoints and opens no headset,
capture stream, or class-specific driver. Use this comparison before assigning
failures to the audio class. On the current Win10 host, the control and audio
fixtures both completed hub enumeration and served five descriptors. Neither
produced a PnP device node. Only the audio configuration generated a descriptor
warning. Both virtual ports detached and physical recovery remained pending.

`--audio-class2` advertises a high-speed USB Audio 2.0 input with one fixed
48 kHz clock and a standard seven-byte isochronous endpoint descriptor. It
also supplies the device qualifier and the full-speed counterpart. The default
Audio 1.0 path retains its valid nine-byte endpoint. Shortening only that
descriptor in a disposable comparison removed the USB hub warning, which
isolated the warning to the endpoint descriptor length in this test setup.
The complete Audio 2.0 profile also produced no hub warnings, but the host
still created no PnP node in 55 snapshots and never selected configuration or
read PCM. Its stall for the optional Microsoft OS string index is expected.
[USB Audio 1.0 descriptor](https://www.usb.org/sites/default/files/audio10.pdf)
[Windows USB Audio 2.0 driver requirements](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/usb-2-0-audio-drivers)
[Microsoft OS string probe](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/microsoft-defined-usb-descriptors)

The diagnostic observes the selected headset's SCO and eSCO connection events
and stops its own capture when a hands-free link is observed. Changes that
invalidate the selected encrypted ACL also end the capture. It forwards the
original Windows events, does not disconnect a hands-free link, and reports
only an aggregate reason. An absence of observed hands-free events cannot
demonstrate stereo playback. [Bluetooth HCI event definitions](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/Core_v6.3/out/en/host-controller-interface/host-controller-interface-functional-specification.html)

AdapterDriverBinding reads the exact radio's installed INF, class, description, service, driver version, started status and PnP problem code. SetupAPI binding selects the generic WINUSB section instead of Billboard/ADB models. Restoration matches the original description and version in its existing system INF and requires a started, healthy device. Wildcard instances and arbitrary INF paths are rejected.

AdapterBindingTransaction persists and flushes the original baseline before mutation, prevents a second transaction from overwriting it, restores after partial failure, and retains the journal when recovery fails or requires restart. The host must supply an administrator-only local directory: this library is not an elevation boundary. Journals contain private instance identifiers and must not enter diagnostics or the repository.

The read-only `DriverTool inspect` command accepts the owner's exact instance through `AIRPODS_BUDDY_RADIO` and prints only non-identifying driver metadata. `recover` uses the fixed administrator-owned recovery directory. `watch` validates and retains the owner's process handle before reporting readiness, then recovers when that process exits. The directory and journal ACLs reject non-administrator access and reparse points. Hardware-free acceptance has terminated a real owner process and confirmed the watcher survived and completed no-journal recovery. The transport suite reports 53 assertions, including unhealthy-PnP recovery and a missing current-driver registration. An unbound current node is represented as incomplete so the saved original INF can be restored; it cannot become a takeover baseline.

**Hardware result and current limitation:** One explicit `binding-roundtrip` successfully installed WinUSB and restored BTHUSB with Started=true and Problem=0. A subsequent `radio-probe` stalled inside Windows device removal before opening WinUSB. Its owner was terminated; the independent watcher entered restoration but Windows installation remained blocked, and an exact-device restart also waited. The watcher subsequently exited without restoring BTHUSB. Only the owned stalled restart was then stopped; a missing current Driver registry reference was corrected in recovery code, and a standalone journal recovery was started. That recovery is still waiting; the radio still reports WinUSB. The journal is retained and the owner has been asked to unplug/replug that USB radio. Do not repeat takeover while this recovery is pending. A surviving watcher or an existing journal is not proof that Windows completed restoration. These mutation commands are diagnostic entry points, not product UI features.

UsbRadioInterface can resolve the hub's standard USB interface for the exact instance without changing DeviceInterfaceGUIDs. Opening the physical HCI interface, HCI/AAP mediation and virtual microphone operation remain unverified/unimplemented as described above.

WinUsbRadio now reads device and configuration descriptors and builds a USB/IP export description. The loopback listing and import use the measured USB identifiers, revision and interface classes, with a synthetic path and bus number. Alternate settings do not inflate the interface count. Unsupported speeds and malformed configurations fail before export. The 55 offline assertions include descriptor encoding, rejection of malformed descriptors and import using the generated description. Reading the descriptors from this physical radio remains unverified.



## Research revision 2026-11-30 (beta.4)

Decoded PCM fragments are retained until a complete nominal 1 ms frame is available; incomplete packets never report success or count as delivered capture. AAP command deadlines include time spent waiting for the command semaphore. Transport suite 237 checks and beta 3129 assertions pass offline. No change to the public v1.9.77 bundle; physical USB enumeration and real headset capture/control still require authorized hardware acceptance. See reference/maintenance/maintenance-20261130-advanced-study.md.


### beta.5 PCM accounting

The microphone diagnostic emits only aggregate counts at teardown: written, removed from buffer, overflowed, cleared, incomplete reads and buffered bytes. Written = read + overflow + cleared + buffered. Read counts are not Windows capture or audible proof. No audio contents are collected by this diagnostic accounting. Transport regression 240 checks; DriverTool build 0 warnings/errors.

### beta.7 capture lifecycle

The session buffers early audio during the START write and releases it only after that write succeeds. Audio preceding START is ignored; failed writes discard buffered input and attempt STOP. The microphone diagnostic detects missing valid access units (5 s), missing initial accepted PCM (10 s), subsequent PCM inactivity (5 s), and unexpected decoder EOF. The existing teardown and recovery path runs on failure; ordinary USB stream reconfiguration still uses generation isolation. The protocol lacks transaction IDs, so hardware testing remains necessary to assess late peer packets after capture restart.

Offline results: 3183 session/protocol assertions, 251 transport checks (including 60 seconds of virtual-time burst input and USB wakeup jitter, with 5.76 MB reproduced exactly), 7 WinForms fixture checks, and the optional public AAC-ELD sample probe. The probe compares 8192 PCM16 samples at 48 kHz against direct decoding and verifies the remaining 64 bytes complete the next 96-byte USB frame. It also verifies PCM inactivity and decoder EOF. No physical capture or adapter binding is exercised.

### Queued USB capture generation (Windows candidate 1.9.81)

A USB/IP ISO request now reserves the capture generation when the wire reader
accepts the submission, before waiting for the per-endpoint semaphore. An
old-generation or zero-bandwidth request returns a stalled completion even if
its execution starts after a rapid reopen. Only a newly submitted request may
read PCM from the reopened stream. The regular synchronous/direct entry
point uses the same reservation contract.

The loopback test blocks the first Audio 1.0/2.0 input callback, sends another
input request, closes streaming, submits an input at zero bandwidth, reopens,
then releases the original callback. The control replies establish ordering.
Before the fix the queued old request incorrectly read PCM from the new
generation; after the fix all three requests stall, the reader count remains
unchanged, and a fresh request returns exactly one PCM frame. The same tests
run for both USB audio class variants. No real microphone or driver is opened.

### AAP close lifecycle (Windows candidate 1.9.82 / beta.8)

The shared Session gives the reader and all explicit disposers one exact close
task. A close error is retained for the caller but no longer prevents the end
event that releases the idle desktop pipe. The caller still waits for the
actual close task; no success or physical driver restoration is inferred from
the event. The real named-pipe fixture injects EOF and a failing close on a
synthetic AAP channel; it checks that the idle owner returns in time and the
underlying close runs only once. Physical driver recovery still requires its
independent transaction and exact readback.
