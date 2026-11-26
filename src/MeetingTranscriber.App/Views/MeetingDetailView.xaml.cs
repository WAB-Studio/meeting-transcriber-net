using CommunityToolkit.Mvvm.Messaging;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;

using Windows.System;

namespace MeetingTranscriber.App.Views;

public sealed partial class MeetingDetailView : Page
{
    private const double MarkWidth = 2;

    private bool _pointerIsOverTheVolume;
    private bool _volumeIsBeingDragged;

    public MeetingDetailView()
    {
        ViewModel = App.GetService<MeetingDetailViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
        App.GetService<IMessenger>().Register<MeetingDetailView, LanguageChosen>(this, (view, _) => view.ReadIn());

        ViewModel.Player.PropertyChanged += (_, changed) =>
        {
            if (changed.PropertyName == nameof(PlayerViewModel.Marks))
            {
                DrawTheMarks();
            }
        };

        VolumeSlider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => DragTheVolume(true)), true);
        VolumeSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => DragTheVolume(false)), true);
        VolumeSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => DragTheVolume(false)), true);
    }

    public MeetingDetailViewModel ViewModel { get; }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => CorrectionPill.Dismiss();

    private void ReadIn()
    {
        Bindings.Update();
        ViewModel.Refresh();
    }

    private void OnRename(object sender, RoutedEventArgs e)
    {
        ViewModel.StartRenaming();
        NameBox.UpdateLayout();
        _ = NameBox.Focus(FocusState.Programmatic);
        NameBox.SelectAll();
    }

    private void OnNameLeft(object sender, RoutedEventArgs e) => ViewModel.FinishRenaming();

    private void OnNameKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Enter)
        {
            e.Handled = true;
            ViewModel.FinishRenaming();
        }
        else if (e.Key is VirtualKey.Escape)
        {
            e.Handled = true;
            ViewModel.CancelRenaming();
        }
    }

    private void OnTrackResized(object sender, SizeChangedEventArgs e) => DrawTheMarks();

    private void DrawTheMarks()
    {
        Marks.Children.Clear();
        var run = Math.Max(0, Marks.ActualWidth - MarkWidth);

        foreach (var at in ViewModel.Player.Marks)
        {
            var mark = new Rectangle { Style = (Style)Root.Resources["ACitationOnTheTrack"], Width = MarkWidth };
            Canvas.SetLeft(mark, at * run);
            Marks.Children.Add(mark);
        }
    }

    private void OnVolumeAreaEntered(object sender, PointerRoutedEventArgs e)
    {
        _pointerIsOverTheVolume = true;
        ShowTheVolume();
    }

    private void OnVolumeAreaExited(object sender, PointerRoutedEventArgs e)
    {
        _pointerIsOverTheVolume = false;
        ShowTheVolume();
    }

    private void OnVolumeFocusChanged(object sender, RoutedEventArgs e) => ShowTheVolume();

    private void DragTheVolume(bool dragged)
    {
        _volumeIsBeingDragged = dragged;
        ShowTheVolume();
    }

    private void ShowTheVolume()
    {
        var open = _pointerIsOverTheVolume || _volumeIsBeingDragged || HasTheKeyboard(VolumeSlider) || HasTheKeyboard(VolumeButton);

        if (open != AnimationHelper.IsShowing(VolumeSlider))
        {
            AnimationHelper.Widen(VolumeSlider, open);
        }
    }

    private static bool HasTheKeyboard(Control control) => control.FocusState is FocusState.Keyboard or FocusState.Programmatic;
}
