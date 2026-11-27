# Advanced Bluetooth transport

This component implements the local USB/IP export handshake and URB dispatch used by the signed usbip-win2 client. Wire layout follows the [Linux USB/IP protocol](https://docs.kernel.org/usb/usbip_protocol.html). The implementation is independent of WPods source code.

Build and run the transport tests with a .NET 8 SDK.

```powershell
dotnet run --project advanced/tests/TransportTests.csproj -c Release
```

The tests use local TCP connections and a synthetic device. They cover fragmented requests, malformed input, device matching, exclusive import, transfer cancellation, and sequence reuse. They do not load drivers or send Bluetooth commands.

Current boundaries follow the implemented backend. The server binds only IPv4 loopback and exports exactly the descriptor passed by its owner. URBs support control, bulk and interrupt framing; isochronous execution is rejected. WinUsbRadio now implements exact-path opening, Bluetooth HCI interface validation, control/bulk/interrupt transfers and cancellation drainage. It has compiled and passed transfer-input tests, but has not opened the physical adapter. Adapter binding/restoration, HCI/AAP mediation and the virtual microphone remain to be connected before hardware use.

