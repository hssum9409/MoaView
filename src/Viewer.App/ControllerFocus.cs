using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Viewer.App;

internal static class ControllerFocus
{
    // Popup controls have a separate HWND. Their keys don't route through the
    // viewer, so keep the host in the original visual tree even when floating.
    internal static void Attach(UIElement surface, FrameworkElement host)
    {
        surface.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((_, e) =>
        {
            // Wait for click/drag completion. A command opening a textbox, menu
            // or shortcut editor must keep its new focus. Leave Tab alone too.
            if (e.ChangedButton != MouseButton.Left || Keyboard.FocusedElement is not Control control ||
                control is not (Button or CheckBox or Slider)) return;
            if (control.Tag is string tag && tag.StartsWith("Bind:", StringComparison.Ordinal)) return;
            if (e.OriginalSource is not Visual hit || hit != control && !control.IsAncestorOf(hit)) return;
            Restore(host);
        }), handledEventsToo: true);
    }

    internal static void Restore(FrameworkElement host)
    {
        if (Window.GetWindow(host) is not { } window) return;
        // LibVLC hosts the archive controls in an owned foreground window.
        // Only return from that window, never take focus from another app.
        if (!window.IsActive && !(Keyboard.FocusedElement is DependencyObject target &&
            Window.GetWindow(target) is { IsActive: true } overlay && overlay.Owner == window)) return;

        // Focusing a WPF focus scope otherwise restores its last child, even
        // a slider or edit field which should no longer consume arrow keys.
        FocusManager.SetFocusedElement(window, null);
        Keyboard.Focus(window);
    }
}
