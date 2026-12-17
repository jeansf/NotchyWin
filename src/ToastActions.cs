using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Win32;

namespace NotchyWin
{
    /// <summary>Um botão da notificação (o &lt;action&gt; do toast), só os que dá para executar de verdade.</summary>
    public sealed class ToastButton
    {
        [JsonPropertyName("texto")] public string Content { get; set; } = "";
        [JsonPropertyName("argumentos")] public string Arguments { get; set; } = "";
        /// <summary>foreground | background | protocol | dismiss</summary>
        [JsonPropertyName("tipo")] public string Type { get; set; } = "foreground";
        /// <summary>"Success" (verde), "Critical" (vermelho) ou vazio (hint-buttonStyle do toast).</summary>
        [JsonPropertyName("estilo")] public string Style { get; set; } = "";

        [JsonIgnore] public bool IsSuccess => Style.Equals("Success", StringComparison.OrdinalIgnoreCase);
        [JsonIgnore] public bool IsCritical => Style.Equals("Critical", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// O que o clique e os botões de uma notificação fazem, lido do XML do toast no banco da central.
    /// Só guarda o que tem um jeito genérico e correto de executar:
    /// <list type="bullet">
    /// <item>activationType="protocol": abre o endereço (como o Windows faria);</item>
    /// <item>foreground/background em apps com ativador COM de notificação (ToastActivatorCLSID no
    /// manifesto do pacote, CustomActivator no registro ou no atalho do menu Iniciar): chama
    /// INotificationActivationCallback.Activate com os mesmos argumentos que a central passaria.</item>
    /// </list>
    /// Apps UWP sem ativador COM recebem o clique só pelo próprio Windows: nesses, o clique só abre o app.
    /// </summary>
    public sealed class ToastActivation
    {
        [JsonPropertyName("launch")] public string Launch { get; set; } = "";
        /// <summary>foreground | background | protocol (do &lt;toast activationType&gt;)</summary>
        [JsonPropertyName("tipoLaunch")] public string LaunchType { get; set; } = "foreground";
        /// <summary>CLSID do ativador COM do app (vazio = o app não tem).</summary>
        [JsonPropertyName("ativador")] public string Activator { get; set; } = "";
        [JsonPropertyName("botoes")] public List<ToastButton> Buttons { get; set; } = new List<ToastButton>();
        /// <summary>Valores padrão das caixas de seleção do toast (ex.: "lembrar em 10 min"), enviados junto.</summary>
        [JsonPropertyName("entradas")] public Dictionary<string, string> Inputs { get; set; } = new Dictionary<string, string>();

        /// <summary>O clique no cartão pode fazer o mesmo que na central (abrir a conversa certa etc.).</summary>
        [JsonIgnore]
        public bool CanLaunch => Launch.Length > 0 && (LaunchType == "protocol" ? IsSafeUri(Launch) : Activator.Length > 0);

        [JsonIgnore] public bool HasButtons => Buttons.Count > 0;

        const int MaxButtons = 3;

        /// <summary>Lê o &lt;toast&gt;. Devolve null quando não há nada que dê para executar.</summary>
        public static ToastActivation? Parse(XDocument doc, string aumid)
        {
            var toast = doc.Root;
            if (toast == null || toast.Name.LocalName != "toast") return null;

            var a = new ToastActivation
            {
                Launch = (string?)toast.Attribute("launch") ?? "",
                LaunchType = Normalize((string?)toast.Attribute("activationType")),
            };
            bool needsCom = a.LaunchType != "protocol";

            var actions = toast.Elements().FirstOrDefault(e => e.Name.LocalName == "actions");
            var rawButtons = new List<(XElement el, string type)>();
            if (actions != null)
            {
                foreach (var input in actions.Elements().Where(e => e.Name.LocalName == "input"))
                {
                    string id = (string?)input.Attribute("id") ?? "";
                    if (id.Length == 0) continue;
                    a.Inputs[id] = (string?)input.Attribute("defaultInput") ?? "";
                }
                foreach (var act in actions.Elements().Where(e => e.Name.LocalName == "action"))
                {
                    if (((string?)act.Attribute("placement") ?? "") == "contextMenu") continue; // itens do menu de contexto
                    if (act.Attribute("hint-inputId") != null) continue; // responder: precisa de texto digitado
                    string type = Normalize((string?)act.Attribute("activationType"));
                    string args = (string?)act.Attribute("arguments") ?? "";
                    if (type == "system")
                    {
                        if (args == "dismiss") rawButtons.Add((act, "dismiss"));
                        continue; // "snooze" depende da central
                    }
                    if (type != "protocol") needsCom = true;
                    rawButtons.Add((act, type));
                }
            }

            if (needsCom && aumid.Length > 0) a.Activator = ToastActivator.FindActivator(aumid)?.ToString("D") ?? "";

            foreach (var (el, type) in rawButtons)
            {
                if (a.Buttons.Count >= MaxButtons) break;
                string args = (string?)el.Attribute("arguments") ?? "";
                bool runnable = type switch
                {
                    "dismiss" => true,
                    "protocol" => IsSafeUri(args),
                    _ => a.Activator.Length > 0
                };
                if (!runnable) continue;
                string text = ((string?)el.Attribute("content") ?? "").Trim();
                if (text.Length == 0) continue;
                a.Buttons.Add(new ToastButton
                {
                    Content = text,
                    Arguments = args,
                    Type = type,
                    Style = (string?)el.Attribute("hint-buttonStyle") ?? ""
                });
            }

            // só "Fechar" não vale a pena mostrar
            if (a.Buttons.All(b => b.Type == "dismiss")) a.Buttons.Clear();
            return a.CanLaunch || a.HasButtons ? a : null;
        }

        static string Normalize(string? type)
        {
            string t = (type ?? "").Trim().ToLowerInvariant();
            return t is "background" or "protocol" or "system" ? t : "foreground";
        }

        /// <summary>Endereço que o Windows abriria pelo toast (http, ms-settings, esquema de app...). Nada de arquivo local.</summary>
        internal static bool IsSafeUri(string s) =>
            Uri.TryCreate(s, UriKind.Absolute, out var u) && !u.IsFile && !u.IsUnc &&
            u.Scheme.Length > 1 && !u.Scheme.Equals("file", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Executa o clique / botão de uma notificação do jeito que a central do Windows faria.</summary>
    internal static class ToastActivator
    {
        [ComImport, Guid("53E31837-6600-4A81-9395-75CFFE746F94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface INotificationActivationCallback
        {
            void Activate([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
                          [MarshalAs(UnmanagedType.LPWStr)] string invokedArgs,
                          [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 3)] NOTIFICATION_USER_INPUT_DATA[] data,
                          uint count);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct NOTIFICATION_USER_INPUT_DATA
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string Key;
            [MarshalAs(UnmanagedType.LPWStr)] public string Value;
        }

        const uint CLSCTX_LOCAL_SERVER = 0x4;
        static readonly Guid IID_Callback = new Guid("53E31837-6600-4A81-9395-75CFFE746F94");

        [DllImport("ole32.dll")]
        static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint context, ref Guid iid,
                                           [MarshalAs(UnmanagedType.IUnknown)] out object obj);

        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);

        /// <summary>Executa o clique no cartão. false = não tinha como (o chamador abre o app).</summary>
        public static bool Launch(string aumid, ToastActivation? a)
        {
            if (a == null || !a.CanLaunch) return false;
            return Run(aumid, a.Launch, a.LaunchType, a);
        }

        /// <summary>Executa um botão. "dismiss" não chega aqui (o cartão some sozinho).</summary>
        public static bool Invoke(string aumid, ToastActivation a, ToastButton b) => Run(aumid, b.Arguments, b.Type, a);

        static bool Run(string aumid, string args, string type, ToastActivation a)
        {
            // o clique foi na ilha (o último evento de entrada é nosso): passa o direito de vir para a frente
            AllowSetForegroundWindow(-1);

            if (type == "protocol")
            {
                if (!ToastActivation.IsSafeUri(args)) return false;
                _ = LaunchUriAsync(args);
                return true;
            }

            if (!Guid.TryParse(a.Activator, out var clsid)) return false;
            var inputs = a.Inputs.Select(kv => new NOTIFICATION_USER_INPUT_DATA { Key = kv.Key, Value = kv.Value }).ToArray();
            // COM fora da thread da interface: o app pode demorar a subir
            Task.Run(() =>
            {
                object? obj = null;
                try
                {
                    var iid = IID_Callback;
                    int hr = CoCreateInstance(ref clsid, IntPtr.Zero, CLSCTX_LOCAL_SERVER, ref iid, out obj);
                    if (hr < 0)
                    {
                        Log.Info($"Ativador {clsid} de {aumid} não abriu (0x{hr:X8}); abrindo o app.");
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => Native.OpenApp(aumid)));
                        return;
                    }
                    ((INotificationActivationCallback)obj).Activate(aumid, args, inputs, (uint)inputs.Length);
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => Native.OpenApp(aumid)));
                }
                finally
                {
                    if (obj != null) Marshal.ReleaseComObject(obj);
                }
            });
            return true;
        }

