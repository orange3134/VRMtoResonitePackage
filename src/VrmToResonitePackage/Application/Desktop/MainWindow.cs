using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VrmToResonitePackage.Vrm;
using VrmToResonitePackage.Vrchat;

namespace VrmToResonitePackage;

internal sealed class MainWindow : Window
{
    private readonly Grid _root;
    private readonly Image _logo;
    private readonly Grid _dropZone;
    private readonly TextBlock _title;
    private readonly TextBlock _message;
    private readonly TextBlock _detail;
    private readonly Button _settingsButton;
    private readonly Button _helpButton;
    private readonly Button _openLogsButton;
    private readonly DispatcherTimer _spinnerTimer;
    private readonly Grid _loadingArea;
    private readonly RotateTransform _spinnerRotation = new();
    private readonly Border _packageIcon;
    private readonly GuiSettings _settings;
    private TextBlock _loadingCaption;
    private TextBlock _dropPrompt;
    private IReadOnlyList<string> _outputFiles = Array.Empty<string>();
    private string _lastLogPath;
    private ConversionRunResult _lastResult;
    private bool _isConverting;
    private bool _isCheckingForUpdates;
    private Point _dragStart;

    public MainWindow(IReadOnlyList<string> initialFiles)
    {
        _settings = GuiSettings.Load();
        AppLocalization.Initialize(_settings.Language);

        Title = $"ResoPon  v{AppVersion.Display}";
        Width = 760;
        Height = 500;
        MinWidth = 560;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        AllowDrop = true;
        Icon = LoadWindowIcon();
        TitleBarTheme.Apply(this);
        GuiTheme.Apply(this);

        _root = new Grid
        {
            Background = new SolidColorBrush(Color.FromRgb(248, 244, 252))
        };
        Content = _root;

        // Themed icon button: shares the rounded white/accent-outline style; the accent glyph color
        // is kept as a local value and zero padding centers the gear in the fixed 44x44 box.
        _settingsButton = new Button
        {
            Content = "⚙",
            Width = 44,
            Height = 44,
            FontSize = 22,
            Padding = new Thickness(0),
            ToolTip = AppLocalization.Get("Settings"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 18, 18, 0),
            Foreground = AccentBrush
        };
        _settingsButton.Click += (_, _) => OpenSettings();

        _helpButton = new Button
        {
            Content = "?",
            Width = 44,
            Height = 44,
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(0),
            ToolTip = AppLocalization.Get("Help"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 18, 70, 0),
            Foreground = AccentBrush
        };
        System.Windows.Automation.AutomationProperties.SetName(_helpButton, AppLocalization.Get("Help"));
        _helpButton.Click += (_, _) => new HelpWindow { Owner = this }.ShowDialog();

        var center = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(32),
            MaxWidth = 640
        };

        _logo = new Image
        {
            Source = SvgImage.Load("logo.svg", TextColor),
            Width = 380,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            SnapsToDevicePixels = true
        };

        _loadingArea = BuildLoadingArea();

