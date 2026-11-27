# Advanced Bluetooth transport

This component implements the local USB/IP export handshake and URB dispatch used by the signed usbip-win2 client. Wire layout follows the [Linux USB/IP protocol](https://docs.kernel.org/usb/usbip_protocol.html). The implementation is independent of WPods source code.

Build and run the transport tests with a .NET 8 SDK.

```powershell
dotnet run --project advanced/tests/TransportTests.csproj -c Release
```

The tests use local TCP connections and a synthetic device. They cover fragmented requests, malformed input, device matching, exclusive import, transfer cancellation, and sequence reuse. They do not load drivers or send Bluetooth commands.

Current boundaries follow the implemented backend. The server binds only IPv4 loopback and exports exactly the descriptor passed by its owner. URBs support control, bulk and interrupt framing; isochronous execution is rejected. WinUsbRadio implements exact-path opening, Bluetooth HCI interface validation, control/bulk/interrupt transfers and cancellation drainage. It has compiled and passed transfer-input tests, but has not opened the physical adapter. HCI/AAP mediation and the virtual microphone remain to be connected before hardware use.

AdapterDriverBinding reads the exact radio's installed INF, class, description, service and driver version. SetupAPI binding selects the generic WINUSB section instead of Billboard/ADB models. Restoration matches the original description and version in its existing system INF. Wildcard instances and arbitrary INF paths are rejected.

AdapterBindingTransaction persists and flushes the original baseline before mutation, prevents a second transaction from overwriting it, restores after partial failure, and retains the journal when recovery fails or requires restart. The host must supply an administrator-only local directory: this library is not an elevation boundary. Journals contain private instance identifiers and must not enter diagnostics or the repository. A separate elevated recovery owner/watchdog and interface registration are still required before physical takeover.

The read-only `DriverTool inspect` command accepts the owner's exact instance through `AIRPODS_BUDDY_RADIO` and prints only non-identifying driver metadata. This command has verified the current physical radio still uses BTHUSB/bth.inf; it does not switch drivers. The transport suite currently reports 42 assertions, including durable-before-mutation, interrupted-process recovery, partial binding failure and retry after failed recovery.

