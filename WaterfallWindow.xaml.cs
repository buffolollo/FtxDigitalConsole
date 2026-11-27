using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using FtxDigitalConsole.Audio;

namespace FtxDigitalConsole;

/// <summary>
/// Yaesu-style spectrum scope + falling waterfall. Frequency is horizontal,
/// time scrolls downward one discrete row per FFT frame, and every display
/// surface shares one frequency-to-X mapping so the trace, the waterfall, the
/// centre marker and the ruler stay pixel-aligned.
/// </summary>
public partial class WaterfallWindow : Window
{
    private const double MinDynamicRangeDb = 85.0;
    private const double MaxDynamicRangeDb = 110.0;
    private const float NoiseFloorOffsetDb = 6.0f;

    private readonly WaterfallEngine _engine = new();
    private readonly Action? _onClosed;
    private readonly Action<string>? _onModeChanged;
    private readonly byte[] _paletteR = new byte[256];
    private readonly byte[] _paletteG = new byte[256];
    private readonly byte[] _paletteB = new byte[256];
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _rendering;

    // The audio thread fills _spectrum; the UI thread copies it into
    // _renderSpectrum under the lock. No per-frame allocation, no stale refs.
    private readonly object _spectrumGate = new();
    private readonly float[] _spectrum;
    private readonly float[] _renderSpectrum;
    private readonly float[] _sorted;
    private int _spectrumVersion;
    private int _renderedVersion = -1;

    private WriteableBitmap? _bitmap;
    private byte[] _pixels = Array.Empty<byte>();   // linear GPU-facing buffer
    private byte[] _history = Array.Empty<byte>();  // circular row history
    private int _historyHead;
    private int _wfWidth;
    private int _wfHeight;
    private int _wfStride;
    private double _scaleX = 1.0;
    private double _scaleY = 1.0;

    private Polyline? _scopeTrace;
    private Polyline? _scopeGlow;
    private readonly PointCollection _tracePoints = new();
    private readonly PointCollection _glowPoints = new();

    private long _frequencyHz;
    private double _spanHz = 3_000;
    private double _gain = 1.0;
    private bool _hold;
    private bool _expanded;
    private bool _centerFixed;
    private bool _closedInvoked;
    private double _refreshFps = 30;
    private long _lastTickMs;
    private double _scrollAccumMs;
    private int _frameCount;
    private float _noiseFloorDb = -105f;
    private float _peakDb = -35f;
    private float _rangeDb = 70f;
    private bool _clearHistoryPending;
    private bool _lsb;
    private readonly float[] _traceDb = new float[1024];

    public WaterfallWindow(int inputIndex, long frequencyHz, string mode, Action? onClosed,
        Action<string>? onModeChanged = null)
    {
        InitializeComponent();
        _onClosed = onClosed;
        _onModeChanged = onModeChanged;
        _frequencyHz = frequencyHz;
        BuildPalette();

        int bins = _engine.SpectrumLength;
        _spectrum = new float[bins];
        _renderSpectrum = new float[bins];
        _sorted = new float[bins];

        FreqText.Text = FormatFrequency(frequencyHz);
        ApplyModeText(mode);

        foreach (string name in AudioEngine.InputDevices())
        {
            InputCombo.Items.Add(name);
        }

        InputCombo.SelectedIndex = InputCombo.Items.Count == 0
            ? -1
            : Math.Clamp(inputIndex, 0, InputCombo.Items.Count - 1);

        GainSlider.ValueChanged += (_, e) =>
        {
            _gain = e.NewValue;
            GainSlider.ToolTip = $"{_gain:F2}x";
        };
        GainSlider.ToolTip = $"{_gain:F2}x";

        _clock.Tick += (_, _) => ClockText.Text = DateTime.Now.ToString("HH:mm");
        ClockText.Text = DateTime.Now.ToString("HH:mm");
        _clock.Start();

        // Rendering is driven by CompositionTarget.Rendering (~vsync) while
        // capture runs; a time accumulator picks the requested scroll rate.

        _engine.SpectrumReady += OnSpectrum;
        Loaded += (_, _) =>
        {
            UpdateDeviceScale();

            // Subscribe BEFORE the first sizing attempt: SizeChanged can fire
            // during the initial layout pass, before Loaded runs. Size from the
            // host grid: an Image with Stretch=None and no Source measures 0x0.
            WaterfallHost.SizeChanged += (_, _) => RefreshLayout();
            OverlayCanvas.SizeChanged += (_, _) => { UpdateCenterLine(); DrawGrids(); };
            ScopeCanvas.SizeChanged += (_, _) => { UpdateAxis(); DrawGrids(); };

            BuildScopeTrace();
            RefreshLayout();

            // Final retry after layout settles (handles delayed DPI/scaling).
            Dispatcher.BeginInvoke(DispatcherPriority.Background, RefreshLayout);
        };
    }

