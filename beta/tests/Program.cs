using System.Threading.Channels;
using AirPodsBuddy.Beta;

int checks = 0;
void Check(bool value, string label) { if (!value) throw new Exception("FAIL " + label); checks++; }
byte[] Hex(string value) => Convert.FromHexString(value);
Check(Protocol.Handshake.SequenceEqual(Hex("00000400010002000000000000000000")), "handshake exact");
Check(Protocol.Subscribe.SequenceEqual(Hex("040004000F00FFFFFEFF")), "subscribe exact");
Check(Protocol.H2Features.SequenceEqual(Hex("040004004D00FF00000000000000")), "h2 opt-in exact");
foreach (var mode in Enum.GetValues<NoiseMode>())
{
    var bytes = Protocol.SetNoise(mode);
    Check(bytes.Length == 11 && bytes[7] == (byte)mode, "11-byte mode command " + mode);
    Check(Protocol.Decode(bytes).Single() == new Noise(mode), "mode readback " + mode);
    for (int cut = 0; cut < bytes.Length; cut++) Check(Protocol.Decode(bytes.AsSpan(0, cut)).Count == 0, "truncated mode");
}
try { Protocol.SetNoise((NoiseMode)255); Check(false, "invalid mode rejected"); }
catch (ArgumentOutOfRangeException) { Check(true, "invalid mode rejected"); }
for (byte primary = 0; primary < 3; primary++)
for (byte secondary = 0; secondary < 3; secondary++)
{
    byte[] packet = [4, 0, 4, 0, 6, 0, primary, secondary];
    Check(Protocol.Decode(packet).Single() == new Ears((EarState)primary, (EarState)secondary), "primary secondary mapping");
}
Check(Protocol.Decode(Hex("040004000600FF00")).Count == 0, "unknown ear is not in-ear");
Check(Protocol.Decode(Hex("0400040009000D05000000")).Count == 0, "unknown mode ignored");
Check(Protocol.Decode(Hex("0400040009000D03010000")).Count == 0, "invalid mode reserved bytes");
Check(Protocol.Decode(Hex("0400040009000E03000000")).Count == 0, "other property ignored");
foreach (int level in new[] { 0, 25, 50, 75, 100 })
{
    var packet = Protocol.SetAdaptiveLevel(level);
    Check(packet.Length == 11 && packet[6] == 0x2e && packet[7] == level, "adaptive level command");
    Check(Protocol.Decode(packet).Single() == new AdaptiveNoise((byte)level), "adaptive level report");
}
Check(Protocol.Decode(Hex("0400040009002E65000000")).Count == 0, "unknown adaptive level rejected");
Check(Protocol.Decode(Hex("0400040009002E32010000")).Count == 0, "adaptive reserved bytes rejected");
try { Protocol.SetAdaptiveLevel(-1); Check(false,"invalid adaptive low"); } catch (ArgumentOutOfRangeException) { Check(true,"invalid adaptive low"); }
try { Protocol.SetAdaptiveLevel(101); Check(false,"invalid adaptive high"); } catch (ArgumentOutOfRangeException) { Check(true,"invalid adaptive high"); }

Check(Protocol.Decode(Hex("040004001D000400040006000000")).Count == 0, "metadata never rescanned as ear report");
Check(Protocol.Decode(Hex("04000400060000010400040009000D02000000")).Count == 2, "coalesced known records");
var combined = Protocol.Decode(Hex("0400040004000102016402010400040006000000"));
Check(combined.SequenceEqual(new Report[] { new BatteryLevels(null, 100, null), new Ears(EarState.InEar, EarState.InEar) }),
    "bounded battery and following ear report both decode");
var allCells = Hex("04000400040003080100020104016301010201640201");
Check(Protocol.Decode(allCells).Single() == new BatteryLevels(99, 100, 0), "component IDs determine sides; zero is a valid connected level");
for (int cut = 0; cut < allCells.Length; cut++)
    Check(Protocol.Decode(allCells.AsSpan(0, cut)).Count == 0, "no partial battery record");
