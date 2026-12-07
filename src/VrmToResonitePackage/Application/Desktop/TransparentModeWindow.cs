using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VrmToResonitePackage;

/// <summary>Modal dialog that lets users override Alpha materials to Cutout.</summary>
internal sealed class TransparentModeWindow : Window
{
    private readonly Dictionary<string, ComboBox> _modeBoxes = new(StringComparer.Ordinal);

    public IReadOnlyList<string> CutoutMaterials { get; private set; } = Array.Empty<string>();

    public TransparentModeWindow(IReadOnlyList<string> materials)
    {
        Title = AppLocalization.Get("TransparentModeTitle");
        Width = 560;
        Height = 520;
        MinWidth = 460;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(248, 244, 252));
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;

        TitleBarTheme.Apply(this);
        GuiTheme.Apply(this);

        var root = new DockPanel { Margin = new Thickness(24) };
        Content = root;

        var header = new StackPanel();
        DockPanel.SetDock(header, Dock.Top);
        header.Children.Add(new TextBlock
        {
            Text = AppLocalization.Get("TransparentModeTitle"),
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x3e, 0x3e, 0x3e))
        });
        header.Children.Add(new TextBlock
        {
            Text = AppLocalization.Get("TransparentModeDescription"),
            Margin = new Thickness(0, 10, 0, 0),
            FontSize = 13,
            LineHeight = 21,
            Foreground = new SolidColorBrush(Color.FromRgb(110, 110, 110)),
            TextWrapping = TextWrapping.Wrap
        });
        header.Margin = new Thickness(0, 0, 0, 16);
        root.Children.Add(header);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        DockPanel.SetDock(buttons, Dock.Bottom);
        var cancel = new Button { Content = AppLocalization.Get("Cancel"), MinWidth = 104, Margin = new Thickness(0, 0, 10, 0) };
        var ok = new Button
        {
            Content = AppLocalization.Get("Convert"),
            MinWidth = 104,
            Style = (Style)FindResource(GuiTheme.AccentButtonKey)
        };
        cancel.Click += (_, _) => DialogResult = false;
        ok.Click += (_, _) => Confirm();
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        root.Children.Add(buttons);

        var list = new StackPanel();
        foreach (string material in materials)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock
            {
                Text = material,
                ToolTip = material,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromRgb(0x3e, 0x3e, 0x3e)),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var mode = new ComboBox
            {
                Width = 120,
                Height = 34,
                Margin = new Thickness(14, 0, 0, 0)
            };
            mode.Items.Add("Alpha");
            mode.Items.Add("Cutout");
            mode.SelectedIndex = 0;
            Grid.SetColumn(mode, 1);
            row.Children.Add(mode);
            _modeBoxes[material] = mode;
            list.Children.Add(row);
        }

        root.Children.Add(new ScrollViewer
        {
            Content = list,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
    }

    private void Confirm()
    {
        CutoutMaterials = _modeBoxes
            .Where(pair => string.Equals(pair.Value.SelectedItem as string, "Cutout", StringComparison.Ordinal))
            .Select(pair => pair.Key)
            .ToArray();
        DialogResult = true;
    }
}
