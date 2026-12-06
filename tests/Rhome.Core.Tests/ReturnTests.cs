using PKHeX.Core;
using Rhome.Core;

namespace Rhome.Core.Tests;

/// <summary>Identity matching and merge for returning Pokémon (issue #20).</summary>
public class ReturnTests
{
    static readonly DateTimeOffset Wednesday = TestBank.Tuesday.AddDays(1);
    static readonly DateTimeOffset Thursday = Wednesday.AddDays(1);

    /// <summary>Plays with the Pokémon in a save slot: whatever <paramref name="play"/> does, as if in game.</summary>
    static PKM Play(SaveFile save, SaveSlot slot, Action<PKM> play)
    {
        var index = (slot.Box!.Value - 1) * save.BoxSlotCount + slot.Slot - 1;
        var pk = save.GetBoxSlotAtIndex(index);
        play(pk);
        pk.RefreshChecksum();
        save.SetBoxSlotAtIndex(pk, index, EntityImportSettings.None);
        return pk;
    }

    static TransferResult Ok(TransferResult result)
    {
        Assert.True(result.Succeeded, result.Refusal);
        return result;
    }

    /// <summary>
    /// Brings <paramref name="record"/> back from <paramref name="save"/>. When the save holds another Pokémon with its
    /// IDs, rhome asks instead of guessing which one it sent (#152), and the answer is given here, as the user would:
    /// Emerald's fixture holds a copy of Platinum's Kirlia in box 1 slot 1, and a record made with
    /// <see cref="TestBank.Add"/> leaves the Pokémon it was made from in its save.
    /// </summary>
    static TransferResult Return(TestBank bank, string save, SaveSlot slot, BankPokemon record, DateTimeOffset when)
    {
        var asked = bank.Import(save, slot, when);
        if (asked.Succeeded)
            return asked;
        Assert.Equal([record], asked.Candidates);
        Assert.NotEmpty(asked.Copies);
        return Ok(bank.Import(save, slot, when, ImportAs.Return(record.Id)));
    }

    static int Index(SaveFile save, SaveSlot slot) => (slot.Box!.Value - 1) * save.BoxSlotCount + slot.Slot - 1;

    static byte[] Stored(PKM pk)
    {
        var data = new byte[pk.SIZE_STORED];
        pk.WriteDecryptedDataStored(data);
        return data;
    }

    /// <summary>Where the <c>emerald</c> fixture holds a copy of Platinum's Kirlia: the same personality value and trainer IDs.</summary>
    static readonly SaveSlot OlderCopy = new(1, 1);

    /// <summary>The Platinum Kirlia, holding a Griseous Orb and a Sinnoh ribbon that Emerald can't keep.</summary>
    static (TestBank Bank, BankPokemon Kirlia, PK4 Original) KirliaInTheBank()
    {
        var bank = new TestBank("platinum-us", "emerald");
        var kirlia = (PK4)Fixtures.Party("platinum-us", 1);
        kirlia.HeldItem = 112; // Griseous Orb
        kirlia.RibbonChampionSinnoh = true;
        kirlia.RefreshChecksum();
        return (bank, bank.Add(kirlia, "platinum-us"), kirlia);
    }

    [Fact]
    public void A_Pokemon_that_went_down_to_Gen_3_keeps_its_origin_when_it_goes_on_to_Gen_5()
    {
        // Platinum's Kirlia goes to LeafGreen, which can't record a Gen 4 origin or keep its Sinnoh ribbon…
        var bank = new TestBank("platinum-us", "leafgreen", "white");
        var original = (PK4)Fixtures.Party("platinum-us", 1);
        original.RibbonChampionSinnoh = true;
        original.RefreshChecksum();
        var record = bank.Add(original, "platinum-us");
        var out_ = Ok(bank.Withdraw(record, "leafgreen"));
        Assert.NotEqual(GameVersion.Pt, out_.Written!.Version);

        // …levels up there, comes back, and goes on to White, a generation it has never been in.
        Play(bank.Save("leafgreen"), out_.SaveSlot!.Value, pk => pk.EXP = Experience.GetEXP(25, pk.PersonalInfo.EXPGrowth));
        Ok(bank.Import("leafgreen", out_.SaveSlot!.Value, Wednesday));
        var white = (PK5)Ok(bank.Withdraw(record, "white", when: Thursday)).Written!;

        // As if it had gone back to Platinum first: still from Platinum, with its ribbon, ball and PID…
        Assert.Equal(GameVersion.Pt, white.Version);
        Assert.True(white.RibbonChampionSinnoh);
        Assert.Equal(original.Ball, white.Ball);
        Assert.Equal(original.PID, white.PID);
        // …brought over by Poké Transfer now, at the level it reached in LeafGreen.
        Assert.Equal("Poké Transfer", EnglishNames.Location(white, egg: false));
        Assert.Equal(25, white.CurrentLevel);
        Assert.Equal(25, white.MetLevel);
        Assert.Equal(DateOnly.FromDateTime(Thursday.Date), white.MetDate);
    }

