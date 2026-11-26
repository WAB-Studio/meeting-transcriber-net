using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Presentation;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class RecorderView : UserControl
{
    public RecorderView()
    {
        ViewModel = App.GetService<RecorderViewModel>();
        InitializeComponent();

        foreach (var notice in new[] { OthersStopped, OthersMoved, MineStopped, MineMoved, OthersSentNothing })
        {
            notice.RegisterPropertyChangedCallback(TextBlock.TextProperty, (line, _) =>
                FrameworkElementAutomationPeer.FromElement((UIElement)line)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
        }

        App.GetService<IMessenger>().Register<RecorderView, LanguageChosen>(this, (view, _) => view.ReadIn());
        ViewModel.PropertyChanged += (_, _) =>
        {
            Place(Card, ViewModel.IsCardShown);
            Place(Strip, ViewModel.IsStripShown);
        };
    }

    public RecorderViewModel ViewModel { get; }

    private void ReadIn()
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

        if (ViewModel.Travels)
        {
            AnimationHelper.ArriveOrLeave(element, showing, Move.Travelling);
        }
        else
        {
            AnimationHelper.Put(element, showing);
        }
    }
}
