using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FtxDigitalConsole.Audio;
using FtxDigitalConsole.Digital;

namespace FtxDigitalConsole;

/// <summary>
/// WSJT-X-style FT8/FT4 transceiver page: two decode panes, standard message
/// generation, transmit scheduling, PTT and follow-up reply sequencing.
/// </summary>
public partial class DigitalModeWindow : Window
{
    private const double RxHalfWidthHz = 750.0;

    private readonly DigitalModeEngine _engine = new();
    private readonly Ft8Transmitter _transmitter = new();
    private readonly ObservableCollection<Ft8DecodeResult> _decodes = new();
    private readonly ObservableCollection<Ft8DecodeResult> _rxDecodes = new();
    private readonly Action? _onClosed;
    private readonly Func<bool>? _canTransmit;
    private readonly Action? _forceUsb;
    private readonly int _outputIndex;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<string> _log = new();
    private readonly HashSet<int> _seenDecodes = new();
    private bool _closedInvoked;
    private bool _txEnabled;
    private long _frequencyHz;
    private double _rxCenterHz = 1500.0;
    private string _qsoState = "IDLE";
    private long _slotCount;
    private double _lastInputDb = -120;
    private volatile string? _nextTxMessage;
    private CancellationTokenSource? _txLoopCts;
    // UI-thread mirrors so the TX loop never touches WPF controls.
    private string _cqMsg = string.Empty;
    private string _tx1Msg = string.Empty;
    private string _tx2Msg = string.Empty;
    private string _tx3Msg = string.Empty;
    private string _tx4Msg = string.Empty;
    private string _tx5Msg = string.Empty;

    public DigitalModeWindow(int inputIndex, int outputIndex, long frequencyHz, string mode,
        Action? onClosed, Action<bool>? setPtt, Func<bool>? canTransmit = null,
        Action? forceUsb = null, string myCall = "", string myGrid = "")
    {
        InitializeComponent();
        _onClosed = onClosed;
        _canTransmit = canTransmit;
        _forceUsb = forceUsb;
        _outputIndex = outputIndex;
        _frequencyHz = frequencyHz;

        FreqText.Text = FormatFrequency(frequencyHz);
        ModeText.Text = "FT8";

        foreach (string name in AudioEngine.InputDevices()) InputCombo.Items.Add(name);
        InputCombo.SelectedIndex = InputCombo.Items.Count == 0
            ? -1 : Math.Clamp(inputIndex, 0, InputCombo.Items.Count - 1);

        foreach (string name in AudioEngine.OutputDevices()) OutputCombo.Items.Add(name);
        OutputCombo.SelectedIndex = OutputCombo.Items.Count == 0
            ? -1 : Math.Clamp(outputIndex, 0, OutputCombo.Items.Count - 1);

        DecodeGrid.ItemsSource = _decodes;
        RxGrid.ItemsSource = _rxDecodes;
        BuildFilterBar();

        // PTT must be asserted on the UI thread (CAT state updates WPF bindings).
        _transmitter.Ptt = on => Dispatch(() => setPtt?.Invoke(on));
        _transmitter.Log = AppendLog;

        _engine.SetUiDispatcher(action => Dispatcher.Invoke(action));
        _engine.DecodesReady += OnDecodes;
        _engine.Log += AppendLog;
        _engine.SlotInfo += (slot, count, rms, peak) =>
        {
            _slotCount = slot;
            _lastInputDb = rms;
            UpdateDecodeCount();
            AppendLog($"Slot {slot}: {count} decode(s), input {rms:F1} dBFS, peak {peak:F0} Hz");
        };

        _clock.Tick += (_, _) =>
        {
            DateTime utc = DateTime.UtcNow;
            ClockText.Text = utc.ToString("HH:mm:ss");
            UtcClock.Text = utc.ToString("yyyy MMM dd    HH:mm:ss");
        };
        DateTime now = DateTime.UtcNow;
        ClockText.Text = now.ToString("HH:mm:ss");
        UtcClock.Text = now.ToString("yyyy MMM dd    HH:mm:ss");
        _clock.Start();

        MyCallText.Text = (myCall ?? string.Empty).Trim().ToUpperInvariant();
        MyGridText.Text = (myGrid ?? string.Empty).Trim().ToUpperInvariant();
        GenerateStandardMessages();
        AppendLog($"FT8/FT4 transceiver ready. Operator: {MyCall} {MyGrid} (from config.json).");
        _forceUsb?.Invoke(); // FT8/FT4 are USB on every band
        AppendLog("Digital mode: USB forced (FT8/FT4 are always USB).");
    }

