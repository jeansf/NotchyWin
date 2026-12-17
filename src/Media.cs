using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace NotchyWin
{
    /// <summary>
    /// Leitura direta do banco de notificações do Windows (wpndatabase.db). A API UserNotificationListener
    /// só entrega texto; o XML completo do toast (com as imagens) fica nesse banco. Usa o SQLite que já vem
    /// no Windows (winsqlite3.dll), sem pacote extra. Só leitura.
    /// </summary>
    internal static class WpnDatabase
    {
        const string Lib = "winsqlite3.dll";
        const int SQLITE_OPEN_READONLY = 1, SQLITE_ROW = 100;
        static readonly IntPtr SQLITE_TRANSIENT = new IntPtr(-1);

        [DllImport(Lib)] static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Lib)] static extern int sqlite3_close_v2(IntPtr db);
        [DllImport(Lib)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport(Lib, CharSet = CharSet.Unicode)] static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int nByte, out IntPtr stmt, IntPtr tail);
        [DllImport(Lib)] static extern int sqlite3_bind_int64(IntPtr stmt, int index, long value);
        [DllImport(Lib, CharSet = CharSet.Unicode)] static extern int sqlite3_bind_text16(IntPtr stmt, int index, string value, int n, IntPtr destructor);
        [DllImport(Lib)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Lib)] static extern IntPtr sqlite3_column_blob(IntPtr stmt, int col);
        [DllImport(Lib)] static extern int sqlite3_column_bytes(IntPtr stmt, int col);
        [DllImport(Lib)] static extern int sqlite3_finalize(IntPtr stmt);

        static string DbPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Microsoft\Windows\Notifications\wpndatabase.db");

        /// <summary>XMLs candidatos: o do mesmo Id e, se não achar, os últimos toasts do mesmo app.</summary>
        public static List<string> GetPayloads(uint id, string aumid)
        {
            var result = new List<string>();
            if (!File.Exists(DbPath)) return result;

            IntPtr db = IntPtr.Zero;
            try
            {
                if (sqlite3_open_v2(Encoding.UTF8.GetBytes(DbPath + "\0"), out db, SQLITE_OPEN_READONLY, IntPtr.Zero) != 0) return result;
                sqlite3_busy_timeout(db, 400);

                Query(db, "SELECT Payload FROM Notification WHERE Id = ?1 AND Type = 'toast'",
                      s => sqlite3_bind_int64(s, 1, id), result);

                if (result.Count == 0 && aumid.Length > 0)
                {
                    Query(db, "SELECT n.Payload FROM Notification n JOIN NotificationHandler h ON h.RecordId = n.HandlerId " +
                              "WHERE h.PrimaryId = ?1 AND n.Type = 'toast' ORDER BY n.ArrivalTime DESC LIMIT 6",
                          s => sqlite3_bind_text16(s, 1, aumid, -1, SQLITE_TRANSIENT), result);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            finally
            {
                if (db != IntPtr.Zero) sqlite3_close_v2(db);
            }
            return result;
        }

        static void Query(IntPtr db, string sql, Action<IntPtr> bind, List<string> into)
        {
            if (sqlite3_prepare16_v2(db, sql, -1, out IntPtr stmt, IntPtr.Zero) != 0) return;
            try
            {
                bind(stmt);
                while (sqlite3_step(stmt) == SQLITE_ROW)
                {
                    int len = sqlite3_column_bytes(stmt, 0);
                    IntPtr ptr = sqlite3_column_blob(stmt, 0);
                    if (len <= 0 || ptr == IntPtr.Zero) continue;
                    var bytes = new byte[len];
                    Marshal.Copy(ptr, bytes, 0, len);
                    into.Add(Encoding.UTF8.GetString(bytes).TrimEnd('\0'));
                }
            }
            finally
            {
                sqlite3_finalize(stmt);
            }
        }
    }

    /// <summary>Imagens de uma notificação, coletadas antes de ela sair da central.</summary>
    internal sealed class PendingMedia
    {
        public byte[]? PictureBytes, AvatarBytes;
        public string? PictureUrl, AvatarUrl;
        public ToastActivation? Activation;
    }

    /// <summary>
    /// Imagens das notificações: a "imagem" (hero/inline, ex.: foto enviada) e o "avatar"
    /// (appLogoOverride, ex.: foto do contato). As cópias ficam em %AppData%\NotchyWin\imagens.
    /// </summary>
    internal static class NotificationMedia
    {
        const int PictureMaxPx = 900, AvatarMaxPx = 160;
        const long MaxDownload = 8 * 1024 * 1024;

        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        static readonly Dictionary<string, string?> InstallPaths = new Dictionary<string, string?>();

        public static string Folder => Path.Combine(Settings.Folder, "imagens");

        /// <summary>
        /// Rápido e síncrono (rodar fora da thread da interface): lê o XML no banco e já copia os
        /// arquivos locais, porque o app pode apagá-los quando a notificação sai da central.
        /// </summary>
        public static PendingMedia? Collect(uint id, string aumid, string titleHint)
        {
            try
            {
                var payloads = WpnDatabase.GetPayloads(id, aumid);
                if (payloads.Count == 0)
                {
                    System.Threading.Thread.Sleep(250); // o Windows pode gravar com um pequeno atraso
                    payloads = WpnDatabase.GetPayloads(id, aumid);
                }

                XDocument? doc = null;
                foreach (var xml in payloads)
                {
                    var d = TryParse(xml);
                    if (d == null) continue;
                    if (payloads.Count == 1 || FirstText(d) == titleHint) { doc = d; break; }
                }
                if (doc == null) return null;

                // o que o clique e os botões da notificação fazem (só o que dá para executar de verdade)
                var media = new PendingMedia { Activation = ToastActivation.Parse(doc, aumid) };

                var (pictureSrc, avatarSrc) = FindImages(doc);
                if (pictureSrc != null)
                {
                    if (IsRemote(pictureSrc)) media.PictureUrl = pictureSrc;
                    else media.PictureBytes = ReadLocal(pictureSrc, aumid);
                }
                if (avatarSrc != null)
                {
                    if (IsRemote(avatarSrc)) media.AvatarUrl = avatarSrc;
                    else media.AvatarBytes = ReadLocal(avatarSrc, aumid);
                }
                return media;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return null;
            }
        }

        /// <summary>Baixa o que for remoto, reduz, salva a cópia e devolve as imagens prontas (congeladas).</summary>
        public static async Task<(BitmapSource? picture, string pictureFile, BitmapSource? avatar, string avatarFile)> FinishAsync(PendingMedia? media)
        {
            if (media == null) return (null, "", null, "");
            try
            {
                byte[]? pic = media.PictureBytes ?? (media.PictureUrl != null ? await DownloadAsync(media.PictureUrl) : null);
                byte[]? ava = media.AvatarBytes ?? (media.AvatarUrl != null ? await DownloadAsync(media.AvatarUrl) : null);
                return await Task.Run(() =>
                {
                    var (p, pf) = SaveCopy(pic, PictureMaxPx);
                    var (a, af) = SaveCopy(ava, AvatarMaxPx);
                    return (p, pf, a, af);
                });
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return (null, "", null, "");
            }
        }

        public static BitmapSource? Load(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            try
            {
                string path = Path.Combine(Folder, Path.GetFileName(file));
                if (!File.Exists(path)) return null;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(path);
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return null;
            }
        }

        public static void Delete(string? file)
        {
            if (string.IsNullOrEmpty(file)) return;
            try { File.Delete(Path.Combine(Folder, Path.GetFileName(file))); }
            catch (Exception ex) { Log.Error(ex); }
        }

        // ------------------------------------------------------------------ XML

        static XDocument? TryParse(string xml)
        {
            try { return XDocument.Parse(xml); }
            catch { return null; }
        }

        static string FirstText(XDocument doc) =>
            doc.Descendants().Where(e => e.Name.LocalName == "text")
               .Select(e => e.Value.Trim()).FirstOrDefault(t => t.Length > 0) ?? "";

        /// <summary>hero/inline = imagem grande; appLogoOverride (ou template antigo ToastImage*) = avatar.</summary>
        static (string? picture, string? avatar) FindImages(XDocument doc)
        {
            string? hero = null, inline = null, avatar = null;
            foreach (var binding in doc.Descendants().Where(e => e.Name.LocalName == "binding"))
            {
                bool legacy = ((string?)binding.Attribute("template") ?? "").StartsWith("ToastImage", StringComparison.OrdinalIgnoreCase);
                foreach (var img in binding.Descendants().Where(e => e.Name.LocalName == "image"))
                {
                    string src = ((string?)img.Attribute("src") ?? "").Trim();
                    if (src.Length == 0) continue;
                    string placement = (string?)img.Attribute("placement") ?? "";
                    if (legacy || placement.Equals("appLogoOverride", StringComparison.OrdinalIgnoreCase)) avatar ??= src;
                    else if (placement.Equals("hero", StringComparison.OrdinalIgnoreCase)) hero ??= src;
                    else inline ??= src;
                }
            }
            return (hero ?? inline, avatar);
        }

        // ------------------------------------------------------------------ arquivos

        static bool IsRemote(string src) =>
            src.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            src.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

        static byte[]? ReadLocal(string src, string aumid)
        {
            string? path = ResolveLocal(src, aumid);
            if (path == null) return null;
            try
            {
                var info = new FileInfo(path);
                return info.Length > 0 && info.Length <= MaxDownload ? File.ReadAllBytes(path) : null;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return null;
            }
        }

        /// <summary>file:///, caminho absoluto, ms-appdata:/// e ms-appx:/// (apps da Store).</summary>
        static string? ResolveLocal(string src, string aumid)
        {
            string? path = null;
            if (Uri.TryCreate(src, UriKind.Absolute, out var uri))
            {
                string rest = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/').Replace('/', '\\');
                string? pfn = PackageFamily(aumid);
                if (uri.IsFile)
                {
                    path = uri.LocalPath;
                }
                else if (uri.Scheme.Equals("ms-appdata", StringComparison.OrdinalIgnoreCase) && pfn != null)
                {
                    int slash = rest.IndexOf('\\');
                    string kind = slash > 0 ? rest.Substring(0, slash) : rest;
                    string file = slash > 0 ? rest.Substring(slash + 1) : "";
                    string? folder = kind.ToLowerInvariant() switch
                    {
                        "local" => "LocalState",
                        "roaming" => "RoamingState",
                        "temp" => "TempState",
                        _ => null
                    };
                    if (folder != null)
                        path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", pfn, folder, file);
                }
                else if (uri.Scheme.Equals("ms-appx", StringComparison.OrdinalIgnoreCase) && pfn != null)
                {
                    string? install = InstallPath(pfn);
                    if (install != null) path = WithScaleFallback(Path.Combine(install, rest));
                }
            }
            else if (Path.IsPathRooted(src))
            {
                path = src;
            }
            return path != null && File.Exists(path) ? path : null;
        }

        /// <summary>Recursos da Store costumam existir só como "nome.scale-200.png".</summary>
        static string WithScaleFallback(string path)
        {
            if (File.Exists(path)) return path;
            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (dir == null || !Directory.Exists(dir)) return path;
                string name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
                return Directory.GetFiles(dir, name + ".*" + ext)
                    .OrderByDescending(f => new FileInfo(f).Length)
                    .FirstOrDefault() ?? path;
            }
            catch { return path; }
        }

        internal static string? PackageFamily(string aumid)
        {
            int bang = aumid.IndexOf('!');
            return bang > 0 ? aumid.Substring(0, bang) : null;
        }

        internal static string? InstallPath(string pfn)
        {
            lock (InstallPaths)
            {
                if (InstallPaths.TryGetValue(pfn, out var cached)) return cached;
                string? path = null;
                try
                {
                    var pm = new Windows.Management.Deployment.PackageManager();
                    path = pm.FindPackagesForUser(string.Empty, pfn).FirstOrDefault()?.InstalledPath;
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
                InstallPaths[pfn] = path;
                return path;
            }
        }

        static async Task<byte[]?> DownloadAsync(string url)
        {
            try
            {
                using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                if (!response.IsSuccessStatusCode) return null;
                if (response.Content.Headers.ContentLength > MaxDownload) return null;
                var bytes = await response.Content.ReadAsByteArrayAsync();
                return bytes.Length <= MaxDownload ? bytes : null;
            }
            catch (Exception ex)
            {
                Log.Info("Não foi possível baixar a imagem da notificação: " + ex.Message);
                return null;
            }
        }

        /// <summary>Decodifica, reduz para no máximo <paramref name="maxPx"/> e salva (PNG se tiver transparência, senão JPG).</summary>
        static (BitmapSource? image, string file) SaveCopy(byte[]? data, int maxPx)
        {
            if (data == null || data.Length == 0) return (null, "");
            try
            {
                BitmapSource frame;
                using (var ms = new MemoryStream(data))
                {
                    var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    frame = decoder.Frames[0];
                }

                double scale = Math.Min(1.0, (double)maxPx / Math.Max(frame.PixelWidth, frame.PixelHeight));
                BitmapSource image = scale < 1.0 ? new TransformedBitmap(frame, new ScaleTransform(scale, scale)) : frame;

                bool alpha = image.Format == PixelFormats.Bgra32 || image.Format == PixelFormats.Pbgra32 ||
                             image.Format == PixelFormats.Indexed8 || image.Format == PixelFormats.Prgba64 || image.Format == PixelFormats.Rgba64;
                BitmapEncoder encoder = alpha ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 88 };
                encoder.Frames.Add(BitmapFrame.Create(image));

                Directory.CreateDirectory(Folder);
                string file = Guid.NewGuid().ToString("N") + (alpha ? ".png" : ".jpg");
                using (var fs = File.Create(Path.Combine(Folder, file)))
                    encoder.Save(fs);

                image.Freeze();
                return (image, file);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return (null, "");
            }
        }
    }

    /// <summary>
    /// Padroniza os ícones dos apps: corta as bordas transparentes e centraliza num quadrado de 96 px.
    /// Ícones "cheios" (quase todo opaco) ocupam o quadrado inteiro; os demais ficam com margem igual,
    /// para todos parecerem do mesmo tamanho no azulejo arredondado.
    /// </summary>
    internal static class IconTools
    {
        const int Size = 96;
        const double GlyphRatio = 0.66;

        public static BitmapSource? Normalize(BitmapSource? source)
        {
            if (source == null) return null;
            try
            {
                var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                int w = bgra.PixelWidth, h = bgra.PixelHeight;
                if (w == 0 || h == 0) return null;
                var px = new byte[w * h * 4];
                bgra.CopyPixels(px, w * 4, 0);

                int minX = w, minY = h, maxX = -1, maxY = -1;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        if (px[(y * w + x) * 4 + 3] <= 24) continue;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                if (maxX < 0) return null;

                int cw = maxX - minX + 1, ch = maxY - minY + 1;
                int opaque = 0;
                for (int y = minY; y <= maxY; y++)
                    for (int x = minX; x <= maxX; x++)
                        if (px[(y * w + x) * 4 + 3] > 200) opaque++;
                bool fullBleed = opaque >= cw * ch * 0.88 && Math.Abs(cw - ch) <= Math.Max(cw, ch) * 0.1;

                var crop = new CroppedBitmap(bgra, new Int32Rect(minX, minY, cw, ch));
                double box = fullBleed ? Size : Size * GlyphRatio;
                double scale = box / Math.Max(cw, ch);
                double dw = cw * scale, dh = ch * scale;

                var visual = new DrawingVisual();
                RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
                using (var dc = visual.RenderOpen())
                    dc.DrawImage(crop, new Rect((Size - dw) / 2, (Size - dh) / 2, dw, dh));

                var result = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
                result.Render(visual);
                result.Freeze();
                return result;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return source;
            }
        }
    }
}
