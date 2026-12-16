using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;

namespace NotchyWin
{
    /// <summary>O que está tocando agora (Spotify, navegador, player de vídeo...).</summary>
    public sealed class MediaState
    {
        public string Title { get; init; } = "";
        public string Artist { get; init; } = "";
        public string AppName { get; init; } = "";
        public ImageSource? Cover { get; init; }
        public bool IsPlaying { get; init; }
        public bool CanPrevious { get; init; }
        public bool CanNext { get; init; }
        public bool CanPlayPause { get; init; }
        /// <summary>Posição no momento de <see cref="PositionAt"/>; tocando, anda com o relógio.</summary>
        public TimeSpan Position { get; init; }
        public DateTimeOffset PositionAt { get; init; }
        public TimeSpan Duration { get; init; }

        public bool HasTimeline => Duration > TimeSpan.FromSeconds(1);

        public TimeSpan CurrentPosition
        {
            get
            {
                var p = IsPlaying ? Position + (DateTimeOffset.Now - PositionAt) : Position;
                if (p < TimeSpan.Zero) p = TimeSpan.Zero;
                return HasTimeline && p > Duration ? Duration : p;
            }
        }
    }

    /// <summary>
    /// Lê a sessão de mídia atual do Windows (a mesma do painel de volume / tela de bloqueio) com
    /// GlobalSystemMediaTransportControlsSessionManager e repassa as mudanças na thread da interface.
    /// </summary>
    public sealed class MediaWatcher : IDisposable
    {
        readonly Dispatcher _ui;
        GlobalSystemMediaTransportControlsSessionManager? _manager;
        GlobalSystemMediaTransportControlsSession? _session;
        int _version;
        bool _disposed;
        string _coverKey = "";
        ImageSource? _cover;

        public event Action<MediaState?>? Changed;
        public MediaState? Current { get; private set; }

        public MediaWatcher(Dispatcher ui) => _ui = ui;

        public async Task StartAsync()
        {
            try
            {
                _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                _manager.CurrentSessionChanged += (_, _) => _ui.BeginInvoke(new Action(Rebind));
                _manager.SessionsChanged += (_, _) => _ui.BeginInvoke(new Action(Rebind));
                Rebind();
            }
            catch (Exception ex)
            {
                Log.Error(ex); // Windows sem a API: segue sem controle de mídia
            }
        }

        void Rebind()
        {
            if (_disposed || _manager == null) return;
            GlobalSystemMediaTransportControlsSession? s = null;
            try { s = _manager.GetCurrentSession(); }
            catch (Exception ex) { Log.Error(ex); }

            if (!ReferenceEquals(s, _session))
            {
                if (_session != null)
                {
                    _session.MediaPropertiesChanged -= OnSessionChanged;
                    _session.PlaybackInfoChanged -= OnSessionChanged;
                    _session.TimelinePropertiesChanged -= OnSessionChanged;
                }
                _session = s;
                if (_session != null)
                {
                    _session.MediaPropertiesChanged += OnSessionChanged;
                    _session.PlaybackInfoChanged += OnSessionChanged;
                    _session.TimelinePropertiesChanged += OnSessionChanged;
                }
            }
            _ = RefreshAsync();
        }

        void OnSessionChanged(GlobalSystemMediaTransportControlsSession sender, object args) =>
            _ui.BeginInvoke(new Action(() => _ = RefreshAsync()));

        async Task RefreshAsync()
        {
            int version = ++_version;
            var s = _session;
            MediaState? state = null;
            try
            {
                if (s != null)
                {
                    var props = await s.TryGetMediaPropertiesAsync();
                    var playback = s.GetPlaybackInfo();
                    var timeline = s.GetTimelineProperties();
                    if (props != null && !string.IsNullOrWhiteSpace(props.Title))
                    {
                        string key = s.SourceAppUserModelId + "|" + props.Title + "|" + props.Artist + "|" + props.AlbumTitle;
                        if (key != _coverKey)
                        {
                            _coverKey = key;
                            _cover = await LoadCoverAsync(props);
                        }
                        var controls = playback?.Controls;
                        state = new MediaState
                        {
                            Title = props.Title.Trim(),
                            Artist = (string.IsNullOrWhiteSpace(props.Artist) ? props.AlbumArtist : props.Artist)?.Trim() ?? "",
                            AppName = FriendlyAppName(s.SourceAppUserModelId),
                            Cover = _cover,
                            IsPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                            CanPrevious = controls?.IsPreviousEnabled ?? false,
                            CanNext = controls?.IsNextEnabled ?? false,
                            CanPlayPause = controls == null || controls.IsPlayPauseToggleEnabled || controls.IsPlayEnabled || controls.IsPauseEnabled,
                            Position = timeline?.Position ?? TimeSpan.Zero,
                            PositionAt = timeline?.LastUpdatedTime ?? DateTimeOffset.Now,
                            Duration = timeline != null ? timeline.EndTime - timeline.StartTime : TimeSpan.Zero
                        };
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            if (version != _version || _disposed) return; // chegou uma leitura mais nova
            Current = state;
            Changed?.Invoke(state);
        }

        static async Task<ImageSource?> LoadCoverAsync(GlobalSystemMediaTransportControlsSessionMediaProperties props)
        {
            try
            {
                if (props.Thumbnail == null) return null;
                using var ras = await props.Thumbnail.OpenReadAsync();
                using Stream src = ras.AsStreamForRead();
                var ms = new MemoryStream();
                await src.CopyToAsync(ms);
                ms.Position = 0;
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.DecodePixelWidth = 240;
                img.StreamSource = ms;
                img.EndInit();
                img.Freeze();
                return img;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return null;
            }
        }

        /// <summary>"Spotify.exe" → "Spotify"; "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify" → "Spotify"; "MSEdge" → "Edge".</summary>
        internal static string FriendlyAppName(string? aumid)
        {
            if (string.IsNullOrWhiteSpace(aumid)) return "";
            string name = aumid;
            int bang = name.LastIndexOf('!');
            if (bang >= 0 && bang < name.Length - 1) name = name.Substring(bang + 1);
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            int dot = name.LastIndexOf('.');
            if (dot >= 0 && dot < name.Length - 1) name = name.Substring(dot + 1);
            return name.ToLowerInvariant() switch
            {
                "msedge" => "Edge",
                "chrome" => "Chrome",
                "firefox" => "Firefox",
                "app" => "Mídia",
                _ => name.Length > 0 ? char.ToUpperInvariant(name[0]) + name.Substring(1) : name
            };
        }

        public void PlayPause() => _ = Try(s => s.TryTogglePlayPauseAsync().AsTask());
        public void Next() => _ = Try(s => s.TrySkipNextAsync().AsTask());
        public void Previous() => _ = Try(s => s.TrySkipPreviousAsync().AsTask());

        async Task Try(Func<GlobalSystemMediaTransportControlsSession, Task<bool>> action)
        {
            var s = _session;
            if (s == null) return;
            try { await action(s); }
            catch (Exception ex) { Log.Error(ex); }
        }

        public void Dispose()
        {
            _disposed = true;
            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnSessionChanged;
                _session.PlaybackInfoChanged -= OnSessionChanged;
                _session.TimelinePropertiesChanged -= OnSessionChanged;
            }
            _session = null;
        }
    }
}
