using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NotchyWin
{
    /// <summary>Configurações lidas de %AppData%\NotchyWin\config.json.</summary>
    public sealed class Settings
    {
        static readonly string[] HelpText =
        {
            "duracaoSegundos: quanto tempo a notificação fica na tela (2 a 30).",
            "estilo: \"ilha\" (flutuante, tipo Dynamic Island) ou \"notch\" (colado na borda de cima).",
            "aparencia: \"vidro\" (padrão; translúcido, igual ao DockWin) ou \"solido\" (preto).",
            "monitor: \"ativo\" (monitor da janela em foco, ex.: o do jogo) ou \"principal\".",
            "modoCompacto: \"telaCheia\" (só uma pílula discreta em jogos/vídeos em tela cheia), \"sempre\" ou \"nunca\". Passe o mouse para expandir.",
            "supressao: \"naoPerturbe\" (recomendado: ligue o Não incomodar do Windows) ou \"remover\" (apaga a notificação nativa assim que chega; o banner do Windows pode piscar por um instante e ela some da central).",
            "limparCentral: depois que o Notchy guarda a notificação no histórico, ela é apagada da central do Windows.",
            "som / somEmTelaCheia: toca um som ao chegar notificação. tipoSom: \"notchy\" (som próprio, suave) ou \"windows\". volumeSom: 0 a 100 (50 = volume original do som). arquivoSom: caminho de um .wav seu (opcional; tem prioridade).",
            "relogio: hora na pílula do topo (clique para o calendário). mostrarData: mostra a data ao lado da hora. sininho: sininho com as não lidas na pílula (clique para as notificações). A pílula mostra só as partes ligadas (hora, mídia, área de transferência, sininho); com todas desligadas ela some e o Notchy só aparece quando chega notificação.",
            "ocultarAutomaticamente: a pílula some e volta quando o mouse encosta no topo da tela, em cima dela (notificações aparecem normalmente). ocultarSoMaximizada: com ocultarAutomaticamente, só some quando há uma janela maximizada (ou encaixada no topo) naquela tela. Atalho: clique do meio na ilha liga/desliga ocultarAutomaticamente (ao ligar, some na hora se a regra deixar).",
            "midia: com algo tocando (Spotify, navegador...), a pílula mostra a capa e o painel ganha a aba Mídia com os controles.",
            "areaTransferencia: guarda o que é copiado (texto e imagens, até 50 itens) na aba Área de transferência do painel; clique num item para copiar de novo. Desligado, o histórico é apagado.",
            "abrirAppAoClicar: clicar na notificação abre o app que a enviou.",
            "ignorarApps: apps que o Notchy deixa por conta do Windows. Ex.: [\"Teams\", \"Steam\"].",
            "maxAppsVisiveis: quantos apps diferentes aparecem empilhados ao mesmo tempo (1 a 6).",
            "escala: tamanho da ilha (0.8 a 1.6).",
            "atualizarAutomaticamente: ao abrir (e a cada 6 h) procura versão nova no GitHub e instala sozinho (só no Notchy instalado pelo MSI).",
            "Prefira editar pela janela: clique com o botão direito no ícone da bandeja > Configurações…"
        };

        [JsonPropertyName("_ajuda")] public string[] Ajuda { get; set; } = HelpText;
        [JsonPropertyName("duracaoSegundos")] public double DuracaoSegundos { get; set; } = 5;
        [JsonPropertyName("estilo")] public string Estilo { get; set; } = "ilha";
        [JsonPropertyName("aparencia")] public string Aparencia { get; set; } = "vidro";
        [JsonPropertyName("monitor")] public string Monitor { get; set; } = "ativo";
        [JsonPropertyName("modoCompacto")] public string ModoCompacto { get; set; } = "telaCheia";
        [JsonPropertyName("supressao")] public string Supressao { get; set; } = "naoPerturbe";
        [JsonPropertyName("limparCentral")] public bool LimparCentral { get; set; } = true;
        [JsonPropertyName("som")] public bool Som { get; set; } = true;
        [JsonPropertyName("somEmTelaCheia")] public bool SomEmTelaCheia { get; set; } = false;
        [JsonPropertyName("tipoSom")] public string TipoSom { get; set; } = "notchy";
        [JsonPropertyName("volumeSom")] public int VolumeSom { get; set; } = 50;
        [JsonPropertyName("relogio")] public bool Relogio { get; set; } = true;
        [JsonPropertyName("mostrarData")] public bool MostrarData { get; set; } = false;
        /// <summary>Sininho na pílula. Null = config antigo sem a chave: segue o "relogio" de antes (ver Normalize).</summary>
        [JsonPropertyName("sininho")] public bool? Sininho { get; set; }
        [JsonPropertyName("ocultarAutomaticamente")] public bool OcultarAutomaticamente { get; set; } = false;
        [JsonPropertyName("ocultarSoMaximizada")] public bool OcultarSoMaximizada { get; set; } = true;
        [JsonPropertyName("midia")] public bool Midia { get; set; } = true;
        [JsonPropertyName("areaTransferencia")] public bool AreaTransferencia { get; set; } = false;
        [JsonPropertyName("arquivoSom")] public string ArquivoSom { get; set; } = "";
        [JsonPropertyName("abrirAppAoClicar")] public bool AbrirAppAoClicar { get; set; } = true;
        [JsonPropertyName("ignorarApps")] public List<string> IgnorarApps { get; set; } = new List<string>();
        [JsonPropertyName("maxAppsVisiveis")] public int MaxAppsVisiveis { get; set; } = 4;
        [JsonPropertyName("escala")] public double Escala { get; set; } = 1.0;
        [JsonPropertyName("atualizarAutomaticamente")] public bool AtualizarAutomaticamente { get; set; } = true;
        [JsonPropertyName("intervaloLeituraMs")] public int IntervaloLeituraMs { get; set; } = 300;

        /// <summary>Usado pelo modo --captura para não tocar nos dados reais do usuário.</summary>
        public static string? FolderOverride { get; set; }

        public static string Folder => FolderOverride ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NotchyWin");

        public static string FilePath => Path.Combine(Folder, "config.json");

        static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            PropertyNameCaseInsensitive = true
        };

        public static Settings Load(out bool firstRun)
        {
            firstRun = !File.Exists(FilePath);
            Settings s = new Settings();
            bool parsedOk = true;

            if (!firstRun)
            {
                try
                {
                    s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Options) ?? new Settings();
                }
                catch (Exception ex)
                {
                    // Não sobrescreve o arquivo do usuário se ele tiver um erro de digitação.
                    parsedOk = false;
                    Log.Error(ex);
                    s = new Settings();
                }
            }

            s.Normalize();

            if (parsedOk)
            {
                try
                {
                    Directory.CreateDirectory(Folder);
                    File.WriteAllText(FilePath, JsonSerializer.Serialize(s, Options));
                }
                catch (Exception ex) { Log.Error(ex); }
            }
            return s;
        }

        public void Save()
        {
            Normalize();
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
            }
            catch (Exception ex) { Log.Error(ex); }
        }

        void Normalize()
        {
            Ajuda = HelpText;
            DuracaoSegundos = Math.Clamp(DuracaoSegundos, 2, 30);
            Escala = Math.Clamp(Escala, 0.8, 1.6);
            IntervaloLeituraMs = Math.Clamp(IntervaloLeituraMs, 150, 2000);
            MaxAppsVisiveis = Math.Clamp(MaxAppsVisiveis, 1, 6);
            Estilo = Pick(Estilo, "ilha", "ilha", "notch");
            Aparencia = Pick(Aparencia, "vidro", "solido", "vidro");
            Monitor = Pick(Monitor, "ativo", "ativo", "principal");
            ModoCompacto = Pick(ModoCompacto, "telaCheia", "telaCheia", "sempre", "nunca");
            Supressao = Pick(Supressao, "naoPerturbe", "naoPerturbe", "remover");
            TipoSom = Pick(TipoSom, "notchy", "notchy", "windows");
            VolumeSom = Math.Clamp(VolumeSom, 0, 100);
            // antes o "relogio" desligava a pílula inteira (hora + sininho); quem tinha desligado continua sem o sininho
            Sininho ??= Relogio;
            IgnorarApps ??= new List<string>();
            ArquivoSom ??= "";
        }

        static string Pick(string? value, string fallback, params string[] allowed) =>
            allowed.FirstOrDefault(a => string.Equals(a, value?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? fallback;
    }

    internal static class Log
    {
        static readonly object Gate = new object();

        public static void Error(Exception ex) => Write("ERRO " + ex);
        public static void Info(string message) => Write("INFO " + message);

        static void Write(string line)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Settings.Folder);
                    string path = Path.Combine(Settings.Folder, "log.txt");
                    var fi = new FileInfo(path);
                    if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                    File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
                }
            }
            catch
            {
                // log nunca derruba o app
            }
        }
    }
}
