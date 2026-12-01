using System.Buffers.Binary;
using System.Text;

namespace AirPodsBuddy.Transport;

// USB audio input. The default is the USB-IF full-speed Audio 1.0 example.
// The source supplies little-endian mono PCM16 at 48 kHz. No implicit fallback
// source is opened by this device.
public sealed class UsbAudioMicrophone : IUsbIsoInputDevice, IDisposable
{
    public const int SampleRate = 48_000;
    public const int BytesPerFrame = SampleRate / 1000 * 2;
    const int CaptureEndpoint = 1;
    const int StreamingInterface = 1;
    const int ClockSource = 0x10;
    const int PipeStall = -32;
    const int NoData = -61;
    readonly object gate = new();
    readonly byte[] device;
    readonly byte[] configuration;
    readonly bool class2;
    readonly Func<Memory<byte>, CancellationToken, ValueTask<int>> readPcm;
    readonly PcmCaptureBuffer? pcmBuffer;
    readonly TimeProvider time;
    bool configured;
    bool streaming;
    bool disposed;
    int generation;
    TaskCompletionSource changed = ChangeSignal();
    long streamStarted;
    TimeSpan? captureDue;

    public UsbAudioMicrophone(ushort vendor, ushort product, PcmCaptureBuffer source, TimeProvider? time = null, bool class2 = false)
        : this(vendor, product, (source ?? throw new ArgumentNullException(nameof(source))).ReadAsync, time, class2)
    {
        pcmBuffer = source;
    }

    // The caller supplies its own authorized USB identifiers. No physical
    // adapter or earbud identifiers are copied to this virtual device.
    public UsbAudioMicrophone(ushort vendor, ushort product, Func<Memory<byte>, CancellationToken, ValueTask<int>> readPcm,
        TimeProvider? time = null, bool class2 = false)
    {
        if (vendor is 0 or ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(vendor));
        if (product == 0) throw new ArgumentOutOfRangeException(nameof(product));
        this.readPcm = readPcm ?? throw new ArgumentNullException(nameof(readPcm));
        this.time = time ?? TimeProvider.System;
        this.class2 = class2;
        device = class2 ? [18, 1, 0, 2, 0xef, 2, 1, 64, 0, 0, 0, 0, 0, 2, 0, 1, 0, 1]
            : [18, 1, 0, 2, 0, 0, 0, 64, 0, 0, 0, 0, 0, 1, 0, 1, 0, 1];
        BinaryPrimitives.WriteUInt16LittleEndian(device.AsSpan(8), vendor);
        BinaryPrimitives.WriteUInt16LittleEndian(device.AsSpan(10), product);
        configuration = class2 ? Class2Configuration() : [
            9, 0x02, 0, 0, 2, 1, 0, 0x80, 50,
            9, 0x04, 0, 0, 0, 1, 1, 0, 0,                  // AudioControl
            9, 0x24, 1, 0x00, 0x01, 30, 0, 1, StreamingInterface,
            12, 0x24, 2, 1, 0x01, 0x02, 0, 1, 0, 0, 0, 0, // Microphone input terminal
            9, 0x24, 3, 2, 0x01, 0x01, 0, 1, 0,           // USB streaming output terminal
            9, 0x04, StreamingInterface, 0, 0, 1, 2, 0, 0,
            9, 0x04, StreamingInterface, 1, 1, 1, 2, 0, 0,
            7, 0x24, 1, 2, 1, 1, 0,                        // Type I PCM
            11, 0x24, 2, 1, 1, 2, 16, 1, (byte)(SampleRate & 0xff), (byte)(SampleRate >> 8), 0,
            9, 0x05, 0x80 | CaptureEndpoint, 0x0d, BytesPerFrame, 0, 1, 0, 0,
            7, 0x25, 1, 0, 0, 0, 0
        ];
        BinaryPrimitives.WriteUInt16LittleEndian(configuration.AsSpan(2), (ushort)configuration.Length);
    }

    public (byte[] Device, byte[] Interfaces) DescribeExport() =>
        UsbIpRadioDescription.CreateMicrophone(device, configuration, highSpeed: class2);

    static byte[] Class2Configuration(bool otherSpeed = false) =>
    [
        9, otherSpeed ? (byte)7 : (byte)2, 0, 0, 2, 1, 0, 0x80, 50,
        8, 11, 0, 2, 1, 0, 0x20, 0,                   // Interface association
        9, 4, 0, 0, 0, 1, 1, 0x20, 0,
        9, 0x24, 1, 0, 2, 3, 46, 0, 0,                 // AudioControl, microphone category
        8, 0x24, 0x0a, ClockSource, 5, 5, 0, 0,         // Fixed SOF clock, read-only frequency and validity
        17, 0x24, 2, 1, 1, 2, 0, ClockSource, 1, 0, 0, 0, 0, 0, 0, 0, 0,
        12, 0x24, 3, 2, 1, 1, 0, 1, ClockSource, 0, 0, 0,
        9, 4, StreamingInterface, 0, 0, 1, 2, 0x20, 0,
        9, 4, StreamingInterface, 1, 1, 1, 2, 0x20, 0,
        16, 0x24, 1, 2, 0, 1, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, // Type I mono PCM
        6, 0x24, 2, 1, 2, 16,
        7, 5, 0x80 | CaptureEndpoint, 0x0d, BytesPerFrame, 0, otherSpeed ? (byte)1 : (byte)4,
        8, 0x25, 1, 0, 0, 0, 0, 0
    ];