    [Fact]
    public void A_Pokemon_that_levelled_up_and_learned_a_move_elsewhere_comes_back_with_its_progress()
    {
        var (bank, record, original) = KirliaInTheBank();
        var placeholder = record.Slot;
        var out_ = Ok(bank.Withdraw(record, "emerald"));

        // In Emerald: five levels, a new move in place of the second one, more friendship.
        Play(bank.Save("emerald"), out_.SaveSlot!.Value, pk =>
        {
            pk.EXP = Experience.GetEXP(25, pk.PersonalInfo.EXPGrowth);
            pk.Move2 = (ushort)Move.Psychic;
            pk.HealPPIndex(1);
            pk.OriginalTrainerFriendship = 160;
        });

        var back = Return(bank, "emerald", out_.SaveSlot!.Value, record, Wednesday);
        Assert.True(back.Returned);
        Assert.Same(record, back.Pokemon);
        Assert.True(record.IsInBank);
        Assert.Equal(placeholder, record.Slot);
        Assert.Single(bank.Bank.Pokemon);
        Assert.Equal(25, record.Summary.Level);
        Assert.Equal("PK3", record.Newest.Format);

        var home = (PK4)Ok(bank.Withdraw(record, "platinum-us", when: Thursday)).Written!;

        // The progress it made in Emerald…
        Assert.Equal(25, home.CurrentLevel);
        Assert.Equal(160, home.OriginalTrainerFriendship);
        Assert.Equal((ushort)Move.Psychic, home.Move2);
        // …and what only Platinum could hold.
        Assert.Equal(112, home.HeldItem);
        Assert.True(home.RibbonChampionSinnoh);
        Assert.Equal(original.MetLocation, home.MetLocation);
        Assert.Equal(original.MetDate, home.MetDate);
        Assert.Equal(original.Version, home.Version);
        Assert.Equal(original.Ball, home.Ball);
        Assert.Equal(original.PID, home.PID);
    }

    [Fact]
    public void The_moveset_it_had_last_time_in_this_game_is_offered_and_can_be_chosen()
    {
        var (bank, record, original) = KirliaInTheBank();
        var out_ = Ok(bank.Withdraw(record, "emerald"));
        Return(bank, "emerald", out_.SaveSlot!.Value, record, Wednesday);

        // It lost Lucky Chant (a Gen 4 move) in Emerald, so its newest moveset differs from Platinum's.
        var options = Transfers.Movesets(bank.Bank, record, bank.Save("platinum-us"), Thursday);
        Assert.Equal(Moveset.Of(original), options.LastInThisGame);
        Assert.DoesNotContain((ushort)Move.LuckyChant, Moves(options.Newest));

        var home = Ok(bank.Withdraw(record, "platinum-us", when: Thursday, moves: MovesetChoice.LastInThisGame)).Written!;

        Assert.Equal(Moveset.Of(original), Moveset.Of(home));
        Assert.Equal(original.Move1_PPUps, home.Move1_PPUps);
    }

    [Fact]
    public void No_choice_is_offered_when_the_movesets_are_the_same()
    {
        var bank = new TestBank("platinum-us", "white");
        var gastly = (PK4)Fixtures.Box("platinum-us", 1, 3);
        var record = bank.Add(gastly, "platinum-us");
        var out_ = Ok(bank.Withdraw(record, "white"));
        Ok(bank.Import("white", out_.SaveSlot!.Value, Wednesday));

        var options = Transfers.Movesets(bank.Bank, record, bank.Save("platinum-us"), Thursday);

        Assert.Null(options.LastInThisGame);
        Assert.Equal(Moveset.Of(gastly), options.Newest);
    }

