using MeetingTranscriber.Presentation;

using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace MeetingTranscriber.App.Controls;

public sealed partial class DropDown : Control
{
    public static readonly DependencyProperty SelectedIndexProperty = DependencyProperty.Register(
        nameof(SelectedIndex),
        typeof(int),
        typeof(DropDown),
        new PropertyMetadata(-1, OnSelectedIndexChanged));

    public static readonly DependencyProperty PlaceholderTextProperty = DependencyProperty.Register(
        nameof(PlaceholderText),
        typeof(string),
        typeof(DropDown),
        new PropertyMetadata(null, OnAppearanceChanged));

    public static readonly DependencyProperty IsDropDownOpenProperty = DependencyProperty.Register(
        nameof(IsDropDownOpen),
        typeof(bool),
        typeof(DropDown),
        new PropertyMetadata(false, OnOpenChanged));

    public static readonly DependencyProperty MaxDropDownHeightProperty = DependencyProperty.Register(
        nameof(MaxDropDownHeight),
        typeof(double),
        typeof(DropDown),
        new PropertyMetadata((8 * 34d) + 10));

    private IReadOnlyList<string>? _items;
    private Entry[] _entries = [];

    private Border? _pill;
    private TextBlock? _value;
    private Popup? _popup;
    private Border? _listBorder;
    private ListView? _list;

    private bool _isOpen;
    private bool _syncing;
    private bool _over;
    private bool _pressed;
    private bool _openAtPress;
    private bool _refocus;

    private long? _dismissedAt;
    private XamlRoot? _watching;

    public DropDown()
    {
        IsTabStop = true;

        if (Application.Current?.Resources.TryGetValue("ControlHeight", out var height) == true
            && height is double rank)
        {
            MaxDropDownHeight = (8 * rank) + 10;
        }

        IsEnabledChanged += (_, _) => UpdateStates();

        Unloaded += (_, _) => IsDropDownOpen = false;
    }

    public event SelectionChangedEventHandler? SelectionChanged;

    public event EventHandler<object>? DropDownOpened;

    public IReadOnlyList<string>? ItemsSource
    {
        get => _items;
        set
        {
            SelectedIndex = -1;

            _items = value;
            _entries = value is null ? [] : [.. value.Select((text, index) => new Entry(index, text))];

            if (_list is not null)
            {
                _list.ItemsSource = _entries;
            }

            Refresh();

            if (_isOpen && XamlRoot?.Content is FrameworkElement root)
            {
                _listBorder?.UpdateLayout();
                Place(root);
            }
        }
    }

    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public string? PlaceholderText
    {
        get => (string?)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public bool IsDropDownOpen
    {
        get => (bool)GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    public double MaxDropDownHeight
    {
        get => (double)GetValue(MaxDropDownHeightProperty);
        set => SetValue(MaxDropDownHeightProperty, value);
    }

    internal string? SelectedText => At(SelectedIndex);

    internal UIElement? TheList => _list;

    internal UIElement? Chosen => SelectedIndex >= 0 ? _list?.ContainerFromIndex(SelectedIndex) as UIElement : null;

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        Unhook();

        _pill = GetTemplateChild("Pill") as Border;
        _value = GetTemplateChild("Value") as TextBlock;
        _popup = GetTemplateChild("Popup") as Popup;
        _listBorder = GetTemplateChild("ListBorder") as Border;
        _list = GetTemplateChild("List") as ListView;

        if (_pill is not null)
        {
            _pill.PointerEntered += OnPillEntered;
            _pill.PointerExited += OnPillExited;
            _pill.PointerPressed += OnPillPressed;
            _pill.PointerReleased += OnPillReleased;
            _pill.PointerCanceled += OnPillReleased;
            _pill.PointerCaptureLost += OnPillReleased;
            _pill.Tapped += OnPillTapped;
        }

        if (_popup is not null)
        {
            _popup.Closed += OnPopupClosed;
        }

        if (_list is not null)
        {
            _list.ItemsSource = _entries;
            _list.ItemClick += OnItemClicked;
            _list.SelectionChanged += OnListSelectionChanged;
            _list.KeyDown += OnListKeyDown;
        }

        Refresh();
        UpdateStates();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new DropDownAutomationPeer(this);

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Handled || !ReferenceEquals(e.OriginalSource, this) || !IsEnabled)
        {
            return;
        }

        var altDown = e.Key == VirtualKey.Down
            && InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down);

