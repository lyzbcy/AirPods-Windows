using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using AirPodsBuddy.Transport;

if (args is ["--aac-eld-probe", var ffmpeg, var ffprobe, var aacSample])
{
    await AacEldProbe.RunAsync(ffmpeg, ffprobe, aacSample);
    return;
}

const uint DeviceId = 0x10001;
int checks = 0;
void Check(bool value, string label)
{
    if (!value) throw new Exception("FAIL " + label);
    Console.WriteLine("PASS " + label); checks++;
}
byte[] Header(uint command, uint sequence, bool input = true, byte endpoint = 1, int length = 8)
{
    byte[] frame = new byte[48];
    void Put(int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(offset), value);
    Put(0, command); Put(4, sequence); Put(8, DeviceId); Put(12, input ? 1u : 0u);
    Put(16, endpoint); Put(24, unchecked((uint)length)); Put(32, uint.MaxValue);
    return frame;
}
async Task Reject(byte[] bytes)
{
    try { await UsbIpWire.ReadAsync(new MemoryStream(bytes), DeviceId, default); }
    catch (InvalidDataException) { return; }
    throw new Exception("Invalid transfer was accepted");
}

var incoming = Header(1, 6);
var request = (UsbRequest)(await UsbIpWire.ReadAsync(new FragmentedStream(incoming), DeviceId, default))!;
Check(request.Sequence == 6 && request.Input && request.Length == 8, "fragmented_header_is_reassembled");
var outgoing = Header(1, 7, false, 2, 3).Concat(new byte[] { 11, 22, 33 }).ToArray();
var output = (UsbRequest)(await UsbIpWire.ReadAsync(new FragmentedStream(outgoing), DeviceId, default))!;
Check(output.Payload.SequenceEqual(new byte[] { 11, 22, 33 }), "fragmented_out_payload_is_reassembled");
Check(await UsbIpWire.ReadAsync(new MemoryStream(), DeviceId, default) is null, "clean_eof_between_messages");
try { await UsbIpWire.ReadAsync(new MemoryStream(incoming[..19]), DeviceId, default); throw new Exception("Truncation accepted"); }
catch (EndOfStreamException) { Check(true, "truncated_header_is_not_a_clean_eof"); }
await Reject(Header(1, 0, length: -1));
await Reject(Header(1, 0, length: UsbIpWire.MaxTransfer + 1));
await Reject(Header(1, 0, endpoint: 16));
await Reject(Header(5, 0));
var wrongDevice = Header(1, 0); wrongDevice[11] ^= 1; await Reject(wrongDevice);
Check(true, "invalid_lengths_endpoints_device_and_commands_are_rejected");
byte[] IsoRequest(uint sequence, bool input = true, byte endpoint = 3, int secondOffset = 8)
{
    var header = Header(1, sequence, input, endpoint, 12);
    BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(28), 120);
    BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(32), 2);
    var descriptors = new byte[32];
    BinaryPrimitives.WriteInt32BigEndian(descriptors.AsSpan(4), 4);
    BinaryPrimitives.WriteInt32BigEndian(descriptors.AsSpan(16), secondOffset);
    BinaryPrimitives.WriteInt32BigEndian(descriptors.AsSpan(20), 4);
    return header.Concat(descriptors).ToArray();
}
var validIso = IsoRequest(8);
var isoRequest = (UsbRequest)(await UsbIpWire.ReadAsync(new FragmentedStream(validIso), DeviceId, default))!;
Check(isoRequest.StartFrame == 120 && isoRequest.Payload.Length == 0 &&
    isoRequest.IsoPackets.SequenceEqual(new UsbIsoPacket[] { new(0, 4), new(8, 4) }),
    "fragmented_iso_input_preserves_packet_offsets_without_reading_out_data");
await Reject(IsoRequest(0, input: false));
await Reject(IsoRequest(0, endpoint: 0));
await Reject(IsoRequest(0, secondOffset: 3));
await Reject(IsoRequest(0, secondOffset: 9));
try { await UsbIpWire.ReadAsync(new FragmentedStream(validIso[..^1]), DeviceId, default); throw new Exception("Truncated ISO accepted"); }
catch (EndOfStreamException) { Check(true, "iso_rejects_truncated_overlapping_out_of_range_control_and_out_requests"); }
byte[] reply = UsbIpWire.SubmitReply(request, new(0, [1, 2, 3], 3));
Check(reply.Length == 51 && UsbIpWire.U32(reply, 0) == 3 && UsbIpWire.U32(reply, 4) == 6 &&
    reply.AsSpan(8, 12).ToArray().All(x => x == 0) && UsbIpWire.U32(reply, 24) == 3,
    "submit_reply_matches_network_byte_order_and_reserved_fields");
try { UsbIpWire.SubmitReply(request, new(0, [1], 2)); throw new Exception("Bad completion accepted"); }
catch (InvalidDataException) { Check(true, "backend_length_mismatch_cannot_escape"); }
try { UsbIpWire.SubmitReply(isoRequest, new(0, [1], 1, [new(1, 0), new(3, 0)])); throw new Exception("Bad ISO completion accepted"); }
catch (InvalidDataException) { Check(true, "iso_packet_lengths_must_account_for_all_compact_input_bytes"); }

using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
using var client = new TcpClient();
await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, deadline.Token);
using var server = await listener.AcceptTcpClientAsync(deadline.Token); listener.Stop();
var backend = new FakeDevice();
var session = new UsbIpTransferSession(backend, DeviceId);
var run = session.RunAsync(server.GetStream(), deadline.Token);
var wire = client.GetStream();
await wire.WriteAsync(Header(1, 10), deadline.Token);
await backend.Started.Task.WaitAsync(deadline.Token);
var unlink = Header(2, 11, false, 0, 0);
BinaryPrimitives.WriteUInt32BigEndian(unlink.AsSpan(20), 10);
await wire.WriteAsync(unlink, deadline.Token);
byte[] ack = new byte[48]; await wire.ReadExactlyAsync(ack, deadline.Token);
Check(UsbIpWire.U32(ack, 0) == 4 && UsbIpWire.U32(ack, 20) == unchecked((uint)-104),
    "unlink_cancels_the_outstanding_urb");
// Immediately reusing a cancelled sequence must not let an old task remove the new request.
backend.Completed = true;
await wire.WriteAsync(Header(1, 10), deadline.Token);
byte[] completion = new byte[51]; await wire.ReadExactlyAsync(completion, deadline.Token);
Check(UsbIpWire.U32(completion, 0) == 3 && UsbIpWire.U32(completion, 4) == 10 &&
    completion.AsSpan(48).SequenceEqual(new byte[] { 3, 4, 5 }),
    "cancelled_task_cannot_steal_a_reused_sequence");
await wire.WriteAsync(unlink, deadline.Token);
await wire.ReadExactlyAsync(ack, deadline.Token);
Check(UsbIpWire.U32(ack, 20) == 0, "unlink_after_completion_does_not_cancel_another_transfer");
await wire.WriteAsync(validIso, deadline.Token);
byte[] unavailableIso = new byte[80];
await wire.ReadExactlyAsync(unavailableIso, deadline.Token);
await wire.WriteAsync(Header(1, 12), deadline.Token);
await wire.ReadExactlyAsync(completion, deadline.Token);
Check(UsbIpWire.U32(unavailableIso, 20) == unchecked((uint)-95) && UsbIpWire.U32(unavailableIso, 36) == 2 &&
    UsbIpWire.U32(unavailableIso, 60) == unchecked((uint)-95) && UsbIpWire.U32(unavailableIso, 76) == unchecked((uint)-95) &&
    UsbIpWire.U32(completion, 4) == 12 && UsbIpWire.U32(completion, 20) == 0,
    "ordinary_usb_backends_refuse_iso_without_dispatching_it_or_ending_the_transport");
client.Client.Shutdown(SocketShutdown.Send);
await run.WaitAsync(deadline.Token);
try { await session.RunAsync(Stream.Null, default); throw new Exception("Session reused"); }
catch (InvalidOperationException) { Check(true, "completed_sessions_cannot_be_reused"); }

// Real local TCP handshake, with a synthetic radio backend and no device writes.
byte[] usbDevice = Convert.FromHexString("12010002E001014034127856010201020301");
byte[] usbConfiguration = Convert.FromHexString("09021B0001070080320904000003E00101000904000100E0010100");
var (descriptor, interfaceRecords) = UsbIpRadioDescription.Create(usbDevice, usbConfiguration, 3);
Check(descriptor.AsSpan(296, 16).SequenceEqual(Convert.FromHexString("00000003123456780201E00101070101"))
    && interfaceRecords.SequenceEqual(new byte[] { 0xe0, 1, 1, 0 }),
    "usb_descriptors_build_network_order_export_and_ignore_alternate_interfaces");
var invalidConfiguration = (byte[])usbConfiguration.Clone();
invalidConfiguration[9] = 0;
try { UsbIpRadioDescription.Create(usbDevice, invalidConfiguration, 3); throw new Exception("Malformed descriptor accepted"); }
catch (InvalidDataException) { Check(true, "zero_length_nested_descriptor_is_rejected"); }
using var serverStop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
await CheckUsbMicrophoneAsync(class2: false);
await CheckUsbMicrophoneAsync(class2: true);
await CheckMicrophoneClockAsync();
var eld = new AacEldMatroska(Convert.FromHexString("F8E64000"));
Check(eld.Header().AsSpan().IndexOf(Convert.FromHexString("63A284F8E64000")) >= 0,
    "streaming_aac_header_preserves_the_exact_audio_specific_configuration");
byte[] eldFrame = eld.Wrap([0xaa, 0xbb]);
byte[] followingEldFrame = eld.Wrap([0xcc, 0xdd]);
Check(eldFrame.AsSpan(5, 3).SequenceEqual(Convert.FromHexString("E78100")) &&
    followingEldFrame.AsSpan(5, 3).SequenceEqual(Convert.FromHexString("E7810A")) &&
    followingEldFrame.AsSpan(^2).SequenceEqual(Convert.FromHexString("CCDD")),
    "aac_access_units_are_preserved_with_timestamps_derived_from_samples");
try { _ = new AacEldMatroska(Convert.FromHexString("119000")); throw new Exception("Non-ELD config accepted"); }
catch (ArgumentException) { Check(true, "non_eld_audio_is_rejected_before_starting_the_decoder"); }
var earbudEld = new AacEldMatroska(AirPodsBuddy.Beta.AapMicrophoneProtocol.AudioSpecificConfig);
Check(earbudEld.Header().AsSpan().IndexOf(Convert.FromHexString("63A284F8E63000")) >= 0,
    "known_earbud_eld_configuration_can_be_forwarded_without_rewriting_it");
