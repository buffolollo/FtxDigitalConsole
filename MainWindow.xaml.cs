using System.Windows;
using FtxDigitalConsole.ViewModels;

namespace FtxDigitalConsole;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window
{
    private WaterfallWindow? _waterfall;
    private DigitalModeWindow? _digital;

    public MainWindow()
    {
        InitializeComponent();

        MainViewModel viewModel = new();
        DataContext = viewModel;

        Vfo.TuneRequested += (_, hz) => viewModel.TuneFromUi(hz);
        Vfo.StepRequested += (_, step) => viewModel.SetStep(step);
        viewModel.FrequencyChanged += hz =>
        {
            _waterfall?.UpdateFrequency(hz);
            _digital?.UpdateFrequency(hz);
        };
        viewModel.ModeChanged += mode =>
        {
            _waterfall?.UpdateMode(mode);
            _digital?.UpdateMode(mode);
        };
        viewModel.OperatorChanged += (call, grid) => _digital?.UpdateOperator(call, grid);
        Closing += (_, _) => viewModel.Dispose();

        viewModel.OpenWaterfallRequested = () =>
        {
            if (_waterfall is not null)
            {
                _waterfall.Activate();
                return;
            }

            if (_digital is not null)
            {
                MessageBox.Show("Close the FT8/FT4 decoder before opening the spectrum scope.", "Spectrum Scope");
                return;
            }

            bool resumeMonitor = viewModel.SuspendMonitorForWaterfall();
            WaterfallWindow window = new(viewModel.SelectedInput, viewModel.FrequencyHz, viewModel.Mode, () =>
            {
                _waterfall = null;
                if (resumeMonitor)
                {
                    viewModel.ResumeMonitorAfterWaterfall();
                }
            }, mode => viewModel.SetModeManually(mode));
            _waterfall = window;
            window.Show();
        };

        viewModel.OpenDigitalModeRequested = () =>
        {
            if (_digital is not null)
            {
                _digital.Activate();
                return;
            }

            if (_waterfall is not null)
            {
                MessageBox.Show("Close the spectrum scope before opening the FT8/FT4 decoder.", "FT8 / FT4 Decoder");
                return;
            }

            bool resumeMonitor = viewModel.SuspendMonitorForWaterfall();
            DigitalModeWindow window = new(viewModel.SelectedInput, viewModel.SelectedOutput,
                viewModel.FrequencyHz, viewModel.Mode, () =>
                {
                    _digital = null;
                    if (resumeMonitor)
                    {
                        viewModel.ResumeMonitorAfterWaterfall();
                    }
                }, on => viewModel.SetPttForDigital(on), () => viewModel.IsTxArmed,
                () => viewModel.ForceUsbForDigital(), viewModel.MyCall, viewModel.MyGrid);
            _digital = window;
            window.Show();
        };
    }
}
