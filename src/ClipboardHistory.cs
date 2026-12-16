using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NotchyWin
{
    /// <summary>Um item copiado (texto ou imagem), salvo em areatransferencia.json.</summary>
    public sealed class ClipEntry
    {
        static readonly CultureInfo PtBr = new CultureInfo("pt-BR");
        const double ListW = 386;      // largura útil da linha no painel
        const double MaxThumbH = 120;  // imagem: altura máxima da miniatura
        const double LineH = 18;

        [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString("N");
        [JsonPropertyName("tipo")] public string Kind { get; set; } = "texto"; // texto | imagem
        [JsonPropertyName("texto")] public string Text { get; set; } = "";
        [JsonPropertyName("imagem")] public string ImageFile { get; set; } = "";
        [JsonPropertyName("largura")] public int PixelWidth { get; set; }
        [JsonPropertyName("altura")] public int PixelHeight { get; set; }
        [JsonPropertyName("hash")] public string Hash { get; set; } = "";
        [JsonPropertyName("hora")] public DateTime Time { get; set; } = DateTime.Now;

        [JsonIgnore] public bool IsImage => Kind == "imagem";
        [JsonIgnore] public bool IsText => !IsImage;

        /// <summary>Até duas linhas do texto, sem os espaços/linhas em branco do começo.</summary>
        [JsonIgnore]
        public string Preview
        {
            get
            {
                var lines = Text.Replace("\r", "").Split('\n')
                    .Select(l => l.Replace('\t', ' ').TrimEnd())
                    .SkipWhile(string.IsNullOrWhiteSpace)
                    .Take(3)
                    .ToList();
                string s = string.Join("\n", lines).Trim();
                return s.Length > 400 ? s.Substring(0, 400) : s;
            }
        }

        [JsonIgnore]
        public string InfoText
        {
            get
            {
                string what = IsImage ? $"Imagem · {PixelWidth}×{PixelHeight}"
                    : Text.Length == 1 ? "1 caractere" : $"{Text.Length:N0} caracteres".Replace(",", ".");
                return $"{what} · {WhenText}";
            }
        }

        [JsonIgnore]
        public string WhenText
        {
            get
            {
                var d = Time.Date;
                if (d == DateTime.Today) return Time.ToString("HH:mm", PtBr);
                if (d == DateTime.Today.AddDays(-1)) return "ontem, " + Time.ToString("HH:mm", PtBr);
                return Time.ToString("d MMM, HH:mm", PtBr).Replace(".", "");
            }
        }

        /// <summary>Linhas que o texto ocupa na prévia (1 ou 2), estimado pelo tamanho.</summary>
        [JsonIgnore]
        public int PreviewLines
        {
            get
            {
                string p = Preview;
                if (p.Contains('\n')) return 2;
                return p.Length > 46 ? 2 : 1;
            }
        }

        [JsonIgnore] public double TextHeight => PreviewLines * LineH;

        [JsonIgnore]
        public double ThumbWidth
        {
            get
            {
                if (PixelWidth <= 0 || PixelHeight <= 0) return 0;
                double w = Math.Min(ListW - 60, PixelWidth);
                double h = w * PixelHeight / PixelWidth;
                if (h > MaxThumbH) w = MaxThumbH * PixelWidth / PixelHeight;
                return Math.Max(24, Math.Round(w));
            }
        }

        [JsonIgnore]
        public double ThumbHeight => PixelWidth <= 0 ? 0 : Math.Max(24, Math.Round(ThumbWidth * PixelHeight / PixelWidth));

        /// <summary>Altura da linha no painel (para dimensionar o painel antes do layout).</summary>
        [JsonIgnore] public double RowHeight => 20 + (IsImage ? ThumbHeight : TextHeight) + 6 + 16;
        [JsonIgnore] public double Footprint => RowHeight + 5;

        BitmapImage? _thumb;
        [JsonIgnore]
        public BitmapImage? Thumb
        {
            get
            {
                if (!IsImage || _thumb != null) return _thumb;
                try
                {
                    string path = Path.Combine(ClipboardHistory.ImageFolder, ImageFile);
                    if (!File.Exists(path)) return null;
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = (int)Math.Max(48, ThumbWidth * 2);
                    bmp.UriSource = new Uri(path);
                    bmp.EndInit();
                    bmp.Freeze();
                    _thumb = bmp;
                }
                catch (Exception ex) { Log.Error(ex); }
                return _thumb;
            }
        }
    }

    /// <summary>
    /// Histórico da área de transferência (opção areaTransferencia): escuta WM_CLIPBOARDUPDATE numa
    /// janela só de mensagens, guarda texto e imagens (até <see cref="MaxItems"/>), mais novo primeiro.
    /// Respeita os formatos que gerenciadores de senha usam para pedir que o conteúdo não seja guardado.
    /// Só mexer na thread da interface.
    /// </summary>
    public sealed class ClipboardHistory
    {
        public const int MaxItems = 50;
        const int MaxTextLength = 20000;
        const int WM_CLIPBOARDUPDATE = 0x031D;

        [DllImport("user32.dll", SetLastError = true)] static extern bool AddClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll", SetLastError = true)] static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = false,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static string FilePath => Path.Combine(Settings.Folder, "areatransferencia.json");
        public static string ImageFolder => Path.Combine(Settings.Folder, "areatransferencia");

        public ObservableCollection<ClipEntry> Items { get; } = new ObservableCollection<ClipEntry>();
        public event Action? Changed;

        HwndSource? _source;
        readonly DispatcherTimer _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        readonly DispatcherTimer _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        DateTime _ignoreUntil;

        public ClipboardHistory()
        {
            _debounce.Tick += (_, _) => { _debounce.Stop(); Capture(); };
            _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
        }

        public bool IsRunning => _source != null;

        public void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                var list = JsonSerializer.Deserialize<ClipEntry[]>(File.ReadAllText(FilePath), Options);
                if (list == null) return;
                Items.Clear();
                foreach (var e in list.Take(MaxItems))
                    if (!e.IsImage || File.Exists(Path.Combine(ImageFolder, e.ImageFile))) Items.Add(e);
            }
            catch (Exception ex) { Log.Error(ex); }
        }

        public void SaveNow()
        {
            try
            {
                Directory.CreateDirectory(Settings.Folder);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(Items.ToArray(), Options));
            }
            catch (Exception ex) { Log.Error(ex); }
        }

        void SaveLater()
        {
            _saveTimer.Stop();
            _saveTimer.Start();
            Changed?.Invoke();
        }

        /// <summary>Começa a escutar a área de transferência (uma janela só de mensagens).</summary>
        public void Start()
        {
            if (_source != null) return;
            try
            {
                var p = new HwndSourceParameters("NotchyClipboard")
                {
                    ParentWindow = new IntPtr(-3), // HWND_MESSAGE
                    Width = 0,
                    Height = 0,
                    WindowStyle = 0
                };
                _source = new HwndSource(p);
                _source.AddHook(WndProc);
                if (!AddClipboardFormatListener(_source.Handle))
                    Log.Info("AddClipboardFormatListener falhou: " + Marshal.GetLastWin32Error());
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                _source = null;
            }
        }

        public void Stop()
        {
            _debounce.Stop();
            if (_source == null) return;
            try
            {
                RemoveClipboardFormatListener(_source.Handle);
                _source.RemoveHook(WndProc);
                _source.Dispose();
            }
            catch (Exception ex) { Log.Error(ex); }
            _source = null;
        }

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_CLIPBOARDUPDATE)
            {
                // os apps gravam vários formatos em sequência: espera assentar
                _debounce.Stop();
                _debounce.Start();
            }
            return IntPtr.Zero;
        }

        void Capture()
        {
            if (DateTime.Now < _ignoreUntil) return; // fomos nós que copiamos (clique num item)
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    ReadClipboard();
                    return;
                }
                catch (COMException)
                {
                    // outro programa está com a área de transferência aberta: tenta de novo
                    System.Threading.Thread.Sleep(60);
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                    return;
                }
            }
        }

        void ReadClipboard()
        {
            var data = System.Windows.Clipboard.GetDataObject();
            if (data == null) return;

            // gerenciadores de senha (e o próprio Windows) marcam o que não deve ir para históricos
            if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing")) return;
            if (data.GetDataPresent("Clipboard Viewer Ignore")) return;
            if (data.GetDataPresent("CanIncludeInClipboardHistory") &&
                data.GetData("CanIncludeInClipboardHistory") is MemoryStream ms)
            {
                var bytes = ms.ToArray();
                if (bytes.Length >= 4 && BitConverter.ToInt32(bytes, 0) == 0) return;
            }

            if (data.GetDataPresent(System.Windows.DataFormats.UnicodeText))
            {
                string? text = data.GetData(System.Windows.DataFormats.UnicodeText) as string;
                if (!string.IsNullOrWhiteSpace(text)) AddText(text);
                return;
            }
            if (System.Windows.Clipboard.ContainsImage())
            {
                var img = System.Windows.Clipboard.GetImage();
                if (img != null) AddImage(img);
            }
        }

        /// <summary>Guarda um texto (ou sobe para o topo, se já existe).</summary>
        internal void AddText(string text)
        {
            if (text.Length > MaxTextLength) text = text.Substring(0, MaxTextLength);
            var existing = Items.FirstOrDefault(e => e.IsText && e.Text == text);
            if (existing != null)
            {
                MoveToTop(existing);
                return;
            }
            Items.Insert(0, new ClipEntry { Kind = "texto", Text = text, Time = DateTime.Now });
            Trim();
            SaveLater();
        }

        /// <summary>Guarda uma imagem como PNG em areatransferencia\ (ou sobe a igual para o topo).</summary>
        internal void AddImage(BitmapSource image)
        {
            // algumas cópias vêm com o canal alfa zerado (DIB de 32 bits): trata como opaca
            BitmapSource src = image.Format == System.Windows.Media.PixelFormats.Bgra32 || image.Format == System.Windows.Media.PixelFormats.Pbgra32
                ? FixAlpha(image) : image;

            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            byte[] png;
            using (var mem = new MemoryStream())
            {
                enc.Save(mem);
                png = mem.ToArray();
            }
            string hash = Convert.ToHexString(SHA1.HashData(png));
            var existing = Items.FirstOrDefault(e => e.IsImage && e.Hash == hash);
            if (existing != null)
            {
                MoveToTop(existing);
                return;
            }

            Directory.CreateDirectory(ImageFolder);
            var entry = new ClipEntry
            {
                Kind = "imagem",
                Hash = hash,
                PixelWidth = src.PixelWidth,
                PixelHeight = src.PixelHeight,
                Time = DateTime.Now
            };
            entry.ImageFile = entry.Id + ".png";
            File.WriteAllBytes(Path.Combine(ImageFolder, entry.ImageFile), png);
            Items.Insert(0, entry);
            Trim();
            SaveLater();
        }

        /// <summary>Se todos os pixels têm alfa 0, a imagem não usa transparência: deixa opaca.</summary>
        static BitmapSource FixAlpha(BitmapSource image)
        {
            int stride = image.PixelWidth * 4;
            var pixels = new byte[stride * image.PixelHeight];
            image.CopyPixels(pixels, stride, 0);
            for (int i = 3; i < pixels.Length; i += 4)
                if (pixels[i] != 0) return image;
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            var fixedImg = BitmapSource.Create(image.PixelWidth, image.PixelHeight, image.DpiX, image.DpiY,
                System.Windows.Media.PixelFormats.Bgra32, null, pixels, stride);
            fixedImg.Freeze();
            return fixedImg;
        }

        void MoveToTop(ClipEntry entry)
        {
            entry.Time = DateTime.Now;
            int i = Items.IndexOf(entry);
            // remove e insere de novo para a lista redesenhar a hora
            Items.RemoveAt(i);
            Items.Insert(0, entry);
            SaveLater();
        }

        void Trim()
        {
            while (Items.Count > MaxItems)
            {
                var last = Items[Items.Count - 1];
                Items.RemoveAt(Items.Count - 1);
                DeleteFile(last);
            }
        }

        /// <summary>Clique no item: volta para a área de transferência (e para o topo da lista).</summary>
        public bool CopyBack(ClipEntry entry)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    _ignoreUntil = DateTime.Now.AddMilliseconds(700);
                    if (entry.IsImage)
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.UriSource = new Uri(Path.Combine(ImageFolder, entry.ImageFile));
                        bmp.EndInit();
                        System.Windows.Clipboard.SetImage(bmp);
                    }
                    else
                    {
                        System.Windows.Clipboard.SetText(entry.Text);
                    }
                    if (Items.IndexOf(entry) > 0) MoveToTop(entry);
                    return true;
                }
                catch (COMException)
                {
                    System.Threading.Thread.Sleep(50);
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                    return false;
                }
            }
            return false;
        }

        public void Remove(ClipEntry entry)
        {
            if (!Items.Remove(entry)) return;
            DeleteFile(entry);
            SaveLater();
        }

        public void Clear()
        {
            Items.Clear();
            try
            {
                if (Directory.Exists(ImageFolder)) Directory.Delete(ImageFolder, true);
            }
            catch (Exception ex) { Log.Error(ex); }
            SaveLater();
        }

        static void DeleteFile(ClipEntry entry)
        {
            if (!entry.IsImage) return;
            try { File.Delete(Path.Combine(ImageFolder, entry.ImageFile)); }
            catch (Exception ex) { Log.Error(ex); }
        }
    }
}
