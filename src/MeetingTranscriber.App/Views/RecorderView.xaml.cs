using MeetingTranscriber.Presentation;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class RecorderView : UserControl
{
    private bool _travel;

    public RecorderView()
    {
        ViewModel = App.GetService<RecorderViewModel>();
        InitializeComponent();

        foreach (var notice in new[] { OthersStopped, OthersMoved, MineStopped, MineMoved, OthersSentNothing })
        {
            notice.RegisterPropertyChangedCallback(TextBlock.TextProperty, (line, _) =>
                FrameworkElementAutomationPeer.FromElement((UIElement)line)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
        }

        ViewModel.PropertyChanged += (_, _) =>
        {
            Place(Card, ViewModel.IsCardShown);
            Place(Strip, ViewModel.IsStripShown);
        };
    }

    public RecorderViewModel ViewModel { get; }

    public void Show(bool hasTheRoom, bool travel)
    {
        _travel = travel;
        ViewModel.HasTheRoom = hasTheRoom;
    }

    public void ReadIn()
    {
        Bindings.Update();
        ViewModel.ReadIn();
    }

    private void Place(FrameworkElement element, bool showing)
    {
        if (showing == AnimationHelper.IsShowing(element))
        {
            return;
        }

        if (_travel)
        {
            AnimationHelper.ArriveOrLeave(element, showing, Move.Travelling);
        }
        else
        {
            AnimationHelper.Put(element, showing);
        }
    }
}