    [Fact]
    public void A_move_the_game_lacks_gets_back_the_move_that_slot_had_last_time()
    {
        // White-caught Eevee: to Platinum, back, to White where it learns Round (Gen 5) in slot 2, back, to Platinum.
        var bank = new TestBank("white", "platinum-us");
        var eevee = (PK5)Fixtures.Party("white", 1);
        eevee.Species = (ushort)Species.Eevee;
        eevee.Gender = EntityGender.GetFromPID(eevee.Species, eevee.PID);
        eevee.IsNicknamed = false;
        eevee.Nickname = "Eevee";
        eevee.RefreshAbility(0);
        eevee.SetMoves([(ushort)Move.Tackle, (ushort)Move.TailWhip, (ushort)Move.SandAttack, (ushort)Move.Growl]);
        eevee.HealPP();
        eevee.RefreshChecksum();
        var record = bank.Add(eevee, "white");

        var first = Ok(bank.Withdraw(record, "platinum-us"));
        Ok(bank.Import("platinum-us", first.SaveSlot!.Value, Wednesday));
        var inWhite = Ok(bank.Withdraw(record, "white", when: Wednesday));
        Play(bank.Save("white"), inWhite.SaveSlot!.Value, pk => pk.Move2 = (ushort)Move.Round);
        Return(bank, "white", inWhite.SaveSlot!.Value, record, Thursday);

        var result = Ok(bank.Withdraw(record, "platinum-us", when: Thursday.AddDays(1)));
        var pk4 = result.Written!;

        Assert.Equal((ushort)Move.TailWhip, pk4.Move2);
        Assert.Equal([(ushort)Move.Tackle, (ushort)Move.TailWhip, (ushort)Move.SandAttack, (ushort)Move.Growl], Moves(Moveset.Of(pk4)));
        var note = Assert.Single(result.Notes, n => n.Field == ChangedField.Moves);
        Assert.Equal(ChangeKind.Replaced, note.Kind);
        Assert.Contains("Round", note.Message);
        Assert.Contains("Tail Whip", note.Message);
    }

    [Fact]
    public void A_Gen_5_Pokemon_with_a_new_PID_is_recognized_when_it_comes_back()
    {
        var bank = new TestBank("white", "platinum-us");
        var kirlia = (PK5)Fixtures.Party("white", 1);
        kirlia.Species = (ushort)Species.Kirlia;
        kirlia.Gender = EntityGender.GetFromPID(kirlia.Species, kirlia.PID);
        kirlia.RefreshAbility(0);
        kirlia.RefreshChecksum();
        var record = bank.Add(kirlia, "white");

        var out_ = Ok(bank.Withdraw(record, "platinum-us"));
        Assert.NotEqual(kirlia.PID, out_.Written!.PID);
        var back = Ok(bank.Import("platinum-us", out_.SaveSlot!.Value, Wednesday));

        Assert.True(back.Returned);
        var home = (PK5)Ok(bank.Withdraw(record, "white", when: Thursday)).Written!;
        Assert.Equal(kirlia.PID, home.PID);
        Assert.Equal(kirlia.Nature, home.Nature);
    }

    [Fact]
    public void A_new_Pokemon_with_no_lead_becomes_a_new_record()
    {
        var bank = new TestBank("platinum-us");

        var result = Ok(bank.Import("platinum-us", new SaveSlot(1, 3)));

        Assert.False(result.Returned);
        Assert.Single(bank.Bank.Pokemon);
    }

    [Fact]
    public void Turning_up_in_another_save_isnt_unmistakable_so_the_user_is_asked()
    {
        // Withdrawn into Emerald, but found in a second Emerald save (say the player traded it between the two).
        var (bank, record, _) = KirliaInTheBank();
        var other = new TestBank("emerald");
        bank.Bank.Saves.Add(other.Bank.Saves[0]);
        var out_ = Ok(bank.Withdraw(record, "emerald"));
        var elsewhere = other.Save("emerald");
        elsewhere.SetBoxSlotAtIndex(out_.Written!, 10, EntityImportSettings.None);
        var before = elsewhere.Write().ToArray();

        var asked = Transfers.Import(bank.Bank, elsewhere, other.Id("emerald"), new SaveSlot(1, 11), Wednesday);

        Assert.False(asked.Succeeded);
        Assert.Equal([record], asked.Candidates);
        Assert.Equal(before, elsewhere.Write().ToArray());
        Assert.Single(bank.Bank.Pokemon);

        var answered = Transfers.Import(bank.Bank, elsewhere, other.Id("emerald"), new SaveSlot(1, 11), Wednesday,
            how: ImportAs.Return(record.Id));
        Assert.True(answered.Returned);
        Assert.True(record.IsInBank);
    }

