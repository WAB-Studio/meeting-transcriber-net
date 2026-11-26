using MeetingTranscriber.Recording;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Controls;

public sealed partial class ChannelStrip : UserControl
{
    private const double WhenItsSourceDied = 0.62;

    public event EventHandler<int>? Chose;

    public event EventHandler? Opening;

    private bool _filling;

    private bool _wantsAnAnswer;

    private readonly Style _theStyleItHad;

    public ChannelStrip()
    {
        InitializeComponent();
        _theStyleItHad = Picker.Style;
    }

    public string Identity
    {
        get => AutomationProperties.GetAutomationId(Picker);
        set
        {
            AutomationProperties.SetAutomationId(Picker, value);
            AutomationProperties.SetAutomationId(Role, value + "Role");
        }
    }

    public bool PickerIsLive
    {
        get => Picker.IsEnabled;
        set => Picker.IsEnabled = value;
    }

    public Style? StyleWantingAnAnswer { get; set; }

    public bool WantsAnAnswer
    {
        get => _wantsAnAnswer;
        set
        {
            if (value == _wantsAnAnswer || StyleWantingAnAnswer is not { } wanting)
            {
                return;
            }

            _wantsAnAnswer = value;
            Picker.Style = value ? wanting : _theStyleItHad;
        }
    }

    public void Open() => Picker.IsDropDownOpen = true;

    public string LoudnessSaid
    {
        get => Meter.LoudnessSaid;
        set => Meter.LoudnessSaid = value;
    }

    public string LoudestSoFarSaid
    {
        get => Meter.LoudestSoFarSaid;
        set => Meter.LoudestSoFarSaid = value;
    }

    public void Describe(string role, string picker)
    {
        Role.Text = role;
        Meter.ChannelName = role;

        AutomationProperties.SetName(Picker, picker);
        Picker.PlaceholderText = picker;
    }

    public void Offer(IReadOnlyList<string> offered, int chosen)
    {
        ArgumentNullException.ThrowIfNull(offered);

        _filling = true;
        try
        {
            Picker.ItemsSource = offered;
            Picker.SelectedIndex = chosen;
        }
        finally
        {
            _filling = false;
        }
    }

    public float? Show(ChannelReading? reading, bool noSignal)
    {
        Meter.Show(reading, noSignal);
        Opacity = reading is { Stopped: true } ? WhenItsSourceDied : 1;
        return Meter.LoudestSoFar;
    }

    public void ForgetTheLoudestMoment() => Meter.ForgetTheLoudestMoment();

    private void OnOpened(object? sender, object e) => Opening?.Invoke(this, EventArgs.Empty);

    private void OnChosen(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || Picker.SelectedIndex < 0)
        {
            return;
        }

        Chose?.Invoke(this, Picker.SelectedIndex);
    }
}