var simulatedCaptureExport = new UsbIpExportServer(descriptor, interfaceRecords, new FakeIsoInputDevice());
var captureServing = simulatedCaptureExport.RunAsync(serverStop.Token);
using (var captureClient = new TcpClient())
{
    await captureClient.ConnectAsync(IPAddress.Loopback, simulatedCaptureExport.Port, serverStop.Token);
    var stream = captureClient.GetStream();
    await stream.WriteAsync(Op(0x8003).Concat(descriptor.AsSpan(256, 32).ToArray()).ToArray(), serverStop.Token);
    await stream.ReadExactlyAsync(new byte[320], serverStop.Token);
    await stream.WriteAsync(IsoRequest(61), serverStop.Token);
    byte[] packets = new byte[83];
    await stream.ReadExactlyAsync(packets, serverStop.Token);
    Check(UsbIpWire.U32(packets, 4) == 61 && UsbIpWire.U32(packets, 24) == 3 &&
        UsbIpWire.U32(packets, 28) == 123 && UsbIpWire.U32(packets, 36) == 1 &&
        packets.AsSpan(48, 3).SequenceEqual(new byte[] { 12, 34, 56 }) &&
        packets.AsSpan(51).SequenceEqual(Convert.FromHexString("00000000000000040000000300000000000000080000000400000000FFFFFFB9")),
        "loopback_iso_input_compacts_payload_and_keeps_offsets_lengths_and_error_status");
}
var export = new UsbIpExportServer(descriptor, interfaceRecords, backend);
var serving = export.RunAsync(serverStop.Token);
byte[] Op(ushort code) {
    byte[] packet = new byte[8];
    BinaryPrimitives.WriteUInt16BigEndian(packet, 0x0111);
    BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), code);
    return packet;
}
async Task CheckUsbMicrophoneAsync(bool class2)
{
    var pendingPcm = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var releasePcm = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    int reads = 0;
    using var microphone = new UsbAudioMicrophone(0x1234, 0x5678, async (buffer, token) =>
    {
        if (++reads == 2)
        {
            pendingPcm.SetResult();
            await releasePcm.Task.WaitAsync(token);
        }
        buffer.Span.Fill(0x36);
        return buffer.Length;
    }, class2: class2);
    var description = microphone.DescribeExport();
    byte protocol = class2 ? (byte)0x20 : (byte)0;
    Check(UsbIpWire.U32(description.Device, 292) == 2 &&
        description.Interfaces.SequenceEqual(new byte[] { 1, 1, protocol, 0, 1, 2, protocol, 0 }),
        "virtual_microphone_has_separate_bus_identity_and_audio_class_interfaces");
    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    var firstPayload = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    var microphoneServer = new UsbIpExportServer(description.Device, description.Interfaces, microphone,
        onIsoInputSent: bytes => firstPayload.TrySetResult(bytes));
    var servingMicrophone = microphoneServer.RunAsync(stop.Token);
    try
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, microphoneServer.Port, stop.Token);
        var stream = client.GetStream();
        await stream.WriteAsync(Op(0x8003).Concat(description.Device.AsSpan(256, 32).ToArray()).ToArray(), stop.Token);
        var imported = new byte[320];
        await stream.ReadExactlyAsync(imported, stop.Token);
        if (UsbIpWire.U32(imported, 4) != 0) throw new Exception("Microphone import failed");
        uint sequence = 1;
        async Task<(int Status, byte[] Data)> Receive()
        {
            var header = new byte[48];
            await stream.ReadExactlyAsync(header, stop.Token);
            int length = (int)UsbIpWire.U32(header, 24);
            int packetCount = Math.Max(0, unchecked((int)UsbIpWire.U32(header, 32)));
            var data = new byte[length + packetCount * 16];
            await stream.ReadExactlyAsync(data, stop.Token);
            return (unchecked((int)UsbIpWire.U32(header, 20)), data);
        }
        async Task<(int Status, byte[] Data)> Control(string setupHex)
        {
            byte[] setup = Convert.FromHexString(setupHex);
            byte[] packet = Header(1, sequence++, (setup[0] & 128) != 0, 0, BinaryPrimitives.ReadUInt16LittleEndian(setup.AsSpan(6)));
            BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(8), DeviceId + 1);
            setup.CopyTo(packet, 40);
            await stream.WriteAsync(packet, stop.Token);
            return await Receive();
        }
        async Task RequestSample()
        {
            byte[] packet = Header(1, sequence++, true, 1, 96).Concat(new byte[16]).ToArray();
            BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(8), DeviceId + 1);
            BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(32), 1);
            BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(52), 96);
            await stream.WriteAsync(packet, stop.Token);
        }
        var identity = await Control("8006000100000800");
        var configuration = await Control("800600020000FF00");
        string standardEndpoint = class2 ? "0705810D600004" : "0905810D6000010000";
        string monoFormat = class2 ? "062402010210" : "0B2402010102100180BB00";
        Check(identity.Status == 0 && identity.Data.Length == 8 && identity.Data[0] == 18 &&
            configuration.Status == 0 && configuration.Data.Length == BinaryPrimitives.ReadUInt16LittleEndian(configuration.Data.AsSpan(2)) &&
            Convert.ToHexString(configuration.Data).Contains(monoFormat) &&
            Convert.ToHexString(configuration.Data).Contains(standardEndpoint),
            class2 ? "usb_audio2_enumeration_reports_high_speed_mono_pcm16" : "usb_audio_enumeration_reports_full_speed_mono_pcm16_at_48khz");
        Check((await Control("010B010001000000")).Status == -32 && (await Control("0009010000000000")).Status == 0 &&
            (await Control("810A000001000100")).Data.SequenceEqual(new byte[] { 0 }),
            "microphone_starts_at_zero_bandwidth_and_rejects_unconfigured_streaming");
        await RequestSample();
        Check((await Receive()).Status == -32 && reads == 0, "inactive_microphone_does_not_read_the_audio_source");
        Check(!firstPayload.Task.IsCompleted, "usb_pcm_receipt_ignores_descriptors_and_stalled_requests");
        var idle = microphone.CaptureState;
        Task activation = microphone.WaitForCaptureChangeAsync(idle.Generation, stop.Token);
        Check(!idle.Streaming && !activation.IsCompleted &&
            (await Control("010B010001000000")).Status == 0 &&
            (await Control("810A000001000100")).Data.SequenceEqual(new byte[] { 1 }),
            "microphone_streaming_alternate_setting_can_be_selected_and_read_back");
        await activation;
        Check(microphone.CaptureState.Streaming && microphone.CaptureState.Generation != idle.Generation,
            "usb_host_activation_can_start_the_current_capture_generation");
        await RequestSample();
        var sample = await Receive();
        Check(sample.Status == 0 && sample.Data.Length == 112 && sample.Data.AsSpan(0, 96).ToArray().All(b => b == 0x36) &&
            UsbIpWire.U32(sample.Data, 104) == 96, "configured_microphone_exports_exact_pcm_from_the_supplied_source");
        Check(await firstPayload.Task.WaitAsync(stop.Token) == 96,
            class2 ? "usb_audio2_receipt_follows_a_nonempty_tcp_reply" : "usb_audio1_receipt_follows_a_nonempty_tcp_reply");
        await RequestSample();
        await pendingPcm.Task.WaitAsync(stop.Token);
        // A second URB is already queued on endpoint 1, not yet inside the
        // microphone. Receiving the subsequent control reply proves the
        // transport parsed both old submissions before reopening.
        await RequestSample();
        Task deactivation = microphone.WaitForCaptureChangeAsync(microphone.CaptureState.Generation, stop.Token);
        Check((await Control("010B000001000000")).Status == 0, "microphone_can_disable_streaming_while_input_is_pending");
        await deactivation;
        Check(!microphone.CaptureState.Streaming, "closing_usb_stream_releases_the_capture_owner");
        // Also submit during zero bandwidth while the old transfer owns the
        // endpoint. That submission cannot become valid after activation.
        await RequestSample();
        Check((await Control("010B010001000000")).Status == 0 && microphone.CaptureState.Streaming,
            "microphone_can_reopen_while_old_usb_requests_are_queued");
        releasePcm.SetResult();
        var oldFirst = await Receive();
        var oldQueued = await Receive();
        var idleQueued = await Receive();
        Check(oldFirst.Status == -32 && oldQueued.Status == -32 && idleQueued.Status == -32 && reads == 2,
            "inflight_old_queued_and_zero_bandwidth_urbs_never_read_the_reopened_capture");
        await RequestSample();
        var current = await Receive();
        Check(current.Status == 0 && current.Data.Length == 112 && reads == 3 &&
            current.Data.AsSpan(0, 96).ToArray().All(b => b == 0x36),
            "new_usb_request_can_read_only_the_reopened_capture");
    }
    finally
    {
        stop.Cancel();
        await servingMicrophone;
    }
}
var enumerationControl = new UsbEnumerationControl(0x1234, 0x5678);
var enumerationOffer = enumerationControl.DescribeExport();
var enumerationRequest = new UsbRequest(1, DeviceId + 1, true, 0, 0, 18, 0, -1, 0,
    Convert.FromHexString("8006000200001200"), [], []);
var enumerationConfig = await enumerationControl.TransferAsync(enumerationRequest, default);
Check(enumerationOffer.Interfaces.SequenceEqual(new byte[] { 0xff, 0, 0, 0 }) &&
    enumerationConfig is { Status: 0, ActualLength: 18 } && enumerationConfig.Input[13] == 0 && enumerationConfig.Input[14] == 0xff,
    "vendor_enumeration_fixture_has_one_interface_and_no_data_endpoints");
Check((await enumerationControl.TransferAsync(enumerationRequest with { Endpoint = 1 }, default)).Status == -32,
    "vendor_enumeration_fixture_has_no_transfer_path_beyond_control");

using (var class2 = new UsbAudioMicrophone(0x1234, 0x5678, (_, _) => ValueTask.FromResult(0), class2: true))
{
    Task<UsbCompletion> Class2Control(string setupHex)
    {
        byte[] packet = Convert.FromHexString(setupHex);
        return class2.TransferAsync(enumerationRequest with
        {
            Input = (packet[0] & 0x80) != 0,
            Length = packet[6] | packet[7] << 8,
            Setup = packet
        }, default);
    }
    var (offer, interfaces) = class2.DescribeExport();
    var class2Config = await Class2Control("800600020000FF00");
    Check(UsbIpWire.U32(offer, 296) == 3 && interfaces.SequenceEqual(new byte[] { 1, 1, 0x20, 0, 1, 2, 0x20, 0 }) &&
        class2Config.ActualLength == 127 && class2Config.Input.AsSpan(class2Config.Input.Length - 15, 7).SequenceEqual(new byte[] { 7, 5, 0x81, 0x0d, 96, 0, 4 }),
        "usb_audio_class2_uses_a_standard_high_speed_one_millisecond_endpoint");
    Check((await Class2Control("8006000600000A00")).ActualLength == 10 &&
        (await Class2Control("800600070000FF00")).Input[^9] == 1,
        "usb_audio_class2_supplies_qualifier_and_full_speed_descriptors");
    Check((await Class2Control("A101000100100400")).Input.SequenceEqual(Convert.FromHexString("80BB0000")) &&
        (await Class2Control("A102000100100E00")).Input.SequenceEqual(Convert.FromHexString("010080BB000080BB000000000000")) &&
        (await Class2Control("A101000200100100")).Input.SequenceEqual(new byte[] { 1 }),
        "usb_audio_class2_reports_a_single_read_only_valid_48khz_clock");
    Check((await Class2Control("0009010000000000")).Status == 0 &&
        (await Class2Control("010B010001000000")).Status == 0 && class2.CaptureState.Streaming,
        "usb_audio_class2_reuses_the_existing_capture_activation");
}

