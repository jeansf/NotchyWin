using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace NotchyWin
{
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left, Top, Right, Bottom;
            public int Width => Right - Left;
            public int Height => Bottom - Top;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010, SWP_NOOWNERZORDER = 0x0200;
        const int GWL_EXSTYLE = -20;
        const long WS_EX_TOPMOST = 0x00000008, WS_EX_TOOLWINDOW = 0x00000080,
                   WS_EX_APPWINDOW = 0x00040000, WS_EX_NOACTIVATE = 0x08000000;
        const uint MONITOR_DEFAULTTOPRIMARY = 1, MONITOR_DEFAULTTONEAREST = 2;
        const uint SND_ASYNC = 0x0001, SND_NODEFAULT = 0x0002, SND_ALIAS = 0x00010000, SND_FILENAME = 0x00020000;

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT point);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);
        [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
        [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode)] static extern bool PlaySoundApi(string? sound, IntPtr module, uint flags);
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmod, WinEventProc proc, uint idProcess, uint idThread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);

        public delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        const uint EVENT_SYSTEM_FOREGROUND = 0x0003, WINEVENT_OUTOFCONTEXT = 0x0000, WINEVENT_SKIPOWNPROCESS = 0x0002;
        const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;

        /// <summary>
        /// Avisa sempre que outra janela ganha o foco (ex.: o jogo). Precisa ser chamado numa thread com fila de
        /// mensagens (a da interface). Guarde o delegate enquanto o gancho existir.
        /// </summary>
        public static IntPtr HookForegroundChanges(WinEventProc proc) =>
            SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, proc, 0, 0,
                            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);

        public static void Unhook(IntPtr hook)
        {
            if (hook != IntPtr.Zero) UnhookWinEvent(hook);
        }

        /// <summary>
        /// Jogo em tela cheia EXCLUSIVA (Direct3D): o Windows não deixa nenhuma janela aparecer por cima.
        /// Em janela sem bordas isto é false e a ilha aparece normalmente.
        /// </summary>
        public static bool IsExclusiveFullscreen()
        {
            try { return SHQueryUserNotificationState(out int state) == 0 && state == QUNS_RUNNING_D3D_FULL_SCREEN; }
            catch { return false; }
        }

        /// <summary>Janela que nunca rouba o foco e não aparece no Alt+Tab.</summary>
        public static void MakeNoActivateToolWindow(IntPtr hwnd)
        {
            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            ex |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
            ex &= ~WS_EX_APPWINDOW;
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
        }

        public static void MakeTopmost(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }

        public static void PlaceTopmost(IntPtr hwnd, int x, int y, int w, int h)
        {
            SetWindowPos(hwnd, HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }

        /// <summary>Retângulo físico (pixels) do monitor alvo e a escala de DPI dele.</summary>
        public static (RECT bounds, double scale) GetTargetMonitor(bool primary)
        {
            IntPtr mon;
            if (primary)
            {
                mon = MonitorFromPoint(new POINT { X = 0, Y = 0 }, MONITOR_DEFAULTTOPRIMARY);
            }
            else
            {
                IntPtr fg = GetForegroundWindow();
                if (fg != IntPtr.Zero && !IsShellWindow(fg))
                {
                    mon = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
                }
                else
                {
                    GetCursorPos(out POINT p);
                    mon = MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST);
                }
            }

            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            GetMonitorInfo(mon, ref info);

            uint dpi = 96;
            try
            {
                if (GetDpiForMonitor(mon, 0, out uint dx, out _) == 0 && dx > 0) dpi = dx;
            }
            catch { /* Windows antigo: assume 96 */ }

            return (info.rcMonitor, dpi / 96.0);
        }

        /// <summary>A janela em foco cobre o monitor inteiro? (jogo/vídeo em tela cheia)</summary>
        public static bool IsForegroundFullscreen()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || IsShellWindow(fg)) return false;
            if (!GetWindowRect(fg, out RECT r)) return false;

            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST), ref info)) return false;

            RECT m = info.rcMonitor;
            return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
        }

        static bool IsShellWindow(IntPtr hwnd)
        {
            if (hwnd == GetShellWindow() || hwnd == GetDesktopWindow()) return true;
            var sb = new StringBuilder(64);
            GetClassName(hwnd, sb, sb.Capacity);
            string cls = sb.ToString();
            return cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd";
        }

        public static void PlayNotificationSound(string customWav)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(customWav) && File.Exists(customWav))
                    PlaySoundApi(customWav, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT);
                else
                    PlaySoundApi("Notification.Default", IntPtr.Zero, SND_ALIAS | SND_ASYNC | SND_NODEFAULT);
            }
            catch (Exception ex) { Log.Error(ex); }
        }

        /// <summary>Abre o app de origem pelo AppUserModelID (funciona para apps da Store e a maioria dos apps registrados).</summary>
        public static void OpenApp(string aumid)
        {
            if (string.IsNullOrWhiteSpace(aumid) || aumid.StartsWith("notchy.", StringComparison.Ordinal)) return;
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + aumid) { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Error(ex); }
        }

        public static void OpenUri(string uri)
        {
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error(ex); }
        }
    }
}
