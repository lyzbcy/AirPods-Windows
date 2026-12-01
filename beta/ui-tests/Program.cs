using System.Reflection;
using System.Threading.Channels;
using AirPodsBuddy.Beta;

// Replay synthetic reports in the real form without probing or opening a driver.
internal static class Program
{
    [STAThread]
    static int Main()
    {
        ApplicationConfiguration.Initialize();
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(Session).Assembly.GetType("AirPodsBuddy.Beta.MainForm", true)!;
        using var form = (Form)Activator.CreateInstance(type, true)!;
        form.ShowInTaskbar = false;
        form.Opacity = 0;
        var fixture = new Fixture();
        var session = new Session(fixture);
        int result = 1;
        Label ReadLabel(string field) => (Label)type.GetField(field, instance)!.GetValue(form)!;
        void Check(bool passed, string label)
        {
            if (!passed) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
        }
        void CheckBounds() => type.GetMethod("CheckBounds", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [form]);

        form.Shown += async (_, _) =>
        {
            try
            {
                type.GetField("session", instance)!.SetValue(form, session);
                int received = 0;
                session.Observed += report => form.BeginInvoke(() =>
                {
                    type.GetMethod("Observe", instance)!.Invoke(form, [report]);
                    received++;
                });
                async Task Deliver(byte[] batch, int expected)
                {
                    fixture.Incoming.Writer.TryWrite(batch);
                    using var timeout = new CancellationTokenSource(3000);
                    while (received < expected) await Task.Delay(5, timeout.Token);
                }
                var opening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.WriteBarrier = opening.Task;
                var startup = session.StartAsync(false, TimeSpan.FromSeconds(4));
                await Deliver([.. Convert.FromHexString("040004000400010201580201"),
                    .. Convert.FromHexString("0400040006000101"),
                    .. Protocol.SetNoise(NoiseMode.Anc)], 3);
                Check(!session.IsOpen && !ReadLabel("battery").Text.Contains('%') &&
                    !type.GetField("receivedNoise", instance)!.GetValue(form)!.Equals(true),
                    "pending startup reports do not advertise control availability");
                fixture.WriteBarrier = null;
                opening.SetResult();
                await startup;
                type.GetMethod("Observe", instance)!.Invoke(form, [null]);
                Check(session.IsOpen && ReadLabel("battery").Text.Contains("88%") &&
                    type.GetField("receivedNoise", instance)!.GetValue(form)!.Equals(true),
                    "startup completion refreshes genuine early reports without duplicate notifications");
                received = 0;
                await Deliver(Convert.FromHexString("04000400040003040164010102010002010801640201"), 1);
                Check(ReadLabel("battery").Text.Contains("左耳 100% · 右耳 0% · 盒 100%"), "component layout and live zero");
                Check(System.Text.RegularExpressions.Regex.IsMatch(ReadLabel("battery").Text,
                    @"\d{2}-\d{2} \d{2}:\d{2}:\d{2}") && ReadLabel("battery").Text.Contains("最近上报"),
                    "battery_report_keeps_date_and_time_instead_of_claiming_live_value");
                await Deliver(Convert.FromHexString("0400040006000101"), 2);
                await Deliver([.. Protocol.SetNoise(NoiseMode.Adaptive), .. Protocol.SetAdaptiveLevel(100)], 4);
                Check(ReadLabel("adaptiveStatus").Text.Contains("100%"), "new adaptive strength");
                CheckBounds();
                Check(true, "populated window bounds");
                await Deliver([.. Protocol.SetNoise(NoiseMode.Transparency), .. Protocol.SetAdaptiveLevel(35)], 6);
                Check(ReadLabel("noise").Text.Contains("通透") && !ReadLabel("adaptiveStatus").Text.Contains('%'), "ignored late level in transparency");
                await Deliver(Convert.FromHexString("040004000400010201580201"), 7);
                Check(ReadLabel("battery").Text.Contains("左耳 未知 · 右耳 88% · 盒 未知"), "partial report replaces old values");
                CheckBounds();
                Check(true, "partial observation window bounds");
                await (Task)type.GetMethod("DisconnectAsync", instance)!.Invoke(form, null)!;
                Check(!ReadLabel("battery").Text.Contains('%') && ReadLabel("age").Text.Contains("强度 —"), "disconnect clears display and observation timestamps");
                var failingFixture = new Fixture { FailClose = true };
                var failingSession = new Session(failingFixture);
                type.GetField("session", instance)!.SetValue(form, failingSession);
                await failingSession.StartAsync(false, TimeSpan.FromSeconds(1));
                bool closed = await (Task<bool>)type.GetMethod("DisconnectAsync", instance)!.Invoke(form, null)!;
                Check(!closed && type.GetField("session", instance)!.GetValue(form) is null &&
                    ReadLabel("channel").Text.Contains("未确认") &&
                    ReadLabel("result").Text.Contains("IOException") &&
                    !ReadLabel("battery").Text.Contains('%'),
                    "failed close clears observations and retains unconfirmed cleanup");
                result = 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); }
            finally { form.Close(); }
        };
        Application.Run(form);
        return result;
    }
}

sealed class Fixture : IChannel
{
    public Channel<byte[]> Incoming { get; } = Channel.CreateUnbounded<byte[]>();
    public Task? WriteBarrier;
    public Task WriteAsync(byte[] data, CancellationToken cancellation) =>
        WriteBarrier?.WaitAsync(cancellation) ?? Task.CompletedTask;
    public async Task<byte[]> ReadAsync(CancellationToken cancellation) => await Incoming.Reader.ReadAsync(cancellation);
    public bool FailClose;
    public ValueTask DisposeAsync() => FailClose
        ? ValueTask.FromException(new IOException("Injected close failure")) : ValueTask.CompletedTask;
}