foreach (string entry in new[] { "08014F0401", "0801000001", "0801410F01", "0801650101" })
    Check(Protocol.Decode(Hex("04000400040001" + entry)).Single() == new BatteryLevels(null, null, null),
        "disconnected, unknown, or out-of-range component has no percentage");
foreach (string body in new[] { "00", "0204013102010401320201", "010801010202", "010802010201", "010101640201" })
    Check(Protocol.Decode(Hex("040004000400" + body)).Count == 0, "malformed or unattributed battery does not create an observation");
Check(Protocol.Decode(Hex("040004000400FF0400040006000000")).Count == 0, "invalid battery cannot spoof ears");
var random = new Random(21);
for (int i = 0; i < 3000; i++) { byte[] data = new byte[random.Next(0, 512)]; random.NextBytes(data); Check(Protocol.Decode(data).Count == 0, "random noise ignored"); }
Check(Models.Resolve(Models.Choices[0], "Alice AirPods Pro 3") == "AirPods Pro 3", "name inferred pro3");
Check(Models.Resolve(Models.Choices[0], "MagicAAP") == "其他 / 未知", "no fake automatic identity");
Check(Models.Resolve("AirPods Pro 2", "AirPods Pro 3") == "AirPods Pro 2", "manual override");
Check(!Models.SupportsNoise("其他 / 未知"), "unknown not granted controls");
Check(!Models.SupportsAdaptive("AirPods Pro") && Models.SupportsAdaptive("AirPods Pro 3"), "model capability gate");

var fake = new FakeChannel();
await using (var batterySession = new Session(fake))
{
    await batterySession.StartAsync(false, TimeSpan.FromSeconds(1));
    Check(batterySession.ReadBatteryState() == default, "subscription alone has no battery values");
    fake.Push(allCells);
    await Until(() => batterySession.ReadBatteryState().Levels is { Left: 99, Right: 100, Case: 0 });
    var first = batterySession.ReadBatteryState();
    Check(first.ReceivedAt.HasValue, "battery observation carries the actual receipt time");
    fake.Push(allCells[..^1]);
    fake.Push(Protocol.SetNoise(NoiseMode.Anc));
    await Until(() => batterySession.ReadNoiseState().Mode == NoiseMode.Anc);
    Check(batterySession.ReadBatteryState() == first, "truncated report cannot refresh a prior timestamp");
    fake.Push(Hex("04000400040002020126020108014F0401"));
    await Until(() => batterySession.ReadBatteryState().Levels == new BatteryLevels(null, 38, null));
    Check(batterySession.ReadBatteryState().ReceivedAt >= first.ReceivedAt, "missing left and disconnected case are cleared by next report");
    await batterySession.DisposeAsync();
    Check(batterySession.ReadBatteryState() == default, "closed session discards battery evidence");
}

fake = new FakeChannel();
await using (var earSession = new Session(fake))
{
    Check(earSession.ReadEarState() == default, "closed channel has no ear observation");
    await earSession.StartAsync(false, TimeSpan.FromSeconds(1));
    Check(earSession.ReadEarState() == new EarObservation(true, null, null), "open channel alone never proves wear state");
    fake.Push(Hex("0400040006000001"));
    await Until(() => earSession.ReadEarState().Latest is not null);
    var firstEar = earSession.ReadEarState();
    Check(firstEar.Latest == new Ears(EarState.InEar, EarState.Out) && firstEar.ReceivedAt.HasValue, "actual report records primary and secondary roles and time");
    fake.Push(Hex("0400040006000200"));
    await Until(() => earSession.ReadEarState().Latest == new Ears(EarState.InCase, EarState.InEar));
    var latestEar = earSession.ReadEarState();
    Check(latestEar.ReceivedAt >= firstEar.ReceivedAt, "new observation replaces the previous report and timestamp");
    fake.Push(Hex("0400040006000301"));
    // The valid noise report acts as a barrier behind the invalid ear report.
    fake.Push(Protocol.SetNoise(NoiseMode.Anc));
    await Until(() => earSession.ReadNoiseState().Mode == NoiseMode.Anc);
    Check(earSession.ReadEarState() == latestEar, "invalid ear state cannot overwrite or refresh the latest valid report");
    await earSession.DisposeAsync();
    Check(earSession.ReadEarState() == default, "closed channel suppresses previously observed wear state");
}

