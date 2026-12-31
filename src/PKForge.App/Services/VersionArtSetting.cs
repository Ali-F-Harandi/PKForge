namespace PKForge.App.Services;

/// <summary>
/// What a Bank Pokémon wears when no game's art was picked for it in its Sprites tab: the art of
/// the game it came from, or the modern art everywhere. A pick decides over either; a Pokémon
/// can always go back to this with the Sprites tab's Default.
/// </summary>
public static class VersionArtSetting
{
    private const string Key = "version_art";

    /// <summary>True when a Pokémon nobody picked for wears its own game's art (the usual way);
    /// false: the modern art, as the rest of the app draws it.</summary>
    public static bool OwnGame
    {
        get => Preferences.Default.Get(Key, true);
        set => Preferences.Default.Set(Key, value);
    }
}