async Task CheckMicrophoneClockAsync()
{
    const int frameBytes = UsbAudioMicrophone.BytesPerFrame;
    var buffer = new PcmCaptureBuffer(2);
    var data = new byte[frameBytes];
    buffer.Write(Enumerable.Repeat((byte)11, frameBytes).ToArray());
    buffer.Write(Enumerable.Repeat((byte)22, frameBytes).ToArray());
    buffer.Write(Enumerable.Repeat((byte)33, frameBytes).ToArray());
    bool retained = await buffer.ReadAsync(data, default) == frameBytes && data.All(b => b == 22) &&
        await buffer.ReadAsync(data, default) == frameBytes && data.All(b => b == 33);
    Check(retained && await buffer.ReadAsync(data, default) == 0,
        "pcm_buffer_overflow_keeps_only_newest_complete_frames");

    buffer.Write(Enumerable.Repeat((byte)66, frameBytes / 2).ToArray());
    Check(await buffer.ReadCompleteAsync(data, default) == 0,
        "fragmented_pcm_does_not_claim_a_successful_short_usb_frame");
    buffer.Write(Enumerable.Repeat((byte)77, frameBytes / 2).ToArray());
    Check(await buffer.ReadCompleteAsync(data, default) == frameBytes &&
        data.Take(frameBytes / 2).All(b => b == 66) && data.Skip(frameBytes / 2).All(b => b == 77),
        "fragmented_pcm_preserved_and_completes_next_usb_frame");

    var accounting = new PcmCaptureBuffer(1);
    accounting.Write(new byte[frameBytes * 2]);
    Check((await accounting.ReadCompleteAsync(data, default)) == frameBytes, "accounting_read_full_frame");
    accounting.Write(new byte[frameBytes / 2]);
    Check((await accounting.ReadCompleteAsync(data, default)) == 0, "accounting_incomplete_read");
    accounting.Clear();
    var counts = accounting.Accounting;
    Check(counts.WrittenBytes == frameBytes * 5 / 2 && counts.ReadBytes == frameBytes &&
        counts.OverflowBytes == frameBytes && counts.ClearedBytes == frameBytes / 2 && counts.IncompleteReads == 1 && counts.BufferedBytes == 0,
        "pcm_accounting_conserves_bytes_without_recording_contents");

    var clock = new CaptureTestClock();
    var microphone = new UsbAudioMicrophone(0x1234, 0x5678, buffer, clock);
    UsbRequest control = new(1, DeviceId + 1, false, 0, 0, 0, 0, -1, 0, [], [], []);
    await microphone.TransferAsync(control with { Setup = Convert.FromHexString("0009010000000000") }, default);
    buffer.Write(Enumerable.Repeat((byte)99, frameBytes).ToArray());
    await microphone.TransferAsync(control with { Setup = Convert.FromHexString("010B010001000000") }, default);
    int originalCapture = microphone.CaptureState.Generation;
    Check(microphone.TryWriteCapturePcm(originalCapture, Enumerable.Repeat((byte)44, frameBytes).ToArray()),
        "current_capture_generation_accepts_decoded_pcm");
    UsbRequest request = new(2, DeviceId + 1, true, 1, 0, frameBytes * 2, 0, 2, 1,
        new byte[8], [], [new(0, frameBytes), new(frameBytes, frameBytes)]);
    var collecting = microphone.TransferIsoInputAsync(request, default);
    clock.Advance(1);
    Check(!collecting.IsCompleted, "capture_waits_for_the_duration_represented_by_the_urb_packets");
    clock.Advance(1);
    var result = await collecting.WaitAsync(TimeSpan.FromSeconds(1));
    Check(result.ActualLength == frameBytes && result.Input.All(b => b == 44) &&
        result.IsoPackets!.SequenceEqual(new UsbIsoResult[] { new(frameBytes, 0), new(0, -61) }),
        "capture_clears_past_audio_on_activation_and_reports_missing_pcm_without_inventing_it");

    byte[] halfFrame = Enumerable.Repeat((byte)88, frameBytes / 2).ToArray();
    Check(microphone.TryWriteCapturePcm(originalCapture, halfFrame), "partial_decoder_chunk_is_buffered");
    var partialTransfer = microphone.TransferIsoInputAsync(request, default);
    clock.Advance(2);
    var partialReply = await partialTransfer.WaitAsync(TimeSpan.FromSeconds(1));
    Check(partialReply.ActualLength == 0 && partialReply.IsoPackets!.All(p => p.ActualLength == 0 && p.Status == -61),
        "partial_capture_never_emits_short_successful_usb_packets");
    Check(microphone.TryWriteCapturePcm(originalCapture, halfFrame), "second_decoder_chunk_completes_frame");
    var completeTransfer = microphone.TransferIsoInputAsync(request, default);
    clock.Advance(2);
    var completeReply = await completeTransfer.WaitAsync(TimeSpan.FromSeconds(1));
    Check(completeReply.ActualLength == frameBytes && completeReply.Input.All(b => b == 88),
        "next_interval_delivers_only_complete_real_pcm");

    clock.Advance(50);
    var stopping = microphone.TransferIsoInputAsync(request, default);
    clock.Advance(1);
    Check(!stopping.IsCompleted, "after_an_idle_gap_capture_does_not_burst_to_catch_up");
    await microphone.TransferAsync(control with { Setup = Convert.FromHexString("010B000001000000") }, default);
    Check(!microphone.TryWriteCapturePcm(originalCapture, data), "inactive_usb_capture_rejects_late_decoder_output");
    await microphone.TransferAsync(control with { Setup = Convert.FromHexString("010B010001000000") }, default);
    int reopenedCapture = microphone.CaptureState.Generation;
    byte[] nextPcm = Enumerable.Repeat((byte)55, frameBytes).ToArray();
    Check(!microphone.TryWriteCapturePcm(originalCapture, data) && microphone.TryWriteCapturePcm(reopenedCapture, nextPcm),
        "reopened_usb_capture_rejects_the_previous_decoder_and_accepts_its_own");
    microphone.ClearCapturePcm(originalCapture);
    clock.Advance(1);
    Check((await stopping.WaitAsync(TimeSpan.FromSeconds(1))).Status == -32,
        "closing_during_the_frame_wait_does_not_return_stale_capture");
    var reopened = microphone.TransferIsoInputAsync(request, default);
    clock.Advance(2);
    var reopenedResult = await reopened.WaitAsync(TimeSpan.FromSeconds(1));
    Check(reopenedResult.Input.SequenceEqual(nextPcm), "old_request_and_decoder_cleanup_leave_reopened_pcm_available");

    // One minute of virtual capture with irregular producer chunks and USB
    // wakeup jitter. This exercises the real queue and USB packet path without
    // waiting a minute or opening any hardware.
    var longClock = new CaptureTestClock();
    var longBuffer = new PcmCaptureBuffer();
    using var longCapture = new UsbAudioMicrophone(0x1234, 0x5678, longBuffer, longClock);
    await longCapture.TransferAsync(control with { Setup = Convert.FromHexString("0009010000000000") }, default);
    await longCapture.TransferAsync(control with { Setup = Convert.FromHexString("010B010001000000") }, default);
    int longGeneration = longCapture.CaptureState.Generation;
    const int transferFrames = 10;
    const int transferBytes = transferFrames * frameBytes;
    var longRequest = request with
    {
        Length = transferBytes, Packets = transferFrames,
        IsoPackets = Enumerable.Range(0, transferFrames).Select(i => new UsbIsoPacket(i * frameBytes, frameBytes)).ToArray()
    };
    var burst = new byte[2 * transferBytes];
    int delivered = 0;
    for (int interval = 0; interval < 6000; interval++)
    {
        if (interval % 2 == 0)
        {
            for (int i = 0; i < burst.Length; i++) burst[i] = (byte)((delivered + i) % 251);
            if (!longCapture.TryWriteCapturePcm(longGeneration, burst.AsSpan(0, 7 * frameBytes)) ||
                !longCapture.TryWriteCapturePcm(longGeneration, burst.AsSpan(7 * frameBytes)))
                throw new InvalidOperationException("Long capture lost its own producer");
        }
        var pending = longCapture.TransferIsoInputAsync(longRequest, default);
        longClock.Advance(interval % 2 == 0 ? 12 : 8);
        var packet = await pending.WaitAsync(TimeSpan.FromSeconds(1));
        if (packet.ActualLength != transferBytes || packet.IsoPackets!.Any(p => p.Status != 0 || p.ActualLength != frameBytes) ||
            !packet.Input.AsSpan().SequenceEqual(burst.AsSpan(interval % 2 * transferBytes, transferBytes)))
            throw new InvalidDataException($"Long capture mismatch at interval {interval}");
        delivered += transferBytes;
    }
    var longCounts = longBuffer.Accounting;
    Check(delivered == 60 * UsbAudioMicrophone.SampleRate * 2 &&
        longCounts.WrittenBytes == delivered && longCounts.ReadBytes == delivered &&
        longCounts.OverflowBytes == 0 && longCounts.IncompleteReads == 0 && longCounts.BufferedBytes == 0,
        "virtual_minute_capture_preserves_every_sample_through_burst_input_and_wakeup_jitter");
}
async Task<TcpClient> Open() {
    var connection = new TcpClient();
    await connection.ConnectAsync(IPAddress.Loopback, export.Port, serverStop.Token);
    return connection;
}
using (var listing = await Open()) {
    await listing.GetStream().WriteAsync(Op(0x8005), serverStop.Token);
    byte[] listReply = new byte[328];
    await listing.GetStream().ReadExactlyAsync(listReply, serverStop.Token);
    Check(UsbIpWire.U32(listReply, 8) == 1 && listReply.AsSpan(12, 312).SequenceEqual(descriptor),
        "device_listing_preserves_the_bound_descriptor");
}
using (var owner = await Open()) {
    byte[] import = Op(0x8003).Concat(descriptor.AsSpan(256, 32).ToArray()).ToArray();
    // Split the handshake into individual bytes to exercise the TCP boundaries.
    foreach (byte item in import) await owner.GetStream().WriteAsync(new byte[] { item }, serverStop.Token);
    byte[] imported = new byte[320];
    await owner.GetStream().ReadExactlyAsync(imported, serverStop.Token);
    Check(UsbIpWire.U32(imported, 4) == 0, "matching_device_can_be_imported");
    using (var contender = await Open()) {
        await contender.GetStream().WriteAsync(import, serverStop.Token);
        byte[] refused = new byte[8];
        await contender.GetStream().ReadExactlyAsync(refused, serverStop.Token);
        Check(UsbIpWire.U32(refused, 4) != 0, "second_client_cannot_claim_the_same_radio");
    }
    await owner.GetStream().WriteAsync(Header(1, 42), serverStop.Token);
    byte[] transferred = new byte[51];
    await owner.GetStream().ReadExactlyAsync(transferred, serverStop.Token);
    Check(UsbIpWire.U32(transferred, 4) == 42, "imported_connection_executes_real_transfer_dispatch");
}
using (var foreign = await Open()) {
    byte[] import = Op(0x8003).Concat(new byte[32]).ToArray();
    await foreign.GetStream().WriteAsync(import, serverStop.Token);
    byte[] refused = new byte[8];
    await foreign.GetStream().ReadExactlyAsync(refused, serverStop.Token);
    Check(UsbIpWire.U32(refused, 4) != 0, "unknown_device_cannot_be_imported");
}
serverStop.Cancel();
await serving.WaitAsync(TimeSpan.FromSeconds(3));
await captureServing.WaitAsync(TimeSpan.FromSeconds(3));

WinUsbRadio.Validate(request);
WinUsbRadio.Validate(output);
Check(true, "native_backend_accepts_bounded_bulk_requests");
byte[] setup = new byte[] { 0x80, 6, 0, 1, 0, 0, 8, 0 };
WinUsbRadio.Validate(request with { Endpoint = 0, Setup = setup });
Check(true, "control_setup_direction_and_length_are_validated");
foreach (var bad in new[] {
    request with { Endpoint = 0, Setup = new byte[8] },
    request with { Endpoint = 0, Length = 4097 },
    output with { Payload = new byte[1] },
    request with { Endpoint = 16 },
    request with { Packets = 1 }
}) {
    try { WinUsbRadio.Validate(bad); throw new Exception("Bad native request accepted"); }
    catch (InvalidDataException) { Check(true, "invalid_native_transfer_rejected_before_device_io"); }
}

AdapterDriverBinding.Validate(@"USB\VID_1234&PID_ABCD\SYNTHETIC", "winusb.inf");
Check(true, "driver_binding_requires_exact_usb_instance");
foreach (var pair in new[] {
    (@"USB\VID_1234&PID_ABCD\*", "../winusb.inf"),
    (@"USB\VID_1234&PID_ABCD\*", "winusb.inf"),
    (@"USB\VID_1234&PID_ABCD\ABC?", "winusb.inf"),
    ("*", "winusb.inf"),
    (@"BTHENUM\anything", "bth.inf")
}) {
    try { AdapterDriverBinding.Validate(pair.Item1, pair.Item2); throw new Exception("Invalid binding accepted"); }
    catch (ArgumentException) { Check(true, "driver_binding_rejects_wildcard_or_non_system_targets"); }
}
const string selectedAddress = "020000000001";
const string pairedNode = @"BTHENUM\DEV_020000000001\PAIRED";
const string physicalRadio = @"USB\VID_1234&PID_ABCD\RADIO";
const string virtualHost = @"ROOT\USBIP\VIRTUAL";
var pairedRadio = new AdapterDriverBinding.Snapshot(physicalRadio, "bth.inf",
    new Guid("e0cbf06c-cd8b-4647-bb8a-263b43f0f974"), "Test radio", "BTHUSB", 1);
Check(PairedUsbRadio.Resolve(selectedAddress, () => [@"BTHENUM\DEV_020000000002\OTHER", pairedNode],
    id => id == pairedNode ? [@"BTH\ENUMERATOR", physicalRadio, @"USB\ROOT_HUB30\PHYSICAL"] : throw new InvalidOperationException(),
    id => id == physicalRadio ? pairedRadio : throw new InvalidOperationException(), _ => false) is
    { Status: PairedUsbRadio.State.Ready, Instance: physicalRadio }, "radio_resolver_follows_only_the_selected_peer_ancestry");
Check(PairedUsbRadio.Resolve(selectedAddress, () => [@"BTHENUM\DEV_020000000001F\OTHER"],
    _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => false).Status == PairedUsbRadio.State.TargetAbsent,
    "radio_resolver_does_not_fall_back_to_an_unrelated_node");
Check(PairedUsbRadio.Resolve(selectedAddress, () => [pairedNode, @"BTHENUM\DEV_020000000001\ANOTHER"],
    _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => false).Status == PairedUsbRadio.State.AmbiguousTarget,
    "radio_resolver_refuses_ambiguous_peer_routes");
Check(PairedUsbRadio.Resolve(selectedAddress, () => [pairedNode], _ => [physicalRadio, virtualHost],
    _ => throw new InvalidOperationException(), id => id == virtualHost).Status == PairedUsbRadio.State.UnsupportedRadio,
    "radio_resolver_never_selects_a_usbip_virtual_radio");
Check(PairedUsbRadio.Resolve(selectedAddress, () => [pairedNode], _ => [physicalRadio],
    _ => pairedRadio with { Started = false }, _ => false).Status == PairedUsbRadio.State.UnsupportedRadio,
    "radio_resolver_requires_a_started_bluetooth_usb_driver");
var healthyRoute = new PairedUsbRadio.Resolution(PairedUsbRadio.State.Ready, physicalRadio);
Check(PairedUsbRadio.RequireInBoxWinUsb(healthyRoute, id => id == physicalRadio
        ? AdapterDriverBinding.Compatibility.Compatible : throw new InvalidOperationException()) == healthyRoute,
    "compatibility_probe_uses_the_resolved_exact_radio");
Check(PairedUsbRadio.RequireInBoxWinUsb(healthyRoute, _ => AdapterDriverBinding.Compatibility.NoMatch) ==
    new PairedUsbRadio.Resolution(PairedUsbRadio.State.NoCompatibleWinUsb), "healthy_bluetooth_is_not_proof_of_winusb_compatibility");
Check(PairedUsbRadio.RequireInBoxWinUsb(healthyRoute, _ => AdapterDriverBinding.Compatibility.Unavailable) ==
    new PairedUsbRadio.Resolution(PairedUsbRadio.State.WinUsbCompatibilityUnavailable), "unknown_compatibility_never_authorizes_the_binding");
var absentRoute = new PairedUsbRadio.Resolution(PairedUsbRadio.State.TargetAbsent);
Check(PairedUsbRadio.RequireInBoxWinUsb(absentRoute, _ => throw new InvalidOperationException()) == absentRoute,
    "missing_target_never_queries_a_different_radio");

