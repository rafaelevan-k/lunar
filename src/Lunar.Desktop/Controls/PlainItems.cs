using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Lunar.Desktop.Controls;

/// <summary>
/// A list without selection whose window can be forgotten after it was closed. Once an accessibility client listens, the peer that WPF gives an
/// <see cref="ItemsControl"/> keeps the whole window in memory for good. This one offers a list with what can be seen in it, and nothing stays behind.
/// </summary>
public sealed class PlainItems : ItemsControl
{
    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(PlainItems owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;

        protected override string GetClassNameCore() => nameof(ItemsControl);
    }
}
