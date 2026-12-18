using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NotchyWin
{
    /// <summary>Janela para editar as configurações sem mexer no config.json.</summary>
    public partial class SettingsWindow : Window
    {
        readonly App _app;

        public SettingsWindow(App app)
        {
            InitializeComponent();
            _app = app;
            VersaoTexto.Text = "Ao abrir e a cada 6 horas, procura uma versão nova no GitHub e instala sozinho. Versão atual: "
                + Updater.CurrentText + (Updater.IsInstalledCopy ? "." : " (cópia de desenvolvimento: não se atualiza).");
            LoadFrom(App.Settings);
        }

        void LoadFrom(Settings s)
        {
            Select(EstiloGroup, s.Estilo);
            Select(AparenciaGroup, s.Aparencia);
            Select(MonitorGroup, s.Monitor);
            Select(CompactoGroup, s.ModoCompacto);
            Select(SupressaoGroup, s.Supressao);
            Select(TipoSomGroup, s.TipoSom);
            Relogio.IsChecked = s.Relogio;
            MostrarData.IsChecked = s.MostrarData;
            Midia.IsChecked = s.Midia;
            AreaTransferencia.IsChecked = s.AreaTransferencia;
            Sininho.IsChecked = s.Sininho != false;
            OcultarAuto.IsChecked = s.OcultarAutomaticamente;
            OcultarSoMaximizada.IsChecked = s.OcultarSoMaximizada;
            VolumeSom.Value = s.VolumeSom;
            Escala.Value = s.Escala;
            MaxApps.Value = s.MaxAppsVisiveis;
            Duracao.Value = s.DuracaoSegundos;
            AbrirApp.IsChecked = s.AbrirAppAoClicar;
            Som.IsChecked = s.Som;
            SomTelaCheia.IsChecked = s.SomEmTelaCheia;
            LimparCentral.IsChecked = s.LimparCentral;
            AtualizarAuto.IsChecked = s.AtualizarAutomaticamente;
            ArquivoSom.Text = s.ArquivoSom;
            IgnorarApps.Text = string.Join(", ", s.IgnorarApps);
        }

        Settings Build() => new Settings
        {
            Estilo = Selected(EstiloGroup),
            Aparencia = Selected(AparenciaGroup),
            Monitor = Selected(MonitorGroup),
            ModoCompacto = Selected(CompactoGroup),
            Supressao = Selected(SupressaoGroup),
            TipoSom = Selected(TipoSomGroup),
            Relogio = Relogio.IsChecked == true,
            MostrarData = MostrarData.IsChecked == true,
            Midia = Midia.IsChecked == true,
            AreaTransferencia = AreaTransferencia.IsChecked == true,
            Sininho = Sininho.IsChecked == true,
            OcultarAutomaticamente = OcultarAuto.IsChecked == true,
            OcultarSoMaximizada = OcultarSoMaximizada.IsChecked == true,
            VolumeSom = (int)Math.Round(VolumeSom.Value),
            Escala = Math.Round(Escala.Value, 2),
            MaxAppsVisiveis = (int)Math.Round(MaxApps.Value),
            DuracaoSegundos = Math.Round(Duracao.Value),
            AbrirAppAoClicar = AbrirApp.IsChecked == true,
            Som = Som.IsChecked == true,
            SomEmTelaCheia = SomTelaCheia.IsChecked == true,
            LimparCentral = LimparCentral.IsChecked == true,
            AtualizarAutomaticamente = AtualizarAuto.IsChecked == true,
            ArquivoSom = ArquivoSom.Text.Trim(),
            IgnorarApps = IgnorarApps.Text
                .Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(a => a.Trim())
                .Where(a => a.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            IntervaloLeituraMs = App.Settings.IntervaloLeituraMs
        };

        static void Select(Panel group, string value)
        {
            foreach (var rb in group.Children.OfType<RadioButton>())
                rb.IsChecked = string.Equals(rb.Tag as string, value, StringComparison.OrdinalIgnoreCase);
        }

        static string Selected(Panel group) =>
            group.Children.OfType<RadioButton>().FirstOrDefault(rb => rb.IsChecked == true)?.Tag as string ?? "";

        void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        void Save_Click(object sender, RoutedEventArgs e)
        {
            _app.SaveSettings(Build());
            Close();
        }

        void Cancel_Click(object sender, RoutedEventArgs e) => Close();

        void Defaults_Click(object sender, RoutedEventArgs e) => LoadFrom(new Settings());

        void Browse_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Escolha um som (.wav)",
                Filter = "Arquivos de som (*.wav)|*.wav"
            };
            if (dlg.ShowDialog(this) == true) ArquivoSom.Text = dlg.FileName;
        }

        void PreviewSound_Click(object sender, RoutedEventArgs e) => Sound.Play(Build());

        // ao soltar o controle de volume (arrastando ou clicando na trilha), toca uma amostra no volume escolhido
        void Volume_MouseUp(object sender, MouseButtonEventArgs e) =>
            Dispatcher.BeginInvoke(new Action(() => Sound.Play(Build())), System.Windows.Threading.DispatcherPriority.Background);

        void ClearSound_Click(object sender, RoutedEventArgs e) => ArquivoSom.Text = "";

        void OpenWindowsNotifications_Click(object sender, MouseButtonEventArgs e) =>
            Native.OpenUri("ms-settings:notifications");
    }
}
