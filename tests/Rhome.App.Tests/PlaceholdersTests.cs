using PKHeX.Core;
using Rhome.Core;

namespace Rhome.App.Tests;

/// <summary>Checked-out placeholders and uncertain returns (issue #51), on the test saves in memory.</summary>
public sealed class PlaceholdersTests
{
    static readonly DateTimeOffset Monday = new(2026, 12, 7, 18, 0, 0, TimeSpan.Zero);

    readonly Bank bank = new();
    readonly SaveFile platinum = Load("platinum-us");
    readonly SaveFile emerald = Load("emerald");
    readonly Guid platinumId;
    readonly Guid emeraldId;

    public PlaceholdersTests()
    {
        platinumId = Know(platinum, "Platinum (TEST)");
        emeraldId = Know(emerald, "Emerald (TEST)");
        // The fixture's box 1 slot 1 already holds this same Kirlia, moved by a prototype: a copy with the same IDs, which
        // would keep any placeholder of it from being stale (see A_pokemon_moved_in_its_game_isnt_stale…).
        emerald.SetBoxSlotAtIndex(emerald.BlankPKM, 0, EntityImportSettings.None);
    }

    static SaveFile Load(string name) =>
        SaveDetector.Detect(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", name + ".sav")))!.Save;

    Guid Know(SaveFile save, string name)
    {
        var record = new BankSave(Guid.NewGuid(), SaveDetector.GameOf(save), new TrainerInfo(save.OT, save.TID16, save.SID16), name, null);
        bank.Saves.Add(record);
        return record.Id;
    }

    /// <summary>Kirlia, first in Platinum's party, into the bank and out to Emerald.</summary>
    BankPokemon OutInEmerald(out SaveSlot slot)
    {
        var imported = Transfers.Import(bank, platinum, platinumId, new SaveSlot(null, 1), Monday);
        Assert.True(imported.Succeeded, imported.Refusal);
        var withdrawn = Transfers.Withdraw(bank, imported.Pokemon.Id, emerald, emeraldId, Monday.AddHours(1));
        Assert.True(withdrawn.Succeeded, withdrawn.Refusal);
        slot = withdrawn.SaveSlot.Value;
        return withdrawn.Pokemon;
    }

    static int Index(SaveFile save, SaveSlot slot) => (slot.Box!.Value - 1) * save.BoxSlotCount + slot.Slot - 1;

    [Fact]
    public void A_placeholder_says_which_game_and_trainer_it_is_out_with()
    {
        var kirlia = OutInEmerald(out _);

        Assert.Equal($"Currently in Emerald — {emerald.OT}", Placeholders.Where(bank, kirlia));
        Assert.Equal("Emerald", Placeholders.Game(bank, kirlia));
        Assert.Equal(Placeholders.Where(bank, kirlia), PokemonDetails.ForBank(bank, kirlia, _ => "x").Away);

        var inBank = Transfers.Import(bank, platinum, platinumId, new SaveSlot(1, 1), Monday).Pokemon!;
        Assert.Null(Placeholders.Where(bank, inBank));
        Assert.Null(Placeholders.Game(bank, inBank));
        Assert.Null(PokemonDetails.ForBank(bank, inBank, _ => "x").Away);
    }

    [Fact]
    public void A_pokemon_still_in_its_slot_is_simply_out()
    {
        var kirlia = OutInEmerald(out var slot);

        var status = Placeholders.InSave(bank, kirlia, emeraldId, emerald);

        Assert.Equal(PlaceholderState.Out, status?.State);
        Assert.False(status!.IsStale);
        Assert.Null(Placeholders.InSave(bank, kirlia, platinumId, platinum)); // not out in Platinum
    }

    [Fact]
    public void A_pokemon_moved_in_its_game_isnt_stale_and_says_where_it_is_now()
    {
        var kirlia = OutInEmerald(out var slot);
        var pk = emerald.GetBoxSlotAtIndex(Index(emerald, slot));
        emerald.SetBoxSlotAtIndex(emerald.BlankPKM, Index(emerald, slot), EntityImportSettings.None);
        var moved = new SaveSlot(3, 7);
        pk.RefreshChecksum();
        emerald.SetBoxSlotAtIndex(pk, Index(emerald, moved), EntityImportSettings.None);

        var status = Placeholders.InSave(bank, kirlia, emeraldId, emerald)!;

        Assert.Equal(PlaceholderState.Moved, status.State);
        Assert.Equal(moved, status.Now);
        Assert.False(status.IsStale);
        Assert.StartsWith($"It's no longer in {slot}, where it went, but Emerald — {emerald.OT}'s box 3 slot 7 holds a Pokémon " +
                          "with its personality value and trainer IDs", status.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pokemon_gone_from_its_save_leaves_a_stale_placeholder()
    {
        var kirlia = OutInEmerald(out var slot);
        emerald.SetBoxSlotAtIndex(emerald.BlankPKM, Index(emerald, slot), EntityImportSettings.None);

        var status = Placeholders.InSave(bank, kirlia, emeraldId, emerald)!;

        Assert.Equal(PlaceholderState.LeftSave, status.State);
        Assert.True(status.IsStale);
        Assert.Equal($"It's no longer in Emerald — {emerald.OT}: not in {slot}, where it went, and nowhere else in that save either. " +
                     "Its placeholder can be cleared.", status.Text);
    }

    [Fact]
    public void Another_pokemon_in_its_slot_doesnt_count_as_it()
    {
        var kirlia = OutInEmerald(out var slot);
        var other = emerald.GetPartySlotAtIndex(0);
        other.RefreshChecksum();
        emerald.SetBoxSlotAtIndex(other, Index(emerald, slot), EntityImportSettings.None);

        Assert.Equal(PlaceholderState.LeftSave, Placeholders.InSave(bank, kirlia, emeraldId, emerald)?.State);
    }

    [Fact]
    public void A_placeholder_whose_save_left_My_saves_is_stale_but_only_when_the_list_is_known()
    {
        var kirlia = OutInEmerald(out _);

        var gone = Placeholders.InMySaves(bank, kirlia, [], known: true)!;
        Assert.Equal(PlaceholderState.SaveGone, gone.State);
        Assert.True(gone.IsStale);
        Assert.StartsWith($"Emerald — {emerald.OT} isn't in My saves any more", gone.Text, StringComparison.Ordinal);

        Assert.Null(Placeholders.InMySaves(bank, kirlia, [], known: false)); // never scanned, or saves.json unreadable
    }

    [Fact]
    public void Clearing_asks_first_and_says_what_goes_with_it()
    {
        var kirlia = OutInEmerald(out _);

        Assert.Equal("Clear Kirlia's placeholder? The bank forgets it: Box 1 slot 1 is free again, and everything the bank " +
                     "holds for it (its Gen 3 and Gen 4 data) goes with it. If it turns up again, it comes into the bank as a new " +
                     "Pokémon. Nothing changes until you save, and the Save backs up the bank first, so it can still be recovered " +
                     "from that backup (backups/bank).", Placeholders.ClearQuestion(bank, kirlia));
    }

    [Fact]
    public void An_uncertain_return_offers_only_the_placeholders_and_mentions_the_rest()
    {
        var kirlia = OutInEmerald(out var slot);
        // The Kirlia rhome wrote into Emerald turns up in a save it wasn't sent to: only a candidate.
        var written = emerald.GetBoxSlotAtIndex(Index(emerald, slot));
        var match = Identity.Find(bank, written, platinumId);
        Assert.Null(match.Match);

        var question = ReturnQuestion.For(bank, match.Candidates);

        var choice = Assert.Single(question.Choices);
        Assert.Equal(kirlia.Id, choice.Id);
        Assert.Equal($"Kirlia · Lv{kirlia.Summary.Level}, currently in Emerald — {emerald.OT} ({slot}). Its place: Box 1 slot 1", choice.Label);
        Assert.StartsWith("This might be a Pokémon coming back to the bank.", question.Question, StringComparison.Ordinal);
        Assert.Null(question.InBank);
    }

    [Fact]
    public void A_copy_of_a_pokemon_in_the_bank_can_only_be_kept_as_a_new_one()
    {
        var gastly = Transfers.Import(bank, platinum, platinumId, new SaveSlot(1, 3), Monday).Pokemon!;
        var copy = gastly.Newest.ToPkm();

        var question = ReturnQuestion.For(bank, Identity.Find(bank, copy, platinumId).Candidates);

        Assert.Empty(question.Choices);
        Assert.Equal("This one has the same personality value and trainer IDs as a Pokémon already in the bank. " +
                     "Bring it in as a new Pokémon?", question.Question);
        Assert.Equal($"Gastly · Lv{gastly.Summary.Level} in Box 1 slot 1 has the same personality value and trainer IDs, " +
                     "but it's in the bank, so this one can't be it coming back.", question.InBank);
    }
}
