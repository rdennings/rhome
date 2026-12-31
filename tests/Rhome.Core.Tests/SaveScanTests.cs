using PKHeX.Core;

namespace Rhome.Core.Tests;

/// <summary>The scan of granted folders in first-run setup (issue #42).</summary>
public sealed class SaveScanTests
{
    static readonly DateTimeOffset Day = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);

    static KnownEmulator MelonDS => KnownEmulators.Find("melonds")!;
    static KnownEmulator RetroArch => KnownEmulators.Find("retroarch")!;

    static ScanFolder Folder(KnownEmulator emulator, string key, MemoryFolder access) =>
        new(emulator, emulator.Folder(key)!, access);

    [Fact]
    public void Saves_are_found_and_identified_from_their_bytes()
    {
        var saves = new MemoryFolder("saves")
            .Add("mGBA/Pokemon Emerald.srm", Fixtures.Bytes("emerald"))
            .Add("mGBA/Pokemon Emerald.state", Fixtures.Bytes("emerald")) // not a save name: not even read
            .Add("readme.txt", [1, 2, 3]);

        var result = SaveScan.Run([Folder(RetroArch, "saves", saves)]);

        var game = Assert.Single(result.Games);
        Assert.Equal(GameVersion.E, game.Save.Game);
        Assert.Equal("mGBA/Pokemon Emerald.srm", game.Loaded.Entry.RelativePath);
        Assert.Equal(LoadCertainty.OnlyCopy, game.Certainty);
        Assert.Equal(["mGBA/Pokemon Emerald.srm"], saves.Opened);

        var report = Assert.Single(result.Folders);
        Assert.Equal(FolderScanState.Scanned, report.State);
        Assert.Equal((3, 1), (report.Files, report.Saves));
    }

    [Fact]
    public void Play_time_and_trainer_come_from_the_save()
    {
        var detected = SaveDetector.Detect(Fixtures.Bytes("platinum-us"))!;
        var saves = new MemoryFolder("saves").Add("Platinum.sav", Fixtures.Bytes("platinum-us"));

        var game = Assert.Single(SaveScan.Run([Folder(MelonDS, "app", saves)]).Games);

        Assert.Equal(detected.Trainer, game.Save.Trainer);
        Assert.Equal($"{detected.Save.PlayedHours}:{detected.Save.PlayedMinutes:00}", game.Save.PlayTime);
        Assert.True(game.Save.IsSupported);
    }

    [Fact]
    public void An_empty_copy_next_to_the_rom_is_the_one_melonds_loads()
    {
        // What Spike B found on the Thor: White's real save in melonDS's own folder, and an empty one next to the ROM,
        // which is the file melonDS loads.
        var app = new MemoryFolder("app").Add("Pokemon White.sav", Fixtures.Bytes("white"), Day.AddDays(-2));
        var roms = new MemoryFolder("roms").Add("Pokemon White.sav", [], Day).Add("Pokemon White.nds", new byte[4096]);

        var result = SaveScan.Run([Folder(MelonDS, "app", app), Folder(MelonDS, "roms", roms)]);

        var game = Assert.Single(result.Games);
        Assert.Equal(GameVersion.W, game.Save.Game);
        Assert.Equal(2, game.Copies.Count);
        Assert.Same(roms, game.Loaded.Where.Access);
        Assert.Equal(LoadCertainty.Known, game.Certainty);
        Assert.True(game.LoadedCopyIsNotASave);
    }

    [Fact]
    public void Files_that_arent_pokemon_saves_are_left_out()
    {
        var saves = new MemoryFolder("saves")
            .Add("Zelda.sav", new byte[0x20000])
            .Add("Empty.sav", []);

        var result = SaveScan.Run([Folder(MelonDS, "app", saves)]);

        Assert.Empty(result.Games);
        Assert.Equal(0, Assert.Single(result.Folders).Saves);
    }

    [Fact]
    public void Only_files_that_should_be_pokemon_saves_are_reported_unreadable()
    {
        // Issue #158: an emulator's folder is full of other games' saves, which rhome has nothing to say about.
        var saves = new MemoryFolder("saves")
            .Add("mGBA/Pokemon - Emerald Version (U).srm", Fixtures.Bytes("emerald")[..100_000])
            .Add("mGBA/Pokemon Ruby.srm", new byte[0x20000])
            .Add("mGBA/Pokemon Sapphire.srm", []) // not saved yet
            .Add("mGBA/Pokemon Pinball - Ruby & Sapphire (USA).srm", new byte[0x20000])
            .Add("mGBA/Zelda.srm", new byte[0x20000]);
        var picked = new MemoryFolder("mine.bin").Add("mine.bin", [1, 2, 3]);

        var result = SaveScan.Run([Folder(RetroArch, "saves", saves), new ScanFolder(null, null, picked)]);

        Assert.Empty(result.Games);
        Assert.Equal(["mine", "Pokemon - Emerald Version (U)", "Pokemon Ruby"], result.Unreadable.Select(f => f.Title));
        Assert.StartsWith("is 100,000 bytes", result.Unreadable[1].Unreadable, StringComparison.Ordinal);
        Assert.StartsWith("isn't a save rhome recognizes", result.Unreadable[2].Unreadable, StringComparison.Ordinal);
        Assert.DoesNotContain("mGBA/Pokemon - Emerald Version (U).srm", saves.Opened); // the wrong size: not even read
    }

    [Fact]
    public void Only_folders_as_deep_as_the_emulator_keeps_saves_are_used()
    {
        var saves = new MemoryFolder("app").Add("old/Platinum.sav", Fixtures.Bytes("platinum-us"));

        Assert.Empty(SaveScan.Run([Folder(MelonDS, "app", saves)]).Games);
    }

    [Fact]
    public void A_folder_that_cant_be_reached_is_reported_and_the_rest_still_scanned()
    {
        var gone = new MemoryFolder("roms") { Available = false };
        var broken = new MemoryFolder("saves") { ListFails = new UnauthorizedAccessException("access revoked") };
        var app = new MemoryFolder("app").Add("Platinum.sav", Fixtures.Bytes("platinum-us"));

        var result = SaveScan.Run([Folder(MelonDS, "roms", gone), Folder(RetroArch, "saves", broken), Folder(MelonDS, "app", app)]);

        Assert.Equal([FolderScanState.Unreachable, FolderScanState.Failed, FolderScanState.Scanned], result.Folders.Select(f => f.State));
        Assert.Equal("access revoked", result.Folders[1].Error);
        Assert.Single(result.Games);
    }

    [Fact]
    public void A_file_that_cant_be_read_is_a_problem_not_a_failure()
    {
        var saves = new MemoryFolder("app")
            .Add("Platinum.sav", Fixtures.Bytes("platinum-us"))
            .Add("White.sav", Fixtures.Bytes("white"));
        saves.ReadFails["White.sav"] = new IOException("I/O error");

        var result = SaveScan.Run([Folder(MelonDS, "app", saves)]);

        Assert.Equal(GameVersion.Pt, Assert.Single(result.Games).Save.Game);
        Assert.Contains("White.sav", Assert.Single(result.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public void A_save_picked_by_hand_is_a_game_of_its_own_whatever_its_name()
    {
        var picked = new MemoryFolder("Download/backup.bin").Add("backup.bin", Fixtures.Bytes("emerald"));

        var result = SaveScan.Run([new ScanFolder(null, null, picked)]);

        var game = Assert.Single(result.Games);
        Assert.Equal(GameVersion.E, game.Save.Game);
        Assert.Equal("Download/backup.bin", game.Loaded.Where.Name);
    }

    [Fact]
    public void Games_are_listed_by_generation()
    {
        var saves = new MemoryFolder("app")
            .Add("White.sav", Fixtures.Bytes("white"))
            .Add("Platinum.sav", Fixtures.Bytes("platinum-us"));
        var srm = new MemoryFolder("saves").Add("Emerald.srm", Fixtures.Bytes("emerald"));

        var result = SaveScan.Run([Folder(MelonDS, "app", saves), Folder(RetroArch, "saves", srm)]);

        Assert.Equal([GameVersion.E, GameVersion.Pt, GameVersion.W], result.Games.Select(g => g.Save.Game));
    }

    [Fact]
    public void A_damaged_save_is_listed_and_marked_with_the_reason()
    {
        // Issue #145: listed, so it's not a mystery, but marked, with the same reason a refusal to open it gives.
        var damaged = Fixtures.FailingChecksums("platinum-us");
        var padded = Fixtures.Bytes("emerald").Concat(new byte[0x10]).ToArray(); // PKHeX reads it; rhome won't write it
        var saves = new MemoryFolder("app")
            .Add("Platinum.sav", damaged.ToArray())
            .Add("White.sav", Fixtures.Bytes("white"));
        var srm = new MemoryFolder("saves").Add("Emerald.srm", padded);

        var result = SaveScan.Run([Folder(MelonDS, "app", saves), Folder(RetroArch, "saves", srm)]);

        Assert.Equal([GameVersion.E, GameVersion.Pt, GameVersion.W], result.Games.Select(g => g.Save.Game));
        Assert.Equal(SaveIntegrity.Check(padded).Problem, result.Games[0].Damage);
        Assert.Equal(SaveIntegrity.Check(damaged).Problem, result.Games[1].Damage);
        Assert.StartsWith("fails its own checksums", result.Games[1].Damage, StringComparison.Ordinal);
        Assert.Null(result.Games[2].Damage);
        Assert.All(result.Games, g => Assert.True(g.Save.Checked));
        Assert.Empty(result.Problems); // damage isn't a read problem
        Assert.Equal(damaged, saves.Read("Platinum.sav")); // read, never changed
    }

    [Theory]
    [MemberData(nameof(ChangesetTests.AllFixtures), MemberType = typeof(ChangesetTests))]
    public void Every_fixture_is_listed_as_sound(string fixture)
    {
        var saves = new MemoryFolder("saves").Add("save.srm", Fixtures.Bytes(fixture));

        var game = Assert.Single(SaveScan.Run([new ScanFolder(null, null, saves)]).Games);

        Assert.Null(game.Damage);
        Assert.True(game.Save.Checked);
    }
}

/// <summary>A folder of saves in memory. File IDs are their relative paths.</summary>
sealed class MemoryFolder(string name) : ISaveFolder
{
    readonly SortedDictionary<string, (byte[] Bytes, DateTimeOffset Modified)> files = new(StringComparer.Ordinal);

    public bool Available { get; set; } = true;
    public Exception? ListFails { get; set; }
    public Dictionary<string, Exception> ReadFails { get; } = [];
    public List<string> Opened { get; } = [];

    public string DisplayName => name;

    public MemoryFolder Add(string path, byte[] bytes, DateTimeOffset? modified = null)
    {
        files[path] = (bytes, modified ?? DateTimeOffset.UnixEpoch);
        return this;
    }

    public Exception? StatFails { get; set; }
    public int AvailableChecks { get; set; }

    public bool IsAvailable()
    {
        AvailableChecks++;
        return Available;
    }

    /// <summary>How many times the folder was listed: the launch check must never list.</summary>
    public int Listed { get; private set; }

    public MemoryFolder Remove(string path)
    {
        files.Remove(path);
        return this;
    }

    public FileStamp? Stat(string id)
    {
        if (StatFails is { } e)
            throw e;
        return files.TryGetValue(id, out var f) ? new FileStamp(f.Bytes.Length, f.Modified) : null;
    }

    public IReadOnlyList<FolderEntry> List(int maxDepth)
    {
        Listed++;
        if (ListFails is { } e)
            throw e;
        return files
            .Where(f => f.Key.Count(c => c == '/') <= maxDepth)
            .Select(f => new FolderEntry(f.Key, f.Key, f.Value.Bytes.Length, f.Value.Modified))
            .ToList();
    }

    public ISaveLocation Open(string id)
    {
        Opened.Add(id);
        if (ReadFails.TryGetValue(id, out var e))
            throw e;
        return new MemorySave(files[id].Bytes);
    }

    /// <summary>A file's bytes as they are now, without counting as an open.</summary>
    public byte[] Read(string id) => files[id].Bytes;
}