    [Fact]
    public void The_user_can_import_a_candidate_as_a_new_Pokemon_instead()
    {
        var (bank, record, _) = KirliaInTheBank();
        var out_ = Ok(bank.Withdraw(record, "emerald"));
        var other = new TestBank("emerald");
        bank.Bank.Saves.Add(other.Bank.Saves[0]);
        other.Save("emerald").SetBoxSlotAtIndex(out_.Written!, 10, EntityImportSettings.None);

        var result = Transfers.Import(bank.Bank, other.Save("emerald"), other.Id("emerald"), new SaveSlot(1, 11), Wednesday,
            how: ImportAs.New);

        Assert.True(result.Succeeded, result.Refusal);
        Assert.False(result.Returned);
        Assert.Equal(2, bank.Bank.Pokemon.Count);
        Assert.False(record.IsInBank); // the original is still out in the first Emerald save
    }

    [Fact]
    public void A_copy_of_a_Pokemon_sitting_in_the_bank_is_only_a_candidate()
    {
        var bank = new TestBank("platinum-us");
        var gastly = Fixtures.Box("platinum-us", 1, 3);
        var inBank = bank.Add(gastly, "platinum-us", slot: 5);

        var asked = bank.Import("platinum-us", new SaveSlot(1, 3));

        Assert.Equal([inBank], asked.Candidates);
        Assert.Equal("That one is in the bank already, not out in a game.",
            bank.Import("platinum-us", new SaveSlot(1, 3), how: ImportAs.Return(inBank.Id)).Refusal);
    }

    [Fact]
    public void Returning_to_an_unrelated_record_is_refused()
    {
        var (bank, record, _) = KirliaInTheBank();
        Ok(bank.Withdraw(record, "emerald"));

        var result = bank.Import("platinum-us", new SaveSlot(1, 3), how: ImportAs.Return(record.Id)); // a Gastly

        Assert.Contains("can't be the same Pokémon", result.Refusal);
        Assert.False(record.IsInBank);
    }

    [Fact]
    public void Two_checked_out_records_that_both_fit_are_not_guessed_between()
    {
        var bank = new TestBank("platinum-us", "emerald");
        var kirlia = (PK4)Fixtures.Party("platinum-us", 1);
        var first = bank.Add(kirlia, "platinum-us", slot: 1);
        var second = bank.Add(kirlia, "platinum-us", slot: 2);
        var out1 = Ok(bank.Withdraw(first, "emerald"));
        Ok(bank.Withdraw(second, "emerald"));

        var asked = bank.Import("emerald", out1.SaveSlot!.Value, Wednesday);

        Assert.Equal(2, asked.Candidates.Count);
    }

    [Fact]
    public void An_older_copy_in_the_same_save_is_asked_about_not_merged_into_the_record()
    {
        // Issue #152: Kirlia goes out to Emerald's box 1 slot 2 and makes progress there; box 1 slot 1 holds an older copy.
        var (bank, record, _) = KirliaInTheBank();
        var out_ = Ok(bank.Withdraw(record, "emerald"));
        var sent = out_.SaveSlot!.Value;
        Assert.Equal(new SaveSlot(1, 2), sent);
        var played = Play(bank.Save("emerald"), sent, pk => pk.EXP = Experience.GetEXP(25, pk.PersonalInfo.EXPGrowth));
        var emerald = bank.Save("emerald");
        var before = emerald.Write().ToArray();
        var snapshots = record.Snapshots.ToList();

        var asked = bank.Import("emerald", OlderCopy, Wednesday);

        Assert.False(asked.Succeeded);
        Assert.Equal([record], asked.Candidates);
        Assert.Equal([sent], asked.Copies);
        Assert.Contains("also holds a Pokémon with its personality value and trainer IDs in box 1 slot 2", asked.Refusal);
        Assert.Equal(before, emerald.Write().ToArray()); // nothing taken out of the save…
        Assert.False(record.IsInBank); // …or merged into the record
        Assert.Equal(snapshots, record.Snapshots);
        Assert.Single(bank.Bank.Pokemon);

        // The copy rhome sent isn't taken on its own either: either one could be it.
        var alsoAsked = bank.Import("emerald", sent, Wednesday);
        Assert.Equal([record], alsoAsked.Candidates);
        Assert.Equal([OlderCopy], alsoAsked.Copies);
        Assert.Equal(before, emerald.Write().ToArray());

        // What the identity check says on its own, too.
        var match = Identity.Find(bank.Bank, played, emerald, bank.Id("emerald"), sent);
        Assert.Null(match.Match);
        Assert.Equal([OlderCopy], match.Copies);
        Assert.Equal([OlderCopy], Identity.CopiesOf(emerald, played, sent));
    }

