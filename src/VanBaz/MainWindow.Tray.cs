using System.Windows;
using System.Windows.Threading;

namespace VanBaz;
public partial class MainWindow
{
    private int trayAnimationVersion;
    private void CancelTrayAnimation() => trayAnimationVersion++;

    private void WindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            if (catalog.Settings.MinimizeToTray) HideToTray();
            return;
        }
        lastWindowState = WindowState;
        // The user can restore from the taskbar before the delayed Hide runs.
        if (inTray && IsVisible && !applyingPlacement)
        {
            CancelTrayAnimation();
            inTray = false;
        }
    }

    private async void HideToTray()
    {
        if (tray == null || inTray) return;
        CaptureNormalPlacement();
        trayWindowState = WindowState == WindowState.Minimized ? lastWindowState : WindowState;
        trayBounds = appliedBounds; trayDisplays = DisplayAreas();
        inTray = true; tray.Visible = true;
        int version = ++trayAnimationVersion;

        // Leave Closing first. Windows needs a visible taskbar button until the minimize animation ends.
        await Dispatcher.Yield(DispatcherPriority.Normal);
        if (version != trayAnimationVersion || !inTray || !IsVisible) return;
        if (WindowState != WindowState.Minimized) WindowState = WindowState.Minimized;
        if (SystemParameters.MinimizeAnimation) await Task.Delay(220);
        if (version == trayAnimationVersion && inTray && WindowState == WindowState.Minimized) Hide();
    }

    private void ShowFromTray()
    {
        bool restoring = inTray || !IsVisible || WindowState == WindowState.Minimized;
        trayPanel?.Close();
        CancelTrayAnimation();
        if (inTray)
        {
            // A hidden normal window needs a visible HWND before restoring from minimize.
            // For a maximized window, set its normal bounds while hidden. Otherwise Windows
            // can maximize on Show and SetWindowPos then shrinks the maximized frame.
            if (!IsVisible && trayWindowState == WindowState.Normal) Show();
            PlaceNormalWindow(trayDisplays != null && trayDisplays.SequenceEqual(DisplayAreas()) ? trayBounds : null);
            WindowState = trayWindowState;
            inTray = false;
        }
        else if (WindowState == WindowState.Minimized) WindowState = lastWindowState;
        if (!IsVisible) Show();
        Activate();
        if (restoring) ScrollToSelection(focusList: true);
    }
}
