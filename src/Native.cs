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
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
        [DllImport("user32.dll")] static extern IntPtr GetTopWindow(IntPtr hWnd);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
        const uint GW_HWNDNEXT = 2;
        const int GWL_STYLE = -16, DWMWA_CLOAKED = 14;
        const long WS_CAPTION = 0x00C00000, WS_EX_TRANSPARENT = 0x00000020;

        /// <summary>
        /// Há uma janela em tela cheia (vídeo, jogo, apresentação...) visível neste monitor?
        /// Olha a janela de cima de tudo naquele monitor (ordem Z), não a janela em foco: um vídeo em
        /// tela cheia num monitor continua sendo tela cheia enquanto você trabalha no outro.
        /// Janela maximizada comum (com barra de título) não conta.
        /// </summary>
        public static bool IsFullscreenOnMonitor(IntPtr self, RECT m)
        {
            for (IntPtr h = GetTopWindow(IntPtr.Zero); h != IntPtr.Zero; h = GetWindow(h, GW_HWNDNEXT))
            {
                if (h == self || !IsWindowVisible(h) || IsIconic(h)) continue;
                if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;

                long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
                if ((ex & WS_EX_TOOLWINDOW) != 0 || (ex & WS_EX_TRANSPARENT) != 0) continue; // overlays, menus, dicas

                if (!GetWindowRect(h, out RECT r)) continue;
                if (r.Right <= m.Left || r.Left >= m.Right || r.Bottom <= m.Top || r.Top >= m.Bottom) continue; // outro monitor
                if (r.Right - r.Left < 2 || r.Bottom - r.Top < 2) continue;

                var sb = new StringBuilder(64);
                GetClassName(h, sb, sb.Capacity);
                string cls = sb.ToString();
                if (cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd") continue; // barra de tarefas por cima
                if (cls == "Progman" || cls == "WorkerW") return false;                 // chegou na área de trabalho

                // primeira janela "de verdade" naquele monitor: é ela que aparece por baixo da ilha
                bool covers = r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
                if (!covers) return false;
                long style = GetWindowLongPtr(h, GWL_STYLE).ToInt64();
                bool maximizedWithTitle = IsZoomed(h) && (style & WS_CAPTION) == WS_CAPTION;
                return !maximizedWithTitle;
            }
            return false;
        }

        /// <summary>
        /// Há janela maximizada (ou encaixada pelo Windows encostando no topo) neste monitor? Usado pelo
        /// "ocultar automaticamente" com "só com janela maximizada": é ela que fica por baixo da pílula.
        /// </summary>
        public static bool HasMaximizedOnMonitor(IntPtr self, RECT m)
        {
            for (IntPtr h = GetTopWindow(IntPtr.Zero); h != IntPtr.Zero; h = GetWindow(h, GW_HWNDNEXT))
            {
                if (h == self || !IsWindowVisible(h) || IsIconic(h)) continue;
                if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;

                long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
                if ((ex & (WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE)) != 0) continue; // overlays, menus, dicas

                if (!GetWindowRect(h, out RECT r) || r.Width < 2 || r.Height < 2) continue;
                long cx = ((long)r.Left + r.Right) / 2, cy = ((long)r.Top + r.Bottom) / 2;
                if (cx < m.Left || cx >= m.Right || cy < m.Top || cy >= m.Bottom) continue; // outro monitor

                var sb = new StringBuilder(64);
                GetClassName(h, sb, sb.Capacity);
                string cls = sb.ToString();
                if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd") continue;

                if (IsZoomed(h)) return true;
                if (r.Top <= m.Top + 16 && IsArranged(h)) return true; // metade/quarto de cima, layouts de encaixe
            }
            return false;
        }

        [DllImport("user32.dll", EntryPoint = "IsWindowArranged")] static extern bool IsWindowArrangedApi(IntPtr hwnd);
        static bool _noArranged;

        /// <summary>Janela encaixada pelo Windows (IsWindowArranged, Windows 10 2004+; sem ela, false).</summary>
        static bool IsArranged(IntPtr h)
        {
            if (_noArranged) return false;
            try { return IsWindowArrangedApi(h); }
            catch (EntryPointNotFoundException) { _noArranged = true; return false; }
        }

        /// <summary>Posição do cursor em pixels físicos da tela.</summary>
        public static POINT CursorPosition()
        {
            GetCursorPos(out POINT p);
            return p;
        }

        /// <summary>
        /// Liga/desliga "o mouse atravessa a janela" (WS_EX_TRANSPARENT). A janela da ilha é bem maior
        /// que a ilha (sombra, espaço para crescer) e a sombra semitransparente seguraria os cliques.
        /// </summary>
        public static void SetClickThrough(IntPtr hwnd, bool on)
        {
            if (hwnd == IntPtr.Zero) return;
            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            long want = on ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
            if (want != ex) SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(want));
        }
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
        [DllImport("winmm.dll", EntryPoint = "PlaySoundW")] static extern bool PlaySoundMem(IntPtr sound, IntPtr module, uint flags);
        const uint SND_MEMORY = 0x0004;

        // ---- gancho de mouse global (só enquanto o painel do relógio está aberto)
        public delegate IntPtr LowLevelMouseProc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc proc, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
        const int WH_MOUSE_LL = 14;
        public const int WM_LBUTTONDOWN = 0x0201, WM_RBUTTONDOWN = 0x0204, WM_MBUTTONDOWN = 0x0207;

        [StructLayout(LayoutKind.Sequential)]
        public struct MSLLHOOKSTRUCT { public int X, Y, MouseData, Flags, Time; public IntPtr ExtraInfo; }

        /// <summary>Gancho de baixo nível do mouse (coordenadas em pixels físicos). Guarde o delegate vivo.</summary>
        public static IntPtr HookMouse(LowLevelMouseProc proc) => SetWindowsHookEx(WH_MOUSE_LL, proc, GetModuleHandle(null), 0);

        public static void UnhookMouse(IntPtr hook)
        {
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        }

        static IntPtr _soundBuffer; // WAV em memória tocando agora (não pode ser liberado antes de trocar)

        /// <summary>Toca um WAV a partir da memória (usado para aplicar o volume do Notchy).</summary>
        public static void PlayWavBytes(byte[] wav)
        {
            IntPtr buffer = Marshal.AllocHGlobal(wav.Length);
            Marshal.Copy(wav, 0, buffer, wav.Length);
            PlaySoundMem(buffer, IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT); // interrompe o anterior
            IntPtr old = _soundBuffer;
            _soundBuffer = buffer;
            if (old != IntPtr.Zero) Marshal.FreeHGlobal(old);
        }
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

        /// <summary>
        /// Janela da dica (ToolTip) aberta no momento. A ilha se reafirma topmost a cada 400 ms e passaria
        /// por cima da dica (que também é uma janela topmost): por isso a dica sobe junto, logo depois.
        /// </summary>
        public static IntPtr OpenToolTip;

        public static void MakeTopmost(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
            RaiseToolTip(hwnd);
        }

        public static void PlaceTopmost(IntPtr hwnd, int x, int y, int w, int h)
        {
            SetWindowPos(hwnd, HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE | SWP_NOOWNERZORDER);
            RaiseToolTip(hwnd);
        }

        static void RaiseToolTip(IntPtr except)
        {
            IntPtr tip = OpenToolTip;
            if (tip != IntPtr.Zero && tip != except)
                SetWindowPos(tip, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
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
            // janela maximizada comum (com barra de título) não é tela cheia: com a barra de tarefas
            // escondida (ou em outro monitor) ela cobre o monitor inteiro e seria confundida com jogo/vídeo
            if (IsZoomed(fg) && (GetWindowLongPtr(fg, GWL_STYLE).ToInt64() & WS_CAPTION) == WS_CAPTION) return false;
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

        public static void PlayWav(string path) =>
            PlaySoundApi(path, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT);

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