    private static string FormatFrequency(long hz)
        => $"{hz / 1_000_000}.{(hz / 1_000) % 1_000:D3}.{hz % 1_000:D3}";

    private Ft8Protocol Protocol
        => (ModeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "FT4"
            ? Ft8Protocol.Ft4 : Ft8Protocol.Ft8;

    private string MyCall => MyCallText.Text.Trim().ToUpperInvariant();
    private string MyGrid => MyGridText.Text.Trim().ToUpperInvariant();

    private void Dispatch(Action action)
    {
        if (Dispatcher.CheckAccess()) action();
        else Dispatcher.Invoke(action);
    }

    // ---------- receive panes -------------------------------------------------

    private void BuildFilterBar()
    {
        foreach (string label in new[] { "ALL", "500", "1000", "1500", "2000", "2500", "3000", "3500" })
        {
            Button button = new()
            {
                Content = label,
                Style = (Style)FindResource("CompactGhost"),
                Width = label == "ALL" ? 56 : 62,
                Margin = new Thickness(0, 0, 5, 0),
                Tag = label
            };
            button.Click += Filter_Click;
            FilterBar.Children.Add(button);
        }
    }

    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        if (HoldRxCheck.IsChecked == true) return;

        string label = (string)((Button)sender).Tag;
        RxFilterText.Text = label == "ALL" ? "ALL" : $"{label} Hz";
        _rxCenterHz = label == "ALL" ? double.NaN
            : double.TryParse(label, out double center) ? center : 1500.0;
        RefreshRxPane();
    }

    private void RefreshRxPane()
    {
        _rxDecodes.Clear();
        foreach (Ft8DecodeResult item in _decodes)
            if (MatchesRxFilter(item)) _rxDecodes.Add(item);
        ScrollToBottom(RxGrid, _rxDecodes.Count);
    }

    private bool MatchesRxFilter(Ft8DecodeResult item)
        => double.IsNaN(_rxCenterHz) || Math.Abs(item.OffsetHz - _rxCenterHz) <= RxHalfWidthHz;

    private void OnDecodes(IReadOnlyList<Ft8DecodeResult> results)
    {
        foreach (Ft8DecodeResult result in results)
        {
            result.HasMyCall = result.Message.ToUpperInvariant().Contains(MyCall);
            _decodes.Add(result);
            if (MatchesRxFilter(result)) _rxDecodes.Add(result);
            int hash = HashCode.Combine(result.Message, result.OffsetHz, result.ReceivedAt.Date);
            if (_seenDecodes.Add(hash)) FollowSequence(result);
        }

        while (_decodes.Count > 500)
        {
            Ft8DecodeResult removed = _decodes[0];
            _decodes.RemoveAt(0);
            if (MatchesRxFilter(removed) && _rxDecodes.Count > 0) _rxDecodes.RemoveAt(0);
        }

        if (AutoScrollCheck.IsChecked == true)
        {
            ScrollToBottom(DecodeGrid, _decodes.Count);
            ScrollToBottom(RxGrid, _rxDecodes.Count);
        }

        UpdateDecodeCount();
        AppendLog($"{results.Count} decode(s): {string.Join(" | ", results.Select(r => r.Message))}");
    }

    private void UpdateDecodeCount()
        => DecodeCountText.Text = $"{_decodes.Count} decodes / {_rxDecodes.Count} in Rx | slot {_slotCount} {_lastInputDb:F0} dB";

    private static void ScrollToBottom(DataGrid grid, int count)
    {
        if (count > 0) grid.ScrollIntoView(grid.Items[count - 1]);
    }

    private void FollowSequence(Ft8DecodeResult decode)
    {
        if (!_txEnabled || AutoSeqCheck.IsChecked != true) return;

        string msg = decode.Message.ToUpperInvariant();
        // Ignore our own CQ transmissions picked up by the receiver.
        if (msg.StartsWith($"CQ {MyCall}")) return;
        string[] words = msg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 3) return;