    [Fact]
    public void Of_two_copies_the_older_one_can_come_in_as_new_and_then_the_one_sent_returns_on_its_own()
    {
        var (bank, record, _) = KirliaInTheBank();
        var sent = Ok(bank.Withdraw(record, "emerald")).SaveSlot!.Value;
        var played = Play(bank.Save("emerald"), sent, pk => pk.EXP = Experience.GetEXP(25, pk.PersonalInfo.EXPGrowth));
        var older = bank.Save("emerald").GetBoxSlotAtIndex(Index(bank.Save("emerald"), OlderCopy));

        var asNew = Ok(bank.Import("emerald", OlderCopy, Wednesday, ImportAs.New));
        Assert.False(asNew.Returned);
        Assert.NotSame(record, asNew.Pokemon);

        // Now the one rhome sent is the only Pokémon in Emerald with those IDs: unmistakable again.
        var back = Ok(bank.Import("emerald", sent, Wednesday));
        Assert.True(back.Returned);
        Assert.Same(record, back.Pokemon);
        Assert.True(record.IsInBank);
        Assert.Equal(25, record.Summary.Level);
        Assert.Equal(Stored(played), record.SnapshotIn("PK3")!.Data); // the progress of the copy it sent
        Assert.Equal(Stored(older), asNew.Pokemon!.SnapshotIn("PK3")!.Data);
        Assert.Equal(2, bank.Bank.Pokemon.Count);
    }

    [Fact]
    public void Of_two_copies_the_one_the_user_names_returns_and_the_other_can_only_come_in_as_new()
    {
        var (bank, record, _) = KirliaInTheBank();
        var sent = Ok(bank.Withdraw(record, "emerald")).SaveSlot!.Value;

        var back = Ok(bank.Import("emerald", sent, Wednesday, ImportAs.Return(record.Id)));
        Assert.True(back.Returned);
        Assert.True(record.IsInBank);

        // Kirlia is in the bank now, so the other copy can't be it coming back: only a candidate, with no copies left.
        var asked = bank.Import("emerald", OlderCopy, Wednesday);
        Assert.Equal([record], asked.Candidates);
        Assert.Empty(asked.Copies);
        Assert.Equal("That one is in the bank already, not out in a game.",
            bank.Import("emerald", OlderCopy, Wednesday, ImportAs.Return(record.Id)).Refusal);
        var asNew = Ok(bank.Import("emerald", OlderCopy, Wednesday, ImportAs.New));
        Assert.False(asNew.Returned);
        Assert.Equal(2, bank.Bank.Pokemon.Count);
    }

    [Fact]
    public void HM_moves_stay_when_a_Pokemon_moves_forward()
    {
        // Pal Park refuses a Pokémon that knows an HM, and PKHeX strips them; rhome keeps them.
        var bank = new TestBank("emerald", "platinum-us");
        var treecko = (PK3)Fixtures.Party("emerald", 1);
        treecko.Move4 = (ushort)Move.Cut;
        treecko.HealPP();
        treecko.RefreshChecksum();
        var record = bank.Add(treecko, "emerald");

        var result = Ok(bank.Withdraw(record, "platinum-us"));

        Assert.Equal((ushort)Move.Cut, result.Written!.Move4);
        Assert.DoesNotContain(result.Notes, n => n.Field == ChangedField.Moves);
    }

    static ushort[] Moves(Moveset m) => [m.Move1, m.Move2, m.Move3, m.Move4];
}