fake = new FakeChannel();
await using (var session = new Session(fake))
{
    int reports = 0;
    session.Observed += _ => Interlocked.Increment(ref reports);
    await session.StartAsync(false, TimeSpan.FromSeconds(1));
    Check(fake.Writes.Count == 2, "h2 disabled by default");
    Check(fake.Writes[0].SequenceEqual(Protocol.Handshake) && fake.Writes[1].SequenceEqual(Protocol.Subscribe), "initialization order");
    fake.Push(Protocol.SetNoise(NoiseMode.Anc));
    await Until(() => Volatile.Read(ref reports) > 0);
    // The prior matching report must NOT acknowledge this command.
    var request = session.ChangeNoiseAsync(NoiseMode.Anc, TimeSpan.FromSeconds(1));
    await Task.Delay(25);
    Check(!request.IsCompleted, "old readback rejected");
    fake.Push(Protocol.SetNoise(NoiseMode.Anc));
    Check(await request == NoiseMode.Anc, "fresh matching state returned");
    var mismatch = session.ChangeNoiseAsync(NoiseMode.Transparency, TimeSpan.FromSeconds(1));
    await Task.Delay(10); fake.Push(Protocol.SetNoise(NoiseMode.Anc));
    Check(await mismatch != NoiseMode.Transparency, "mismatch not success");
    await session.DisposeAsync();
    Check(!session.IsOpen && fake.Disposed, "disconnect disposes handle");
}

fake = new FakeChannel();
await using (var session = new Session(fake))
{
    await session.StartAsync(false, TimeSpan.FromSeconds(1));
    var first = session.ChangeNoiseAsync(NoiseMode.Anc, TimeSpan.FromSeconds(2));
    await Until(() => fake.Writes.Count == 3);
    try { await session.ChangeNoiseAsync(NoiseMode.Transparency, TimeSpan.FromMilliseconds(40)); Check(false, "queued command must respect its own total deadline"); }
    catch (OperationCanceledException) { Check(session.IsOpen && fake.Writes.Count == 3, "queued timeout does not send a second command or close the active session"); }
    fake.Push(Protocol.SetNoise(NoiseMode.Anc));
    Check(await first == NoiseMode.Anc, "active noise switch still receives its own readback after queued timeout");
}

fake = new FakeChannel();
await using (var session = new Session(fake))
{
    await session.StartAsync(true, TimeSpan.FromSeconds(1));
    Check(fake.Writes.Count == 3 && fake.Writes[1].SequenceEqual(Protocol.H2Features), "h2 explicit opt-in");
    try { await session.ChangeNoiseAsync(NoiseMode.Anc, TimeSpan.FromMilliseconds(35)); Check(false, "timeout"); }
    catch (OperationCanceledException) { Check(true, "timeout"); }
    Check(!session.IsOpen && fake.Disposed, "timeout closes channel");
    try { await session.ChangeNoiseAsync(NoiseMode.Anc, TimeSpan.FromSeconds(1)); Check(false, "no reuse after timeout"); }
    catch (OperationCanceledException) { Check(true, "no reuse after timeout"); }
}

fake = new FakeChannel { FailWrites = true };
await using (var session = new Session(fake))
{
    try { await session.StartAsync(false, TimeSpan.FromSeconds(1)); Check(false, "handshake failure"); }
    catch (IOException) { Check(true, "handshake failure"); }
    Check(fake.Disposed && !session.IsOpen, "failed startup cleans handle");
}

