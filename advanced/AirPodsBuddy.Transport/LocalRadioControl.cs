using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using AirPodsBuddy.Beta;
using Microsoft.Win32.SafeHandles;

namespace AirPodsBuddy.Transport;

public static class LocalRadioControl
{
    public enum EndState { NoChange, Restored, RecoveryRequired, RecoveryUnconfirmed }
    const int MaximumCommandLength = 24;
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientPid);

    [SupportedOSPlatform("windows")]
    public static NamedPipeServerStream CreatePipe(string nonce)
    {
        if (nonce.Length != 32 || !Guid.TryParseExact(nonce, "N", out var id) || id == Guid.Empty)
            throw new ArgumentException("Expected a nonempty random pipe identifier");
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("The pipe owner has no user identity");
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create("AirPodsBuddy-Radio-" + id.ToString("N"),
            PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance,
            512, 4096, security);
    }

    public static async Task ServeAsync(NamedPipeServerStream pipe, Session session, CancellationToken cancellation)
    {
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnEnded(string _) => ended.TrySetResult();
        session.Ended += OnEnded;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        try
        {
            if (!session.IsOpen) return;
            var serving = ServeConnectedAsync(pipe, session, stop.Token);
            if (await Task.WhenAny(serving, ended.Task) != serving) stop.Cancel();
            await serving;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (IOException) when (!pipe.IsConnected) { }
        finally { session.Ended -= OnEnded; }
    }

    public static async Task ServeDuringMicrophoneAsync(NamedPipeServerStream pipe, Session session,
        Func<CancellationToken, Task> capture, CancellationToken cancellation)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        Task capturing = capture(stop.Token);
        Task control = ServeAsync(pipe, session, stop.Token);
        Task first = await Task.WhenAny(capturing, control);
        stop.Cancel();
        try { await Task.WhenAll(capturing, control); }
        catch (OperationCanceledException) when (first.IsCompletedSuccessfully || cancellation.IsCancellationRequested) { }
    }

    [SupportedOSPlatform("windows")]
    public static async Task AuthenticateDesktopAsync(NamedPipeServerStream pipe, uint ownerPid,
        CancellationToken cancellation)
    {
        await pipe.WaitForConnectionAsync(cancellation);
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint actualPid) || actualPid != ownerPid)
            throw new UnauthorizedAccessException("The radio pipe client is not the desktop owner");
    }

    [SupportedOSPlatform("windows")]
    public static async Task<string> ReadDesktopSelectionAsync(NamedPipeServerStream pipe, uint ownerPid,
        CancellationToken cancellation)
    {
        await AuthenticateDesktopAsync(pipe, ownerPid, cancellation);
        await WriteLineAsync(pipe, "{\"operation\":\"radio-session\",\"state\":\"select-target\"}", cancellation);
        // Fixed-size frame. EOF, a short frame, or any extra token can't be
        // interpreted as the first selection or reach the takeover code.
        const string prefix = "select ";
        byte[] frame = new byte[prefix.Length + 12 + 1];
        await pipe.ReadExactlyAsync(frame, cancellation);
        string line = Encoding.ASCII.GetString(frame);
        if (!line.StartsWith(prefix, StringComparison.Ordinal) || line[^1] != '\n')
            throw new InvalidDataException("Expected one selected Bluetooth device");
        string address = line[prefix.Length..^1];
        PairedUsbRadio.ValidateAddress(address);
        return address;
    }

    public static Task ReportDesktopStartupFailureAsync(NamedPipeServerStream pipe, string state,
        CancellationToken cancellation) => WriteLineAsync(pipe, JsonSerializer.Serialize(new
        { operation = "radio-startup", state }), cancellation);

    public static Task ReportDesktopRecoveryAsync(NamedPipeServerStream pipe, string state,
        CancellationToken cancellation) => WriteLineAsync(pipe, JsonSerializer.Serialize(new
        { operation = "radio-recovery", state }), cancellation);

    public static EndState DetermineEndState(bool bindingAttempted, bool restored, bool recoveryPending)
    {
        if (recoveryPending) return EndState.RecoveryRequired;
        if (restored) return EndState.Restored;
        return bindingAttempted ? EndState.RecoveryUnconfirmed : EndState.NoChange;
    }

    public static async Task ReportDesktopEndAsync(NamedPipeServerStream pipe, EndState state)
    {
        if (!pipe.IsConnected) return;
        using var reply = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        try
        {
            await WriteLineAsync(pipe, JsonSerializer.Serialize(new { operation = "radio-ended", state = state.ToString() }), reply.Token);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException) { }
    }

    public static async Task CancelStartupOnPipeLossAsync(Stream pipe, CancellationTokenSource startup,
        CancellationToken monitor)
    {
        try
        {
            // The authenticated client must wait for channel-open. EOF or an
            // out-of-order command both abandon startup before it can go live.
            await pipe.ReadAsync(new byte[1], monitor);
        }
        catch (OperationCanceledException) when (monitor.IsCancellationRequested) { return; }
        catch (IOException) { }
        startup.Cancel();
    }

    static async Task ServeConnectedAsync(NamedPipeServerStream pipe, Session session, CancellationToken cancellation)
    {
        if (!pipe.IsConnected) await pipe.WaitForConnectionAsync(cancellation);
        if (!session.IsOpen) return;
        await WriteLineAsync(pipe, "{\"operation\":\"radio-session\",\"state\":\"channel-open\"}", cancellation);
        byte[] line = new byte[MaximumCommandLength + 2];
        int length = 0;
        while (session.IsOpen)
        {
            if (await pipe.ReadAsync(line.AsMemory(length, 1), cancellation) == 0) return;
            if (line[length] != (byte)'\n')
            {
                if (++length == line.Length)
                {
                    await WriteLineAsync(pipe, InvalidCommand, cancellation);
                    return;
                }
                continue;
            }
            if (length > 0 && line[length - 1] == (byte)'\r') length--;
            string command = Encoding.ASCII.GetString(line, 0, length);
            length = 0;
            if (command == "quit") return;
            cancellation.ThrowIfCancellationRequested();
            string result = await ExecuteAsync(command, session, TimeSpan.FromSeconds(5), cancellation);
            await WriteLineAsync(pipe, result, cancellation);
        }
    }

    static Task WriteLineAsync(Stream output, string value, CancellationToken cancellation) =>
        output.WriteAsync(Encoding.UTF8.GetBytes(value + "\n"), cancellation).AsTask();

    public static async Task<string> ExecuteAsync(string line, Session session, TimeSpan timeout, CancellationToken cancellation = default)
    {
        if (line == "status extended")
        {
            var snapshot = session.ReadObservation();
            return JsonSerializer.Serialize(new
            {
                operation = "radio-state", channelOpen = snapshot.ChannelOpen,
                observedMode = snapshot.Mode?.ToString(), observedLevel = snapshot.AdaptiveLevel,
                leftBattery = snapshot.Battery?.Left, rightBattery = snapshot.Battery?.Right,
                caseBattery = snapshot.Battery?.Case, batteryAt = snapshot.BatteryReceivedAt?.ToUnixTimeSeconds(),
                primaryEar = snapshot.Ears?.Primary.ToString(), secondaryEar = snapshot.Ears?.Secondary.ToString(),
                earsAt = snapshot.EarsReceivedAt?.ToUnixTimeSeconds()
            });
        }
        if (line == "status")
        {
            var state = session.ReadNoiseState();
            return JsonSerializer.Serialize(new
            {
                operation = "radio-state", channelOpen = state.ChannelOpen,
                observedMode = state.Mode?.ToString(), observedLevel = state.AdaptiveLevel
            });
        }
        var words = line.Length <= MaximumCommandLength ? line.Split(' ', 3) : [];
        var command = words.Length is 1 or 2 ? RadioNoiseCommand.Parse(words[0], words.Length == 2 ? words[1] : null) : null;
        return command is null ? InvalidCommand : FormatResult(await command.ApplyAsync(session, timeout, cancellation));
    }

    const string InvalidCommand = "{\"operation\":\"radio-control\",\"state\":\"invalid-command\"}";

    public static string FormatResult(RadioNoiseResult result) => JsonSerializer.Serialize(new
    {
        operation = "radio-control", requestedMode = result.RequestedMode?.ToString(),
        observedMode = result.ObservedMode?.ToString(), requestedLevel = result.RequestedLevel,
        observedLevel = result.ObservedLevel, matched = result.Matched
    });
}
