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
    /// <summary>Which VFO the FA/FB commands address (Yaesu A = main, B = sub).</summary>
    public char Vfo { get; set; } = 'A';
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

    private string FrequencyCommand => Vfo == 'B' ? "FB;" : "FA;";
    private string FrequencyPrefix => Vfo == 'B' ? "FB" : "FA";

    public string QueryFrequency() => Query(FrequencyCommand);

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
                string command = $"{FrequencyPrefix}{hz:D9};";
                _frequencyPort.DiscardInBuffer();
                _frequencyPort.Write(command);
                Thread.Sleep(180);
                string answer = Query(FrequencyCommand);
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

    /// <summary>
    /// Read the Yaesu operating mode. The command is MD0; (not FT;): the
    /// answer is MD01;=LSB, MD02;=USB, MD03;=CW, MD04;=FM, MD05;=AM etc.
    /// </summary>
    public string QueryMode()
    {
        string answer = Query("MD0;");
        string digits = new(answer.Where(char.IsDigit).ToArray());
        if (digits.Length == 0 || !int.TryParse(digits[^1].ToString(), out int code))
        {
            return string.Empty;
        }

        return code switch
        {
            1 => "LSB",
            2 => "USB",
            3 => "CW",
            4 => "FM",
            5 => "AM",
            7 => "CW-R",
            _ => string.Empty
        };
    }

    /// <summary>Set LSB (MD01;) or USB (MD02;) on the radio.</summary>
    public bool SetMode(string mode)
    {
        string command = mode.Trim().ToUpperInvariant() switch
        {
            "LSB" => "MD01;",
            "USB" => "MD02;",
            _ => string.Empty
        };

        if (command.Length == 0)
        {
            return false;
        }

        lock (_gate)
        {
            if (_frequencyPort is null || !_frequencyPort.IsOpen)
            {
                return false;
            }

            try
            {
                _frequencyPort.DiscardInBuffer();
                _frequencyPort.Write(command);
                Thread.Sleep(150);
                string answer = Query("MD0;");
                Log?.Invoke($"CAT mode {command} - {answer}");
                return !string.IsNullOrWhiteSpace(answer);
            }
            catch (Exception ex)
            {
                Log?.Invoke($"CAT mode failed: {ex.Message}");
                return false;
            }
        }
    }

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