        string my = MyCall;
        string dx = DxCallText.Text.Trim().ToUpperInvariant();
        if (dx.Length == 0)
        {
            dx = ExtractCall(msg, my);
            if (dx.Length > 0)
            {
                DxCallText.Text = dx;
                DxGridText.Text = ExtractGrid(msg) ?? string.Empty;
                GenerateStandardMessages();
            }
        }

        if (dx.Length == 0 || !msg.Contains(my) || !msg.Contains(dx)) return;

        string last = words[^1];
        bool plainReport = System.Text.RegularExpressions.Regex.IsMatch(last, @"^[+-]\d{2}$");
        bool rogerReport = last.StartsWith('R') && System.Text.RegularExpressions.Regex.IsMatch(last, @"R[+-]\d{2}");
        bool rr73 = last is "RR73" or "RRR";
        bool signoff = last == "73";
        bool grid = System.Text.RegularExpressions.Regex.IsMatch(last, @"^[A-R]{2}\d{2}([A-X]{2})?$");

        switch (_qsoState)
        {
            case "CALLING" when grid || plainReport:
                DxGridText.Text = grid ? last : DxGridText.Text.Trim().ToUpperInvariant();
                GenerateStandardMessages();
                SetNextTx(Tx2Text.Text.Trim()); // send our report to the caller
                _qsoState = "REPORT";
                break;
            case "REPLIED" when plainReport:
                ReportText.Text = last;
                GenerateStandardMessages();
                SetNextTx(Tx3Text.Text.Trim());
                _qsoState = "ROGER_REPORT";
                break;
            case "REPORT" when plainReport:
            case "ROGER_REPORT" when rogerReport:
                ReportText.Text = last.TrimStart('R');
                GenerateStandardMessages();
                SetNextTx(Tx4Text.Text.Trim());
                _qsoState = "ROGERS";
                break;
            case "ROGERS" when rr73 || rogerReport || signoff:
                SetNextTx(Tx5Text.Text.Trim());
                _qsoState = "SIGNOFF";
                break;
            case "SIGNOFF" when signoff || rr73:
                _qsoState = "COMPLETE";
                AppendLog($"QSO complete with {dx} - resuming CQ.");
                DxCallText.Text = string.Empty;
                DxGridText.Text = string.Empty;
                _qsoState = "CALLING";
                GenerateStandardMessages();
                SetNextTx(Tx6Text.Text.Trim());
                QsoStatusText.Text = "CQ: resumed";
                break;
        }

