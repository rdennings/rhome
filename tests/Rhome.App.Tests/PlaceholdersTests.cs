using PKHeX.Core;
using Rhome.Core;

namespace Rhome.App.Tests;

/// <summary>Checked-out placeholders and uncertain returns (issues #51, #152), on the test saves in memory.</summary>
public sealed class PlaceholdersTests
{
    static readonly DateTimeOffset Monday = new(2026, 12, 7, 18, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Where the <c>emerald</c> fixture holds an older copy of Platinum's Kirlia, moved by a prototype: the same
    /// personality value and trainer IDs, so a save with two Pokémon of one identity.
    /// </summary>
    static readonly SaveSlot OlderCopy = new(1, 1);

    readonly Bank bank = new();
    readonly SaveFile platinum = Load("platinum-us");
    readonly SaveFile emerald = Load("emerald");
    readonly Guid platinumId;
    readonly Guid emeraldId;

    public PlaceholdersTests()
    {
        platinumId = Know(platinum, "Platinum (TEST)");
        emeraldId = Know(emerald, "Emerald (TEST)");
    }

    static SaveFile Load(string name) =>
        SaveDetector.Detect(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", name + ".sav")))!.Save;

    Guid Know(SaveFile save, string name)
    {
        var record = new BankSave(Guid.NewGuid(), SaveDetector.GameOf(save), new TrainerInfo(save.OT, save.TID16, save.SID16), name, null);
        bank.Saves.Add(record);
        return record.Id;
    }

    /// <summary>A Platinum Pokémon into the bank and out to Emerald's first free slot, box 1 slot 2.</summary>
    BankPokemon OutInEmerald(SaveSlot from, out SaveSlot slot)
    {
        var imported = Transfers.Import(bank, platinum, platinumId, from, Monday);
        Assert.True(imported.Succeeded, imported.Refusal);
        var withdrawn = Transfers.Withdraw(bank, imported.Pokemon.Id, emerald, emeraldId, Monday.AddHours(1));
        Assert.True(withdrawn.Succeeded, withdrawn.Refusal);
        slot = withdrawn.SaveSlot.Value;
        Assert.Equal(new SaveSlot(1, 2), slot);
        return withdrawn.Pokemon;
    }

    /// <summary>Kirlia, first in Platinum's party, out in Emerald next to its older copy.</summary>
    BankPokemon KirliaOutInEmerald(out SaveSlot slot) => OutInEmerald(new SaveSlot(null, 1), out slot);

    /// <summary>Gastly, from Platinum's box 1 slot 3, out in Emerald: nothing else there has its IDs.</summary>
    BankPokemon GastlyOutInEmerald(out SaveSlot slot) => OutInEmerald(new SaveSlot(1, 3), out slot);

    static int Index(SaveFile save, SaveSlot slot) => (slot.Box!.Value - 1) * save.BoxSlotCount + slot.Slot - 1;

    static PKM At(SaveFile save, SaveSlot slot) => save.GetBoxSlotAtIndex(Index(save, slot));

    /// <summary>In the game, the Pokémon in <paramref name="from"/> is moved to <paramref name="to"/>.</summary>
    static void Move(SaveFile save, SaveSlot from, SaveSlot to)
    {
        var pk = At(save, from);
        save.SetBoxSlotAtIndex(save.BlankPKM, Index(save, from), EntityImportSettings.None);
        pk.RefreshChecksum();
        save.SetBoxSlotAtIndex(pk, Index(save, to), EntityImportSettings.None);
    }

    /// <summary>In the game, the Pokémon in <paramref name="slot"/> gains some EXP.</summary>
    static void Train(SaveFile save, SaveSlot slot)
    {
        var pk = At(save, slot);
        pk.EXP += 50;
        pk.RefreshChecksum();
        save.SetBoxSlotAtIndex(pk, Index(save, slot), EntityImportSettings.None);
    }

    /// <summary>In the game, the Pokémon in <paramref name="slot"/> is released.</summary>
    static void Release(SaveFile save, SaveSlot slot) => save.SetBoxSlotAtIndex(save.BlankPKM, Index(save, slot), EntityImportSettings.None);

    [Fact]
    public void A_placeholder_says_which_game_and_trainer_it_is_out_with()
    {
        var kirlia = KirliaOutInEmerald(out _);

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
        var gastly = GastlyOutInEmerald(out var slot);

        var status = Placeholders.InSave(bank, gastly, emeraldId, emerald);

        Assert.Equal(PlaceholderState.Out, status?.State);
        Assert.Equal($"Still in Emerald — {emerald.OT}, {slot}.", status!.Text);
        Assert.False(status.IsStale);
        Assert.Null(Placeholders.InSave(bank, gastly, platinumId, platinum)); // not out in Platinum
    }

    [Fact]
    public void A_pokemon_still_in_its_slot_next_to_an_older_copy_is_out_and_the_copy_is_mentioned()
    {
        var kirlia = KirliaOutInEmerald(out var slot);

        var status = Placeholders.InSave(bank, kirlia, emeraldId, emerald)!;

        Assert.Equal(PlaceholderState.Out, status.State);
        Assert.Equal($"Still in Emerald — {emerald.OT}, {slot}, but box 1 slot 1 there also holds a Pokémon with its personality " +
                     "value and trainer IDs, so bringing one back asks which one it is.", status.Text);
    }

    [Fact]
    public void A_pokemon_moved_in_its_game_isnt_stale_and_says_where_it_is_now()
    {
        var gastly = GastlyOutInEmerald(out var slot);
        var moved = new SaveSlot(3, 7);
        Move(emerald, slot, moved);

        var status = Placeholders.InSave(bank, gastly, emeraldId, emerald)!;

        Assert.Equal(PlaceholderState.Moved, status.State);
        Assert.Equal(moved, status.Now);
        Assert.False(status.IsStale);
        Assert.StartsWith($"It's no longer in {slot}, where it went, but Emerald — {emerald.OT}'s box 3 slot 7 holds a Pokémon " +
                          "with its personality value and trainer IDs", status.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Moved_with_an_older_copy_in_the_save_points_at_the_one_still_as_rhome_wrote_it()
    {
        var kirlia = KirliaOutInEmerald(out var slot);
        var moved = new SaveSlot(3, 7);
        Move(emerald, slot, moved);

        var status = Placeholders.InSave(bank, kirlia, emeraldId, emerald)!;

        Assert.Equal(PlaceholderState.Moved, status.State);
        Assert.False(status.IsStale);
        Assert.Equal($"It's no longer in {slot}, where it went, but Emerald — {emerald.OT}'s box 1 slot 1 and box 3 slot 7 hold " +
                     "Pokémon with its personality value and trainer IDs: most likely one of them is it, moved in the game. " +
                     "Bringing one back asks which one it is.", status.Text);
        // The fixture's copy holds the very data rhome writes for this Kirlia, so nothing singles one out…
        Assert.Null(status.Now);

        // …until the older copy changes in the game.
        Train(emerald, OlderCopy);
        Assert.Equal(moved, Placeholders.InSave(bank, kirlia, emeraldId, emerald)?.Now);
    }

    [Fact]
    public void An_older_copy_left_in_the_save_keeps_the_placeholder_from_looking_stale()
    {
        // Issue #152: Kirlia leaves Emerald, but the older copy with its IDs is still there. rhome can't tell them apart,
        // so it doesn't call the placeholder stale or offer to clear it.
        var kirlia = KirliaOutInEmerald(out var slot);
        Release(emerald, slot);

        var status = Placeholders.InSave(bank, kirlia, emeraldId, emerald)!;

        Assert.Equal(PlaceholderState.Moved, status.State);
        Assert.False(status.IsStale);
        Assert.Equal(OlderCopy, status.Now);

        // With the older copy gone too, nothing in Emerald has its IDs any more.
        Release(emerald, OlderCopy);
        Assert.Equal(PlaceholderState.LeftSave, Placeholders.InSave(bank, kirlia, emeraldId, emerald)?.State);
    }

    [Fact]
    public void A_pokemon_gone_from_its_save_leaves_a_stale_placeholder()
    {
        var gastly = GastlyOutInEmerald(out var slot);
        Release(emerald, slot);

        var status = Placeholders.InSave(bank, gastly, emeraldId, emerald)!;

        Assert.Equal(PlaceholderState.LeftSave, status.State);
        Assert.True(status.IsStale);
        Assert.Equal($"It's no longer in Emerald — {emerald.OT}: not in {slot}, where it went, and nowhere else in that save either. " +
                     "Its placeholder can be cleared.", status.Text);
    }

    [Fact]
    public void A_pokemon_left_at_the_day_care_hasnt_left_its_save()
    {
        var gastly = GastlyOutInEmerald(out var slot);
        var pk = At(emerald, slot);
        var data = new byte[pk.SIZE_STORED];
        pk.WriteEncryptedDataStored(data);
        data.CopyTo(((IDaycareStorage)emerald).GetDaycareSlot(0).Span);
        Release(emerald, slot);

        var status = Placeholders.InSave(bank, gastly, emeraldId, emerald)!;

        Assert.Equal(PlaceholderState.Moved, status.State);
        Assert.False(status.IsStale);
        Assert.Null(status.Now);
        Assert.Equal($"It's no longer in {slot}, where it went, but the Day Care in Emerald — {emerald.OT} holds a Pokémon " +
                     "with its personality value and trainer IDs: most likely it. rhome can't take Pokémon from there, so " +
                     "take it out in the game first, then bring it back to return it to its place in the bank.", status.Text);
    }

    [Fact]
    public void Another_pokemon_in_its_slot_doesnt_count_as_it()
    {
        var gastly = GastlyOutInEmerald(out var slot);
        var other = emerald.GetPartySlotAtIndex(0);
        other.RefreshChecksum();
        emerald.SetBoxSlotAtIndex(other, Index(emerald, slot), EntityImportSettings.None);

        Assert.Equal(PlaceholderState.LeftSave, Placeholders.InSave(bank, gastly, emeraldId, emerald)?.State);
    }

    [Fact]
    public void A_placeholder_whose_save_left_My_saves_is_stale_but_only_when_the_list_is_known()
    {
        var kirlia = KirliaOutInEmerald(out _);

        var gone = Placeholders.InMySaves(bank, kirlia, [], known: true)!;
        Assert.Equal(PlaceholderState.SaveGone, gone.State);
        Assert.True(gone.IsStale);
        Assert.StartsWith($"Emerald — {emerald.OT} isn't in My saves any more", gone.Text, StringComparison.Ordinal);

        Assert.Null(Placeholders.InMySaves(bank, kirlia, [], known: false)); // never scanned, or saves.json unreadable
    }

    [Fact]
    public void Clearing_asks_first_and_says_what_goes_with_it()
    {
        var kirlia = KirliaOutInEmerald(out _);

        Assert.Equal("Clear Kirlia's placeholder? The bank forgets it: Box 1 slot 1 is free again, and everything the bank " +
                     "holds for it (its Gen 3 and Gen 4 data) goes with it. If it turns up again, it comes into the bank as a new " +
                     "Pokémon. Nothing changes until you save, and the Save backs up the bank first, so it can still be recovered " +
                     "from that backup (backups/bank).", Placeholders.ClearQuestion(bank, kirlia));
    }

    [Fact]
    public void An_uncertain_return_offers_only_the_placeholders_and_mentions_the_rest()
    {
        var kirlia = KirliaOutInEmerald(out var slot);
        // The Kirlia rhome wrote into Emerald turns up in another Emerald save it wasn't sent to: only a candidate.
        var elsewhere = Load("emerald");
        var elsewhereId = Know(elsewhere, "Emerald (the other one)");
        var written = At(emerald, slot);
        var found = new SaveSlot(2, 1);
        elsewhere.SetBoxSlotAtIndex(written, Index(elsewhere, found), EntityImportSettings.None);
        var match = Identity.Find(bank, written, elsewhere, elsewhereId, found);
        Assert.Null(match.Match);

        var question = ReturnQuestion.For(bank, match.Candidates, new ImportChange(elsewhereId, found), elsewhere, match.Copies);

        var choice = Assert.Single(question.Choices);
        Assert.Equal(kirlia.Id, choice.Id);
        Assert.Equal($"Kirlia · Lv{kirlia.Summary.Level}, currently in Emerald — {emerald.OT} ({slot}). Its place: Box 1 slot 1", choice.Label);
        Assert.StartsWith("This might be a Pokémon coming back to the bank.", question.Question, StringComparison.Ordinal);
        Assert.Null(question.InBank);
        // That save has its own older copy, but the bank sent nothing there: the copies aren't what makes it uncertain.
        Assert.Equal([OlderCopy], match.Copies);
        Assert.Null(question.Copies);
    }

    [Fact]
    public void A_copy_of_a_pokemon_in_the_bank_can_only_be_kept_as_a_new_one()
    {
        var gastly = Transfers.Import(bank, platinum, platinumId, new SaveSlot(1, 3), Monday).Pokemon!;
        // The save is rolled back in the game, so the Gastly is in it again.
        var copy = gastly.Newest.ToPkm();
        platinum.SetBoxSlotAtIndex(copy, Index(platinum, new SaveSlot(1, 3)), EntityImportSettings.None);

        var question = ReturnQuestion.For(bank, Identity.Find(bank, copy, platinum, platinumId, new SaveSlot(1, 3)).Candidates);

        Assert.Empty(question.Choices);
        Assert.Equal("This one has the same personality value and trainer IDs as a Pokémon already in the bank. " +
                     "Bring it in as a new Pokémon?", question.Question);
        Assert.Equal($"Gastly · Lv{gastly.Summary.Level} in Box 1 slot 1 has the same personality value and trainer IDs, " +
                     "but it's in the bank, so this one can't be it coming back.", question.InBank);
        Assert.Null(question.Copies);
    }

    [Fact]
    public void Two_copies_in_the_save_are_asked_about_and_the_question_says_which_one_rhome_wrote()
    {
        // Issue #152: Kirlia is out in Emerald's box 1 slot 2, next to its older copy in box 1 slot 1. That copy holds the
        // very data rhome writes for this Kirlia, until it gains some EXP in the game.
        var kirlia = KirliaOutInEmerald(out var slot);
        const string both = "Both are still exactly as rhome wrote it, so the bank gets the same data whichever one comes back.";

        foreach (var (from, other, untouched, trained) in new[]
                 {
                     (OlderCopy, slot, both, false),
                     (slot, OlderCopy, both, false),
                     (OlderCopy, slot, $"The one in {slot} is still exactly as rhome wrote it.", true),
                     (slot, OlderCopy, "This one is still exactly as rhome wrote it.", true),
                 })
        {
            if (trained && Identity.AsWritten(kirlia, At(emerald, OlderCopy)))
                Train(emerald, OlderCopy);
            var asked = Transfers.Import(bank, emerald, emeraldId, from, Monday.AddDays(1));
            Assert.False(asked.Succeeded);
            Assert.Equal([kirlia], asked.Candidates);
            Assert.Equal([other], asked.Copies);
            Assert.False(kirlia.IsInBank);

            var question = ReturnQuestion.For(bank, asked.Candidates, new ImportChange(emeraldId, from), emerald, asked.Copies);

            Assert.Equal(kirlia.Id, Assert.Single(question.Choices).Id);
            Assert.StartsWith("This might be a Pokémon coming back to the bank.", question.Question, StringComparison.Ordinal);
            Assert.Equal($"Emerald — {emerald.OT} holds 2 Pokémon with these IDs: this one, in {from}, and the one in {other}. " +
                         "Only one of them can be the Pokémon the bank sent there, and rhome can't tell which on its own. " +
                         $"rhome put Kirlia · Lv20 into {slot}. {untouched} Whichever one comes back, the other can still come " +
                         "into the bank as a new Pokémon.", question.Copies);
        }
    }
}
