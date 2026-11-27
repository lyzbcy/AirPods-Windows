using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using AirPodsBuddy.Beta;

namespace AirPodsBuddy.Transport;

public static class LocalRadioControl
{
    const int MaximumCommandLength = 24;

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

    static async Task ServeConnectedAsync(NamedPipeServerStream pipe, Session session, CancellationToken cancellation)
    {
        await pipe.WaitForConnectionAsync(cancellation);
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
            string result = await ExecuteAsync(command, session, TimeSpan.FromSeconds(5));
            await WriteLineAsync(pipe, result, cancellation);
        }
    }

    static Task WriteLineAsync(Stream output, string value, CancellationToken cancellation) =>
        output.WriteAsync(Encoding.UTF8.GetBytes(value + "\n"), cancellation).AsTask();

    public static async Task<string> ExecuteAsync(string line, Session session, TimeSpan timeout)
    {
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
        return command is null ? InvalidCommand : FormatResult(await command.ApplyAsync(session, timeout));
    }

    const string InvalidCommand = "{\"operation\":\"radio-control\",\"state\":\"invalid-command\"}";

    public static string FormatResult(RadioNoiseResult result) => JsonSerializer.Serialize(new
    {
        operation = "radio-control", requestedMode = result.RequestedMode?.ToString(),
        observedMode = result.ObservedMode?.ToString(), requestedLevel = result.RequestedLevel,
        observedLevel = result.ObservedLevel, matched = result.Matched
    });
}
