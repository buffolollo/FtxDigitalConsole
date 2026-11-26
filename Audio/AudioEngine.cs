using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace FtxDigitalConsole.Audio;

/// <summary>
/// Standalone recording and playback using the PC's sound devices.
/// No external engine or network service is involved.
/// </summary>
public sealed class AudioEngine : IDisposable
{
    private WaveIn? _input;
    private WaveFileWriter? _writer;
    private WaveOut? _output;
    private AudioFileReader? _reader;
    private VolumeSampleProvider? _playbackVolume;
    private WaveIn? _voiceInput;
    private WaveOut? _voiceOutput;
    private BufferedWaveProvider? _voiceBuffer;
    private WaveIn? _monitorInput;
    private WaveOut? _monitorOutput;
    private BufferedWaveProvider? _monitorBuffer;
    private bool _stopRequested;

    public Action<string>? Log { get; set; }
    public bool IsRecording { get; private set; }
    public bool IsPlaying { get; private set; }
    public bool IsRouting { get; private set; }
    public bool IsMonitoring { get; private set; }

    private float _volume = 0.8f;

    /// <summary>
    /// Output gain (0..2). Values above 1.0 amplify the PCM samples directly,
    /// because the Windows/WaveOut volume itself is capped at unity.
    /// </summary>
    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0f, 2f);
            if (_output is not null) _output.Volume = 1f;
            if (_playbackVolume is not null) _playbackVolume.Volume = _volume;
        }
    }

    private void AddWithGain(BufferedWaveProvider target, byte[] buffer, int count)
    {
        if (Math.Abs(_volume - 1f) < 0.001f)
        {
            target.AddSamples(buffer, 0, count);
            return;
        }

        byte[] scaled = new byte[count];
        for (int i = 0; i + 1 < count; i += 2)
        {
            short sample = BitConverter.ToInt16(buffer, i);
            float boosted = Math.Clamp(sample * _volume, short.MinValue, short.MaxValue);
            short result = (short)Math.Round(boosted);
            scaled[i] = (byte)(result & 0xFF);
            scaled[i + 1] = (byte)((result >> 8) & 0xFF);
        }

        target.AddSamples(scaled, 0, count);
    }
    public string? CurrentRecordingPath { get; private set; }
    public string RecordingsDirectory { get; }

    public AudioEngine()
    {
        RecordingsDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Recordings");
        Directory.CreateDirectory(RecordingsDirectory);
    }

    public static string[] InputDevices()
    {
        int count = WaveIn.DeviceCount;
        string[] names = new string[count];
        for (int i = 0; i < count; i++)
        {
            names[i] = WaveIn.GetCapabilities(i).ProductName;
        }

        return names;
    }

    public static string[] OutputDevices()
    {
        int count = WaveOut.DeviceCount;
        string[] names = new string[count];
        for (int i = 0; i < count; i++)
        {
            names[i] = WaveOut.GetCapabilities(i).ProductName;
        }

        return names;
    }

    public string StartRecording(int deviceIndex)
    {
        StopRecording();

        WaveFormat format = new(48000, 16, 1);
        string path = Path.Combine(RecordingsDirectory, $"rec_{DateTime.Now:yyyyMMdd_HHmmss}.wav");
        _writer = new WaveFileWriter(path, format);

        _input = new WaveIn
        {
            DeviceNumber = deviceIndex,
            WaveFormat = format,
            BufferMilliseconds = 100
        };
        _input.DataAvailable += (_, e) => _writer.Write(e.Buffer, 0, e.BytesRecorded);
        _input.RecordingStopped += (_, _) => Log?.Invoke("Recording stopped.");
        _input.StartRecording();

        CurrentRecordingPath = path;
        IsRecording = true;
        Log?.Invoke($"Recording - {Path.GetFileName(path)}");
        return path;
    }

    public void StopRecording()
    {
        if (_input is not null)
        {
            _input.StopRecording();
            _input.Dispose();
            _input = null;
        }

        _writer?.Dispose();
        _writer = null;
        if (IsRecording)
        {
            IsRecording = false;
            Log?.Invoke($"Saved {Path.GetFileName(CurrentRecordingPath ?? "recording")}");
        }
    }

    public void PlayFile(int deviceIndex, string path, Action? onCompleted = null)
    {
        StopPlayback();
        if (!File.Exists(path))
        {
            Log?.Invoke($"File not found: {path}");
            return;
        }

        _stopRequested = false;
        _reader = new AudioFileReader(path);
        _playbackVolume = new VolumeSampleProvider(_reader.ToSampleProvider()) { Volume = _volume };
        _output = new WaveOut { DeviceNumber = deviceIndex, Volume = 1f };
        _output.Init(_playbackVolume.ToWaveProvider());
        _output.PlaybackStopped += (_, _) =>
        {
            bool wasPlaying = IsPlaying && !_stopRequested;
            if (wasPlaying)
            {
                _uiInvoke?.Invoke(() =>
                {
                    IsPlaying = false;
                    onCompleted?.Invoke();
                });
            }
        };
        _output.Play();
        IsPlaying = true;
        Log?.Invoke($"Playing {Path.GetFileName(path)}");
    }

    /// <summary>
    /// Routes the radio's receive audio (USB capture) to a local playback
    /// device so it can be monitored on the PC. Receive-only: no PTT is used.
    /// </summary>
    public void StartMonitor(int inputIndex, int outputIndex)
    {
        StopMonitor();

        WaveFormat format = new(48000, 16, 1);
        _monitorBuffer = new BufferedWaveProvider(format, TimeSpan.FromSeconds(2))
        {
            DiscardOnBufferOverflow = true
        };

        _monitorInput = new WaveIn
        {
            DeviceNumber = inputIndex,
            WaveFormat = format,
            BufferMilliseconds = 50
        };
        _monitorInput.DataAvailable += (_, e) => AddWithGain(_monitorBuffer, e.Buffer, e.BytesRecorded);

        _monitorOutput = new WaveOut { DeviceNumber = outputIndex, Volume = 1f };
        _monitorOutput.Init(_monitorBuffer);

        _monitorInput.StartRecording();
        _monitorOutput.Play();
        IsMonitoring = true;
        Log?.Invoke($"Monitor started ({inputIndex} - {outputIndex}).");
    }

    public void StopMonitor()
    {
        if (_monitorInput is not null)
        {
            _monitorInput.StopRecording();
            _monitorInput.Dispose();
            _monitorInput = null;
        }

        if (_monitorOutput is not null)
        {
            _monitorOutput.Stop();
            _monitorOutput.Dispose();
            _monitorOutput = null;
        }

        _monitorBuffer = null;
        if (IsMonitoring)
        {
            IsMonitoring = false;
            Log?.Invoke("Monitor stopped.");
        }
    }

    /// <summary>
    /// Routes a live microphone straight to the radio's USB transmit audio
    /// device. PTT is handled by the caller and must stay asserted while this
    /// is running.
    /// </summary>
    public void StartVoiceRouting(int inputIndex, int outputIndex)
    {
        StopVoiceRouting();

        WaveFormat format = new(48000, 16, 1);
        _voiceBuffer = new BufferedWaveProvider(format, TimeSpan.FromSeconds(2))
        {
            DiscardOnBufferOverflow = true
        };

        _voiceInput = new WaveIn
        {
            DeviceNumber = inputIndex,
            WaveFormat = format,
            BufferMilliseconds = 50
        };
        _voiceInput.DataAvailable += (_, e) => AddWithGain(_voiceBuffer, e.Buffer, e.BytesRecorded);

        _voiceOutput = new WaveOut { DeviceNumber = outputIndex, Volume = 1f };
        _voiceOutput.Init(_voiceBuffer);

        _voiceInput.StartRecording();
        _voiceOutput.Play();
        IsRouting = true;
        Log?.Invoke($"Live mic - radio started ({inputIndex} - {outputIndex}).");
    }

    public void StopVoiceRouting()
    {
        if (_voiceInput is not null)
        {
            _voiceInput.StopRecording();
            _voiceInput.Dispose();
            _voiceInput = null;
        }

        if (_voiceOutput is not null)
        {
            _voiceOutput.Stop();
            _voiceOutput.Dispose();
            _voiceOutput = null;
        }

        _voiceBuffer = null;
        if (IsRouting)
        {
            IsRouting = false;
            Log?.Invoke("Live mic - radio stopped.");
        }
    }

    private Action<Action>? _uiInvoke;

    public void SetUiDispatcher(Action<Action> invoke) => _uiInvoke = invoke;

    public void StopPlayback()
    {
        _stopRequested = true;
        if (_output is not null)
        {
            _output.Stop();
            _output.Dispose();
            _output = null;
        }

        _reader?.Dispose();
        _reader = null;
        _playbackVolume = null;
        IsPlaying = false;
    }

    public void Dispose()
    {
        StopRecording();
        StopPlayback();
        StopVoiceRouting();
        StopMonitor();
    }
}
