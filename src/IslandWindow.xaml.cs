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

        // a janela é bem maior que a ilha (sombra, espaço para crescer): fora da ilha o mouse atravessa
        readonly DispatcherTimer _hitTest = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        bool? _clickThrough;

        // ocultar automaticamente: a pílula some e volta com o mouse no topo da tela
        readonly DispatcherTimer _autoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        bool _autoHidden, _peeking;
        // clique do meio ligou o ocultar: some na hora (mesmo com "só com janela maximizada") até o mouse
        // trazer a pílula de volta; e só volta depois que o mouse sair da borda (estava em cima dela)
        bool _manualHide, _waitLeaveEdge;
        DateTime _peekUntil, _maxCheckedAt;
        bool _maxCached;
        double _outsideSeconds;
        DateTime _inboxOpenedAt;

        static IslandWindow()
        {
            // as dicas abrem numa janela própria; guarda qual está aberta para ela ficar acima da ilha
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ToolTip), System.Windows.Controls.ToolTip.OpenedEvent,
                new RoutedEventHandler((s, _) =>
                {
                    if (PresentationSource.FromVisual((Visual)s) is HwndSource src)
                    {
                        Native.OpenToolTip = src.Handle;
                        Native.MakeTopmost(src.Handle);
                    }
                }));
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ToolTip), System.Windows.Controls.ToolTip.ClosedEvent,
                new RoutedEventHandler((_, _) => Native.OpenToolTip = IntPtr.Zero));
        }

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
            _hitTest.Tick += (_, _) => UpdateClickThrough();
            _autoHideTimer.Tick += (_, _) => OnAutoHideTick();
            IsVisibleChanged += (_, _) =>
            {
                if (IsVisible) { _clickThrough = null; UpdateClickThrough(); _hitTest.Start(); }
                else _hitTest.Stop();
            };
            App.PausedChanged += OnPausedChanged; // bandeja, painel e DockWin mexem na mesma pausa
            ApplySettings();
            UpdatePauseUi();
        }

        /// <summary>Liga o relógio/painel ao histórico (o modo --captura não chama, então fica sem relógio).</summary>
        internal void AttachHistory(NotificationHistory history)
        {
            _history = history;
            InboxList.ItemsSource = _inboxRows;
            history.Changed += OnHistoryChanged;
            UpdateClockText();
            _clock.Start();
            UpdateAutoHideTimer();
            UpdateIdle();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.MakeNoActivateToolWindow(_hwnd);
            Native.SetClickThrough(_hwnd, true); // até o mouse chegar na ilha
            _clickThrough = true;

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
            if (_clip != null) _clip.Changed -= OnClipChanged;
            _clipNoteTimer.Stop();
            _clock.Stop();
            _inboxWatch.Stop();
            _confirmTimer.Stop();
            _tick.Stop();
            _topmost.Stop();
            _pendingCheck.Stop();
            _hitTest.Stop();
            _autoHideTimer.Stop();
            Native.Unhook(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
            App.PausedChanged -= OnPausedChanged;
            base.OnClosed(e);
        }

        void OnForegroundChanged()
        {
            // clicou em outra janela com o painel aberto: fecha
            // (logo depois de abrir pela bandeja o foco ainda está mudando por causa do próprio clique: ignora;
            // clique fora de verdade é pego pelo gancho de mouse)
            if (_inbox && !Shell.IsMouseOver && (DateTime.Now - _inboxOpenedAt).TotalMilliseconds > 800) CloseInbox();
            // um vídeo/jogo pode ter acabado de entrar em tela cheia: esconde o relógio na hora
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(CheckFullscreen));
            if (_phase != Phase.Hidden || _resting || _peeking)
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
            ApplyAppearance(s.Aparencia == "vidro");
            SetMedia(_mediaState); // opção "midia" pode ter mudado
            if (_clip != null) UpdateClipTab(); // opção "areaTransferencia" também
            UpdateShape();
            UpdateClockText(); // liga/desliga a data e as partes da pílula
            UpdateAutoHideTimer();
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
            HidePeek();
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
                RevealContent();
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
            RevealContent();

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

            Conceal(CompactPanel);
            Conceal(ExpandedPanel);
            Anim(CompactPanel, OpacityProperty, 0, 140, _soft);
            Anim(ExpandedPanel, OpacityProperty, 0, 140, _soft);

            if (PillWanted)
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
                    HideOrPeek();
                });
            });
        }

        void CancelDisappear()
        {
            _gen++;
            _phase = Phase.Shown;
            // o mouse voltou enquanto sumia: o conteúdo (que já começou a desfocar e apagar) volta inteiro
            ClearConceal(CompactPanel);
            ClearConceal(ExpandedPanel);
            Anim(_compact && !_hover ? CompactPanel : ExpandedPanel, OpacityProperty, 1, 160, _soft);
            Anim(Shell, OpacityProperty, 1, 160, _soft);
            Anim(ShellScale, ScaleTransform.ScaleXProperty, 1, SpringMs, _spring);
            Anim(ShellScale, ScaleTransform.ScaleYProperty, 1, SpringMs, _spring);
        }

        // ------------------------------------------------------------------ transição do conteúdo

        /// <summary>
        /// Entrada do conteúdo: a ilha estica primeiro (mola) e o conteúdo vem logo atrás, saindo de um
        /// desfoque e descendo uns pixels. O desfoque é tirado no fim (efeito parado ainda custa).
        /// </summary>
        void Reveal(UIElement el, int delayMs, double fromY = -8, double fromBlur = 12, bool fade = false)
        {
            var shift = el.RenderTransform as TranslateTransform;
            if (shift == null || shift.IsFrozen)
            {
                shift = new TranslateTransform();
                el.RenderTransform = shift;
            }
            var blur = new System.Windows.Media.Effects.BlurEffect { Radius = fromBlur, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
            el.Effect = blur;
            var begin = TimeSpan.FromMilliseconds(delayMs);
            // antes do BeginTime vale o valor base: já começa no ponto de partida (senão pisca no lugar final)
            shift.Y = fromY;
            if (fade) el.Opacity = 0;
            var dur = TimeSpan.FromMilliseconds(360);

            var move = new DoubleAnimation(fromY, 0, dur) { BeginTime = begin, EasingFunction = _soft };
            shift.BeginAnimation(TranslateTransform.YProperty, move, HandoffBehavior.SnapshotAndReplace);
            var sharpen = new DoubleAnimation(fromBlur, 0, TimeSpan.FromMilliseconds(300)) { BeginTime = begin, EasingFunction = _soft };
            sharpen.Completed += (_, _) => { if (el.Effect == blur) el.Effect = null; };
            blur.BeginAnimation(System.Windows.Media.Effects.BlurEffect.RadiusProperty, sharpen);
            if (fade)
            {
                var show = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(280)) { BeginTime = begin, EasingFunction = _soft };
                el.BeginAnimation(OpacityProperty, show, HandoffBehavior.SnapshotAndReplace);
            }
        }

        /// <summary>Saída do conteúdo: sobe um pouco e desfoca enquanto some (a opacidade é animada por quem chama).</summary>
        void Conceal(UIElement el)
        {
            var shift = el.RenderTransform as TranslateTransform;
            if (shift == null || shift.IsFrozen)
            {
                shift = new TranslateTransform();
                el.RenderTransform = shift;
            }
            var blur = new System.Windows.Media.Effects.BlurEffect { Radius = 0, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
            el.Effect = blur;
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -6, TimeSpan.FromMilliseconds(160)) { EasingFunction = _inOut });
            blur.BeginAnimation(System.Windows.Media.Effects.BlurEffect.RadiusProperty, new DoubleAnimation(0, 10, TimeSpan.FromMilliseconds(160)) { EasingFunction = _inOut });
        }

        /// <summary>Desfaz o <see cref="Conceal"/>: sem desfoque e no lugar.</summary>
        static void ClearConceal(UIElement el)
        {
            el.Effect = null;
            if (el.RenderTransform is TranslateTransform t && !t.IsFrozen)
            {
                t.BeginAnimation(TranslateTransform.YProperty, null);
                t.Y = 0;
            }
        }

        /// <summary>Cartões da ilha entrando um depois do outro.</summary>
        void RevealContent()
        {
            // a saída anterior (Conceal) deixou o painel expandido desfocado e deslocado: volta ao normal,
            // senão a notificação seguinte aparece embaçada, como se tivesse um vidro por cima
            ClearConceal(ExpandedPanel);
            Reveal(CompactPanel, 90);
            GroupsList.UpdateLayout();
            for (int i = 0; i < GroupsList.Items.Count; i++)
                if (GroupsList.ItemContainerGenerator.ContainerFromIndex(i) is UIElement c)
                    Reveal(c, 90 + i * 55, fromY: -10, fade: true);
        }

        /// <summary>Linhas visíveis do painel entrando em cascata.</summary>
        void RevealInboxRows()
        {
            InboxList.UpdateLayout();
            for (int i = 0; i < Math.Min(InboxList.Items.Count, InboxMaxRows + 1); i++)
                if (InboxList.ItemContainerGenerator.ContainerFromIndex(i) is UIElement c)
                    Reveal(c, 110 + i * 40, fromY: -8, fromBlur: 8, fade: true);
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

        /// <summary>
        /// Sólido = preto do notch. Vidro = o mesmo do DockWin: degradê escuro translúcido com borda clara
        /// (desfoque de verdade exigiria outra janela atrás acompanhando a animação a cada quadro).
        /// </summary>
        void ApplyAppearance(bool glass)
        {
            static SolidColorBrush B(uint argb) => new SolidColorBrush(Color.FromArgb(
                (byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
            static LinearGradientBrush V(params (uint argb, double at)[] stops)
            {
                var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                foreach (var (argb, at) in stops)
                    g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb), at));
                return g;
            }

            if (glass)
            {
                Shell.Background = V((0xD2323237, 0), (0xE21B1B1E, 1));
                Shell.BorderBrush = V((0x5AFFFFFF, 0), (0x16FFFFFF, 0.6), (0x22FFFFFF, 1));
                Resources["CardFill"] = B(0x1CFFFFFF);
                Resources["CardHover"] = B(0x2AFFFFFF);
                Resources["RingBrush"] = B(0xFF26262A);
                Resources["Stack1"] = B(0x26FFFFFF);
                Resources["Stack2"] = B(0x14FFFFFF);
                Resources["RowFill"] = B(0x16FFFFFF);
                Resources["ChildFill"] = B(0x0CFFFFFF);
                Resources["RowHover"] = B(0x26FFFFFF);
            }
            else
            {
                Shell.Background = B(0xFF000000);
                Shell.BorderBrush = B(0x1CFFFFFF);
                Resources["CardFill"] = B(0xFF1C1C1E);
                Resources["CardHover"] = B(0xFF26262A);
                Resources["RingBrush"] = B(0xFF000000);
                Resources["Stack1"] = B(0xFF2A2A2D);
                Resources["Stack2"] = B(0xFF1E1E21);
                Resources["RowFill"] = B(0xFF1A1A1C);
                Resources["ChildFill"] = B(0xFF141416);
                Resources["RowHover"] = B(0xFF242427);
            }
        }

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

        /// <summary>
        /// Clique do meio na ilha: liga/desliga o "ocultar automaticamente" (salvo na configuração).
        /// Ao ligar, a pílula some na hora; desligado, ela volta e fica.
        /// </summary>
        void Shell_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            e.Handled = true;
            ToggleAutoHide();
        }

        public void ToggleAutoHide()
        {
            if (_closed || _history == null) return;
            bool on = !App.Settings.OcultarAutomaticamente;
            App.Settings.OcultarAutomaticamente = on;
            try { App.Settings.Save(); }
            catch (Exception ex) { Log.Error(ex); }
            UpdateAutoHideTimer();
            if (on)
            {
                _manualHide = true;
                _waitLeaveEdge = true;
                _peekUntil = DateTime.MinValue;
                _autoHidden = true; // antes de fechar o painel: o mouse está em cima, não conta como "perto"
                if (_inbox) CloseInbox(); // fecha e já some (ShouldAutoHide vê _manualHide)
                else UpdateIdle();
            }
            else
            {
                _manualHide = _waitLeaveEdge = false;
                UpdateIdle();
            }
        }

        void Card_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
            if ((sender as FrameworkElement)?.Tag is not NotificationGroup g) return;
            if (App.Settings.AbrirAppAoClicar) OpenNotification(g.AppId, g.Latest.Activation);
            RaiseRead(new[] { g });
            // o cartão é o grupo do app: as anteriores dele (mesmo as que só estão no histórico) também ficam lidas
            _history?.MarkGroupRead(g.Key, g.Latest.Time);
            RemoveGroup(g);
        }

        /// <summary>
        /// Clique numa notificação: faz o mesmo que a central faria (ex.: abre a conversa certa) quando a
        /// notificação trazia isso de um jeito que dá para executar; senão, só abre o app.
        /// </summary>
        static void OpenNotification(string aumid, ToastActivation? activation)
        {
            if (aumid.Length == 0 || aumid == NotificationItem.InternalAppId) return;
            if (!ToastActivator.Launch(aumid, activation)) Native.OpenApp(aumid);
        }

        /// <summary>Botão da notificação (Aceitar, Recusar, Marcar como lida...), igual ao da central.</summary>
        void ToastButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.Tag is not ToastButton b) return;
            var g = _groups.FirstOrDefault(x => x.Latest.Activation?.Buttons.Contains(b) == true);
            if (g == null) return;
            if (b.Type != "dismiss") ToastActivator.Invoke(g.AppId, g.Latest.Activation!, b);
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

        /// <summary>
        /// A pílula (hora, mídia, área de transferência, sininho) aparece quando não há notificação na tela,
        /// se alguma parte estiver ligada. Some em tela cheia e, com "ocultar automaticamente", fora do mouse.
        /// </summary>
        bool PillWanted => _history != null && HasPillParts && !_fullscreen && !_autoHidden;

        bool HasPillParts
        {
            get
            {
                var s = App.Settings;
                return s.Relogio || s.Sininho != false || HasMedia || HasClip;
            }
        }

        void OnClockTick()
        {
            UpdateClockText();
            CheckFullscreen();
            if (_inbox && _tab == "midia") UpdateMediaProgress();
            // segue o monitor ativo e reafirma "por cima de tudo"
            if (_resting || _peeking) PositionOnScreen();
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
            // cada parte da pílula tem a sua opção; a hora desligada não leva as outras junto
            ClockTimePart.Visibility = App.Settings.Relogio ? Visibility.Visible : Visibility.Collapsed;
            ClockNotifPart.Visibility = App.Settings.Sininho != false ? Visibility.Visible : Visibility.Collapsed;
            // "seg 15 dez" (sem os pontos das abreviações)
            if (showDate)
                ClockDate.Text = $"{PtBr.DateTimeFormat.GetAbbreviatedDayName(now.DayOfWeek).TrimEnd('.')} {now.Day} {PtBr.DateTimeFormat.GetAbbreviatedMonthName(now.Month).TrimEnd('.')}";

            int unread = _history?.UnreadCount ?? 0;
            ClockBadge.Visibility = unread > 0 ? Visibility.Visible : Visibility.Collapsed;
            ClockCount.Text = unread > 99 ? "99+" : unread.ToString();
            ClockBell.Foreground = unread > 0 ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93));
            // pausado: o sininho vira uma lua laranja ("não incomodar"), para lembrar que nada vai aparecer
            ClockBell.Text = App.Paused ? "" : "";
            if (App.Paused) ClockBell.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A));
            ClockNotifPart.ToolTip = App.Paused ? "Notificações (pausadas)" : "Notificações";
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
                if (_tab == "notificacoes")
                {
                    RebuildInboxRows();
                    ResizeInbox();
                }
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
            if (PillWanted) EnterRest();
            else if (_resting) FadeOutAndHide(); // no fim, HideOrPeek
            else HideOrPeek();
        }

        /// <summary>Escondida pelo "ocultar automaticamente" (com algo para mostrar), fica o tracinho no topo.</summary>
        bool PeekWanted => _history != null && _autoHidden && HasPillParts && !_fullscreen && !_closed;

        /// <summary>
        /// Some de vez, ou, escondida pelo "ocultar automaticamente", deixa só um tracinho discreto no topo
        /// (PeekBar) para lembrar que o Notchy está ali, como a pílula do Dock escondido no DockWin.
        /// O tracinho não segura cliques (fica fora do Shell, então a janela continua atravessável).
        /// </summary>
        void HideOrPeek()
        {
            if (_inbox || _resting || _phase != Phase.Hidden) return;
            if (PeekWanted)
            {
                if (!IsVisible)
                {
                    Shell.BeginAnimation(OpacityProperty, null);
                    Shell.Opacity = 0;
                    PositionOnScreen();
                    Show();
                    PositionOnScreen();
                }
                Native.MakeTopmost(_hwnd);
                if (!_peeking)
                {
                    _peeking = true;
                    Anim(PeekBar, OpacityProperty, 1, 220, _soft);
                }
                return;
            }
            HidePeek();
            if (IsVisible) Hide();
        }

        void HidePeek()
        {
            if (!_peeking) return;
            _peeking = false;
            Anim(PeekBar, OpacityProperty, 0, 120, _soft);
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
            HidePeek();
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
                HideOrPeek();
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
            HidePeek();
            _inboxOpenedAt = DateTime.Now;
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
            _expanded.Clear(); // abre sempre com os grupos fechados
            RebuildInboxRows();
            UpdateInboxHeader();
            SelectTab(tab == "calendario" || tab == "midia" || tab == "areatransferencia" ? tab : "notificacoes");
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

        /// <summary>Distância (pixels físicos) entre o ponto e a ilha; 0 = em cima dela.</summary>
        double DistanceToShell(int x, int y)
        {
            try
            {
                if (!IsVisible || !Shell.IsVisible) return double.MaxValue;
                var a = Shell.PointToScreen(new Point(0, 0));
                var b = Shell.PointToScreen(new Point(Shell.ActualWidth, Shell.ActualHeight));
                double dx = Math.Max(0, Math.Max(Math.Min(a.X, b.X) - x, x - Math.Max(a.X, b.X)));
                double dy = Math.Max(0, Math.Max(Math.Min(a.Y, b.Y) - y, y - Math.Max(a.Y, b.Y)));
                return Math.Sqrt(dx * dx + dy * dy);
            }
            catch
            {
                return double.MaxValue;
            }
        }

        /// <summary>
        /// Fora da ilha o mouse atravessa a janela (WS_EX_TRANSPARENT). Sem isso a sombra e o espaço
        /// transparente em volta seguravam os cliques: ícones, abas e a barra de título de janelas logo
        /// abaixo da ilha ficavam sem clique. Conferido a cada 40 ms enquanto a janela está à mostra.
        /// </summary>
        void UpdateClickThrough()
        {
            if (_hwnd == IntPtr.Zero || _closed) return;
            var p = Native.CursorPosition();
            bool over = Shell.Opacity > 0.05 && DistanceToShell(p.X, p.Y) <= 0;
            bool through = !over;
            if (_clickThrough == through) return;
            _clickThrough = through;
            Native.SetClickThrough(_hwnd, through);
        }

        // ------------------------------------------------------------------ ocultar automaticamente

        void UpdateAutoHideTimer()
        {
            if (App.Settings.OcultarAutomaticamente && _history != null) _autoHideTimer.Start();
            else
            {
                _autoHideTimer.Stop();
                _autoHidden = false;
                _manualHide = _waitLeaveEdge = false;
            }
        }

        void OnAutoHideTick()
        {
            if (_closed) return;
            bool hide = ShouldAutoHide();
            if (hide == _autoHidden) return;
            _autoHidden = hide;
            UpdateIdle();
        }

        /// <summary>
        /// Como o "ocultar automaticamente" do DockWin, mas no topo: a pílula some e volta quando o mouse
        /// encosta na borda de cima da tela, na altura dela; fica enquanto o mouse estiver perto. Com
        /// "só com janela maximizada", só some se houver janela maximizada (ou encaixada no topo) na tela.
        /// Notificações e o painel aparecem normalmente.
        /// </summary>
        bool ShouldAutoHide()
        {
            var s = App.Settings;
            if (!s.OcultarAutomaticamente || _inbox || _history == null) return false;

            var (m, scale) = Native.GetTargetMonitor(s.Monitor == "principal");
            var p = Native.CursorPosition();
            var now = DateTime.UtcNow;
            bool onMonitor = p.X >= m.Left && p.X < m.Right && p.Y >= m.Top && p.Y < m.Bottom;
            if (onMonitor)
            {
                // encostou no topo, na faixa da pílula (um pouco mais larga, para achar fácil)
                double half = (Math.Max(Shell.ActualWidth, 120) / 2 + 60) * s.Escala * scale;
                double cx = m.Left + m.Width / 2.0;
                // (com o tracinho à mostra, a faixa dele também conta)
                bool atEdge = p.Y <= m.Top + Math.Max(2, (_peeking ? 10 * s.Escala : 3) * scale) && Math.Abs(p.X - cx) <= half;
                // já à mostra: fica enquanto o mouse estiver em cima ou perto
                bool near = !_autoHidden && (_resting || _phase != Phase.Hidden) && DistanceToShell(p.X, p.Y) <= 24 * scale;
                // escondida pelo clique do meio: o mouse ainda está ali; só conta depois de sair da borda
                if (_waitLeaveEdge)
                {
                    if (atEdge) atEdge = false;
                    else _waitLeaveEdge = false;
                }
                if (atEdge || near) _peekUntil = now.AddMilliseconds(700);
            }
            else _waitLeaveEdge = false;
            if (now < _peekUntil)
            {
                _manualHide = false; // voltou com o mouse: daqui em diante valem as regras normais
                return false;
            }
            if (_manualHide) return true;

            if (s.OcultarSoMaximizada)
            {
                if ((now - _maxCheckedAt).TotalMilliseconds > 300)
                {
                    _maxCheckedAt = now;
                    try { _maxCached = Native.HasMaximizedOnMonitor(_hwnd, m); }
                    catch (Exception ex) { Log.Error(ex); _maxCached = false; }
                }
                if (!_maxCached) return false;
            }
            return true;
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
            _autoHidden = ShouldAutoHide(); // acabou de fechar: não aparece só para sumir em seguida
            if (PillWanted)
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
            if (App.Paused && !_confirmDelete) InboxSub.Text = "Pausado · " + InboxSub.Text;
            InboxSub.Foreground = new SolidColorBrush(_confirmDelete ? Color.FromRgb(0xFF, 0x6B, 0x6B)
                : App.Paused ? Color.FromRgb(0xFF, 0x9F, 0x0A) : Color.FromRgb(0x8E, 0x8E, 0x93));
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
            else if (_tab == "midia")
            {
                MediaPane.Measure(new Size(InboxPanel.Width - 16, double.PositiveInfinity));
                h = 8 + 46 + 10 + MediaPane.DesiredSize.Height + 16;
            }
            else if (_tab == "areatransferencia" && _clip != null)
            {
                double rowsH = _clip.Items.Sum(r => r.Footprint);
                double listH = _clip.Items.Count == 0 ? 90 : Math.Min(rowsH, InboxMaxRows * InboxRowH);
                ClipList.Height = listH;
                h = InboxHeaderH + listH + 12;
            }
            else
            {
                double rowsH = _inboxRows.Sum(r => r.Footprint);
                double listH = _inboxRows.Count == 0 ? 70 : Math.Min(rowsH, InboxMaxRows * InboxRowH);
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
            if (tab == "midia" && !HasMedia) tab = "notificacoes";
            if (tab == "areatransferencia" && !HasClip) tab = "notificacoes";
            _tab = tab;
            _selectingTab = true;
            TabMedia.IsChecked = tab == "midia";
            TabNotif.IsChecked = tab == "notificacoes";
            TabCal.IsChecked = tab == "calendario";
            TabClip.IsChecked = tab == "areatransferencia";
            _selectingTab = false;

            UpdateTabLabels();
            bool cal = tab == "calendario", media = tab == "midia", notif = tab == "notificacoes", clip = tab == "areatransferencia";
            ClipPane.Visibility = clip ? Visibility.Visible : Visibility.Collapsed;
            NotifPane.Visibility = notif ? Visibility.Visible : Visibility.Collapsed;
            CalendarPane.Visibility = cal ? Visibility.Visible : Visibility.Collapsed;
            MediaPane.Visibility = media ? Visibility.Visible : Visibility.Collapsed;
            CancelConfirm();
            if (cal) BuildCalendar();
            else if (media) UpdateMediaPane();
            else if (clip)
            {
                _clipNote = null;
                UpdateClipHeader();
                ClipList.ApplyTemplate();
                (ClipList.Template.FindName("Scroll", ClipList) as System.Windows.Controls.ScrollViewer)?.ScrollToTop();
            }
            else RebuildInboxRows();
            ResizeInbox();
            // conteúdo da aba entra em cascata enquanto o painel estica
            if (cal) Reveal(CalendarPane, 60, fromY: -6, fromBlur: 8, fade: true);
            else if (media) Reveal(MediaPane, 60, fromY: -6, fromBlur: 10, fade: true);
            else if (clip) Reveal(ClipPane, 60, fromY: -6, fromBlur: 8, fade: true);
            else RevealInboxRows();
        }

        /// <summary>
        /// Com 3 abas (há mídia) não cabe tudo ao lado de pausar/configurações/fechar: as abas não
        /// selecionadas ficam só com o ícone. Com 2, as duas têm texto e a mesma largura.
        /// </summary>
        void UpdateTabLabels()
        {
            bool three = TabMedia.Visibility == Visibility.Visible || TabClip.Visibility == Visibility.Visible;
            TabCal.MinWidth = TabNotif.MinWidth = three ? 0 : 132;
            TabMediaText.Visibility = !three || _tab == "midia" ? Visibility.Visible : Visibility.Collapsed;
            TabCalText.Visibility = !three || _tab == "calendario" ? Visibility.Visible : Visibility.Collapsed;
            TabNotifText.Visibility = !three || _tab == "notificacoes" ? Visibility.Visible : Visibility.Collapsed;
            TabClipText.Visibility = !three || _tab == "areatransferencia" ? Visibility.Visible : Visibility.Collapsed;
            TabMedia.ToolTip = three && _tab != "midia" ? "Mídia" : null;
            TabCal.ToolTip = three && _tab != "calendario" ? "Calendário" : null;
            TabNotif.ToolTip = three && _tab != "notificacoes" ? "Notificações" : null;
            TabClip.ToolTip = _tab != "areatransferencia" ? "Área de transferência" : null;
        }

        void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (_selectingTab || !_inbox) return;
            SelectTab(sender == TabCal ? "calendario" : sender == TabMedia ? "midia" : sender == TabClip ? "areatransferencia" : "notificacoes");
        }

        // ------------------------------------------------------------------ área de transferência

        ClipboardHistory? _clip;
        bool _clipConfirm;
        string? _clipNote; // "Copiado" por um instante depois do clique
        readonly DispatcherTimer _clipNoteTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };

        bool HasClip => _clip != null && App.Settings.AreaTransferencia;

        /// <summary>Liga a aba Copiados ao histórico da área de transferência.</summary>
        internal void AttachClipboard(ClipboardHistory clip)
        {
            _clip = clip;
            ClipList.ItemsSource = clip.Items;
            clip.Changed += OnClipChanged;
            _clipNoteTimer.Tick += (_, _) =>
            {
                _clipNoteTimer.Stop();
                _clipNote = null;
                if (_inbox && _tab == "areatransferencia") CloseInbox(); // copiou: pronto para colar
                UpdateClipHeader();
            };
            UpdateClipTab();
        }

        void UpdateClipTab()
        {
            var vis = HasClip ? Visibility.Visible : Visibility.Collapsed;
            bool changed = ClockClip.Visibility != vis;
            TabClip.Visibility = ClockClip.Visibility = vis;
            UpdateTabLabels();
            if (changed) UpdateIdle(); // a pílula muda de largura (ou passa a ter/não ter o que mostrar)
            if (_inbox && _tab == "areatransferencia" && !HasClip) SelectTab("notificacoes");
        }

        void OnClipChanged()
        {
            if (_closed || !_inbox || _tab != "areatransferencia") return;
            UpdateClipHeader();
            ResizeInbox();
        }

        void UpdateClipHeader()
        {
            if (_clip == null) return;
            int n = _clip.Items.Count;
            var gray = Color.FromRgb(0x8E, 0x8E, 0x93);
            if (_clipConfirm)
            {
                ClipSub.Text = "Clique na lixeira de novo para apagar tudo";
                ClipSub.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B));
            }
            else if (_clipNote != null)
            {
                ClipSub.Text = _clipNote;
                ClipSub.Foreground = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58));
            }
            else
            {
                ClipSub.Text = n == 0 ? "Área de transferência" : n == 1 ? "1 item · clique para copiar" : $"{n} itens · clique para copiar";
                ClipSub.Foreground = new SolidColorBrush(gray);
            }
            ClipClear.IsEnabled = n > 0;
            ClipEmpty.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void ClipRow_Click(object sender, MouseButtonEventArgs e)
        {
            if (_clip == null || IsInsideButton(e.OriginalSource as DependencyObject)) return;
            if ((sender as FrameworkElement)?.Tag is not ClipEntry entry) return;
            CancelConfirm();
            bool ok = _clip.CopyBack(entry);
            _clipNote = ok ? "✓ Copiado. É só colar (Ctrl+V)" : "Não deu para copiar agora. Tente de novo.";
            UpdateClipHeader();
            (ClipList.Template.FindName("Scroll", ClipList) as System.Windows.Controls.ScrollViewer)?.ScrollToTop();
            _clipNoteTimer.Stop();
            _clipNoteTimer.Interval = TimeSpan.FromMilliseconds(ok ? 650 : 2000);
            _clipNoteTimer.Start();
        }

        void ClipRemove_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.Tag is ClipEntry entry) _clip?.Remove(entry);
        }

        void ClipClear_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (_clip == null) return;
            if (!_clipConfirm)
            {
                CancelConfirm();
                _clipConfirm = true;
                ClipClear.Background = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));
                ClipClear.Foreground = Brushes.White;
                UpdateClipHeader();
                _confirmTimer.Start();
                return;
            }
            CancelConfirm();
            _clip.Clear();
        }

        // ------------------------------------------------------------------ mídia (tocando agora)

        MediaWatcher? _media;
        MediaState? _mediaState;
        bool _eqRunning;

        bool HasMedia => _mediaState != null && App.Settings.Midia;

        /// <summary>Liga a pílula e a aba Mídia ao que o Windows diz que está tocando.</summary>
        internal void AttachMedia(MediaWatcher media)
        {
            _media = media;
            media.Changed += SetMedia;
            SetMedia(media.Current);
        }

        /// <summary>Novo estado da mídia (null = nada tocando). Também usado pelo --captura com dados de exemplo.</summary>
        internal void SetMedia(MediaState? state)
        {
            if (_closed) return;
            bool hadMedia = ClockMedia.Visibility == Visibility.Visible;
            _mediaState = state;
            bool has = HasMedia;

            ClockMedia.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            ClockMedia.ToolTip = has ? $"{state!.Title}{(state.Artist.Length > 0 ? " · " + state.Artist : "")}" : null;
            ClockCover.Background = has && state!.Cover != null ? new ImageBrush(state.Cover) { Stretch = Stretch.UniformToFill } : null;
            SetEqualizer(has && state!.IsPlaying);

            TabMedia.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            UpdateTabLabels();

            if (_inbox)
            {
                if (_tab == "midia" && !has) SelectTab("notificacoes");
                else if (_tab == "midia") UpdateMediaPane();
            }
            else if (hadMedia != has)
            {
                UpdateIdle(); // a pílula muda de largura (ou passa a ter/não ter o que mostrar)
            }
        }

        /// <summary>Barrinhas do equalizador: dançam tocando, ficam baixas pausado.</summary>
        void SetEqualizer(bool playing)
        {
            if (playing == _eqRunning) return;
            _eqRunning = playing;
            double[] periods = { 0.42, 0.31, 0.5, 0.36 };
            double[] lows = { 0.25, 0.4, 0.2, 0.35 };
            int i = 0;
            foreach (var child in ClockEq.Children)
            {
                if (child is not FrameworkElement bar || bar.RenderTransform is not ScaleTransform st) continue;
                if (st.IsFrozen)
                {
                    st = new ScaleTransform(1, 0.3);
                    bar.RenderTransform = st;
                }
                if (playing)
                {
                    var a = new DoubleAnimation(lows[i % 4], 1.0, TimeSpan.FromSeconds(periods[i % 4]))
                    {
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever,
                        EasingFunction = _inOut,
                        BeginTime = TimeSpan.FromMilliseconds(i * 90)
                    };
                    st.BeginAnimation(ScaleTransform.ScaleYProperty, a);
                }
                else
                {
                    st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.25, TimeSpan.FromMilliseconds(250)) { EasingFunction = _soft });
                }
                i++;
            }
        }

        void UpdateMediaPane()
        {
            var s = _mediaState;
            if (s == null) return;
            MediaApp.Text = s.AppName.Length > 0 ? "Tocando no " + s.AppName : "Tocando agora";
            if (!s.IsPlaying) MediaApp.Text = s.AppName.Length > 0 ? "Pausado · " + s.AppName : "Pausado";
            MediaTitle.Text = s.Title;
            MediaArtist.Text = s.Artist;
            MediaArtist.Visibility = s.Artist.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            MediaCover.Background = s.Cover != null ? new ImageBrush(s.Cover) { Stretch = Stretch.UniformToFill } : null;
            MediaPlay.Content = s.IsPlaying ? "" : "";
            MediaPlay.ToolTip = s.IsPlaying ? "Pausar" : "Tocar";
            MediaPrev.IsEnabled = s.CanPrevious;
            MediaNext.IsEnabled = s.CanNext;
            MediaPlay.IsEnabled = s.CanPlayPause;
            MediaTimeline.Visibility = s.HasTimeline ? Visibility.Visible : Visibility.Collapsed;
            UpdateMediaProgress();
        }

        void UpdateMediaProgress()
        {
            var s = _mediaState;
            if (s == null || !s.HasTimeline) return;
            var pos = s.CurrentPosition;
            double frac = Math.Clamp(pos.TotalSeconds / s.Duration.TotalSeconds, 0, 1);
            double track = MediaTrack.ActualWidth > 0 ? MediaTrack.ActualWidth : InboxPanel.Width - 20;
            MediaFill.Width = track * frac;
            MediaPos.Text = FormatTime(pos);
            MediaDur.Text = "-" + FormatTime(s.Duration - pos);
        }

        static string FormatTime(TimeSpan t) =>
            t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

        void MediaPrev_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            _media?.Previous();
        }

        void MediaPlay_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            _media?.PlayPause();
        }

        void MediaNext_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            _media?.Next();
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
            if (_clipConfirm)
            {
                _clipConfirm = false;
                ClipClear.ClearValue(BackgroundProperty);
                ClipClear.ClearValue(ForegroundProperty);
                UpdateClipHeader();
            }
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

        // ------------------------------------------------------------------ grupos por app no painel

        readonly ObservableCollection<InboxRow> _inboxRows = new ObservableCollection<InboxRow>();
        readonly HashSet<string> _expanded = new HashSet<string>();

        /// <summary>
        /// Monta a lista do painel: um grupo por app, na ordem da notificação mais recente de cada um.
        /// Grupo fechado = só a mais recente (com a pilha e o total); aberto = todas, as antigas recuadas.
        /// </summary>
        void RebuildInboxRows()
        {
            if (_history == null) return;
            var groups = new List<List<HistoryEntry>>();
            var byKey = new Dictionary<string, List<HistoryEntry>>();
            foreach (var entry in _history.Items) // do mais novo para o mais antigo
            {
                if (!byKey.TryGetValue(entry.GroupKey, out var list))
                {
                    list = new List<HistoryEntry>();
                    byKey[entry.GroupKey] = list;
                    groups.Add(list);
                }
                list.Add(entry);
            }
            _expanded.RemoveWhere(k => !byKey.TryGetValue(k, out var g) || g.Count < 2);

            _inboxRows.Clear();
            foreach (var g in groups)
            {
                bool open = _expanded.Contains(g[0].GroupKey);
                _inboxRows.Add(new InboxRow(g[0], g, isChild: false, expanded: open));
                if (!open) continue;
                for (int i = 1; i < g.Count; i++) _inboxRows.Add(new InboxRow(g[i], g, isChild: true, expanded: true));
            }
        }

        void InboxToggle_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.Tag is InboxRow row) ToggleGroup(row.Entry.GroupKey);
        }

        /// <summary>Abre ou fecha o grupo de um app no painel (também usado pelo --captura).</summary>
        internal void ToggleGroup(string key)
        {
            if (!_expanded.Remove(key)) _expanded.Add(key);
            RebuildInboxRows();
            ResizeInbox();
        }

        /// <summary>Mesmo "Pausar notificações" do menu da bandeja (e do DockWin): guarda no histórico, mas não mostra.</summary>
        void InboxPause_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            App.Paused = !App.Paused;
        }

        void OnPausedChanged() => Dispatcher.BeginInvoke(new Action(UpdatePauseUi));

        /// <summary>Botão do painel, texto do resumo e o sininho da pílula acompanham a pausa.</summary>
        void UpdatePauseUi()
        {
            if (_closed) return;
            bool paused = App.Paused;
            // lua = "não incomodar" (o ícone de pausa já é da música, na aba Mídia)
            InboxPause.Content = "";
            InboxPause.ToolTip = paused ? "Retomar notificações" : "Pausar notificações";
            if (paused)
            {
                InboxPause.Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0x9F, 0x0A));
                InboxPause.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A));
            }
            else
            {
                InboxPause.ClearValue(BackgroundProperty);
                InboxPause.ClearValue(ForegroundProperty);
            }
            UpdateClockText();
            UpdateInboxHeader();
            if (_resting) EnterRest(); // a largura da pílula pode mudar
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
            if ((sender as FrameworkElement)?.Tag is not InboxRow row || _history == null) return;
            var entry = row.Entry;
            _history.MarkReadEntries(row.Targets); // grupo fechado: lê todas daquele app
            if (App.Settings.AbrirAppAoClicar && entry.CanOpen)
            {
                OpenNotification(entry.AppId, entry.Activation);
                CloseInbox();
            }
        }

        /// <summary>✓ da linha: só marca como lida (sem abrir o app). Grupo fechado = o grupo todo.</summary>
        void InboxMarkRead_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.Tag is InboxRow row) _history?.MarkReadEntries(row.Targets);
        }

        void InboxRemove_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.Tag is InboxRow row) _history?.RemoveEntries(row.Targets);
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
