using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace FtxDigitalConsole.Controls;

/// <summary>
/// Standalone, transport-agnostic VFO widget. It owns only UI state; tuning
/// intents are published through TuneRequested / StepRequested so any rig
/// transport (CAT, rigctld, mock) can be wired in without coupling.
/// </summary>
public partial class VfoControl : UserControl, INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<long>? TuneRequested;
    public event EventHandler<long>? StepRequested;

    private DispatcherTimer? _repeatTimer;
    private int _repeatIntervalMs = 140;
    private int _keyDirection;
    private bool _dragging;
    private double _lastX;

    public VfoControl()
    {
        InitializeComponent();
        StripCanvas.Focusable = true;
        Focusable = true;
        Loaded += (_, _) => { UpdateDigitStyles(); UpdateStrip(); };
        StripCanvas.SizeChanged += (_, _) => UpdateStrip();
        UpdateDisplay();
    }

    // ----- dependency properties ------------------------------------------------

    public static readonly DependencyProperty FrequencyHzProperty = DependencyProperty.Register(
        nameof(FrequencyHz), typeof(long), typeof(VfoControl),
        new FrameworkPropertyMetadata(7_106_000L,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((VfoControl)d).OnFrequencyChanged()));

    public long FrequencyHz
    {
        get => (long)GetValue(FrequencyHzProperty);
        set => SetValue(FrequencyHzProperty, value);
    }

    public static readonly DependencyProperty StepHzProperty = DependencyProperty.Register(
        nameof(StepHz), typeof(long), typeof(VfoControl),
        new FrameworkPropertyMetadata(1_000L,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((VfoControl)d).OnStepChanged()));

    public long StepHz
    {
        get => (long)GetValue(StepHzProperty);
        set => SetValue(StepHzProperty, value);
    }

    public static readonly DependencyProperty MinHzProperty = DependencyProperty.Register(
        nameof(MinHz), typeof(long), typeof(VfoControl),
        new FrameworkPropertyMetadata(1_800_000L));

    public long MinHz
    {
        get => (long)GetValue(MinHzProperty);
        set => SetValue(MinHzProperty, value);
    }

    public static readonly DependencyProperty MaxHzProperty = DependencyProperty.Register(
        nameof(MaxHz), typeof(long), typeof(VfoControl),
        new FrameworkPropertyMetadata(30_000_000L));

    public long MaxHz
    {
        get => (long)GetValue(MaxHzProperty);
        set => SetValue(MaxHzProperty, value);
    }

    public static readonly DependencyProperty ModeTextProperty = DependencyProperty.Register(
        nameof(ModeText), typeof(string), typeof(VfoControl),
        new FrameworkPropertyMetadata("USB", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((VfoControl)d).Notify(nameof(ModeText))));

    public string ModeText
    {
        get => (string)GetValue(ModeTextProperty);
        set => SetValue(ModeTextProperty, value);
    }

    public static readonly DependencyProperty ActiveDigitProperty = DependencyProperty.Register(
        nameof(ActiveDigit), typeof(int), typeof(VfoControl),
        new FrameworkPropertyMetadata(1, (d, _) => ((VfoControl)d).UpdateDigitStyles()));

    public int ActiveDigit
    {
        get => (int)GetValue(ActiveDigitProperty);
        set => SetValue(ActiveDigitProperty, value);
    }

    // ----- computed display values ----------------------------------------------

    public string MhzText => (FrequencyHz / 1_000_000).ToString();
    public string KhzText => ((FrequencyHz / 1_000) % 1_000).ToString("D3");
    public string HzText => (FrequencyHz % 1_000).ToString("D3");
    public string StepText => StepHz >= 1_000 ? $"{StepHz / 1_000} kHz" : $"{StepHz} Hz";
    public string BandText => BandFor(FrequencyHz);
    public string FrequencyText => $"{MhzText}.{KhzText}.{HzText}";

    private static string BandFor(long hz) => hz switch
    {
        >= 28_000_000 and < 30_000_000 => "10m",
        >= 24_890_000 and < 25_000_000 => "12m",
        >= 21_000_000 and < 21_450_000 => "15m",
        >= 18_068_000 and < 18_168_000 => "17m",
        >= 14_000_000 and < 14_350_000 => "20m",
        >= 10_100_000 and < 10_150_000 => "30m",
        >= 7_000_000 and < 7_300_000 => "40m",
        >= 3_500_000 and < 4_000_000 => "80m",
        _ => "GEN"
    };

    private void OnFrequencyChanged()
    {
        UpdateDisplay();
        UpdateStrip();
    }

    private void OnStepChanged()
    {
        Notify(nameof(StepText));
        UpdateDigitStyles();
        UpdateStrip();
    }

    private void UpdateDisplay()
    {
        Notify(nameof(MhzText));
        Notify(nameof(KhzText));
        Notify(nameof(HzText));
        Notify(nameof(BandText));
        Notify(nameof(FrequencyText));
    }

    private void UpdateDigitStyles()
    {
        if (!IsLoaded)
        {
            return;
        }

        Style active = (Style)FindResource("FreqDigitActive");
        Style normal = (Style)FindResource("FreqDigit");
        MhzBlock.Style = ActiveDigit == 0 ? active : normal;
        KhzBlock.Style = ActiveDigit == 1 ? active : normal;
        HzBlock.Style = ActiveDigit == 2 ? active : normal;
    }

    private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    // ----- tuning intents --------------------------------------------------------

    private void ApplyTune(long targetHz)
    {
        long clamped = Math.Clamp(targetHz, MinHz, MaxHz);
        if (clamped == FrequencyHz)
        {
            return;
        }

        FrequencyHz = clamped;          // UI state (two-way bound)
        TuneRequested?.Invoke(this, clamped); // transport hook
    }

    private void ApplyStep(long step)
    {
        StepHz = step;
        StepRequested?.Invoke(this, step);
    }

    private long EffectiveStep()
    {
        if (Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl))
        {
            return 10_000;
        }

        if (Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt))
        {
            return 100_000;
        }

        if (Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift))
        {
            return 1;
        }

        return StepHz;
    }

    // ----- mouse -----------------------------------------------------------------

    private void Strip_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        Focus();
        ApplyTune(FrequencyHz + Math.Sign(e.Delta) * EffectiveStep());
        e.Handled = true;
    }

    private void Strip_MouseDown(object sender, MouseButtonEventArgs e)
    {
        Keyboard.Focus(StripCanvas);
        _dragging = true;
        _lastX = e.GetPosition(StripCanvas).X;
        StripCanvas.CaptureMouse();
        e.Handled = true;
    }

    private void Strip_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        double x = e.GetPosition(StripCanvas).X;
        double deltaPixels = x - _lastX;
        _lastX = x;

        // Direct tracking: ~5 px per step, rounded to whole steps.
        long steps = (long)Math.Round(-deltaPixels / 5.0);
        if (steps != 0)
        {
            ApplyTune(FrequencyHz + steps * StepHz);
        }
    }

    private void Strip_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _dragging = false;
        if (StripCanvas.IsMouseCaptured)
        {
            StripCanvas.ReleaseMouseCapture();
        }
    }

    private void Strip_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_dragging && !StripCanvas.IsMouseCaptured)
        {
            _dragging = false;
        }
    }

    private void Digit_Click(object sender, MouseButtonEventArgs e)
    {
        int digit = int.Parse((string)((TextBlock)sender).Tag);
        ActiveDigit = digit;
        ApplyStep(digit switch { 0 => 10_000, 1 => 1_000, _ => 100 });
        Focus();
        e.Handled = true;
    }

    private void Step_Click(object sender, RoutedEventArgs e)
    {
        long step = long.Parse((string)((Button)sender).Tag);
        ActiveDigit = step switch { >= 10_000 => 0, >= 1_000 => 1, _ => 2 };
        ApplyStep(step);
        e.Handled = true;
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        long frequency = long.Parse((string)((Button)sender).Tag);
        ApplyTune(frequency);
        e.Handled = true;
    }

    // ----- keyboard with hold-to-repeat / acceleration ---------------------------

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.OriginalSource is TextBox)
        {
            return;
        }

        if (e.Key is not (Key.Left or Key.Right))
        {
            return;
        }

        _keyDirection = e.Key == Key.Right ? 1 : -1;
        ApplyTune(FrequencyHz + _keyDirection * EffectiveStep());
        StartRepeat();
        e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key is Key.Left or Key.Right)
        {
            StopRepeat();
        }
    }

    private void StartRepeat()
    {
        StopRepeat();
        _repeatIntervalMs = 140;
        _repeatTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_repeatIntervalMs) };
        _repeatTimer.Tick += (_, _) =>
        {
            ApplyTune(FrequencyHz + _keyDirection * EffectiveStep());
            _repeatIntervalMs = Math.Max(35, _repeatIntervalMs - 12);
            if (_repeatTimer is not null)
            {
                _repeatTimer.Interval = TimeSpan.FromMilliseconds(_repeatIntervalMs);
            }
        };
        _repeatTimer.Start();
    }

    private void StopRepeat()
    {
        _repeatTimer?.Stop();
        _repeatTimer = null;
    }

    // ----- tuning strip rendering -------------------------------------------------

    private void UpdateStrip()
    {
        if (StripCanvas is null || StripCanvas.ActualWidth <= 0)
        {
            return;
        }

        StripCanvas.Children.Clear();
        double width = StripCanvas.ActualWidth;
        double height = StripCanvas.ActualHeight;
        long step = Math.Max(StepHz, 1);
        double span = Math.Max(step * 30, 20_000); // Hz visible across the whole strip
        double pixelsPerHz = (width / 2) / span;

        Brush minor = new SolidColorBrush(Color.FromArgb(255, 42, 53, 80));
        Brush major = new SolidColorBrush(Color.FromArgb(255, 110, 125, 155));
        Brush labelBrush = new SolidColorBrush(Color.FromArgb(255, 139, 152, 169));

        for (int k = -200; k <= 200; k++)
        {
            double x = width / 2 + k * step * pixelsPerHz;
            if (x < 0 || x > width)
            {
                continue;
            }

            bool isMajor = k % 5 == 0;
            Line tick = new()
            {
                X1 = x, X2 = x,
                Y1 = height - (isMajor ? 24 : 14),
                Y2 = height - 8,
                Stroke = isMajor ? major : minor,
                StrokeThickness = isMajor ? 1.5 : 1,
                IsHitTestVisible = false
            };
            StripCanvas.Children.Add(tick);

            if (isMajor && k % 10 == 0)
            {
                long markerHz = FrequencyHz + k * step;
                TextBlock label = new()
                {
                    Text = $"{markerHz / 1_000_000.0:F3}",
                    FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
                    FontSize = 9,
                    Foreground = labelBrush,
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(label, Math.Clamp(x - 18, 0, width - 40));
                Canvas.SetTop(label, 8);
                StripCanvas.Children.Add(label);
            }
        }
    }
}
