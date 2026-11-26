using System.IO.Ports;

namespace FtxDigitalConsole.Radio;

/// <summary>
/// Direct CAT control of the FTX-1. Frequency/mode are read from CAT-1
/// (Enhanced COM port, 38400 baud); PTT is asserted on CAT-2
/// (Standard COM port, 4800 baud) with the TX1;/TX0; commands.
/// </summary>
public sealed class CatController : IDisposable
{
    private readonly object _gate = new();
    private SerialPort? _frequencyPort;
    private SerialPort? _pttPort;

    public Action<string>? Log { get; set; }
    public bool IsConnected => _frequencyPort?.IsOpen == true || _pttPort?.IsOpen == true;
    public bool IsPttOn { get; private set; }

    public void Connect(string frequencyPortName, int frequencyBaud, string pttPortName, int pttBaud)
    {
        Disconnect();
        lock (_gate)
        {
            _frequencyPort = Open(frequencyPortName, frequencyBaud, "frequency");
            _pttPort = Open(pttPortName, pttBaud, "PTT");
        }

        Log?.Invoke($"CAT connected: {frequencyPortName}@{frequencyBaud}, {pttPortName}@{pttBaud}");
    }

    private static SerialPort? Open(string name, int baud, string role)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        SerialPort port = new(name, baud, Parity.None, 8, StopBits.One)
        {
            ReadTimeout = 700,
            WriteTimeout = 700,
            DtrEnable = false,
            RtsEnable = false
        };
        port.Open();
        port.DiscardInBuffer();
        port.DiscardOutBuffer();
        return port;
    }

    public string Query(string command, bool usePttPort = false)
    {
        lock (_gate)
        {
            SerialPort? port = usePttPort ? _pttPort : _frequencyPort;
            if (port is null || !port.IsOpen)
            {
                return string.Empty;
            }

            try
            {
                port.DiscardInBuffer();
                port.Write(command);
                Thread.Sleep(250);
                return port.ReadExisting().Replace("\r", " ").Replace("\n", " ").Trim();
            }
            catch (Exception ex)
            {
                Log?.Invoke($"CAT query {command} failed: {ex.Message}");
                return string.Empty;
            }
        }
    }

    public string QueryFrequency() => Query("FA;");

    /// <summary>Set the main VFO frequency in Hz (FTX-1 uses 9 digits).</summary>
    public bool SetFrequency(long hz)
    {
        if (hz < 0 || hz > 999_999_999)
        {
            Log?.Invoke("Frequency out of CAT range.");
            return false;
        }

        lock (_gate)
        {
            if (_frequencyPort is null || !_frequencyPort.IsOpen)
            {
                Log?.Invoke("CAT frequency port is not connected.");
                return false;
            }

            try
            {
                string command = $"FA{hz:D9};";
                _frequencyPort.DiscardInBuffer();
                _frequencyPort.Write(command);
                Thread.Sleep(180);
                string answer = Query("FA;");
                Log?.Invoke($"CAT tune {command} - {answer}");
                return !string.IsNullOrWhiteSpace(answer);
            }
            catch (Exception ex)
            {
                Log?.Invoke($"CAT tune failed: {ex.Message}");
                return false;
            }
        }
    }

    public string QueryMode() => Query("FN;"); // read mode via FN; (FTX-1 answer contains mode code)

    public bool SetPtt(bool on)
    {
        lock (_gate)
        {
            if (_pttPort is null || !_pttPort.IsOpen)
            {
                Log?.Invoke("PTT port is not connected.");
                return false;
            }

            try
            {
                _pttPort.DiscardInBuffer();
                _pttPort.Write(on ? "TX1;" : "TX0;");
                Thread.Sleep(180);
                string answer = Query("TX;", usePttPort: true);
                IsPttOn = answer.Contains("TX1");
                Log?.Invoke(on ? $"PTT ON ({answer})" : $"PTT OFF ({answer})");
                return IsPttOn == on;
            }
            catch (Exception ex)
            {
                Log?.Invoke($"PTT command failed: {ex.Message}");
                return false;
            }
        }
    }

    public void Disconnect()
    {
        lock (_gate)
        {
            if (_pttPort?.IsOpen == true)
            {
                SetPtt(false);
            }

            _frequencyPort?.Dispose();
            _pttPort?.Dispose();
            _frequencyPort = null;
            _pttPort = null;
            IsPttOn = false;
        }
    }

    public void Dispose() => Disconnect();
}
