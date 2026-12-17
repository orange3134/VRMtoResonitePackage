using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace VrmToResonitePackage;

internal sealed class SettingsWindow : Window
{
    private static string DefaultOutputDirectoryText => AppLocalization.Get("DefaultOutputDirectory");
    private static string AutoDetectText => AppLocalization.Get("AutoDetect");
    private static string AutoValueText => AppLocalization.Get("Auto");

    private readonly ComboBox _language = new();
    private readonly TextBox _outputDirectory = new();
    private readonly TextBox _resonitePath = new();
    private readonly CheckBox _noAvatar = new() { Content = AppLocalization.Get("NoAvatarSetup") };
    private readonly CheckBox _faceTracking = new() { Content = AppLocalization.Get("GenerateFaceTracking") };
    private readonly CheckBox _noProtection = new() { Content = AppLocalization.Get("NoAvatarProtection") };
    private readonly CheckBox _noExpressionMenu = new() { Content = AppLocalization.Get("NoExpressionMenu") };
    private readonly CheckBox _defaultUserScale = new() { Content = AppLocalization.Get("KeepOriginalAvatarScale") };
    private readonly CheckBox _keepWorkingFiles = new() { Content = AppLocalization.Get("KeepWorkingFiles") };
    private readonly CheckBox _promptMtoonTransparentBlendMode = new() { Content = AppLocalization.Get("ChooseTransparentMode") };
    private readonly CheckBox _checkForUpdates = new() { Content = AppLocalization.Get("CheckForUpdates") };
    private readonly TextBox _viewForward = new();
    private readonly TextBox _viewUp = new();
    private readonly TextBox _nearClip = new();
    private bool _languageChanged;

    public SettingsWindow(GuiSettings settings)
    {
        Settings = settings.Clone();
        Title = AppLocalization.Get("Settings");
        Width = 560;
        Height = 620;
        MinWidth = 480;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(248, 244, 252));
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;

        TitleBarTheme.Apply(this);
        GuiTheme.Apply(this);

        var panel = new StackPanel { Margin = new Thickness(28) };
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        foreach (AppLocaleInfo locale in AppLocalization.AvailableLocales)
        {
            _language.Items.Add(locale);
        }
        _language.SelectedItem = _language.Items
            .OfType<AppLocaleInfo>()
            .FirstOrDefault(locale => string.Equals(
                locale.Code,
                AppLocalization.CurrentLanguageCode,
                StringComparison.OrdinalIgnoreCase));
        _language.SelectionChanged += (_, _) => _languageChanged = true;

        panel.Children.Add(Header(AppLocalization.Get("DisplaySettings")));
        panel.Children.Add(SelectionField(AppLocalization.Get("Language"), _language));
        panel.Children.Add(_checkForUpdates);
        panel.Children.Add(Header(AppLocalization.Get("ConversionOptions"), new Thickness(0, 28, 0, 2)));
        panel.Children.Add(PathRow(AppLocalization.Get("OutputDirectory"), _outputDirectory));
        panel.Children.Add(PathRow(AppLocalization.Get("ResoniteDirectory"), _resonitePath));
        panel.Children.Add(_faceTracking);
        panel.Children.Add(_noProtection);
        panel.Children.Add(_noExpressionMenu);
        panel.Children.Add(_defaultUserScale);
        panel.Children.Add(_promptMtoonTransparentBlendMode);
        panel.Children.Add(_keepWorkingFiles);
        panel.Children.Add(Field(AppLocalization.Get("ViewForwardOffset"), _viewForward));
        panel.Children.Add(Field(AppLocalization.Get("ViewUpOffset"), _viewUp));
        panel.Children.Add(Field("NearClip(m)", _nearClip));

        var openLogs = new Button
        {
            Content = AppLocalization.Get("OpenLogFolder"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 10, 0)
        };
        openLogs.Click += (_, _) => GuiApp.OpenLogFolder(this);

        var buttonRow = new DockPanel { Margin = new Thickness(0, 28, 0, 0) };
        DockPanel.SetDock(openLogs, Dock.Left);
        buttonRow.Children.Add(openLogs);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var cancel = new Button { Content = AppLocalization.Get("Cancel"), MinWidth = 104, Margin = new Thickness(0, 0, 10, 0) };
        var save = new Button
        {
            Content = AppLocalization.Get("Save"),
            MinWidth = 104,
            Style = (Style)FindResource(GuiTheme.AccentButtonKey)
        };
        cancel.Click += (_, _) => DialogResult = false;
        save.Click += (_, _) => SaveAndClose();
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        buttonRow.Children.Add(buttons);
        panel.Children.Add(buttonRow);