string journalDirectory = Path.Combine(Path.GetTempPath(), "apb-binding-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(journalDirectory);
try
{
    var radio = new FakeBindingBackend();
    string journalPath = Path.Combine(journalDirectory, "adapter-recovery.json");
    radio.BeforeMutation = () => Check(File.Exists(journalPath), "baseline_is_durable_before_driver_mutation");
    var transaction = new AdapterBindingTransaction(journalDirectory, radio);
    foreach (var compatibility in new[] { AdapterDriverBinding.Compatibility.NoMatch, AdapterDriverBinding.Compatibility.Unavailable })
    {
        radio.Compatibility = compatibility;
        radio.BeforeMutation = () => throw new Exception("Incompatible device must not be mutated");
        try { transaction.TakeOver(radio.Original.Instance); throw new Exception("Unconfirmed compatibility accepted"); }
        catch (InvalidOperationException)
        {
            Check(!File.Exists(journalPath) && radio.Current == radio.Original,
                "unconfirmed_winusb_compatibility_stops_before_journal_and_mutation_" + compatibility);
        }
    }
    radio.Compatibility = AdapterDriverBinding.Compatibility.Compatible;
    radio.BeforeMutation = () => Check(File.Exists(journalPath), "baseline_is_durable_before_driver_mutation");
    Check(transaction.Inspect() is { Pending: false, State: "no-journal" } && !File.Exists(journalPath),
        "recovery_status_does_not_create_a_journal");
    transaction.TakeOver(radio.Original.Instance);
    Check(radio.Current.Service == "WinUSB", "exact_adapter_takeover_is_confirmed");
    Check(transaction.Inspect() is { Pending: true, State: "winusb-bound", Started: true },
        "healthy_pnp_status_does_not_imply_the_original_driver_was_restored");
    var winUsbSnapshot = radio.Current;
    radio.Current = radio.Original with { Started = false, Problem = 31 };
    Check(transaction.Inspect() is { State: "original-driver-not-healthy", Problem: 31 },
        "original_driver_identity_without_device_start_is_not_recovery_success");
    radio.Current = radio.Original;
    Check(transaction.Inspect() is { State: "original-driver-started", Started: true } && File.Exists(journalPath),
        "status_can_confirm_the_original_driver_without_removing_the_journal");
    radio.Current = winUsbSnapshot;
    try { transaction.TakeOver(radio.Original.Instance); throw new Exception("Existing transaction overwritten"); }
    catch (InvalidOperationException) { Check(true, "existing_recovery_journal_blocks_another_takeover"); }
    // New owner simulates a process restart without disposing the old transaction.
    new AdapterBindingTransaction(journalDirectory, radio).Recover();
    Check(radio.Current == radio.Original && !File.Exists(journalPath), "restart_recovery_restores_exact_driver_and_removes_journal");
    transaction.TakeOver(radio.Original.Instance);
    var verifyBindingHook = radio.BeforeMutation;
    radio.BeforeMutation = () => throw new InvalidOperationException("Confirmation must never bind a driver");
    Check(transaction.ConfirmRestored() is { State: "winusb-bound", Pending: true } && File.Exists(journalPath),
        "recovery_confirmation_preserves_the_journal_when_winusb_is_bound");
    radio.Current = radio.Original with { Started = false, Problem = 31 };
    Check(transaction.ConfirmRestored() is { State: "original-driver-not-healthy", Pending: true } && File.Exists(journalPath),
        "recovery_confirmation_requires_the_original_device_to_be_healthy");
    radio.Current = radio.Original;
    Check(transaction.ConfirmRestored() is { State: "original-driver-started", Pending: false } && !File.Exists(journalPath),
        "external_recovery_confirmation_clears_only_a_verified_journal_without_binding");
    radio.BeforeMutation = verifyBindingHook;
    radio.FailTakeover = true;
    try { transaction.TakeOver(radio.Original.Instance); throw new Exception("Failed binding accepted"); }
    catch (IOException) { Check(radio.Current == radio.Original && !File.Exists(journalPath), "partially_failed_binding_restores_automatically"); }
    radio.FailRecovery = true;
    try { transaction.TakeOver(radio.Original.Instance); throw new Exception("Failed recovery accepted"); }
    catch (AggregateException) { Check(File.Exists(journalPath), "failed_recovery_keeps_original_durable_journal"); }
    radio.FailRecovery = false;
    radio.Compatibility = AdapterDriverBinding.Compatibility.NoMatch;
    transaction.Recover();
    Check(radio.Current == radio.Original && !File.Exists(journalPath), "failed_recovery_can_be_retried");
    Check(radio.Current == radio.Original, "lost_winusb_compatibility_never_blocks_original_driver_recovery");
    radio.Compatibility = AdapterDriverBinding.Compatibility.Compatible;
    radio.FailTakeover = false;
    radio.UnhealthyTakeover = true;
    try { transaction.TakeOver(radio.Original.Instance); throw new Exception("Unhealthy WinUSB accepted"); }
    catch (InvalidOperationException) { Check(radio.Current == radio.Original && !File.Exists(journalPath), "matching_driver_with_pnp_error_is_rolled_back"); }
    radio.UnhealthyRecovery = true;
    try { transaction.TakeOver(radio.Original.Instance); throw new Exception("Unhealthy restoration accepted"); }
    catch (AggregateException) { Check(File.Exists(journalPath), "matching_original_driver_with_pnp_error_retains_recovery_journal"); }
    radio.UnhealthyRecovery = false;
    transaction.Recover();
    Check(radio.Current == radio.Original && !File.Exists(journalPath), "unhealthy_restoration_can_recover_when_radio_starts");
    radio.UnhealthyTakeover = false;
    radio.UnboundTakeover = true;
    radio.FailTakeover = true;
    try { transaction.TakeOver(radio.Original.Instance); throw new Exception("Partial unbind accepted"); }
    catch (IOException) { Check(radio.Current == radio.Original && !File.Exists(journalPath), "missing_current_driver_does_not_block_original_driver_recovery"); }
}
finally { Directory.Delete(journalDirectory, true); }
var targetLink = new HciTargetLink(Convert.FromHexString("060504030201"));
targetLink.Observe(Convert.FromHexString("030B0042000F05040302010101"));
targetLink.Observe(Convert.FromHexString("080400420002"));
Check(targetLink.Current is null, "another_peers_encryption_does_not_select_a_control_target");
targetLink.Observe(Convert.FromHexString("030B0042000605040302010100"));
Check(targetLink.Current is null, "connection_without_encryption_is_not_ready_for_control");
targetLink.Observe(Convert.FromHexString("59050042000210"));
var firstLink = targetLink.Current;
Check(firstLink is { Handle: 0x42 }, "encrypted_target_acl_is_bound_to_the_exact_handle");
targetLink.Observe(Convert.FromHexString("050401420013"));
Check(targetLink.Current == firstLink, "failed_disconnect_leaves_the_target_link_alive");
targetLink.Observe(Convert.FromHexString("080400420000"));
Check(targetLink.Current is null, "disabling_encryption_withdraws_the_target_lease");
targetLink.Observe(Convert.FromHexString("080400420002"));
Check(targetLink.Current is not null && targetLink.Current != firstLink,
    "reencryption_requires_a_new_control_lease");
targetLink.Observe(Convert.FromHexString("050400420013"));
targetLink.Observe(Convert.FromHexString("030B0042000605040302010101"));
Check(targetLink.Current is not null && targetLink.Current != firstLink,
    "a_reused_handle_does_not_reuse_the_old_control_lease");
targetLink.Observe(Convert.FromHexString("0E0401030C00"));
targetLink.Observe(Convert.FromHexString("080400420002"));
Check(targetLink.Current is null, "reset_discards_target_until_connection_is_observed_again");
byte[] targetConnected = Convert.FromHexString("030B0042000605040302010101");
byte[] selectedEsco = Convert.FromHexString("2C110043000605040302010206023000300002");
var recordingTarget = new HciTargetLink(Convert.FromHexString("060504030201"));
recordingTarget.Observe(targetConnected);
using (var micWatch = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
{
    var conflict = recordingTarget.WaitForMicrophoneConflictAsync(micWatch.Token);
    byte[] foreignEsco = (byte[])selectedEsco.Clone();
    foreignEsco[5] ^= 1;
    recordingTarget.Observe(foreignEsco);
    byte[] rejectedEsco = (byte[])selectedEsco.Clone();
    rejectedEsco[2] = 1;
    recordingTarget.Observe(rejectedEsco);
    Check(!conflict.IsCompleted, "another_device_or_failed_hands_free_setup_does_not_stop_capture");
    recordingTarget.Observe(selectedEsco);
    Check(await recordingTarget.WaitForMicrophoneConflictAsync(micWatch.Token) == HciTargetLink.MicrophoneConflict.HandsFree,
        "existing_target_esco_prevents_another_microphone_capture");
    recordingTarget.Observe(Convert.FromHexString("050400430013"));
    Check(await conflict == HciTargetLink.MicrophoneConflict.HandsFree && recordingTarget.Current is { Handle: 0x42 },
        "transient_target_esco_is_reported_even_after_disconnect_without_revoking_the_acl");
    var oldSco = recordingTarget.WaitForMicrophoneConflictAsync(micWatch.Token);
    recordingTarget.Observe(Convert.FromHexString("030B0044000605040302010000"));
    Check(await oldSco == HciTargetLink.MicrophoneConflict.HandsFree, "legacy_sco_complete_is_also_a_microphone_conflict");
    recordingTarget.Observe(Convert.FromHexString("050400440013"));
    var linkLoss = recordingTarget.WaitForMicrophoneConflictAsync(micWatch.Token);
    recordingTarget.Observe(Convert.FromHexString("080400420000"));
    Check(await linkLoss == HciTargetLink.MicrophoneConflict.LinkLost,
        "losing_the_encrypted_acl_ends_microphone_capture");
}
targetLink.Observe(targetConnected);
var acl = new HciAclFraming(targetLink);
var aclLease = targetLink.Current!.Value;
byte[] l2capPayload = [1, 3, 5, 7, 9];
var fragments = HciAclFraming.Encode(aclLease, 0x0042, l2capPayload, 5);
Check(fragments.Count == 2
    && fragments[0].SequenceEqual(Convert.FromHexString("420005000500420001"))
    && fragments[1].SequenceEqual(Convert.FromHexString("4210040003050709")),
    "outgoing_acl_uses_negotiated_fragment_size_and_boundary_flags");
Check(acl.Receive(fragments[0]) is null, "partial_l2cap_pdu_does_not_deliver");
Check(acl.Receive(Convert.FromHexString("43100100FF")) is null, "another_link_fragment_is_ignored");
var frame = acl.Receive(fragments[1]);
Check(frame is { Channel: 0x42 } && frame.Link == aclLease && frame.Payload.SequenceEqual(l2capPayload),
    "target_l2cap_frames_reassemble_without_consuming_another_peers_data");
Check(acl.Receive(fragments[1]) is null, "orphaned_continuation_does_not_deliver");
acl.Receive(fragments[0]);
targetLink.Observe(Convert.FromHexString("050400420013"));
targetLink.Observe(targetConnected);
Check(acl.Receive(fragments[1]) is null, "fragment_does_not_cross_reused_handle_generation");
acl.Receive(fragments[0]);
Check(acl.Receive(Convert.FromHexString("4210050003050709FF")) is null
    && acl.Receive(fragments[1]) is null, "overrun_drops_pending_pdu");
Check(acl.Receive(Convert.FromHexString("422002000500")) is null
    && acl.Receive(Convert.FromHexString("4210070042000103050709"))?.Payload.SequenceEqual(l2capPayload) == true,
    "l2cap_header_can_cross_acl_fragments");
var connectSignal = L2capSignaling.Connect(7, 0x1001, 0x0043);
var configSignal = L2capSignaling.Configure(8, 0x0044, 672);
var disconnectSignal = L2capSignaling.Disconnect(9, 0x0044, 0x0043);
Check(connectSignal.SequenceEqual(Convert.FromHexString("0207040001104300"))
    && configSignal.SequenceEqual(Convert.FromHexString("04080800440000000102A002"))
    && disconnectSignal.SequenceEqual(Convert.FromHexString("0609040044004300")),
    "br_edr_signaling_addresses_peer_and_local_channels_in_wire_order");
var signals = L2capSignaling.Decode(configSignal.Concat(disconnectSignal).ToArray());
Check(signals.Count == 2 && signals[0].Identifier == 8 && signals[1].Identifier == 9
    && signals[1].Body.Span.SequenceEqual(Convert.FromHexString("44004300")),
    "batched_signaling_preserves_each_command_and_identifier");
try
{
    L2capSignaling.Decode(configSignal.Concat(disconnectSignal[..^1]).ToArray());
    throw new Exception("Truncated signal accepted");
}
catch (InvalidDataException) { Check(true, "truncated_frame_does_not_return_partial_signals"); }
var controlLease = targetLink.Current!.Value;
var channel = new L2capBasicChannel(targetLink, controlLease, 0x0043, 7, 8, 9);
bool ReceiveSignal(string hex, out byte[]? reply)
{
    byte[] bytes = Convert.FromHexString(hex);
    L2capFrame? reassembled = null;
    foreach (byte[] packet in HciAclFraming.Encode(controlLease, L2capSignaling.Channel, bytes, 9))
        reassembled = acl.Receive(packet);
    if (reassembled is null) throw new Exception("Signaling fixture did not reassemble");
    return channel.TryHandle(reassembled, L2capSignaling.Decode(reassembled.Payload).Single(), out reply);
}
Check(channel.Start(0x1001).SequenceEqual(connectSignal), "channel_sends_connect_to_selected_psm");
Check(!ReceiveSignal("030A08004400430000000000", out _)
    && !ReceiveSignal("030708004400450000000000", out _),
    "connection_response_must_match_identifier_and_local_channel");
Check(ReceiveSignal("030708000000430001000200", out var controlReply) && controlReply is null
    && channel.State == L2capChannelState.Connecting, "pending_connection_does_not_open_channel");
Check(ReceiveSignal("030708004400430000000000", out controlReply) && controlReply!.SequenceEqual(configSignal)
    && channel.State == L2capChannelState.Configuring, "accepted_connection_configures_correct_peer_cid");
Check(ReceiveSignal("05080600430000000000", out controlReply) && controlReply is null
    && channel.State == L2capChannelState.Configuring, "configuration_must_succeed_in_both_directions");
Check(ReceiveSignal("042008004300000001023000", out controlReply)
    && controlReply!.SequenceEqual(Convert.FromHexString("05200600440000000000"))
    && channel.State == L2capChannelState.Open, "peer_mtu_configuration_opens_channel_and_acknowledges_peer_cid");
Check(channel.Accepts(new L2capFrame(controlLease, 0x0043, [1]))
    && !channel.Accepts(new L2capFrame(controlLease, 0x0044, [1]))
    && channel.EncodeData([1], 32).Single().SequenceEqual(Convert.FromHexString("420005000100440001")),
    "open_channel_routes_payload_in_each_direction");
try { channel.EncodeData(new byte[49], 64); throw new Exception("Oversize payload accepted"); }
catch (ArgumentOutOfRangeException) { Check(true, "send_honors_the_peer_mtu"); }
var transmittedAap = new List<byte[]>();
int aapCloseCalls = 0;
var aap = new AapControlChannel(channel, 9, (link, packets, token) =>
{
    if (link != controlLease || token.IsCancellationRequested)
        throw new InvalidOperationException("Wrong dispatch lease or cancellation");
    L2capFrame? sent = null;
    foreach (var packet in packets) sent = acl.Receive(packet);
    if (sent is null || sent.Channel != 0x44)
        throw new InvalidDataException("AAP send did not reach the peer L2CAP CID");
    transmittedAap.Add(sent.Payload);
    return Task.CompletedTask;
}, () => { aapCloseCalls++; return ValueTask.CompletedTask; });
await using var controlSession = new AirPodsBuddy.Beta.Session(aap);
var controlTimeout = TimeSpan.FromSeconds(3);
await controlSession.StartAsync(false, controlTimeout);
Check(transmittedAap.Count == 2
    && transmittedAap[0].SequenceEqual(AirPodsBuddy.Beta.Protocol.Handshake)
    && transmittedAap[1].SequenceEqual(AirPodsBuddy.Beta.Protocol.Subscribe),
    "aap_handshake_and_subscription_run_over_negotiated_l2cap");
bool ReceiveAap(byte[] payload, ushort cid = 0x0043)
{
    L2capFrame? incoming = null;
    foreach (var packet in HciAclFraming.Encode(controlLease, cid, payload, 9))
        incoming = acl.Receive(packet);
    return incoming is not null && aap.TryReceive(incoming);
}
var ancChange = controlSession.ChangeNoiseAsync(AirPodsBuddy.Beta.NoiseMode.Anc, controlTimeout);
var ancReport = Convert.FromHexString("0400040009000D02000000");
Check(!ReceiveAap(ancReport, 0x0045) && !ancChange.IsCompleted && ReceiveAap(ancReport)
    && await ancChange == AirPodsBuddy.Beta.NoiseMode.Anc && transmittedAap.Last().SequenceEqual(ancReport),
    "aap_noise_readback_only_comes_from_our_channel");
var adaptiveChange = controlSession.ChangeNoiseAsync(AirPodsBuddy.Beta.NoiseMode.Adaptive, controlTimeout);
ReceiveAap(Convert.FromHexString("0400040009000D04000000"));
await adaptiveChange;
var levelChange = controlSession.ChangeAdaptiveLevelAsync(55, controlTimeout);
ReceiveAap(Convert.FromHexString("0400040009002E32000000"));
Check(await levelChange == 50 && transmittedAap.Last().SequenceEqual(Convert.FromHexString("0400040009002E37000000")),
    "adaptive_control_returns_the_observed_level_and_not_the_requested_level");
await controlSession.DisposeAsync();
Check(aapCloseCalls == 1, "application_and_reader_close_the_routed_channel_only_once");
Check(channel.Close()!.SequenceEqual(disconnectSignal)
    && !channel.Accepts(new L2capFrame(controlLease, 0x0043, [1])),
    "closing_rejects_application_payload");
Check(ReceiveSignal("0621040043004400", out controlReply)
    && controlReply!.SequenceEqual(Convert.FromHexString("0721040043004400"))
    && channel.State == L2capChannelState.Closing
    && ReceiveSignal("0709040044004300", out _) && channel.State == L2capChannelState.Closed,
    "simultaneous_disconnect_acknowledges_peer_and_claims_own_response");
var stale = new L2capBasicChannel(targetLink, controlLease, 0x0043, 7, 8, 9);
stale.Start(0x1001);
targetLink.Invalidate();
Check(stale.State == L2capChannelState.Closed && stale.Close() is null,
    "lost_link_cannot_send_teardown_to_a_reused_acl_handle");
var measured = HciAclCredits.ReadClassicBufferSize(Convert.FromHexString("0E0B010510001B004003000200"));
Check(measured == (27, 3), "read_buffer_size_supplies_actual_acl_packet_limits");
var credits = new HciAclCredits(measured.PacketCount);
Check(credits.TryReserve(0x42, AclSender.Windows)
    && credits.TryReserve(0x42, AclSender.Control)
    && credits.TryReserve(0x42, AclSender.Windows)
    && !credits.TryReserve(0x43, AclSender.Control) && credits.Available == 0,
    "windows_and_control_share_the_physical_controller_capacity");
byte[] mixedCompletion = Convert.FromHexString("1309024200020043000100");
Check(credits.FilterControllerEvent(mixedCompletion)!.SequenceEqual(Convert.FromHexString("1309024200010043000100"))
    && credits.Available == 2, "controller_completions_are_attributed_in_order_and_preserve_other_pools");
try
{
    credits.FilterControllerEvent(Convert.FromHexString("1309024200010042000100"));
    throw new Exception("Duplicate completion handle accepted");
}
catch (InvalidDataException) { Check(credits.Available == 2, "malformed_event_does_not_consume_valid_credits"); }
Check(credits.TryReserve(0x42, AclSender.Control)
    && credits.FilterControllerEvent(Convert.FromHexString("13050142000100"))!.SequenceEqual(Convert.FromHexString("13050142000100"))
    && credits.FilterControllerEvent(Convert.FromHexString("13050142000100")) is null
    && credits.Available == 3, "control_only_completion_is_hidden_from_windows");
try
{
    credits.FilterControllerEvent(Convert.FromHexString("13050142000100"));
    throw new Exception("Unrecorded completion accepted");
}
catch (InvalidDataException) { Check(credits.Available == 3, "duplicate_completion_cannot_mint_credits"); }
credits.TryReserve(0x42, AclSender.Windows);
credits.TryReserve(0x42, AclSender.Control);
credits.Disconnect(0x42);
Check(credits.Available == 3 && credits.TryReserve(0x42, AclSender.Windows)
    && credits.FilterControllerEvent(Convert.FromHexString("13050142000100")) is not null,
    "disconnect_flushes_pending_ownership_before_handle_reuse");
targetLink.Observe(targetConnected);
var sharedLease = targetLink.Current!.Value;
var sharedChannel = new L2capBasicChannel(targetLink, sharedLease, 0x0043, 7, 8, 9);
var signalRouter = new L2capIdentifierRouter(sharedChannel);
sharedChannel.Start(0x1001);
byte[] hostRequest = Convert.FromHexString("0207040001004100");
byte[] mappedRequest = signalRouter.FromWindows(hostRequest);
Check(mappedRequest[1] != 7 && signalRouter.FromWindows(hostRequest).SequenceEqual(mappedRequest),
    "a_windows_request_and_its_retry_do_not_use_the_control_request_id");
byte[] peerPending = Convert.FromHexString("030008000000410001000200");
peerPending[1] = mappedRequest[1];
var pendingWindows = signalRouter.FromPeer(new L2capFrame(sharedLease, 1, peerPending));
Check(pendingWindows.Windows[1] == 7 && sharedChannel.State == L2capChannelState.Connecting,
    "windows_pending_response_preserves_original_id_without_advancing_aap");
byte[] peerWindows = Convert.FromHexString("030008004500410000000000");
peerWindows[1] = mappedRequest[1];
byte[] peerControl = Convert.FromHexString("030708004400430000000000");
var routed = signalRouter.FromPeer(new L2capFrame(sharedLease, 1, peerControl.Concat(peerWindows).ToArray()));
peerWindows[1] = 7;
Check(routed.Windows.SequenceEqual(peerWindows) && routed.ControlReplies.Single().SequenceEqual(configSignal),
    "coalesced_windows_and_airpods_responses_are_sent_to_each_owner");
Check(signalRouter.FromPeer(new L2capFrame(sharedLease, 1, peerControl)).Windows.Length == 0,
    "duplicate_application_reply_is_not_visible_to_windows");
try
{
    signalRouter.FromWindows(Convert.FromHexString("0201040001004300"));
    throw new Exception("Reserved CID collision accepted");
}
catch (InvalidDataException) { Check(true, "reserved_local_channel_collision_is_detected_before_forwarding"); }
var bridgeChannel = new L2capBasicChannel(targetLink, sharedLease, 0x0043, 7, 8, 9);
var aclRouter = new HciAclRouter(targetLink, bridgeChannel, 9);
bridgeChannel.Start(0x1001);
RoutedAcl RoutePdu(ushort cid, byte[] payload, bool fromHost)
{
    var outgoing = new List<byte[]>();
    var replies = new List<byte[]>();
    foreach (byte[] packet in HciAclFraming.Encode(sharedLease, cid, payload, 9))
    {
        var result = aclRouter.Route(packet, fromHost);
        outgoing.AddRange(result.Forward);
        replies.AddRange(result.ToController);
    }
    return new(outgoing, replies);
}
byte[] Recombine(IReadOnlyList<byte[]> packets)
{
    var decoder = new HciAclFraming(targetLink);
    L2capFrame? decoded = null;
    foreach (var packet in packets) decoded = decoder.Receive(packet);
    return decoded?.Payload ?? throw new Exception("Forwarded ACL packets did not recombine");
}
byte[] handledHost = Recombine(RoutePdu(1, hostRequest, true).Forward);
Check(handledHost[1] != 7 && handledHost.AsSpan(2).SequenceEqual(hostRequest.AsSpan(2)),
    "fragmented_windows_signal_is_rewritten_before_usb_forwarding");
peerWindows[1] = handledHost[1];
var mixed = RoutePdu(1, peerControl.Concat(peerWindows).ToArray(), false);
peerWindows[1] = 7;
Check(Recombine(mixed.Forward).SequenceEqual(peerWindows)
    && Recombine(mixed.ToController).SequenceEqual(configSignal),
    "mixed_radio_reply_is_reframed_for_windows_and_generates_peer_configuration");
RoutePdu(1, Convert.FromHexString("05080600430000000000"), false);
RoutePdu(1, Convert.FromHexString("042008004300000001023000"), false);
var application = new AapControlChannel(bridgeChannel, 9, (_, _, _) => Task.CompletedTask,
    () => ValueTask.CompletedTask);
aclRouter.AttachApplication(application);
Check(RoutePdu(0x43, ancReport, false).Forward.Count == 0
    && (await application.ReadAsync(CancellationToken.None)).SequenceEqual(ancReport),
    "owned_acl_report_reaches_aap_without_being_forwarded_to_windows");
var audioFragments = HciAclFraming.Encode(sharedLease, 0x45, new byte[32], 9);
Check(audioFragments.All(packet => aclRouter.Route(packet, false).Forward.Single().SequenceEqual(packet)),
    "ordinary_bluetooth_traffic_is_forwarded_per_fragment_with_original_bytes");
await application.DisposeAsync();
var simulatedUsb = new FakeHciUsb();
var usbBridge = new HciUsbBridge(simulatedUsb, new HciUsbEndpoints(2, 2, 1),
    targetLink, aclRouter, new HciAclCredits(2));
var hostAudio = HciAclFraming.Encode(sharedLease, 0x45, [1], 27).Single();
var appWrite = HciAclFraming.Encode(sharedLease, 0x44, [3], 27).Single();
var usbOut = new UsbRequest(1, DeviceId, false, 2, 0, hostAudio.Length, 0, -1, 0, new byte[8], hostAudio, []);
var usbEvent = usbOut with { Input = true, Endpoint = 1, Length = 64, Payload = [] };
using var usbDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
Check((await usbBridge.TransferAsync(usbOut, usbDeadline.Token)).ActualLength == hostAudio.Length,
    "usb_bridge_forwards_windows_acl_write");
await usbBridge.SendControlAsync(sharedLease, [appWrite], usbDeadline.Token);
Check(simulatedUsb.Writes.Count == 2 && simulatedUsb.Writes[1].SequenceEqual(appWrite),
    "usb_bridge_dispatches_control_through_same_physical_output_pipe");
var blockedWrite = usbBridge.TransferAsync(usbOut, usbDeadline.Token);
Check(!blockedWrite.IsCompleted, "usb_bridge_backpressures_windows_when_physical_credits_are_exhausted");
simulatedUsb.Reads.Enqueue(Convert.FromHexString("13050142000200"));
var eventResult = await usbBridge.TransferAsync(usbEvent, usbDeadline.Token);
await blockedWrite;
Check(eventResult.Input.SequenceEqual(Convert.FromHexString("13050142000100")) && simulatedUsb.Writes.Count == 3,
    "usb_event_filters_application_completion_and_releases_blocked_writer");
simulatedUsb.FailWrite = true;
try
{
    await usbBridge.SendControlAsync(sharedLease, [appWrite], usbDeadline.Token);
    throw new Exception("Failed physical write should retire import");
}
catch (IOException) { Check(usbBridge.Faulted && targetLink.Current is null, "ambiguous_usb_write_retires_import_and_revokes_target"); }
var bootstrapTarget = new HciTargetLink(Convert.FromHexString("060504030201"));
var bootstrapUsb = new FakeHciUsb();
var bootstrap = new HciUsbBridge(bootstrapUsb, new HciUsbEndpoints(2, 2, 1), bootstrapTarget);
try
{
    await bootstrap.BeginControlAsync(0x1001, 0x43, 7, 8, 9, usbDeadline.Token);
    throw new Exception("Control started before prerequisites");
}
catch (InvalidOperationException) { Check(bootstrapUsb.Writes.Count == 0, "bridge_can_start_before_windows_enumeration_without_sending_control"); }
byte[] controllerSize = Convert.FromHexString("0E0B010510001B004003000200");
bootstrapUsb.Reads.Enqueue(controllerSize);
bootstrapUsb.Reads.Enqueue(targetConnected);
Check((await bootstrap.TransferAsync(usbEvent, usbDeadline.Token)).Input.SequenceEqual(controllerSize)
    && (await bootstrap.TransferAsync(usbEvent, usbDeadline.Token)).Input.SequenceEqual(targetConnected),
    "windows_receives_original_initialization_events");
var bootstrapMicConflict = bootstrap.WaitForMicrophoneConflictAsync(usbDeadline.Token);
bootstrapUsb.Reads.Enqueue(selectedEsco);
Check((await bootstrap.TransferAsync(usbEvent, usbDeadline.Token)).Input.SequenceEqual(selectedEsco) &&
    await bootstrapMicConflict == HciTargetLink.MicrophoneConflict.HandsFree,
    "usb_bridge_observes_hands_free_without_filtering_the_windows_event");
bootstrapUsb.Reads.Enqueue(Convert.FromHexString("050400430013"));
await bootstrap.TransferAsync(usbEvent, usbDeadline.Token);
var firstControl = await bootstrap.BeginControlAsync(0x1001, 0x43, 7, 8, 9, usbDeadline.Token);
Check(firstControl.State == L2capChannelState.Connecting
    && bootstrapUsb.Writes.Single().SequenceEqual(Convert.FromHexString("42000C00080001000207040001104300")),
    "bridge_opens_control_using_capacity_and_link_learned_from_controller_events");
bootstrapUsb.Reads.Enqueue(Convert.FromHexString("050400420013"));
await bootstrap.TransferAsync(usbEvent, usbDeadline.Token);
Check(firstControl.State == L2capChannelState.Closed && !bootstrap.Faulted,
    "disconnect_retires_selected_channel_without_breaking_windows_transport");
var appTarget = new HciTargetLink(Convert.FromHexString("060504030201"));
var appUsb = new FakeHciUsb();
var appBridge = new HciUsbBridge(appUsb, new HciUsbEndpoints(2, 2, 1), appTarget);
var appReady = appBridge.WaitForControlReadyAsync(usbDeadline.Token);
appUsb.Reads.Enqueue(Convert.FromHexString("0E0B010510001B00400A000200"));
appUsb.Reads.Enqueue(targetConnected);
await appBridge.TransferAsync(usbEvent, usbDeadline.Token);
Check(!appReady.IsCompleted, "readiness_waits_for_the_selected_link_even_after_receiving_buffer_capacity");
await appBridge.TransferAsync(usbEvent, usbDeadline.Token);
await appReady;
Check(appTarget.Current.HasValue, "readiness_wakes_after_the_selected_encrypted_link_is_observed");
var beginAap = appBridge.OpenAapAsync(0x1001, 0x43, 7, 8, 9, TimeSpan.FromSeconds(2), usbDeadline.Token);
Check(!beginAap.IsCompleted && appUsb.Writes.Count == 1, "opening_aap_waits_for_bidirectional_l2cap_configuration");
var appLease = appTarget.Current!.Value;
void QueueAppFrame(ushort cid, byte[] payload)
{
    foreach (byte[] packet in HciAclFraming.Encode(appLease, cid, payload, 27)) appUsb.Reads.Enqueue(packet);
}
QueueAppFrame(1, Convert.FromHexString("030708004400430000000000"));
QueueAppFrame(1, Convert.FromHexString("05080600430000000000"));
QueueAppFrame(1, Convert.FromHexString("042008004300000001024000"));
QueueAppFrame(0x45, [1]);
var appIn = usbEvent with { Endpoint = 2 };
await appBridge.TransferAsync(appIn, usbDeadline.Token);
await using var bridgeAap = await beginAap;
Check(appUsb.Writes.Count == 5 && appUsb.Writes[2].AsSpan(8).SequenceEqual(Convert.FromHexString("05200600440000000000"))
    && appUsb.Writes[3].AsSpan(8).SequenceEqual(AirPodsBuddy.Beta.Protocol.Handshake)
    && appUsb.Writes[4].AsSpan(8).SequenceEqual(AirPodsBuddy.Beta.Protocol.Subscribe),
    "usb_bridge_acks_peer_configuration_before_starting_the_aap_session");
var bridgeNoiseRequest = bridgeAap.ChangeNoiseAsync(AirPodsBuddy.Beta.NoiseMode.Anc, controlTimeout);
QueueAppFrame(0x43, ancReport);
QueueAppFrame(0x45, [2]);
var ordinaryRead = await appBridge.TransferAsync(appIn, usbDeadline.Token);
Check(ordinaryRead.Input[^1] == 2 && await bridgeNoiseRequest == AirPodsBuddy.Beta.NoiseMode.Anc,
    "usb_bridge_delivers_aap_report_and_keeps_unrelated_windows_input");
Check(RadioNoiseCommand.Parse("level", "101") is null && RadioNoiseCommand.Parse("anc", "55") is null &&
    RadioNoiseCommand.Parse("level") is null,
    "radio_session_rejects_invalid_control_commands");
int writesBeforeLevel = appUsb.Writes.Count;
var levelCommand = RadioNoiseCommand.Parse("level", "55")!;
var refusedLevel = await levelCommand.ApplyAsync(bridgeAap, controlTimeout);
Check(!refusedLevel.Matched && refusedLevel.ObservedLevel is null && appUsb.Writes.Count == writesBeforeLevel &&
    bridgeAap.IsOpen, "level_without_an_adaptive_report_does_not_write_or_close_the_session");
var transparency = RadioNoiseCommand.Parse("transparency")!.ApplyAsync(bridgeAap, controlTimeout);
QueueAppFrame(0x43, ancReport);
QueueAppFrame(0x45, [3]);
await appBridge.TransferAsync(appIn, usbDeadline.Token);
var transparencyResult = await transparency;
Check(!transparencyResult.Matched && transparencyResult.RequestedMode == AirPodsBuddy.Beta.NoiseMode.Transparency &&
    transparencyResult.ObservedMode == AirPodsBuddy.Beta.NoiseMode.Anc,
    "radio_session_reports_peer_mode_even_when_it_does_not_match_the_request");
var adaptiveMode = RadioNoiseCommand.Parse("adaptive")!.ApplyAsync(bridgeAap, controlTimeout);
QueueAppFrame(0x43, AirPodsBuddy.Beta.Protocol.SetNoise(AirPodsBuddy.Beta.NoiseMode.Adaptive));
QueueAppFrame(0x45, [4]);
await appBridge.TransferAsync(appIn, usbDeadline.Token);
Check((await adaptiveMode).Matched, "radio_session_can_switch_modes_without_a_second_import");
var acceptedLevel = levelCommand.ApplyAsync(bridgeAap, controlTimeout);
QueueAppFrame(0x43, AirPodsBuddy.Beta.Protocol.SetAdaptiveLevel(58));
QueueAppFrame(0x45, [5]);
await appBridge.TransferAsync(appIn, usbDeadline.Token);
var levelResult = await acceptedLevel;
Check(!levelResult.Matched && levelResult.RequestedLevel == 55 && levelResult.ObservedLevel == 58 &&
    appUsb.Writes.Last().AsSpan(8).SequenceEqual(AirPodsBuddy.Beta.Protocol.SetAdaptiveLevel(55)),
    "standalone_level_command_writes_only_the_level_and_reports_the_actual_peer_value");
int writesBeforeStatus = appUsb.Writes.Count;
Check(bridgeAap.ReadNoiseState() == new AirPodsBuddy.Beta.NoiseState(true, AirPodsBuddy.Beta.NoiseMode.Adaptive, 58) &&
    appUsb.Writes.Count == writesBeforeStatus, "bridge_status_reports_the_peer_level_without_sending_traffic");
QueueAppFrame(0x43, Convert.FromHexString("040004000400030401640101020100020108014F0401"));
QueueAppFrame(0x43, Convert.FromHexString("0400040006000002"));
QueueAppFrame(0x45, [6]);
await appBridge.TransferAsync(appIn, usbDeadline.Token);
using (var observationDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
    while (bridgeAap.ReadObservation().Ears is null)
        await Task.Delay(5, observationDeadline.Token);
var observation = bridgeAap.ReadObservation();
Check(observation.Battery is { Left: 100, Right: 0, Case: null } &&
    observation.Ears is { Primary: AirPodsBuddy.Beta.EarState.InEar, Secondary: AirPodsBuddy.Beta.EarState.InCase } &&
    observation.BatteryReceivedAt.HasValue && observation.EarsReceivedAt.HasValue &&
    appUsb.Writes.Count == writesBeforeStatus, "bridge_observes_battery_and_ear_roles_without_writes");
if (OperatingSystem.IsWindows())
{
    Check(WindowsPnp.ReadInstallQueue() is WindowsPnp.InstallQueueState.Idle or WindowsPnp.InstallQueueState.Pending,
        "native_pnp_install_queue_can_be_sampled_without_waiting");
    Check(WindowsPnp.CountVirtualUsbDevices(0, 0) == 0,
        "native_usb_presence_returns_no_match_for_reserved_test_identity");
    await AacEldProbe.CheckCombinedControlAsync(Check);
    Check(LocalRadioControl.DetermineEndState(true, true, false) == LocalRadioControl.EndState.Restored &&
        LocalRadioControl.DetermineEndState(true, true, true) == LocalRadioControl.EndState.RecoveryRequired &&
        LocalRadioControl.DetermineEndState(true, false, false) == LocalRadioControl.EndState.RecoveryUnconfirmed &&
        LocalRadioControl.DetermineEndState(false, false, false) == LocalRadioControl.EndState.NoChange,
        "radio_end_receipt_distinguishes_verified_recovery_pending_and_no_binding");

    string startupNonce = Guid.NewGuid().ToString("N");
    await using (var startupPipe = LocalRadioControl.CreatePipe(startupNonce))
    await using (var startupClient = new NamedPipeClientStream(".", "AirPodsBuddy-Radio-" + startupNonce,
        PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification))
    {
        using var startup = new CancellationTokenSource();
        using var monitorStop = new CancellationTokenSource();
        using var startupDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var connect = startupPipe.WaitForConnectionAsync(startupDeadline.Token);
        await startupClient.ConnectAsync(startupDeadline.Token);
        await connect;
        var monitor = LocalRadioControl.CancelStartupOnPipeLossAsync(startupPipe, startup, monitorStop.Token);
        monitorStop.Cancel();
        await monitor.WaitAsync(startupDeadline.Token);
        Check(!startup.IsCancellationRequested, "retiring_startup_monitor_does_not_cancel_the_session");
        monitor = LocalRadioControl.CancelStartupOnPipeLossAsync(startupPipe, startup, startupDeadline.Token);
        await startupClient.DisposeAsync();
        await monitor.WaitAsync(startupDeadline.Token);
        Check(startup.IsCancellationRequested, "desktop_pipe_loss_cancels_pending_radio_startup");
    }

    string wrongClientNonce = Guid.NewGuid().ToString("N");
    using var selectionDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
    await using (var selectionPipe = LocalRadioControl.CreatePipe(wrongClientNonce))
    await using (var wrongClient = new NamedPipeClientStream(".", "AirPodsBuddy-Radio-" + wrongClientNonce,
        PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification))
    {
        var selection = LocalRadioControl.ReadDesktopSelectionAsync(selectionPipe, uint.MaxValue, selectionDeadline.Token);
        await wrongClient.ConnectAsync(selectionDeadline.Token);
        try { await selection; throw new InvalidOperationException("Accepted a different desktop process"); }
        catch (UnauthorizedAccessException) { Check(true, "worker_refuses_an_unexpected_desktop_process_before_reading_a_selection"); }
    }

    // A desktop worker waiting for its next command must be woken by the
    // session's end even if the underlying device close reports failure.
    string closeNonce = Guid.NewGuid().ToString("N");
    using (var closeLimit = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
    await using (var closePipe = LocalRadioControl.CreatePipe(closeNonce))
    await using (var closeClient = new NamedPipeClientStream(".", "AirPodsBuddy-Radio-" + closeNonce,
        PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification))
    {
        var closeChannel = new FailingCloseChannel();
        var closeSession = new AirPodsBuddy.Beta.Session(closeChannel);
        await closeSession.StartAsync(false, TimeSpan.FromSeconds(1));
        var waiting = LocalRadioControl.ServeAsync(closePipe, closeSession, closeLimit.Token);
        await closeClient.ConnectAsync(closeLimit.Token);
        using var closeReplies = new StreamReader(closeClient, Encoding.UTF8, leaveOpen: true);
        using var closeGreeting = JsonDocument.Parse((await closeReplies.ReadLineAsync(closeLimit.Token))!);
        Check(closeGreeting.RootElement.GetProperty("state").GetString() == "channel-open",
            "closing_failure_fixture_waits_on_a_real_idle_desktop_pipe");
        closeChannel.End();
        await waiting.WaitAsync(closeLimit.Token);
        bool failed = false;
        try { await closeSession.DisposeAsync(); }
        catch (IOException) { failed = true; }
        Check(failed && closeChannel.CloseCount == 1 && !closeSession.IsOpen && !closeLimit.IsCancellationRequested,
            "failed_aap_close_wakes_idle_desktop_pipe_without_claiming_recovery");
    }

    string nonce = Guid.NewGuid().ToString("N");
    using var pipeLimit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
    await using var controlPipe = LocalRadioControl.CreatePipe(nonce);
    var servingControl = LocalRadioControl.ServeAsync(controlPipe, bridgeAap, pipeLimit.Token);
    await using var controlClient = new NamedPipeClientStream(".", "AirPodsBuddy-Radio-" + nonce,
        PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
    await controlClient.ConnectAsync(pipeLimit.Token);
    using var replies = new StreamReader(controlClient, Encoding.UTF8, leaveOpen: true);
    using var greeting = JsonDocument.Parse((await replies.ReadLineAsync(pipeLimit.Token))!);
    Check(greeting.RootElement.GetProperty("state").GetString() == "channel-open", "local_pipe_announces_the_open_aap_session");
    await controlClient.WriteAsync("status\r\n"u8.ToArray(), pipeLimit.Token);
    using var status = JsonDocument.Parse((await replies.ReadLineAsync(pipeLimit.Token))!);
    Check(status.RootElement.GetProperty("observedLevel").GetInt32() == 58 &&
        appUsb.Writes.Count == writesBeforeStatus, "local_pipe_returns_actual_readback_without_a_bluetooth_write");
    await controlClient.WriteAsync("status extended\n"u8.ToArray(), pipeLimit.Token);
    using var extended = JsonDocument.Parse((await replies.ReadLineAsync(pipeLimit.Token))!);
    var values = extended.RootElement;
    Check(values.GetProperty("leftBattery").GetInt32() == 100 && values.GetProperty("rightBattery").GetInt32() == 0 &&
        values.GetProperty("caseBattery").ValueKind == JsonValueKind.Null &&
        values.GetProperty("batteryAt").GetInt64() == observation.BatteryReceivedAt!.Value.ToUnixTimeSeconds() &&
        values.GetProperty("primaryEar").GetString() == "InEar" && values.GetProperty("secondaryEar").GetString() == "InCase" &&
        values.GetProperty("earsAt").GetInt64() == observation.EarsReceivedAt!.Value.ToUnixTimeSeconds() &&
        appUsb.Writes.Count == writesBeforeStatus, "local_pipe_extended_status_returns_atomic_observation_without_radio_write");
    await controlClient.WriteAsync("radio-probe\n"u8.ToArray(), pipeLimit.Token);
    using var rejected = JsonDocument.Parse((await replies.ReadLineAsync(pipeLimit.Token))!);
    Check(rejected.RootElement.GetProperty("state").GetString() == "invalid-command" &&
        appUsb.Writes.Count == writesBeforeStatus, "local_pipe_rejects_commands_outside_the_control_allowlist");
    await controlClient.WriteAsync("quit\n"u8.ToArray(), pipeLimit.Token);
    await servingControl.WaitAsync(pipeLimit.Token);
    Check(!pipeLimit.IsCancellationRequested, "local_pipe_quit_returns_control_to_the_import_owner");
}
if (OperatingSystem.IsWindows() && args.Length is 2 or 3)
{
    async Task<(int ExitCode, string Output, string Error)> RunDesktopClient(uint expectedPid, bool autoHotkey = false,
        bool menu = false, bool desktopMenu = false, string? rejectedState = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        string nonce = Guid.NewGuid().ToString("N");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        await using var pipe = LocalRadioControl.CreatePipe(nonce);
        var start = new ProcessStartInfo(autoHotkey ? args[2] : args[0])
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        string[] prefix = autoHotkey ? ["/ErrorStdOut", Path.GetFullPath("tests/radio_control_pipe_test.ahk")] :
            [args[1], "radio-client"];
        foreach (string argument in prefix.Concat([nonce, expectedPid.ToString(CultureInfo.InvariantCulture)]))
            start.ArgumentList.Add(argument);
        if (menu) start.ArgumentList.Add(rejectedState is not null ? "desktop-rejected" : desktopMenu ? "desktop-menu" : "menu");
        if (rejectedState is not null) start.ArgumentList.Add(rejectedState);
        using var client = Process.Start(start)!;
        async Task ServeDesktopMenuAsync()
        {
            string address = await LocalRadioControl.ReadDesktopSelectionAsync(pipe, (uint)client.Id, limit.Token);
            Check(address == selectedAddress, "native_desktop_sends_one_selection_on_the_worker_pipe");
            if (rejectedState is not null)
            {
                await LocalRadioControl.ReportDesktopStartupFailureAsync(pipe, rejectedState, limit.Token);
                return;
            }
            await LocalRadioControl.ServeAsync(pipe, bridgeAap, limit.Token);
            await LocalRadioControl.ReportDesktopEndAsync(pipe, LocalRadioControl.EndState.Restored);
        }
        var server = desktopMenu ? ServeDesktopMenuAsync() : LocalRadioControl.ServeAsync(pipe, bridgeAap, limit.Token);
        var output = client.StandardOutput.ReadToEndAsync(limit.Token);
        var error = client.StandardError.ReadToEndAsync(limit.Token);
        try
        {
            if (!autoHotkey)
                await client.StandardInput.WriteAsync("status\nquit\n".AsMemory(), limit.Token);
            client.StandardInput.Close();
            await client.WaitForExitAsync(limit.Token);
            await server.WaitAsync(limit.Token);
            return (client.ExitCode, await output, await error);
        }
        finally
        {
            if (!client.HasExited) client.Kill();
        }
    }

    var desktop = await RunDesktopClient((uint)Environment.ProcessId);
    Check(desktop.ExitCode == 0 && desktop.Output.Contains("\"observedLevel\":58") &&
        appUsb.Writes.Count == writesBeforeStatus,
        "standalone_desktop_client_reads_the_selected_worker_and_returns_the_real_status");
    var wrongWorker = await RunDesktopClient(uint.MaxValue);
    Check(wrongWorker.ExitCode != 0 && wrongWorker.Output.Length == 0 &&
        wrongWorker.Error.Contains("does not belong") && appUsb.Writes.Count == writesBeforeStatus,
        "standalone_desktop_client_refuses_a_different_server_pid_before_sending");
    if (args.Length == 3)
    {
        var host = await RunDesktopClient((uint)Environment.ProcessId, autoHotkey: true);
        Check(host.ExitCode == 0 && host.Output.Contains("AutoHotkey control client returned observed state") &&
            appUsb.Writes.Count == writesBeforeStatus, "autohotkey_can_poll_the_actual_worker_and_enforce_one_pending_request");
        var wrongHost = await RunDesktopClient(uint.MaxValue, autoHotkey: true);
        Check(wrongHost.ExitCode != 0 && (wrongHost.Error + wrongHost.Output).Contains("different worker") &&
            appUsb.Writes.Count == writesBeforeStatus, "autohotkey_refuses_an_unexpected_worker");
        var hostMenu = await RunDesktopClient((uint)Environment.ProcessId, autoHotkey: true, menu: true);
        if (hostMenu.ExitCode != 0)
            throw new InvalidOperationException($"AutoHotkey menu exit {hostMenu.ExitCode}: {hostMenu.Error}{hostMenu.Output}");
        Check(hostMenu.ExitCode == 0 && hostMenu.Output.Contains("tray menu follows the active worker") &&
            appUsb.Writes.Count == writesBeforeStatus, "autohotkey_tray_menu_uses_peer_state_and_hides_after_stop");
        var selectedMenu = await RunDesktopClient((uint)Environment.ProcessId, autoHotkey: true, menu: true, desktopMenu: true);
        Check(selectedMenu.ExitCode == 0 && selectedMenu.Output.Contains("tray menu follows the active worker") &&
            appUsb.Writes.Count == writesBeforeStatus, "native_desktop_channel_transitions_from_selection_to_noise_readback");
        foreach (string state in new[] { "NoCompatibleWinUsb", "WinUsbCompatibilityUnavailable" })
        {
            var rejectedMenu = await RunDesktopClient((uint)Environment.ProcessId, autoHotkey: true,
                menu: true, desktopMenu: true, rejectedState: state);
            Check(rejectedMenu.ExitCode == 0 && rejectedMenu.Output.Contains(state) &&
                appUsb.Writes.Count == writesBeforeStatus, "native_desktop_reports_preflight_without_enabling_menu_" + state);
        }
    }
}
await bridgeAap.DisposeAsync();
Check(bridgeAap.ReadObservation() == default, "closed_radio_session_discards_all_observations");
Check(appUsb.Writes.Last().AsSpan(8).SequenceEqual(disconnectSignal),
    "disposing_aap_session_sends_l2cap_disconnect_on_physical_usb");
var importUsb = new FakeHciUsb();
importUsb.Reads.Enqueue(controllerSize);
importUsb.Reads.Enqueue(targetConnected);
var importTarget = new HciTargetLink(Convert.FromHexString("060504030201"));
int opens = 0;
var bridgeExport = new UsbIpExportServer(descriptor, interfaceRecords, () =>
{
    if (++opens == 1) throw new IOException("Simulated unavailable USB interface");
    return new HciUsbBridge(importUsb, new HciUsbEndpoints(2, 2, 1), importTarget);
});
using var importStop = new CancellationTokenSource(TimeSpan.FromSeconds(4));
var runningExport = bridgeExport.RunAsync(importStop.Token);
byte[] bridgeImport = Op(0x8003).Concat(descriptor.AsSpan(256, 32).ToArray()).ToArray();
using (var refusedClient = new TcpClient())
{
    await refusedClient.ConnectAsync(IPAddress.Loopback, bridgeExport.Port, importStop.Token);
    var stream = refusedClient.GetStream();
    await stream.WriteAsync(bridgeImport, importStop.Token);
    byte[] response = new byte[8];
    await stream.ReadExactlyAsync(response, importStop.Token);
    Check(UsbIpWire.U32(response, 4) != 0 && !importUsb.Disposed,
        "unavailable_physical_interface_refuses_import_before_success_reply");
    Check(await stream.ReadAsync(new byte[1], importStop.Token) == 0, "failed_import_socket_closes_cleanly");
}
using (var importer = new TcpClient())
{
    await importer.ConnectAsync(IPAddress.Loopback, bridgeExport.Port, importStop.Token);
    var stream = importer.GetStream();
    await stream.WriteAsync(bridgeImport, importStop.Token);
    byte[] response = new byte[320];
    await stream.ReadExactlyAsync(response, importStop.Token);
    Check(UsbIpWire.U32(response, 4) == 0 && opens == 2, "fresh_usb_backend_is_opened_for_successful_import");
    for (uint sequence = 1; sequence <= 2; sequence++)
    {
        await stream.WriteAsync(Header(1, sequence, length: 64), importStop.Token);
        byte[] eventReply = new byte[48 + 13];
        await stream.ReadExactlyAsync(eventReply, importStop.Token);
        Check(eventReply.AsSpan(48).SequenceEqual(sequence == 1 ? controllerSize : targetConnected),
            "usbip_import_preserves_hci_event_payload_" + sequence);
    }
    Check(importTarget.Current.HasValue, "imported_bridge_observes_the_target_connection");
}
importStop.Cancel();
await runningExport.WaitAsync(TimeSpan.FromSeconds(3));
Check(importUsb.Disposed && importTarget.Current is null, "import_shutdown_disposes_physical_backend_and_revokes_target");
string importedPortListing = "Imported USB devices\r\n" +
    "Port 03: device in use at High Speed\r\n    -> usbip://127.0.0.1:32400/1-1\r\n" +
    "Port 08: device in use at High Speed\r\n    -> usbip://127.0.0.1:3240/1-1\r\n" +
    "Port 11: device in use at High Speed\r\n    -> usbip://127.0.0.1:3240/1-10\r\n";
Check(UsbIpPortListing.FindLoopback(importedPortListing, 3240) == 8 &&
    UsbIpPortListing.FindLoopback(importedPortListing, 9999) is null,
    "virtual_cleanup_matches_tcp_port_and_bus_id_exactly");
string microphoneListing = importedPortListing + "\nPort 12: device in use at Full Speed\n -> usbip://127.0.0.1:3240/1-2\n";
Check(UsbIpPortListing.FindLoopback(microphoneListing, 3240, UsbIpExportKind.Microphone) == 12 &&
    UsbIpPortListing.FindLoopback(microphoneListing, 3240, UsbIpExportKind.Radio) == 8,
    "same_port_radio_and_microphone_are_distinguished_by_their_full_export_identity");
var temporaryJournal = Directory.CreateTempSubdirectory("apb-ip-cleanup-");
try
{
    var cleanup = new UsbIpCleanupJournal(temporaryJournal.FullName);
    string legacy = Path.Combine(temporaryJournal.FullName, "virtual-export.txt");
    File.WriteAllText(legacy, "4321");
    cleanup.Record(4567, UsbIpExportKind.Microphone);
    var calls = new List<(int Port, UsbIpExportKind Kind)>();
    try
    {
        await cleanup.RecoverAsync((port, kind, _) =>
        {
            calls.Add((port, kind));
            return kind == UsbIpExportKind.Microphone ? Task.FromException(new IOException("test")) : Task.CompletedTask;
        }, default);
        throw new Exception("Failed cleanup unexpectedly succeeded");
    }
    catch (IOException)
    {
        Check(calls.SequenceEqual(new[] { (4567, UsbIpExportKind.Microphone), (4321, UsbIpExportKind.Radio) }) &&
            cleanup.Pending && !File.Exists(legacy), "microphone_cleanup_failure_preserves_only_its_record_and_still_recovers_legacy_radio");
    }
    calls.Clear();
    await cleanup.RecoverAsync((port, kind, _) => { calls.Add((port, kind)); return Task.CompletedTask; }, default);
    Check(calls.SequenceEqual(new[] { (4567, UsbIpExportKind.Microphone) }) &&
        !cleanup.Pending, "recovery_retry_reuses_only_the_still_pending_microphone_identity");
    cleanup.Record(4321, UsbIpExportKind.Radio);
    cleanup.Record(4567, UsbIpExportKind.Microphone);
    calls.Clear();
    await cleanup.RecoverOneAsync(UsbIpExportKind.Microphone,
        (port, kind, _) => { calls.Add((port, kind)); return Task.CompletedTask; }, default);
    Check(calls.SequenceEqual(new[] { (4567, UsbIpExportKind.Microphone) }) &&
        cleanup.PendingFor(UsbIpExportKind.Radio) && !cleanup.PendingFor(UsbIpExportKind.Microphone),
        "isolated_microphone_recovery_cannot_touch_the_radio_record");
}
finally
{
    File.Delete(Path.Combine(temporaryJournal.FullName, "virtual-export.txt"));
    File.Delete(Path.Combine(temporaryJournal.FullName, "virtual-microphone.txt"));
    temporaryJournal.Delete();
}
try
{
    UsbIpPortListing.FindLoopback(importedPortListing + "Port 12: device in use at High Speed\n -> usbip://127.0.0.1:3240/1-1", 3240);
    throw new Exception("Ambiguous virtual cleanup accepted");
}
catch (InvalidDataException) { Check(true, "virtual_cleanup_refuses_ambiguous_port_ownership"); }
using var observedDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
var observedCidTarget = new HciTargetLink(Convert.FromHexString("060504030201"));
var observedCidUsb = new FakeHciUsb();
using var observedCidBridge = new HciUsbBridge(observedCidUsb, new HciUsbEndpoints(2, 2, 1), observedCidTarget);
observedCidUsb.Reads.Enqueue(Convert.FromHexString("0E0B010510001B00400A000200"));
observedCidUsb.Reads.Enqueue(Convert.FromHexString("030B0042000605040302010100"));
await observedCidBridge.TransferAsync(usbEvent, observedDeadline.Token);
await observedCidBridge.TransferAsync(usbEvent, observedDeadline.Token);
var preEncryptionRequest = HciAclFraming.Encode(new HciTargetLink.Lease(0x42, 0), 1,
    L2capSignaling.Connect(255, 1, 0xff00), 8);
await observedCidBridge.TransferAsync(usbOut with
{
    Payload = preEncryptionRequest[0], Length = preEncryptionRequest[0].Length
}, observedDeadline.Token);
observedCidUsb.Reads.Enqueue(Convert.FromHexString("080400420001"));
await observedCidBridge.TransferAsync(usbEvent, observedDeadline.Token);
await observedCidBridge.TransferAsync(usbOut with
{
    Payload = preEncryptionRequest[1], Length = preEncryptionRequest[1].Length
}, observedDeadline.Token);
try
{
    await observedCidBridge.BeginControlAsync(0x1001, 0xff00, 7, 8, 9, observedDeadline.Token);
    throw new Exception("Already allocated channel accepted");
}
catch (InvalidOperationException)
{
    Check(observedCidUsb.Writes.Count == 2 && !observedCidBridge.Faulted, "preexisting_windows_cid_is_refused_without_interrupting_audio");
}
try
{
    await observedCidBridge.BeginControlAsync(0x1001, 0, 255, 8, 9, observedDeadline.Token);
    throw new Exception("Outstanding Windows signaling identifier accepted");
}
catch (InvalidOperationException)
{
    Check(observedCidUsb.Writes.Count == 2 && !observedCidBridge.Faulted,
        "outstanding_windows_id_is_refused_without_interrupting_audio");
}
var passiveReply = HciAclFraming.Encode(observedCidTarget.Current!.Value, 1,
    Convert.FromHexString("03FF0800000000FF01000000"), 8);
var observedAclRead = usbEvent with { Endpoint = 2 };
observedCidUsb.Reads.Enqueue(passiveReply[0]);
await observedCidBridge.TransferAsync(observedAclRead, observedDeadline.Token);
var activateControl = observedCidBridge.BeginControlAsync(0x1001, 0, 0, 0, 0, observedDeadline.Token);
Check(!activateControl.IsCompleted && observedCidUsb.Writes.Count == 2,
    "control_waits_for_an_inbound_pdu_already_forwarded_in_part");
observedCidUsb.Reads.Enqueue(passiveReply[1]);
Check((await observedCidBridge.TransferAsync(observedAclRead, observedDeadline.Token)).Input.SequenceEqual(passiveReply[1]),
    "the_final_passive_fragment_is_forwarded_unchanged");
var channelWithOutstandingWindows = await activateControl;
Check(observedCidUsb.Writes.Last().AsSpan(14).SequenceEqual(Convert.FromHexString("FFFE")),
    "auto_cid_allocation_avoids_windows_signaling_split_across_encryption");
Check(observedCidUsb.Writes.Last()[9] == 254, "auto_ids_preserve_the_windows_id_after_a_pending_response");
var finalReply = HciAclFraming.Encode(observedCidTarget.Current!.Value, 1,
    Convert.FromHexString("03FF0800410000FF00000000"), 27).Single();
observedCidUsb.Reads.Enqueue(finalReply);
Check((await observedCidBridge.TransferAsync(observedAclRead, observedDeadline.Token)).Input.SequenceEqual(finalReply) &&
    channelWithOutstandingWindows.State == L2capChannelState.Connecting,
    "the_final_windows_response_crosses_activation_without_rewriting_its_id");
Console.WriteLine($"RESULT checks={checks}");

sealed class FakeHciUsb : IUsbTransferDevice, IDisposable
{
    public List<byte[]> Writes { get; } = [];
    public Queue<byte[]> Reads { get; } = [];
    public bool FailWrite { get; set; }
    public bool Disposed { get; private set; }
    public void Dispose() => Disposed = true;

    public Task<UsbCompletion> TransferAsync(UsbRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.Input)
        {
            byte[] bytes = Reads.Dequeue();
            return Task.FromResult(new UsbCompletion(0, bytes, bytes.Length));
        }
        if (FailWrite) return Task.FromResult(new UsbCompletion(-5, [], 0));
        Writes.Add(request.Payload);
        return Task.FromResult(new UsbCompletion(0, [], request.Length));
    }
}

sealed class FakeBindingBackend : IAdapterBindingBackend
{
    public AdapterDriverBinding.Snapshot Original { get; } = new(@"USB\VID_1234&PID_ABCD\SYNTHETIC", "bth.inf",
        new Guid("e0cbf06c-cd8b-4647-bb8a-263b43f0f974"), "Synthetic Radio", "BTHUSB", 1);
    public AdapterDriverBinding.Snapshot Current;
    public Action? BeforeMutation;
    public bool FailTakeover, FailRecovery;
    public bool UnhealthyTakeover, UnhealthyRecovery;
    public bool UnboundTakeover;
    public AdapterDriverBinding.Compatibility Compatibility = AdapterDriverBinding.Compatibility.Compatible;
    public FakeBindingBackend() { Current = Original; }
    public AdapterDriverBinding.Snapshot Read(string instance) => Current;
    public AdapterDriverBinding.Compatibility CheckWinUsbCompatibility(string instance) => Compatibility;
    public bool Bind(AdapterDriverBinding.Snapshot expected, string inf, Guid targetClass, string? description, ulong? version)
    {
        BeforeMutation?.Invoke();
        if (Current != expected) throw new Exception("Wrong expected driver");
        if (inf == "winusb.inf")
        {
            Current = Original with { Inf = inf, Class = targetClass, Service = "WinUSB" };
            if (UnhealthyTakeover) Current = Current with { Started = false, Problem = 31 };
            if (UnboundTakeover) Current = Current with { Inf = "", Description = "", Service = "", Version = 0, Started = false, Problem = 28 };
            if (FailTakeover) throw new IOException("Synthetic partial mutation");
        }
        else
        {
            if (description != Original.Description || version != Original.Version) throw new Exception("Recovery driver model mismatch");
            if (FailRecovery) throw new IOException("Synthetic recovery failure");
            Current = Original;
            if (UnhealthyRecovery) Current = Current with { Started = false, Problem = 31 };
        }
        return false;
    }
}

sealed class CaptureTestClock : TimeProvider
{
    long ticks;
    CaptureTimer? timer;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => ticks;

    public void Advance(int milliseconds)
    {
        ticks += milliseconds * TimeSpan.TicksPerMillisecond;
        timer?.FireIfDue(ticks);
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (period != Timeout.InfiniteTimeSpan)
            throw new NotSupportedException("The capture test clock accepts one-shot timers");
        timer = new CaptureTimer(ticks + dueTime.Ticks, callback, state);
        return timer;
    }

    sealed class CaptureTimer(long due, TimerCallback callback, object? state) : ITimer
    {
        bool active = true;
        public void FireIfDue(long now)
        {
            if (!active || now < due) return;
            active = false;
            callback(state);
        }
        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
        public void Dispose() => active = false;
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}

sealed class FailingCloseChannel : AirPodsBuddy.Beta.IChannel
{
    readonly System.Threading.Channels.Channel<byte[]> messages =
        System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
    public int CloseCount;
    public void End() => messages.Writer.TryWrite([]);
    public Task WriteAsync(byte[] packet, CancellationToken token) => Task.CompletedTask;
    public async Task<byte[]> ReadAsync(CancellationToken token) => await messages.Reader.ReadAsync(token);
    public ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref CloseCount);
        return ValueTask.FromException(new IOException("Injected close failure"));
    }
}

sealed class FakeIsoInputDevice : IUsbIsoInputDevice
{
    public Task<UsbCompletion> TransferAsync(UsbRequest request, CancellationToken cancellation) =>
        Task.FromResult(new UsbCompletion(-95, [], 0));

    public Task<UsbCompletion> TransferIsoInputAsync(UsbRequest request, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!request.IsoPackets.SequenceEqual(new UsbIsoPacket[] { new(0, 4), new(8, 4) }))
            throw new InvalidDataException("Fixture did not receive the requested block layout");
        return Task.FromResult(new UsbCompletion(0, [12, 34, 56], 3, [new(3, 0), new(0, -71)], 123));
    }
}

sealed class FakeDevice : IUsbTransferDevice
{
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public volatile bool Completed;
    public async Task<UsbCompletion> TransferAsync(UsbRequest request, CancellationToken token)
    {
        if (Completed) return new(0, [3, 4, 5], 3);
        Started.TrySetResult();
        await Task.Delay(Timeout.Infinite, token);
        throw new Exception("Unreachable");
    }
}
sealed class FragmentedStream(byte[] bytes) : MemoryStream(bytes)
{
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) =>
        base.ReadAsync(buffer[..Math.Min(buffer.Length, 1)], token);
}
