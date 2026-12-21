using System.Diagnostics;
using System.Numerics;
using Avalonia.Platform.Storage;
using GTAnimator.Automation;
using GTAnimator.Core;
using GTAnimator.Formats;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace GTAnimator.App;

public partial class MainWindow : Window
{
    private readonly EditorState _state = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _clock = new();
    private readonly Dictionary<int, TreeViewItem> _items = new();
    private bool _refreshing;
    private bool _busy;
    private AnimationFile? _file;
    private Skeleton? _ped;
    private PedModel? _model;

    private const string StartPed = "mp_m_freemode_01";

    public MainWindow()
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        View.Attach(_state);
        View.PosingStarted += () =>
        {
            if (_timer.IsEnabled) TogglePlay();
        };
        ObjectMode.Click += (_, _) => SetEditMode(false);
        EditMode.Click += (_, _) => SetEditMode(true);
        Tracks.Attach(_state);
        Title = AppInfo.Title;
        TitleBar.PointerPressed += OnTitleBarPressed;

        _state.Changed += Refresh;
        _state.SelectionChanged += () => Bones.SelectedItem = _items.GetValueOrDefault(_state.SelectedBone);
        Bones.SelectionChanged += (_, _) =>
        {
            if (Bones.SelectedItem is TreeViewItem { Tag: int bone }) _state.Select(bone);
        };

        foreach (var box in new[] { RotationX, RotationY, RotationZ })
            box.ValueChanged += (_, _) =>
            {
                if (!_refreshing)
                    WriteKey(new Vector3((float)(RotationX.Value ?? 0), (float)(RotationY.Value ?? 0),
                        (float)(RotationZ.Value ?? 0)));
            };

        foreach (var box in new[] { PositionX, PositionY, PositionZ })
            box.ValueChanged += (_, _) =>
            {
                if (!_refreshing)
                    WritePosition(new Vector3((float)(PositionX.Value ?? 0), (float)(PositionY.Value ?? 0),
                        (float)(PositionZ.Value ?? 0)));
            };

        RotateTool.Click += (_, _) => SetBoneTool(false);
        MoveTool.Click += (_, _) => SetBoneTool(true);
        PickPed.Click += async (_, _) => await PickPedFromGame();
        ImportPed.Click += async (_, _) => await ImportPedFromDisk();
        RemovePed.Click += (_, _) => UsePed(null);
        ShowBones.Click += (_, _) => View.ShowBones = ShowBones.IsChecked;
        ShowHelpers.Click += (_, _) => View.ShowHelpers = ShowHelpers.IsChecked;
        OpenFile.Click += async (_, _) => await OpenFromDisk();
        SearchGame.Click += async (_, _) => await SearchInGame();
        Clips.SelectionChanged += (_, _) =>
        {
            if (_refreshing || Clips.SelectedItem is not string name) return;
            ShowClip(name);
            View.Focus();
        };
        Exit.Click += (_, _) => Close();
        AddKey.Click += (_, _) => InsertKey();
        RemoveKey.Click += (_, _) => DeleteKey();
        Undo.Click += (_, _) => _state.Undo();
        Redo.Click += (_, _) => _state.Redo();
        OpenSettings.Click += async (_, _) =>
        {
            await new SettingsWindow().ShowDialog(this);
            // Language or shortcuts may have changed.
            UpdatePlayButton();
            ApplyKeyLabels();
            View.Focus();
        };
        ShowProperties.Click += (_, _) => UpdatePanels();
        ShowTimeline.Click += (_, _) => UpdatePanels();
        ShowGrid.Click += (_, _) => View.ShowGrid = ShowGrid.IsChecked;
        ResetCamera.Click += (_, _) => View.ResetCamera();
        FullScreen.Click += (_, _) => ToggleFullScreen();

