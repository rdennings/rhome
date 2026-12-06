using PKHeX.Core;
using Rhome.Core;

namespace Rhome.App.Tests;

/// <summary>What the living dex screen says (issue #52): counts, a species, and where each copy is.</summary>
public sealed class DexTextTests
{
    static readonly DateTimeOffset Monday = new(2026, 11, 9, 18, 0, 0, TimeSpan.Zero);

    readonly Bank bank = new();
    readonly Guid whiteId;
    readonly Guid emeraldId;

    public DexTextTests()
    {
        whiteId = Know("white", "White (TEST)");
        emeraldId = Know("emerald", "Emerald (TEST)");
        bank.Boxes.Box(2)!.Name = "Starters";
    }

    Guid Know(string fixture, string name)
    {
        var save = SaveDetector.Detect(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", fixture + ".sav")))!.Save;
        var record = new BankSave(Guid.NewGuid(), SaveDetector.GameOf(save), new TrainerInfo(save.OT, save.TID16, save.SID16), name, null);
        bank.Saves.Add(record);
        return record.Id;
    }

    string Name(Guid id) => bank.Saves.Single(s => s.Id == id).DisplayName;

    BankPokemon Add(ushort species, BankSlot slot, string? nickname = null, CheckOut? away = null)
    {
        var pk = new PK5 { Species = species, CurrentLevel = 32, Gender = 0 };
        if (nickname is not null)
        {
            pk.IsNicknamed = true;
            pk.Nickname = nickname;
        }
        pk.RefreshChecksum();
        var record = BankPokemon.From(pk, slot, whiteId, Monday);
        record.CheckedOut = away;
        bank.Pokemon.Add(record);
        return record;
    }

    [Fact]
    public void Numbers_and_counts()
    {
        Add(25, new BankSlot(1, 1));
        Add(152, new BankSlot(1, 2));
        var dex = LivingDex.Of(bank);

        Assert.Equal("#001", DexText.Number(1));
        Assert.Equal("#025", DexText.Number(25));
        Assert.Equal("#649", DexText.Number(649));
        Assert.Equal("2 / 649", DexText.Count(dex));
        Assert.Equal("Gen 1", DexText.Generation(LivingDex.Generations[0]));
        Assert.Equal("1 / 151", DexText.Count(dex, LivingDex.Generations[0]));
        Assert.Equal("#025 Pikachu", DexText.Title(dex[25]));
    }

    [Fact]
    public void Each_copy_says_where_it_is_in_the_bank_or_which_game_it_is_out_in()
    {
        var home = Add(25, new BankSlot(2, 3), nickname: "Sparky");
        var away = Add(25, new BankSlot(1, 7), away: new CheckOut(emeraldId, new SaveSlot(3, 7)));
        var entry = LivingDex.Of(bank)[25];

        var copies = DexText.Copies(bank, entry, Name);

        Assert.Equal(
            [
                new DexCopy(home.Id, "Sparky · Lv32 ♂", "Starters slot 3", IsAway: false),
                new DexCopy(away.Id, "Pikachu · Lv32 ♂", "Out in Emerald (TEST), box 3 slot 7", IsAway: true),
            ],
            copies);
        Assert.Equal("2 copies, 1 of them out in a game.", DexText.Summary(entry));
    }

    [Fact]
    public void The_summary_says_how_many_copies_and_how_many_are_away()
    {
        Add(1, new BankSlot(1, 1));
        Add(4, new BankSlot(1, 2), away: new CheckOut(emeraldId, new SaveSlot(null, 1)));
        Add(7, new BankSlot(1, 3));
        Add(7, new BankSlot(1, 4));
        Add(152, new BankSlot(1, 5), away: new CheckOut(emeraldId, new SaveSlot(1, 1)));
        Add(152, new BankSlot(1, 6), away: new CheckOut(emeraldId, new SaveSlot(1, 2)));
        var dex = LivingDex.Of(bank);

        Assert.Equal("None in your bank yet.", DexText.Summary(dex[2]));
        Assert.Equal("1 copy, in the bank.", DexText.Summary(dex[1]));
        Assert.Equal("1 copy, out in a game. It still counts.", DexText.Summary(dex[4]));
        Assert.Equal("2 copies, all in the bank.", DexText.Summary(dex[7]));
        Assert.Equal("2 copies, all out in games. They still count.", DexText.Summary(dex[152]));
        Assert.Equal("Out in Emerald (TEST), party slot 1", DexText.Copies(bank, dex[4], Name)[0].Where);
    }
}
