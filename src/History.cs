using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NotchyWin
{
    /// <summary>
    /// Uma linha do painel do relógio. As notificações do mesmo app viram um grupo: a mais recente
    /// fica em destaque (com uma "pilha" atrás e o total), e as outras aparecem ao expandir.
    /// </summary>
    public sealed class InboxRow
    {
        public InboxRow(HistoryEntry entry, IReadOnlyList<HistoryEntry> group, bool isChild, bool expanded)
        {
            Entry = entry;
            Group = group;
            IsChild = isChild;
            Expanded = expanded;
        }

        public HistoryEntry Entry { get; }
        /// <summary>Todas as notificações do app, da mais nova para a mais antiga.</summary>
        public IReadOnlyList<HistoryEntry> Group { get; }
        public bool IsChild { get; }
        public bool Expanded { get; }

        public bool IsHead => !IsChild;
        public bool HasMore => IsHead && Group.Count > 1;
        /// <summary>Grupo fechado: a linha representa todas (pilha atrás, ações valem para o grupo).</summary>
        public bool Collapsed => HasMore && !Expanded;
        public bool ShowStack => Collapsed;
        public bool Unread => Collapsed ? Group.Any(e => !e.Read) : !Entry.Read;
        public string CountText => Group.Count > 99 ? "99+" : Group.Count.ToString();
        public string Chevron => Expanded ? "" : "";
        public string ToggleTip => Expanded ? "Recolher" : $"Ver as {Group.Count} de {Entry.AppName}";
        public string RemoveTip => Collapsed ? $"Apagar as {Group.Count}" : "Apagar";
        public string ReadTip => Collapsed && Group.Count(e => !e.Read) > 1
            ? $"Marcar as {Group.Count(e => !e.Read)} de {Entry.AppName} como lidas" : "Marcar como lida";
        public double RowHeight => IsChild ? 54 : 58;
        /// <summary>Altura ocupada na lista (linha + pilha + espaço), para dimensionar o painel.</summary>
        public double Footprint => RowHeight + (ShowStack ? 8 : 0) + 5;
        /// <summary>Linhas que o clique / x afetam.</summary>
        public IEnumerable<HistoryEntry> Targets => Collapsed ? Group : new[] { Entry };
    }

    /// <summary>Uma notificação guardada no histórico (salva em historico.json).</summary>
    public sealed class HistoryEntry : INotifyPropertyChanged
    {
        static readonly CultureInfo PtBr = new CultureInfo("pt-BR");
        bool _read;
        ImageSource? _icon;

        public event PropertyChangedEventHandler? PropertyChanged;

        [JsonPropertyName("idWindows")] public uint WinId { get; set; }
        [JsonPropertyName("appId")] public string AppId { get; set; } = "";
        [JsonPropertyName("app")] public string AppName { get; set; } = "";
        [JsonPropertyName("titulo")] public string Title { get; set; } = "";
        [JsonPropertyName("texto")] public string Body { get; set; } = "";
        [JsonPropertyName("quando")] public DateTimeOffset Time { get; set; }
        [JsonPropertyName("imagem")] public string PictureFile { get; set; } = "";
        [JsonPropertyName("avatar")] public string AvatarFile { get; set; } = "";
        /// <summary>O que o clique faz (abrir a conversa certa etc.), quando a notificação trazia isso.</summary>
        [JsonPropertyName("acao")] public ToastActivation? Activation { get; set; }

        ImageSource? _picture, _avatar;
        bool _pictureLoaded, _avatarLoaded;

        /// <summary>Carregada só quando o item aparece na tela (a lista é virtualizada).</summary>
        [JsonIgnore]
        public ImageSource? Picture
        {
            get
            {
                if (!_pictureLoaded) { _pictureLoaded = true; _picture = NotificationMedia.Load(PictureFile); }
                return _picture;
            }
        }

        [JsonIgnore]
        public ImageSource? Avatar
        {
            get
            {
                if (!_avatarLoaded) { _avatarLoaded = true; _avatar = NotificationMedia.Load(AvatarFile); }
                return _avatar;
            }
        }

        [JsonIgnore] public bool HasPicture => PictureFile.Length > 0 && Picture != null;
        [JsonIgnore] public bool HasAvatar => AvatarFile.Length > 0 && Avatar != null;

        internal void SetMedia(ImageSource? picture, ImageSource? avatar)
        {
            _picture = picture;
            _avatar = avatar;
            _pictureLoaded = _avatarLoaded = true;
        }

        internal void DeleteMedia()
        {
            NotificationMedia.Delete(PictureFile);
            NotificationMedia.Delete(AvatarFile);
        }

        [JsonPropertyName("lida")]
        public bool Read
        {
            get => _read;
            set
            {
                if (_read == value) return;
                _read = value;
                Raise(nameof(Read));
                Raise(nameof(Unread));
            }
        }

        [JsonIgnore] public bool Unread => !Read;

        [JsonIgnore]
        public ImageSource? Icon
        {
            get => _icon;
            set
            {
                _icon = value;
                Raise(nameof(Icon));
                Raise(nameof(HasIcon));
            }
        }

        [JsonIgnore] public bool HasIcon => Icon != null;
        [JsonIgnore] public bool HasBody => !string.IsNullOrWhiteSpace(Body);
        [JsonIgnore] public string GroupKey => string.IsNullOrEmpty(AppId) ? AppName : AppId;
        [JsonIgnore] public bool CanOpen => AppId.Length > 0 && AppId != NotificationItem.InternalAppId;
        [JsonIgnore] public string Initial => AppName.Trim().Length > 0 ? AppName.Trim().Substring(0, 1).ToUpperInvariant() : "•";
        [JsonIgnore] public Brush AvatarBrush => Palette.For(AppName);
        [JsonIgnore] public string TimeText => Time.LocalDateTime.ToString("HH:mm");

        /// <summary>Hora curta para o painel do relógio: "14:32", "ontem" ou "12/03".</summary>
        [JsonIgnore]
        public string ShortWhen
        {
            get
            {
                var t = Time.LocalDateTime;
                if (t.Date == DateTime.Today) return t.ToString("HH:mm");
                if (t.Date == DateTime.Today.AddDays(-1)) return "ontem";
                return t.ToString("dd/MM");
            }
        }

        /// <summary>Texto em uma linha (sem quebras) para o painel do relógio.</summary>
        [JsonIgnore] public string BodyLine => HasBody ? "· " + Body.Replace("\r", " ").Replace("\n", " ") : "";

        /// <summary>Cabeçalho do grupo na janela: "Hoje", "Ontem" ou a data.</summary>
        [JsonIgnore]
        public string DayText
        {
            get
            {
                var day = Time.LocalDateTime.Date;
                var today = DateTime.Today;
                if (day == today) return "Hoje";
                if (day == today.AddDays(-1)) return "Ontem";
                string text = day.ToString(day.Year == today.Year ? "dddd, d 'de' MMMM" : "d 'de' MMMM 'de' yyyy", PtBr);
                return char.ToUpper(text[0], PtBr) + text.Substring(1);
            }
        }

        void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>
    /// Histórico de tudo que o Notchy detectou. Fica em %AppData%\NotchyWin\historico.json,
    /// mais novo primeiro, no máximo <see cref="Max"/> itens. Só pode ser usado na thread da interface.
    /// </summary>
    internal sealed class NotificationHistory
    {
        public const int Max = 1000;

        static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNameCaseInsensitive = true
        };

        readonly DispatcherTimer _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        readonly IconStore _icons = new IconStore();

        public ObservableCollection<HistoryEntry> Items { get; } = new ObservableCollection<HistoryEntry>();

        /// <summary>Disparado quando algo muda (novo item, lido, removido).</summary>
        public event Action? Changed;

        public int UnreadCount => Items.Count(i => !i.Read);

        static string FilePath => Path.Combine(Settings.Folder, "historico.json");

        public NotificationHistory()
        {
            _saveTimer.Tick += (_, _) => SaveNow();
        }

        public void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                var list = JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(FilePath), Options);
                if (list == null) return;
                foreach (var e in list.OrderByDescending(e => e.Time).Take(Max))
                {
                    e.Icon = _icons.Get(e.GroupKey);
                    Items.Add(e);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        public void Add(NotificationItem item)
        {
            if (item.AppId == NotificationItem.InternalAppId) return;
            if (IsKnown(item))
            {
                NotificationMedia.Delete(item.PictureFile);
                NotificationMedia.Delete(item.AvatarFile);
                return;
            }

            string key = item.GroupKey;
            if (item.Icon != null) _icons.Put(key, item.Icon);

            var entry = new HistoryEntry
            {
                WinId = item.Id,
                AppId = item.AppId,
                AppName = item.AppName,
                Title = item.Title,
                Body = item.Body,
                Time = item.Time,
                PictureFile = item.PictureFile,
                AvatarFile = item.AvatarFile,
                Activation = item.Activation,
                Icon = _icons.Get(key) ?? item.Icon
            };
            entry.SetMedia(item.Picture, item.Avatar);

            int idx = 0;
            while (idx < Items.Count && Items[idx].Time > entry.Time) idx++;
            Items.Insert(idx, entry);
            while (Items.Count > Max)
            {
                Items[Items.Count - 1].DeleteMedia();
                Items.RemoveAt(Items.Count - 1);
            }
            Touch();
        }

        public void MarkRead(HistoryEntry entry)
        {
            if (entry.Read) return;
            entry.Read = true;
            Touch();
        }

        /// <summary>Marca como lidas as entradas que correspondem a estas notificações (x / clique na ilha).</summary>
        public void MarkRead(IEnumerable<NotificationItem> items)
        {
            bool any = false;
            foreach (var item in items)
            {
                if (item.AppId == NotificationItem.InternalAppId) continue;
                var entry = Items.FirstOrDefault(e =>
                    !e.Read && e.AppId == item.AppId &&
                    (item.Id != 0 && e.WinId == item.Id || e.Title == item.Title && e.Body == item.Body) &&
                    Math.Abs((e.Time - item.Time).TotalSeconds) < 2);
                if (entry == null) continue;
                entry.Read = true;
                any = true;
            }
            if (any) Touch();
        }

        public void MarkAllRead()
        {
            bool any = false;
            foreach (var e in Items.Where(e => !e.Read))
            {
                e.Read = true;
                any = true;
            }
            if (any) Touch();
        }

        public void Remove(HistoryEntry entry)
        {
            if (!Items.Remove(entry)) return;
            entry.DeleteMedia();
            Touch();
        }

        /// <summary>Marca várias de uma vez (um grupo do painel), avisando só uma vez.</summary>
        public void MarkReadEntries(IEnumerable<HistoryEntry> entries)
        {
            bool any = false;
            foreach (var e in entries.Where(e => !e.Read).ToList())
            {
                e.Read = true;
                any = true;
            }
            if (any) Touch();
        }

        /// <summary>
        /// Clique num grupo (cartão de um app na ilha): marca como lidas todas daquele app até a
        /// mais recente do grupo, inclusive as que chegaram antes e ficaram só no histórico.
        /// </summary>
        public void MarkGroupRead(string groupKey, DateTimeOffset upTo)
        {
            var limit = upTo.AddSeconds(2);
            MarkReadEntries(Items.Where(e => !e.Read && e.GroupKey == groupKey && e.Time <= limit));
        }

        /// <summary>Apaga várias de uma vez (um grupo do painel).</summary>
        public void RemoveEntries(IEnumerable<HistoryEntry> entries)
        {
            bool any = false;
            foreach (var e in entries.ToList())
            {
                if (!Items.Remove(e)) continue;
                e.DeleteMedia();
                any = true;
            }
            if (any) Touch();
        }

        public void Clear()
        {
            foreach (var e in Items) e.DeleteMedia();
            Items.Clear();
            Touch();
        }

        public void SaveNow()
        {
            _saveTimer.Stop();
            try
            {
                Directory.CreateDirectory(Settings.Folder);
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(Items.ToList(), Options));
                File.Move(tmp, FilePath, true);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        /// <summary>Evita repetir a mesma notificação (ex.: lida de novo ao reiniciar o app).</summary>
        bool IsKnown(NotificationItem item) =>
            Items.Take(300).Any(e =>
                e.AppId == item.AppId && e.Title == item.Title && e.Body == item.Body &&
                Math.Abs((e.Time - item.Time).TotalSeconds) < 2);

        void Touch()
        {
            Changed?.Invoke();
            _saveTimer.Stop();
            _saveTimer.Start();
        }
    }

    /// <summary>Guarda o ícone de cada app em %AppData%\NotchyWin\icones para o histórico mostrar depois de reiniciar.</summary>
    internal sealed class IconStore
    {
        readonly Dictionary<string, ImageSource?> _memory = new Dictionary<string, ImageSource?>();

        static string Folder => Path.Combine(Settings.Folder, "icones");

        static string PathFor(string key)
        {
            string hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key))).Substring(0, 16);
            return Path.Combine(Folder, hash + ".png");
        }

        public ImageSource? Get(string key)
        {
            if (_memory.TryGetValue(key, out var cached)) return cached;
            ImageSource? image = null;
            try
            {
                string path = PathFor(key);
                if (File.Exists(path))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.UriSource = new Uri(path);
                    bmp.EndInit();
                    bmp.Freeze();
                    image = IconTools.Normalize(bmp); // ícones salvos por versões antigas também ficam padronizados
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            _memory[key] = image;
            return image;
        }

        public void Put(string key, ImageSource image)
        {
            if (_memory.TryGetValue(key, out var existing) && existing != null) return;
            _memory[key] = image;
            if (image is not BitmapSource bitmap) return;
            try
            {
                // regrava sempre: substitui ícones antigos (sem padronização) pelo atual
                string path = PathFor(key);
                Directory.CreateDirectory(Folder);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(path);
                encoder.Save(stream);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }
}