    public (int Generation, bool Streaming) CaptureState
    {
        get
        {
            lock (gate)
            {
                if (disposed) throw new IOException("Virtual microphone was detached");
                return (generation, streaming);
            }
        }
    }

    public async Task WaitForCaptureChangeAsync(int previousGeneration, CancellationToken cancellation)
    {
        while (true)
        {
            Task pending;
            lock (gate)
            {
                if (disposed) throw new IOException("Virtual microphone was detached");
                if (generation != previousGeneration) return;
                pending = changed.Task;
            }
            await pending.WaitAsync(cancellation);
        }
    }

    public async Task RunCaptureStreamsAsync(Func<int, CancellationToken, Task> capture, CancellationToken cancellation)
    {
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            var state = CaptureState;
            using var active = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            Task changed = WaitForCaptureChangeAsync(state.Generation, active.Token);
            if (!state.Streaming || changed.IsCompleted)
            {
                await changed;
                continue;
            }
            Task capturing = capture(state.Generation, active.Token);
            Task first = await Task.WhenAny(changed, capturing);
            active.Cancel();
            try { await Task.WhenAll(capturing, changed); }
            catch (OperationCanceledException) when (first.IsCompletedSuccessfully) { }
            if (first == capturing) return;
        }
    }

    public bool TryWriteCapturePcm(int captureGeneration, ReadOnlySpan<byte> pcm)
    {
        lock (gate)
        {
            if (!streaming || generation != captureGeneration || pcmBuffer is null) return false;
            pcmBuffer.Write(pcm);
            return true;
        }
    }

    public void ClearCapturePcm(int captureGeneration)
    {
        lock (gate)
            if (generation == captureGeneration)
                pcmBuffer?.Clear();
    }

    public Task<UsbCompletion> TransferAsync(UsbRequest request, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        lock (gate)
            return Task.FromResult(Control(request));
    }

    UsbCompletion Control(UsbRequest request)
    {
        if (disposed || request.Endpoint != 0 || request.Packets > 0 || request.Setup.Length != 8)
            return new(PipeStall, [], 0);
        var setup = request.Setup.AsSpan();
        ushort value = BinaryPrimitives.ReadUInt16LittleEndian(setup[2..]);
        ushort index = BinaryPrimitives.ReadUInt16LittleEndian(setup[4..]);
        ushort length = BinaryPrimitives.ReadUInt16LittleEndian(setup[6..]);
        if (request.Input != ((setup[0] & 0x80) != 0) || length != request.Length)
            return new(PipeStall, [], 0);

        byte[]? response = (setup[0], setup[1]) switch
        {
            (0x80, 6) => Descriptor(value, index),
            (0xa1, 1 or 2) when class2 && index == ClockSource << 8 => ReadClock(setup[1], value),
            (0x80, 0) when value == 0 && index == 0 && length == 2 => [0, 0],
            (0x81, 0) when configured && value == 0 && index <= StreamingInterface && length == 2 => [0, 0],
            (0x82, 0) when streaming && value == 0 && index == (0x80 | CaptureEndpoint) && length == 2 => [0, 0],
            (0x00, 5) when !configured && value <= 127 && index == 0 && length == 0 => [],
            (0x80, 8) when value == 0 && index == 0 && length == 1 => [configured ? (byte)1 : (byte)0],
            (0x00, 9) when value <= 1 && index == 0 && length == 0 => SetConfiguration(value),
            (0x81, 10) when configured && value == 0 && index <= StreamingInterface && length == 1 =>
                [index == StreamingInterface && streaming ? (byte)1 : (byte)0],
            (0x01, 11) when configured && index == StreamingInterface && value <= 1 && length == 0 => SetStreaming(value == 1),
            (0x01, 11) when configured && index == 0 && value == 0 && length == 0 => [],
            _ => null
        };
        if (response is null) return new(PipeStall, [], 0);
        byte[] bounded = response[..Math.Min(length, response.Length)];
        return new(0, bounded, bounded.Length);
    }

    static byte[]? ReadClock(byte request, ushort selector) => (request, selector) switch
    {
        (1, 0x0100) => [(byte)(SampleRate & 0xff), (byte)(SampleRate >> 8), 0, 0],
        (1, 0x0200) => [1],
        (2, 0x0100) => [1, 0, (byte)(SampleRate & 0xff), (byte)(SampleRate >> 8), 0, 0,
            (byte)(SampleRate & 0xff), (byte)(SampleRate >> 8), 0, 0, 0, 0, 0, 0],
        _ => null
    };

    byte[]? Descriptor(ushort value, ushort index) => (value, index) switch
    {
        (0x0100, 0) => device,
        (0x0200, 0) => configuration,
        (0x0300, 0) => [4, 3, 0x09, 0x04],
        (0x0301, 0x0409) => StringDescriptor("AirPods Buddy Microphone"),
        (0x0600, 0) when class2 => [10, 6, 0, 2, 0xef, 2, 1, 64, 1, 0],
        (0x0700, 0) when class2 => OtherSpeedConfiguration(),
        _ => null
    };

    static byte[] OtherSpeedConfiguration()
    {
        var descriptor = Class2Configuration(otherSpeed: true);
        BinaryPrimitives.WriteUInt16LittleEndian(descriptor.AsSpan(2), (ushort)descriptor.Length);
        return descriptor;
    }

    static byte[] StringDescriptor(string value) =>
        new byte[] { (byte)(2 + value.Length * 2), 3 }.Concat(Encoding.Unicode.GetBytes(value)).ToArray();

    byte[] SetConfiguration(ushort value)
    {
        configured = value == 1;
        return SetStreaming(false);
    }

    byte[] SetStreaming(bool enabled)
    {
        streaming = enabled;
        generation++;
        streamStarted = time.GetTimestamp();
        captureDue = null;
        pcmBuffer?.Clear();
        var previous = changed;
        changed = ChangeSignal();
        previous.TrySetResult();
        return [];
    }

    public Func<CancellationToken, Task<UsbCompletion>> ReserveIsoInput(UsbRequest request)
    {
        lock (gate)
        {
            // An inactive or old-generation submission must never become
            // valid just because Windows starts a different capture later.
            int? lease = !disposed && streaming && request.Input &&
                request.Endpoint == CaptureEndpoint && request.IsoPackets.Count > 0 ? generation : null;
            return cancellation => TransferReservedIsoInputAsync(request, lease, cancellation);
        }
    }

    public Task<UsbCompletion> TransferIsoInputAsync(UsbRequest request, CancellationToken cancellation) =>
        ReserveIsoInput(request)(cancellation);

    async Task<UsbCompletion> TransferReservedIsoInputAsync(UsbRequest request, int? lease, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        TimeSpan wait;
        lock (gate)
        {
            if (!streaming || generation != lease)
                return new(PipeStall, [], 0);
            var now = time.GetElapsedTime(streamStarted);
            var previous = captureDue ?? now;
            // Preserve cadence across ordinary wake-up jitter. After a long
            // idle period start anew instead of draining old PCM in a burst.
            if (now - previous > TimeSpan.FromMilliseconds(2)) previous = now;
            captureDue = previous + TimeSpan.FromMilliseconds(request.IsoPackets.Count);
            wait = captureDue.Value - now;
        }
        if (wait > TimeSpan.Zero)
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Ceiling(wait.TotalMilliseconds)), time, cancellation);
        lock (gate)
            if (generation != lease) return new(PipeStall, [], 0);
        var pcm = new byte[request.IsoPackets.Count * BytesPerFrame];
        var results = new UsbIsoResult[request.IsoPackets.Count];
        int length = 0;
        for (int i = 0; i < results.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (request.IsoPackets[i].Length < BytesPerFrame)
            {
                results[i] = new(0, -90);
                continue;
            }
            var target = pcm.AsMemory(length, BytesPerFrame);
            ValueTask<int> reading;
            if (pcmBuffer is not null)
            {
                lock (gate)
                {
                    if (generation != lease) return new(PipeStall, [], 0);
                    reading = pcmBuffer.ReadCompleteAsync(target, cancellation);
                }
            }
            else
                reading = readPcm(target, cancellation);
            int bytesRead = await reading;
            lock (gate)
                if (generation != lease) return new(PipeStall, [], 0);
            if (bytesRead < 0 || bytesRead > BytesPerFrame || bytesRead % 2 != 0)
                throw new InvalidDataException("The audio source returned incomplete PCM samples");
            // Short input is not a valid 48 kHz USB audio frame. Never mark it
            // successful or count it as proof of decoded microphone delivery.
            if (bytesRead != BytesPerFrame) bytesRead = 0;
            results[i] = new(bytesRead, bytesRead == 0 ? NoData : 0);
            length += bytesRead;
        }
        lock (gate)
            return generation == lease ? new(0, pcm[..length], length, results) : new(PipeStall, [], 0);
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            SetStreaming(false);
        }
    }

    static TaskCompletionSource ChangeSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
