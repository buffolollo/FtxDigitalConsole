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
/// Attached properties for Tx message active state tracking.
/// </summary>
public static class TxMessageProperties
{
    public static readonly DependencyProperty IsActiveTxProperty =
        DependencyProperty.RegisterAttached("IsActiveTx", typeof(bool), typeof(TxMessageProperties),
            new PropertyMetadata(false));

    public static readonly DependencyProperty IsManualSelectProperty =
        DependencyProperty.RegisterAttached("IsManualSelect", typeof(bool), typeof(TxMessageProperties),
            new PropertyMetadata(false));

    public static bool GetIsActiveTx(DependencyObject obj) => (bool)obj.GetValue(IsActiveTxProperty);
    public static void SetIsActiveTx(DependencyObject obj, bool value) => obj.SetValue(IsActiveTxProperty, value);

    public static bool GetIsManualSelect(DependencyObject obj) => (bool)obj.GetValue(IsManualSelectProperty);
    public static void SetIsManualSelect(DependencyObject obj, bool value) => obj.SetValue(IsManualSelectProperty, value);
}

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

    private string QsoState
    {
        get => _qsoState;
        set
        {
            if (_qsoState != value)
            {
                var stackTrace = new System.Diagnostics.StackTrace(true);
                var frame = stackTrace.GetFrame(1);
                var caller = frame?.GetMethod()?.Name ?? "unknown";
                var line = frame?.GetFileLineNumber() ?? 0;
                AppendLog($"QSO_STATE_CHANGE: {_qsoState} -> {value} (from {caller}:{line})");
                _qsoState = value;
            }
        }
    }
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
        if (!_txEnabled)
        {
            AppendLog($"AutoSeq: TX not enabled, ignoring decode");
            return;
        }
        if (AutoSeqCheck.IsChecked != true)
        {
            AppendLog($"AutoSeq: AutoSeq checkbox not checked, ignoring decode");
            return;
        }

        // TIME SLOT FILTER: Only process decodes from the current or immediately previous slot
        // This prevents responding to stale decodes from wrong time slots
        if (decode.SlotStartUtc != default)
        {
            double slotAgeSec = (DateTime.UtcNow - decode.SlotStartUtc).TotalSeconds;
            double slotSec = Protocol == Ft8Protocol.Ft8 ? 15.0 : 7.5;
            double cycleSec = slotSec * 2.0;
            if (slotAgeSec > cycleSec + 2.0) // Allow 2 seconds grace period
            {
                AppendLog($"AutoSeq: Ignoring stale decode (age {slotAgeSec:F1}s > {cycleSec + 2.0}s): {decode.Message}");
                return;
            }
        }

        string msg = decode.Message.ToUpperInvariant();
        AppendLog($"AutoSeq: Processing decode: {msg} | State: {QsoState} | DX: {DxCallText.Text} | MyCall: {MyCall}");

        // Ignore our own CQ transmissions picked up by the receiver (loopback).
        if (msg.StartsWith($"CQ {MyCall}"))
        {
            AppendLog($"AutoSeq: Ignoring own CQ loopback");
            return;
        }

        string[] words = msg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 3)
        {
            AppendLog($"AutoSeq: Message too short (< 3 words): {msg}");
            return;
        }

        try
        {
            string my = MyCall;
            string dx = DxCallText.Text.Trim().ToUpperInvariant();

            // If no DX call set yet, try to extract from this message (reply to our CQ)
            if (dx.Length == 0)
            {
                dx = ExtractCall(msg, my);
                if (dx.Length > 0)
                {
                    AppendLog($"AutoSeq: Extracted DX call from reply: {dx}");
                    DxCallText.Text = dx;
                    DxGridText.Text = ExtractGrid(msg) ?? string.Empty;
                    GenerateStandardMessages();
                }
                else
                {
                    AppendLog($"AutoSeq: Could not extract DX call from: {msg}");
                }
            }

            // Verify this message is relevant to our QSO
            if (dx.Length == 0)
            {
                AppendLog($"AutoSeq: No DX call set, cannot process");
                return;
            }
            if (!msg.Contains(my))
            {
                AppendLog($"AutoSeq: Message doesn't contain my call ({my}): {msg}");
                return;
            }

            // In CALLING state: allow messages from NEW stations replying to our CQ
            // They won't contain the old DX call, but that's OK - we'll switch to them
            bool isNewCaller = QsoState == "CALLING" && !msg.Contains(dx) && msg.Contains(my);
            if (isNewCaller)
            {
                // Extract the new DX call from this reply to our CQ
                string newDx = ExtractCall(msg, my);
                if (newDx.Length > 0 && newDx != dx)
                {
                    AppendLog($"AutoSeq: New station {newDx} replying to CQ (was {dx}) - switching DX call");
                    dx = newDx;
                    DxCallText.Text = dx;
                    DxGridText.Text = ExtractGrid(msg) ?? string.Empty;
                    GenerateStandardMessages();
                }
            }
            else if (!msg.Contains(dx))
            {
                // Normal case: message must contain current DX call
                AppendLog($"AutoSeq: Message doesn't contain DX call ({dx}): {msg}");
                return;
            }

            string last = words[^1];
            bool plainReport = System.Text.RegularExpressions.Regex.IsMatch(last, @"^[+-]\d{2}$");
            bool rogerReport = last.StartsWith('R') && System.Text.RegularExpressions.Regex.IsMatch(last, @"R[+-]\d{2}");
            bool rr73 = last is "RR73" or "RRR";
            bool signoff = last == "73";
            bool grid = System.Text.RegularExpressions.Regex.IsMatch(last, @"^[A-R]{2}\d{2}([A-X]{2})?$");

            AppendLog($"AutoSeq: Last word='{last}' plainReport={plainReport} rogerReport={rogerReport} rr73={rr73} signoff={signoff} grid={grid} | State={QsoState}");

            bool stateChanged = false;
            string? nextTx = null;

            // Log state before transition for diagnostics
            string stateBefore = QsoState;

            switch (QsoState)
        {
            case "CALLING" when grid || plainReport:
                // Station replied to our CQ with grid or report
                DxGridText.Text = grid ? last : DxGridText.Text.Trim().ToUpperInvariant();
                GenerateStandardMessages();
                nextTx = Tx2Text.Text.Trim(); // send our report to the caller
                QsoState = "REPORT";
                stateChanged = true;
                AppendLog($"AutoSeq: CALLING -> REPORT, will send report: {nextTx}");
                SetNextTx(nextTx, 1); // Tx2 index = 1
                break;
            case "REPLIED" when plainReport:
                // We sent grid, they sent report
                ReportText.Text = last;
                GenerateStandardMessages();
                nextTx = Tx3Text.Text.Trim(); // R+report
                QsoState = "ROGER_REPORT";
                stateChanged = true;
                AppendLog($"AutoSeq: REPLIED -> ROGER_REPORT, will send R+report: {nextTx}");
                SetNextTx(nextTx, 2); // Tx3 index = 2
                break;
            case "REPORT" when plainReport:
            case "ROGER_REPORT" when rogerReport:
                // They acknowledged our report
                ReportText.Text = last.TrimStart('R');
                GenerateStandardMessages();
                nextTx = Tx4Text.Text.Trim(); // RR73
                QsoState = "ROGERS";
                stateChanged = true;
                AppendLog($"AutoSeq: REPORT/ROGER_REPORT -> ROGERS, will send RR73: {nextTx}");
                SetNextTx(nextTx, 3); // Tx4 index = 3
                break;
            case "ROGERS" when rr73 || rogerReport || signoff:
                // They sent RR73/RRR/73
                nextTx = Tx5Text.Text.Trim(); // 73
                QsoState = "SIGNOFF";
                stateChanged = true;
                AppendLog($"AutoSeq: ROGERS -> SIGNOFF, will send 73: {nextTx}");
                SetNextTx(nextTx, 4); // Tx5 index = 4
                break;
            case "SIGNOFF" when signoff || rr73:
                // QSO complete
                QsoState = "COMPLETE";
                AppendLog($"QSO complete with {dx} - resuming CQ.");
                QsoState = "CALLING";
                GenerateStandardMessages(); // Generate CQ message FIRST (needs dx to be non-empty for proper CQ)
                DxCallText.Text = string.Empty; // NOW clear DX call for next QSO
                DxGridText.Text = string.Empty;
                nextTx = Tx6Text.Text.Trim(); // CQ
                stateChanged = true;
                AppendLog($"AutoSeq: SIGNOFF -> CALLING, will send CQ: {nextTx}");
                SetNextTx(nextTx, 5); // Tx6 index = 5 (CQ)
                break;
            default:
                AppendLog($"AutoSeq: No state transition for state={QsoState} last={last}");
                break;
        }

        // Log state transition result
        if (stateBefore != QsoState)
        {
            AppendLog($"AutoSeq: STATE CHANGE {stateBefore} -> {QsoState} | nextTxIdx={_nextTxMsgIndex} | msg={nextTx}");
        }
        else if (!stateChanged && QsoState != "IDLE" && QsoState != "COMPLETE")
        {
            AppendLog($"AutoSeq: NO TRANSITION in state {QsoState} for last='{last}' (grid={grid} report={plainReport} roger={rogerReport} rr73={rr73} signoff={signoff})");
        }

        if (stateChanged && !string.IsNullOrWhiteSpace(nextTx))
        {
            SetNextTx(nextTx);
        }

        QsoStatusText.Text = $"DX: {dx}  State: {QsoState}";
    }
    catch (Exception ex)
    {
        AppendLog($"AutoSeq: EXCEPTION - {ex.Message}");
    }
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
            // Do NOT change _qsoState here - state is managed by FollowSequence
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

        QsoStatusText.Text = $"DX: {dx}  State: {QsoState}";
    }

    private static string FormatReport(string text)
    {
        if (!int.TryParse(text, out int snr)) return "-10";
        return snr.ToString("+00;-00;+00");
    }

    /// <summary>Choose the message for the next transmit slot. The TX loop
    /// picks it up automatically; no per-message task is created.</summary>
    private void SetNextTx(string message, int msgIndex = -1)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        _nextTxMessage = message.Trim();
        _nextTxMsgIndex = msgIndex;
        if (!_txEnabled) AppendLog("Enable TX to send the next message.");
    }

    /// <summary>Returns tuple of (message, index) for the current state.</summary>
    private (string message, int index) GetMessageForState()
    {
        if (QsoState is "IDLE" or "CALLING" or "COMPLETE" || string.IsNullOrEmpty(_tx1Msg))
            return (_cqMsg, 5); // Tx6 = CQ

        return QsoState switch
        {
            "REPLIED" => (_tx1Msg, 0),
            "REPORT" => (_tx2Msg, 1),
            "ROGER_REPORT" => (_tx3Msg, 2),
            "ROGERS" => (_tx4Msg, 3),
            "SIGNOFF" => (_tx5Msg, 4),
            _ => (_cqMsg, 5)
        };
    }

    private string MessageForState()
    {
        return GetMessageForState().message;
    }

    // Track the next message index for UI indicator
    private int _nextTxMsgIndex = 5; // Default to CQ (Tx6)

    /// <summary>Continuous WSJT-X-style loop: transmit in one slot, listen in
    /// the next. While idle it repeats CQ; QSO states select the reply message.
    /// 
    /// CRITICAL: TX is synchronized to UTC slot boundaries.
    /// FT8: even slots (0, 2, 4...) at 00, 30 seconds; odd slots (1, 3, 5...) at 15, 45 seconds.
    /// FT4: even slots at 00, 15 seconds; odd slots at 7.5, 22.5 seconds.
    /// Transmission starts at slot boundary + guard time for PTT/audio latency.
    /// </summary>
    private void StartTxLoop()
    {
        StopTxLoop();
        Ft8Protocol protocol = Protocol;
        int deviceIndex = OutputCombo.SelectedIndex < 0 ? _outputIndex : OutputCombo.SelectedIndex;
        double slotMs = protocol == Ft8Protocol.Ft8 ? 15000.0 : 7500.0;
        double cycleMs = 2.0 * slotMs;

        // PTT latency (CAT command to RF on) ~ 100-200ms
        const double PttLatencyMs = 150.0;

        // Calculate leading silence for the CQ message (typical longest message)
        // This is the time from audio start to actual signal start
        double leadingSilenceSec = Ft8Transmitter.GetLeadingSilenceSeconds(_cqMsg, protocol);
        double leadingSilenceMs = leadingSilenceSec * 1000.0;

        _txLoopCts = new CancellationTokenSource();
        CancellationToken token = _txLoopCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    // Align so SIGNAL starts at the NEXT even slot boundary.
                    double nowMs = DateTime.UtcNow.TimeOfDay.TotalMilliseconds;

                    // Time until next even slot boundary (TX slot start)
                    double cycleOffset = nowMs % cycleMs;
                    double timeToNextEvenSlot = cycleMs - cycleOffset;
                    
                    // Audio must start BEFORE the boundary to account for leading silence + PTT latency
                    double audioStartOffsetMs = timeToNextEvenSlot - leadingSilenceMs - PttLatencyMs;
                    
                    // If we're already past the ideal audio start time, aim for the NEXT cycle
                    if (audioStartOffsetMs < 50.0) // Need at least 50ms to schedule
                    {
                        audioStartOffsetMs += cycleMs;
                    }

                    await Task.Delay((int)audioStartOffsetMs, token);
                    if (token.IsCancellationRequested) return;

                    // CRITICAL: Capture the TX decision on the UI thread where state is fresh.
                    // This avoids race conditions between decode processing (UI thread) and TX scheduling (background thread).
                    (string message, int msgIndex, bool isManual) txDecision = await DispatchAsync(() =>
                    {
                        if (_manualTxOverride >= 0)
                        {
                            return (GetTxMessage(_manualTxOverride), _manualTxOverride, true);
                        }
                        else
                        {
                            var (msg, idx) = GetMessageForState();
                            // Diagnostic: log what state we see and what message we'll send
                            AppendLog($"TX_LOOP: QsoState={QsoState} _nextTxMsgIndex={_nextTxMsgIndex} -> sending idx={idx} msg='{msg}'");
                            
                            // Safety: if we're about to send CQ but there's an active DX call and we're not in IDLE, something is wrong
                            if (idx == 5 && DxCallText.Text.Trim().Length > 0 && QsoState != "IDLE" && QsoState != "COMPLETE")
                            {
                                AppendLog($"TX_LOOP: WARNING - sending CQ (idx=5) but DX call={DxCallText.Text} state={QsoState}. Forcing recovery.");
                                // Try to recover by using the correct message for current state
                                var (recoveryMsg, recoveryIdx) = GetMessageForState();
                                if (recoveryIdx != 5)
                                {
                                    msg = recoveryMsg;
                                    idx = recoveryIdx;
                                    AppendLog($"TX_LOOP: Recovered -> idx={idx} msg='{msg}'");
                                }
                            }
                            
                            return (msg, idx, false);
                        }
                    });
                    
                    if (token.IsCancellationRequested) return;

                    string message = txDecision.message;
                    int msgIndex = txDecision.msgIndex;
                    bool isManual = txDecision.isManual;

                    if (string.IsNullOrWhiteSpace(message)) message = _cqMsg;
                    _nextTxMessage = null;

                    // Update UI: show active message (pulsing glow)
                    Dispatch(() => 
                    { 
                        UpdateActiveTxIndicator(msgIndex, isManual);
                        StatusText.Text = $"TX: {message}"; 
                        AppendLog($"Auto TX: {message}"); 
                    });
                    
                    _transmitter.Transmit(message, protocol, deviceIndex);
                    
                    if (token.IsCancellationRequested) return;
                    
                    // Clear active indicator after TX
                    Dispatch(() => 
                    { 
                        UpdateActiveTxIndicator(-1);
                        StatusText.Text = "TX ready (listening)"; 
                    });
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Dispatch(() => AppendLog($"TX error: {ex.Message}")); }
        });
    }

    /// <summary>Execute a function on the UI thread and return its result.</summary>
    private Task<T> DispatchAsync<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>();
        Dispatch(() =>
        {
            try { tcs.SetResult(func()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    private void StopTxLoop()
    {
        CancellationTokenSource? cts = _txLoopCts;
        _txLoopCts = null;
        if (cts is null) return;
        cts.Cancel();
        cts.Dispose();
        Dispatch(() => UpdateActiveTxIndicator(-1));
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
        SetNextTx(Tx1Text.Text.Trim(), 0); // Tx1 index = 0 (grid reply when answering a CQ)
        QsoState = "REPLIED";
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
            _manualTxOverride = -1; // Clear manual override when enabling TX
            EnableTxButton.Content = "TX ENABLED";
            StatusText.Text = "TX loop starting";
            if (DxCallText.Text.Trim().Length == 0) 
            {
                QsoState = "CALLING";
                _nextTxMessage = Tx6Text.Text.Trim();
                _nextTxMsgIndex = 5; // CQ
            }
            else
            {
                _nextTxMessage = Tx1Text.Text.Trim();
                _nextTxMsgIndex = 0; // Grid reply
            }
            StartTxLoop();
            AppendLog("Auto TX enabled - CQ every other slot, listening in between.");
        }
        else
        {
            _txEnabled = false;
            _manualTxOverride = -1;
            EnableTxButton.Content = "ENABLE TX";
            StopTxLoop();
            _transmitter.Stop();
            StatusText.Text = "stopped";
            // Clear all active indicators
            UpdateActiveTxIndicator(-1);
        }
    }

    private void HaltTx_Click(object sender, RoutedEventArgs e)
    {
        StopTxLoop();
        _transmitter.Stop();
        _txEnabled = false;
        _manualTxOverride = -1;
        EnableTxButton.Content = "ENABLE TX";
        StatusText.Text = "TX halted";
        UpdateActiveTxIndicator(-1);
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

    // Tx Message Selector event handlers
    private void TxSelector_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is int msgIndex)
        {
            // Manual selection overrides auto-seq
            _manualTxOverride = msgIndex;
            TxMessageProperties.SetIsManualSelect(rb, true);
            AppendLog($"Manual TX select: Tx{msgIndex + 1} ({GetTxMessage(msgIndex)})");
        }
    }

    private void TxSelector_Unchecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb)
        {
            TxMessageProperties.SetIsManualSelect(rb, false);
        }
    }

    // Track manual TX override (-1 = none / auto-seq active)
    private int _manualTxOverride = -1;

    private string GetTxMessage(int index)
    {
        return index switch
        {
            0 => Tx1Text.Text,
            1 => Tx2Text.Text,
            2 => Tx3Text.Text,
            3 => Tx4Text.Text,
            4 => Tx5Text.Text,
            5 => Tx6Text.Text,
            _ => string.Empty
        };
    }

    /// <summary>Update UI to show which Tx message is currently active/queued.</summary>
    private void UpdateActiveTxIndicator(int activeIndex, bool isManual = false)
    {
        // Clear all active states
        var selectors = new[] { Tx1Selector, Tx2Selector, Tx3Selector, Tx4Selector, Tx5Selector, Tx6Selector };
        var textBoxes = new[] { Tx1Text, Tx2Text, Tx3Text, Tx4Text, Tx5Text, Tx6Text };

        for (int i = 0; i < selectors.Length; i++)
        {
            bool isActive = (i == activeIndex);
            TxMessageProperties.SetIsActiveTx(selectors[i], isActive);
            TxMessageProperties.SetIsActiveTx(textBoxes[i], isActive);
            selectors[i].IsChecked = isActive;
            
            if (isActive)
            {
                TxMessageProperties.SetIsManualSelect(selectors[i], isManual);
            }
        }
    }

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