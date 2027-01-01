using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace FpsOverlay;

/// <summary>
/// Ctrl+K komut paleti: yazdıkça filtrelenen kısa bir komut listesi (sekmeye git, göstergeyi aç/kapat,
/// hazır görünüm, vurgu rengi, oyun aç...). Yukarı/aşağı ile seç, Enter ile çalıştır, Esc ile kapat.
/// Tamamen kodla kurulur; ayrı bir XAML dosyası yoktur.
/// </summary>
public sealed class CommandPalette : Window
{
    public sealed record Item(string Title, string Hint, Action Run);

    private const int MaxRows = 9;
    private static readonly CompareInfo Tr = CultureInfo.GetCultureInfo("tr-TR").CompareInfo;

    private readonly List<Item> _all;
    private List<Item> _shown = new();
    private readonly TextBox _box;
    private readonly TextBlock _placeholder;
    private readonly StackPanel _list = new();
    private int _sel;
    private bool _closing;

    public CommandPalette(Window owner, IEnumerable<Item> items)
    {
        _all = items.ToList();

        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = 572;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new FontFamily("Segoe UI");

        _box = new TextBox
        {
            Background = Brushes.Transparent,
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderThickness = new Thickness(0),
            FontSize = 17,
            Padding = new Thickness(4, 6, 4, 6),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        _box.TextChanged += (_, _) => Refill();

        _placeholder = new TextBlock
        {
            Text = "Komut ara…  (sekme, gösterge, hazır görünüm, renk, oyun)",
            Foreground = new SolidColorBrush(Color.FromRgb(0x7E, 0x85, 0x8E)),
            FontSize = 15,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };

        var inputRow = new Grid();
        inputRow.Children.Add(_box);
        inputRow.Children.Add(_placeholder);

        var divider = new Border
        {
            Height = 1,
            Margin = new Thickness(0, 8, 0, 8),
            Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF))
        };

        var stack = new StackPanel();
        stack.Children.Add(inputRow);
        stack.Children.Add(divider);
        stack.Children.Add(_list);
        stack.Children.Add(new TextBlock
        {
            Text = "↑↓ seç  ·  Enter çalıştır  ·  Esc kapat",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0x7E, 0x85, 0x8E)),
            Margin = new Thickness(6, 10, 0, 0)
        });

        Content = new Border
        {
            Margin = new Thickness(16),
            Padding = new Thickness(14),
            CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x19, 0x1B, 0x20)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 0, Opacity = 0.55, Color = Colors.Black },
            Child = stack
        };

        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => CloseSafe();
        Loaded += (_, _) =>
        {
            Activate();
            _box.Focus();
            Keyboard.Focus(_box);
        };

        Refill();
    }

    private static bool Matches(Item it, string q) =>
        q.Length == 0
        || Tr.IndexOf(it.Title, q, CompareOptions.IgnoreCase) >= 0
        || Tr.IndexOf(it.Hint, q, CompareOptions.IgnoreCase) >= 0;

    private void Refill()
    {
        string q = _box.Text.Trim();
        _placeholder.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _shown = _all.Where(i => Matches(i, q)).Take(MaxRows).ToList();
        _sel = 0;
        Render();
    }

    private void Render()
    {
        _list.Children.Clear();

        if (_shown.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = "Sonuç yok",
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xA6)),
                Margin = new Thickness(8, 6, 0, 6)
            });
            return;
        }

        for (int i = 0; i < _shown.Count; i++)
        {
            var item = _shown[i];
            int index = i;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new TextBlock
            {
                Text = item.Title,
                FontSize = 14,
                Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var hint = new TextBlock
            {
                Text = item.Hint,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xA6)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 0, 0, 0)
            };
            Grid.SetColumn(hint, 1);
            grid.Children.Add(hint);

            var row = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 9, 12, 9),
                Cursor = Cursors.Hand,
                Background = i == _sel ? new SolidColorBrush(Accent.WithAlpha(0x40)) : Brushes.Transparent,
                Child = grid
            };
            row.MouseEnter += (_, _) =>
            {
                if (_sel == index) return;
                _sel = index;
                Render();
            };
            row.MouseLeftButtonUp += (_, _) => RunAt(index);
            _list.Children.Add(row);
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                CloseSafe();
                break;
            case Key.Down:
                e.Handled = true;
                if (_shown.Count > 0) { _sel = (_sel + 1) % _shown.Count; Render(); }
                break;
            case Key.Up:
                e.Handled = true;
                if (_shown.Count > 0) { _sel = (_sel - 1 + _shown.Count) % _shown.Count; Render(); }
                break;
            case Key.Enter:
                e.Handled = true;
                RunAt(_sel);
                break;
        }
    }

    private void RunAt(int index)
    {
        if (index < 0 || index >= _shown.Count) return;
        var run = _shown[index].Run;
        CloseSafe();
        // Pencere kapandıktan sonra çalıştır: odak ve sekme geçişi paletle çakışmasın
        Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            try { run(); }
            catch (Exception ex) { App.LogError("Komut paleti", ex); }
        }));
    }

    private void CloseSafe()
    {
        if (_closing) return;
        _closing = true;
        try { Close(); } catch { /* zaten kapanıyor */ }
    }
}