fake = new FakeChannel();
await using (var session = new Session(fake))
{
    await session.StartAsync(false, TimeSpan.FromSeconds(1));
    var request = session.ChangeNoiseAsync(NoiseMode.Anc, TimeSpan.FromSeconds(1));
    var queued = session.ChangeNoiseAsync(NoiseMode.Transparency, TimeSpan.FromSeconds(1));
    await Task.Delay(15);
    Check(fake.Writes.Count == 3, "command serialization");
    await session.DisposeAsync();
    try { await request; Check(false, "cancel request"); } catch (OperationCanceledException) { Check(true, "cancel request"); }
    try { await queued; Check(false, "cancel queue"); } catch (OperationCanceledException) { Check(true, "cancel queue"); }
    Check(fake.Disposed, "cancel queue cleans handle");
}

fake = new FakeChannel();
await using (var session = new Session(fake))
{
    await session.StartAsync(false, TimeSpan.FromSeconds(1));
    fake.Push([]);
    await Until(() => !session.IsOpen);
    Check(fake.Disposed, "unsolicited EOF cleans handle");
}

// A failed device close still has to complete the session lifecycle and
// notify the owner. The original cleanup exception remains observable.
fake = new FakeChannel { FailDispose = true };
{
    var session = new Session(fake);
    var ended = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
    session.Ended += reason => ended.TrySetResult(reason);
    await session.StartAsync(false, TimeSpan.FromSeconds(1));
    fake.Push([]);
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
    string reason = await ended.Task.WaitAsync(timeout.Token);
    Check(!session.IsOpen && session.ReadObservation() == default && reason.Contains("IOException"),
        "device_close_failure_still_notifies_owner_and_clears_observations");
    try { await session.DisposeAsync(); Check(false, "close_failure_remains_visible_to_disposer"); }
    catch (IOException) { Check(true, "close_failure_remains_visible_to_disposer"); }
    Check(fake.DisposeCount == 1, "failed_device_close_is_not_repeated");
}

{
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    fake = new FakeChannel { DisposeBarrier = release.Task };
    var session = new Session(fake);
    int ended = 0;
    session.Ended += _ => Interlocked.Increment(ref ended);
    await session.StartAsync(false, TimeSpan.FromSeconds(1));
    var first = session.DisposeAsync().AsTask();
    var second = session.DisposeAsync().AsTask();
    await Until(() => Volatile.Read(ref fake.DisposeCount) == 1);
    Check(!first.IsCompleted && !second.IsCompleted && ended == 0 && !session.IsOpen,
        "owner_waits_for_the_real_close_completion");
    release.SetResult();
    await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(1));
    Check(fake.DisposeCount == 1 && ended == 1 && !session.IsOpen,
        "simultaneous_disposers_share_one_close_and_one_end_notification");
}

