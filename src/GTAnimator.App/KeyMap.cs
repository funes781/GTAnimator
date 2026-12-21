using Avalonia.Input;

namespace GTAnimator.App;

/// <summary>The keyboard shortcuts the user can change. Saved in the settings only where they differ from the default.</summary>
internal static class KeyMap
{
    /// <summary>Action ids with their default keys; the text of an action is "keys.{id}" in the locale files.</summary>
    public static readonly IReadOnlyList<(string Id, Key Default)> Actions =
    [
        ("move", Key.W), ("rotate", Key.E), ("play", Key.Space), ("previousFrame", Key.Left), ("nextFrame", Key.Right),
        ("insertKey", Key.K), ("deleteKey", Key.Delete), ("resetCamera", Key.Home), ("fullScreen", Key.F11),
    ];

    public static Key Get(string id) =>
        Settings.Current.Keys?.GetValueOrDefault(id) is { } saved && Enum.TryParse<Key>(saved, out var key)
            ? key
            : Actions.First(a => a.Id == id).Default;

    /// <summary>The action bound to a key, or null.</summary>
    public static string? Find(Key key) => Actions.Select(a => a.Id).FirstOrDefault(id => Get(id) == key);

    /// <summary>Binds a key; an action that had it gets the old key of this one, so no key does two things.</summary>
    public static void Set(string id, Key key)
    {
        var old = Get(id);
        var other = Find(key);
        var keys = Settings.Current.Keys ??= new();
        if (other is not null && other != id) keys[other] = old.ToString();
        keys[id] = key.ToString();
        Settings.Current.Save();
    }

    public static void Reset()
    {
        Settings.Current.Keys = null;
        Settings.Current.Save();
    }
}
