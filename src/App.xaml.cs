using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace NotchyWin
{
    public partial class App : Application
    {
        public static Settings Settings { get; private set; } = new Settings();
        static bool _paused;
        /// <summary>Pausar a exibição das notificações (menu da bandeja ou o DockWin, pelo <see cref="ExtensionLink"/>).</summary>
        public static bool Paused
        {
            get => _paused;
            set
            {
                if (_paused == value) return;
                _paused = value;
                PausedChanged?.Invoke();
            }
        }
        public static event Action? PausedChanged;

        Mutex? _mutex;
        bool _ownsMutex;
        IslandWindow? _island;
        NotificationWatcher? _watcher;
        TrayIcon? _tray;
        DispatcherTimer? _accessRetry;
        SettingsWindow? _settingsWindow;
        Updater? _updater;
        ExtensionLink? _link;
        MediaWatcher? _media;

        internal NotificationHistory History { get; } = new NotificationHistory();
        internal ClipboardHistory Clipboard { get; } = new ClipboardHistory();

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // --captura <pasta>: gera os prints da documentação com dados de exemplo (veja DemoCapture.cs)
            int cap = Array.FindIndex(e.Args, a => a.Equals("--captura", StringComparison.OrdinalIgnoreCase));
            if (cap >= 0 && cap + 1 < e.Args.Length)
            {
                Settings.FolderOverride = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "NotchyWin-captura-" + Guid.NewGuid().ToString("N"));
                Settings = Settings.Load(out _);
                _island = new IslandWindow();
                new WindowInteropHelper(_island).EnsureHandle();
                DemoCapture.Run(this, _island, History, e.Args[cap + 1]);
                return;
            }

            _mutex = new Mutex(true, "NotchyWin.SingleInstance", out _ownsMutex);
            if (!_ownsMutex)
            {
                Shutdown(); // já está rodando (ao entrar no Windows, a tarefa agendada e a chave Run abrem duas cópias)
                return;
            }
            // aberto pelo Windows ao entrar (tarefa agendada ou chave Run; ver AutoStart) com o "Iniciar com o
            // Windows" desligado (no menu, nas Configurações ou no Gerenciador de Tarefas): não abre
            bool auto = Array.Exists(e.Args, a => a.Equals(AutoStart.Arg, StringComparison.OrdinalIgnoreCase));
            if (auto && (!AutoStart.IsEnabled() || AutoStart.DisabledByUser()))
            {
                Shutdown();
                return;
            }

            DispatcherUnhandledException += (_, args) =>
            {
                Log.Error(args.Exception);
                args.Handled = true;
            };

            Settings = Settings.Load(out bool firstRun);
            History.Load();

            _island = new IslandWindow();
            new WindowInteropHelper(_island).EnsureHandle();
            _island.ItemsRead += items => History.MarkRead(items);
            _island.AttachHistory(History); // relógio + painel de notificações
            _media = new MediaWatcher(Dispatcher);
            _island.AttachMedia(_media);
            _ = _media.StartAsync(); // tocando agora (capa na pílula, aba Mídia)
            Clipboard.Load();
            _island.AttachClipboard(Clipboard); // aba Copiados (opção areaTransferencia)
            if (Settings.AreaTransferencia) Clipboard.Start();
            _tray = new TrayIcon(this);
            _updater = new Updater(this);
            _updater.Start();
            try { _link = new ExtensionLink(this); }
            catch (Exception ex) { Log.Error(ex); }
            // regrava a chave Run (com --auto) e cria a tarefa agendada de quem ainda só tinha a chave do
            // instalador; só na cópia instalada (o build de teste não toma o lugar dela); fora da thread da
            // interface (Agendador por COM)
            if (Updater.IsInstalledCopy && AutoStart.IsEnabled()) _ = Task.Run(() => AutoStart.Set(true));
            if (Array.Exists(e.Args, a => a.Equals("--historico", StringComparison.OrdinalIgnoreCase)))
                _ = Dispatcher.BeginInvoke(new Action(OpenHistory), DispatcherPriority.Loaded);

            if (!NotificationWatcher.IsSupported)
            {
                _island.Push(NotificationItem.Internal("Windows não suportado",
                    "Este Windows não tem a API de leitura de notificações (precisa do Windows 10 1809+ ou 11)."));
                return;
            }

            _watcher = new NotificationWatcher();
            _watcher.NotificationArrived += item =>
            {
                History.Add(item); // guarda sempre, mesmo pausado
                if (!item.Imported && !Paused) _island.Push(item);
            };

            if (firstRun)
            {
                _island.Push(NotificationItem.Internal("Notchy está ativo",
                    "Ligue o \"Não incomodar\" do Windows para esconder os banners nativos. As notificações vão aparecer aqui."));
            }

            bool allowed = false;
            try { allowed = await _watcher.RequestAccessAsync(); }
            catch (Exception ex) { Log.Error(ex); }

            if (allowed)
            {
                _watcher.Start();
            }
            else
            {
                _island.Push(NotificationItem.Internal("Permita o acesso às notificações",
                    "Na tela que abriu, ative \"Acesso às notificações\" e permita que apps leiam suas notificações."));
                Native.OpenUri("ms-settings:privacy-notifications");

                _accessRetry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                _accessRetry.Tick += (_, _) =>
                {
                    if (_watcher == null || !_watcher.HasAccess()) return;
                    _accessRetry.Stop();
                    _watcher.Start();
                    _island.Push(NotificationItem.Internal("Tudo pronto", "Acesso liberado. Suas notificações vão aparecer aqui."));
                };
                _accessRetry.Start();
            }
        }

        /// <summary>Clique no ícone: mostra na ilha as 8 notificações não lidas mais recentes do histórico.</summary>
        public void ShowRecent()
        {
            if (_island == null) return;
            var unread = History.Items
                .Where(e => !e.Read)
                .Take(8)            // o histórico é do mais novo para o mais antigo
                .Reverse()          // a ilha empilha na ordem de chegada
                .Select(e => new NotificationItem
                {
                    Id = e.WinId,
                    AppId = e.AppId,
                    AppName = e.AppName,
                    Title = e.Title,
                    Body = e.Body,
                    Time = e.Time,
                    Icon = e.Icon,
                    Picture = e.HasPicture ? e.Picture : null,
                    PictureFile = e.PictureFile,
                    Avatar = e.HasAvatar ? e.Avatar : null,
                    AvatarFile = e.AvatarFile,
                    // o clique continua abrindo no lugar certo; os botões (aceitar, recusar...) já podem ter vencido
                    Activation = e.Activation == null ? null : new ToastActivation
                    {
                        Launch = e.Activation.Launch,
                        LaunchType = e.Activation.LaunchType,
                        Activator = e.Activation.Activator,
                        Inputs = e.Activation.Inputs
                    }
                })
                .ToList();
            _island.ShowRecent(unread);
        }

        /// <summary>Aviso do próprio Notchy na ilha (não toca som, não vai para o histórico).</summary>
        public void Notify(string title, string body) => _island?.Push(NotificationItem.Internal(title, body));

        public void CheckForUpdates() => _ = _updater?.CheckAsync(manual: true);

        public void OpenSettings()
        {
            if (_settingsWindow != null)
            {
                if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
                _settingsWindow.Activate();
                return;
            }
            _settingsWindow = new SettingsWindow(this);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
            _settingsWindow.Activate();
        }

        /// <summary>
        /// Abre o painel de notificações da ilha (substituiu a antiga janela de histórico). O nome fica
        /// porque o DockWin chama por aqui (evento NotchyWin.AbrirHistorico).
        /// </summary>
        public void OpenHistory() => _island?.OpenInbox("notificacoes");

        public void SaveSettings(Settings settings)
        {
            settings.Save();
            bool clipWas = Settings.AreaTransferencia;
            Settings = settings;
            if (settings.AreaTransferencia) Clipboard.Start();
            else
            {
                Clipboard.Stop();
                if (clipWas) Clipboard.Clear(); // desligou: não guarda nada do que foi copiado
            }
            _island?.ApplySettings();
            if (_watcher != null && _watcher.HasAccess())
            {
                _watcher.Stop();
                _watcher.Start();
            }
            _island?.Push(NotificationItem.Internal("Configurações salvas", "As mudanças já valem para as próximas notificações."));
        }

        public void Quit()
        {
            _watcher?.Stop();
            _tray?.Dispose();
            _tray = null;
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_ownsMutex)
            {
                History.SaveNow();
                Clipboard.Stop();
                Clipboard.SaveNow();
            }
            _link?.Dispose();
            _media?.Dispose();
            _tray?.Dispose();
            if (_ownsMutex)
            {
                try { _mutex?.ReleaseMutex(); } catch { /* ignore */ }
            }
            _mutex?.Dispose();
            base.OnExit(e);
        }
    }
}