fake = new FakeChannel();
await using (var session = new Session(fake))
{
    await session.StartAsync(true, TimeSpan.FromSeconds(1));
    Check(session.ReadNoiseState() == new NoiseState(true, null, null), "open channel does not imply an initial noise state");
    try { await session.ChangeAdaptiveLevelAsync(50, TimeSpan.FromSeconds(1)); Check(false, "adaptive requires observed mode"); }
    catch (InvalidOperationException) { Check(session.IsOpen && fake.Writes.Count == 3, "adaptive requires observed mode; no write"); }
    int seen = 0;
    session.Observed += _ => Interlocked.Increment(ref seen);
    fake.Push(Protocol.SetNoise(NoiseMode.Adaptive)); fake.Push(Protocol.SetAdaptiveLevel(50));
    await Until(() => Volatile.Read(ref seen) >= 2);
    Check(session.ReadNoiseState() == new NoiseState(true, NoiseMode.Adaptive, 50),
        "status reads the subscribed adaptive report");
    session.ReadNoiseState(out var modeAt, out var levelAt);
    Check(modeAt.HasValue && levelAt.HasValue, "observations retain reception time for delayed UI work");
    var request = session.ChangeAdaptiveLevelAsync(50, TimeSpan.FromSeconds(1));
    await Task.Delay(25);
    Check(!request.IsCompleted, "old adaptive readback rejected");
    fake.Push(Protocol.SetNoise(NoiseMode.Adaptive));
    await Task.Delay(15);
    Check(!request.IsCompleted, "noise report cannot satisfy adaptive request");
    fake.Push(Protocol.SetAdaptiveLevel(50));
    Check(await request == 50, "fresh adaptive readback matches");
    var mismatch = session.ChangeAdaptiveLevelAsync(75, TimeSpan.FromSeconds(1));
    await Task.Delay(15); fake.Push(Protocol.SetAdaptiveLevel(25));
    Check(await mismatch == 25, "adaptive mismatch returned as evidence");
    int reportsBeforeModeChange = Volatile.Read(ref seen);
    fake.Push(Protocol.SetNoise(NoiseMode.Anc));
    fake.Push(Protocol.SetAdaptiveLevel(80));
    await Until(() => Volatile.Read(ref seen) >= reportsBeforeModeChange + 2);
    Check(session.ReadNoiseState() == new NoiseState(true, NoiseMode.Anc, null),
        "leaving adaptive clears the level and later level reports cannot populate it");
    session.ReadNoiseState(out var ancAt, out levelAt);
    Check(ancAt.HasValue && levelAt is null, "late strength cannot refresh its display time after leaving adaptive");
    fake.Push(Protocol.SetNoise(NoiseMode.Adaptive));
    await Until(() => session.ReadNoiseState().Mode == NoiseMode.Adaptive);
    Check(session.ReadNoiseState().AdaptiveLevel is null,
        "returning to adaptive waits for a new level report");
    try { await session.ChangeAdaptiveLevelAsync(75, TimeSpan.FromMilliseconds(50)); Check(false, "adaptive timeout"); }
    catch (OperationCanceledException) { Check(!session.IsOpen && fake.Disposed, "adaptive timeout closes session"); }
    Check(session.ReadNoiseState() == default, "closed session suppresses old readback");
}

foreach (bool holdWrite in new[] { false, true })
{
    fake = new FakeChannel();
    await using var session = new Session(fake);
    await session.StartAsync(true, TimeSpan.FromSeconds(1));
    fake.Push(Protocol.SetNoise(NoiseMode.Adaptive));
    await Until(() => session.ReadNoiseState().Mode == NoiseMode.Adaptive);
    var write = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    if (holdWrite) fake.WriteBarrier = write.Task;
    var request = session.ChangeAdaptiveLevelAsync(48, TimeSpan.FromSeconds(2));
    fake.Push([.. Protocol.SetNoise(NoiseMode.Anc), .. Protocol.SetNoise(NoiseMode.Adaptive), .. Protocol.SetAdaptiveLevel(48)]);
    if (holdWrite) await Until(() => session.ReadNoiseState().AdaptiveLevel == 48);
    write.SetResult();
    try { await request; Check(false, "a later Adaptive period must never confirm an earlier write"); }
    catch (IOException) { Check(!session.IsOpen, "an interrupted Adaptive period ends the ambiguous command session"); }
}

byte[] micPacket = [.. Hex("0400040058000100"), .. new byte[14],
    1, 0, 0, 0, 2, 0xaa, 0xbb, 2, 0, 0, 0, 1, 0xcc];
var micFrames = AapMicrophoneProtocol.DecodeAccessUnits(micPacket);
Check(micFrames.Count == 2 && micFrames[0].Span.SequenceEqual(Hex("AABB")) &&
    micFrames[1].Span.SequenceEqual(Hex("CC")), "microphone extracts ordered access units");
Check(AapMicrophoneProtocol.DecodeAccessUnits(micPacket[..^1]).Count == 0 &&
    AapMicrophoneProtocol.DecodeAccessUnits(AapMicrophoneProtocol.Stop).Count == 0,
    "an invalid audio tail or non-audio subtype contributes no partial frame");