        static async Task LaunchUriAsync(string uri)
        {
            try
            {
                // o mesmo caminho que o Windows usa para toasts "protocol" (recusa o que não deve abrir assim)
                await Windows.System.Launcher.LaunchUriAsync(new Uri(uri));
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        // ------------------------------------------------------------------ achar o ativador COM do app

        static readonly Dictionary<string, Guid?> Cache = new Dictionary<string, Guid?>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<string, Guid>? _shortcuts;

        /// <summary>CLSID do ativador de notificações do app (null = não tem). Rodar fora da thread da interface.</summary>
        public static Guid? FindActivator(string aumid)
        {
            lock (Cache)
            {
                if (Cache.TryGetValue(aumid, out var cached)) return cached;
                Guid? found = null;
                try
                {
                    found = FromPackage(aumid) ?? FromRegistry(aumid) ?? FromShortcuts(aumid);
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
                Cache[aumid] = found;
                return found;
            }
        }

        /// <summary>App empacotado: &lt;desktop:ToastNotificationActivation ToastActivatorCLSID="..."/&gt; no AppxManifest.</summary>
        static Guid? FromPackage(string aumid)
        {
            string? pfn = NotificationMedia.PackageFamily(aumid);
            if (pfn == null) return null;
            string? dir = NotificationMedia.InstallPath(pfn);
            if (dir == null) return null;
            string manifest = Path.Combine(dir, "AppxManifest.xml");
            if (!File.Exists(manifest)) return null;

            var doc = XDocument.Load(manifest);
            string appId = aumid.Substring(aumid.IndexOf('!') + 1);
            var app = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Application" &&
                          string.Equals((string?)e.Attribute("Id"), appId, StringComparison.OrdinalIgnoreCase));
            var scope = (XContainer?)app ?? doc;
            var decl = scope.Descendants().FirstOrDefault(e => e.Name.LocalName == "ToastNotificationActivation");
            return Guid.TryParse((string?)decl?.Attribute("ToastActivatorCLSID"), out var g) ? g : null;
        }

        /// <summary>Windows App SDK e afins: HKCU\Software\Classes\AppUserModelId\&lt;AUMID&gt;\CustomActivator.</summary>
        static Guid? FromRegistry(string aumid)
        {
            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                using var key = root.OpenSubKey(@"Software\Classes\AppUserModelId\" + aumid);
                if (key?.GetValue("CustomActivator") is string s && Guid.TryParse(s, out var g)) return g;
            }
            return null;
        }

        /// <summary>Apps Win32 clássicos: propriedade ToastActivatorCLSID do atalho no menu Iniciar.</summary>
        static Guid? FromShortcuts(string aumid)
        {
            if (_shortcuts == null)
            {
                _shortcuts = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
                foreach (var folder in new[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu)
                })
                {
                    if (!Directory.Exists(folder)) continue;
                    IEnumerable<string> links;
                    // "Programas" é uma junção antiga sem permissão de listar: pula o que não abre
                    var options = new EnumerationOptions
                    {
                        RecurseSubdirectories = true,
                        IgnoreInaccessible = true,
                        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System
                    };
                    try { links = Directory.EnumerateFiles(folder, "*.lnk", options).ToList(); }
                    catch (Exception ex) { Log.Error(ex); continue; }
                    foreach (var lnk in links)
                    {
                        var (id, clsid) = ShortcutProps.Read(lnk);
                        if (id != null && clsid != null && !_shortcuts.ContainsKey(id)) _shortcuts[id] = clsid.Value;
                    }
                }
            }
            return _shortcuts.TryGetValue(aumid, out var g) ? g : null;
        }
    }

