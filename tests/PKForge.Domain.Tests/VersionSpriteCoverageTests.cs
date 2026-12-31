using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>
/// The coverage table that decides which game's tiles the Bank's Sprites tab offers: every game
/// must say what it holds, or it ends up offering Pokémon it never drew (which can only come back
/// missing), and a game's pack must fetch exactly the files its tiles ask for.
/// </summary>
public sealed class VersionSpriteCoverageTests
{
    [Fact]
    public void Every_game_says_what_it_holds()
    {
        foreach (var game in VersionSprites.Games)
        {
            Assert.True(VersionSpriteCoverage.Ranges.TryGetValue(game.Key, out var coverage), game.Key);
            Assert.NotEmpty(coverage.Front);
        }
    }

    [Theory]
    [InlineData("rb", 151)]
    [InlineData("yellow", 151)]
    [InlineData("gold", 251)]
    [InlineData("silver", 251)]
    [InlineData("crystal", 251)]
    [InlineData("rs", 386)]
    [InlineData("emerald", 386)]
    [InlineData("frlg", 386)]
    [InlineData("dp", 493)]
    [InlineData("pt", 493)]
    [InlineData("hgss", 493)]
    [InlineData("bw", 649)]
    public void The_older_games_hold_only_their_own_species(string key, int lastHeld)
    {
        var game = VersionSprites.ByKey(key)!;
        Assert.True(VersionSprites.HoldsSprite(game, lastHeld), $"{key} holds {lastHeld}");
        Assert.False(VersionSprites.HoldsSprite(game, lastHeld + 1), $"{key} does not hold {lastHeld + 1}");
    }

    [Fact]
    public void A_mega_is_not_offered_for_the_games_before_its_time()
    {
        var mega = new SpriteLook(15, 1, false, new SpriteTraits()); // Mega Beedrill, PokeAPI's 10090
        var keys = VersionSprites.For(mega).Select(game => game.Key).ToList();
        Assert.DoesNotContain("rb", keys);
        Assert.DoesNotContain("yellow", keys);
        Assert.DoesNotContain("gold", keys);
        Assert.DoesNotContain("silver", keys);
        Assert.DoesNotContain("crystal", keys);
        Assert.DoesNotContain("rs", keys);
        Assert.DoesNotContain("emerald", keys);
        Assert.DoesNotContain("frlg", keys);
        Assert.DoesNotContain("dp", keys);
        Assert.DoesNotContain("pt", keys);
        Assert.DoesNotContain("hgss", keys);
        Assert.Contains("bw", keys);
        Assert.Contains("oras", keys);
        Assert.Contains("usum", keys);
    }

    [Theory]
    [InlineData("rb", "generation-i/red-blue/transparent/25.png", "rb-25.png")]
    [InlineData("yellow", "generation-i/yellow/transparent/25.png", "yellow-25.png")]
    [InlineData("gold", "generation-ii/gold/transparent/shiny/25.png", "gold-25-s.png")]
    [InlineData("rs", "generation-iii/ruby-sapphire/25.png", "rs-25.png")]
    [InlineData("usum", "generation-vii/ultra-sun-ultra-moon/25.gif", "usum-25.gif")]
    [InlineData("swsh", "generation-viii/sword-shield/25.webp", "swsh-25.webp")]
    public void A_pack_fetches_exactly_the_file_its_tile_reads(string key, string path, string cacheName)
    {
        var game = VersionSprites.ByKey(key)!;
        var shiny = cacheName.Contains("-s");
        var look = new SpriteLook(25, 0, shiny, new SpriteTraits());
        var read = VersionSprites.File(game, look);
        Assert.Equal((path, cacheName), read);
        Assert.Contains(read, VersionSprites.Files(game));
    }

    [Fact]
    public void A_pack_holds_a_front_shiny_and_female_file_for_every_id_it_covers()
    {
        Assert.Equal(151, VersionSprites.Files(VersionSprites.ByKey("rb")!).Count());
        Assert.Equal(502, VersionSprites.Files(VersionSprites.ByKey("gold")!).Count()); // no female art in Gen 2
        Assert.Equal(1095, VersionSprites.Files(VersionSprites.ByKey("dp")!).Count()); // 501 front, 501 shiny, 93 female
        Assert.Equal(2031, VersionSprites.Files(VersionSprites.ByKey("bw")!).Count()); // 965 front, 965 shiny, 101 female with a front
    }

    [Fact]
    public void No_pack_file_collides_with_another_game()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var game in VersionSprites.Games)
            foreach (var file in VersionSprites.Files(game))
            {
                Assert.DoesNotContain(file.CacheName, names);
                names.Add(file.CacheName);
            }
    }
}
