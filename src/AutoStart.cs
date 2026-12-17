using System;
using Microsoft.Win32;

namespace NotchyWin
{
    /// <summary>
    /// Iniciar com o Windows. Duas formas juntas (mesmo esquema do DockWin):
    /// <list type="bullet">
    /// <item>tarefa agendada "ao fazer logon" (só deste usuário, sem admin): roda logo na entrada. A chave Run o
    /// Windows só processa depois de carregar o resto (visto: ~1,5 a 3 min depois de entrar, com uns 20 apps);</item>
    /// <item>a chave Run, de reserva (se a tarefa não puder ser criada) e como o "ligado" que o Windows mostra em
    /// Aplicativos de inicialização (é ela que o instalador grava).</item>
    /// </list>
    /// As duas abrem com <see cref="Arg"/>; a segunda cópia sai sozinha (instância única).
    /// </summary>
    internal static class AutoStart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        const string RunName = "NotchyWin";

        /// <summary>Argumento de quem abre o Notchy ao entrar no Windows.</summary>
        public const string Arg = "--auto";

        /// <summary>Nome da tarefa agendada (uma por usuário; o desinstalador apaga a mesma).</summary>
        static string TaskName => "NotchyWin (" + Environment.UserName + ")";

        public static bool IsEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
                return key?.GetValue(RunName) != null;
            }
            catch { return false; }
        }

        /// <summary>
        /// Desligado em Configurações › Aplicativos › Inicialização ou no Gerenciador de Tarefas (a tarefa agendada
        /// não aparece lá, então quem respeita é o próprio Notchy ao abrir com <see cref="Arg"/>).
        /// </summary>
        public static bool DisabledByUser()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(ApprovedKey, false);
                // 1º byte par = ligado (02), ímpar = desligado (03)
                return key?.GetValue(RunName) is byte[] b && b.Length > 0 && (b[0] & 1) == 1;
            }
            catch { return false; }
        }

        public static void Set(bool enable)
        {
            string? exe = Environment.ProcessPath;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
                if (enable && exe != null)
                    key.SetValue(RunName, "\"" + exe + "\" " + Arg);
                else
                    key.DeleteValue(RunName, false);
            }
            catch (Exception ex) { Log.Error(ex); }
            try
            {
                if (enable && exe != null) RegisterTask(exe);
                else DeleteTask();
            }
            catch (Exception ex) { Log.Info("Tarefa de inicialização: " + ex.Message); }
        }

        /// <summary>Cria ou atualiza a tarefa "ao fazer logon" deste usuário (Agendador de Tarefas, sem admin).</summary>
        static void RegisterTask(string exe)
        {
            string sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value ?? throw new InvalidOperationException("sem SID");
            string xml =
                "<?xml version=\"1.0\" encoding=\"UTF-16\"?>" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
                "<RegistrationInfo><Author>NotchyWin</Author><Description>Abre o Notchy ao entrar no Windows.</Description></RegistrationInfo>" +
                "<Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + sid + "</UserId></LogonTrigger></Triggers>" +
                "<Principals><Principal id=\"Author\"><UserId>" + sid + "</UserId><LogonType>InteractiveToken</LogonType>" +
                "<RunLevel>LeastPrivilege</RunLevel></Principal></Principals>" +
                "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>" +
                "<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>" +
                "<AllowHardTerminate>false</AllowHardTerminate><StartWhenAvailable>false</StartWhenAvailable>" +
                "<IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>" +
                "<AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><Hidden>false</Hidden>" +
                // sem limite de tempo; prioridade normal (o padrão das tarefas é "abaixo do normal")
                "<ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>4</Priority></Settings>" +
                "<Actions Context=\"Author\"><Exec><Command>" + System.Security.SecurityElement.Escape(exe) + "</Command>" +
                "<Arguments>" + Arg + "</Arguments></Exec></Actions></Task>";
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("sem Agendador"))!;
            service.Connect();
            dynamic root = service.GetFolder("\\");
            root.RegisterTask(TaskName, xml, 6 /* CREATE_OR_UPDATE */, null, null, 3 /* INTERACTIVE_TOKEN */, null);
        }

        static void DeleteTask()
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("sem Agendador"))!;
            service.Connect();
            dynamic root = service.GetFolder("\\");
            try { root.DeleteTask(TaskName, 0); }
            catch { /* não existia */ }
        }
    }
}
