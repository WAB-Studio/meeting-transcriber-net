using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace MeetingTranscriber.App.Views;

public sealed partial class SettingsView : Page
{
    private LabelRow? _dragged;

    public SettingsView()
    {
        ViewModel = App.GetService<SettingsViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
        Loaded += (_, _) => Sections.SelectedItem ??= Sections.MenuItems[(int)ViewModel.Section];
    }

    public SettingsViewModel ViewModel { get; }

    private void OnSectionChosen(NavigationView sender, NavigationViewSelectionChangedEventArgs args) =>
        ViewModel.Section = Enum.Parse<SettingsSection>((string)((FrameworkElement)args.SelectedItem).Tag);

    private void OnLabelDragStarting(object sender, DragItemsStartingEventArgs e)
    {
        _dragged = e.Items[0] as LabelRow;
        e.Cancel = _dragged is not { IsSaved: true };
        e.Data.RequestedOperation = DataPackageOperation.Move;
    }

    // A drag dropped outside the list, or called off, must not leave the row to a later drop.
    private void OnLabelDragCompleted(ListViewBase sender, DragItemsCompletedEventArgs args) => _dragged = null;

    private void OnLabelDragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = _dragged is null ? DataPackageOperation.None : DataPackageOperation.Move;
        e.Handled = true;
    }

    // A drop on a row is handled there, so the list sees only drops outside every row.
    private async void OnLabelDroppedOnARow(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_dragged is { } dragged && ((FrameworkElement)sender).DataContext is LabelRow { Id: { } inside })
        {
            _dragged = null;
            await ViewModel.Labels.MoveAsync(dragged, inside);
        }
    }

    private async void OnLabelDroppedOnTheList(object sender, DragEventArgs e)
    {
        if (_dragged is { } dragged)
        {
            _dragged = null;
            await ViewModel.Labels.MoveAsync(dragged, null);
        }
    }

    private void OnLabelKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.F2 && (e.OriginalSource as FrameworkElement)?.DataContext is LabelRow { IsSaved: true, IsEditing: false } row)
        {
            e.Handled = true;
            ViewModel.Labels.RenameCommand.Execute(row);
        }
    }

    // Not while the name is being edited: a double click there selects a word.
    private void OnLabelDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is LabelRow { IsSaved: true, IsEditing: false } row)
        {
            ViewModel.Labels.RenameCommand.Execute(row);
        }
    }

    private void OnLabelPointerEntered(object sender, RoutedEventArgs e) => ShowAddInside(sender, 1);

    private void OnLabelPointerExited(object sender, RoutedEventArgs e) => ShowAddInside(sender, 0);

    private static void ShowAddInside(object row, double opacity) => ((UIElement)((FrameworkElement)row).FindName("AddInside")).Opacity = opacity;

    private void OnNamingLoaded(object sender, RoutedEventArgs e)
    {
        var naming = (TextBox)sender;
        naming.Focus(FocusState.Programmatic);
        naming.SelectAll();
    }

    private void OnNamingKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var row = (LabelRow)((FrameworkElement)sender).DataContext;
        if (e.Key is VirtualKey.Enter)
        {
            e.Handled = true;
            ViewModel.Labels.Save(row);
        }
        else if (e.Key is VirtualKey.Escape)
        {
            e.Handled = true;
            ViewModel.Labels.Cancel(row);
        }
    }

    // Clicking away keeps what was typed, as renaming a file does.
    private void OnNamingLostFocus(object sender, RoutedEventArgs e) =>
        ViewModel.Labels.Save((LabelRow)((FrameworkElement)sender).DataContext);
}