        LoadValues();
    }

    public GuiSettings Settings { get; private set; }

    private void LoadValues()
    {
        _outputDirectory.Text = Settings.OutputDirectory ?? DefaultOutputDirectoryText;
        _resonitePath.Text = Settings.ResonitePath ?? AutoDetectText;
        _noAvatar.IsChecked = Settings.NoAvatar;
        _faceTracking.IsChecked = Settings.FaceTracking;
        _noProtection.IsChecked = Settings.NoProtection;
        _noExpressionMenu.IsChecked = Settings.NoExpressionMenu;
        _defaultUserScale.IsChecked = Settings.DefaultUserScale;
        _promptMtoonTransparentBlendMode.IsChecked = Settings.PromptMtoonTransparentBlendMode;
        _keepWorkingFiles.IsChecked = Settings.KeepWorkingFiles;
        _checkForUpdates.IsChecked = Settings.CheckForUpdates;
        _viewForward.Text = Settings.ViewForward?.ToString(CultureInfo.InvariantCulture) ?? AutoValueText;
        _viewUp.Text = Settings.ViewUp?.ToString(CultureInfo.InvariantCulture) ?? AutoValueText;
        _nearClip.Text = Settings.NearClip?.ToString(CultureInfo.InvariantCulture) ?? "0.075";
    }

    private void SaveAndClose()
    {
        try
        {
            Settings.OutputDirectory = EmptyToNull(_outputDirectory.Text, DefaultOutputDirectoryText);
            Settings.ResonitePath = EmptyToNull(_resonitePath.Text, AutoDetectText);
            Settings.NoAvatar = _noAvatar.IsChecked == true;
            Settings.FaceTracking = _faceTracking.IsChecked == true;
            Settings.NoProtection = _noProtection.IsChecked == true;
            Settings.NoExpressionMenu = _noExpressionMenu.IsChecked == true;
            Settings.DefaultUserScale = _defaultUserScale.IsChecked == true;
            Settings.PromptMtoonTransparentBlendMode = _promptMtoonTransparentBlendMode.IsChecked == true;
            Settings.KeepWorkingFiles = _keepWorkingFiles.IsChecked == true;
            Settings.CheckForUpdates = _checkForUpdates.IsChecked == true;
            if (_languageChanged && _language.SelectedItem is AppLocaleInfo locale)
            {
                Settings.Language = locale.Code;
            }
            Settings.ViewForward = ParseNullableFloat(_viewForward.Text, AppLocalization.Get("ViewForwardOffsetName"), AutoValueText);
            Settings.ViewUp = ParseNullableFloat(_viewUp.Text, AppLocalization.Get("ViewUpOffsetName"), AutoValueText);
            Settings.NearClip = ParseNullableFloat(_nearClip.Text, "NearClip");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, AppLocalization.Get("SettingsError"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static TextBlock Header(string text, Thickness? margin = null) => new()
    {
        Text = text,
        FontSize = 22,
        FontWeight = FontWeights.SemiBold,
        Foreground = new SolidColorBrush(Color.FromRgb(0x3e, 0x3e, 0x3e)),
        Margin = margin ?? new Thickness(0, 0, 0, 20)
    };

    private static FrameworkElement SelectionField(string label, ComboBox box)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(new TextBlock { Text = label, Foreground = new SolidColorBrush(Color.FromRgb(0x3e, 0x3e, 0x3e)) });
        box.Margin = new Thickness(0, 8, 0, 0);
        box.Height = 36;
        panel.Children.Add(box);
        return panel;
    }

    private static FrameworkElement Field(string label, TextBox box)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
        panel.Children.Add(new TextBlock { Text = label, Foreground = new SolidColorBrush(Color.FromRgb(0x3e, 0x3e, 0x3e)) });
        box.Margin = new Thickness(0, 8, 0, 0);
        box.Height = 36;
        panel.Children.Add(box);
        return panel;
    }

    private FrameworkElement PathRow(string label, TextBox box)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
        panel.Children.Add(new TextBlock { Text = label, Foreground = new SolidColorBrush(Color.FromRgb(0x3e, 0x3e, 0x3e)) });
        var row = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        box.Height = 36;
        row.Children.Add(box);
        var browse = new Button { Content = AppLocalization.Get("Browse"), MinWidth = 80, Height = 36, Margin = new Thickness(10, 0, 0, 0) };
        browse.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog();
            if (!string.IsNullOrWhiteSpace(box.Text))
            {
                dialog.InitialDirectory = box.Text;
            }
            if (dialog.ShowDialog(this) == true)
            {
                box.Text = dialog.FolderName;
            }
        };
        Grid.SetColumn(browse, 1);
        row.Children.Add(browse);
        panel.Children.Add(row);
        return panel;
    }

    private static string EmptyToNull(string value, string defaultText = null)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        string trimmed = value.Trim();
        return string.Equals(trimmed, defaultText, StringComparison.OrdinalIgnoreCase) ? null : trimmed;
    }

    private static float? ParseNullableFloat(string value, string label, string defaultText = null)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            string.Equals(value.Trim(), defaultText, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        if (!CliOptions.TryParseFiniteFloat(value, out float result))
        {
            throw new FormatException(AppLocalization.Format("NumberRequired", label));
        }
        return result;
    }
}