        _title = new TextBlock
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 36,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextBrush,
            TextWrapping = TextWrapping.Wrap
        };
        _message = new TextBlock
        {
            Margin = new Thickness(0, 18, 0, 0),
            TextAlignment = TextAlignment.Center,
            FontSize = 20,
            Foreground = TextBrush,
            TextWrapping = TextWrapping.Wrap
        };
        _detail = new TextBlock
        {
            Margin = new Thickness(0, 12, 0, 0),
            TextAlignment = TextAlignment.Center,
            FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromRgb(110, 110, 110)),
            TextWrapping = TextWrapping.Wrap
        };

        _openLogsButton = new Button
        {
            Content = AppLocalization.Get("OpenLogFolder"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 16, 0, 0),
            Visibility = Visibility.Collapsed
        };
        _openLogsButton.Click += (_, _) => GuiApp.OpenLogFolder(this);

        _dropZone = BuildDropZone();

        _packageIcon = BuildPackageIcon();
        _packageIcon.Visibility = Visibility.Collapsed;
        _packageIcon.MouseLeftButtonDown += (_, e) => _dragStart = e.GetPosition(this);
        _packageIcon.MouseMove += PackageIconOnMouseMove;

        center.Children.Add(_logo);
        center.Children.Add(_loadingArea);
        center.Children.Add(_packageIcon);
        center.Children.Add(_title);
        center.Children.Add(_dropZone);
        center.Children.Add(_message);
        center.Children.Add(_detail);
        center.Children.Add(_openLogsButton);
        _root.Children.Add(center);
        _root.Children.Add(_settingsButton);
        _root.Children.Add(_helpButton);

        DragEnter += WindowOnDragEnter;
        Drop += WindowOnDrop;

        _spinnerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _spinnerTimer.Tick += (_, _) => _spinnerRotation.Angle = (_spinnerRotation.Angle + 7) % 360;

        ShowIdle();
        Loaded += async (_, _) => await OnLoadedAsync(initialFiles);
    }

    private async Task OnLoadedAsync(IReadOnlyList<string> initialFiles)
    {
        if (_settings.CheckForUpdates && AutoUpdater.CanSelfUpdate)
        {
            bool installingUpdate;
            _isCheckingForUpdates = true;
            try
            {
                installingUpdate = await CheckForUpdateAsync(initialFiles);
            }
            finally
            {
                _isCheckingForUpdates = false;
            }
            if (installingUpdate)
            {
                return;
            }
        }

        // Conversion checks setup itself before reading any input; do not prompt twice
        // for file-associated startup. Without files, still check after the update flow.
        if (initialFiles.Count > 0)
        {
            await StartConversion(initialFiles);
        }
        else
        {
            EnsureResoniteAvailable(out _);
        }
    }

    private bool EnsureResoniteAvailable(out string resonitePath)
    {
        resonitePath = null;
        while (true)
        {
            try
            {
                resonitePath = ResoniteLocator.Locate(_settings.ResonitePath);
                return true;
            }
            catch (Exception)
            {
                var dialog = new ResoniteSetupWindow(_settings.ResonitePath)
                {
                    Owner = this
                };
                dialog.ShowDialog();
                switch (dialog.Action)
                {
                    case ResoniteSetupAction.Settings:
                        OpenSettings();
                        break;
                    case ResoniteSetupAction.Retry:
                        break;
                    default:
                        return false;
                }
            }
        }
    }

    private async Task<bool> CheckForUpdateAsync(IReadOnlyList<string> restartArguments)
    {
        UpdateRelease release;
        try
        {
            release = await AutoUpdater.CheckAsync();
        }
        catch
        {
            // Startup update checks are best-effort and must never prevent conversion.
            return false;
        }

        if (release == null)
        {
            return false;
        }

        MessageBoxResult choice = MessageBox.Show(
            this,
            AppLocalization.Format("UpdateAvailableMessage", AppVersion.Display, release.Version),
            AppLocalization.Get("UpdateAvailableTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);
        if (choice != MessageBoxResult.Yes)
        {
            return false;
        }

        try
        {
            ShowConverting(AppLocalization.Get("DownloadingUpdate"));
            string downloadedPath = await AutoUpdater.DownloadAsync(release);
            AutoUpdater.StartInstallAndRestart(downloadedPath, restartArguments);
            Application.Current.Shutdown();
            return true;
        }
        catch (Exception ex)
        {
            ShowIdle();
            MessageBox.Show(
                this,
                AppLocalization.Format("UpdateFailedMessage", ex.Message),
                AppLocalization.Get("UpdateFailedTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }
    }

    // Theme: base color #caa4ec, white text on the base color, #3e3e3e text on light backgrounds.
    private static Color AccentColor { get; } = Color.FromRgb(0xca, 0xa4, 0xec);
    private static Color TextColor { get; } = Color.FromRgb(0x3e, 0x3e, 0x3e);
    private static Brush AccentBrush { get; } = Frozen(AccentColor);
    private static Brush TextBrush { get; } = Frozen(TextColor);

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void ShowIdle()
    {
        _openLogsButton.Visibility = Visibility.Collapsed;
        _lastResult = null;
        _isConverting = false;
        _spinnerTimer.Stop();
        _logo.Visibility = Visibility.Visible;
        _dropZone.Visibility = Visibility.Visible;
        _loadingArea.Visibility = Visibility.Collapsed;
        _packageIcon.Visibility = Visibility.Collapsed;
        _title.Visibility = Visibility.Collapsed;
        _message.Visibility = Visibility.Collapsed;
        _detail.Visibility = Visibility.Collapsed;
        _settingsButton.IsEnabled = true;
        _title.Text = "";
        _message.Text = "";
        _detail.Text = "";
    }

    private void ShowConverting(string fileName)
    {
        _openLogsButton.Visibility = Visibility.Collapsed;
        _isConverting = true;
        _logo.Visibility = Visibility.Collapsed;
        _dropZone.Visibility = Visibility.Collapsed;
        _loadingArea.Visibility = Visibility.Visible;
        _packageIcon.Visibility = Visibility.Collapsed;
        _title.Visibility = Visibility.Collapsed;
        _message.Visibility = Visibility.Visible;
        _detail.Visibility = Visibility.Visible;
        _settingsButton.IsEnabled = false;
        _spinnerTimer.Start();
        _message.Text = fileName;
        _detail.Text = AppLocalization.Get("ConversionLogLocation");
    }

    private void ShowComplete(ConversionRunResult result)
    {
        _openLogsButton.Visibility = result.ExitCode == 0 ? Visibility.Collapsed : Visibility.Visible;
        _lastResult = result;
        _isConverting = false;
        _spinnerTimer.Stop();
        _logo.Visibility = Visibility.Collapsed;
        _dropZone.Visibility = Visibility.Collapsed;
        _loadingArea.Visibility = Visibility.Collapsed;
        _title.Visibility = Visibility.Visible;
        _message.Visibility = Visibility.Visible;
        _detail.Visibility = Visibility.Visible;
        _settingsButton.IsEnabled = true;
        _outputFiles = result.OutputFiles.Where(File.Exists).ToArray();
        _packageIcon.Visibility = _outputFiles.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        _lastLogPath = result.LogPath;
        _title.Text = result.ExitCode == 0
            ? AppLocalization.Get("ConversionComplete")
            : _outputFiles.Count > 0 ? AppLocalization.Format("PartialConversion", _outputFiles.Count)
                                     : AppLocalization.Get("ConversionFailed");
        _message.Text = _outputFiles.Count > 0
            ? AppLocalization.Get("DragPackageToResonite")
            : AppLocalization.Get("CheckLog");
        _detail.Text = result.ExitCode == 0
            ? Path.GetFileName(result.OutputFiles.FirstOrDefault() ?? "")
            : AppLocalization.Format("LogPath", result.LogPath);
    }

    private async Task StartConversion(IReadOnlyList<string> files)
    {
        if (_isConverting)
        {
            return;
        }

        // Gate every GUI conversion entry path before parsing or inspecting input files.
        // Reuse the resolved path so setup is not checked again after avatar selection.
        if (!EnsureResoniteAvailable(out string resonitePath))
        {
            return;
        }

        string[] inputFiles = files.Where(GuiApp.IsSupportedInput).ToArray();
        if (inputFiles.Length == 0)
        {
            _detail.Text = AppLocalization.Get("UnsupportedInput");
            return;
        }

        _lastLogPath = null;
        try
        {
            // Input analysis can also fail; show the same recoverable error UI.
            List<ConversionJob> jobs = await BuildConversionJobs(inputFiles, resonitePath);
            if (jobs == null)
            {
                ShowIdle(); // user cancelled the avatar selection
                return;
            }

            var results = new List<ConversionRunResult>();
            string batchFile = jobs.Count > 1 ? Path.GetTempFileName() : null;
            try
            {
                foreach (ConversionJob job in jobs)
                {
                    ShowConverting(job.DisplayName);
                    var result = await RunConversionProcessAsync(job.Options, resonitePath, batchFile);
                    results.Add(result);
                    if (batchFile != null) File.AppendAllLines(batchFile, result.OutputFiles);
                }
            }
            finally
            {
                if (batchFile != null) File.Delete(batchFile);
            }
            ShowComplete(ConversionRunResult.Combine(results));
        }
        catch (Exception ex)
        {
            _isConverting = false;
            _lastResult = null;
            _openLogsButton.Visibility = Visibility.Visible;
            _spinnerTimer.Stop();
            _logo.Visibility = Visibility.Collapsed;
            _dropZone.Visibility = Visibility.Collapsed;
            _loadingArea.Visibility = Visibility.Collapsed;
            _packageIcon.Visibility = Visibility.Collapsed;
            _title.Visibility = Visibility.Visible;
            _message.Visibility = Visibility.Visible;
            _detail.Visibility = Visibility.Visible;
            _settingsButton.IsEnabled = true;
            _title.Text = AppLocalization.Get("ConversionFailed");
            _message.Text = ex.Message;
            _detail.Text = string.IsNullOrWhiteSpace(_lastLogPath)
                ? ""
                : AppLocalization.Format("LogPath", _lastLogPath);
        }
    }

    /// <summary>
    /// Builds the conversion jobs, prompting for avatar selection on any .unitypackage that holds
    /// more than one avatar. Consecutive VRMs with shared settings form a batch; each .unitypackage becomes its own
    /// job carrying the selected prefab name for the progress display. Returns null if the user
    /// cancels a selection.
    /// </summary>
    private async Task<List<ConversionJob>> BuildConversionJobs(string[] inputFiles, string resonitePath)
    {
        // Listing a package's avatars uses Elements.Core (UniLog); the GUI process must resolve
        // Resonite's assemblies for that to JIT. The CLI path installs this; the GUI doesn't, so
        // ensure it before parsing (best-effort — if it fails, listing falls back to no dialog).
        EnsureAssemblyResolver(resonitePath);

        var batchFiles = new List<string>();
        var jobs = new List<ConversionJob>();
        void FlushBatch()
        {
            if (batchFiles.Count == 0) return;
            jobs.Add(new ConversionJob(_settings.ToCliOptions(batchFiles), Path.GetFileName(batchFiles[0])));
            batchFiles.Clear();
        }

        foreach (string file in inputFiles)
        {
            string extension = Path.GetExtension(file);
            if (_settings.PromptMtoonTransparentBlendMode &&
                string.Equals(extension, ".vrm", StringComparison.OrdinalIgnoreCase))
            {
                ShowConverting(AppLocalization.Format("AnalyzingFile", Path.GetFileName(file)));
                IReadOnlyList<string> transparentMaterials = await Task.Run(() => ListMtoonTransparentMaterials(file));
                if (transparentMaterials.Count > 0)
                {
                    IReadOnlyList<string> cutoutMaterials = SelectTransparentModes(transparentMaterials);
                    if (cutoutMaterials == null)
                    {
                        return null;
                    }

                    CliOptions option = _settings.ToCliOptions(new[] { file });
                    foreach (string material in cutoutMaterials)
                    {
                        option.TransparentCutoutMaterials.Add(material);
                    }
                    FlushBatch();
                    jobs.Add(new ConversionJob(option, Path.GetFileName(file)));
                    continue;
                }
            }

            if (string.Equals(extension, ".unitypackage", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(extension, ".prefab", StringComparison.OrdinalIgnoreCase))
            {
                ShowConverting(AppLocalization.Format("AnalyzingFile", Path.GetFileName(file)));
                IReadOnlyList<VrchatAvatarChoice> avatars = await Task.Run(() => ListPackageAvatars(file));
                VrchatAvatarChoice selected = avatars.Count == 1 ? avatars[0] : null;
                if (avatars.Count > 1)
                {
                    selected = SelectAvatar(file, avatars);
                    if (selected == null)
                    {
                        return null; // cancelled
                    }
                }

                CliOptions option = _settings.ToCliOptions(new[] { file });
                option.AvatarId = selected?.Id;
                if (_settings.PromptMtoonTransparentBlendMode)
                {
                    IReadOnlyList<string> transparentMaterials = await Task.Run(() =>
                        ListUnityTransparentMaterials(file, option.AvatarId));
                    if (transparentMaterials.Count > 0)
                    {
                        IReadOnlyList<string> cutoutMaterials = SelectTransparentModes(transparentMaterials);
                        if (cutoutMaterials == null)
                        {
                            return null;
                        }
                        option.TransparentCutoutMaterials.UnionWith(cutoutMaterials);
                    }
                }
                string prefabName = Path.GetFileName(selected?.SourcePath);
                string displayName = string.IsNullOrWhiteSpace(prefabName)
                    ? Path.GetFileName(file)
                    : $"{Path.GetFileName(file)}\n{prefabName}";
                FlushBatch();
                jobs.Add(new ConversionJob(option, displayName));
                continue;
            }
            batchFiles.Add(file);
        }

        FlushBatch();
        return jobs;
    }

    private sealed record ConversionJob(CliOptions Options, string DisplayName);

    private bool _resolverInstalled;

    private void EnsureAssemblyResolver(string resonitePath)
    {
        if (_resolverInstalled)
        {
            return;
        }
        try
        {
            ResoniteLocator.InstallAssemblyResolver(resonitePath);
            _resolverInstalled = true;
        }
        catch
        {
            // Resolver setup failed; avatar listing will fall back to a single auto-selected avatar.
        }
    }

    private static IReadOnlyList<VrchatAvatarChoice> ListPackageAvatars(string path)
    {
        using var profile = ConversionProfile.Start("avatar-list");
        try
        {
            using Unity.UnityPackage package = Unity.UnityPackage.Open(path);
            profile?.Mark("package-open");
            return Vrchat.VrchatAvatarParser.ListAvatars(package);
        }
        catch
        {
            // If listing fails, fall through to a normal (auto-select) conversion.
            return Array.Empty<VrchatAvatarChoice>();
        }
    }

    private static IReadOnlyList<string> ListMtoonTransparentMaterials(string path)
    {
        VrmModel model = VrmParser.Parse(path);
        return model.Materials.Values
            .Where(material => material.IsMToon && material.AlphaMode == "blend")
            .Select(material => material.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static IReadOnlyList<string> ListUnityTransparentMaterials(string path, AvatarCandidateId id)
    {
        using Unity.UnityPackage package = Unity.UnityPackage.Open(path);
        Vrchat.VrchatAvatar avatar = Vrchat.VrchatAvatarParser.Parse(package, null, id);
        return Vrchat.VrchatMaterialBuilder.ListTransparentMaterials(avatar, package);
    }

    private VrchatAvatarChoice SelectAvatar(string packageFile, IReadOnlyList<VrchatAvatarChoice> avatars)
    {
        var dialog = new AvatarSelectionWindow(Path.GetFileName(packageFile), avatars) { Owner = this };
        return dialog.ShowDialog() == true ? dialog.SelectedAvatar : null;
    }

    private IReadOnlyList<string> SelectTransparentModes(IReadOnlyList<string> materials)
    {
        var dialog = new TransparentModeWindow(materials) { Owner = this };
        return dialog.ShowDialog() == true ? dialog.CutoutMaterials : null;
    }

    private static Task<ConversionRunResult> RunConversionProcessAsync(
        CliOptions options, string resonitePath, string batchFile)
    {
        string logsDirectory = Path.Combine(AppContext.BaseDirectory, "Logs");
        return ConversionRunResult.CaptureAsync((output, error) =>
            Task.Run(() => ConversionProcess.RunBatch(options, resonitePath, output, error, batchFile)),
            options.InputFiles.Count, logsDirectory);
    }

    private void WindowOnDragEnter(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) &&
                    !_isConverting &&
                    !_isCheckingForUpdates
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void WindowOnDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) || _isConverting || _isCheckingForUpdates)
        {
            return;
        }
        await StartConversion((string[])e.Data.GetData(DataFormats.FileDrop));
    }

    private void PackageIconOnMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _outputFiles.Count == 0)
        {
            return;
        }
        Point current = e.GetPosition(this);
        if (Math.Abs(current.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var files = new StringCollection();
        foreach (string file in _outputFiles.Where(File.Exists))
        {
            files.Add(file);
        }
        if (files.Count == 0)
        {
            return;
        }

        var data = new DataObject();
        data.SetFileDropList(files);
        DragDrop.DoDragDrop(_packageIcon, data, DragDropEffects.Copy);
    }

    private void OpenSettings()
    {
        var dialog = new SettingsWindow(_settings)
        {
            Owner = this
        };
        if (dialog.ShowDialog() == true)
        {
            _settings.CopyFrom(dialog.Settings);
            _settings.Save();
            AppLocalization.Initialize(_settings.Language);
            ApplyLocalization();
        }
    }

    private void ApplyLocalization()
    {
        _openLogsButton.Content = AppLocalization.Get("OpenLogFolder");
        _settingsButton.ToolTip = AppLocalization.Get("Settings");
        _helpButton.ToolTip = AppLocalization.Get("Help");
        System.Windows.Automation.AutomationProperties.SetName(_helpButton, AppLocalization.Get("Help"));
        _loadingCaption.Text = AppLocalization.Get("Converting");
        _dropPrompt.Text = AppLocalization.Get("DropPrompt");
        if (_lastResult != null)
        {
            ShowComplete(_lastResult);
        }
        else if (_title.Visibility == Visibility.Visible)
        {
            _title.Text = AppLocalization.Get("ConversionFailed");
            _detail.Text = string.IsNullOrWhiteSpace(_lastLogPath)
                ? ""
                : AppLocalization.Format("LogPath", _lastLogPath);
        }
    }

    private static ImageSource LoadWindowIcon()
    {
        try
        {
            using Stream stream = typeof(MainWindow).Assembly
                .GetManifestResourceStream("VrmToResonitePackage.Resources.ResoPon.png");
            if (stream == null)
            {
                return null;
            }
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The rotating loading mark with the "変換中..." caption layered on top of it.</summary>
    private Grid BuildLoadingArea()
    {
        var area = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8),
            Visibility = Visibility.Collapsed
        };
        area.Children.Add(new Image
        {
            Source = SvgImage.Load("loading.svg", AccentColor),
            Width = 150,
            Height = 150,
            Stretch = Stretch.Uniform,
            RenderTransform = _spinnerRotation,
            RenderTransformOrigin = new Point(0.5, 0.5)
        });
        _loadingCaption = new TextBlock
        {
            Text = AppLocalization.Get("Converting"),
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        area.Children.Add(_loadingCaption);
        return area;
    }

    /// <summary>Large rounded dashed drop target that signals where to drag VRM files.</summary>
    private Grid BuildDropZone()
    {
        var zone = new Grid
        {
            Margin = new Thickness(0, 30, 0, 0),
            MaxWidth = 540,
            Visibility = Visibility.Collapsed
        };
        zone.Children.Add(new System.Windows.Shapes.Rectangle
        {
            RadiusX = 20,
            RadiusY = 20,
            Stroke = AccentBrush,
            StrokeThickness = 2.5,
            StrokeDashArray = new DoubleCollection { 4, 3 },
            StrokeDashCap = PenLineCap.Round,
            Fill = Frozen(Color.FromArgb(38, AccentColor.R, AccentColor.G, AccentColor.B))
        });
        var content = new StackPanel
        {
            Margin = new Thickness(44, 34, 44, 34),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        content.Children.Add(new Image
        {
            Source = SvgImage.Load("arrow.svg", AccentColor),
            Width = 46,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 12)
        });
        _dropPrompt = new TextBlock
        {
            Text = AppLocalization.Get("DropPrompt"),
            TextAlignment = TextAlignment.Center,
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextBrush,
            TextWrapping = TextWrapping.Wrap
        };
        content.Children.Add(_dropPrompt);
        zone.Children.Add(content);
        return zone;
    }

    private static Border BuildPackageIcon()
    {
        var icon = new Border
        {
            Width = 116,
            Height = 132,
            Margin = new Thickness(0, 0, 0, 22),
            Background = Brushes.White,
            BorderBrush = AccentBrush,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(6),
            Cursor = Cursors.Hand
        };
        var panel = new Grid();
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.Children.Add(new TextBlock
        {
            Text = "R",
            FontSize = 52,
            FontWeight = FontWeights.Bold,
            Foreground = AccentBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        var label = new TextBlock
        {
            Text = ".resonitepackage",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.FromRgb(0x3e, 0x3e, 0x3e)),
            Margin = new Thickness(6, 0, 6, 10),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetRow(label, 1);
        panel.Children.Add(label);
        icon.Child = panel;
        return icon;
    }
}
