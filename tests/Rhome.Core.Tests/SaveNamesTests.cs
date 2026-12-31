using PKHeX.Core;

namespace Rhome.Core.Tests;

/// <summary>What a save's file name says about its game (issue #162).</summary>
public sealed class SaveNamesTests
{
    [Theory]
    [InlineData("Pokemon - Ruby Version (USA, Europe) (Rev 2).srm", GameVersion.R)]
    [InlineData("Pokemon - Sapphire Version (U) (V1.0) [!].srm", GameVersion.S)]
    [InlineData("mGBA/Pokemon - Emerald Version (USA, Europe).srm", GameVersion.E)]
    [InlineData("Pokemon - FireRed Version (USA, Europe) (Rev 1).srm", GameVersion.FR)]
    [InlineData("Pokemon - Leaf Green Version (U) (V1.0).srm", GameVersion.LG)]
    [InlineData("Pokemon - Diamond Version (USA) (Rev 5).sav", GameVersion.D)]
    [InlineData("Pokemon - Pearl Version (USA).sav", GameVersion.P)]
    [InlineData("Pokemon - Platinum Version (Europe).sav", GameVersion.Pt)]
    [InlineData("Pokemon - HeartGold Version (USA).sav", GameVersion.HG)]
    [InlineData("Pokemon - SoulSilver Version (USA, Australia).sav", GameVersion.SS)]
    [InlineData("Pokemon - Black Version (USA, Europe) (NDSi Enhanced).sav", GameVersion.B)]
    [InlineData("Pokemon - White Version (USA, Europe) (NDSi Enhanced).sav", GameVersion.W)]
    [InlineData("Pokemon - Black Version 2 (USA, Europe) (NDSi Enhanced).sav", GameVersion.B2)]
    [InlineData("Pokemon - White Version 2 (USA, Europe) (NDSi Enhanced).sav", GameVersion.W2)]
    // Other dump styles, and other languages
    [InlineData("1986 - Pokemon Emerald (U)(TrashMan).srm", GameVersion.E)]
    [InlineData("Pocket Monsters - Fire Red (Japan).srm", GameVersion.FR)]
    [InlineData("Pokémon Émeraude.srm", GameVersion.E)]
    [InlineData("Pokemon - Smaragd-Edition (Germany).srm", GameVersion.E)]
    [InlineData("Pokemon - Weisse Edition 2 (Germany).sav", GameVersion.W2)]
    [InlineData("Pokemon - Goldene Edition HeartGold (Germany).sav", GameVersion.HG)]
    [InlineData("Pokemon - Version Rouge Feu (France).srm", GameVersion.FR)]
    // Just the title, or a copy
    [InlineData("Emerald.srm", GameVersion.E)]
    [InlineData("white2.sav", GameVersion.W2)]
    [InlineData("Pokemon Emerald v1.0 - Copy.srm", GameVersion.E)]
    public void Official_names_say_the_game(string name, GameVersion game)
    {
        Assert.Equal(game, SaveNames.Hint(name)?.Game);
        Assert.Null(SaveNames.Conflict(name, game));
    }

    [Theory]
    [InlineData("Pokemon Unbound 2.1.0.srm")]
    [InlineData("Pokemon Emerald Kaizo.srm")] // an official title with more to it is another title
    [InlineData("Pokemon - FireRed Version (Hack).srm")]
    [InlineData("Pokemon Pinball - Ruby & Sapphire (USA).srm")]
    public void A_pokemon_title_that_isnt_an_official_one_looks_like_a_hack(string name)
    {
        var hint = SaveNames.Hint(name);

        Assert.NotNull(hint);
        Assert.Null(hint.Game);
        Assert.Equal("looks like a ROM hack; rhome doesn't work with hacks yet.", SaveNames.Conflict(name, GameVersion.FRLG));
    }

    [Theory]
    [InlineData("my run.srm")]
    [InlineData("emerald-before-kirlia.srm")]
    [InlineData("Zelda - The Minish Cap (USA).srm")]
    [InlineData("Pokemon.srm")]
    [InlineData("backup.bin")]
    [InlineData("20261108-173129-992-01.sav")]
    [InlineData("")]
    public void Any_other_name_gives_no_hint(string name)
    {
        Assert.Null(SaveNames.Hint(name));
        Assert.Null(SaveNames.Conflict(name, GameVersion.E));
    }

    [Fact]
    public void A_name_of_another_game_than_the_saves_is_a_conflict()
    {
        Assert.Equal("is named after Emerald, but holds a save of FireRed/LeafGreen, so it may be from a ROM hack; " +
                     "rhome doesn't work with hacks yet.", SaveNames.Conflict("Pokemon Emerald.srm", GameVersion.FRLG));
        Assert.NotNull(SaveNames.Conflict("Pokemon Black 2.sav", GameVersion.B));
    }

    [Theory]
    [InlineData("Ruby.srm", GameVersion.RS)]
    [InlineData("LeafGreen.srm", GameVersion.FRLG)]
    [InlineData("Pearl.sav", GameVersion.DP)]
    [InlineData("SoulSilver.sav", GameVersion.HGSS)]
    public void A_save_that_only_says_the_pair_agrees_with_either_name(string name, GameVersion pair) =>
        Assert.Null(SaveNames.Conflict(name, pair));
}