    private void RefreshLayout()
    {
        RebuildWaterfall();
        UpdateAxis();
        UpdateCenterLine();
        DrawGrids();
    }

    private static string FormatFrequency(long hz)
        => $"{hz / 1_000_000}.{(hz / 1_000) % 1_000:D3}.{hz % 1_000:D3}";

    /// <summary>Follow the radio's dial while the scope is open.</summary>
    public void UpdateFrequency(long hz)
    {
        _frequencyHz = hz;
        FreqText.Text = FormatFrequency(hz);
        UpdateAxis();
    }

    private double CenterFraction => _centerFixed ? 0.25 : 0.5;
    private double EffectiveSpan => _spanHz * (_expanded ? 2.0 : 1.0);

    /// <summary>
    /// Audio-to-display mapping. True IQ is already relative to the carrier,
    /// so it is used as-is. An audio-derived one-sided spectrum must be placed
    /// on the correct side of the marker: USB above (+), LSB below (-).
    /// </summary>
    private double DisplayToAudio(double displayOffsetHz)
        => _engine.Source == SpectrumSource.Iq ? displayOffsetHz : displayOffsetHz * (_lsb ? -1.0 : 1.0);

    private void ApplyModeText(string? mode)
    {
        _lsb = string.Equals(mode, "LSB", StringComparison.OrdinalIgnoreCase);
        ModeText.Text = _lsb ? "LSB" : "USB";
    }

    /// <summary>Follow the radio's mode; stored history is cleared because the
    /// sideband orientation of every column changes with it.</summary>
    public void UpdateMode(string mode)
    {
        bool changed = string.Equals(mode, "LSB", StringComparison.OrdinalIgnoreCase) != _lsb;
        ApplyModeText(mode);
        if (changed)
        {
            _clearHistoryPending = true;
            if (_bitmap is not null)
            {
                ClearWaterfall();
                WritePixelsFull();
            }
        }
    }

    private double TickStepHz
    {
        get
        {
            double span = EffectiveSpan;
            if (span <= 6_000) return 1_000;
            if (span <= 12_000) return 2_000;
            if (span <= 24_000) return 5_000;
            return 10_000;
        }
    }

    /// <summary>One shared frequency-to-X mapping for every display surface.</summary>
    private double FrequencyToX(double frequencyHz, double width)
        => (CenterFraction + frequencyHz / EffectiveSpan) * width;

    private void UpdateDeviceScale()
    {
        Matrix transform = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice
            ?? Matrix.Identity;
        if (transform.M11 > 0 && double.IsFinite(transform.M11)) _scaleX = transform.M11;
        if (transform.M22 > 0 && double.IsFinite(transform.M22)) _scaleY = transform.M22;
    }

    private void BuildPalette()
    {
        // Restrained RF map: long dark navy/blue section keeps the noise floor
        // speckled and readable; cyan/green only for real moderate signals;
        // yellow/orange/red reserved for genuinely strong peaks.
        double[] stops = { 0.0, 0.18, 0.35, 0.52, 0.65, 0.76, 0.86, 0.94, 1.0 };
        (byte r, byte g, byte b)[] colors =
        {
            (2, 4, 14), (6, 16, 48), (10, 42, 110), (16, 95, 165),
            (22, 165, 185), (45, 200, 150), (200, 210, 80), (245, 130, 45),
            (255, 60, 45)
        };

        for (int i = 0; i < 256; i++)
        {
            double t = i / 255.0;
            int segment = 0;
            while (segment < stops.Length - 2 && t > stops[segment + 1])
            {
                segment++;
            }

            double local = Math.Clamp((t - stops[segment]) / (stops[segment + 1] - stops[segment]), 0, 1);
            var from = colors[segment];
            var to = colors[segment + 1];
            _paletteR[i] = (byte)Math.Round(from.r + (to.r - from.r) * local);
            _paletteG[i] = (byte)Math.Round(from.g + (to.g - from.g) * local);
            _paletteB[i] = (byte)Math.Round(from.b + (to.b - from.b) * local);
        }
    }

