using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>
/// What a Pokémon wears when no game's art was picked for it (a Bank Pokémon's Sprites tab, or any
/// of a save's own): the art of the game it came from, or the modern art everywhere. A pick decides
/// over either; a Bank Pokémon can always go back to this with the Sprites tab's Default.
/// </summary>
public static class VersionArtSetting
{
    private const string Key = "version_art";

    // Read once and kept: the save's box asks for it at every picture, and the platform's store
    // is a call away each time. The settings page writes through the setter below.
    private static bool? _ownGame;

    /// <summary>True when a Pokémon nobody picked for wears its own game's art (the usual way);
    /// false: the modern art, as the rest of the app draws it.</summary>
    public static bool OwnGame
    {
        get => _ownGame ??= Preferences.Default.Get(Key, true);
        set
        {
            Preferences.Default.Set(Key, value);
            _ownGame = value;
        }
    }

    /// <summary>
    /// The game whose art a Pokémon of <paramref name="game"/> (a save's own game, by its art
    /// label) wears when each wears its own: null for the modern art, or when no game is known.
    /// </summary>
    /// <param name="generation">The save's generation, so a ROM hack named after an older game is
    /// not dressed as that game.</param>
    public static VersionSprites.Game? Of(string? game, int generation) =>
        OwnGame ? VersionSprites.Own(game, generation) : null;
}
