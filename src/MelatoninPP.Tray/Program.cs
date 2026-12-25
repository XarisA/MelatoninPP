namespace MelatoninPP.Tray;

using System.Runtime.InteropServices;
using MelatoninPP.Core;
using MelatoninPP.Core.Config;
using MelatoninPP.Core.Gamma;
using MelatoninPP.Core.Scheduling;

/// <summary>
/// Tray front-end: a hidden Win32 message-only window owning a NOTIFYICON,
/// driving the same ScheduleService as the CLI. No WinForms, so NativeAOT
/// publishing stays viable.
/// </summary>
internal static class Program
{
    private const uint WM_TRAY = Native.WM_APP + 1;
    private const uint WM_REFRESH_TIP = Native.WM_APP + 2;

    private const int CmdPauseResume = 100;
    private const int CmdQuit = 101;
    private const int CmdSuspendBase = 200;

    private static readonly (int Minutes, string Label)[] SuspendOptions =
    [
        (15, "15 minutes"),
        (30, "30 minutes"),
        (60, "1 hour"),
        (120, "2 hours"),
        (240, "4 hours"),
    ];

    private static IntPtr _hwnd;
    private static IntPtr _iconActive;
    private static IntPtr _iconPaused;
    private static ScheduleService? _service;
    private static ConfigManager? _config;
    private static GammaController? _controller;
    private static Mutex? _mutex;
    private static string _tip = AppIdentity.Name;
    private static readonly Native.WndProc WndProcDelegate = WndProc;

