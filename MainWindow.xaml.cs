using System.Windows;
using FtxDigitalConsole.ViewModels;

namespace FtxDigitalConsole;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window
{
    private WaterfallWindow? _waterfall;

    public MainWindow()
    {
        InitializeComponent();

        MainViewModel viewModel = new();
        DataContext = viewModel;

        Vfo.TuneRequested += (_, hz) => viewModel.TuneFromUi(hz);
        Vfo.StepRequested += (_, step) => viewModel.SetStep(step);

        viewModel.OpenWaterfallRequested = () =>
        {
            if (_waterfall is not null)
            {
                _waterfall.Activate();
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
            });
            _waterfall = window;
            window.Show();
        };
    }
}
