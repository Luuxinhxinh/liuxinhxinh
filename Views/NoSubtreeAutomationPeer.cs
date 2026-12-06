using System.Windows;
using System.Windows.Automation.Peers;

namespace DynamicIsland.Views;

/// <summary>
/// Prevents external UIA hooks (UniKey, Windows 11 touch/clipboard hooks, screen overlays) from forcing
/// WPF's ContextLayoutManager.fireAutomationEvents to walk thousands of XAML elements on every render frame.
/// </summary>
internal sealed class NoSubtreeWindowAutomationPeer(Window owner) : WindowAutomationPeer(owner)
{
    private static readonly List<AutomationPeer> Empty = [];
    protected override List<AutomationPeer> GetChildrenCore() => Empty;
}
