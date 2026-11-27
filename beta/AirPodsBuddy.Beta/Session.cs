using System.Threading.Channels;

namespace AirPodsBuddy.Beta;

public interface IChannel : IAsyncDisposable
{
    Task WriteAsync(byte[] packet, CancellationToken token);
    Task<byte[]> ReadAsync(CancellationToken token);
}

public readonly record struct NoiseState(bool ChannelOpen, NoiseMode? Mode, byte? AdaptiveLevel);

public sealed class Session : IAsyncDisposable
{
    readonly IChannel channel;
    readonly CancellationTokenSource lifetime = new();
    readonly SemaphoreSlim commands = new(1, 1);
    readonly object gate = new();
    Task? reader;
    TaskCompletionSource<Report>? pending;
    Type? pendingType;
    NoiseMode? observedMode;
    byte? observedAdaptiveLevel;
    Channel<IReadOnlyList<ReadOnlyMemory<byte>>>? microphone;
    bool microphoneAccepting;
    bool h2Enabled;
    int closed;
    public bool IsOpen => Volatile.Read(ref closed) == 0 && reader != null && !reader.IsCompleted;
    public event Action<Report>? Observed;
    public event Action<string>? Ended;
    public Session(IChannel channel) => this.channel = channel;

    public NoiseState ReadNoiseState()
    {
        lock (gate)
            return IsOpen ? new(true, observedMode, observedAdaptiveLevel) : default;
    }

    public async Task StartAsync(bool enableH2, TimeSpan timeout, CancellationToken cancellation = default)
    {
        if (reader != null || Volatile.Read(ref closed) != 0) throw new InvalidOperationException("Session already used");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellation);
        limit.CancelAfter(timeout);
        reader = ReceiveAsync();
        try
        {
            await channel.WriteAsync(Protocol.Handshake, limit.Token);
            if (enableH2) await channel.WriteAsync(Protocol.H2Features, limit.Token);
            await channel.WriteAsync(Protocol.Subscribe, limit.Token);
            lock (gate) h2Enabled = enableH2;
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
                        if (report is Noise noise)
                        {
                            observedMode = noise.Mode;
                            if (noise.Mode != NoiseMode.Adaptive) observedAdaptiveLevel = null;
                        }
                        if (report is AdaptiveNoise adaptive && observedMode == NoiseMode.Adaptive)
                            observedAdaptiveLevel = adaptive.Level;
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
            await channel.DisposeAsync();
            Ended?.Invoke(reason);
        }
    }

    public async Task<NoiseMode> ChangeNoiseAsync(NoiseMode mode, TimeSpan timeout, CancellationToken cancellation = default) =>
        (await ChangeAsync<Noise>(Protocol.SetNoise(mode), timeout, cancellation)).Mode;

    public async Task<byte> ChangeAdaptiveLevelAsync(int level, TimeSpan timeout, CancellationToken cancellation = default) =>
        (await ChangeAsync<AdaptiveNoise>(Protocol.SetAdaptiveLevel(level), timeout, cancellation, adaptiveOnly: true)).Level;

    public async Task CaptureMicrophoneAsync(Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> consume,
        TimeSpan firstPacketTimeout, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(consume);
        if (firstPacketTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(firstPacketTimeout));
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
                    await channel.WriteAsync(AapMicrophoneProtocol.Start, firstPacket.Token);
                    lock (gate) microphoneAccepting = true;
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
                frames = await capture.Reader.ReadAsync(active.Token);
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
        await commands.WaitAsync(limit.Token);
        bool operationStarted = false;
        try
        {
            if (!IsOpen) throw new IOException("Control channel is closed");
            if (adaptiveOnly)
            {
                lock (gate)
                    if (observedMode != NoiseMode.Adaptive)
                        throw new InvalidOperationException("Adaptive mode has not been observed");
            }
            limit.CancelAfter(timeout);
            operationStarted = true;
            await channel.WriteAsync(packet, limit.Token);
            // Conservative boundary: only observations AFTER completed write count.
            // No protocol transaction ID exists; this is state observation, not an attributed ACK.
            var wait = new TaskCompletionSource<Report>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (gate) { pending = wait; pendingType = typeof(T); }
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
        await channel.DisposeAsync();
        if (reader != null) await reader;
    }
}
