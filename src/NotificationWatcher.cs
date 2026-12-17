using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Foundation.Metadata;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace NotchyWin
{
    /// <summary>
    /// Lê as notificações do Windows (UserNotificationListener) e avisa quando chega uma nova.
    /// Apps desktop sem pacote não recebem o evento NotificationChanged, então lemos a lista
    /// em intervalos curtos e comparamos os IDs.
    /// </summary>
    internal sealed class NotificationWatcher
    {
        readonly UserNotificationListener _listener;
        readonly DispatcherTimer _timer = new DispatcherTimer();
        readonly Dictionary<string, ImageSource?> _iconCache = new Dictionary<string, ImageSource?>();
        readonly Dictionary<string, DateTime> _recent = new Dictionary<string, DateTime>();
        HashSet<uint> _seen = new HashSet<uint>();
        bool _primed, _busy;

        public event Action<NotificationItem>? NotificationArrived;

        public static bool IsSupported =>
            ApiInformation.IsTypePresent("Windows.UI.Notifications.Management.UserNotificationListener");

        public NotificationWatcher()
        {
            _listener = UserNotificationListener.Current;
            _timer.Tick += async (_, _) => await PollAsync();
        }

        public async Task<bool> RequestAccessAsync() =>
            await _listener.RequestAccessAsync() == UserNotificationListenerAccessStatus.Allowed;

        public bool HasAccess()
        {
            try { return _listener.GetAccessStatus() == UserNotificationListenerAccessStatus.Allowed; }
            catch { return false; }
        }

        public void Start()
        {
            int ms = App.Settings.IntervaloLeituraMs;
            if (App.Settings.Supressao == "remover") ms = Math.Min(ms, 200);
            _timer.Interval = TimeSpan.FromMilliseconds(ms);
            _primed = false; // a primeira leitura só marca o que já existe, sem mostrar
            _timer.Start();
            _ = PollAsync();
        }

        public void Stop() => _timer.Stop();

        async Task PollAsync()
        {
            if (_busy) return;
            _busy = true;
            try
            {
                IReadOnlyList<UserNotification> list = await _listener.GetNotificationsAsync(NotificationKinds.Toast);

                // Na primeira leitura, o que já está na central só vai para o histórico (e sai da central)
                // quando "limparCentral" está ligado; senão é apenas marcado como visto.
                bool importing = !_primed && App.Settings.LimparCentral;

                var current = new HashSet<uint>();
                var fresh = new List<UserNotification>();
                foreach (var n in list)
                {
                    current.Add(n.Id);
                    if (_primed ? !_seen.Contains(n.Id) : importing) fresh.Add(n);
                }
                _seen = current;
                _primed = true;

                foreach (var n in fresh.OrderBy(x => x.CreationTime))
                {
                    if (!importing && DateTimeOffset.Now - n.CreationTime > TimeSpan.FromMinutes(2)) continue;
                    await HandleAsync(n, importing);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            finally
            {
                _busy = false;
            }
        }

        async Task HandleAsync(UserNotification n, bool imported)
        {
            string appName = "Notificação", aumid = "";
            try
            {
                var info = n.AppInfo;
                if (info != null)
                {
                    aumid = info.AppUserModelId ?? "";
                    appName = info.DisplayInfo?.DisplayName ?? appName;
                }
            }
            catch { /* alguns apps Win32 não expõem AppInfo completo */ }

            if (IsIgnored(appName, aumid)) return; // fica com o Windows

            var (title, body) = ReadText(n);

            // Imagens: lidas do banco do Windows ANTES de tirar a notificação da central,
            // porque o app pode apagar os arquivos temporários quando ela some.
            string titleHint = title;
            uint id = n.Id;
            PendingMedia? media = await Task.Run(() => NotificationMedia.Collect(id, aumid, titleHint));

            if (App.Settings.Supressao == "remover" || imported)
                RemoveFromCenter(n.Id);
            else if (App.Settings.LimparCentral)
                RemoveFromCenterLater(n.Id); // deixa o banner nativo (se houver) terminar antes

            if (title.Length == 0 && body.Length == 0) return;
            if (!imported && IsDuplicate(appName + "|" + title + "|" + body)) return;

            var (picture, pictureFile, avatar, avatarFile) = await NotificationMedia.FinishAsync(media);

            var item = new NotificationItem
            {
                Id = n.Id,
                AppId = aumid,
                AppName = appName,
                Title = title.Length > 0 ? title : appName,
                Body = body,
                Time = n.CreationTime,
                Icon = await GetIconAsync(n, aumid.Length > 0 ? aumid : appName),
                Imported = imported,
                Picture = picture,
                PictureFile = pictureFile,
                Avatar = avatar,
                AvatarFile = avatarFile,
                Activation = media?.Activation
            };
            NotificationArrived?.Invoke(item);
        }

        void RemoveFromCenter(uint id)
        {
            try { _listener.RemoveNotification(id); }
            catch (Exception ex) { Log.Error(ex); }
        }

        void RemoveFromCenterLater(uint id)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                RemoveFromCenter(id);
            };
            t.Start();
        }

        static (string title, string body) ReadText(UserNotification n)
        {
            try
            {
                var binding = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
                if (binding == null) return ("", "");
                var texts = binding.GetTextElements()
                    .Select(t => (t.Text ?? "").Trim())
                    .Where(t => t.Length > 0)
                    .ToList();
                if (texts.Count == 0) return ("", "");
                return (texts[0], string.Join("\n", texts.Skip(1)));
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return ("", "");
            }
        }

        async Task<ImageSource?> GetIconAsync(UserNotification n, string key)
        {
            if (_iconCache.TryGetValue(key, out var cached)) return cached;

            ImageSource? image = null;
            try
            {
                var logo = n.AppInfo?.DisplayInfo?.GetLogo(new Windows.Foundation.Size(128, 128));
                if (logo != null)
                {
                    using var ras = await logo.OpenReadAsync();
                    using Stream src = ras.AsStreamForRead();
                    var ms = new MemoryStream();
                    await src.CopyToAsync(ms);
                    ms.Position = 0;

                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 128;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    image = IconTools.Normalize(bmp); // mesmo tamanho visual para todos os apps
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }

            _iconCache[key] = image;
            return image;
        }

        static bool IsIgnored(string appName, string aumid) =>
            App.Settings.IgnorarApps.Any(a =>
                !string.IsNullOrWhiteSpace(a) &&
                (appName.Contains(a.Trim(), StringComparison.OrdinalIgnoreCase) ||
                 aumid.Contains(a.Trim(), StringComparison.OrdinalIgnoreCase)));

        bool IsDuplicate(string key)
        {
            var now = DateTime.UtcNow;
            foreach (var old in _recent.Where(p => (now - p.Value).TotalSeconds > 10).Select(p => p.Key).ToList())
                _recent.Remove(old);

            if (_recent.TryGetValue(key, out var when) && (now - when).TotalSeconds < 4) return true;
            _recent[key] = now;
            return false;
        }
    }
}