        QsoStatusText.Text = $"DX: {dx}  State: {_qsoState}";
    }

    private static string? ExtractGrid(string msg)
        => System.Text.RegularExpressions.Regex.Match(msg.ToUpperInvariant(), @"\b[A-R]{2}\d{2}([A-X]{2})?\b").Value is { Length: >= 4 } g ? g : null;

    // ---------- transmission --------------------------------------------------

    private void GenerateStandardMessages()
    {
        // WSJT-X 77-bit standard messages (FT8/FT4): the DX call comes first.
        string my = MyCall.Length > 0 ? MyCall : "N0CALL";
        string grid = MyGrid.Length >= 4 ? MyGrid[..4] : (MyGrid.Length > 0 ? MyGrid : "AA00"); // 77-bit messages hold 4 grid chars
        if (MyCall.Length == 0 || MyGrid.Length == 0)
            AppendLog("Set your callsign and grid in the main window Operator fields.");
        string dx = DxCallText.Text.Trim().ToUpperInvariant();
        string report = FormatReport(ReportText.Text.Trim());

        Tx6Text.Text = $"CQ {my} {grid}";
        if (dx.Length == 0)
        {
            Tx1Text.Text = Tx6Text.Text;
            Tx2Text.Text = Tx3Text.Text = Tx4Text.Text = Tx5Text.Text = string.Empty;
            _cqMsg = Tx6Text.Text.Trim();
            _tx1Msg = _tx2Msg = _tx3Msg = _tx4Msg = _tx5Msg = string.Empty;
            QsoStatusText.Text = "CQ: None";
            _qsoState = "IDLE";
            return;
        }

        Tx1Text.Text = $"{dx} {my} {grid}";      // grid reply when answering a CQ
        Tx2Text.Text = $"{dx} {my} {report}";    // signal report when calling CQ
        Tx3Text.Text = $"{dx} {my} R{report}";   // R report (no space after R)
        Tx4Text.Text = $"{dx} {my} RR73";        // or RRR for FT8 if preferred
        Tx5Text.Text = $"{dx} {my} 73";

        // Mirror for the background TX loop.
        _cqMsg = Tx6Text.Text.Trim();
        _tx1Msg = Tx1Text.Text.Trim();
        _tx2Msg = Tx2Text.Text.Trim();
        _tx3Msg = Tx3Text.Text.Trim();
        _tx4Msg = Tx4Text.Text.Trim();
        _tx5Msg = Tx5Text.Text.Trim();

        QsoStatusText.Text = $"DX: {dx}  State: {_qsoState}";
    }

    private static string FormatReport(string text)
    {
        if (!int.TryParse(text, out int snr)) return "-10";
        return snr.ToString("+00;-00;+00");
    }

    /// <summary>Choose the message for the next transmit slot. The TX loop
    /// picks it up automatically; no per-message task is created.</summary>
    private void SetNextTx(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        _nextTxMessage = message.Trim();
        if (!_txEnabled) AppendLog("Enable TX to send the next message.");
    }

    private string MessageForState()
    {
        if (_qsoState is "IDLE" or "CALLING" or "COMPLETE" || string.IsNullOrEmpty(_tx1Msg))
            return _cqMsg; // CQ

        return _qsoState switch
        {
            "REPLIED" => _tx1Msg,
            "REPORT" => _tx2Msg,
            "ROGER_REPORT" => _tx3Msg,
            "ROGERS" => _tx4Msg,
            "SIGNOFF" => _tx5Msg,
            _ => _cqMsg
        };
    }

    /// <summary>Continuous WSJT-X-style loop: transmit in one slot, listen in
    /// the next. While idle it repeats CQ; QSO states select the reply message.</summary>
    private void StartTxLoop()
    {
        StopTxLoop();
        Ft8Protocol protocol = Protocol;
        int deviceIndex = OutputCombo.SelectedIndex < 0 ? _outputIndex : OutputCombo.SelectedIndex;
        double slotMs = protocol == Ft8Protocol.Ft8 ? 15000.0 : 7500.0;
        double cycleMs = 2.0 * slotMs;

        _txLoopCts = new CancellationTokenSource();
        CancellationToken token = _txLoopCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    // Align to the start of an even slot, with a small guard.
                    double nowMs = DateTime.UtcNow.TimeOfDay.TotalMilliseconds;
                    double delay = cycleMs - (nowMs % cycleMs) + 250.0;
                    if (delay < 1000.0) delay += cycleMs;
                    await Task.Delay((int)delay, token);
                    if (token.IsCancellationRequested) return;

                    string message = _nextTxMessage ?? MessageForState();
                    if (string.IsNullOrWhiteSpace(message)) message = _cqMsg;
                    _nextTxMessage = null;

                    Dispatch(() => { StatusText.Text = $"TX: {message}"; AppendLog($"Auto TX: {message}"); });
                    _transmitter.Transmit(message, protocol, deviceIndex);
                    if (token.IsCancellationRequested) return;
                    Dispatch(() => StatusText.Text = "TX ready (listening)");
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Dispatch(() => AppendLog($"TX error: {ex.Message}")); }
        });
    }

    private void StopTxLoop()
    {
        CancellationTokenSource? cts = _txLoopCts;
        _txLoopCts = null;
        if (cts is null) return;
        cts.Cancel();
        cts.Dispose();
    }

    private void ReplyToDecode(Ft8DecodeResult? decode)
    {
        if (decode is null) return;

        string msg = decode.Message.ToUpperInvariant();
        string dx = ExtractCall(msg, MyCall);
        if (dx.Length == 0 || dx == MyCall) return;

        DxCallText.Text = dx;
        DxGridText.Text = ExtractGrid(decode.Message) ?? string.Empty;
        GenerateStandardMessages();
        SetNextTx(Tx1Text.Text.Trim()); // grid reply when answering a CQ
        _qsoState = "REPLIED";
        QsoStatusText.Text = $"DX: {dx}  State: REPLIED";
    }

    private static string ExtractCall(string message, string myCall)
    {
        var parts = message.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (string part in parts)
        {
            string call = part.Trim('<', '>');
            if (call == myCall || call is "CQ" or "CQDX" or "DE" or "QRZ" or "RR73" or "RRR" or "73") continue;
            if (call.Length >= 3 && call.Any(char.IsDigit) && call.All(c => char.IsLetterOrDigit(c) || c == '/' || c == '-'))
                return call;
            if (System.Text.RegularExpressions.Regex.IsMatch(call, @"^\d{3,4}$")) continue; // CQ modifier
        }
        return string.Empty;
    }

    private void AppendLog(string line)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatch(() => AppendLog(line));
            return;
        }

        _log.Add($"[{DateTime.UtcNow:HH:mm:ss}] {line}");
        while (_log.Count > 100) _log.RemoveAt(0);
        LogText.Text = string.Join(Environment.NewLine, _log);
        LogText.ScrollToEnd();
    }

    // ---------- UI handlers ---------------------------------------------------

    private void ModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ModeText.Text = (ModeCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "FT8";
        if (_engine.IsRunning) AppendLog("Mode change takes effect on the next START.");
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (InputCombo.SelectedIndex < 0) { MessageBox.Show("No audio input device.", "FT8 / FT4"); return; }
        _forceUsb?.Invoke(); // keep USB even if the main window changed band/mode
        _engine.Start(InputCombo.SelectedIndex, Protocol, _frequencyHz);
        StartButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        StatusText.Text = $"decoding {ModeText.Text}";
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _engine.Stop();
        StartButton.IsEnabled = true;
        StopButton.IsEnabled = false;
        StatusText.Text = "stopped";
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _decodes.Clear();
        _rxDecodes.Clear();
        UpdateDecodeCount();
    }

    private void Generate_Click(object sender, RoutedEventArgs e) => GenerateStandardMessages();

    private void EnableTx_Click(object sender, RoutedEventArgs e)
    {
        if (!_txEnabled)
        {
            if (_canTransmit?.Invoke() == false)
            {
                AppendLog("ARM TX on the main window before enabling transmission.");
                return;
            }
            _txEnabled = true;
            EnableTxButton.Content = "TX ENABLED";
            StatusText.Text = "TX loop starting";
            if (DxCallText.Text.Trim().Length == 0) _qsoState = "CALLING";
            _nextTxMessage = DxCallText.Text.Trim().Length == 0 ? Tx6Text.Text.Trim() : Tx1Text.Text.Trim();
            StartTxLoop();
            AppendLog("Auto TX enabled - CQ every other slot, listening in between.");
        }
        else
        {
            _txEnabled = false;
            EnableTxButton.Content = "ENABLE TX";
            StopTxLoop();
            _transmitter.Stop();
            StatusText.Text = "stopped";
        }
    }

    private void HaltTx_Click(object sender, RoutedEventArgs e)
    {
        StopTxLoop();
        _transmitter.Stop();
        _txEnabled = false;
        EnableTxButton.Content = "ENABLE TX";
        StatusText.Text = "TX halted";
        AppendLog("TX halted.");
    }

    private void Reply_Click(object sender, RoutedEventArgs e)
    {
        Ft8DecodeResult? selected = DecodeGrid.SelectedItem as Ft8DecodeResult ?? RxGrid.SelectedItem as Ft8DecodeResult;
        ReplyToDecode(selected);
    }

    private void DecodeGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        DataGrid grid = (DataGrid)sender;
        ReplyToDecode(grid.SelectedItem as Ft8DecodeResult);
    }

    public void UpdateFrequency(long hz)
    {
        _frequencyHz = hz;
        FreqText.Text = FormatFrequency(hz);
    }

    public void UpdateMode(string mode) { /* FT8/FT4 selection is local */ }

    /// <summary>Apply operator identity changes from the main window config.</summary>
    public void UpdateOperator(string call, string grid)
    {
        MyCallText.Text = (call ?? string.Empty).Trim().ToUpperInvariant();
        MyGridText.Text = (grid ?? string.Empty).Trim().ToUpperInvariant();
        GenerateStandardMessages();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        StopTxLoop();
        _transmitter.Stop();
        _engine.Stop();
        _clock.Stop();
        if (!_closedInvoked) { _closedInvoked = true; _onClosed?.Invoke(); }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _transmitter.Dispose();
        _engine.Dispose();
        base.OnClosed(e);
    }
}
