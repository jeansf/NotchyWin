using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Windows.Threading;

namespace NotchyWin
{
    /// <summary>
    /// Canal com os apps irmãos (o DockWin mostra um sino com as não lidas e comanda o Notchy por aqui).
    /// Estado: <c>%AppData%\NotchyWin\estado.json</c> = <c>{"naoLidas": n, "pausado": bool}</c>, regravado quando muda.
    /// Comandos: eventos nomeados (EventWaitHandle) que quem quiser pode sinalizar; o Notchy está rodando se o mutex
    /// <c>NotchyWin.SingleInstance</c> existe. Não mude esses nomes sem ajustar o DockWin (NotchyLink.cs).
    /// </summary>
    internal sealed class ExtensionLink : IDisposable
    {
        public const string ShowUnreadEvent = "NotchyWin.MostrarNaoLidas";
        public const string OpenHistoryEvent = "NotchyWin.AbrirHistorico";
        public const string TogglePauseEvent = "NotchyWin.AlternarPausa";

        readonly App _app;
        readonly EventWaitHandle[] _events;
        readonly ManualResetEvent _quit = new(false);
        readonly DispatcherTimer _write = new() { Interval = TimeSpan.FromMilliseconds(300) };
        bool _disposed;

        static string StatePath => Path.Combine(Settings.Folder, "estado.json");

        public ExtensionLink(App app)
        {
            _app = app;
            _events = new[]
            {
                new EventWaitHandle(false, EventResetMode.AutoReset, ShowUnreadEvent),
                new EventWaitHandle(false, EventResetMode.AutoReset, OpenHistoryEvent),
                new EventWaitHandle(false, EventResetMode.AutoReset, TogglePauseEvent),
            };
            var thread = new Thread(Listen) { IsBackground = true, Name = "NotchyWin.ExtensionLink" };
            thread.Start();

            _write.Tick += (_, _) => WriteNow();
            app.History.Changed += ScheduleWrite;
            App.PausedChanged += ScheduleWrite;
            WriteNow();
        }

        void Listen()
        {
            var handles = new WaitHandle[] { _events[0], _events[1], _events[2], _quit };
            while (true)
            {
                int i = WaitHandle.WaitAny(handles);
                if (i == 3) return;
                _app.Dispatcher.BeginInvoke(() =>
                {
                    if (_disposed) return;
                    try
                    {
                        switch (i)
                        {
                            case 0: _app.ShowRecent(); break;
                            case 1: _app.OpenHistory(); break;
                            case 2: App.Paused = !App.Paused; break;
                        }
                    }
                    catch (Exception ex) { Log.Error(ex); }
                });
            }
        }

        void ScheduleWrite()
        {
            _write.Stop();
            _write.Start();
        }

        void WriteNow()
        {
            _write.Stop();
            try
            {
                Directory.CreateDirectory(Settings.Folder);
                string json = JsonSerializer.Serialize(new { naoLidas = _app.History.UnreadCount, pausado = App.Paused });
                string tmp = StatePath + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, StatePath, true);
            }
            catch (Exception ex) { Log.Error(ex); }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _write.Stop();
            _app.History.Changed -= ScheduleWrite;
            App.PausedChanged -= ScheduleWrite;
            _quit.Set();
            foreach (var e in _events) e.Dispose();
            try { File.Delete(StatePath); } catch { /* ignore */ }
        }
    }
}