    [STAThread]
    private static int Main()
    {
        // Single owner of the schedule: tray and `melpp run` share one mutex.
        _mutex = new Mutex(initiallyOwned: true, AppIdentity.SchedulerMutexName, out bool createdNew);
        if (!createdNew)
        {
            Native.MessageBoxW(IntPtr.Zero,
                "Melatonin++ is already running (tray app or `melpp run`).",
                AppIdentity.Name, 0x30 /* MB_ICONWARNING */);
            return 1;
        }

        try
        {
            var hInstance = Native.GetModuleHandleW(null);

            var wc = new Native.WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<Native.WNDCLASSEXW>(),
                lpfnWndProc = WndProcDelegate,
                hInstance = hInstance,
                lpszClassName = "MelatoninPPTrayWindow",
            };
            Native.RegisterClassExW(ref wc);

            // A hidden top-level window (never shown, no taskbar entry). Not
            // HWND_MESSAGE: message-only windows can never become the foreground
            // window, which breaks TrackPopupMenu - the menu pops up but cannot
            // be selected (submenus dead, clicks ignored).
            _hwnd = Native.CreateWindowExW(
                0, wc.lpszClassName, AppIdentity.Name, 0, 0, 0, 0, 0,
                IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);

            if (_hwnd == IntPtr.Zero)
            {
                Native.MessageBoxW(IntPtr.Zero, "Failed to create message window.", AppIdentity.Name, 0x10);
                return 1;
            }

            LoadIcons();
            AddTrayIcon();

            // Core wiring: config + controller + schedule service.
            _config = new ConfigManager();
            _controller = new GammaController();
            _service = new ScheduleService(_config, _controller);
            _service.Evaluated += OnEvaluated;
            _service.PauseStateChanged += OnPauseStateChanged;
            _service.Start();

            UpdateTip();

            // Message pump on the UI thread.
            while (Native.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                Native.TranslateMessage(ref msg);
                Native.DispatchMessageW(ref msg);
            }

            return 0;
        }
        finally
        {
            Cleanup();
        }
    }

    private static void OnEvaluated(ScheduleEvaluation evaluation)
    {
        var phase = _service?.IsPaused == true ? "paused" : evaluation.Phase.ToString().ToLowerInvariant();
        var elev = evaluation.ElevationDegrees is null
            ? ""
            : $" · sun {evaluation.ElevationDegrees:+0.0;-0.0}°";
        _tip = $"{AppIdentity.Name} — {evaluation.Temperature:0} K ({phase}){elev}";
        Native.PostMessageW(_hwnd, WM_REFRESH_TIP, IntPtr.Zero, IntPtr.Zero);
    }

    private static void OnPauseStateChanged()
    {
        UpdateTrayIcon();
        UpdateTipFromService();
        Native.PostMessageW(_hwnd, WM_REFRESH_TIP, IntPtr.Zero, IntPtr.Zero);
    }

    private static void UpdateTipFromService()
    {
        if (_service is null) return;

        if (_service.IsPaused)
        {
            var until = _service.ResumeAt is { } at ? $" until {at:HH:mm}" : "";
            _tip = $"{AppIdentity.Name} — paused{until}";
        }
        else if (_service.LastEvaluation is { } ev)
        {
            _tip = $"{AppIdentity.Name} — {ev.Temperature:0} K ({ev.Phase.ToString().ToLowerInvariant()})";
        }
    }

    private static void LoadIcons()
    {
        var dir = AppContext.BaseDirectory;
        int cx = Native.GetSystemMetrics(Native.SM_CXSMICON);
        int cy = Native.GetSystemMetrics(Native.SM_CYSMICON);

        _iconActive = Native.LoadImageW(IntPtr.Zero, Path.Combine(dir, "app.ico"),
            Native.IMAGE_ICON, cx, cy, Native.LR_LOADFROMFILE);
        _iconPaused = Native.LoadImageW(IntPtr.Zero, Path.Combine(dir, "paused.ico"),
            Native.IMAGE_ICON, cx, cy, Native.LR_LOADFROMFILE);

        if (_iconActive == IntPtr.Zero)
            _iconActive = Native.LoadIconW(IntPtr.Zero, new IntPtr(32512)); // IDI_APPLICATION fallback
        if (_iconPaused == IntPtr.Zero)
            _iconPaused = _iconActive;
    }

    private static void UpdateTrayIcon()
    {
        if (_hwnd == IntPtr.Zero) return;
        var data = new Native.NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<Native.NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = Native.IdIcon,
            uFlags = Native.NIF_ICON,
            hIcon = _service?.IsPaused == true ? _iconPaused : _iconActive,
        };
        Native.Shell_NotifyIconW(Native.NIM_MODIFY, ref data);
    }

    private static void AddTrayIcon()
    {
        var data = new Native.NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<Native.NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = Native.IdIcon,
            uFlags = Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP,
            uCallbackMessage = WM_TRAY,
            hIcon = _iconActive,
            szTip = _tip,
        };
        Native.Shell_NotifyIconW(Native.NIM_ADD, ref data);
    }

    private static void UpdateTip()
    {
        if (_hwnd == IntPtr.Zero) return;
        var data = new Native.NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<Native.NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = Native.IdIcon,
            uFlags = Native.NIF_TIP,
            szTip = TruncateTip(_tip),
        };
        Native.Shell_NotifyIconW(Native.NIM_MODIFY, ref data);
    }

    private static string TruncateTip(string tip) =>
        tip.Length <= 127 ? tip : tip[..127];

    private static void RemoveTrayIcon()
    {
        if (_hwnd == IntPtr.Zero) return;
        var data = new Native.NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<Native.NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = Native.IdIcon,
        };
        Native.Shell_NotifyIconW(Native.NIM_DELETE, ref data);
    }

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_TRAY:
                // lParam low word is the mouse event.
                var ev = (uint)(lParam.ToInt64() & 0xFFFF);
                if (ev is Native.WM_RBUTTONUP or Native.WM_CONTEXTMENU)
                {
                    ShowContextMenu();
                }
                else if (ev == Native.WM_LBUTTONUP)
                {
                    TogglePause();
                }
                return IntPtr.Zero;

            case WM_REFRESH_TIP:
                UpdateTip();
                return IntPtr.Zero;

            case Native.WM_DISPLAYCHANGE:
                // Monitors attached/detached or resolution changed: handles and
                // the DC set may be stale, and the new display has no ramp from us.
                RefreshDisplayState();
                return IntPtr.Zero;

            case Native.WM_POWERBROADCAST:
            {
                uint pw = (uint)wParam.ToInt64();
                // Resume after sleep: the gamma LUT is reset across sleep, so re-sync and re-apply.
                // Suspend is a no-op here; the resume message carries the refresh.
                if (pw is Native.PBT_APMRESUMEAUTOMATIC or Native.PBT_APMRESUMESUSPEND)
                {
                    RefreshDisplayState();
                }
                return IntPtr.Zero;
            }

            case Native.WM_DESTROY:
                Native.PostQuitMessage(0);
                return IntPtr.Zero;

            case Native.WM_CLOSE:
                Native.PostQuitMessage(0);
                return IntPtr.Zero;
        }

        return Native.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private static void RefreshDisplayState()
    {
        try { _controller?.RefreshDisplays(); } catch { }
        try { _service?.Refresh(); } catch { }
    }

    private static void TogglePause()
    {
        if (_service is null) return;
        if (_service.IsPaused) _service.Resume();
        else _service.Pause();
    }

    private static void ShowContextMenu()
    {
        if (_service is null) return;

        var menu = Native.CreatePopupMenu();
        if (menu == IntPtr.Zero) return;

        string header = $"Melatonin++ - {_service.LastEvaluation?.Temperature:0} K";
        if (_service.IsPaused) header = "Melatonin++ — paused";
        Native.AppendMenuW(menu, Native.MF_STRING | Native.MF_GRAYED, IntPtr.Zero, header);
        Native.AppendMenuW(menu, Native.MF_SEPARATOR, IntPtr.Zero, null);

        Native.AppendMenuW(menu, Native.MF_STRING, (IntPtr)CmdPauseResume,
            _service.IsPaused ? "Resume" : "Pause");

        var submenu = Native.CreatePopupMenu();
        for (int i = 0; i < SuspendOptions.Length; i++)
        {
            Native.AppendMenuW(submenu, Native.MF_STRING, (IntPtr)(CmdSuspendBase + i), SuspendOptions[i].Label);
        }
        Native.AppendMenuW(menu, Native.MF_POPUP, submenu, "Disable for");

        Native.AppendMenuW(menu, Native.MF_SEPARATOR, IntPtr.Zero, null);
        Native.AppendMenuW(menu, Native.MF_STRING, (IntPtr)CmdQuit, "Quit");

        Native.GetCursorPos(out var pt);
        Native.SetForegroundWindow(_hwnd);

        uint cmd = Native.TrackPopupMenu(menu, Native.TPM_RIGHTBUTTON | Native.TPM_RETURNCMD,
            pt.X, pt.Y, 0, _hwnd, IntPtr.Zero);

        // Docs: post WM_NULL after TrackPopupMenu so the menu dismisses
        // cleanly (otherwise it can misbehave on the next icon click).
        Native.PostMessageW(_hwnd, 0 /* WM_NULL */, IntPtr.Zero, IntPtr.Zero);

        Native.DestroyMenu(menu);

        if (cmd == 0) return;

        if (cmd == CmdPauseResume)
        {
            TogglePause();
        }
        else if (cmd == CmdQuit)
        {
            Native.PostMessageW(_hwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }
        else if (cmd >= CmdSuspendBase && cmd < CmdSuspendBase + SuspendOptions.Length)
        {
            var minutes = SuspendOptions[cmd - CmdSuspendBase].Minutes;
            _service.SuspendFor(TimeSpan.FromMinutes(minutes));
        }
    }

    private static void Cleanup()
    {
        try { _service?.Dispose(); } catch { }
        // Repair the screen on quit. Dispose alone only releases the DCs.
        try { _controller?.Reset(); } catch { }
        try { _controller?.Dispose(); } catch { }
        try { _config?.Dispose(); } catch { }
        RemoveTrayIcon();
        var a = _iconActive; var b = _iconPaused;
        _iconActive = IntPtr.Zero; _iconPaused = IntPtr.Zero;
        if (a != IntPtr.Zero) Native.DestroyIcon(a);
        if (b != IntPtr.Zero && b != a) Native.DestroyIcon(b);
        try { _mutex?.ReleaseMutex(); } catch { }
        try { _mutex?.Dispose(); } catch { }
    }
}
