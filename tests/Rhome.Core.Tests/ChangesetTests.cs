using PKHeX.Core;
using Rhome.Core;

namespace Rhome.Core.Tests;

/// <summary>Changesets, backups, bank snapshots and in-place writes (issue #21), with in-memory storage.</summary>
public class ChangesetTests
{
    static readonly DateTimeOffset Monday = TestBank.Monday;

    static SaveFile Read(MemorySave save) => SaveDetector.Detect(save.Bytes)!.Save;

    [Fact]
    public void A_preview_says_what_would_happen_and_writes_nothing()
    {
        var world = new World("platinum-us", "emerald");
        var before = world.Files();
        var changeset = world.Changeset("platinum-us");
        changeset.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(null, 1)));

        var preview = world.Runner.Preview(changeset, Monday);

        Assert.True(preview.Succeeded, preview.Refusal);
        Assert.False(preview.Written);
        Assert.Equal("Import Kirlia from platinum-us, party slot 1, to Box 1 slot 1", Assert.Single(preview.Outcomes).Description);
        before.AssertSameAs(world);
        Assert.Empty(world.Backups.Saves);
        Assert.Empty(world.Backups.Banks);
    }

    [Fact]
    public void Applying_writes_every_save_in_place_and_the_bank_after_backing_them_up()
    {
        var world = new World("platinum-us", "emerald");
        var originals = world.Files();
        var first = world.Changeset("platinum-us");
        first.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(null, 1)));
        Assert.True(world.Runner.Apply(first, Monday).Written);
        var kirlia = Assert.Single(world.Bank.Pokemon);

        var second = world.Changeset("emerald");
        second.Add(new WithdrawChange(kirlia.Id, world.Id("emerald")));
        var result = world.Runner.Apply(second, Monday.AddHours(1));

        Assert.True(result.Written, result.Refusal);
        Assert.Contains(result.Lines, l => l.Contains("Lucky Chant", StringComparison.Ordinal));
        Assert.Equal((ushort)Species.Kirlia, Read(world.Save("emerald")).GetBoxSlotAtIndex(1).Species);
        Assert.Equal(5, Read(world.Save("platinum-us")).PartyCount);
        Assert.Equal(1, world.Save("emerald").Writes);

        var bank = world.Bank;
        Assert.False(Assert.Single(bank.Pokemon).IsInBank);
        Assert.Equal(SaveHash.Of(world.Save("emerald").Bytes), bank.Saves.Single(s => s.Id == world.Id("emerald")).LastSeenHash);

        // Each save was backed up as it was before its write, and the bank before each apply.
        Assert.Equal([world.Id("platinum-us"), world.Id("emerald")], world.Backups.Saves.Select(b => b.Save));
        Assert.Equal(originals.Saves["platinum-us"], world.Backups.Saves[0].Bytes);
        Assert.Equal(originals.Saves["emerald"], world.Backups.Saves[1].Bytes);
        Assert.Equal(2, world.Backups.Banks.Count);
        Assert.Equal(originals.Bank, world.Backups.Banks[0]);
    }

    [Fact]
    public void One_change_that_cant_be_done_means_nothing_is_written()
    {
        var world = new World("platinum-us", "emerald");
        var before = world.Files();
        var changeset = world.Changeset("platinum-us", "emerald");
        changeset.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(null, 1)));
        changeset.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(1, 5))); // empty

        var result = world.Runner.Apply(changeset, Monday);

        Assert.False(result.Succeeded);
        Assert.Equal(changeset.Changes[1], result.Failed);
        Assert.Single(result.Outcomes);
        before.AssertSameAs(world);
        Assert.Empty(world.Backups.Saves);
    }

    [Fact]
    public void A_write_that_fails_halfway_puts_back_what_was_written()
    {
        var world = new World("platinum-us", "emerald");
        var first = world.Changeset("platinum-us");
        first.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(null, 1)));
        first.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(null, 1)));
        world.Runner.Apply(first, Monday);
        var (kirlia, monferno) = (world.Bank.Pokemon[0], world.Bank.Pokemon[1]);
        var before = world.Files();

        var changeset = world.Changeset("platinum-us", "emerald");
        changeset.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(1, 3)));
        changeset.Add(new WithdrawChange(kirlia.Id, world.Id("emerald")));
        world.Save("emerald").FailNextWrite = new IOException("card removed");

        var e = Assert.Throws<ChangesetWriteException>(() => world.Runner.Apply(changeset, Monday.AddHours(1)));

        Assert.Contains("put back", e.Message);
        before.AssertSameAs(world);
        Assert.Equal(3, world.Save("platinum-us").Writes); // the first apply, this one's write, then putting it back
        Assert.NotEmpty(world.Backups.Saves);
        Assert.True(world.Bank.Pokemon.Single(p => p.Id == monferno.Id).IsInBank);
    }

    [Fact]
    public void A_save_whose_own_write_fails_partway_is_put_back_too()
    {
        var world = new World("platinum-us", "emerald");
        var first = world.Changeset("platinum-us");
        first.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(null, 1)));
        world.Runner.Apply(first, Monday);
        var kirlia = world.Bank.Pokemon[0];
        var before = world.Files();

        var changeset = world.Changeset("emerald");
        changeset.Add(new WithdrawChange(kirlia.Id, world.Id("emerald")));
        world.Save("emerald").TearNextWrite = new IOException("card removed");

        var e = Assert.Throws<ChangesetWriteException>(() => world.Runner.Apply(changeset, Monday.AddHours(1)));

        Assert.Contains("Nothing was changed", e.Message);
        before.AssertSameAs(world);
        Assert.Equal(2, world.Save("emerald").Writes); // the torn write, then putting it back
        Assert.True(world.Bank.Pokemon.Single().IsInBank);
    }

    [Fact]
    public void A_write_that_fails_before_changing_anything_isnt_written_again()
    {
        var world = new World("platinum-us");
        var before = world.Files();
        var changeset = world.Changeset("platinum-us");
        changeset.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(1, 3)));
        world.Save("platinum-us").FailNextWrite = new IOException("can't open it");

        var e = Assert.Throws<ChangesetWriteException>(() => world.Runner.Apply(changeset, Monday));

        Assert.Contains("Nothing was changed", e.Message);
        before.AssertSameAs(world);
        Assert.Equal(0, world.Save("platinum-us").Writes);
    }

    [Fact]
    public void A_bank_that_cant_be_written_puts_the_saves_back()
    {
        var world = new World("platinum-us");
        var before = world.Files();
        var changeset = world.Changeset("platinum-us");
        changeset.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(1, 3)));
        world.BankFile.FailWrites = true;

        Assert.Throws<ChangesetWriteException>(() => world.Runner.Apply(changeset, Monday));

        before.AssertSameAs(world);
    }

    [Fact]
    public void A_save_that_changed_since_it_was_opened_is_refused()
    {
        var world = new World("platinum-us");
        var changeset = world.Changeset("platinum-us");
        changeset.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(1, 3)));
        world.Save("platinum-us").Bytes[0x10] ^= 0xFF; // the game was played and saved
        var before = world.Files();

        var result = world.Runner.Apply(changeset, Monday);

        Assert.Contains("changed since it was opened", result.Refusal);
        before.AssertSameAs(world);
    }

    [Fact]
    public void Staging_a_change_to_a_save_that_wasnt_opened_is_a_mistake()
    {
        var world = new World("platinum-us");

        Assert.Throws<InvalidOperationException>(() =>
            new Changeset().Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(1, 3))));
    }

    public static TheoryData<string> AllFixtures()
    {
        var data = new TheoryData<string>();
        foreach (var path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "fixtures"), "*.sav").Order())
            data.Add(Path.GetFileNameWithoutExtension(path));
        return data;
    }

    [Theory]
    [MemberData(nameof(AllFixtures))]
    public void Cut_short_blank_or_random_saves_are_refused_and_never_written(string fixture)
    {
        var original = Fixtures.Bytes(fixture);
        var random = new byte[original.Length];
        new Random(42).NextBytes(random);
        byte[][] broken = [original[..^1], original[..(original.Length / 2)], new byte[original.Length], random];

        foreach (var bytes in broken)
        {
            var world = new World(fixture);
            world.Save(fixture).Bytes = bytes;
            var changeset = world.Changeset(fixture);
            changeset.Add(new ImportChange(world.Id(fixture), new SaveSlot(1, 1)));

            var result = world.Runner.Apply(changeset, Monday);

            Assert.False(result.Succeeded);
            Assert.Matches("isn't a save rhome recognizes|isn't the size of a Pokémon save", result.Refusal);
            Assert.EndsWith("Nothing was written.", result.Refusal, StringComparison.Ordinal);
            Assert.Equal(0, world.Save(fixture).Writes);
            Assert.Empty(world.Backups.Saves);
        }
    }

    [Theory]
    [MemberData(nameof(AllFixtures))]
    public void Damaged_saves_are_refused_and_nothing_crashes(string fixture)
    {
        // PLAN.md §6.6. Flip bytes at random: a save that no longer passes its checksums is refused; one that still
        // does (the byte was outside every checked block) is a valid save as far as the game can tell.
        var original = Fixtures.Bytes(fixture);
        var seed = StableSeed.Of(fixture);
        var rng = new Random(seed);
        var refused = 0;
        for (var round = 0; round < 40; round++)
        {
            var bytes = original.ToArray();
            var at = rng.Next(bytes.Length);
            bytes[at] ^= (byte)rng.Next(1, 256);
            var world = new World(fixture);
            world.Save(fixture).Bytes = bytes;
            var changeset = world.Changeset(fixture);
            changeset.Add(new MoveInBankChange(Guid.NewGuid(), new BankSlot(1, 2))); // touches no save
            changeset.Add(new ImportChange(world.Id(fixture), new SaveSlot(null, 1), How: ImportAs.New));

            var detected = SaveDetector.Detect(bytes);
            var result = world.Runner.Preview(changeset, Monday);

            if (detected is null || !detected.Save.ChecksumsValid)
            {
                Assert.True(!result.Succeeded, $"seed {seed}, round {round}: byte 0x{at:X} was damaged but the changeset succeeded");
                Assert.True(result.Failed is null, $"seed {seed}, round {round}: refused at a change, not for the save as a whole"); // before any change ran
                refused++;
            }
        }
        Assert.True(refused != 0, $"seed {seed}: no damaged save was refused");
    }

    [Fact]
    public void Moving_within_the_bank_swaps_with_whatever_is_there()
    {
        var world = new World("platinum-us");
        var import = world.Changeset("platinum-us");
        import.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(1, 1)));
        import.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(1, 2)));
        world.Runner.Apply(import, Monday);
        var (buneary, bidoof) = (world.Bank.Pokemon[0], world.Bank.Pokemon[1]);

        var move = new Changeset();
        move.Add(new MoveInBankChange(buneary.Id, new BankSlot(1, 2)));
        move.Add(new MoveInBankChange(bidoof.Id, new BankSlot(3, 7)));
        var result = world.Runner.Apply(move, Monday.AddHours(1));

        Assert.True(result.Written, result.Refusal);
        Assert.Equal(["Swap Buneary (Box 1 slot 1) with Bidoof (Box 1 slot 2)", "Move Bidoof to Box 3 slot 7"],
            result.Outcomes.Select(o => o.Description));
        var bank = world.Bank;
        Assert.Equal(new BankSlot(1, 2), bank.Pokemon.Single(p => p.Id == buneary.Id).Slot);
        Assert.Equal(new BankSlot(3, 7), bank.Pokemon.Single(p => p.Id == bidoof.Id).Slot);
    }

    [Fact]
    public void An_import_that_needs_an_answer_stops_the_changeset_with_the_candidates()
    {
        var world = new World("platinum-us");
        var first = world.Changeset("platinum-us");
        first.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(1, 3)));
        world.Runner.Apply(first, Monday);
        // Put the same Gastly back into the save by hand, as a copy.
        var bank = world.Bank;
        var save = Read(world.Save("platinum-us"));
        save.SetBoxSlotAtIndex(bank.Pokemon[0].Newest.ToPkm(), 2, EntityImportSettings.None);
        world.Save("platinum-us").Bytes = save.Write().ToArray();

        var again = world.Changeset("platinum-us");
        again.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(1, 3)));
        var result = world.Runner.Apply(again, Monday.AddHours(1));

        Assert.False(result.Succeeded);
        Assert.Equal(bank.Pokemon[0].Id, Assert.Single(result.Candidates).Id);
    }

    [Fact]
    public void A_pokemon_imported_in_pending_changes_can_be_moved_and_withdrawn_before_save()
    {
        // Every preview runs the import again, so the new record must keep the ID the change gives it.
        var world = new World("platinum-us", "emerald");
        var id = Guid.NewGuid();
        var changeset = world.Changeset("platinum-us", "emerald");
        changeset.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(null, 1), NewId: id));
        Assert.True(world.Runner.Preview(changeset, Monday).Succeeded);
        changeset.Add(new MoveInBankChange(id, new BankSlot(2, 5)));
        changeset.Add(new WithdrawChange(id, world.Id("emerald")));

        var result = world.Runner.Apply(changeset, Monday);

        Assert.True(result.Written, result.Refusal);
        var kirlia = Assert.Single(world.Bank.Pokemon);
        Assert.Equal(id, kirlia.Id);
        Assert.Equal(new BankSlot(2, 5), kirlia.Slot);
        Assert.False(kirlia.IsInBank);
    }

    [Fact]
    public void A_withdraw_says_what_the_bank_keeps_and_offers_the_moveset_it_had_last_time()
    {
        var world = new World("platinum-us", "emerald");
        var platinum = world.Id("platinum-us");
        var emerald = world.Id("emerald");
        var id = Guid.NewGuid();

        // Platinum → bank → Emerald: Kirlia loses Lucky Chant (a Gen 4 move), which its Gen 4 data keeps.
        var out_ = world.Changeset("platinum-us", "emerald");
        out_.Add(new ImportChange(platinum, new SaveSlot(null, 1), NewId: id));
        out_.Add(new WithdrawChange(id, emerald));
        var sent = world.Runner.Apply(out_, Monday);
        Assert.True(sent.Written, sent.Refusal);
        var withdraw = sent.Outcomes[1];
        Assert.Contains(withdraw.Notes, n => n.Field == ChangedField.Moves);
        Assert.Equal("Kept in the bank with its Gen 4 data, and put back when it goes back to a Gen 4 game " +
                     "(where you can pick its Gen 4 moves again).", withdraw.Kept);
        Assert.True(withdraw.Notes.Count > 1, string.Join("; ", withdraw.Notes));
        Assert.Null(withdraw.Movesets); // it has never been in Gen 3 before
        Assert.Null(sent.Outcomes[0].Kept);

        // Back from Emerald, then into Platinum: its Emerald moves, or the Platinum ones with Lucky Chant. (Emerald's box 1
        // slot 1 holds a copy of this Kirlia, so the user says which one is coming back: #152.)
        var back = world.Changeset("emerald");
        back.Add(new ImportChange(emerald, Assert.IsType<CheckOut>(world.Bank.Pokemon[0].CheckedOut).Slot, How: ImportAs.Return(id)));
        Assert.True(world.Runner.Apply(back, Monday.AddHours(1)).Written);

        var home = world.Changeset("platinum-us");
        home.Add(new WithdrawChange(id, platinum));
        var preview = world.Runner.Preview(home, Monday.AddHours(2));
        var options = Assert.Single(preview.Outcomes).Movesets;
        Assert.NotNull(options);
        var lastTime = Assert.IsType<Moveset>(options.LastInThisGame);
        Assert.Contains((ushort)Move.LuckyChant, new[] { lastTime.Move1, lastTime.Move2, lastTime.Move3, lastTime.Move4 });
        Assert.DoesNotContain((ushort)Move.LuckyChant, new[] { options.Newest.Move1, options.Newest.Move2, options.Newest.Move3, options.Newest.Move4 });
        Assert.Null(preview.Outcomes[0].Kept); // Gen 3 → 4 drops nothing
    }

    /// <summary>Kirlia, from Platinum's party, saved out into Emerald: its placeholder stays in the bank.</summary>
    static (World World, BankPokemon Kirlia) OutInEmerald()
    {
        var world = new World("platinum-us", "emerald");
        var id = Guid.NewGuid();
        var changeset = world.Changeset("platinum-us", "emerald");
        changeset.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(null, 1), NewId: id));
        changeset.Add(new WithdrawChange(id, world.Id("emerald")));
        Assert.True(world.Runner.Apply(changeset, Monday).Written);
        return (world, world.Bank.Pokemon.Single(p => p.Id == id));
    }

    [Fact]
    public void Clearing_a_placeholder_forgets_the_record_after_backing_up_the_bank_and_writes_no_save()
    {
        // Issue #51: the bank backup taken before the Save still holds the record, snapshots and all.
        var (world, kirlia) = OutInEmerald();
        var saves = world.Files().Saves;
        var bankBefore = world.BankFile.Bytes!.ToArray();
        var backups = world.Backups.Banks.Count;

        var clear = new Changeset();
        clear.Add(new ClearPlaceholderChange(kirlia.Id));
        var result = world.Runner.Apply(clear, Monday.AddHours(1));

        Assert.True(result.Written, result.Refusal);
        var outcome = Assert.Single(result.Outcomes);
        Assert.Equal("Clear the placeholder of Kirlia in Box 1 slot 1 (out in emerald, box 1 slot 2)", outcome.Description);
        Assert.Equal(kirlia.Id, outcome.Pokemon?.Id);
        Assert.Empty(world.Bank.Pokemon);
        Assert.Null(world.Bank.At(kirlia.Slot));
        Assert.Equal(2, world.Bank.Saves.Count); // the save stays known

        Assert.Equal(backups + 1, world.Backups.Banks.Count);
        Assert.Equal(bankBefore, world.Backups.Banks[^1]);
        var kept = Assert.Single(BankJson.Read(new MemoryStream(world.Backups.Banks[^1])).Pokemon);
        Assert.Equal(kirlia.Id, kept.Id);
        Assert.Equal(kirlia.Snapshots.Select(s => s.Format), kept.Snapshots.Select(s => s.Format));
        foreach (var (name, bytes) in saves)
            Assert.Equal(bytes, world.Save(name).Bytes);
    }

    [Fact]
    public void Only_a_checked_out_Pokemon_has_a_placeholder_to_clear()
    {
        var world = new World("platinum-us");
        var first = world.Changeset("platinum-us");
        first.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(null, 1)));
        world.Runner.Apply(first, Monday);
        var before = world.Files();

        var clear = new Changeset();
        clear.Add(new ClearPlaceholderChange(world.Bank.Pokemon[0].Id));
        var result = world.Runner.Apply(clear, Monday.AddHours(1));

        Assert.False(result.Succeeded);
        Assert.Equal("Kirlia is in the bank, not out in a game, so it has no placeholder to clear.", result.Refusal);
        before.AssertSameAs(world);
    }

    [Fact]
    public void A_placeholder_left_by_a_withdraw_in_the_same_changes_cant_be_cleared()
    {
        var world = new World("platinum-us", "emerald");
        var first = world.Changeset("platinum-us");
        first.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(null, 1)));
        world.Runner.Apply(first, Monday);
        var kirlia = world.Bank.Pokemon[0];

        var changeset = world.Changeset("emerald");
        changeset.Add(new WithdrawChange(kirlia.Id, world.Id("emerald")));
        changeset.Add(new ClearPlaceholderChange(kirlia.Id));
        var result = world.Runner.Preview(changeset, Monday.AddHours(1));

        Assert.False(result.Succeeded);
        Assert.Equal(changeset.Changes[1], result.Failed);
        Assert.StartsWith("Kirlia goes out to emerald with a change that isn't saved yet", result.Refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void An_import_says_which_record_it_made_or_returned_to()
    {
        var (world, kirlia) = OutInEmerald();
        var newId = Guid.NewGuid();
        var changeset = world.Changeset("emerald", "platinum-us");
        // Emerald's box 1 slot 1 holds a copy of this Kirlia, so the user says which one is coming back (#152).
        changeset.Add(new ImportChange(world.Id("emerald"), kirlia.CheckedOut!.Slot, new BankSlot(2, 1), ImportAs.Return(kirlia.Id), Guid.NewGuid()));
        changeset.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(1, 1), NewId: newId));

        var result = world.Runner.Preview(changeset, Monday.AddHours(1));

        Assert.True(result.Succeeded, result.Refusal);
        Assert.Equal((kirlia.Id, true), (result.Outcomes[0].Pokemon!.Id, result.Outcomes[0].Returned));
        Assert.Equal(kirlia.Slot, result.Outcomes[0].Pokemon!.Slot); // back to its place, not where it was dropped
        Assert.Equal((newId, false), (result.Outcomes[1].Pokemon!.Id, result.Outcomes[1].Returned));
    }

    [Fact]
    public void An_import_from_a_save_holding_two_copies_is_refused_with_the_candidates_and_the_copies()
    {
        // Issue #152: Kirlia is out in Emerald's box 1 slot 2, and box 1 slot 1 holds a copy with its IDs.
        var (world, kirlia) = OutInEmerald();
        var files = world.Files();
        var changeset = world.Changeset("emerald");
        changeset.Add(new ImportChange(world.Id("emerald"), new SaveSlot(1, 1)));

        var result = world.Runner.Apply(changeset, Monday.AddHours(1));

        Assert.False(result.Written);
        Assert.Equal([kirlia.Id], result.Candidates.Select(c => c.Id));
        Assert.Equal([kirlia.CheckedOut!.Slot], result.Copies);
        Assert.Equal(files.Saves["emerald"], world.Save("emerald").Bytes);
        Assert.Equal(files.Bank, world.BankFile.Bytes);
    }
}
