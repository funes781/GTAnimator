using System.Text.Json;
using GTAnimator.Core;
using GTAnimator.Formats;

namespace GTAnimator.Automation;

/// <summary>A world without a window: it reads the game files itself. Used when the app is not running.</summary>
public sealed class HeadlessWorld : IWorld
{
    private Task<GameArchive>? _game;
    private AnimationFile? _file;
    private PedModel? _model;

    public string Mode => "headless";
    public Skeleton? Skeleton { get; private set; }
    public AnimationClip Clip { get; private set; } = new("", frameCount: 250, framesPerSecond: 30);
    public string? PedName => _model?.Name;
    public PedModel? Model => _model;
    public string? Source { get; private set; }
    public int CurrentFrame { get; private set; }
    public int SelectedBone { get; private set; } = -1;
    public IReadOnlyList<string> Clips => _file?.Clips ?? [];

    /// <summary>Starts reading the game index in the background so the first search is fast.</summary>
    public void Preload()
    {
        if (GamePath() is not null) _ = Game();
    }

    /// <summary>GTANIMATOR_GTAV overrides the game folder; otherwise the one saved by the app is used.</summary>
    public static string? GamePath()
    {
        var folder = Environment.GetEnvironmentVariable("GTANIMATOR_GTAV");
        if (string.IsNullOrWhiteSpace(folder))
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "GTAnimator", "settings.json");
            try
            {
                if (File.Exists(file))
                    folder = JsonDocument.Parse(File.ReadAllText(file)).RootElement
                        .TryGetProperty("GtaVPath", out var path) ? path.GetString() : null;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                folder = null;
            }
        }
        return Core.Game.GtaV.IsInstalledIn(folder) ? folder : null;
    }

    private Task<GameArchive> Game()
    {
        if (_game is null || _game.IsFaulted)
        {
            var folder = GamePath() ?? throw new InvalidOperationException(
                "GTA V was not found. Run GTAnimator once and set the game folder, or set the GTANIMATOR_GTAV environment variable.");
            _game = Task.Run(() => GameArchive.Scan(folder));
        }
        return _game;
    }

    public async Task<IReadOnlyList<string>> PedNames() => (await Game()).PedNames;

    public async Task<IReadOnlyList<string>> AnimationNames() => (await Game()).AnimationNames;

    public async Task LoadPed(string name)
    {
        var game = await Game();
        var exact = game.PedNames.FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"No ped \"{name}\". Use list_peds to search.");
        var model = await Task.Run(() => game.LoadPed(exact));
        if (Skeleton is { } old) Clip = Clip.Remap(old, model.Skeleton);
        _model = model;
        Skeleton = model.Skeleton;
    }

    public PropModel? Prop { get; private set; }
    public PropAttachment? Attachment { get; private set; }

    public async Task<IReadOnlyList<string>> PropNames() => (await Game()).PropNames;

    public async Task LoadProp(string nameOrPath)
    {
        if (File.Exists(nameOrPath)) Prop = await Task.Run(() => PropSource.FromFile(nameOrPath));
        else
        {
            var game = await Game();
            var exact = game.PropNames.FirstOrDefault(n => n.Equals(nameOrPath, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"No prop or file \"{nameOrPath}\". Use list_props to search.");
            Prop = await Task.Run(() => game.LoadProp(exact));
        }
        Attachment = null;
    }

    public void AttachProp(PropAttachment attachment) => Attachment = attachment;

    public void RemoveProp() => (Prop, Attachment) = (null, null);

    public async Task LoadAnimation(string dictionaryOrPath, string? clip)
    {
        AnimationFile file;
        string source;
        Skeleton skeleton;
        if (File.Exists(dictionaryOrPath))
        {
            file = AnimationFile.Open(dictionaryOrPath);
            source = Path.GetFileName(dictionaryOrPath);
            skeleton = Skeleton ?? (await Game()).PedSkeleton();
        }
        else
        {
            var game = await Game();
            var exact = game.AnimationNames.FirstOrDefault(n => n.Equals(dictionaryOrPath, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"No animation dictionary or file \"{dictionaryOrPath}\". Use list_animations to search.");
            file = await Task.Run(() => game.OpenAnimation(exact));
            source = exact;
            skeleton = Skeleton ?? game.PedSkeleton();
        }

        var (name, loaded) = await Task.Run(() => Pick(file, clip, skeleton));
        _file = file;
        Skeleton = skeleton;
        Clip = loaded;
        Source = source;
        CurrentFrame = 0;
        SelectedBone = -1;
    }

    /// <summary>The requested clip, or the first one that moves bones (dictionaries are sometimes mixed with facial clips).</summary>
    private static (string Name, AnimationClip Clip) Pick(AnimationFile file, string? requested, Skeleton skeleton)
    {
        if (requested is not null)
        {
            var name = file.Clips.FirstOrDefault(c => c.Equals(requested, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"No clip \"{requested}\" in {file.Name}. Clips: {string.Join(", ", file.Clips.Take(30))}.");
            return (name, file.Load(name, skeleton));
        }
        foreach (var candidate in file.Clips)
        {
            var loaded = file.Load(candidate, skeleton);
            if (loaded.AnimatedBones.Any()) return (candidate, loaded);
        }
        throw new InvalidDataException("No clip in this file moves any bone.");
    }

    public async Task NewAnimation(string name, int frames, int framesPerSecond)
    {
        Skeleton ??= (await Game()).PedSkeleton();
        Clip = new AnimationClip(name, frames, framesPerSecond);
        _file = null;
        Source = null;
        CurrentFrame = 0;
        SelectedBone = -1;
    }

    public void ReplaceClip(AnimationClip clip) => Clip = clip;

    public void NotifyEdited()
    {
    }

    public void Seek(int frame) => CurrentFrame = frame;

    public void Select(int bone) => SelectedBone = bone;
}
