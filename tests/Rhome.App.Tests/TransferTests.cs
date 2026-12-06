using PKHeX.Core;
using Rhome.Core;

namespace Rhome.App.Tests;

/// <summary>Moving Pokémon between saves and the bank from the split view (issue #45), on real files.</summary>
public sealed class TransferTests : IDisposable
{
    static readonly DateTimeOffset Now = new(2026, 11, 11, 18, 0, 0, TimeSpan.Zero);

    readonly string root = Directory.CreateTempSubdirectory("rhome-test-").FullName;
    readonly FakePlatform platform;
    MySaves saves = null!;

    public TransferTests() => platform = new FakePlatform(Path.Combine(root, "app"));

    public void Dispose() => Directory.Delete(root, recursive: true);

    static KnownEmulator MelonDS => KnownEmulators.Find("melonds")!;
    static KnownEmulator RetroArch => KnownEmulators.Find("retroarch")!;

    static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", name + ".sav"));

    string PlatinumPath => Path.Combine(root, "melonds", "Platinum.sav");
    string EmeraldPath => Path.Combine(root, "retroarch", "mGBA", "Emerald.srm");

    /// <summary>melonDS with Platinum and RetroArch with Emerald, set up and scanned.</summary>
    async Task<PendingChanges> Start()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(EmeraldPath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(PlatinumPath)!);
        File.WriteAllBytes(PlatinumPath, Fixture("platinum-us"));
        File.WriteAllBytes(EmeraldPath, Fixture("emerald"));
        var setup = new Setup(platform);
        platform.NextPick = new PickedLocation(Path.Combine(root, "melonds"), "melonds");
        await setup.GiveAccessAsync(MelonDS, MelonDS.Folder("app")!);
        platform.NextPick = new PickedLocation(Path.Combine(root, "retroarch"), "retroarch");
        await setup.GiveAccessAsync(RetroArch, RetroArch.Folder("saves")!);
        saves = new MySaves(setup, platform.Storage);
        saves.Scan(Now);
        return new PendingChanges(platform.Storage);
    }

    OpenedSave Opened(GameVersion game) => saves.Open(saves.Games.Single(g => g.Save.Game == game));

    static SaveFile Read(string path) => SaveDetector.Detect(File.ReadAllBytes(path))!.Save;

    [Fact]
    public async Task A_save_seen_for_the_first_time_joins_the_bank_only_with_a_saved_change()
    {
        var pending = await Start();

        var platinum = pending.Open(Opened(GameVersion.Pt));
        Assert.Empty(pending.Bank.Saves);
        Assert.Equal(platinum, pending.Open(Opened(GameVersion.Pt))); // the same save again

        Assert.True(pending.Stage(new ImportChange(platinum, new SaveSlot(1, 1), new BankSlot(1, 1), NewId: Guid.NewGuid()), Now).Succeeded);
        Assert.Equal($"Platinum ({Read(PlatinumPath).OT})", Assert.Single(pending.Bank.Saves).DisplayName);
        Assert.False(platform.Storage.BankFile.Exists);

        Assert.True(pending.Save(Now).Written);
        var stored = Assert.Single(platform.Storage.Bank.Load().Saves);
        Assert.Equal(platinum, stored.Id);
        Assert.Equal(SaveHash.Of(File.ReadAllBytes(PlatinumPath)), stored.LastSeenHash);
    }

    [Fact]
    public async Task One_save_moves_a_pokemon_from_one_game_through_the_bank_into_another()
    {
        var pending = await Start();
        var platinum = pending.Open(Opened(GameVersion.Pt));
        var emerald = pending.Open(Opened(GameVersion.E));
        var kirlia = Guid.NewGuid();

        Assert.True(pending.Stage(new ImportChange(platinum, new SaveSlot(null, 1), new BankSlot(1, 1), NewId: kirlia), Now).Succeeded);
        Assert.Equal(5, pending.Save(platinum).PartyCount); // shown as the changes leave it
        Assert.True(pending.Stage(new WithdrawChange(kirlia, emerald, new SaveSlot(1, 2)), Now).Succeeded);
        Assert.Equal((ushort)Species.Kirlia, pending.Save(emerald).GetBoxSlotAtIndex(1).Species);
        Assert.Equal((ushort)Species.Kirlia, Read(PlatinumPath).GetPartySlotAtIndex(0).Species); // nothing written yet

        var result = pending.Save(Now);

        Assert.True(result.Written, result.Refusal);
        Assert.True(pending.IsEmpty);
        Assert.Equal(5, Read(PlatinumPath).PartyCount);
        Assert.Equal((ushort)Species.Kirlia, Read(EmeraldPath).GetBoxSlotAtIndex(1).Species);
        var bank = platform.Storage.Bank.Load();
        Assert.Equal(2, bank.Saves.Count);
        Assert.Equal(new CheckOut(emerald, new SaveSlot(1, 2)), Assert.Single(bank.Pokemon).CheckedOut);
        Assert.Equal(2, Directory.GetDirectories(Path.Combine(platform.Storage.Backups.Root, "saves")).Length);
    }

    [Fact]
    public async Task After_saving_the_next_changes_start_from_the_saves_as_written()
    {
        var pending = await Start();
        var platinum = pending.Open(Opened(GameVersion.Pt));
        pending.Stage(new ImportChange(platinum, new SaveSlot(1, 1), new BankSlot(1, 1), NewId: Guid.NewGuid()), Now);
        pending.Save(Now);

        Assert.True(pending.Stage(new ImportChange(platinum, new SaveSlot(1, 2), new BankSlot(1, 2), NewId: Guid.NewGuid()), Now).Succeeded);
        Assert.True(pending.Save(Now).Written);

        Assert.Equal(2, platform.Storage.Bank.Load().Pokemon.Count);
        Assert.Equal(0, Read(PlatinumPath).GetBoxSlotAtIndex(0).Species);
        Assert.Equal(0, Read(PlatinumPath).GetBoxSlotAtIndex(1).Species);
    }

    [Fact]
    public async Task A_pokemon_too_new_for_the_game_is_refused_and_not_staged()
    {
        var pending = await Start();
        var platinum = pending.Open(Opened(GameVersion.Pt));
        var emerald = pending.Open(Opened(GameVersion.E));
        var buneary = Guid.NewGuid(); // first seen in Gen 4: no place in Emerald
        pending.Stage(new ImportChange(platinum, new SaveSlot(1, 1), new BankSlot(1, 1), NewId: buneary), Now);

        var result = pending.Stage(new WithdrawChange(buneary, emerald, new SaveSlot(1, 2)), Now);

        Assert.False(result.Succeeded);
        Assert.Contains("Buneary", result.Refusal, StringComparison.Ordinal);
        Assert.Single(pending.Outcomes);
    }

    [Fact]
    public async Task A_save_played_while_changes_to_it_were_pending_is_refused()
    {
        var pending = await Start();
        var platinum = pending.Open(Opened(GameVersion.Pt));
        pending.Stage(new ImportChange(platinum, new SaveSlot(1, 1), new BankSlot(1, 1), NewId: Guid.NewGuid()), Now);

        var played = Read(PlatinumPath);
        played.Money += 1; // a sound save that differs: one that's damaged doesn't even open from My saves (issue #145)
        File.WriteAllBytes(PlatinumPath, played.Write().ToArray());
        File.SetLastWriteTimeUtc(PlatinumPath, DateTime.UtcNow.AddMinutes(5));

        var result = pending.Save(Now);
        Assert.False(result.Written);
        Assert.Contains("changed since it was opened", result.Refusal, StringComparison.Ordinal);
        Assert.False(pending.IsEmpty); // nothing lost
        var ex = Assert.Throws<InvalidOperationException>(() => pending.Open(Opened(GameVersion.Pt)));
        Assert.Contains("changed on disk while changes to it were pending", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_damaged_save_is_refused_when_it_is_opened_and_left_alone()
    {
        // Issue #55: refused with the reason before any change is staged, and never written. Since issue #145 My saves
        // refuses a save it knows is damaged first; this is the last line of defence, for one that went bad after My
        // saves checked it (the emulator wrote it between the check and the read).
        var pending = await Start();
        var damaged = Fixture("platinum-us").Select((b, i) => i == 0x100 ? (byte)(b ^ 1) : b).ToArray();
        var sound = Opened(GameVersion.Pt);
        File.WriteAllBytes(PlatinumPath, damaged);
        File.SetLastWriteTimeUtc(PlatinumPath, DateTime.UtcNow.AddMinutes(5));

        var opened = sound with { Save = SaveDetector.Detect(damaged)!, Bytes = damaged };
        var ex = Assert.Throws<InvalidOperationException>(() => pending.Open(opened));

        Assert.Equal($"Platinum ({opened.Save.Trainer}) fails its own checksums, so it may be damaged, and the game may not load it. " +
                     "rhome won't move Pokémon in or out of it.", ex.Message);
        Assert.Equal(damaged, File.ReadAllBytes(PlatinumPath));
        Assert.True(pending.IsEmpty);
    }

    [Fact]
    public async Task Two_bank_saves_with_the_same_game_and_trainer_cant_be_told_apart()
    {
        var pending = await Start();
        var detected = Opened(GameVersion.Pt).Save;
        var trainer = new TrainerInfo(detected.Trainer, detected.Save.TID16, detected.Save.SID16);
        var bank = new Bank();
        bank.Saves.Add(new BankSave(Guid.NewGuid(), detected.Game, trainer, "Platinum (Thor)", null));
        bank.Saves.Add(new BankSave(Guid.NewGuid(), detected.Game, trainer, "Platinum (PC)", null));
        platform.Storage.Bank.Save(bank);

        var ex = Assert.Throws<InvalidOperationException>(() => new PendingChanges(platform.Storage).Open(Opened(GameVersion.Pt)));

        Assert.Contains("can't tell which one", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_save_the_bank_knows_is_matched_by_game_and_trainer()
    {
        var pending = await Start();
        var detected = Opened(GameVersion.Pt).Save;
        var known = new BankSave(Guid.NewGuid(), detected.Game, new TrainerInfo(detected.Trainer, detected.Save.TID16, detected.Save.SID16), "Platinum", null);
        var bank = new Bank();
        bank.Saves.Add(known);
        platform.Storage.Bank.Save(bank);

        Assert.Equal(known.Id, new PendingChanges(platform.Storage).Open(Opened(GameVersion.Pt)));
    }

    [Fact]
    public async Task A_withdraw_back_into_a_game_can_take_the_moves_it_had_there()
    {
        var pending = await Start();
        var platinum = pending.Open(Opened(GameVersion.Pt));
        var emerald = pending.Open(Opened(GameVersion.E));
        var kirlia = Guid.NewGuid();

        // Platinum → Emerald, where Kirlia loses Lucky Chant; then back to the bank.
        pending.Stage(new ImportChange(platinum, new SaveSlot(null, 1), new BankSlot(1, 1), NewId: kirlia), Now);
        pending.Stage(new WithdrawChange(kirlia, emerald, new SaveSlot(1, 2)), Now);
        Assert.Contains("Gen 4 moves", pending.Outcomes[1].Kept, StringComparison.Ordinal);
        Assert.True(pending.Save(Now).Written);
        Assert.True(pending.Stage(new ImportChange(emerald, new SaveSlot(1, 2)), Now.AddHours(1)).Succeeded);
        Assert.True(pending.Save(Now.AddHours(1)).Written);

        // Into Platinum: both movesets are offered, and the newest is the default.
        var staged = pending.Stage(new WithdrawChange(kirlia, platinum), Now.AddHours(2));
        Assert.True(staged.Succeeded, staged.Refusal);
        var offered = Assert.Single(pending.Outcomes);
        Assert.NotNull(offered.Movesets?.LastInThisGame);
        Assert.DoesNotContain((ushort)Move.LuckyChant, new[] { offered.Movesets!.Newest.Move1, offered.Movesets.Newest.Move2, offered.Movesets.Newest.Move3, offered.Movesets.Newest.Move4 });

        Assert.Null(pending.ChooseMoves(0, MovesetChoice.LastInThisGame, Now.AddHours(2)));

        var chosen = Assert.Single(pending.Outcomes);
        Assert.Equal(MovesetChoice.LastInThisGame, Assert.IsType<WithdrawChange>(chosen.Change).Moves);
        Assert.DoesNotContain(chosen.Notes, n => n.Field == ChangedField.Moves);
        Assert.True(pending.Save(Now.AddHours(2)).Written);
        var slot = Assert.IsType<CheckOut>(Assert.Single(platform.Storage.Bank.Load().Pokemon).CheckedOut).Slot;
        var home = Read(PlatinumPath).GetBoxSlotAtIndex((slot.Box!.Value - 1) * 30 + slot.Slot - 1);
        Assert.Equal(offered.Movesets!.LastInThisGame, Rhome.Core.Moveset.Of(home));
        Assert.Contains((ushort)Move.LuckyChant, home.Moves);
    }

    [Fact]
    public async Task A_change_a_later_one_needs_cant_be_undone_on_its_own()
    {
        var pending = await Start();
        var platinum = pending.Open(Opened(GameVersion.Pt));
        var emerald = pending.Open(Opened(GameVersion.E));
        var kirlia = Guid.NewGuid();
        pending.Stage(new ImportChange(platinum, new SaveSlot(null, 1), new BankSlot(1, 1), NewId: kirlia), Now);
        pending.Stage(new ImportChange(platinum, new SaveSlot(1, 1), new BankSlot(1, 2), NewId: Guid.NewGuid()), Now);
        pending.Stage(new WithdrawChange(kirlia, emerald, new SaveSlot(1, 2)), Now);

        var refusal = pending.Undo(0, Now); // the withdraw needs Kirlia in the bank

        Assert.StartsWith("Can't undo that on its own", refusal, StringComparison.Ordinal);
        Assert.Equal(3, pending.Outcomes.Count);

        Assert.Null(pending.Undo(1, Now)); // the other import can go
        Assert.Equal([typeof(ImportChange), typeof(WithdrawChange)], pending.Outcomes.Select(o => o.Change.GetType()));
        Assert.Null(pending.Bank.At(new BankSlot(1, 2)));
        Assert.NotEqual(0, pending.Save(platinum).GetBoxSlotAtIndex(0).Species); // back in Platinum's box, as the changes leave it
    }

    /// <summary>Kirlia from Platinum's party, saved out into Emerald's box 1 slot 2.</summary>
    async Task<(PendingChanges Pending, Guid Emerald, BankPokemon Kirlia)> KirliaOutInEmerald()
    {
        var pending = await Start();
        var platinum = pending.Open(Opened(GameVersion.Pt));
        var emerald = pending.Open(Opened(GameVersion.E));
        var kirlia = Guid.NewGuid();
        pending.Stage(new ImportChange(platinum, new SaveSlot(null, 1), new BankSlot(1, 1), NewId: kirlia), Now);
        pending.Stage(new WithdrawChange(kirlia, emerald, new SaveSlot(1, 2)), Now);
        Assert.True(pending.Save(Now).Written);
        return (pending, emerald, pending.Bank.Pokemon.Single(p => p.Id == kirlia));
    }

    [Fact]
    public async Task A_pokemon_coming_back_unmistakably_goes_back_to_its_place_wherever_it_was_dropped()
    {
        var (pending, emerald, kirlia) = await KirliaOutInEmerald();

        var staged = pending.Stage(new ImportChange(emerald, new SaveSlot(1, 2), new BankSlot(2, 5), NewId: Guid.NewGuid()), Now.AddHours(1));

        Assert.True(staged.Succeeded, staged.Refusal);
        Assert.Empty(staged.Candidates);
        var outcome = Assert.Single(pending.Outcomes);
        Assert.True(outcome.Returned);
        Assert.Equal(kirlia.Id, Assert.Single(pending.Bank.Pokemon).Id);
        Assert.True(pending.Bank.Pokemon[0].IsInBank);
        Assert.Null(pending.Bank.At(new BankSlot(2, 5)));
        var line = Assert.Single(PendingView.Lines(pending));
        Assert.EndsWith("→ back to its place, Bank Box 1", line.Route, StringComparison.Ordinal);
        Assert.Equal([new BankSlot(1, 1)], PendingView.ArrivingInBank(pending));
    }

    [Fact]
    public async Task A_placeholder_whose_pokemon_left_its_save_is_cleared_through_Save_and_the_bank_backup_keeps_it()
    {
        var (pending, emerald, kirlia) = await KirliaOutInEmerald();
        Assert.Equal(PlaceholderState.Out, Placeholders.InSave(pending.Bank, kirlia, emerald, pending.Save(emerald))?.State);

        // In the game, Kirlia leaves the box, and so does the older copy of it the fixture holds in box 1 slot 1 (with the
        // same IDs, it would keep the placeholder from being stale); the save is opened again.
        var save = Read(EmeraldPath);
        save.SetBoxSlotAtIndex(save.BlankPKM, 0, EntityImportSettings.None);
        save.SetBoxSlotAtIndex(save.BlankPKM, 1, EntityImportSettings.None);
        File.WriteAllBytes(EmeraldPath, save.Write().ToArray());
        File.SetLastWriteTimeUtc(EmeraldPath, DateTime.UtcNow.AddMinutes(5));
        Assert.Equal(emerald, pending.Open(Opened(GameVersion.E)));
        var status = Placeholders.InSave(pending.Bank, kirlia, emerald, pending.Save(emerald));
        Assert.Equal(PlaceholderState.LeftSave, status?.State);
        var emeraldBytes = File.ReadAllBytes(EmeraldPath);

        Assert.True(pending.Stage(new ClearPlaceholderChange(kirlia.Id), Now.AddHours(1)).Succeeded);

        Assert.Empty(pending.Bank.Pokemon); // shown as the changes leave it
        Assert.Equal(new PendingLine("Kirlia · Lv20", "Placeholder cleared · Bank Box 1", PendingDirection.InBank, 0), Assert.Single(PendingView.Lines(pending)));
        Assert.Equal([new BankSlot(1, 1)], PendingView.ClearedInBank(pending));
        Assert.Single(platform.Storage.Bank.Load().Pokemon); // nothing written yet

        Assert.True(pending.Save(Now.AddHours(1)).Written);

        Assert.Empty(platform.Storage.Bank.Load().Pokemon);
        Assert.Equal(emeraldBytes, File.ReadAllBytes(EmeraldPath)); // no save is touched
        Assert.Contains(platform.Storage.Backups.BankBackups(), path =>
        {
            using var stream = File.OpenRead(path);
            return BankJson.Read(stream).Pokemon.SingleOrDefault(p => p.Id == kirlia.Id) is { IsInBank: false } kept
                   && kept.Snapshots.Count == kirlia.Snapshots.Count;
        });
    }

    [Fact]
    public async Task A_placeholder_whose_save_is_gone_from_My_saves_is_stale()
    {
        var (pending, _, kirlia) = await KirliaOutInEmerald();
        Assert.Equal(PlaceholderState.Out, Placeholders.InMySaves(pending.Bank, kirlia, saves)?.State);

        File.Delete(EmeraldPath);
        saves.Check();

        Assert.Equal(PlaceholderState.SaveGone, Placeholders.InMySaves(pending.Bank, kirlia, saves)?.State);
    }

    /// <summary>An import (issue #53) may know an opened save by another ID: the save is matched to it from then on.</summary>
    [Fact]
    public async Task After_an_import_a_save_is_matched_to_the_imported_banks_record()
    {
        var pending = await Start();
        var before = pending.Open(Opened(GameVersion.Pt)); // known for this session only, until a change is saved
        var save = Read(PlatinumPath);
        var record = new BankSave(Guid.NewGuid(), SaveDetector.GameOf(save), new TrainerInfo(save.OT, save.TID16, save.SID16),
            "Platinum on the computer", null);
        var bank = new Bank();
        bank.Saves.Add(record);
        platform.NextRead = new ReadFile("bank.json", BankJson.ToBytes(bank));
        var files = new BankFiles(platform, pending);

        files.Import((await files.PickImportAsync()).Import!, Now);

        Assert.NotEqual(before, record.Id);
        Assert.Equal(record.Id, pending.Open(Opened(GameVersion.Pt)));
        Assert.Equal(record, Assert.Single(pending.Bank.Saves));
    }
}
