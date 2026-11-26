using System.ComponentModel;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace MeetingTranscriber.App.Views;

public sealed partial class MeetingListView : Page
{
    public MeetingListView()
    {
        ViewModel = App.GetService<MeetingListViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelChanged;
    }

    public MeetingListViewModel ViewModel { get; }

    public static Style Surface(CardSurface surface) => (Style)Application.Current.Resources[surface switch
    {
        CardSurface.Decision => "WaitingOnADecisionCard",
        CardSurface.Lost => "SomethingIsLostCard",
        _ => "Card",
    }];

    public string SearchLabel(bool searching) => (searching ? "Meetings_CloseTheSearch".GetLocalized() : "Meetings_SearchTheMeetings".GetLocalized());

    public string SearchGlyph(bool searching) => searching ? "" : "";

    public string ExpandLabel(bool expanded) => (expanded ? "Meetings_BringTheMeetingsBackDown".GetLocalized() : "Meetings_OpenTheMeetingsWhole".GetLocalized());

    public string ExpandGlyph(bool expanded) => expanded ? "" : "";

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MeetingListViewModel.IsSearching) && ViewModel.IsSearching)
        {
            DispatcherQueue.TryEnqueue(() => SearchBox.Focus(FocusState.Programmatic));
        }
    }

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            ViewModel.CloseSearchCommand.Execute(null);
        }
    }
}