        if (e.Key is VirtualKey.F4 || altDown)
        {
            Toggle();
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Escape && IsDropDownOpen)
        {
            _refocus = true;
            IsDropDownOpen = false;
            e.Handled = true;
        }
    }

    protected override void OnKeyUp(KeyRoutedEventArgs e)
    {
        base.OnKeyUp(e);

        if (!e.Handled && ReferenceEquals(e.OriginalSource, this) && IsEnabled
            && e.Key is VirtualKey.Space or VirtualKey.Enter)
        {
            Toggle();
            e.Handled = true;
        }
    }

    private void Toggle()
    {
        _refocus = IsDropDownOpen;
        IsDropDownOpen = !IsDropDownOpen;
    }

    internal string? At(int index) => index >= 0 && index < _entries.Length ? _entries[index].Text : null;

    private static void OnSelectedIndexChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var drop = (DropDown)d;
        var before = drop.At((int)e.OldValue);
        var after = drop.At((int)e.NewValue);

        drop.Refresh();

        if (FrameworkElementAutomationPeer.FromElement(drop) is DropDownAutomationPeer peer)
        {
            peer.ValueMoved(before, after);
        }

        drop.SelectionChanged?.Invoke(
            drop,
            new SelectionChangedEventArgs(
                before is null ? Array.Empty<object>() : [before],
                after is null ? Array.Empty<object>() : [after]));
    }

    private static void OnAppearanceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((DropDown)d).Refresh();

    private static void OnOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var drop = (DropDown)d;

        if ((bool)e.NewValue)
        {
            if (!drop.TryOpen())
            {
                drop.IsDropDownOpen = false;
                return;
            }

            drop._isOpen = true;
            drop.Announce(false, true);
        }
        else if (drop._isOpen)
        {
            drop._isOpen = false;
            drop.Close();
            drop.Announce(true, false);
        }
    }

    private void Announce(bool was, bool now)
    {
        if (FrameworkElementAutomationPeer.FromElement(this) is DropDownAutomationPeer peer)
        {
            peer.Moved(was, now);
        }
    }

    private void Refresh()
    {
        var chosen = At(SelectedIndex);

        if (_value is not null)
        {
            _value.Text = chosen ?? PlaceholderText ?? string.Empty;
        }

        VisualStateManager.GoToState(this, chosen is null ? "Placeholder" : "HasValue", false);
    }

    private void UpdateStates()
    {
        var state = !IsEnabled ? "Disabled" : _pressed ? "Pressed" : _over ? "PointerOver" : "Normal";
        VisualStateManager.GoToState(this, state, false);
    }

    private void OnPillEntered(object sender, PointerRoutedEventArgs e)
    {
        _over = true;
        UpdateStates();
    }

    private void OnPillExited(object sender, PointerRoutedEventArgs e)
    {
        _over = false;
        _pressed = false;
        UpdateStates();
    }

    private void OnPillPressed(object sender, PointerRoutedEventArgs e)
    {
        _pressed = true;
        _openAtPress = PillPress.ClosesTheList(IsDropDownOpen, _dismissedAt, Environment.TickCount64);
        UpdateStates();
    }

    private void OnPillReleased(object sender, PointerRoutedEventArgs e)
    {
        _pressed = false;
        UpdateStates();
    }

    private void OnPillTapped(object sender, TappedRoutedEventArgs e)
    {
        if (!IsEnabled)
        {
            return;
        }

        Focus(FocusState.Pointer);

        _refocus = _openAtPress;
        IsDropDownOpen = !_openAtPress;
        _openAtPress = false;

        _dismissedAt = null;
    }

    private bool TryOpen()
    {
        if (_popup is null
            || _listBorder is null
            || _list is null
            || _pill is null
            || XamlRoot?.Content is not FrameworkElement root)
        {
            return false;
        }

        DropDownOpened?.Invoke(this, EventArgs.Empty);

        if (_entries.Length == 0)
        {
            return false;
        }

        _syncing = true;
        _list.SelectedIndex = SelectedIndex;
        _syncing = false;

        _listBorder.RequestedTheme = ActualTheme;

        _popup.IsOpen = true;

        _listBorder.UpdateLayout();
        Place(root);

        _watching = XamlRoot;
        _watching.Changed += OnRootChanged;

        if (SelectedIndex >= 0 && SelectedIndex < _entries.Length)
        {
            _list.ScrollIntoView(_entries[SelectedIndex], ScrollIntoViewAlignment.Leading);
        }

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (IsDropDownOpen)
            {
                _list?.Focus(FocusState.Programmatic);
            }
        });

        return true;
    }

    private void Place(FrameworkElement root)
    {
        if (_pill is null || _popup is null || _listBorder is null || XamlRoot is null)
        {
            return;
        }

        var at = Corner(root);
        var size = XamlRoot.Size;

        _listBorder.Width = double.NaN;
        _listBorder.Height = double.NaN;
        _listBorder.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var wanted = _listBorder.DesiredSize;

        var place = ListPlacement.For(
            new ListAnchor(at.X, at.Y, _pill.ActualWidth, _pill.ActualHeight),
            size.Width,
            size.Height,
            wanted.Width,
            wanted.Height,
            MaxDropDownHeight);

        _listBorder.Width = place.Width;
        _listBorder.Height = place.Height;

        _popup.HorizontalOffset = place.Left - at.X;
        _popup.VerticalOffset = place.Top - at.Y;
    }

    private Point Corner(FrameworkElement root)
    {
        try
        {
            return _pill!.TransformToVisual(root).TransformPoint(new Point(0, 0));
        }
        catch (ArgumentException)
        {
            return _pill!.TransformToVisual(null).TransformPoint(new Point(0, 0));
        }
    }

    private void Close()
    {
        if (_watching is not null)
        {
            _watching.Changed -= OnRootChanged;
            _watching = null;
        }

        if (_popup is { IsOpen: true })
        {
            _popup.IsOpen = false;
        }

        if (_refocus)
        {
            _refocus = false;
            Focus(FocusState.Programmatic);
        }
    }

    private void OnPopupClosed(object? sender, object e)
    {
        if (IsDropDownOpen)
        {
            _dismissedAt = Environment.TickCount64;
            IsDropDownOpen = false;
        }
    }

    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => IsDropDownOpen = false;

    private void OnItemClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Entry clicked)
        {
            Pick(clicked.Index);
        }
    }

    private void OnListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && e.AddedItems.Count > 0 && e.AddedItems[0] is Entry picked)
        {
            Pick(picked.Index);
        }
    }

    private void OnListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            _refocus = true;
            IsDropDownOpen = false;
            e.Handled = true;
        }
    }

    private void Pick(int index)
    {
        if (!IsDropDownOpen)
        {
            return;
        }

        _refocus = true;
        IsDropDownOpen = false;
        SelectedIndex = index;
    }

    private void Unhook()
    {
        if (_pill is not null)
        {
            _pill.PointerEntered -= OnPillEntered;
            _pill.PointerExited -= OnPillExited;
            _pill.PointerPressed -= OnPillPressed;
            _pill.PointerReleased -= OnPillReleased;
            _pill.PointerCanceled -= OnPillReleased;
            _pill.PointerCaptureLost -= OnPillReleased;
            _pill.Tapped -= OnPillTapped;
        }

        if (_popup is not null)
        {
            _popup.Closed -= OnPopupClosed;
        }

        if (_list is not null)
        {
            _list.ItemClick -= OnItemClicked;
            _list.SelectionChanged -= OnListSelectionChanged;
            _list.KeyDown -= OnListKeyDown;
        }

        _refocus = false;
        IsDropDownOpen = false;
    }

    private sealed record Entry(int Index, string Text)
    {
        public override string ToString() => Text;
    }
}
