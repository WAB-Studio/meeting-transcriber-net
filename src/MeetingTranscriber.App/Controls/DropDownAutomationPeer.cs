using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Controls;

internal sealed class DropDownAutomationPeer(DropDown owner)
    : FrameworkElementAutomationPeer(owner), IExpandCollapseProvider, ISelectionProvider, IValueProvider
{
    private readonly DropDown _drop = owner;

    public ExpandCollapseState ExpandCollapseState =>
        _drop.IsDropDownOpen ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    public bool CanSelectMultiple => false;

    public bool IsSelectionRequired => false;

    public bool IsReadOnly => true;

    public string Value => _drop.SelectedText ?? string.Empty;

    public void Expand()
    {
        Enabled();
        _drop.IsDropDownOpen = true;
    }

    public void Collapse()
    {
        Enabled();
        _drop.IsDropDownOpen = false;
    }

    public IRawElementProviderSimple[] GetSelection()
    {
        if (_drop.IsDropDownOpen
            && _drop.Chosen is { } container
            && CreatePeerForElement(container) is { } peer)
        {
            return [ProviderFromPeer(peer)];
        }

        return [];
    }

    public void SetValue(string value) => throw new ElementNotEnabledException();

    internal void Moved(bool wasOpen, bool isOpen)
    {
        InvalidatePeer();

        RaisePropertyChangedEvent(
            ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
            wasOpen ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed,
            isOpen ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed);
    }

    internal void ValueMoved(string? before, string? after) =>
        RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, before ?? string.Empty, after ?? string.Empty);

    protected override string GetClassNameCore() => nameof(DropDown);

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ComboBox;

    protected override object GetPatternCore(PatternInterface patternInterface) =>
        patternInterface is PatternInterface.ExpandCollapse or PatternInterface.Selection or PatternInterface.Value
            ? this
            : base.GetPatternCore(patternInterface);

    protected override IList<AutomationPeer> GetChildrenCore() =>
        _drop.IsDropDownOpen && _drop.TheList is { } list && CreatePeerForElement(list) is { } peer
            ? [peer]
            : [];

    private void Enabled()
    {
        if (!_drop.IsEnabled)
        {
            throw new ElementNotEnabledException();
        }
    }
}