    /// <summary>
    /// Recreate the bitmap at the exact on-screen device-pixel size. 1 bitmap
    /// pixel then maps to 1 screen pixel; no Stretch/Fant resampling, so narrow
    /// carriers and time rows stay crisp. Returns true when the size changed.
    /// </summary>
    private bool RebuildWaterfall()
    {
        double dipWidth = WaterfallHost.ActualWidth;
        double dipHeight = WaterfallHost.ActualHeight;
        if (dipWidth <= 0 || dipHeight <= 0)
        {
            return false;
        }

        int width = Math.Max(1, (int)Math.Round(dipWidth * _scaleX));
        int height = Math.Max(1, (int)Math.Round(dipHeight * _scaleY));
        if (width == _wfWidth && height == _wfHeight && _bitmap is not null)
        {
            return false;
        }

        _wfWidth = width;
        _wfHeight = height;
        _wfStride = width * 4;

        // A bitmap declared at 96*scale DPI displays at its DIP size while
        // keeping one device pixel per bitmap pixel.
        var bitmap = new WriteableBitmap(width, height, 96.0 * _scaleX, 96.0 * _scaleY, PixelFormats.Bgra32, null);
        _bitmap = bitmap;
        _pixels = new byte[_wfStride * height];
        _history = new byte[_wfStride * height];
        _historyHead = 0;
        ClearWaterfall();
        WaterfallImage.Source = bitmap;
        WritePixelsFull();
        return true;
    }

    private void ClearWaterfall()
    {
        byte b = _paletteB[1];
        byte g = _paletteG[1];
        byte r = _paletteR[1];
        for (int i = 0; i < _pixels.Length; i += 4)
        {
            _pixels[i] = b;
            _pixels[i + 1] = g;
            _pixels[i + 2] = r;
            _pixels[i + 3] = 255;
        }

        Buffer.BlockCopy(_pixels, 0, _history, 0, _pixels.Length);
    }

    private void WritePixelsFull()
        => _bitmap?.WritePixels(new Int32Rect(0, 0, _wfWidth, _wfHeight), _pixels, _wfStride, 0);

    private void BuildScopeTrace()
    {
        _scopeGlow = new Polyline
        {
            Stroke = new SolidColorBrush(Color.FromArgb(55, 110, 205, 255)),
            StrokeThickness = 4.5,
            IsHitTestVisible = false
        };
        _scopeTrace = new Polyline
        {
            Stroke = new SolidColorBrush(Color.FromArgb(255, 150, 235, 255)),
            StrokeThickness = 1.25,
            IsHitTestVisible = false
        };
        _scopeGlow.Points = _glowPoints;
        _scopeTrace.Points = _tracePoints;
        ScopeCanvas.Children.Add(_scopeGlow);
        ScopeCanvas.Children.Add(_scopeTrace);
    }

    /// <summary>Rolling AGC: robust noise floor + bounded dynamic range, measured
    /// only over the signed-frequency bins visible in the current span.</summary>
    private void UpdateAgc(float[] spectrum)
    {
        double binWidth = _engine.BinWidthHz;
        int length = Math.Min(spectrum.Length, _sorted.Length);
        for (int k = 0; k < length; k++)
        {
            _sorted[k] = spectrum[k];
        }

        Array.Sort(_sorted, 0, length);

        // Measure over the whole capture spectrum: a narrow displayed span can
        // be completely dominated by one signal, which would bias a local
        // percentile and falsely raise the noise floor.
        float noise = _sorted[length / 20];
        float peak = _sorted[Math.Min(length - 1, (int)(length * 0.995))];

        _noiseFloorDb = _noiseFloorDb * 0.92f + noise * 0.08f;

        float targetPeak = MathF.Max(peak, _noiseFloorDb + (float)MinDynamicRangeDb);
        targetPeak = MathF.Min(targetPeak, _noiseFloorDb + (float)MaxDynamicRangeDb);
        _peakDb = _peakDb * 0.97f + targetPeak * 0.03f;
        _rangeDb = (float)Math.Clamp(_peakDb - _noiseFloorDb, MinDynamicRangeDb, MaxDynamicRangeDb);
    }