    /// <summary>Lê System.AppUserModel.ID e .ToastActivatorCLSID de um atalho (.lnk).</summary>
    internal static class ShortcutProps
    {
        [StructLayout(LayoutKind.Sequential)]
        struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PROPVARIANT
        {
            public ushort vt;
            public ushort r1, r2, r3;
            public IntPtr p;
            public IntPtr p2;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            void GetCount(out uint count);
            void GetAt(uint index, out PROPERTYKEY key);
            void GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
            void SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
            void Commit();
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bindCtx, int flags, ref Guid riid,
                                                            [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT v);

        static readonly Guid AppUserModelFmt = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
        const ushort VT_LPWSTR = 31, VT_CLSID = 72;

        public static (string? id, Guid? clsid) Read(string path)
        {
            IPropertyStore? store = null;
            try
            {
                var iid = typeof(IPropertyStore).GUID;
                if (SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref iid, out store) < 0 || store == null) return (null, null);
                string? id = null;
                Guid? clsid = null;

                var key = new PROPERTYKEY { fmtid = AppUserModelFmt, pid = 26 }; // ToastActivatorCLSID
                store.GetValue(ref key, out var v);
                try
                {
                    if (v.vt == VT_CLSID && v.p != IntPtr.Zero) clsid = Marshal.PtrToStructure<Guid>(v.p);
                }
                finally { PropVariantClear(ref v); }
                if (clsid == null || clsid == Guid.Empty) return (null, null);

                key = new PROPERTYKEY { fmtid = AppUserModelFmt, pid = 5 }; // ID
                store.GetValue(ref key, out v);
                try
                {
                    if (v.vt == VT_LPWSTR && v.p != IntPtr.Zero) id = Marshal.PtrToStringUni(v.p);
                }
                finally { PropVariantClear(ref v); }
                return (id, clsid);
            }
            catch
            {
                return (null, null);
            }
            finally
            {
                if (store != null) Marshal.ReleaseComObject(store);
            }
        }
    }
}
