using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VrmToResonitePackage.Vrchat;

namespace VrmToResonitePackage;

/// <summary>Modal dialog that asks which avatar to convert when a package contains several.</summary>
internal sealed class AvatarSelectionWindow : Window
{
    private readonly ListBox _list = new();

    public VrchatAvatarChoice SelectedAvatar { get; private set; }

    public AvatarSelectionWindow(string packageName, IReadOnlyList<VrchatAvatarChoice> avatars)
    {
        Title = AppLocalization.Get("SelectAvatarTitle");
        Width = 480;
        Height = 460;
        MinWidth = 400;
        MinHeight = 320;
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
            Text = AppLocalization.Get("SelectAvatar"),
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x3e, 0x3e, 0x3e))
        });
        header.Children.Add(new TextBlock
        {
            Text = packageName,
            Margin = new Thickness(0, 4, 0, 14),
            Foreground = new SolidColorBrush(Color.FromRgb(110, 110, 110)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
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

        for (int i = 0; i < avatars.Count; i++)
        {
            VrchatAvatarChoice avatar = avatars[i];
            var content = new StackPanel { Margin = new Thickness(4) };
            content.Children.Add(new TextBlock
            {
                Text = avatar.Name,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x3e, 0x3e, 0x3e))
            });
            content.Children.Add(new TextBlock
            {
                Text = avatars.Any(other => other.Id != avatar.Id && other.Name == avatar.Name && other.SourcePath == avatar.SourcePath)
                    ? $"{avatar.SourcePath}  ({avatar.Id.DescriptorId})" : avatar.SourcePath,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(140, 140, 140)),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            _list.Items.Add(new ListBoxItem { Content = content, Tag = avatar });
        }
        _list.SelectedIndex = 0;
        _list.MouseDoubleClick += (_, _) => Confirm();
        root.Children.Add(_list);
    }

    private void Confirm()
    {
        if (_list.SelectedItem is ListBoxItem item && item.Tag is VrchatAvatarChoice avatar)
        {
            SelectedAvatar = avatar;
            DialogResult = true;
        }
    }
}
