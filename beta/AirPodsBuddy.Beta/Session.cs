using System.Threading.Channels;

namespace AirPodsBuddy.Beta;

public interface IChannel : IAsyncDisposable
{
    Task WriteAsync(byte[] packet, CancellationToken token);
    Task<byte[]> ReadAsync(CancellationToken token);
}

public readonly record struct NoiseState(bool ChannelOpen, NoiseMode? Mode, byte? AdaptiveLevel);
// The peer reports primary/secondary roles only; these are not physical left/right.
public readonly record struct EarObservation(bool ChannelOpen, Ears? Latest, DateTimeOffset? ReceivedAt);
public readonly record struct SessionObservation(bool ChannelOpen, NoiseMode? Mode, byte? AdaptiveLevel,
    BatteryLevels? Battery, DateTimeOffset? BatteryReceivedAt, Ears? Ears, DateTimeOffset? EarsReceivedAt);

public sealed class Session : IAsyncDisposable
{
    readonly IChannel channel;
    readonly Lazy<Task> channelClose;
    readonly CancellationTokenSource lifetime = new();
    readonly SemaphoreSlim commands = new(1, 1);
    readonly object gate = new();
    Task? reader;
    TaskCompletionSource<Report>? pending;
    Type? pendingType;
    NoiseMode? observedMode;
    long adaptivePeriod;
    byte? observedAdaptiveLevel;
    DateTimeOffset? modeReceivedAt, levelReceivedAt;
    BatteryLevels? batteryLevels;
    DateTimeOffset? batteryReceivedAt;
    Ears? observedEars;
    DateTimeOffset? earsReceivedAt;
    Channel<IReadOnlyList<ReadOnlyMemory<byte>>>? microphone;
    bool microphoneAccepting;
    bool h2Enabled;
    int started, ready, closed;
    // Reports can arrive during startup, but local control is not available
    // until handshake, optional H2 features and subscription have completed.
    public bool IsOpen => Volatile.Read(ref ready) != 0 &&
        Volatile.Read(ref closed) == 0 && reader != null && !reader.IsCompleted;
    public event Action<Report>? Observed;
    public event Action<string>? Ended;
    public Session(IChannel channel)
    {
        this.channel = channel ?? throw new ArgumentNullException(nameof(channel));
        // The reader, command timeout, and owner can all end the session.
        // Share the exact same close completion (including any exception).
        channelClose = new Lazy<Task>(async () => await this.channel.DisposeAsync(),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public NoiseState ReadNoiseState() => ReadNoiseState(out _, out _);

    public NoiseState ReadNoiseState(out DateTimeOffset? modeTime, out DateTimeOffset? levelTime)
    {
        lock (gate)
        {
            bool open = IsOpen;
            modeTime = open ? modeReceivedAt : null;
            levelTime = open ? levelReceivedAt : null;
            return open ? new(true, observedMode, observedAdaptiveLevel) : default;
        }
    }

    public (BatteryLevels? Levels, DateTimeOffset? ReceivedAt) ReadBatteryState()
    {
        lock (gate)
            return IsOpen ? (batteryLevels, batteryReceivedAt) : default;
    }

    public EarObservation ReadEarState()
    {
        lock (gate)
            return IsOpen ? new(true, observedEars, earsReceivedAt) : default;
    }

    public SessionObservation ReadObservation()
    {
        lock (gate)
            return IsOpen ? new(true, observedMode, observedAdaptiveLevel, batteryLevels,
                batteryReceivedAt, observedEars, earsReceivedAt) : default;
    }

    public async Task StartAsync(bool enableH2, TimeSpan timeout, CancellationToken cancellation = default)
    {
        if (Interlocked.CompareExchange(ref started, 1, 0) != 0 || Volatile.Read(ref closed) != 0)
            throw new InvalidOperationException("Session already used");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellation);
        limit.CancelAfter(timeout);
        reader = ReceiveAsync();
        try
        {
            limit.Token.ThrowIfCancellationRequested();
            await channel.WriteAsync(Protocol.Handshake, limit.Token);
            if (enableH2) await channel.WriteAsync(Protocol.H2Features, limit.Token);
            await channel.WriteAsync(Protocol.Subscribe, limit.Token);
            limit.Token.ThrowIfCancellationRequested();
            lock (gate)
            {
                if (Volatile.Read(ref closed) != 0 || reader.IsCompleted)
                    throw new IOException("Control channel closed during startup");
                h2Enabled = enableH2;
                Volatile.Write(ref ready, 1);
            }
        }
        catch { await DisposeAsync(); throw; }
    }

    async Task ReceiveAsync()
    {
        string reason = "控制通道已关闭";
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                var packet = await channel.ReadAsync(lifetime.Token);
                if (packet.Length == 0) throw new IOException("End of control channel");
                if (AapMicrophoneProtocol.IsAudio(packet))
                {
                    Channel<IReadOnlyList<ReadOnlyMemory<byte>>>? capture;
                    lock (gate) capture = microphoneAccepting ? microphone : null;
                    if (capture is not null)
                    {
                        var frames = AapMicrophoneProtocol.DecodeAccessUnits(packet);
                        if (frames.Count > 0 && !capture.Writer.TryWrite(frames))
                            capture.Writer.TryComplete(new IOException("The microphone decoder did not keep up"));
                    }
                    continue;
                }
                foreach (var report in Protocol.Decode(packet))
                {
                    lock (gate)
                    {
                        if (report is BatteryLevels levels)
                        {
                            batteryLevels = levels;
                            batteryReceivedAt = DateTimeOffset.UtcNow;
                        }
                        if (report is Ears ears)
                        {
                            observedEars = ears;
                            earsReceivedAt = DateTimeOffset.UtcNow;
                        }
                        if (report is Noise noise)
                        {
                            if (observedMode == NoiseMode.Adaptive && noise.Mode != NoiseMode.Adaptive)
                            {
                                adaptivePeriod++;
                                if (pendingType == typeof(AdaptiveNoise))
                                    pending?.TrySetException(new IOException("Adaptive mode ended before level readback"));
                            }
                            observedMode = noise.Mode;
                            modeReceivedAt = DateTimeOffset.UtcNow;
                            if (noise.Mode != NoiseMode.Adaptive)
                            {
                                observedAdaptiveLevel = null;
                                levelReceivedAt = null;
                            }
                        }
                        if (report is AdaptiveNoise adaptive && observedMode == NoiseMode.Adaptive)
                        {
                            observedAdaptiveLevel = adaptive.Level;
                            levelReceivedAt = DateTimeOffset.UtcNow;
                        }
                        if (pendingType?.IsInstanceOfType(report) == true &&
                            (report is not AdaptiveNoise || observedMode == NoiseMode.Adaptive))
                            pending?.TrySetResult(report);
                    }
                    Observed?.Invoke(report);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { reason = $"控制通道中断（{e.GetType().Name}，0x{e.HResult:X8}）"; }
        finally
        {
            Interlocked.Exchange(ref closed, 1);
            lifetime.Cancel();
            lock (gate) pending?.TrySetCanceled();
            // Close the device even on unsolicited EOF/failure, not only when the UI disconnects.
            try { await channelClose.Value; }
            catch (Exception error)
            {
                // A failed close must still wake the pipe/UI owner, but is
                // not evidence of successful cleanup or restored hardware.
                reason += $"; 关闭结果未确认（{error.GetType().Name}，0x{error.HResult:X8}）";
            }
            Ended?.Invoke(reason);
        }
    }

    public async Task<NoiseMode> ChangeNoiseAsync(NoiseMode mode, TimeSpan timeout, CancellationToken cancellation = default) =>
        (await ChangeAsync<Noise>(Protocol.SetNoise(mode), timeout, cancellation)).Mode;

    public async Task<byte> ChangeAdaptiveLevelAsync(int level, TimeSpan timeout, CancellationToken cancellation = default) =>
        (await ChangeAsync<AdaptiveNoise>(Protocol.SetAdaptiveLevel(level), timeout, cancellation, adaptiveOnly: true)).Level;

    public async Task CaptureMicrophoneAsync(Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> consume,
        TimeSpan firstPacketTimeout, CancellationToken cancellation, TimeSpan? idlePacketTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(consume);
        if (firstPacketTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(firstPacketTimeout));
        if (idlePacketTimeout is { } idle && idle <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(idlePacketTimeout));
        using var active = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellation);
        var capture = Channel.CreateBounded<IReadOnlyList<ReadOnlyMemory<byte>>>(8);
        lock (gate)
        {
            if (!h2Enabled || !IsOpen || microphone is not null)
                throw new InvalidOperationException("Microphone capture requires one active H2 session");
            microphone = capture;
        }

        bool startAttempted = false;
        try
        {
            IReadOnlyList<ReadOnlyMemory<byte>> frames;
            using (var firstPacket = CancellationTokenSource.CreateLinkedTokenSource(active.Token))
            {
                firstPacket.CancelAfter(firstPacketTimeout);
                await commands.WaitAsync(firstPacket.Token);
                try
                {
                    startAttempted = true;
                    // The peer can start sending audio while the local write is
                    // still completing. Hold it in this capture's bounded queue,
                    // and only pass it to the consumer after a successful START.
                    lock (gate) microphoneAccepting = true;
                    await channel.WriteAsync(AapMicrophoneProtocol.Start, firstPacket.Token);
                }
                finally { commands.Release(); }
                frames = await capture.Reader.ReadAsync(firstPacket.Token);
            }
            while (true)
            {
                foreach (var frame in frames)
                {
                    active.Token.ThrowIfCancellationRequested();
                    await consume(frame, active.Token);
                }
                if (idlePacketTimeout is { } gap)
                {
                    using var packet = CancellationTokenSource.CreateLinkedTokenSource(active.Token);
                    packet.CancelAfter(gap);
                    try { frames = await capture.Reader.ReadAsync(packet.Token); }
                    catch (OperationCanceledException) when (!active.IsCancellationRequested)
                    { throw new TimeoutException("No further valid microphone packets arrived"); }
                }
                else frames = await capture.Reader.ReadAsync(active.Token);
            }
        }
        finally
        {
            lock (gate) microphoneAccepting = false;
            capture.Writer.TryComplete();
            try
            {
                if (startAttempted && IsOpen)
                {
                    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await commands.WaitAsync(stop.Token);
                    try { await channel.WriteAsync(AapMicrophoneProtocol.Stop, stop.Token); }
                    finally { commands.Release(); }
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // A channel close is the fallback when STOP has no reliable delivery.
                await DisposeAsync();
            }
            finally
            {
                lock (gate) microphone = null;
            }
        }
    }

    async Task<T> ChangeAsync<T>(byte[] packet, TimeSpan timeout, CancellationToken cancellation, bool adaptiveOnly = false) where T : Report
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellation);
        // The caller's deadline covers queueing as well as sending and readback.
        limit.CancelAfter(timeout);
        await commands.WaitAsync(limit.Token);
        bool operationStarted = false;
        try
        {
            if (!IsOpen) throw new IOException("Control channel is closed");
            long periodAtWrite = 0;
            if (adaptiveOnly)
            {
                lock (gate)
                {
                    if (observedMode != NoiseMode.Adaptive)
                        throw new InvalidOperationException("Adaptive mode has not been observed");
                    periodAtWrite = adaptivePeriod;
                }
            }
            operationStarted = true;
            await channel.WriteAsync(packet, limit.Token);
            // Conservative boundary: only observations AFTER completed write count.
            // No protocol transaction ID exists; this is state observation, not an attributed ACK.
            var wait = new TaskCompletionSource<Report>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (gate)
            {
                if (adaptiveOnly && adaptivePeriod != periodAtWrite)
                    throw new IOException("Adaptive mode ended during the level write");
                pending = wait;
                pendingType = typeof(T);
            }
            try { return (T)await wait.Task.WaitAsync(limit.Token); }
            finally { lock (gate) { pending = null; pendingType = null; } }
        }
        catch
        {
            // Never reuse a timed-out session for a new command (late replies would be ambiguous).
            if (operationStarted) await DisposeAsync();
            throw;
        }
        finally { commands.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        Interlocked.Exchange(ref closed, 1);
        lifetime.Cancel();
        lock (gate) pending?.TrySetCanceled();
        try { await channelClose.Value; }
        finally
        {
            // Notify the owner and finish the reader even when close failed.
            // The caller still receives the shared close failure.
            if (reader != null) await reader;
        }
    }
}