    private float Normalized(float db)
    {
        // A fixed, generous window above the noise floor: noise stays dark,
        // moderate signals are blue/cyan, and only strong peaks turn warm.
        float level = Math.Clamp((db - _noiseFloorDb - NoiseFloorOffsetDb) / _rangeDb, 0f, 1f);
        level = MathF.Pow(level, 1.25f);
        return Math.Clamp(level * (float)_gain, 0f, 1f);
    }

    /// <summary>
    /// Peak of all FFT bins covered by a display column. Taking the maximum
    /// (instead of one sampled bin) keeps narrow carriers and CW bursts from
    /// disappearing when several bins fall inside a column.
    /// </summary>
    private float ColumnDb(float[] spectrum, double f0, double f1)
    {
        double binWidth = _engine.BinWidthHz;
        double audio0 = DisplayToAudio(f0);
        double audio1 = DisplayToAudio(f1);
        int low = (int)Math.Floor(Math.Min(audio0, audio1) / binWidth);
        int high = (int)Math.Ceiling(Math.Max(audio0, audio1) / binWidth);
        int n = spectrum.Length;

        float best = -140f;
        for (int k = low; k <= high; k++)
        {
            int bin = ((k % n) + n) % n;
            if (spectrum[bin] > best)
            {
                best = spectrum[bin];
            }
        }

        return best;
    }

    private void OnSpectrum(float[] spectrum)
    {
        lock (_spectrumGate)
        {
            int count = Math.Min(spectrum.Length, _spectrum.Length);
            Buffer.BlockCopy(spectrum, 0, _spectrum, 0, count * sizeof(float));
            _spectrumVersion++;
        }
    }

    private void RenderFrame()
    {
        if (_hold || _bitmap is null || _history.Length == 0)
        {
            return;
        }

        // Draw only for genuinely new FFT frames, paced by a time accumulator
        // so the requested rate is met despite irregular composition ticks.
        long now = Environment.TickCount64;
        double delta = _lastTickMs == 0 ? 0 : now - _lastTickMs;
        _lastTickMs = now;
        _scrollAccumMs += delta;

        int version;
        lock (_spectrumGate)
        {
            version = _spectrumVersion;
            // Version 0 means no FFT frame has arrived yet; drawing it would
            // render a bogus all-zero (full-scale) row at the top.
            if (version <= 0 || version == _renderedVersion)
            {
                return;
            }

            Buffer.BlockCopy(_spectrum, 0, _renderSpectrum, 0, _spectrum.Length * sizeof(float));
        }

        double interval = 1000.0 / _refreshFps;
        if (_scrollAccumMs < interval)
        {
            return;
        }

        _scrollAccumMs = Math.Min(_scrollAccumMs - interval, interval);
        _renderedVersion = version;

        UpdateAgc(_renderSpectrum);
        if (_clearHistoryPending)
        {
            _clearHistoryPending = false;
            ClearWaterfall();
        }

        DrawWaterfallRow(_renderSpectrum);
        UpdateScopeTrace(_renderSpectrum);

        _frameCount++;
        StatusText.Text = $"{(_engine.Source == SpectrumSource.Iq ? "IQ" : "AF")} {_frameCount} fr";
    }

    private void DrawWaterfallRow(float[] spectrum)
    {
        int head = _historyHead;
        int rowOffset = head * _wfStride;
        double span = EffectiveSpan;
        double center = CenterFraction;
        double columnHz = span / _wfWidth;

        for (int x = 0; x < _wfWidth; x++)
        {
            double left = (x / (double)_wfWidth - center) * span;
            double right = left + columnHz;
            float level = Normalized(ColumnDb(spectrum, left, right));
            int index = Math.Clamp((int)(level * 255f + 0.5f), 0, 255);

            int offset = rowOffset + x * 4;
            _history[offset] = _paletteB[index];       // BGRA
            _history[offset + 1] = _paletteG[index];
            _history[offset + 2] = _paletteR[index];
            _history[offset + 3] = 255;
        }

        _historyHead = (head + 1) % _wfHeight;

        // Rebuild the linear buffer from the ring: newest row on top, one
        // source row per destination row. Nothing is interpolated or stretched.
        int newest = (_historyHead - 1 + _wfHeight) % _wfHeight;
        for (int y = 0; y < _wfHeight; y++)
        {
            int sourceRow = (newest - y + _wfHeight) % _wfHeight;
            Buffer.BlockCopy(_history, sourceRow * _wfStride, _pixels, y * _wfStride, _wfStride);
        }

        WritePixelsFull();
    }

