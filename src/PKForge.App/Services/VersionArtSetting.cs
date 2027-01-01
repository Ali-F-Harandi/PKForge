using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>
/// What a Pokémon wears when no game's art was picked for it (a Bank Pokémon's Sprites tab, or any
/// of a save's own): the art of the game it came from, or the modern art everywhere. A pick decides
/// over either; a Bank Pokémon can always go back to this with the Sprites tab's Default.
/// Games can also be excluded on the packs screen: their Pokémon keep the modern art, and none of
/// their pictures is fetched, whatever the setting says.
/// </summary>
public static class VersionArtSetting
{
    private const string Key = "version_art";
    private const string ExcludedKey = "version_art_excluded";

    // Read once and kept: the save's box asks for it at every picture, and the platform's store
    // is a call away each time. The settings page writes through the setters below.
    private static bool? _ownGame;
    private static HashSet<string>? _excluded;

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

    /// <summary>The games excluded on the packs screen, by key: their own art is never worn and
    /// none of their pictures is fetched — their Pokémon keep the modern art.</summary>
    public static IReadOnlyCollection<string> Excluded => _excluded ??= Read();

    private static HashSet<string> Read() => new((Preferences.Default.Get(ExcludedKey, "") ?? "")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.Ordinal);

    /// <summary>Whether this game's art is excluded: its Pokémon wear the modern art, come what may.</summary>
    public static bool IsExcluded(VersionSprites.Game game) => Excluded.Contains(game.Key);

    /// <summary>Excludes a game's art, or wears it again; kept for the next run at once.</summary>
    public static void SetExcluded(VersionSprites.Game game, bool excluded)
    {
        var set = new HashSet<string>(Excluded, StringComparer.Ordinal);
        if (excluded) set.Add(game.Key);
        else set.Remove(game.Key);
        _excluded = set;
        Preferences.Default.Set(ExcludedKey, string.Join(',', set));
    }

    /// <summary>
    /// The game whose art a Pokémon of <paramref name="game"/> (a save's own game, by its art
    /// label) wears when each wears its own: null for the modern art, when no game is known, or
    /// when that game's art was excluded on the packs screen.
    /// </summary>
    /// <param name="generation">The save's generation, so a ROM hack named after an older game is
    /// not dressed as that game.</param>
    public static VersionSprites.Game? Of(string? game, int generation)
    {
        if (!OwnGame) return null;
        var own = VersionSprites.Own(game, generation);
        return own is not null && IsExcluded(own) ? null : own;
    }
}
