namespace FtxDigitalConsole.Digital;

public enum Ft8Protocol
{
    Ft8,
    Ft4
}

/// <summary>One decoded line from the native decoder, before text unpacking.</summary>
public sealed class Ft8RawDecode
{
    public byte[] Payload91 { get; set; } = new byte[12]; // 91 bits, MSB first
    public int Snr { get; set; }
    public double FrequencyHz { get; set; }
    public double TimeSec { get; set; }
    public int Hash { get; set; }
    public Ft8Protocol Protocol { get; set; }
}

/// <summary>A fully decoded FT8/FT4 message ready for display.</summary>
public sealed class Ft8DecodeResult
{
    public string Message { get; set; } = string.Empty;
    public string Callsign { get; set; } = string.Empty;
    public string Grid { get; set; } = string.Empty;
    public int Snr { get; set; }
    /// <summary>Absolute dial frequency (dial + audio offset).</summary>
    public double FrequencyHz { get; set; }
    /// <summary>Audio tone offset from the carrier, as shown by WSJT-X in the Freq column.</summary>
    public double OffsetHz { get; set; }
    /// <summary>Delta time from the start of the decoding period (DT column).</summary>
    public double TimeSec { get; set; }
    public Ft8Protocol Protocol { get; set; }
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
    /// <summary>UTC time when this slot's receive window started (for time synchronization).</summary>
    public DateTime SlotStartUtc { get; set; }
    /// <summary>Used for WSJT-X-like row highlighting: CQ, QSO, 73 or OTHER.</summary>
    public string RowKind { get; set; } = "OTHER";
    /// <summary>True when the message contains my callsign (green highlight).</summary>
    public bool HasMyCall { get; set; }
}

/// <summary>Synchronisation candidate produced by the Costas correlator.</summary>
internal sealed class Ft8Candidate
{
    public int Score { get; set; }
    public int TimeOffset { get; set; }
    public int FreqOffset { get; set; }
    public int TimeSub { get; set; }
    public int FreqSub { get; set; }
}
