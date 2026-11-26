using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using FtxDigitalConsole.Audio;
using FtxDigitalConsole.Models;
using FtxDigitalConsole.Radio;
using Microsoft.Win32;

namespace FtxDigitalConsole.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly Dispatcher _ui = Application.Current.Dispatcher;
    private readonly AudioEngine _audio = new();
    private readonly CatController _cat = new();
    private string _logText = string.Empty;
    private string _filePath = string.Empty;
    private string _dialFrequency = "-";
    private long _frequencyHz = 7_106_000;
    private long _stepHz = 1_000;
    private double _volume = 0.8;
    private string _mode = "USB";
    private string _frequencyPort = "COM4";
    private int _frequencyBaud = 38400;
    private string _pttPort = "COM5";
    private int _pttBaud = 4800;
    private int _selectedInput;
    private int _selectedOutput;
    private int _selectedMicInput;
    private int _selectedMonitorOutput;
    private bool _isTxArmed;
    private bool _isPttOn;
    private bool _isRecording;
    private bool _isPlaying;
    private bool _isRouting;
    private bool _isMonitoring;
    private bool _monitorActiveBeforeVoice;
    private bool _isCatConnected;
    private AudioClip? _selectedRecording;

    public MainViewModel()
    {
        _audio.Log = AppendLog;
        _cat.Log = AppendLog;
        _audio.Volume = (float)_volume;
        _audio.SetUiDispatcher(action => _ui.Invoke(action));

        RefreshDevicesCommand = new RelayCommand(_ => RefreshDevices());
        ConnectCatCommand = new RelayCommand(_ => ConnectCat(), _ => !IsCatConnected);
        DisconnectCatCommand = new RelayCommand(_ => DisconnectCat(), _ => IsCatConnected);
        QueryFrequencyCommand = new RelayCommand(_ => QueryFrequency(), _ => IsCatConnected);
        StartRecordingCommand = new RelayCommand(_ => StartRecording(), _ => !IsRecording && !IsMonitoring && InputDevices.Count > 0);
        StopRecordingCommand = new RelayCommand(_ => StopRecording(), _ => IsRecording);
        ChooseFileCommand = new RelayCommand(_ => ChooseFile());
        PlayFileCommand = new RelayCommand(_ => PlayFile(), _ => CanTransmit && File.Exists(FilePath));
        PlayLastRecordingCommand = new RelayCommand(_ => PlayLastRecording(), _ => CanTransmit && Recordings.Count > 0);
        PlaySelectedRecordingCommand = new RelayCommand(_ => PlaySelected(), _ => CanTransmit && SelectedRecording is not null);
        PttOnCommand = new RelayCommand(_ => SetPtt(true), _ => IsTxArmed && IsCatConnected && !IsPttOn && !IsRouting);
        PttOffCommand = new RelayCommand(_ => PttOff(), _ => IsPttOn || IsPlaying);
        StartMonitorCommand = new RelayCommand(_ => StartMonitor(), _ => !IsMonitoring && !IsRecording && !IsRouting && OutputDevices.Count > 0);
        StopMonitorCommand = new RelayCommand(_ => StopMonitor(), _ => IsMonitoring);
        StartVoiceCommand = new RelayCommand(_ => StartVoice(), _ => CanTransmit && !IsRouting);
        StopVoiceCommand = new RelayCommand(_ => StopVoice(), _ => IsRouting);
        HaltCommand = new RelayCommand(_ => Halt(), _ => IsPttOn || IsPlaying || IsRouting || IsRecording);
        OpenWaterfallCommand = new RelayCommand(_ => OpenWaterfallRequested?.Invoke());

        RefreshDevices();
        RefreshRecordings();
    }

    public ObservableCollection<string> InputDevices { get; } = new();
    public ObservableCollection<string> OutputDevices { get; } = new();
    public ObservableCollection<AudioClip> Recordings { get; } = new();

    public RelayCommand RefreshDevicesCommand { get; }
    public RelayCommand ConnectCatCommand { get; }
    public RelayCommand DisconnectCatCommand { get; }
    public RelayCommand QueryFrequencyCommand { get; }
    public RelayCommand StartRecordingCommand { get; }
    public RelayCommand StopRecordingCommand { get; }
    public RelayCommand ChooseFileCommand { get; }
    public RelayCommand PlayFileCommand { get; }
    public RelayCommand PlayLastRecordingCommand { get; }
    public RelayCommand PlaySelectedRecordingCommand { get; }
    public RelayCommand PttOnCommand { get; }
    public RelayCommand PttOffCommand { get; }
    public RelayCommand StartMonitorCommand { get; }
    public RelayCommand StopMonitorCommand { get; }
    public RelayCommand StartVoiceCommand { get; }
    public RelayCommand StopVoiceCommand { get; }
    public RelayCommand HaltCommand { get; }
    public RelayCommand OpenWaterfallCommand { get; }

    /// <summary>Wired by the view: opens the standalone waterfall window.</summary>
    public Action? OpenWaterfallRequested { get; set; }

    public string FrequencyPort { get => _frequencyPort; set => SetProperty(ref _frequencyPort, value); }
    public int FrequencyBaud { get => _frequencyBaud; set => SetProperty(ref _frequencyBaud, value); }
    public string PttPort { get => _pttPort; set => SetProperty(ref _pttPort, value); }
    public int PttBaud { get => _pttBaud; set => SetProperty(ref _pttBaud, value); }
    public string FilePath { get => _filePath; set { if (SetProperty(ref _filePath, value)) RefreshCommands(); } }
    public string DialFrequency { get => _dialFrequency; set => SetProperty(ref _dialFrequency, value); }

    public long FrequencyHz
    {
        get => _frequencyHz;
        set
        {
            if (SetProperty(ref _frequencyHz, value))
            {
                DialFrequency = $"{value / 1_000_000.0:F6} MHz";
            }
        }
    }

    public long StepHz
    {
        get => _stepHz;
        set => SetProperty(ref _stepHz, value);
    }

    public double Volume
    {
        get => _volume;
        set
        {
            if (SetProperty(ref _volume, value))
            {
                _audio.Volume = (float)value;
            }
        }
    }
    public string Mode { get => _mode; set => SetProperty(ref _mode, value); }
    public string LogText { get => _logText; set => SetProperty(ref _logText, value); }

    public int SelectedInput
    {
        get => _selectedInput;
        set => SetProperty(ref _selectedInput, value);
    }

    public int SelectedOutput
    {
        get => _selectedOutput;
        set => SetProperty(ref _selectedOutput, value);
    }

    public int SelectedMicInput
    {
        get => _selectedMicInput;
        set => SetProperty(ref _selectedMicInput, value);
    }

    public int SelectedMonitorOutput
    {
        get => _selectedMonitorOutput;
        set => SetProperty(ref _selectedMonitorOutput, value);
    }

    public bool IsTxArmed
    {
        get => _isTxArmed;
        set { if (SetProperty(ref _isTxArmed, value)) { RefreshCommands(); AppendLog(value ? "TX armed." : "TX disarmed."); } }
    }

    public bool IsPttOn
    {
        get => _isPttOn;
        private set { if (SetProperty(ref _isPttOn, value)) RefreshCommands(); }
    }

    public bool IsRecording
    {
        get => _isRecording;
        private set { if (SetProperty(ref _isRecording, value)) { RefreshCommands(); RefreshRecordings(); } }
    }

    public bool IsPlaying
    {
        get => _isPlaying;
        private set { if (SetProperty(ref _isPlaying, value)) RefreshCommands(); }
    }

    public bool IsRouting
    {
        get => _isRouting;
        private set { if (SetProperty(ref _isRouting, value)) RefreshCommands(); }
    }

    public bool IsMonitoring
    {
        get => _isMonitoring;
        private set { if (SetProperty(ref _isMonitoring, value)) RefreshCommands(); }
    }

    public bool IsCatConnected
    {
        get => _isCatConnected;
        private set { if (SetProperty(ref _isCatConnected, value)) RefreshCommands(); }
    }

    public AudioClip? SelectedRecording
    {
        get => _selectedRecording;
        set { if (SetProperty(ref _selectedRecording, value)) RefreshCommands(); }
    }

    private bool CanTransmit => IsTxArmed && IsCatConnected && !IsPlaying && !IsRouting;

    private void RefreshDevices()
    {
        InputDevices.Clear();
        foreach (string name in AudioEngine.InputDevices())
        {
            InputDevices.Add(name);
        }

        OutputDevices.Clear();
        foreach (string name in AudioEngine.OutputDevices())
        {
            OutputDevices.Add(name);
        }

        int usbInput = InputDevices.Select((name, i) => (name, i))
            .FirstOrDefault(x => x.name.Contains("USB Audio Device", StringComparison.OrdinalIgnoreCase)).i;
        SelectedInput = Math.Clamp(usbInput, 0, Math.Max(InputDevices.Count - 1, 0));

        int usbOutput = OutputDevices.Select((name, i) => (name, i))
            .FirstOrDefault(x => x.name.Contains("USB Audio Device", StringComparison.OrdinalIgnoreCase)).i;
        SelectedOutput = Math.Clamp(usbOutput, 0, Math.Max(OutputDevices.Count - 1, 0));

        int pcMic = InputDevices.Select((name, i) => (name, i))
            .FirstOrDefault(x => !x.name.Contains("USB Audio Device", StringComparison.OrdinalIgnoreCase)).i;
        SelectedMicInput = Math.Clamp(pcMic, 0, Math.Max(InputDevices.Count - 1, 0));

        int pcSpeaker = OutputDevices.Select((name, i) => (name, i))
            .FirstOrDefault(x => !x.name.Contains("USB Audio Device", StringComparison.OrdinalIgnoreCase)).i;
        SelectedMonitorOutput = Math.Clamp(pcSpeaker, 0, Math.Max(OutputDevices.Count - 1, 0));

        AppendLog($"Audio devices: {InputDevices.Count} input(s), {OutputDevices.Count} output(s).");
        RefreshCommands();
    }

    private void RefreshRecordings()
    {
        Recordings.Clear();
        if (!Directory.Exists(_audio.RecordingsDirectory))
        {
            return;
        }

        foreach (string path in Directory.GetFiles(_audio.RecordingsDirectory, "*.wav")
                     .OrderByDescending(File.GetCreationTime))
        {
            Recordings.Add(new AudioClip(path));
        }

        RefreshCommands();
    }

    private void ConnectCat()
    {
        try
        {
            _cat.Connect(FrequencyPort, FrequencyBaud, PttPort, PttBaud);
            IsCatConnected = true;
            QueryFrequency();
        }
        catch (Exception ex)
        {
            AppendLog($"CAT connect failed: {ex.Message}");
            IsCatConnected = false;
        }
    }

    private void DisconnectCat()
    {
        if (IsRouting)
        {
            StopVoice();
        }

        _cat.Disconnect();
        IsCatConnected = false;
        IsPttOn = false;
        AppendLog("CAT disconnected.");
    }

    private void QueryFrequency()
    {
        string answer = _cat.QueryFrequency();
        if (string.IsNullOrWhiteSpace(answer))
        {
            AppendLog("No frequency answer from CAT.");
            return;
        }

        string digits = new(answer.Where(char.IsDigit).ToArray());
        if (digits.Length >= 7)
        {
            long hz = long.Parse(digits);
            FrequencyHz = hz;
            DialFrequency = $"{hz / 1_000_000.0:F6} MHz";
        }
        else
        {
            DialFrequency = answer;
        }

        AppendLog($"Dial: {DialFrequency}");
    }

    private void StartRecording()
    {
        try
        {
            _audio.StartRecording(SelectedInput);
            IsRecording = true;
        }
        catch (Exception ex)
        {
            AppendLog($"Recording failed: {ex.Message}");
        }
    }

    private void StopRecording()
    {
        _audio.StopRecording();
        IsRecording = false;
    }

    private void ChooseFile()
    {
        OpenFileDialog dialog = new()
        {
            Title = "Choose audio to transmit",
            Filter = "WAV audio (*.wav)|*.wav|All files (*.*)|*.*"
        };
        if (dialog.ShowDialog() == true)
        {
            FilePath = dialog.FileName;
            AppendLog($"Selected {Path.GetFileName(FilePath)}");
        }
    }

    private void PlayFile()
    {
        if (!CanTransmit || !File.Exists(FilePath))
        {
            return;
        }

        TransmitAudio(FilePath);
    }

    private void PlayLastRecording()
    {
        if (!CanTransmit || Recordings.Count == 0)
        {
            return;
        }

        TransmitAudio(Recordings[0].Path);
    }

    private void PlaySelected()
    {
        if (!CanTransmit || SelectedRecording is null)
        {
            return;
        }

        TransmitAudio(SelectedRecording.Path);
    }

    private void TransmitAudio(string path)
    {
        if (!_cat.SetPtt(true))
        {
            AppendLog("PTT could not be asserted - transmission cancelled.");
            return;
        }

        IsPttOn = true;
        _audio.PlayFile(SelectedOutput, path, () =>
        {
            _ui.Invoke(() =>
            {
                IsPlaying = false;
                SetPtt(false);
                AppendLog("Playback finished; PTT released.");
            });
        });
        IsPlaying = true;
    }

    /// <summary>The waterfall needs the radio input device; temporarily release it.</summary>
    public bool SuspendMonitorForWaterfall()
    {
        if (!IsMonitoring)
        {
            return false;
        }

        StopMonitor();
        AppendLog("Monitor paused while the waterfall is open.");
        return true;
    }

    public void ResumeMonitorAfterWaterfall()
    {
        if (!IsMonitoring)
        {
            StartMonitor();
            AppendLog("Monitor resumed after the waterfall closed.");
        }
    }

    private void StartMonitor()
    {
        if (IsMonitoring || IsRecording)
        {
            return;
        }

        try
        {
            _audio.StartMonitor(SelectedInput, SelectedMonitorOutput);
            IsMonitoring = true;
        }
        catch (Exception ex)
        {
            AppendLog($"Monitor failed: {ex.Message}");
        }
    }

    private void StopMonitor()
    {
        _audio.StopMonitor();
        IsMonitoring = false;
    }

    private void StartVoice()
    {
        if (!CanTransmit || IsRouting)
        {
            return;
        }

        // Remember the monitor state, but leave it running during the transmission.
        _monitorActiveBeforeVoice = IsMonitoring && _audio.IsMonitoring;

        if (!_cat.SetPtt(true))
        {
            AppendLog("PTT could not be asserted - live voice cancelled.");
            return;
        }

        try
        {
            IsPttOn = true;
            _audio.StartVoiceRouting(SelectedMicInput, SelectedOutput);
            IsRouting = true;
        }
        catch (Exception ex)
        {
            _cat.SetPtt(false);
            IsPttOn = false;
            AppendLog($"Live voice failed: {ex.Message}");
        }
    }

    private void StopVoice()
    {
        _audio.StopVoiceRouting();
        IsRouting = false;
        _cat.SetPtt(false);
        IsPttOn = false;
        AppendLog("Live voice stopped; PTT released.");

        // Some USB audio stacks suspend the capture stream while the rig is
        // transmitting. Restore the monitor if it silently dropped out.
        if (_monitorActiveBeforeVoice && IsMonitoring && !_audio.IsMonitoring)
        {
            try
            {
                _audio.StartMonitor(SelectedInput, SelectedMonitorOutput);
                IsMonitoring = true;
                AppendLog("Monitor restored after voice transmission.");
            }
            catch (Exception ex)
            {
                AppendLog($"Monitor restore failed: {ex.Message}");
            }
        }

        _monitorActiveBeforeVoice = false;
    }

    private void PttOff()
    {
        if (IsRouting)
        {
            StopVoice();
            return;
        }

        SetPtt(false);
    }

    private void SetPtt(bool on)
    {
        if (on && !IsTxArmed)
        {
            AppendLog("Arm TX before keying the transmitter.");
            return;
        }

        bool ok = _cat.SetPtt(on);
        IsPttOn = _cat.IsPttOn;
        if (!ok && on)
        {
            AppendLog("PTT command did not verify.");
        }
    }

    private void Halt()
    {
        _audio.StopPlayback();
        IsPlaying = false;
        if (IsRouting)
        {
            StopVoice();
        }

        _monitorActiveBeforeVoice = false;
        _cat.SetPtt(false);
        IsPttOn = false;
        if (IsRecording)
        {
            StopRecording();
        }

        AppendLog("HALT - everything stopped.");
    }

    /// <summary>Called by the VFO control when the user requests a tune.</summary>
    public void TuneFromUi(long hz)
    {
        FrequencyHz = hz;
        if (IsCatConnected)
        {
            _cat.SetFrequency(hz);
        }
        else
        {
            AppendLog($"Preview tune {hz / 1_000_000.0:F6} MHz (CAT not connected).");
        }
    }

    /// <summary>Called by the VFO control when the tuning step changes.</summary>
    public void SetStep(long stepHz) => AppendLog($"Tuning step - {stepHz} Hz");

    private void AppendLog(string line)
    {
        _ui.Invoke(() =>
        {
            _logText += $"[{DateTime.Now:HH:mm:ss}] {line}" + Environment.NewLine;
            string[] lines = _logText.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            LogText = string.Join(Environment.NewLine, lines.TakeLast(30));
        });
    }

    private void RefreshCommands()
    {
        foreach (RelayCommand command in new RelayCommand[]
        {
            ConnectCatCommand, DisconnectCatCommand, QueryFrequencyCommand,
            StartRecordingCommand, StopRecordingCommand, PlayFileCommand,
            PlayLastRecordingCommand, PlaySelectedRecordingCommand,
            StartMonitorCommand, StopMonitorCommand,
            PttOnCommand, PttOffCommand, StartVoiceCommand, StopVoiceCommand, HaltCommand
        })
        {
            command.RaiseCanExecuteChanged();
        }
    }
}
