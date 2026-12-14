using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace NotchyWin
{
    /// <summary>
    /// A "ilha" no topo da tela: nasce como uma pílula, expande com efeito de mola,
    /// agrupa por app, pausa com o mouse em cima e recolhe sozinha.
    /// </summary>
    public partial class IslandWindow : Window
    {
        enum Phase { Hidden, Shown, Disappearing }

        const double SeedW = 120, SeedH = 34;      // pílula inicial (o "notch")
        const double BannerW = 380, BannerH = 46;  // modo compacto
        const double ExpandedW = 430;              // cartão completo
        const double WindowW = 480, WindowH = 640; // área transparente da janela
        const int SpringMs = 560;

        readonly ObservableCollection<NotificationGroup> _groups = new ObservableCollection<NotificationGroup>();
        readonly List<NotificationItem> _history = new List<NotificationItem>();
        readonly DispatcherTimer _tick = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
        // reafirma "por cima de tudo" enquanto visível (jogos às vezes se colocam por cima ao ganhar foco)
        readonly DispatcherTimer _topmost = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        // notificações que chegaram durante tela cheia exclusiva; aparecem quando o jogo sai dela
        readonly List<NotificationItem> _pending = new List<NotificationItem>();
        readonly DispatcherTimer _pendingCheck = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        Native.WinEventProc? _foregroundProc;
        IntPtr _foregroundHook;
        readonly IEasingFunction _spring = new SpringEase();
        readonly IEasingFunction _soft = new CubicEase { EasingMode = EasingMode.EaseOut };
        readonly IEasingFunction _inOut = new CubicEase { EasingMode = EasingMode.EaseInOut };

        Phase _phase = Phase.Hidden;
        int _gen;
        IntPtr _hwnd;
        double _remaining, _total = 1;
        DateTime _lastTick = DateTime.UtcNow;
        bool _hover, _compact;
        int _overflow;

        public IslandWindow()
        {
            InitializeComponent();
            GroupsList.ItemsSource = _groups;
            Shell.SizeChanged += (_, _) => UpdateShape();
            _tick.Tick += OnTick;
            _topmost.Tick += (_, _) => Native.MakeTopmost(_hwnd);
            _pendingCheck.Tick += (_, _) => FlushPending();
            ApplySettings();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.MakeNoActivateToolWindow(_hwnd);

            // Quando o jogo (ou qualquer janela) ganha o foco, a ilha volta para cima na hora.
            _foregroundProc = (_, _, _, _, _, _, _) => OnForegroundChanged();
            _foregroundHook = Native.HookForegroundChanges(_foregroundProc);
        }

        protected override void OnClosed(EventArgs e)
        {
            Native.Unhook(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
            base.OnClosed(e);
        }

        void OnForegroundChanged()
        {
            if (_phase != Phase.Hidden)
            {
                Native.MakeTopmost(_hwnd);
                // reafirma de novo logo depois: alguns jogos se colocam por cima um instante após ganhar o foco
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => Native.MakeTopmost(_hwnd)));
            }
            FlushPending();
        }

        /// <summary>Mostra o que ficou guardado durante a tela cheia exclusiva, quando ela termina.</summary>
        void FlushPending()
        {
            if (_pending.Count == 0)
            {
                _pendingCheck.Stop();
                return;
            }
            if (Native.IsExclusiveFullscreen()) return;
            _pendingCheck.Stop();
            var items = _pending.ToList();
            _pending.Clear();
            foreach (var item in items) Push(item, playSound: false, record: true);
        }

        public void ApplySettings()
        {
            var s = App.Settings;
            RootScale.ScaleX = RootScale.ScaleY = s.Escala;
            Width = WindowW * s.Escala;
            Height = WindowH * s.Escala;
            bool notch = s.Estilo == "notch";
            Shell.Margin = new Thickness(0, notch ? 0 : 10, 0, 0);
            Shell.BorderThickness = notch ? new Thickness(1, 0, 1, 1) : new Thickness(1);
            UpdateShape();
        }

        // ------------------------------------------------------------------ entrada

        public void Push(NotificationItem item) => Push(item, playSound: true, record: true);

        void Push(NotificationItem item, bool playSound, bool record)
        {
            var s = App.Settings;
            bool fullscreen = Native.IsForegroundFullscreen();

            // Tela cheia exclusiva: nenhuma janela aparece por cima. Toca o som (se permitido) e guarda
            // para mostrar quando o jogo sair da tela cheia (ou ao dar Alt+Tab).
            if (Native.IsExclusiveFullscreen() && item.AppId != NotificationItem.InternalAppId)
            {
                if (playSound && s.Som && s.SomEmTelaCheia) Native.PlayNotificationSound(s.ArquivoSom);
                _pending.Add(item);
                if (_pending.Count > 30) _pending.RemoveAt(0);
                _pendingCheck.Start();
                return;
            }

            if (record && item.AppId != NotificationItem.InternalAppId)
            {
                _history.Add(item);
                if (_history.Count > 30) _history.RemoveAt(0);
            }

            AddToGroups(item);

            int total = _groups.Sum(g => g.Count);
            _total = _remaining = s.DuracaoSegundos + Math.Min(3, (total - 1) * 0.5);

            if (playSound && s.Som && (!fullscreen || s.SomEmTelaCheia) && item.AppId != NotificationItem.InternalAppId)
                Native.PlayNotificationSound(s.ArquivoSom);

            if (_phase == Phase.Hidden)
            {
                _compact = s.ModoCompacto == "sempre" || (s.ModoCompacto == "telaCheia" && fullscreen);
                Appear();
            }
            else if (_phase == Phase.Disappearing)
            {
                CancelDisappear();
                Relayout(pulse: false);
            }
            else
            {
                Relayout(pulse: true);
            }
        }

        /// <summary>Reabre as últimas notificações (clique no ícone da bandeja).</summary>
        public void ShowRecent()
        {
            if (_history.Count == 0)
            {
                Push(NotificationItem.Internal("Nada por aqui", "Nenhuma notificação recente."), false, false);
                return;
            }
            if (_phase != Phase.Hidden) return;
            foreach (var item in _history.Skip(Math.Max(0, _history.Count - 8)))
                AddToGroups(item);
            _total = _remaining = App.Settings.DuracaoSegundos + 3;
            _compact = false;
            Appear();
        }

        void AddToGroups(NotificationItem item)
        {
            var group = _groups.FirstOrDefault(g => g.Key == item.GroupKey);
            if (group == null)
            {
                _groups.Insert(0, new NotificationGroup(item));
                while (_groups.Count > App.Settings.MaxAppsVisiveis)
                {
                    var last = _groups[_groups.Count - 1];
                    _overflow += last.Count;
                    _groups.RemoveAt(_groups.Count - 1);
                }
            }
            else
            {
                group.Add(item);
                int idx = _groups.IndexOf(group);
                if (idx > 0) _groups.Move(idx, 0);
            }
        }

        // ------------------------------------------------------------------ animações

        void Appear()
        {
            _gen++;
            _phase = Phase.Shown;
            _hover = false;

            foreach (var (el, dp) in new (IAnimatable, DependencyProperty)[]
            {
                (Shell, WidthProperty), (Shell, HeightProperty), (Shell, OpacityProperty),
                (ShellScale, ScaleTransform.ScaleXProperty), (ShellScale, ScaleTransform.ScaleYProperty),
                (CompactPanel, OpacityProperty), (ExpandedPanel, OpacityProperty)
            })
            {
                el.BeginAnimation(dp, null);
            }

            Shell.Width = SeedW;
            Shell.Height = SeedH;
            Shell.Opacity = 0;
            ShellScale.ScaleX = ShellScale.ScaleY = 0.6;
            CompactPanel.Opacity = 0;
            ExpandedPanel.Opacity = 0;
            ProgressScale.ScaleX = 1;

            PositionOnScreen();
            if (!IsVisible) Show();
            PositionOnScreen(); // de novo, caso o monitor tenha outro DPI
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(PositionOnScreen));
            Native.MakeTopmost(_hwnd);

            Anim(Shell, OpacityProperty, 1, 180, _soft);
            Anim(ShellScale, ScaleTransform.ScaleXProperty, 1, SpringMs, _spring);
            Anim(ShellScale, ScaleTransform.ScaleYProperty, 1, SpringMs, _spring);
            Relayout(pulse: false);

            _lastTick = DateTime.UtcNow;
            _tick.Start();
            _topmost.Start();
        }

        void Relayout(bool pulse)
        {
            if (_groups.Count == 0) return;

            bool compactView = _compact && !_hover;
            bool multi = _groups.Count > 1;
            foreach (var g in _groups)
            {
                g.IsMulti = multi;
                g.IsExpanded = _hover;
                g.RaiseAll(); // atualiza "agora / há 2 min"
            }

            OverflowText.Text = _overflow > 0 ? $"+{_overflow} notificações de outros apps" : "";
            OverflowText.Visibility = _overflow > 0 ? Visibility.Visible : Visibility.Collapsed;
            ProgressBar.Visibility = _hover ? Visibility.Hidden : Visibility.Visible;
            UpdateCompactPanel();

            double w, h;
            if (compactView)
            {
                w = BannerW;
                h = BannerH;
                Anim(CompactPanel, OpacityProperty, 1, 240, _soft);
                Anim(ExpandedPanel, OpacityProperty, 0, 120, _soft);
            }
            else
            {
                ExpandedPanel.UpdateLayout();
                ExpandedPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                w = ExpandedW;
                h = Math.Min(ExpandedPanel.DesiredSize.Height + 2, WindowH - 40);
                Anim(ExpandedPanel, OpacityProperty, 1, 260, _soft);
                Anim(CompactPanel, OpacityProperty, 0, 120, _soft);
            }
            CompactPanel.IsHitTestVisible = compactView;
            ExpandedPanel.IsHitTestVisible = !compactView;

            Anim(Shell, WidthProperty, w, SpringMs, _spring);
            Anim(Shell, HeightProperty, h, SpringMs, _spring);

            if (pulse) Pulse();
        }

        void Pulse()
        {
            foreach (var dp in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            {
                var a = new DoubleAnimation(1.0, 1.04, TimeSpan.FromMilliseconds(110))
                {
                    AutoReverse = true,
                    EasingFunction = _soft
                };
                ShellScale.BeginAnimation(dp, a, HandoffBehavior.SnapshotAndReplace);
            }
        }

        void Disappear()
        {
            if (_phase != Phase.Shown) return;
            _phase = Phase.Disappearing;
            _hover = false;
            int gen = ++_gen;

            Anim(CompactPanel, OpacityProperty, 0, 120, _soft);
            Anim(ExpandedPanel, OpacityProperty, 0, 120, _soft);
            Anim(Shell, WidthProperty, SeedW, 340, _inOut);
            Anim(Shell, HeightProperty, SeedH, 340, _inOut);

            After(200, gen, () =>
            {
                Anim(ShellScale, ScaleTransform.ScaleXProperty, 0.6, 260, _inOut);
                Anim(ShellScale, ScaleTransform.ScaleYProperty, 0.6, 260, _inOut);
                Anim(Shell, OpacityProperty, 0, 240, _inOut, done: () =>
                {
                    if (gen != _gen) return;
                    _phase = Phase.Hidden;
                    _groups.Clear();
                    _overflow = 0;
                    _tick.Stop();
                    _topmost.Stop();
                    Hide();
                });
            });
        }

        void CancelDisappear()
        {
            _gen++;
            _phase = Phase.Shown;
            Anim(Shell, OpacityProperty, 1, 160, _soft);
            Anim(ShellScale, ScaleTransform.ScaleXProperty, 1, SpringMs, _spring);
            Anim(ShellScale, ScaleTransform.ScaleYProperty, 1, SpringMs, _spring);
        }

        static void Anim(IAnimatable target, DependencyProperty dp, double to, int ms, IEasingFunction ease, Action? done = null)
        {
            var a = new DoubleAnimation
            {
                To = to,
                Duration = TimeSpan.FromMilliseconds(ms),
                EasingFunction = ease
            };
            if (done != null) a.Completed += (_, _) => done();
            target.BeginAnimation(dp, a, HandoffBehavior.SnapshotAndReplace);
        }

        void After(int ms, int gen, Action action)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                if (gen == _gen) action();
            };
            t.Start();
        }

        void OnTick(object? sender, EventArgs e)
        {
            var now = DateTime.UtcNow;
            double dt = (now - _lastTick).TotalSeconds;
            _lastTick = now;
            if (_phase != Phase.Shown) return;

            if (!_hover) _remaining -= dt;
            ProgressScale.ScaleX = Math.Clamp(_remaining / Math.Max(0.1, _total), 0, 1);
            if (_remaining <= 0) Disappear();
        }

        // ------------------------------------------------------------------ visual

        void UpdateShape()
        {
            double w = Shell.ActualWidth, h = Shell.ActualHeight;
            if (w <= 0 || h <= 0) return;

            double r = Math.Min(h / 2, 30);
            bool notch = App.Settings.Estilo == "notch";
            Shell.CornerRadius = notch ? new CornerRadius(0, 0, r, r) : new CornerRadius(r);

            double ir = Math.Max(0, r - 1);
            ContentHost.Clip = new RectangleGeometry(
                new Rect(0, 0, Math.Max(0, w - 2), Math.Max(0, h - (notch ? 1 : 2))), ir, ir);
        }

        void UpdateCompactPanel()
        {
            if (_groups.Count == 0) return;
            var g = _groups[0];

            CompactTitle.Text = g.Latest.Title.Length > 0 ? g.Latest.Title : g.AppName;
            CompactBody.Text = g.Latest.HasBody ? "  " + g.Latest.Body.Replace("\r", " ").Replace("\n", " ") : "";
            // na pílula compacta: foto do contato (redonda) se houver, senão o ícone do app
            var compactImage = g.Latest.Avatar ?? g.Icon;
            CompactIconFill.Background = compactImage != null
                ? new ImageBrush(compactImage) { Stretch = g.Latest.HasAvatar ? Stretch.UniformToFill : Stretch.Fill }
                : null;
            CompactIconHost.CornerRadius = CompactIconFill.CornerRadius = new CornerRadius(g.Latest.HasAvatar ? 13 : 8);
            CompactIconHost.Visibility = compactImage != null ? Visibility.Visible : Visibility.Collapsed;
            CompactAvatar.Background = g.AvatarBrush;
            CompactInitial.Text = g.Initial;

            int total = _groups.Sum(x => x.Count) + _overflow;
            CompactBadge.Visibility = total > 1 ? Visibility.Visible : Visibility.Collapsed;
            CompactCount.Text = total > 99 ? "99+" : total.ToString();
        }

        void PositionOnScreen()
        {
            if (_hwnd == IntPtr.Zero) return;
            var (bounds, scale) = Native.GetTargetMonitor(App.Settings.Monitor == "principal");
            int pw = (int)Math.Round(Width * scale);
            int ph = (int)Math.Round(Height * scale);
            int x = bounds.Left + (bounds.Width - pw) / 2;
            int y = bounds.Top;
            Native.PlaceTopmost(_hwnd, x, y, pw, ph);
        }

        // ------------------------------------------------------------------ mouse

        void Shell_MouseEnter(object sender, MouseEventArgs e)
        {
            if (_phase == Phase.Hidden) return;
            if (_phase == Phase.Disappearing)
            {
                if (_groups.Count == 0) return;
                CancelDisappear();
                _remaining = Math.Max(_remaining, 2.5);
            }
            _hover = true;
            Relayout(pulse: false);
        }

        void Shell_MouseLeave(object sender, MouseEventArgs e)
        {
            if (_phase != Phase.Shown || !_hover) return;
            _hover = false;
            _remaining = Math.Max(_remaining, 2.5);
            _total = Math.Max(_total, _remaining);
            Relayout(pulse: false);
        }

        /// <summary>
        /// O usuário viu/dispensou estas notificações (x, clique no cartão ou botão direito).
        /// O App marca como lidas no histórico. Sumir sozinha pelo tempo NÃO conta como lida.
        /// </summary>
        public event Action<IReadOnlyList<NotificationItem>>? ItemsRead;

        void RaiseRead(IEnumerable<NotificationGroup> groups)
        {
            var items = groups.SelectMany(g => g.Items).ToList();
            if (items.Count > 0) ItemsRead?.Invoke(items);
        }

        void Shell_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (_phase == Phase.Shown) RaiseRead(_groups);
            Disappear(); // botão direito = dispensar tudo
        }

        void Card_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
            if ((sender as FrameworkElement)?.Tag is not NotificationGroup g) return;
            if (App.Settings.AbrirAppAoClicar) Native.OpenApp(g.AppId);
            RaiseRead(new[] { g });
            RemoveGroup(g);
        }

        void Dismiss_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.Tag is not NotificationGroup g) return;
            RaiseRead(new[] { g });
            RemoveGroup(g);
        }

        void RemoveGroup(NotificationGroup g)
        {
            _groups.Remove(g);
            if (_groups.Count == 0)
            {
                _overflow = 0;
                Disappear();
            }
            else
            {
                Relayout(pulse: false);
            }
        }

        static bool IsInsideButton(DependencyObject? d)
        {
            while (d != null)
            {
                if (d is ButtonBase) return true;
                if (d is System.Windows.Controls.Border b && b.Name == "Card") return false;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }
    }
}