fake = new FakeChannel();
await using (var session = new Session(fake))
{
    await session.StartAsync(false, TimeSpan.FromSeconds(1));
    try
    {
        await session.CaptureMicrophoneAsync((_, _) => ValueTask.CompletedTask, TimeSpan.FromSeconds(1), default);
        Check(false, "unapproved capture started");
    }
    catch (InvalidOperationException)
    {
        Check(fake.Writes.Count == 2, "ordinary AAP sessions never start the microphone");
    }
}
fake = new FakeChannel();
await using (var session = new Session(fake))
{
    await session.StartAsync(true, TimeSpan.FromSeconds(1));
    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(2));
    int consumed = 0;
    var capture = session.CaptureMicrophoneAsync((_, _) =>
    {
        Interlocked.Increment(ref consumed);
        return ValueTask.CompletedTask;
    }, TimeSpan.FromSeconds(1), stop.Token);
    Check(fake.Writes.Last().SequenceEqual(AapMicrophoneProtocol.Start), "only explicit capture sends microphone START");
    fake.Push(micPacket[..^1]);
    fake.Push(micPacket);
    var noise = session.ChangeNoiseAsync(NoiseMode.Transparency, TimeSpan.FromSeconds(1));
    fake.Push(Protocol.SetNoise(NoiseMode.Transparency));
    Check(await noise == NoiseMode.Transparency, "noise commands and audio share one connection");
    await Until(() => Volatile.Read(ref consumed) == 2);
    stop.Cancel();
    try { await capture; }
    catch (OperationCanceledException) { }
    Check(fake.Writes.Last().SequenceEqual(AapMicrophoneProtocol.Stop) && session.IsOpen,
        "capture cancellation sends STOP but keeps the control connection");
    try { await session.CaptureMicrophoneAsync((_, _) => ValueTask.CompletedTask, TimeSpan.FromMilliseconds(30), default); }
    catch (OperationCanceledException)
    {
        Check(fake.Writes.Last().SequenceEqual(AapMicrophoneProtocol.Stop) && session.IsOpen,
            "first audio timeout also sends STOP");
    }
}

foreach (bool completeStart in new[] { true, false })
{
    fake = new FakeChannel();
    await using var session = new Session(fake);
    await session.StartAsync(true, TimeSpan.FromSeconds(1));
    var startWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    fake.WriteBarrier = startWrite.Task;
    int consumed = 0;
    var capture = session.CaptureMicrophoneAsync((_, _) =>
    {
        Interlocked.Increment(ref consumed);
        return ValueTask.CompletedTask;
    }, TimeSpan.FromSeconds(2), default, idlePacketTimeout: TimeSpan.FromMilliseconds(120));
    fake.Push(micPacket);
    fake.Push(Protocol.SetNoise(NoiseMode.Anc));
    await Until(() => session.ReadNoiseState().Mode == NoiseMode.Anc);
    Check(Volatile.Read(ref consumed) == 0, "audio cannot be consumed until START has completed");
    fake.WriteBarrier = null;
    if (completeStart)
    {
        startWrite.SetResult();
        await Until(() => Volatile.Read(ref consumed) == 2);
        Check(true, "audio that arrived during START is retained after successful write");
        try { await capture; Check(false, "midstream silence must not hang capture"); }
        catch (TimeoutException)
        {
            Check(fake.Writes.Last().SequenceEqual(AapMicrophoneProtocol.Stop) && session.IsOpen,
                "midstream packet timeout stops microphone and preserves control session");
        }
    }
    else
    {
        startWrite.SetException(new IOException("Simulated START write failed"));
        try { await capture; Check(false, "failed START"); }
        catch (IOException)
        {
            Check(Volatile.Read(ref consumed) == 0 && fake.Writes.Last().SequenceEqual(AapMicrophoneProtocol.Stop),
                "failed START discards buffered audio and attempts STOP");
        }
    }
}

