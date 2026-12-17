using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NotchyWin
{
    public sealed class NotificationItem
    {
        public const string InternalAppId = "notchy.sistema";

        public uint Id { get; init; }
        public string AppId { get; init; } = "";
        public string AppName { get; init; } = "";
        public string Title { get; init; } = "";
        public string Body { get; init; } = "";
        public ImageSource? Icon { get; set; }
        public DateTimeOffset Time { get; init; } = DateTimeOffset.Now;

        /// <summary>Já estava na central do Windows quando o Notchy abriu: vai só para o histórico, sem aparecer na ilha.</summary>
        public bool Imported { get; init; }

        /// <summary>Imagem anexada (hero/inline), ex.: foto enviada. Arquivo salvo em %AppData%\NotchyWin\imagens.</summary>
        public ImageSource? Picture { get; init; }
        public string PictureFile { get; init; } = "";

        /// <summary>Avatar da notificação (appLogoOverride), ex.: foto do contato.</summary>
        public ImageSource? Avatar { get; init; }
        public string AvatarFile { get; init; } = "";

        /// <summary>Clique e botões que a notificação tinha na central (só os que dá para executar).</summary>
        public ToastActivation? Activation { get; init; }
        public IReadOnlyList<ToastButton> Buttons => Activation?.Buttons ?? (IReadOnlyList<ToastButton>)Array.Empty<ToastButton>();
        public bool HasButtons => Activation?.HasButtons == true;

        public bool HasPicture => Picture != null;
        public bool HasAvatar => Avatar != null;

        public bool HasBody => !string.IsNullOrWhiteSpace(Body);
        public string GroupKey => string.IsNullOrEmpty(AppId) ? AppName : AppId;

        public static NotificationItem Internal(string title, string body) => new NotificationItem
        {
            AppId = InternalAppId,
            AppName = "Notchy",
            Title = title,
            Body = body
        };
    }

    /// <summary>Notificações de um mesmo app, empilhadas.</summary>
    public sealed class NotificationGroup : INotifyPropertyChanged
    {
        const int OlderShown = 4;
        readonly List<NotificationItem> _items = new List<NotificationItem>();
        bool _isExpanded, _isMulti;

        public NotificationGroup(NotificationItem first)
        {
            Key = first.GroupKey;
            AppId = first.AppId;
            AppName = string.IsNullOrWhiteSpace(first.AppName) ? "Notificação" : first.AppName;
            _items.Add(first);
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public string Key { get; }
        public string AppId { get; }
        public string AppName { get; }

        public ImageSource? Icon => _items.LastOrDefault(i => i.Icon != null)?.Icon;
        public bool HasIcon => Icon != null;
        public bool ShowAppTile => !Latest.HasAvatar;
        public string Initial => AppName.Trim().Length > 0 ? AppName.Trim().Substring(0, 1).ToUpperInvariant() : "•";
        public Brush AvatarBrush => Palette.For(AppName);

        public NotificationItem Latest => _items[_items.Count - 1];
        public IReadOnlyList<NotificationItem> Items => _items;
        public int Count => _items.Count;
        public string CountText => Count > 99 ? "99+" : Count.ToString();
        public bool ShowCount => Count > 1;
        public string TimeText => Ago(Latest.Time);

        /// <summary>Notificações anteriores (mais nova primeiro), mostradas ao passar o mouse.</summary>
        public IReadOnlyList<NotificationItem> Older =>
            _items.Take(_items.Count - 1).Reverse().Take(OlderShown).ToList();

        public bool IsExpanded
        {
            get => _isExpanded;
            set { if (_isExpanded != value) { _isExpanded = value; RaiseAll(); } }
        }

        /// <summary>True quando há mais de um app na ilha (cada app vira um cartão).</summary>
        public bool IsMulti
        {
            get => _isMulti;
            set { if (_isMulti != value) { _isMulti = value; RaiseAll(); } }
        }

        public bool ShowOlder => IsExpanded && Count > 1;
        public bool ShowStack1 => IsMulti && !IsExpanded && Count > 1;
        public bool ShowStack2 => IsMulti && !IsExpanded && Count > 2;
        public double BodyMaxHeight => IsExpanded ? 108 : 36;

        public string MoreText
        {
            get
            {
                int hiddenOlder = Math.Max(0, Count - 1 - OlderShown);
                if (IsExpanded) return hiddenOlder > 0 ? $"+{hiddenOlder} mais antigas" : "";
                int older = Count - 1;
                return older > 0 ? $"+{older} {(older == 1 ? "anterior" : "anteriores")}" : "";
            }
        }

        public bool ShowMore => MoreText.Length > 0 && (!IsMulti || IsExpanded);

        public void Add(NotificationItem item)
        {
            _items.Add(item);
            if (_items.Count > 50) _items.RemoveAt(0);
            RaiseAll();
        }

        public void RaiseAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

        static string Ago(DateTimeOffset t)
        {
            var d = DateTimeOffset.Now - t;
            if (d.TotalSeconds < 60) return "agora";
            if (d.TotalMinutes < 60) return $"há {(int)d.TotalMinutes} min";
            return t.LocalDateTime.ToString("HH:mm");
        }
    }

    internal static class Palette
    {
        static readonly Brush[] Colors = new[]
        {
            "#FF0A84FF", "#FF30D158", "#FFFF9F0A", "#FFFF375F",
            "#FFBF5AF2", "#FF64D2FF", "#FFFF453A", "#FF5E5CE6"
        }.Select(Make).ToArray();

        static Brush Make(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        public static Brush For(string name)
        {
            int h = 17;
            foreach (char c in name ?? "") h = unchecked(h * 31 + c);
            return Colors[Math.Abs(h % Colors.Length)];
        }
    }

    /// <summary>Easing de mola amortecida (leve "overshoot", como as animações do iOS).</summary>
    public sealed class SpringEase : EasingFunctionBase
    {
        public static readonly DependencyProperty DampingProperty =
            DependencyProperty.Register(nameof(Damping), typeof(double), typeof(SpringEase), new PropertyMetadata(0.74));

        public static readonly DependencyProperty StiffnessProperty =
            DependencyProperty.Register(nameof(Stiffness), typeof(double), typeof(SpringEase), new PropertyMetadata(12.0));

        public SpringEase() { EasingMode = EasingMode.EaseIn; }

        public double Damping
        {
            get => (double)GetValue(DampingProperty);
            set => SetValue(DampingProperty, value);
        }

        public double Stiffness
        {
            get => (double)GetValue(StiffnessProperty);
            set => SetValue(StiffnessProperty, value);
        }

        protected override double EaseInCore(double t)
        {
            double z = Math.Clamp(Damping, 0.05, 0.99);
            double w = Math.Max(1, Stiffness);
            double wd = w * Math.Sqrt(1 - z * z);
            double Spring(double x) =>
                1 - Math.Exp(-z * w * x) * (Math.Cos(wd * x) + (z * w / wd) * Math.Sin(wd * x));
            return Spring(t) / Spring(1); // garante que termina exatamente em 1
        }

        protected override Freezable CreateInstanceCore() => new SpringEase();
    }
}