    private void UpdateScopeTrace(float[] spectrum)
    {
        if (_scopeTrace is null || _scopeGlow is null || ScopeCanvas.ActualWidth <= 0)
        {
            return;
        }

        double width = ScopeCanvas.ActualWidth;
        double height = ScopeCanvas.ActualHeight;
        int steps = Math.Min(800, Math.Max(2, _wfWidth));
        double columnHz = EffectiveSpan / steps;

        for (int i = 0; i < steps; i++)
        {
            double fraction = (i + 0.5) / steps;
            double f = (fraction - CenterFraction) * EffectiveSpan;
            _traceDb[i] = ColumnDb(spectrum, f, f + columnHz);
        }

        _tracePoints.Clear();
        _glowPoints.Clear();
        for (int i = 0; i < steps; i++)
        {
            // Light detector smoothing for a classic analyser trace; the
            // waterfall itself stays sample-exact and unsmoothed.
            float db = i == 0 || i == steps - 1
                ? _traceDb[i]
                : 0.25f * _traceDb[i - 1] + 0.5f * _traceDb[i] + 0.25f * _traceDb[i + 1];
            float level = Normalized(db);
            double x = (i + 0.5) / steps * width;
            double y = height - 3 - level * (height - 8);
            var point = new Point(x, y);
            _tracePoints.Add(point);
            _glowPoints.Add(point);
        }
    }

    private void DrawGrids()
    {
        DrawGrid(ScopeCanvas, Color.FromArgb(255, 28, 48, 74), true);
        DrawGrid(OverlayCanvas, Color.FromArgb(70, 70, 120, 165), false);
    }

    private void DrawGrid(Canvas canvas, Color color, bool includeHorizontal)
    {
        if (canvas is null || canvas.ActualWidth <= 0 || canvas.ActualHeight <= 0)
        {
            return;
        }

        for (int i = canvas.Children.Count - 1; i >= 0; i--)
        {
            if ((canvas.Children[i] as FrameworkElement)?.Tag?.ToString() == "grid")
            {
                canvas.Children.RemoveAt(i);
            }
        }

        double width = canvas.ActualWidth;
        double height = canvas.ActualHeight;
        Brush brush = new SolidColorBrush(color);
        double step = TickStepHz;
        int maxTick = (int)Math.Floor(EffectiveSpan / (2.0 * step));

        for (int k = -maxTick; k <= maxTick; k++)
        {
            double x = Math.Round(FrequencyToX(k * step, width)) + 0.5;
            if (x < 0 || x > width)
            {
                continue;
            }

            canvas.Children.Insert(0, new Line
            {
                X1 = x, X2 = x, Y1 = 0, Y2 = height,
                Stroke = brush, StrokeThickness = 1, Tag = "grid", IsHitTestVisible = false
            });
        }

        if (!includeHorizontal)
        {
            return;
        }

        for (int i = 1; i < 6; i++)
        {
            double y = Math.Round(height * i / 6.0) + 0.5;
            canvas.Children.Insert(0, new Line
            {
                X1 = 0, X2 = width, Y1 = y, Y2 = y,
                Stroke = brush, StrokeThickness = 1, Tag = "grid", IsHitTestVisible = false
            });
        }
    }

    private void UpdateAxis()
    {
        if (AxisCanvas is null || AxisCanvas.ActualWidth <= 0)
        {
            return;
        }

        AxisCanvas.Children.Clear();
        double width = AxisCanvas.ActualWidth;
        double step = TickStepHz;
        if (GridBadge is not null)
        {
            GridBadge.Text = $"SPECTRUM SCOPE        CENTER        Grid  {step / 1000:0}k/10dB";
        }

        int maxTick = (int)Math.Floor(EffectiveSpan / (2.0 * step));

        for (int k = -maxTick; k <= maxTick; k++)
        {
            double offsetHz = k * step;
            string text = k == 0
                ? FormatFrequency(_frequencyHz)
                : $"{(offsetHz < 0 ? '-' : '+')}{Math.Abs(offsetHz) / 1000:0}k";

            var label = new TextBlock
            {
                Text = text,
                Style = (Style)FindResource("BadgeText"),
                Foreground = (Brush)FindResource("MutedBrush"),
                Width = 74,
                TextAlignment = TextAlignment.Center
            };
            Canvas.SetLeft(label, FrequencyToX(offsetHz, width) - label.Width / 2.0);
            Canvas.SetTop(label, 2);
            AxisCanvas.Children.Add(label);
        }
    }

