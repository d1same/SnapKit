using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SnapKit;

internal static class ShotMenu
{
    public static void Attach(
        FrameworkElement host,
        ShotSurface surface,
        EditorSession session,
        Window owner,
        Action onOcr,
        Action onPin,
        Action onClose)
    {
        var menu = DarkMenu.Create();

        // Copy / Save / Print
        menu.Items.Add(DarkMenu.Item("Copy", () =>
        {
            surface.CommitEditing();
            owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(session.Copy));
        }, "Ctrl+C", primary: true));
        menu.Items.Add(DarkMenu.Item("Quick Save", () =>
        {
            surface.CommitEditing();
            owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => session.QuickSave()));
        }, "Ctrl+Shift+S"));
        menu.Items.Add(DarkMenu.Item("Save as…", () =>
        {
            surface.CommitEditing();
            owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => session.Save(owner)));
        }, "Ctrl+S"));
        menu.Items.Add(DarkMenu.Item("Print…", () =>
        {
            surface.CommitEditing();
            owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => session.Print(owner)));
        }, "Ctrl+P"));

        // Tools
        menu.Items.Add(DarkMenu.Separator());
        menu.Items.Add(DarkMenu.Item("Copy text (OCR)", () =>
        {
            surface.CommitEditing();
            onOcr();
        }, "O"));
        menu.Items.Add(DarkMenu.Item("Auto-blur sensitive", () =>
        {
            surface.CommitEditing();
            session.AutoBlurSensitive(useRedact: false);
        }));
        menu.Items.Add(DarkMenu.Item("Pin on top", () =>
        {
            surface.CommitEditing();
            onPin();
        }, "Ctrl+T"));

        // Cleanup
        menu.Items.Add(DarkMenu.Separator());
        menu.Items.Add(DarkMenu.Item("Clear marks", () =>
        {
            surface.CommitEditing();
            session.ClearAll();
        }));
        menu.Items.Add(DarkMenu.Item("Close", onClose, "Esc"));

        IDisposable? pause = null;
        menu.Opened += (_, _) =>
        {
            pause?.Dispose();
            pause = ClickAway.Pause(owner);
        };
        menu.Closed += (_, _) =>
        {
            pause?.Dispose();
            pause = null;
        };
        owner.Closed += (_, _) =>
        {
            pause?.Dispose();
            pause = null;
        };
        host.ContextMenu = menu;
    }
}
