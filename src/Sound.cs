using System;
using System.IO;

namespace NotchyWin
{
    /// <summary>
    /// Som próprio do Notchy: um "plim" discreto de duas notas (Mi5 → Si5), sintetizado aqui mesmo
    /// (nenhum arquivo de terceiros). Senos quase puros, ataque macio, curto e em volume baixo,
    /// para não irritar mesmo ouvindo o dia todo. Gerado uma vez em %AppData%\NotchyWin\sons\.
    /// Para mudar o timbre, mexa em <see cref="Generate"/> e suba o número de <see cref="FileName"/>
    /// (assim o arquivo é regerado nas máquinas que já tinham o antigo).
    /// </summary>
    internal static class Sound
    {
        const string FileName = "notchy-plim-v2.wav";
        const int Rate = 44100;

        public static string NotchyWav
        {
            get
            {
                string folder = Path.Combine(Settings.Folder, "sons");
                string path = Path.Combine(folder, FileName);
                if (!File.Exists(path))
                {
                    Directory.CreateDirectory(folder);
                    string tmp = path + ".tmp";
                    File.WriteAllBytes(tmp, Generate());
                    File.Move(tmp, path, overwrite: true);
                }
                return path;
            }
        }

        /// <summary>
        /// Toca o som escolhido nas configurações (arquivo próprio &gt; Windows &gt; Notchy) no volume
        /// <c>volumeSom</c> (0 a 100; 50 = volume original do arquivo, 100 = o dobro).
        /// </summary>
        public static void Play(Settings s)
        {
            try
            {
                if (s.VolumeSom <= 0) return;
                string? path =
                    !string.IsNullOrWhiteSpace(s.ArquivoSom) && File.Exists(s.ArquivoSom) ? s.ArquivoSom
                    : s.TipoSom == "windows" ? WindowsNotificationWav()
                    : NotchyWav;

                if (path == null)
                {
                    Native.PlayNotificationSound(""); // sem arquivo conhecido: o do Windows, sem volume próprio
                    return;
                }

                byte[] wav = File.ReadAllBytes(path);
                Native.PlayWavBytes(WithVolume(wav, s.VolumeSom / 50.0));
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        /// <summary>Arquivo do som "Notificação" do esquema de sons do Windows (pode estar vazio).</summary>
        static string? WindowsNotificationWav()
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"AppEvents\Schemes\Apps\.Default\Notification.Default\.Current");
                if (key?.GetValue(null) is not string value || value.Trim().Length == 0) return null;
                string path = Environment.ExpandEnvironmentVariables(value.Trim());
                if (!Path.IsPathRooted(path)) path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", path);
                return File.Exists(path) ? path : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Multiplica as amostras PCM 16 bits do WAV pelo fator (com limite). Outros formatos ficam como estão.</summary>
        static byte[] WithVolume(byte[] wav, double factor)
        {
            if (Math.Abs(factor - 1) < 0.01 || wav.Length < 44) return wav;
            if (wav[0] != 'R' || wav[1] != 'I' || wav[2] != 'F' || wav[3] != 'F') return wav;

            var copy = (byte[])wav.Clone();
            int pos = 12;
            bool pcm16 = false;
            while (pos + 8 <= copy.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(copy, pos, 4);
                int size = BitConverter.ToInt32(copy, pos + 4);
                int body = pos + 8;
                if (size < 0 || body + size > copy.Length) size = copy.Length - body;

                if (id == "fmt " && size >= 16)
                {
                    short format = BitConverter.ToInt16(copy, body);
                    short bits = BitConverter.ToInt16(copy, body + 14);
                    pcm16 = (format == 1 || format == unchecked((short)0xFFFE)) && bits == 16;
                }
                else if (id == "data")
                {
                    if (!pcm16) return wav;
                    for (int i = body; i + 1 < body + size; i += 2)
                    {
                        double v = BitConverter.ToInt16(copy, i) * factor;
                        short s = (short)Math.Clamp(Math.Round(v), short.MinValue, short.MaxValue);
                        copy[i] = (byte)(s & 0xFF);
                        copy[i + 1] = (byte)((s >> 8) & 0xFF);
                    }
                    return copy;
                }
                pos = body + size + (size & 1); // chunks têm tamanho par
            }
            return wav;
        }

        static byte[] Generate()
        {
            // duas notas graves e macias que se sobrepõem, quase um sopro de sino ao longe
            var notes = new (double freq, double start, double gain)[]
            {
                (659.25, 0.000, 0.60), // Mi5
                (987.77, 0.120, 0.32), // Si5 (quinta acima), bem mais baixa
            };
            double length = 0.95;
            int n = (int)(Rate * length);
            var mix = new double[n];

            foreach (var (freq, start, gain) in notes)
            {
                int offset = (int)(start * Rate);
                for (int i = 0; offset + i < n; i++)
                {
                    double t = i / (double)Rate;
                    // ataque de 18 ms em curva suave: entra sem "toc"
                    double attack = t < 0.018 ? Math.Sin(Math.PI / 2 * t / 0.018) : 1;
                    double body = Math.Exp(-t * 5.5);                        // some rápido e sem cauda longa
                    double v =
                          Math.Sin(2 * Math.PI * freq * t)
                        + 0.08 * Math.Sin(2 * Math.PI * freq * 2.0 * t) * Math.Exp(-t * 14) // quase sem brilho
                        + 0.12 * Math.Sin(2 * Math.PI * freq * 0.5 * t) * Math.Exp(-t * 7); // calor por baixo
                    mix[offset + i] += v * attack * body * gain;
                }
            }

            // um toque de espaço, bem leve
            int delay = (int)(0.07 * Rate);
            for (int i = n - 1; i >= delay; i--) mix[i] += mix[i - delay] * 0.10;

            double peak = 0;
            foreach (var v in mix) peak = Math.Max(peak, Math.Abs(v));
            double scale = peak > 0 ? 0.16 / peak : 0; // discreto: cerca de metade do volume anterior

            // fade-out final para terminar limpo
            int fade = (int)(0.30 * Rate);
            for (int i = 0; i < fade; i++) mix[n - 1 - i] *= i / (double)fade;

            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            int dataBytes = n * 2;
            w.Write("RIFF"u8.ToArray());
            w.Write(36 + dataBytes);
            w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray());
            w.Write(16);
            w.Write((short)1);        // PCM
            w.Write((short)1);        // mono
            w.Write(Rate);
            w.Write(Rate * 2);
            w.Write((short)2);
            w.Write((short)16);
            w.Write("data"u8.ToArray());
            w.Write(dataBytes);
            foreach (var v in mix)
                w.Write((short)Math.Clamp(Math.Round(v * scale * short.MaxValue), short.MinValue, short.MaxValue));
            w.Flush();
            return ms.ToArray();
        }
    }
}
