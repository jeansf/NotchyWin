using System;
using System.Diagnostics;
using Microsoft.Win32;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace NotchyWin
{
    /// <summary>Ícone na bandeja do sistema com o menu do Notchy.</summary>
    internal sealed class TrayIcon : IDisposable
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "NotchyWin";

        readonly App _app;
        readonly WinForms.NotifyIcon _icon;
        readonly WinForms.ToolStripMenuItem _pause;
        readonly WinForms.ToolStripMenuItem _startup;
        readonly WinForms.Timer _singleClick;
        bool _disposed;

        public TrayIcon(App app)
        {
            _app = app;

            var menu = new WinForms.ContextMenuStrip
            {
                Renderer = new DarkRenderer(),
                ShowImageMargin = true,
                Font = new Drawing.Font("Segoe UI", 9.5f)
            };

            menu.Items.Add(new WinForms.ToolStripMenuItem("Notchy para Windows  v" + Updater.CurrentText) { Enabled = false });
            menu.Items.Add(new WinForms.ToolStripSeparator());
            var history = new WinForms.ToolStripMenuItem("Notificações", null, (_, _) => _app.OpenHistory());
            history.Font = new Drawing.Font(menu.Font, Drawing.FontStyle.Bold);
            menu.Items.Add(history);
            menu.Items.Add("Mostrar não lidas", null, (_, _) => _app.ShowRecent());
            menu.Items.Add(new WinForms.ToolStripSeparator());

            _pause = new WinForms.ToolStripMenuItem("Pausar notificações");
            _pause.Click += (_, _) => App.Paused = !App.Paused;
            menu.Items.Add(_pause);

            _startup = new WinForms.ToolStripMenuItem("Iniciar com o Windows") { Checked = IsStartupEnabled() };
            _startup.Click += (_, _) =>
            {
                SetStartup(!IsStartupEnabled());
                _startup.Checked = IsStartupEnabled();
            };
            menu.Items.Add(_startup);

            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Configurações…", null, (_, _) => _app.OpenSettings());
            menu.Items.Add("Procurar atualizações", null, (_, _) => _app.CheckForUpdates());
            menu.Items.Add("Abrir notificações do Windows (Não incomodar)…", null, (_, _) => Native.OpenUri("ms-settings:notifications"));
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Sair", null, (_, _) => _app.Quit());

            _icon = new WinForms.NotifyIcon
            {
                Icon = LoadIcon(),
                Text = "Notchy",
                ContextMenuStrip = menu,
                Visible = true
            };
            // Um clique = mostra as não lidas na ilha; dois cliques = abre o painel de notificações.
            // O clique simples espera o tempo de duplo clique do Windows para não disparar os dois.
            _singleClick = new WinForms.Timer { Interval = WinForms.SystemInformation.DoubleClickTime };
            _singleClick.Tick += (_, _) =>
            {
                _singleClick.Stop();
                _app.ShowRecent();
            };
            _icon.MouseClick += (_, e) =>
            {
                if (e.Button == WinForms.MouseButtons.Left) _singleClick.Start();
            };
            _icon.MouseDoubleClick += (_, e) =>
            {
                if (e.Button != WinForms.MouseButtons.Left) return;
                _singleClick.Stop();
                _app.OpenHistory();
            };

            _app.History.Changed += UpdateTooltip;
            App.PausedChanged += OnPausedChanged; // também muda pelo DockWin
            UpdateTooltip();
        }

        void OnPausedChanged()
        {
            _pause.Checked = App.Paused;
            UpdateTooltip();
        }

        void UpdateTooltip()
        {
            string text = App.Paused ? "Notchy (pausado)" : "Notchy";
            int unread = _app.History.UnreadCount;
            if (unread > 0) text += unread == 1 ? " · 1 não lida" : $" · {unread} não lidas";
            _icon.Text = text; // limite do Windows: 63 caracteres
        }

        static Drawing.Icon LoadIcon()
        {
            try
            {
                string? exe = Environment.ProcessPath;
                if (exe != null)
                {
                    var icon = Drawing.Icon.ExtractAssociatedIcon(exe);
                    if (icon != null) return icon;
                }
            }
            catch (Exception ex) { Log.Error(ex); }
            return Drawing.SystemIcons.Application;
        }

        static bool IsStartupEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
                return key?.GetValue(RunName) != null;
            }
            catch { return false; }
        }

        static void SetStartup(bool enable)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
                if (enable && Environment.ProcessPath != null)
                    key.SetValue(RunName, "\"" + Environment.ProcessPath + "\"");
                else
                    key.DeleteValue(RunName, false);
            }
            catch (Exception ex) { Log.Error(ex); }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _app.History.Changed -= UpdateTooltip;
            App.PausedChanged -= OnPausedChanged;
            _singleClick.Dispose();
            _icon.Visible = false;
            _icon.Dispose();
        }

        // ----- menu escuro, combinando com a ilha

        sealed class DarkColors : WinForms.ProfessionalColorTable
        {
            static readonly Drawing.Color Bg = Drawing.Color.FromArgb(30, 30, 32);
            static readonly Drawing.Color Hover = Drawing.Color.FromArgb(52, 52, 57);
            static readonly Drawing.Color Line = Drawing.Color.FromArgb(58, 58, 62);

            public override Drawing.Color ToolStripDropDownBackground => Bg;
            public override Drawing.Color ImageMarginGradientBegin => Bg;
            public override Drawing.Color ImageMarginGradientMiddle => Bg;
            public override Drawing.Color ImageMarginGradientEnd => Bg;
            public override Drawing.Color MenuBorder => Line;
            public override Drawing.Color MenuItemBorder => Hover;
            public override Drawing.Color MenuItemSelected => Hover;
            public override Drawing.Color MenuItemSelectedGradientBegin => Hover;
            public override Drawing.Color MenuItemSelectedGradientEnd => Hover;
            public override Drawing.Color SeparatorDark => Line;
            public override Drawing.Color SeparatorLight => Bg;
            public override Drawing.Color CheckBackground => Bg;
            public override Drawing.Color CheckSelectedBackground => Hover;
            public override Drawing.Color CheckPressedBackground => Hover;
        }

        sealed class DarkRenderer : WinForms.ToolStripProfessionalRenderer
        {
            public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }

            protected override void OnRenderItemText(WinForms.ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? Drawing.Color.FromArgb(240, 240, 244) : Drawing.Color.FromArgb(140, 140, 146);
                base.OnRenderItemText(e);
            }

            protected override void OnRenderItemCheck(WinForms.ToolStripItemImageRenderEventArgs e)
            {
                var r = e.ImageRectangle;
                var g = e.Graphics;
                g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var pen = new Drawing.Pen(Drawing.Color.FromArgb(10, 132, 255), 2f);
                g.DrawLines(pen, new[]
                {
                    new Drawing.PointF(r.Left + r.Width * 0.22f, r.Top + r.Height * 0.52f),
                    new Drawing.PointF(r.Left + r.Width * 0.42f, r.Top + r.Height * 0.72f),
                    new Drawing.PointF(r.Left + r.Width * 0.80f, r.Top + r.Height * 0.30f)
                });
            }
        }
    }
}
