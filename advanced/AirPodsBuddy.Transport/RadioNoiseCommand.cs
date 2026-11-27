using System.Globalization;
using AirPodsBuddy.Beta;

namespace AirPodsBuddy.Transport;

public sealed record RadioNoiseResult(NoiseMode? RequestedMode, NoiseMode? ObservedMode,
    byte? RequestedLevel, byte? ObservedLevel, bool Matched);

public sealed class RadioNoiseCommand
{
    readonly NoiseMode? mode;
    readonly byte? level;

    RadioNoiseCommand(NoiseMode? mode, byte? level) => (this.mode, this.level) = (mode, level);

    public static RadioNoiseCommand? Parse(string command, string? value = null)
    {
        NoiseMode? mode = command switch
        {
            "anc" => NoiseMode.Anc,
            "transparency" => NoiseMode.Transparency,
            "adaptive" => NoiseMode.Adaptive,
            "off" => NoiseMode.Off,
            _ => null
        };
        if (value is null) return mode is null ? null : new(mode, null);
        if (mode != NoiseMode.Adaptive && command != "level") return null;
        return byte.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out byte level) && level <= 100
            ? new(mode, level) : null;
    }

    public async Task<RadioNoiseResult> ApplyAsync(Session session, TimeSpan timeout, CancellationToken cancellation = default)
    {
        NoiseMode? observedMode = mode is { } chosen ? await session.ChangeNoiseAsync(chosen, timeout, cancellation) : null;
        byte? observedLevel = null;
        if (level is { } chosenLevel && (mode is null || observedMode == NoiseMode.Adaptive))
        {
            try { observedLevel = await session.ChangeAdaptiveLevelAsync(chosenLevel, timeout, cancellation); }
            catch (InvalidOperationException) when (session.IsOpen)
            {
                // The latest peer report did not confirm Adaptive mode.
            }
        }
        return new(mode, observedMode, level, observedLevel, mode == observedMode && level == observedLevel);
    }
}