fake = new FakeChannel();
await using (var session = new Session(fake))
{
    await session.StartAsync(true, TimeSpan.FromSeconds(1));
    var modeChange = session.ChangeNoiseAsync(NoiseMode.Transparency, TimeSpan.FromSeconds(2));
    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3));
    var consumed = new TaskCompletionSource<byte>(TaskCreationOptions.RunContinuationsAsynchronously);
    var capture = session.CaptureMicrophoneAsync((frame, _) =>
    {
        consumed.TrySetResult(frame.Span[0]);
        return ValueTask.CompletedTask;
    }, TimeSpan.FromSeconds(2), stop.Token);
    fake.Push(micPacket);
    fake.Push(Protocol.SetNoise(NoiseMode.Transparency));
    await modeChange;
    await Until(() => fake.Writes.Last().SequenceEqual(AapMicrophoneProtocol.Start));
    Check(!consumed.Task.IsCompleted, "audio received before the queued START is ignored");
    byte[] next = micPacket.ToArray();
    next[27] = 0x42;
    fake.Push(next);
    Check(await consumed.Task.WaitAsync(stop.Token) == 0x42, "only the current START window supplies audio");
    stop.Cancel();
    try { await capture; } catch (OperationCanceledException) { }
}


// The local handshake/subscription sequence is not yet an active control session.
fake = new FakeChannel();
await using (var session = new Session(fake))
{
    var handshake = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    fake.WriteBarrier = handshake.Task;
    var startup = session.StartAsync(true, TimeSpan.FromSeconds(2));
    try
    {
        Check(!session.IsOpen && !session.ReadObservation().ChannelOpen,
            "pending startup cannot advertise control availability");
        var initialReport = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Observed += _ => initialReport.TrySetResult();
        fake.Push(Protocol.SetNoise(NoiseMode.Adaptive));
        await initialReport.Task.WaitAsync(TimeSpan.FromSeconds(1));
        Check(session.ReadNoiseState() == default && session.ReadEarState() == default,
            "early observations are not published as an open session");
        try
        {
            await session.ChangeNoiseAsync(NoiseMode.Transparency, TimeSpan.FromSeconds(1));
            Check(false, "startup accepts a control command");
        }
        catch (IOException)
        {
            Check(fake.Writes.Count == 1 && !fake.Disposed, "premature command never writes or kills startup");
        }
        try
        {
            await session.StartAsync(false, TimeSpan.FromSeconds(1));
            Check(false, "duplicate startup allowed");
        }
        catch (InvalidOperationException)
        {
            Check(fake.Writes.Count == 1, "duplicate startup never sends another handshake");
        }
    }
    finally
    {
        fake.WriteBarrier = null;
        handshake.TrySetResult();
        await startup;
    }
    Check(session.IsOpen && session.ReadNoiseState().Mode == NoiseMode.Adaptive &&
        fake.Writes.Select(x => Convert.ToHexString(x)).SequenceEqual(new[] { Protocol.Handshake, Protocol.H2Features, Protocol.Subscribe }.Select(x => Convert.ToHexString(x))), "startup retains genuine initial reports and opens after subscription");
}

Console.WriteLine($"BETA_PASS assertions={checks} hardware=false");

static async Task Until(Func<bool> predicate)
{
    using var timeout = new CancellationTokenSource(2000);
    while (!predicate()) await Task.Delay(5, timeout.Token);
}

sealed class FakeChannel : IChannel
{
    readonly Channel<byte[]> incoming = Channel.CreateUnbounded<byte[]>();
    public readonly List<byte[]> Writes = new();
    public bool Disposed;
    public bool FailWrites;
    public bool FailDispose;
    public int DisposeCount;
    public Task? WriteBarrier;
    public Task? DisposeBarrier;
    public void Push(byte[] packet) => incoming.Writer.TryWrite(packet);
    public Task WriteAsync(byte[] packet, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (FailWrites) throw new IOException("Injected write failure");
        lock (Writes) Writes.Add(packet.ToArray());
        return WriteBarrier?.WaitAsync(token) ?? Task.CompletedTask;
    }
    public async Task<byte[]> ReadAsync(CancellationToken token) => await incoming.Reader.ReadAsync(token);
    public async ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref DisposeCount);
        if (DisposeBarrier is not null) await DisposeBarrier;
        Disposed = true;
        if (FailDispose) throw new IOException("Injected close failure");
    }
}
