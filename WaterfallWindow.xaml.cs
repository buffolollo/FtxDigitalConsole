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
/// time scrolls downward, and the refresh cadence is user-selectable.
/// </summary>
public partial class WaterfallWindow : Window
{
    private readonly WaterfallEngine _engine = new();
    private readonly Action? _onClosed;
    private readonly int _width = 1000;
    private readonly int _height = 460;
    private readonly byte[] _paletteR = new byte[256];
    private readonly byte[] _paletteG = new byte[256];
    private readonly byte[] _paletteB = new byte[256];
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _renderTimer = new();

    private WriteableBitmap? _bitmap;
    private byte[] _pixels = Array.Empty<byte>();
    private Polyline? _scopeTrace;
    private int _stride;
    private double _spanHz = 3_000;
    private double _gain = 0.9;
    private bool _hold;
    private bool _expanded;
    private bool _centerFixed;
    private bool _closedInvoked;
    private double _refreshFps = 30;
    private float[]? _pendingSpectrum;
    private int _frameCount;
    private float _noiseFloorDb = -90f;
    private float _peakDb = -30f;

    public WaterfallWindow(int inputIndex, long frequencyHz, string mode, Action? onClosed)
    {
        InitializeComponent();
        _onClosed = onClosed;
        BuildPalette();

        FreqText.Text = FormatFrequency(frequencyHz);
        ModeText.Text = string.IsNullOrWhiteSpace(mode) ? "USB" : mode.ToUpperInvariant();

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
            GainSlider.ToolTip = $"{_gain:F1}x";
        };

        _clock.Tick += (_, _) => ClockText.Text = DateTime.Now.ToString("HH:mm");
        ClockText.Text = DateTime.Now.ToString("HH:mm");
        _clock.Start();

        _renderTimer.Interval = TimeSpan.FromMilliseconds(1000.0 / _refreshFps);
        _renderTimer.Tick += (_, _) => RenderFrame();