    private void UpdateCenterLine()
    {
        if (OverlayCanvas is null || CenterLine is null || OverlayCanvas.ActualWidth <= 0)
        {
            return;
        }

        double x = FrequencyToX(0, OverlayCanvas.ActualWidth);
        CenterLine.SetValue(Canvas.LeftProperty, Math.Round(x));
        CenterLine.Height = OverlayCanvas.ActualHeight;
    }

    private void ResetScale()
    {
        _noiseFloorDb = -105f;
        _peakDb = -35f;
        _rangeDb = (float)MinDynamicRangeDb;
        if (_bitmap is not null)
        {
            ClearWaterfall();
            WritePixelsFull();
        }

        UpdateAxis();
        DrawGrids();
    }

    private void SpanCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SpanCombo.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int span))
        {
            _spanHz = span;
            ResetScale();
        }
    }

    private void RefreshCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RefreshCombo.SelectedItem is ComboBoxItem item && double.TryParse(item.Tag?.ToString(), out double fps))
        {
            _refreshFps = fps;
            _scrollAccumMs = 0;
        }
    }

    private void GainDown_Click(object sender, RoutedEventArgs e)
        => GainSlider.Value = Math.Max(GainSlider.Minimum, GainSlider.Value - 0.1);

    private void GainUp_Click(object sender, RoutedEventArgs e)
        => GainSlider.Value = Math.Min(GainSlider.Maximum, GainSlider.Value + 0.1);

    private void SpanCycle_Click(object sender, RoutedEventArgs e)
    {
        int index = SpanCombo.SelectedIndex;
        SpanCombo.SelectedIndex = (index + 1) % SpanCombo.Items.Count;
    }

    private void Hold_Click(object sender, RoutedEventArgs e)
    {
        _hold = !_hold;
        HoldButton.Content = _hold ? "RESUME" : "HOLD";
        StatusText.Text = _hold ? "HOLD" : $"{(_engine.Source == SpectrumSource.Iq ? "IQ" : "AF")} {_frameCount} fr";
    }

    private void Center_Click(object sender, RoutedEventArgs e)
    {
        _centerFixed = !_centerFixed;
        CenterButton.Content = _centerFixed ? "FIX/CENT" : "CENT/FIX";
        UpdateCenterLine();
        UpdateAxis();
        DrawGrids();
    }

    private void Expand_Click(object sender, RoutedEventArgs e)
    {
        _expanded = !_expanded;
        ExpandButton.Content = _expanded ? "NORM" : "EXPD/SET";
        ResetScale();
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (InputCombo.SelectedIndex < 0)
        {
            MessageBox.Show("No audio input device is available.", "Spectrum Scope");
            return;
        }

        _hold = false;
        HoldButton.Content = "HOLD";
        _lastTickMs = 0;
        _scrollAccumMs = 0;
        _clearHistoryPending = false;
        _engine.Start(InputCombo.SelectedIndex);
        CompositionTarget.Rendering += OnRendering;
        _rendering = true;
        StartButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        StatusText.Text = "running";
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _engine.Stop();
        if (_rendering)
        {
            CompositionTarget.Rendering -= OnRendering;
            _rendering = false;
        }

        StartButton.IsEnabled = true;
        StopButton.IsEnabled = false;
        StatusText.Text = "stopped";
    }

    private void ModeLsb_Click(object sender, RoutedEventArgs e) => RequestMode("LSB");

    private void ModeUsb_Click(object sender, RoutedEventArgs e) => RequestMode("USB");

    private void RequestMode(string mode)
    {
        ApplyModeText(mode);
        _clearHistoryPending = true;
        if (_bitmap is not null)
        {
            ClearWaterfall();
            WritePixelsFull();
        }

        _onModeChanged?.Invoke(mode);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void OnRendering(object? sender, EventArgs e) => RenderFrame();

    protected override void OnClosing(CancelEventArgs e)
    {
        _engine.Stop();
        if (_rendering)
        {
            CompositionTarget.Rendering -= OnRendering;
            _rendering = false;
        }

        _clock.Stop();
        if (!_closedInvoked)
        {
            _closedInvoked = true;
            _onClosed?.Invoke();
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _engine.Dispose();
        base.OnClosed(e);
    }
}
