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
        const double RestH = 30;                   // relógio em repouso
        const double InboxW = 430, InboxRowH = 62, InboxHeaderH = 98; // painel do relógio (abas + linha de resumo/ações)
        const int InboxMaxRows = 7;
        const double InboxAutoCloseSeconds = 6;    // fecha sozinho com o mouse longe por esse tempo

        readonly ObservableCollection<NotificationGroup> _groups = new ObservableCollection<NotificationGroup>();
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

        // relógio em repouso e painel de notificações (clique no relógio)
        NotificationHistory? _history;
        readonly DispatcherTimer _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly DispatcherTimer _inboxWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        readonly DispatcherTimer _confirmTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        bool _resting, _inbox, _fullscreen, _confirmDelete, _closed;
        Native.LowLevelMouseProc? _mouseProc;
        IntPtr _mouseHook;
        double _outsideSeconds;

        public IslandWindow()
        {
            InitializeComponent();
            GroupsList.ItemsSource = _groups;
            Shell.SizeChanged += (_, _) => UpdateShape();
            _tick.Tick += OnTick;
            _topmost.Tick += (_, _) => Native.MakeTopmost(_hwnd);
            _pendingCheck.Tick += (_, _) => FlushPending();
            _clock.Tick += (_, _) => OnClockTick();
            _inboxWatch.Tick += (_, _) => OnInboxWatch();
            _confirmTimer.Tick += (_, _) => CancelConfirm();
            ApplySettings();
        }

        /// <summary>Liga o relógio/painel ao histórico (o modo --captura não chama, então fica sem relógio).</summary>
        internal void AttachHistory(NotificationHistory history)
        {
            _history = history;
            InboxList.ItemsSource = history.Items;
            history.Changed += OnHistoryChanged;
            UpdateClockText();
            _clock.Start();
            UpdateIdle();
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
            // ao sair do app o histórico ainda muda (ex.: a janela de histórico marca tudo como lido ao
            // fechar); a ilha já fechada não pode reagir e tentar aparecer de novo
            _closed = true;
            StopOutsideClickWatch();
            if (_history != null) _history.Changed -= OnHistoryChanged;
            _clock.Stop();
            _inboxWatch.Stop();
            _confirmTimer.Stop();
            _tick.Stop();
            _topmost.Stop();
            _pendingCheck.Stop();
            Native.Unhook(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
            base.OnClosed(e);
        }

        void OnForegroundChanged()
        {
            // clicou em outra janela com o painel aberto: fecha
            if (_inbox && !Shell.IsMouseOver) CloseInbox();
            // um vídeo/jogo pode ter acabado de entrar em tela cheia: esconde o relógio na hora
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(CheckFullscreen));
            if (_phase != Phase.Hidden || _resting)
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
            UpdateClockText(); // liga/desliga a data
            if (_resting) { _resting = false; Hide(); } // reposiciona com a escala nova
            UpdateIdle();
        }

        // ------------------------------------------------------------------ entrada

        public void Push(NotificationItem item) => Push(item, playSound: true, record: true);

        void Push(NotificationItem item, bool playSound, bool record)
        {
            if (_closed) return;
            var s = App.Settings;
            bool fullscreen = TargetFullscreen();

            // Tela cheia exclusiva: nenhuma janela aparece por cima. Toca o som (se permitido) e guarda
            // para mostrar quando o jogo sair da tela cheia (ou ao dar Alt+Tab).
            if (Native.IsExclusiveFullscreen() && item.AppId != NotificationItem.InternalAppId)
            {
                if (playSound && s.Som && s.SomEmTelaCheia) Sound.Play(s);
                _pending.Add(item);
                if (_pending.Count > 30) _pending.RemoveAt(0);
                _pendingCheck.Start();
                return;
            }

            // Painel do relógio aberto: a notificação já aparece na lista; só toca o som.
            if (_inbox)
            {
                if (item.AppId != NotificationItem.InternalAppId)
                {
                    if (playSound && s.Som && (!fullscreen || s.SomEmTelaCheia)) Sound.Play(s);
                    return;
                }
                CloseInbox();
            }

            AddToGroups(item);

            int total = _groups.Sum(g => g.Count);
            _total = _remaining = s.DuracaoSegundos + Math.Min(3, (total - 1) * 0.5);

            if (playSound && s.Som && (!fullscreen || s.SomEmTelaCheia) && item.AppId != NotificationItem.InternalAppId)
                Sound.Play(s);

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

        /// <summary>
        /// Clique no ícone da bandeja: mostra as notificações ainda não lidas (o App manda as mais
        /// recentes do histórico, da mais antiga para a mais nova). x/clique/botão direito marcam como lidas.
        /// </summary>
        public void ShowRecent(IReadOnlyList<NotificationItem> unread)
        {
            if (_inbox)
            {
                CloseInbox();
                return;
            }
            if (unread.Count == 0)
            {
                Push(NotificationItem.Internal("Tudo lido", "Nenhuma notificação não lida. O histórico completo fica no duplo clique do ícone."), false, false);
                return;
            }
            if (_phase != Phase.Hidden) return;
            foreach (var item in unread)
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
            ProgressScale.ScaleX = 1;
            ClockPanel.IsHitTestVisible = false;

            if (_resting && IsVisible)
            {
                // já está na tela como relógio: cresce a partir dele (sem piscar)
                _resting = false;
                Anim(ClockPanel, OpacityProperty, 0, 120, _soft);
                Anim(Shell, OpacityProperty, 1, 120, _soft);
                Anim(ShellScale, ScaleTransform.ScaleXProperty, 1, SpringMs, _spring);
                Anim(ShellScale, ScaleTransform.ScaleYProperty, 1, SpringMs, _spring);
                PositionOnScreen();
                Relayout(pulse: false);
                _lastTick = DateTime.UtcNow;
                _tick.Start();
                _topmost.Start();
                return;
            }
            _resting = false;

            foreach (var (el, dp) in new (IAnimatable, DependencyProperty)[]
            {
                (Shell, WidthProperty), (Shell, HeightProperty), (Shell, OpacityProperty),
                (ShellScale, ScaleTransform.ScaleXProperty), (ShellScale, ScaleTransform.ScaleYProperty),
                (CompactPanel, OpacityProperty), (ExpandedPanel, OpacityProperty),
                (ClockPanel, OpacityProperty), (InboxPanel, OpacityProperty)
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
            ClockPanel.Opacity = 0;
            InboxPanel.Opacity = 0;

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

            if (ClockWanted)
            {
                // em vez de sumir, encolhe de volta para o relógio
                After(130, gen, () =>
                {
                    _phase = Phase.Hidden;
                    _groups.Clear();
                    _overflow = 0;
                    _tick.Stop();
                    _topmost.Stop();
                    EnterRest();
                });
                return;
            }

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
            if (_inbox)
            {
                CloseInbox();
                return;
            }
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

        // ------------------------------------------------------------------ relógio e painel

        /// <summary>O relógio aparece quando não há notificação na tela (e some em tela cheia).</summary>
        bool ClockWanted => _history != null && App.Settings.Relogio && !_fullscreen;

        void OnClockTick()
        {
            UpdateClockText();
            CheckFullscreen();
            // segue o monitor ativo e reafirma "por cima de tudo"
            if (_resting) PositionOnScreen();
        }

        /// <summary>
        /// Tela cheia no monitor onde a ilha fica (vídeo, jogo...): o relógio some para não ficar por
        /// cima. Não basta olhar a janela em foco: o vídeo pode estar num monitor e você trabalhando no outro.
        /// </summary>
        bool TargetFullscreen()
        {
            try
            {
                if (Native.IsExclusiveFullscreen()) return true;
                var (bounds, _) = Native.GetTargetMonitor(App.Settings.Monitor == "principal");
                return Native.IsFullscreenOnMonitor(_hwnd, bounds);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return false;
            }
        }

        void CheckFullscreen()
        {
            if (_closed || _history == null) return;
            bool fs = TargetFullscreen();
            if (fs == _fullscreen) return;
            _fullscreen = fs;
            if (fs && _inbox) CloseInbox();
            UpdateIdle();
        }

        static readonly System.Globalization.CultureInfo PtBr = new System.Globalization.CultureInfo("pt-BR");

        void UpdateClockText()
        {
            var now = DateTime.Now;
            ClockTime.Text = now.ToString("HH:mm");
            bool showDate = App.Settings.MostrarData;
            ClockDate.Visibility = showDate ? Visibility.Visible : Visibility.Collapsed;
            // "seg 15 dez" (sem os pontos das abreviações)
            if (showDate)
                ClockDate.Text = $"{PtBr.DateTimeFormat.GetAbbreviatedDayName(now.DayOfWeek).TrimEnd('.')} {now.Day} {PtBr.DateTimeFormat.GetAbbreviatedMonthName(now.Month).TrimEnd('.')}";

            int unread = _history?.UnreadCount ?? 0;
            ClockBadge.Visibility = unread > 0 ? Visibility.Visible : Visibility.Collapsed;
            ClockCount.Text = unread > 99 ? "99+" : unread.ToString();
            ClockBell.Foreground = unread > 0 ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93));
            TabBadge.Visibility = ClockBadge.Visibility;
            TabBadgeText.Text = ClockCount.Text;

            if (_calToday != now.Date)
            {
                // virou o dia com o calendário aberto: redesenha para marcar o novo "hoje"
                bool firstTime = _calToday == default;
                _calToday = now.Date;
                if (!firstTime && _inbox && _tab == "calendario") BuildCalendar();
            }
        }

        void OnHistoryChanged()
        {
            int before = ClockBadge.Visibility == Visibility.Visible ? ClockCount.Text.Length : 0;
            UpdateClockText();
            int after = ClockBadge.Visibility == Visibility.Visible ? ClockCount.Text.Length : 0;
            if (_inbox)
            {
                UpdateInboxHeader();
                if (_tab == "notificacoes") ResizeInbox();
            }
            else if (_resting && before != after)
            {
                EnterRest(); // a largura muda com o contador
            }
        }

        /// <summary>Sem notificação na tela: mostra o relógio, ou esconde a janela se ele estiver desligado.</summary>
        void UpdateIdle()
        {
            if (_phase != Phase.Hidden || _inbox) return;
            if (ClockWanted) EnterRest();
            else FadeOutAndHide();
        }

        Size RestSize()
        {
            ClockContent.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return new Size(Math.Max(78, ClockContent.DesiredSize.Width + 30), RestH);
        }

        void EnterRest()
        {
            if (_hwnd == IntPtr.Zero || _closed) return;
            int gen = ++_gen;
            _resting = true;
            ClockPanel.IsHitTestVisible = true;
            CompactPanel.IsHitTestVisible = ExpandedPanel.IsHitTestVisible = InboxPanel.IsHitTestVisible = false;
            ProgressBar.Visibility = Visibility.Hidden;
            var size = RestSize();

            if (!IsVisible)
            {
                foreach (var (el, dp) in new (IAnimatable, DependencyProperty)[]
                {
                    (Shell, WidthProperty), (Shell, HeightProperty), (Shell, OpacityProperty),
                    (ShellScale, ScaleTransform.ScaleXProperty), (ShellScale, ScaleTransform.ScaleYProperty)
                })
                {
                    el.BeginAnimation(dp, null);
                }
                Shell.Width = size.Width;
                Shell.Height = size.Height;
                Shell.Opacity = 0;
                ShellScale.ScaleX = ShellScale.ScaleY = 0.8;
                PositionOnScreen();
                Show();
                PositionOnScreen();
            }
            Native.MakeTopmost(_hwnd);

            Anim(Shell, OpacityProperty, 1, 200, _soft);
            Anim(ShellScale, ScaleTransform.ScaleXProperty, 1, SpringMs, _spring);
            Anim(ShellScale, ScaleTransform.ScaleYProperty, 1, SpringMs, _spring);
            Anim(Shell, WidthProperty, size.Width, SpringMs, _spring);
            Anim(Shell, HeightProperty, size.Height, SpringMs, _spring);
            Anim(CompactPanel, OpacityProperty, 0, 120, _soft);
            Anim(ExpandedPanel, OpacityProperty, 0, 120, _soft);
            Anim(InboxPanel, OpacityProperty, 0, 120, _soft);
            After(120, gen, () => Anim(ClockPanel, OpacityProperty, 1, 220, _soft));
        }

        void FadeOutAndHide()
        {
            if (!_resting) return;
            _resting = false;
            ClockPanel.IsHitTestVisible = false;
            int gen = ++_gen;
            Anim(ClockPanel, OpacityProperty, 0, 120, _soft);
            Anim(ShellScale, ScaleTransform.ScaleXProperty, 0.8, 200, _inOut);
            Anim(ShellScale, ScaleTransform.ScaleYProperty, 0.8, 200, _inOut);
            Anim(Shell, OpacityProperty, 0, 200, _inOut, done: () =>
            {
                if (gen != _gen || _phase != Phase.Hidden || _inbox || _resting) return;
                Hide();
            });
        }

        /// <summary>Clique no relógio: data/hora abre o calendário; sininho (ou o resto da pílula) abre as notificações.</summary>
        void ClockPanel_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            string tab = "notificacoes";
            for (var d = e.OriginalSource as DependencyObject; d != null && d != ClockPanel;
                 d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            {
                if (d is FrameworkElement { Tag: string t })
                {
                    tab = t;
                    break;
                }
            }
            OpenInbox(tab);
        }

        /// <summary>
        /// Abre o painel do relógio na aba pedida: "notificacoes" (lista com ler tudo / apagar tudo /
        /// histórico) ou "calendario" (mês atual).
        /// </summary>
        public void OpenInbox(string tab = "notificacoes")
        {
            if (_history == null || _hwnd == IntPtr.Zero || _closed) return;
            if (_phase != Phase.Hidden)
            {
                _phase = Phase.Hidden;
                _groups.Clear();
                _overflow = 0;
                _tick.Stop();
            }
            _gen++;
            _inbox = true;
            _resting = false;
            _outsideSeconds = 0;
            CancelConfirm();

            if (!IsVisible)
            {
                Shell.BeginAnimation(WidthProperty, null);
                Shell.BeginAnimation(HeightProperty, null);
                Shell.Width = SeedW;
                Shell.Height = SeedH;
                Shell.Opacity = 0;
                ShellScale.ScaleX = ShellScale.ScaleY = 0.6;
                PositionOnScreen();
                Show();
                PositionOnScreen();
            }
            Native.MakeTopmost(_hwnd);

            ClockPanel.IsHitTestVisible = CompactPanel.IsHitTestVisible = ExpandedPanel.IsHitTestVisible = false;
            InboxPanel.IsHitTestVisible = true;
            ProgressBar.Visibility = Visibility.Hidden;
            Anim(Shell, OpacityProperty, 1, 160, _soft);
            Anim(ShellScale, ScaleTransform.ScaleXProperty, 1, SpringMs, _spring);
            Anim(ShellScale, ScaleTransform.ScaleYProperty, 1, SpringMs, _spring);
            Anim(ClockPanel, OpacityProperty, 0, 100, _soft);
            Anim(CompactPanel, OpacityProperty, 0, 100, _soft);
            Anim(ExpandedPanel, OpacityProperty, 0, 100, _soft);
            Anim(InboxPanel, OpacityProperty, 1, 280, _soft);

            _calMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            _calSelected = DateTime.Today;
            UpdateInboxHeader();
            SelectTab(tab == "calendario" ? "calendario" : "notificacoes");
            InboxList.ApplyTemplate();
            (InboxList.Template.FindName("Scroll", InboxList) as System.Windows.Controls.ScrollViewer)?.ScrollToTop();
            _topmost.Start();
            _inboxWatch.Start();
            StartOutsideClickWatch();
        }

        /// <summary>
        /// Qualquer clique fora da ilha fecha o painel. Não dá para depender da troca de foco: clicar de
        /// novo na mesma janela que já estava em foco não gera evento nenhum.
        /// </summary>
        void StartOutsideClickWatch()
        {
            if (_mouseHook != IntPtr.Zero) return;
            _mouseProc ??= OnGlobalMouse;
            _mouseHook = Native.HookMouse(_mouseProc);
        }

        void StopOutsideClickWatch()
        {
            Native.UnhookMouse(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }

        IntPtr OnGlobalMouse(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && _inbox)
            {
                int msg = wParam.ToInt32();
                if (msg == Native.WM_LBUTTONDOWN || msg == Native.WM_RBUTTONDOWN || msg == Native.WM_MBUTTONDOWN)
                {
                    var info = System.Runtime.InteropServices.Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                    if (!IsOverShell(info.X, info.Y))
                        Dispatcher.BeginInvoke(new Action(CloseInbox)); // fora do gancho: ele precisa voltar rápido
                }
            }
            return Native.CallNextHookEx(_mouseHook, code, wParam, lParam);
        }

        /// <summary>O ponto (pixels físicos da tela) está sobre a ilha?</summary>
        bool IsOverShell(int x, int y)
        {
            try
            {
                if (!Shell.IsVisible) return false;
                var a = Shell.PointToScreen(new Point(0, 0));
                var b = Shell.PointToScreen(new Point(Shell.ActualWidth, Shell.ActualHeight));
                return x >= Math.Min(a.X, b.X) && x <= Math.Max(a.X, b.X) && y >= Math.Min(a.Y, b.Y) && y <= Math.Max(a.Y, b.Y);
            }
            catch
            {
                return true; // na dúvida, não fecha
            }
        }

        public void CloseInbox()
        {
            if (!_inbox) return;
            _inbox = false;
            StopOutsideClickWatch();
            _inboxWatch.Stop();
            _topmost.Stop();
            CancelConfirm();
            InboxPanel.IsHitTestVisible = false;
            Anim(InboxPanel, OpacityProperty, 0, 120, _soft);
            if (ClockWanted)
            {
                EnterRest();
            }
            else
            {
                _resting = true; // reaproveita a saída do relógio
                FadeOutAndHide();
            }
        }

        void UpdateInboxHeader()
        {
            if (_history == null) return;
            int total = _history.Items.Count;
            int unread = _history.UnreadCount;
            InboxSub.Text = _confirmDelete ? "Clique na lixeira de novo para apagar todas"
                : total == 0 ? "Nada por aqui"
                : unread == 0 ? (total == 1 ? "1 notificação · tudo lido" : $"{total} notificações · tudo lido")
                : unread == 1 ? "1 não lida" : $"{unread} não lidas";
            InboxSub.Foreground = new SolidColorBrush(_confirmDelete ? Color.FromRgb(0xFF, 0x6B, 0x6B) : Color.FromRgb(0x8E, 0x8E, 0x93));
            InboxReadAll.IsEnabled = unread > 0;
            InboxDeleteAll.IsEnabled = total > 0;
            InboxEmpty.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void ResizeInbox()
        {
            if (_history == null) return;
            double h;
            if (_tab == "calendario")
            {
                CalendarPane.Measure(new Size(InboxPanel.Width, double.PositiveInfinity));
                h = 8 + 46 + CalendarPane.DesiredSize.Height + 14;
            }
            else
            {
                int n = _history.Items.Count;
                double listH = n == 0 ? 70 : Math.Min(n, InboxMaxRows) * InboxRowH;
                InboxList.Height = listH;
                h = InboxHeaderH + listH + 12;
            }
            Anim(Shell, WidthProperty, InboxW, SpringMs, _spring);
            Anim(Shell, HeightProperty, h, SpringMs, _spring);
        }

        // ------------------------------------------------------------------ abas e calendário

        string _tab = "notificacoes";
        DateTime _calMonth, _calSelected, _calToday;
        bool _selectingTab;

        void SelectTab(string tab)
        {
            _tab = tab;
            _selectingTab = true;
            TabNotif.IsChecked = tab == "notificacoes";
            TabCal.IsChecked = tab == "calendario";
            _selectingTab = false;

            bool cal = tab == "calendario";
            NotifPane.Visibility = cal ? Visibility.Collapsed : Visibility.Visible;
            CalendarPane.Visibility = cal ? Visibility.Visible : Visibility.Collapsed;
            NotifActions.Visibility = cal ? Visibility.Collapsed : Visibility.Visible;
            CancelConfirm();
            if (cal) BuildCalendar();
            ResizeInbox();
        }

        void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (_selectingTab || !_inbox) return;
            SelectTab(sender == TabCal ? "calendario" : "notificacoes");
        }

        void BuildCalendar()
        {
            var today = DateTime.Today;
            var fmt = PtBr.DateTimeFormat;

            string Cap(string s) => s.Length == 0 ? s : char.ToUpper(s[0], PtBr) + s.Substring(1);
            CalMonth.Text = Cap(_calMonth.ToString("MMMM 'de' yyyy", PtBr));
            CalSelected.Text = (_calSelected == today ? "Hoje, " : "") + _calSelected.ToString("dddd, d 'de' MMMM 'de' yyyy", PtBr);
            if (_calSelected != today) CalSelected.Text = Cap(CalSelected.Text);
            CalTodayBtn.IsEnabled = _calMonth != new DateTime(today.Year, today.Month, 1) || _calSelected != today;

            // cabeçalho: D S T Q Q S S (domingo primeiro, como no Brasil)
            if (CalWeekdays.Children.Count == 0)
            {
                for (int i = 0; i < 7; i++)
                {
                    string name = fmt.GetAbbreviatedDayName((DayOfWeek)i).TrimEnd('.');
                    CalWeekdays.Children.Add(new System.Windows.Controls.TextBlock
                    {
                        Text = name.Substring(0, 1).ToUpper(PtBr),
                        Foreground = new SolidColorBrush(Color.FromRgb(0x77, 0x77, 0x7D)),
                        FontSize = 11.5,
                        FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 0, 0, 4)
                    });
                }
            }

            CalDays.Children.Clear();
            var first = _calMonth.AddDays(-(int)_calMonth.DayOfWeek); // domingo antes do dia 1
            var dim = new SolidColorBrush(Color.FromRgb(0x48, 0x48, 0x4C));
            var normal = new SolidColorBrush(Color.FromRgb(0xE5, 0xE5, 0xEA));
            var weekend = new SolidColorBrush(Color.FromRgb(0xA8, 0xA8, 0xAE));
            var accent = new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF));
            var hover = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));

            for (int i = 0; i < 42; i++)
            {
                var day = first.AddDays(i);
                bool inMonth = day.Month == _calMonth.Month;
                bool isToday = day == today;
                bool isSelected = day == _calSelected && !isToday;
                bool isWeekend = day.DayOfWeek == DayOfWeek.Sunday || day.DayOfWeek == DayOfWeek.Saturday;

                var text = new System.Windows.Controls.TextBlock
                {
                    Text = day.Day.ToString(),
                    FontSize = 13,
                    FontWeight = isToday ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = isToday ? Brushes.White : !inMonth ? dim : isWeekend ? weekend : normal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var cell = new System.Windows.Controls.Border
                {
                    Width = 34,
                    Height = 34,
                    Margin = new Thickness(0, 1, 0, 1),
                    CornerRadius = new CornerRadius(17),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Background = isToday ? accent : Brushes.Transparent,
                    BorderBrush = isSelected ? accent : null,
                    BorderThickness = new Thickness(isSelected ? 1.5 : 0),
                    Cursor = Cursors.Hand,
                    Tag = day,
                    Child = text
                };
                if (!isToday)
                {
                    cell.MouseEnter += (_, _) => cell.Background = hover;
                    cell.MouseLeave += (_, _) => cell.Background = Brushes.Transparent;
                }
                cell.MouseLeftButtonUp += CalDay_Click;
                CalDays.Children.Add(cell);
            }
        }

        void CalDay_Click(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.Tag is not DateTime day) return;
            _calSelected = day;
            if (day.Month != _calMonth.Month || day.Year != _calMonth.Year) _calMonth = new DateTime(day.Year, day.Month, 1);
            BuildCalendar();
        }

        void CalPrev_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            _calMonth = _calMonth.AddMonths(-1);
            BuildCalendar();
        }

        void CalNext_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            _calMonth = _calMonth.AddMonths(1);
            BuildCalendar();
        }

        void CalToday_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            _calMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            _calSelected = DateTime.Today;
            BuildCalendar();
        }

        void OnInboxWatch()
        {
            if (!_inbox) return;
            if (Shell.IsMouseOver) _outsideSeconds = 0;
            else _outsideSeconds += _inboxWatch.Interval.TotalSeconds;
            if (_outsideSeconds >= InboxAutoCloseSeconds) CloseInbox();
        }

        void CancelConfirm()
        {
            _confirmTimer.Stop();
            if (!_confirmDelete) return;
            _confirmDelete = false;
            InboxDeleteAll.ClearValue(BackgroundProperty);
            InboxDeleteAll.ClearValue(ForegroundProperty);
            UpdateInboxHeader();
        }

        void InboxReadAll_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            CancelConfirm();
            _history?.MarkAllRead();
        }

        void InboxDeleteAll_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (_history == null) return;
            if (!_confirmDelete)
            {
                // pede um segundo clique (3 s) para não apagar sem querer
                _confirmDelete = true;
                InboxDeleteAll.Background = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));
                InboxDeleteAll.Foreground = Brushes.White;
                UpdateInboxHeader();
                _confirmTimer.Stop();
                _confirmTimer.Start();
                return;
            }
            CancelConfirm();
            _history.Clear();
        }

        void InboxHistory_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            CloseInbox();
            (System.Windows.Application.Current as App)?.OpenHistory();
        }

        void InboxSettings_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            CloseInbox();
            (System.Windows.Application.Current as App)?.OpenSettings();
        }

        void InboxClose_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            CloseInbox();
        }

        void InboxRow_Click(object sender, MouseButtonEventArgs e)
        {
            if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
            if ((sender as FrameworkElement)?.Tag is not HistoryEntry entry || _history == null) return;
            _history.MarkRead(entry);
            if (App.Settings.AbrirAppAoClicar && entry.CanOpen)
            {
                Native.OpenApp(entry.AppId);
                CloseInbox();
            }
        }

        void InboxRemove_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.Tag is HistoryEntry entry) _history?.Remove(entry);
        }

        static bool IsInsideButton(DependencyObject? d)
        {
            while (d != null)
            {
                if (d is ButtonBase) return true;
                if (d is System.Windows.Controls.Border b && (b.Name == "Card" || b.Name == "Row")) return false;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }
    }
}