        First.Click += (_, _) => _state.Seek(0);
        Previous.Click += (_, _) => _state.Seek(_state.CurrentFrame - 1);
        Play.Click += (_, _) => TogglePlay();
        Next.Click += (_, _) => _state.Seek(_state.CurrentFrame + 1);
        Last.Click += (_, _) => _state.Seek(_state.Clip.FrameCount - 1);
        _timer.Tick += (_, _) =>
        {
            var next = _state.Frame + (float)_clock.Elapsed.TotalSeconds * _state.Clip.FramesPerSecond;
            _clock.Restart();
            _state.Seek(next % (_state.Clip.FrameCount - 1));
        };

        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        MainMenu.Closed += (_, _) => View.Focus();
        Opened += (_, _) =>
        {
            View.Focus();
            GameLibrary.Preload();
            _ = LoadStartPed();
            StartControl();
        };
        UpdatePlayButton();
        Refresh();
        ApplyKeyLabels();
    }

    /// <summary>The freemode character is put on the scene at start, so there is something to animate right away.</summary>
    private async Task LoadStartPed()
    {
        if (!Core.Game.GtaV.IsInstalledIn(Settings.Current.GtaVPath)) return;
        await Run("busy.ped", async () =>
        {
            var game = await GameLibrary.GtaV();
            if (game.PedNames.Contains(StartPed, StringComparer.OrdinalIgnoreCase))
                UsePed(await Task.Run(() => game.LoadPed(StartPed)));
        });
    }

    private async Task PickPedFromGame()
    {
        if (_busy) return;
        GameArchive? game = null;
        if (!await Run("busy.game", async () => game = await GameLibrary.GtaV())) return;
        var name = await new SearchWindow(game!.PedNames, "ped.title", "ped.hint").ShowDialog<string?>(this);
        if (name is not null) await LoadPed(() => game.LoadPed(name));
        View.Focus();
    }

    private async Task ImportPedFromDisk()
    {
        if (_busy) return;
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("ped.importTitle"),
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("GTA V model") { Patterns = ["*.ydd", "*.yft", "*.ydd.xml", "*.yft.xml"] }],
        });
        var paths = picked.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count == 0) return;

        // Without a .yft the skeleton from the game is needed.
        GameArchive? game = null;
        if (!paths.Any(p => p.Contains(".yft", StringComparison.OrdinalIgnoreCase)) &&
            !await Run("busy.game", async () => game = await GameLibrary.GtaV())) return;
        await LoadPed(() => PedSource.FromFiles(paths, () => game!.PedSkeleton()));
    }

    private Task LoadPed(Func<PedModel> load) => Run("busy.ped", async () => UsePed(await Task.Run(load)));

    /// <summary>Swaps the model; the loaded animation and edits move to its skeleton.</summary>
    private void UsePed(PedModel? model)
    {
        var skeleton = model?.Skeleton ?? _state.Skeleton;
        _model = model;
        RemovePed.IsEnabled = model is not null;
        if (skeleton is null) return;

        var clip = _state.Skeleton is { } old ? _state.Clip.Remap(old, skeleton) : _state.Clip;
        _ped = skeleton;
        Display(clip);
    }

    private async Task OpenFromDisk()
    {
        if (_busy) return;
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            FileTypeFilter = [new FilePickerFileType("GTA V animation") { Patterns = ["*.ycd", "*.ycd.xml", "*.gtanim.json"] }],
        });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path) return;
        if (path.EndsWith(Project.Extension, StringComparison.OrdinalIgnoreCase))
            await Run("busy.animation", () => Project.Load(new AppWorld(this), path));
        else
            await LoadAnimation(_ => AnimationFile.Open(path));
    }

    private async Task SearchInGame()
    {
        if (_busy) return;
        GameArchive? game = null;
        if (!await Run("busy.game", async () => game = await GameLibrary.GtaV())) return;
        var name = await new SearchWindow(game!.AnimationNames).ShowDialog<string?>(this);
        if (name is not null) await LoadAnimation(g => g.OpenAnimation(name));
        View.Focus();
    }

    /// <summary>The file contains no skeleton, so it is taken from the character model in the game.</summary>
    private Task LoadAnimation(Func<GameArchive, AnimationFile> open) =>
        Run("busy.animation", () => LoadAnimationCore(open, null));

    private async Task LoadAnimationCore(Func<GameArchive, AnimationFile> open, string? clipName)
    {
        var game = await GameLibrary.GtaV();
        var current = _model?.Skeleton;
        var (file, ped) = await Task.Run(() => (open(game), current ?? game.PedSkeleton()));
        var (name, clip) = await Task.Run(() =>
        {
            if (clipName is not null)
            {
                var exact = file.Clips.FirstOrDefault(c => c.Equals(clipName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"No clip \"{clipName}\" in {file.Name}. Clips: {string.Join(", ", file.Clips.Take(30))}.");
                return (exact, file.Load(exact, ped));
            }
            // The first clip that moves bones (dictionaries are sometimes mixed with facial clips).
            foreach (var candidate in file.Clips)
            {
                var loaded = file.Load(candidate, ped);
                if (loaded.AnimatedBones.Any()) return (candidate, loaded);
            }
            throw new InvalidDataException(Loc.T("error.noBones"));
        });

        (_file, _ped) = (file, ped);
        _refreshing = true;
        Clips.ItemsSource = file.Clips;
        Clips.SelectedItem = name;
        Clips.IsVisible = true;
        _refreshing = false;
        Title = $"{AppInfo.Title} – {file.Name}";
        Display(clip);
    }

    private async void ShowClip(string name)
    {
        var (file, ped) = (_file!, _ped!);
        await Run("busy.animation", async () => Display(await Task.Run(() => file.Load(name, ped))));
    }

    private void Display(AnimationClip clip)
    {
        if (_timer.IsEnabled) TogglePlay();
        _state.Load(_ped!, clip, _model);
        // The character plays the animation as soon as it is loaded.
        if (_model is not null && clip.AnimatedBones.Any()) TogglePlay();
        BuildTree();
    }

    /// <summary>Runs a long operation with a progress bar; shows an error in a dialog.</summary>
    private async Task<bool> Run(string textKey, Func<Task> action)
    {
        _busy = true;
        BusyText.Text = Loc.T(textKey);
        Busy.IsVisible = true;
        try
        {
            await action();
            return true;
        }
        catch (Exception e)
        {
            Busy.IsVisible = false;
            await ShowMessage(Loc.T("error.title"), e.Message);
            return false;
        }
        finally
        {
            Busy.IsVisible = false;
            _busy = false;
        }
    }

    private void BuildTree()
    {
        Bones.Items.Clear();
        _items.Clear();
        var bones = _state.Skeleton?.Bones;
        NoSkeleton.IsVisible = bones is null;
        SkeletonProperties.IsVisible = bones is not null;
        if (bones is null) return;

        for (var i = 0; i < bones.Count; i++)
        {
            var item = new TreeViewItem { Header = bones[i].Name, Tag = i };
            _items[i] = item;
            if (bones[i].Parent < 0) Bones.Items.Add(item);
            else _items[bones[i].Parent].Items.Add(item);
        }
    }


    private void Refresh()
    {
        _refreshing = true;
        var bone = _state.SelectedBone;
        var selected = _state.Skeleton is not null && bone >= 0;
        BoneProperties.IsVisible = selected;
        NoSelection.IsVisible = !selected;
        if (selected)
        {
            var rotation = Angles.FromQuaternion(Rotation(bone, _state.Frame));
            BoneName.Text = _state.Skeleton!.Bones[bone].Name;
            RotationX.Value = (decimal)MathF.Round(rotation.X, 1);
            RotationY.Value = (decimal)MathF.Round(rotation.Y, 1);
            RotationZ.Value = (decimal)MathF.Round(rotation.Z, 1);
            var rest = _state.Skeleton.Bones[bone].Offset;
            var shift = (_state.Clip.Position(bone, _state.Frame) ?? rest) - rest;
            PositionX.Value = (decimal)MathF.Round(shift.X, 3);
            PositionY.Value = (decimal)MathF.Round(shift.Y, 3);
            PositionZ.Value = (decimal)MathF.Round(shift.Z, 3);
        }
        AddKey.IsEnabled = selected;
        RemoveKey.IsEnabled = selected && _state.Clip.HasKey(bone, _state.CurrentFrame);
        FrameText.Text = $"{_state.CurrentFrame} / {_state.Clip.FrameCount - 1}";
        _refreshing = false;
    }

    private Quaternion Rotation(int bone, float frame) =>
        _state.Clip.Rotation(bone, frame) ?? _state.Skeleton!.Bones[bone].Rotation;

    private void InsertKey()
    {
        var (bone, frame) = (_state.SelectedBone, _state.CurrentFrame);
        if (bone < 0) return;
        _state.BeginEdit();
        if (_state.Clip.Position(bone, frame) is { } position) _state.Clip.SetPosition(bone, frame, position);
        WriteKey(Angles.FromQuaternion(Rotation(bone, frame)));
    }

    private void WriteKey(Vector3 rotation)
    {
        var frame = _state.CurrentFrame;
        _state.BeginEdit();
        _state.Clip.SetRotation(_state.SelectedBone, frame, Angles.ToQuaternion(rotation));
        _state.CommitEdit();
        _state.Seek(frame);
    }

    private void DeleteKey()
    {
        if (_state.SelectedBone < 0) return;
        _state.BeginEdit();
        _state.Clip.RemoveKey(_state.SelectedBone, _state.CurrentFrame);
        _state.CommitEdit();
        _state.NotifyEdited();
    }

    /// <summary>Object mode only views the character; edit mode shows the rings that rotate bones.</summary>
    private void SetEditMode(bool edit)
    {
        (ObjectMode.IsChecked, EditMode.IsChecked) = (!edit, edit);
        if (edit && _timer.IsEnabled) TogglePlay();
        View.EditBones = edit;
        BoneTools.IsVisible = edit;
    }

    /// <summary>Menu gestures and tool tips show the keys the user has chosen.</summary>
    private void ApplyKeyLabels()
    {
        AddKey.InputGesture = new KeyGesture(KeyMap.Get("insertKey"));
        RemoveKey.InputGesture = new KeyGesture(KeyMap.Get("deleteKey"));
        ResetCamera.InputGesture = new KeyGesture(KeyMap.Get("resetCamera"));
        FullScreen.InputGesture = new KeyGesture(KeyMap.Get("fullScreen"));
        ToolTip.SetTip(RotateTool, $"{Loc.T("tool.rotate")} ({KeyMap.Get("rotate")})");
        ToolTip.SetTip(MoveTool, $"{Loc.T("tool.move")} ({KeyMap.Get("move")})");
    }

    private void SetBoneTool(bool move)
    {
        (RotateTool.IsChecked, MoveTool.IsChecked) = (!move, move);
        View.MoveBones = move;
    }

    /// <summary>The fields show the shift from the rest pose; the clip stores the whole position.</summary>
    private void WritePosition(Vector3 shift)
    {
        var (bone, frame) = (_state.SelectedBone, _state.CurrentFrame);
        _state.BeginEdit();
        _state.Clip.SetPosition(bone, frame, _state.Skeleton!.Bones[bone].Offset + shift);
        _state.CommitEdit();
        _state.Seek(frame);
    }

    private void TogglePlay()
    {
        if (_timer.IsEnabled)
        {
            _timer.Stop();
            _state.Seek(_state.CurrentFrame);
        }
        else
        {
            _clock.Restart();
            _timer.Start();
        }
        UpdatePlayButton();
    }

    private void UpdatePlayButton()
    {
        PlayIcon.Data = (Geometry)this.FindResource(_timer.IsEnabled ? "IconPause" : "IconPlay")!;
        ToolTip.SetTip(Play, Loc.T(_timer.IsEnabled ? "timeline.pause" : "timeline.play"));
        View.ShowFps = _timer.IsEnabled;
    }

    private void UpdatePanels()
    {
        PropertiesArea.IsVisible = RightSplitter.IsVisible = ShowProperties.IsChecked;
        TimelineArea.IsVisible = BottomSplitter.IsVisible = ShowTimeline.IsChecked;
        Areas.ColumnDefinitions[2].Width = new GridLength(ShowProperties.IsChecked ? 300 : 0);
        Root.RowDefinitions[2].Height = new GridLength(ShowTimeline.IsChecked ? 230 : 0);
    }

    private void ToggleFullScreen()
    {
        WindowState = WindowState == WindowState.FullScreen ? WindowState.Maximized : WindowState.FullScreen;
        TitleBar.IsVisible = WindowState != WindowState.FullScreen;
    }


    private Task ShowMessage(string title, string text, string? heading = null)
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(20), Spacing = 8 };
        if (heading is not null)
            panel.Children.Add(new TextBlock { Text = heading, FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
        return new Window
        {
            Title = title,
            Width = 420, SizeToContent = SizeToContent.Height, MinHeight = 140, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = panel,
        }.ShowDialog(this);
    }


    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        // Text fields and open menus handle their own keys.
        if (e.Source is TextBox or ComboBox or ComboBoxItem || MainMenu.IsOpen) return;
        if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.P)
        {
            _ = PickPedFromGame();
            e.Handled = true;
            return;
        }
        if (e.KeyModifiers == KeyModifiers.Control && e.Key is Key.O or Key.F)
        {
            _ = e.Key == Key.O ? OpenFromDisk() : SearchInGame();
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key is Key.Z or Key.Y)
        {
            // Ctrl+Z undoes; Ctrl+Y and Ctrl+Shift+Z redo.
            if (e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift)) _state.Redo();
            else _state.Undo();
            e.Handled = true;
            return;
        }

        switch (KeyMap.Find(e.Key))
        {
            case "play": TogglePlay(); break;
            case "previousFrame": _state.Seek(_state.CurrentFrame - 1); break;
            case "nextFrame": _state.Seek(_state.CurrentFrame + 1); break;
            case "resetCamera": View.ResetCamera(); break;
            case "insertKey": InsertKey(); break;
            case "deleteKey": DeleteKey(); break;
            case "move" when View.EditBones: SetBoneTool(true); break;
            case "rotate" when View.EditBones: SetBoneTool(false); break;
            case "fullScreen": ToggleFullScreen(); break;
            // Up/down only walk the bone tree; outside it they must not move focus to the menu.
            case null when e.Key is Key.Up or Key.Down && e.Source is not TreeViewItem: break;
            default: return;
        }
        e.Handled = true;
    }
}
