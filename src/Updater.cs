using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NotchyWin
{
    /// <summary>
    /// Atualização automática usando só o GitHub: consulta a última Release de jeansf/NotchyWin,
    /// compara com a versão do exe, baixa o MSI anexado e instala em silêncio (o MSI é por usuário,
    /// não pede administrador, fecha o Notchy e reabre no fim). Só atualiza a cópia instalada pelo MSI.
    /// </summary>
    internal sealed class Updater
    {
        const string Repo = "jeansf/NotchyWin";
        const string LatestApi = "https://api.github.com/repos/" + Repo + "/releases/latest";
        public const string ReleasesPage = "https://github.com/" + Repo + "/releases";

        static readonly HttpClient Http = CreateClient();

        readonly App _app;
        readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        bool _busy;

        public Updater(App app)
        {
            _app = app;
            _timer.Tick += async (_, _) => await CheckAsync(manual: false);
        }

        /// <summary>Versão deste exe (vem do -p:Version do build; o CI usa a versão da Release).</summary>
        public static Version Current
        {
            get
            {
                var v = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0);
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
        }

        public static string CurrentText => Current.ToString(3);

        /// <summary>True quando este exe é o instalado pelo MSI (o dev em dist\ não se atualiza).</summary>
        public static bool IsInstalledCopy
        {
            get
            {
                try
                {
                    using var key = Registry.CurrentUser.OpenSubKey(@"Software\NotchyWin");
                    if (key?.GetValue("InstallPath") is not string installed || installed.Length == 0) return false;
                    string a = Path.GetFullPath(installed).TrimEnd('\\');
                    string b = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\');
                    return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
                }
                catch { return false; }
            }
        }

        static string DownloadFolder => Path.Combine(Path.GetTempPath(), "NotchyWin-update");

        /// <summary>Primeira verificação 20 s depois de abrir; depois a cada 6 horas.</summary>
        public void Start()
        {
            CleanOldDownloads();
            var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            first.Tick += async (_, _) =>
            {
                first.Stop();
                _timer.Start();
                await CheckAsync(manual: false);
            };
            first.Start();
        }

        /// <param name="manual">Pedido pelo menu: sempre dá uma resposta na ilha.</param>
        public async Task CheckAsync(bool manual)
        {
            if (_busy) return;
            if (!manual && !App.Settings.AtualizarAutomaticamente) return;
            _busy = true;
            try
            {
                var latest = await GetLatestAsync();
                if (latest == null)
                {
                    if (manual) _app.Notify("Não foi possível verificar", "Sem conexão com o GitHub agora. Tente de novo mais tarde.");
                    return;
                }

                if (latest.Version <= Current)
                {
                    if (manual) _app.Notify("Você já tem a versão mais nova", "Notchy v" + CurrentText);
                    return;
                }

                if (!IsInstalledCopy)
                {
                    if (manual)
                        _app.Notify("Versão nova disponível: " + latest.Tag,
                            "A atualização automática só funciona no Notchy instalado pelo instalador. Baixe em github.com/" + Repo + "/releases.");
                    return;
                }

                if (latest.MsiUrl == null) return;

                _app.Notify("Atualizando o Notchy", "Baixando a versão " + latest.Tag + "…");
                string? msi = await DownloadAsync(latest);
                if (msi == null)
                {
                    _app.Notify("Não foi possível atualizar", "O download da versão " + latest.Tag + " falhou. O Notchy tenta de novo mais tarde.");
                    return;
                }

                _app.Notify("Atualizando o Notchy", "Instalando a versão " + latest.Tag + ". O Notchy fecha e reabre sozinho.");
                await Task.Delay(TimeSpan.FromSeconds(3)); // dá tempo de ver o aviso

                Log.Info("Instalando atualização " + latest.Tag + " a partir de " + msi);
                Process.Start(new ProcessStartInfo("msiexec.exe", "/i \"" + msi + "\" /qn /norestart") { UseShellExecute = false });
                _app.Quit(); // fecha direitinho (salva o histórico) antes do MSI trocar o exe
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                if (manual) _app.Notify("Não foi possível verificar", "Veja o log em %AppData%\\NotchyWin\\log.txt.");
            }
            finally
            {
                _busy = false;
            }
        }

        sealed class Release
        {
            public string Tag = "";
            public Version Version = new Version(0, 0, 0);
            public string? MsiUrl, MsiName, Sha256;
            public long MsiSize;
        }

        static async Task<Release?> GetLatestAsync()
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                using var response = await Http.GetAsync(LatestApi, cts.Token);
                if (!response.IsSuccessStatusCode) return null;
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var root = doc.RootElement;

                string tag = root.GetProperty("tag_name").GetString() ?? "";
                if (!Version.TryParse(tag.TrimStart('v', 'V'), out var parsed)) return null;
                if (root.TryGetProperty("draft", out var draft) && draft.GetBoolean()) return null;
                if (root.TryGetProperty("prerelease", out var pre) && pre.GetBoolean()) return null;

                var release = new Release
                {
                    Tag = tag,
                    Version = new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build))
                };

                foreach (var asset in root.GetProperty("assets").EnumerateArray())
                {
                    string name = asset.GetProperty("name").GetString() ?? "";
                    if (!name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)) continue;
                    release.MsiName = name;
                    release.MsiUrl = asset.GetProperty("browser_download_url").GetString();
                    release.MsiSize = asset.GetProperty("size").GetInt64();
                    // o GitHub informa o SHA-256 dos arquivos da Release ("sha256:...")
                    if (asset.TryGetProperty("digest", out var digest) && digest.ValueKind == JsonValueKind.String)
                    {
                        string d = digest.GetString() ?? "";
                        if (d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) release.Sha256 = d.Substring(7);
                    }
                    break;
                }
                return release;
            }
            catch (Exception ex)
            {
                Log.Info("Verificação de atualização falhou: " + ex.Message);
                return null;
            }
        }

        static async Task<string?> DownloadAsync(Release release)
        {
            string path = Path.Combine(DownloadFolder, Path.GetFileName(release.MsiName ?? "NotchyWin.msi"));
            try
            {
                Directory.CreateDirectory(DownloadFolder);
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(15));
                using (var response = await Http.GetAsync(release.MsiUrl, HttpCompletionOption.ResponseHeadersRead, cts.Token))
                {
                    response.EnsureSuccessStatusCode();
                    await using var src = await response.Content.ReadAsStreamAsync(cts.Token);
                    await using var dst = File.Create(path);
                    await src.CopyToAsync(dst, cts.Token);
                }

                var info = new FileInfo(path);
                if (release.MsiSize > 0 && info.Length != release.MsiSize)
                {
                    Log.Info($"Atualização: tamanho diferente do esperado ({info.Length} != {release.MsiSize}).");
                    File.Delete(path);
                    return null;
                }

                if (release.Sha256 != null)
                {
                    string hash;
                    await using (var fs = File.OpenRead(path))
                        hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, cts.Token));
                    if (!hash.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        Log.Info("Atualização: SHA-256 não confere, download descartado.");
                        File.Delete(path);
                        return null;
                    }
                }
                return path;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                try { File.Delete(path); } catch { /* ignore */ }
                return null;
            }
        }

        static void CleanOldDownloads()
        {
            try
            {
                if (Directory.Exists(DownloadFolder)) Directory.Delete(DownloadFolder, true);
            }
            catch { /* pode estar em uso pelo msiexec; tenta na próxima */ }
        }

        static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan }; // cada chamada usa o próprio limite
            client.DefaultRequestHeaders.UserAgent.ParseAdd("NotchyWin/" + CurrentText);
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }
    }
}
