namespace FtxDigitalConsole.Radio;

/// <summary>Ham-band sideband convention used for automatic mode selection.</summary>
public static class BandPlan
{
    /// <summary>160/80/40/30 m use LSB; 20 m and higher use USB.</summary>
    public static string ModeForFrequency(long hz) => hz < 10_000_000 ? "LSB" : "USB";
}
