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
