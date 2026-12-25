using System.Text.Json.Nodes;
using Avalonia.Threading;
using GTAnimator.Automation;
using GTAnimator.Core;
using GTAnimator.Formats;

namespace GTAnimator.App;

/// <summary>The side of the window that AI agents use (through the MCP server): same tools, live on screen.</summary>
public partial class MainWindow
{
    private ControlServer? _control;
    private ToolSet? _tools;

    private void StartControl()
    {
        _tools = new ToolSet(new AppWorld(this));
        _control = new ControlServer(Execute);
        _control.Start();
        Closed += (_, _) => _control.Dispose();
    }

    private Task<JsonNode> Execute(string name, JsonObject? arguments) => Dispatcher.UIThread.InvokeAsync(async () =>
    {
        // Playback moves the playhead; tools that default to "the current frame" need it to stand still.
        if (_timer.IsEnabled) TogglePlay();
        // Edits made by an agent can be undone with Ctrl+Z too.
        _state.BeginEdit();
        try
        {
            var result = await _tools!.Call(name, arguments);
            // Ctrl+S has to write to the project the agent is working with, not to an older one.
            if (name is "save_project" or "load_project" && arguments?["path"]?.GetValue<string>() is { } path)
                UseProjectPath(Path.GetFullPath(path));
            return result;
        }
        finally
        {
            _state.CommitEdit();
        }
    });

    /// <summary>A long operation started by a tool: same progress bar, but errors go back to the caller.</summary>
    private async Task Automate(string textKey, Func<Task> action)
    {
        if (_busy) throw new InvalidOperationException("GTAnimator is busy loading something. Try again in a moment.");
        _busy = true;
        BusyText.Text = Loc.T(textKey);
        Busy.IsVisible = true;
        try
        {
            await action();
        }
        finally
        {
            Busy.IsVisible = false;
            _busy = false;
        }
    }

    private Task AutoLoadPed(string name) => Automate("busy.ped", async () =>
    {
        var game = await GameLibrary.GtaV();
        var exact = game.PedNames.FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"No ped \"{name}\". Use list_peds to search.");
        UsePed(await Task.Run(() => game.LoadPed(exact)));
    });

    private Task AutoLoadProp(string nameOrPath) => Automate("busy.prop", async () =>
    {
        if (File.Exists(nameOrPath))
        {
            UseProp(await Task.Run(() => PropSource.FromFile(nameOrPath)));
            return;
        }
        var game = await GameLibrary.GtaV();
        var exact = game.PropNames.FirstOrDefault(n => n.Equals(nameOrPath, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"No prop or file \"{nameOrPath}\". Use list_props to search.");
        UseProp(await Task.Run(() => game.LoadProp(exact)));
    });

    private Task AutoLoadAnimation(string dictionaryOrPath, string? clip) => Automate("busy.animation", async () =>
    {
        if (File.Exists(dictionaryOrPath))
        {
            await LoadAnimationCore(_ => AnimationFile.Open(dictionaryOrPath), clip);
            return;
        }
        var game = await GameLibrary.GtaV();
        var exact = game.AnimationNames.FirstOrDefault(n => n.Equals(dictionaryOrPath, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"No animation dictionary or file \"{dictionaryOrPath}\". Use list_animations to search.");
        await LoadAnimationCore(g => g.OpenAnimation(exact), clip);
    });

    private Task AutoNewAnimation(string name, int frames, int framesPerSecond) => Automate("busy.animation", async () =>
    {
        _ped ??= _state.Skeleton ?? (await GameLibrary.GtaV()).PedSkeleton();
        ForgetAnimationFile();
        DropDocumentProp();
        _projectPath = null;
        Title = AppInfo.Title;
        Display(new AnimationClip(name, frames, framesPerSecond));
    });

    /// <summary>The window as the tools see it.</summary>
    private sealed class AppWorld(MainWindow window) : IWorld
    {
        public string Mode => "live";
        public Skeleton? Skeleton => window._state.Skeleton;
        public AnimationClip Clip => window._state.Clip;
        public string? PedName => window._model?.Name;
        public PedModel? Model => window._model;
        public string? Source => window._file?.Name;
        public int CurrentFrame => window._state.CurrentFrame;
        public int SelectedBone => window._state.SelectedBone;
        public IReadOnlyList<string> Clips => window._file?.Clips ?? [];

        public async Task<IReadOnlyList<string>> PedNames() => (await GameLibrary.GtaV()).PedNames;

        public async Task<IReadOnlyList<string>> AnimationNames() => (await GameLibrary.GtaV()).AnimationNames;

        public Task LoadPed(string name) => window.AutoLoadPed(name);

        public PropModel? Prop => window.View.Prop;

        public PropAttachment? Attachment => window.View.Attachment;

        public async Task<IReadOnlyList<string>> PropNames() => (await GameLibrary.GtaV()).PropNames;

        public Task LoadProp(string nameOrPath) => window.AutoLoadProp(nameOrPath);

        public void AttachProp(PropAttachment attachment)
        {
            window.View.Attachment = attachment;
            window.RefreshProp();
        }

        public void RemoveProp() => window.UseProp(null);

        public Task LoadAnimation(string dictionaryOrPath, string? clip) => window.AutoLoadAnimation(dictionaryOrPath, clip);

        public Task NewAnimation(string name, int frames, int framesPerSecond) =>
            window.AutoNewAnimation(name, frames, framesPerSecond);

        public void ReplaceClip(AnimationClip clip) => window._state.ReplaceClip(clip);

        public void NotifyEdited() => window._state.NotifyEdited();

        public void Seek(int frame) => window._state.Seek(frame);

        public void Select(int bone) => window._state.Select(bone);
    }
}
