using CommunityToolkit.Mvvm.Messaging;

using System.ComponentModel;

using MeetingTranscriber.Presentation;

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
        App.GetService<IMessenger>().Register<MeetingListView, LanguageChosen>(this, (view, _) => view.ReadIn());
        ViewModel.PropertyChanged += OnViewModelChanged;
    }

    public MeetingListViewModel ViewModel { get; }

    public static Style Surface(CardSurface surface) => (Style)Application.Current.Resources[surface switch
    {
        CardSurface.Decision => "WaitingOnADecisionCard",
        CardSurface.Lost => "SomethingIsLostCard",
        _ => "Card",
    }];

    public string SearchLabel(bool searching) => Ui.Say(searching ? UiTexts.CloseTheSearch : UiTexts.SearchTheMeetings);

    public string SearchGlyph(bool searching) => searching ? "" : "";

    public string ExpandLabel(bool expanded) => Ui.Say(expanded ? UiTexts.BringTheMeetingsBackDown : UiTexts.OpenTheMeetingsWhole);

    public string ExpandGlyph(bool expanded) => expanded ? "" : "";

    private void ReadIn()
    {
        Bindings.Update();
        ViewModel.Reload();
    }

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
