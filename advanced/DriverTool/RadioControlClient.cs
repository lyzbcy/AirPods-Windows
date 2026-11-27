using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

[SupportedOSPlatform("windows")]
static class RadioControlClient
{
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverPid);

    public static async Task RunAsync(string name, uint expectedPid)
    {
        if (name.Length != 32 || !Guid.TryParseExact(name, "N", out var nonce) || nonce == Guid.Empty || expectedPid == 0)
            throw new ArgumentException("Expected a pipe nonce and the launched worker's process ID");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        await using var connection = new NamedPipeClientStream(".", "AirPodsBuddy-Radio-" + nonce.ToString("N"),
            PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        await connection.ConnectAsync(deadline.Token);
        if (!GetNamedPipeServerProcessId(connection.SafePipeHandle, out uint actualPid))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (actualPid != expectedPid)
        {
            Console.Error.WriteLine("The pipe does not belong to the launched radio worker");
            Environment.ExitCode = 1;
            return;
        }
        using var output = new StreamReader(connection, Encoding.UTF8, leaveOpen: true);
        string? greeting = await output.ReadLineAsync(deadline.Token);
        if (greeting is null) return;
        Console.WriteLine(greeting);
        while (!deadline.IsCancellationRequested)
        {
            string? command;
            try { command = await Task.Run(Console.ReadLine).WaitAsync(deadline.Token); }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested) { return; }
            if (command is null) return;
            if (command.Length > 24 || command.Any(c => c < ' ' || c > '~'))
            {
                Console.WriteLine("{\"operation\":\"radio-control\",\"state\":\"invalid-command\"}");
                continue;
            }
            await connection.WriteAsync(Encoding.ASCII.GetBytes(command + "\n"), deadline.Token);
            if (command == "quit") return;
            string? reply = await output.ReadLineAsync(deadline.Token);
            if (reply is null) return;
            Console.WriteLine(reply);
        }
    }
}
