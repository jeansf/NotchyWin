using System;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;

namespace NotchyWin
{
    /// <summary>
    /// Janela com tudo o que o Notchy detectou, agrupado por dia. As não lidas têm uma bolinha azul;
    /// ao fechar a janela, tudo é marcado como lido.
    /// </summary>
    public partial class HistoryWindow : Window
    {
        readonly App _app;
        readonly NotificationHistory _history;
        readonly ListCollectionView _view;
        bool _unreadOnly;

        internal HistoryWindow(App app, NotificationHistory history)
        {
            InitializeComponent();
            _app = app;
            _history = history;

            _view = new ListCollectionView(history.Items) { Filter = Matches };
            _view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(HistoryEntry.DayText)));
            List.ItemsSource = _view;

            _history.Changed += Refresh;
            Closed += (_, _) =>
            {
                _history.Changed -= Refresh;
                _history.MarkAllRead();
            };
            Refresh();
        }

        void Refresh()
        {
            int total = _history.Items.Count;
            int unread = _history.UnreadCount;
            string count = total == 1 ? "1 notificação" : $"{total} notificações";
            Subtitle.Text = unread > 0 ? $"{count} · {unread} não {(unread == 1 ? "lida" : "lidas")}" : count;

            MarkAllBtn.IsEnabled = unread > 0;
            ClearBtn.IsEnabled = total > 0;
            if (total == 0) ConfirmBar.Visibility = Visibility.Collapsed;

            bool filtering = Search.Text.Trim().Length > 0 || _unreadOnly;
            Empty.Visibility = _view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
            if (_unreadOnly && Search.Text.Trim().Length == 0)
            {
                EmptyTitle.Text = "Tudo em dia";
                EmptyText.Text = "Nenhuma notificação sem ler.";
            }
            else
            {
                EmptyTitle.Text = filtering ? "Nada encontrado" : "Nenhuma notificação ainda";
                EmptyText.Text = filtering ? "Tente buscar por outra palavra." : "Tudo o que chegar vai ficar guardado aqui.";
            }
        }

        bool Matches(object o)
        {
            if (o is not HistoryEntry e) return false;
            if (_unreadOnly && e.Read) return false;
            string q = Search.Text.Trim();
            if (q.Length == 0) return true;
            return e.AppName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.Body.Contains(q, StringComparison.OrdinalIgnoreCase);
        }

        void Search_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _view.Refresh();
            Refresh();
        }

        void Filter_Checked(object sender, RoutedEventArgs e)
        {
            if (_view == null) return; // durante o InitializeComponent
            _unreadOnly = FilterUnread.IsChecked == true;
            _view.Refresh();
            Refresh();
        }

        void Entry_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is not HistoryEntry entry) return;
            _history.MarkRead(entry);
            if (entry.CanOpen) Native.OpenApp(entry.AppId);
        }

        void Remove_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.Tag is HistoryEntry entry) _history.Remove(entry);
        }

        void MarkAll_Click(object sender, RoutedEventArgs e) => _history.MarkAllRead();

        void Clear_Click(object sender, RoutedEventArgs e)
        {
            int total = _history.Items.Count;
            if (total == 0) return;
            ConfirmText.Text = total == 1 ? "Apagar a notificação do histórico?" : $"Apagar as {total} notificações do histórico?";
            ConfirmBar.Visibility = Visibility.Visible;
        }

        void ConfirmCancel_Click(object sender, RoutedEventArgs e) => ConfirmBar.Visibility = Visibility.Collapsed;

        void ConfirmClear_Click(object sender, RoutedEventArgs e)
        {
            ConfirmBar.Visibility = Visibility.Collapsed;
            _history.Clear();
        }

        void Settings_Click(object sender, RoutedEventArgs e) => _app.OpenSettings();

        void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        void Close_Click(object sender, RoutedEventArgs e) => Close();

        void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            if (ConfirmBar.Visibility == Visibility.Visible) ConfirmBar.Visibility = Visibility.Collapsed;
            else Close();
        }
    }
}