        _engine.SpectrumReady += OnSpectrum;
        Loaded += (_, _) =>
        {
            BuildBitmap();
            UpdateAxis();
            UpdateCenterLine();
            DrawGrids();
            OverlayCanvas.SizeChanged += (_, _) => { UpdateCenterLine(); DrawGrids(); };
            ScopeCanvas.SizeChanged += (_, _) => { UpdateAxis(); DrawGrids(); };
        };
    }

    private static string FormatFrequency(long hz)
        => $"{hz / 1_000_000}.{(hz / 1_000) % 1_000:D3}.{hz % 1_000:D3}";

    private double EffectiveSpan => _spanHz * (_expanded ? 2.0 : 1.0);

    private void BuildPalette()
    {
        double[] stops = { 0.0, 0.22, 0.45, 0.62, 0.80, 0.92, 1.0 };
        (byte r, byte g, byte b)[] colors =
        {
            (5, 9, 32), (16, 44, 150), (36, 108, 225),
            (60, 190, 230), (245, 205, 70), (255, 110, 35), (255, 255, 255)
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

    private void BuildBitmap()
    {
        _bitmap = new WriteableBitmap(_width, _height, 96, 96, PixelFormats.Bgra32, null);
        _stride = _width * 4;
        _pixels = new byte[_stride * _height];
        for (int i = 0; i < _pixels.Length; i += 4)
        {
            _pixels[i] = 36;     // B
            _pixels[i + 1] = 10; // G
            _pixels[i + 2] = 6;  // R
            _pixels[i + 3] = 255;
        }

        WaterfallImage.Source = _bitmap;
        _bitmap.WritePixels(new Int32Rect(0, 0, _width, _height), _pixels, _stride, 0);

        _scopeTrace = new Polyline
        {
            Stroke = new SolidColorBrush(Color.FromArgb(255, 70, 255, 120)),
            StrokeThickness = 1.6,
            IsHitTestVisible = false
        };
        ScopeCanvas.Children.Add(_scopeTrace);
    }

    /// <summary>Rolling AGC: noise floor and signal peak are tracked per frame.</summary>
    private void UpdateAgc(float[] spectrum)
    {
        if (spectrum.Length < 8)
        {
            return;
        }

        float[] sorted = (float[])spectrum.Clone();
        Array.Sort(sorted);
        float noise = sorted[(int)(sorted.Length * 0.50)];
        float peak = sorted[(int)(sorted.Length * 0.99)];

        _noiseFloorDb = _noiseFloorDb * 0.9f + noise * 0.1f;
        _peakDb = _peakDb * 0.9f + peak * 0.1f;
        if (_peakDb - _noiseFloorDb < 35f)
        {
            _peakDb = _noiseFloorDb + 35f;
        }
    }

    private float SampleDb(float[] spectrum, double frequencyHz)
    {
        if (spectrum.Length == 0)
        {
            return -140f;
        }

        double bin = frequencyHz / _engine.BinWidthHz;
        int low = (int)Math.Floor(bin);
        int high = Math.Min(low + 1, spectrum.Length - 1);
        low = Math.Clamp(low, 0, spectrum.Length - 1);
        double fraction = Math.Clamp(bin - low, 0, 1);
        return (float)(spectrum[low] * (1 - fraction) + spectrum[high] * fraction);
    }

    private float Normalized(float db)
        => Math.Clamp((db - _noiseFloorDb) / (_peakDb - _noiseFloorDb), 0f, 1f);

    private void OnSpectrum(float[] spectrum) => _pendingSpectrum = spectrum;

    private void RenderFrame()
    {
        if (_hold || _bitmap is null || _pixels.Length == 0)
        {
            return;
        }

        float[] current = _pendingSpectrum ?? Array.Empty<float>();
        double span = EffectiveSpan;
        UpdateAgc(current);

        // Scroll all rows down by one; newest line goes on top.
        for (int y = _height - 1; y >= 1; y--)
        {
            Buffer.BlockCopy(_pixels, (y - 1) * _stride, _pixels, y * _stride, _stride);
        }

        for (int x = 0; x < _width; x++)
        {
            double frequency = x / (double)(_width - 1) * span;
            float normalized = Normalized(SampleDb(current, frequency));
            int paletteIndex = (int)Math.Clamp(normalized * _gain * 255f, 0f, 255f);
            int offset = x * 4;
            _pixels[offset] = _paletteB[paletteIndex];
            _pixels[offset + 1] = _paletteG[paletteIndex];
            _pixels[offset + 2] = _paletteR[paletteIndex];
            _pixels[offset + 3] = 255;
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, _width, _height), _pixels, _stride, 0);
        UpdateScopeTrace(current, span);
        _frameCount++;
        StatusText.Text = $"{_frameCount} fr";
    }

    private void UpdateScopeTrace(float[] spectrum, double span)
    {
        if (_scopeTrace is null || ScopeCanvas.ActualWidth <= 0)
        {
            return;
        }

        double canvasWidth = ScopeCanvas.ActualWidth;
        double canvasHeight = ScopeCanvas.ActualHeight;
        PointCollection points = new();
        int steps = Math.Min(400, _width);

        for (int i = 0; i < steps; i++)
        {
            double fraction = i / (double)(steps - 1);
            float normalized = Normalized(SampleDb(spectrum, fraction * span));
            double x = fraction * canvasWidth;
            double y = canvasHeight - 4 - Math.Clamp(normalized * _gain, 0f, 1f) * (canvasHeight - 10);
            points.Add(new Point(x, y));
        }

        _scopeTrace.Points = points;
    }

    private void DrawGrids()
    {
        DrawGrid(ScopeCanvas, Color.FromArgb(255, 30, 52, 76), true);
        DrawGrid(OverlayCanvas, Color.FromArgb(90, 40, 66, 96), false);
    }

    private static void DrawGrid(Canvas canvas, Color color, bool includeHorizontal)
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

        for (int i = 1; i < 8; i++)
        {
            double x = width * i / 8.0;
            canvas.Children.Add(new Line
            {
                X1 = x, X2 = x, Y1 = 0, Y2 = height,
                Stroke = brush, StrokeThickness = 1, Tag = "grid", IsHitTestVisible = false
            });
        }

        if (!includeHorizontal)
        {
            return;
        }

        for (int i = 1; i < 4; i++)
        {
            double y = height * i / 4.0;
            canvas.Children.Add(new Line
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
        double spanKhz = EffectiveSpan / 1000.0;

        for (int i = 0; i <= 8; i++)
        {
            double fraction = i / 8.0;
            double offsetKhz = -spanKhz / 2.0 + spanKhz * fraction;
            TextBlock label = new()
            {
                Text = $"{offsetKhz:0.0}k",
                Style = (Style)FindResource("BadgeText"),
                Foreground = (Brush)FindResource("MutedBrush")
            };
            Canvas.SetLeft(label, Math.Clamp(fraction * width - 10, 4, width - 40));
            Canvas.SetTop(label, 3);
            AxisCanvas.Children.Add(label);
        }
    }

    private void UpdateCenterLine()
    {
        if (OverlayCanvas is null || CenterLine is null || OverlayCanvas.ActualWidth <= 0)
        {
            return;
        }

        double x = _centerFixed ? OverlayCanvas.ActualWidth * 0.25 : OverlayCanvas.ActualWidth / 2.0;
        CenterLine.SetValue(Canvas.LeftProperty, x);
        CenterLine.Height = OverlayCanvas.ActualHeight;
    }

    private void SpanCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SpanCombo.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int span))
        {
            _spanHz = span;
            _noiseFloorDb = -90f;
            _peakDb = -30f;
            UpdateAxis();
        }
    }

    private void RefreshCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RefreshCombo.SelectedItem is ComboBoxItem item && double.TryParse(item.Tag?.ToString(), out double fps))
        {
            _refreshFps = fps;
            _renderTimer.Interval = TimeSpan.FromMilliseconds(1000.0 / fps);
            if (_engine.IsRunning)
            {
                _renderTimer.Stop();
                _renderTimer.Start();
            }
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
        StatusText.Text = _hold ? "HOLD" : $"{_frameCount} fr";
    }

    private void Center_Click(object sender, RoutedEventArgs e)
    {
        _centerFixed = !_centerFixed;
        CenterButton.Content = _centerFixed ? "FIX/CENT" : "CENT/FIX";
        UpdateCenterLine();
    }

    private void Expand_Click(object sender, RoutedEventArgs e)
    {
        _expanded = !_expanded;
        ExpandButton.Content = _expanded ? "NORM" : "EXPD/SET";
        _noiseFloorDb = -90f;
        _peakDb = -30f;
        UpdateAxis();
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
        _engine.Start(InputCombo.SelectedIndex);
        _renderTimer.Start();
        StartButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        StatusText.Text = "running";
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _engine.Stop();
        _renderTimer.Stop();
        StartButton.IsEnabled = true;
        StopButton.IsEnabled = false;
        StatusText.Text = "stopped";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        _engine.Stop();
        _renderTimer.Stop();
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
