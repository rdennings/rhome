using System.Text.Json.Nodes;
using PKHeX.Core;
using Rhome.Core;
using Rhome.FileSystem;

namespace Rhome.App.Tests;

/// <summary>My saves (issue #43): the stored list, the launch check, Scan now and opening a save, on real folders.</summary>
public sealed class MySavesTests : IDisposable
{
    static readonly DateTime Day = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);

    readonly string root = Directory.CreateTempSubdirectory("rhome-test-").FullName;
    readonly FakePlatform platform;

    public MySavesTests()
    {
        platform = new FakePlatform(Path.Combine(root, "app"));
        platform.Storage.SaveSettings(new AppSettings(ReadGen4: true, ReadGen5: true)); // the DS games are a beta feature
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    static KnownEmulator MelonDS => KnownEmulators.Find("melonds")!;
    static KnownEmulator RetroArch => KnownEmulators.Find("retroarch")!;

    static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", name + ".sav"));

    /// <summary>Writes a save at a set time, so a change is seen whatever the file system's clock resolution.</summary>
    string Put(string folder, string file, byte[] bytes, DateTime when)
    {
        var path = Path.Combine(root, folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, when);
        return path;
    }

    async Task<Setup> SetUp(params (KnownEmulator Emulator, string Folder, string Path)[] folders)
    {
        var setup = new Setup(platform);
        foreach (var (emulator, key, path) in folders)
        {
            Directory.CreateDirectory(Path.Combine(root, path));
            platform.NextPick = new PickedLocation(Path.Combine(root, path), path);
            await setup.GiveAccessAsync(emulator, emulator.Folder(key)!);
        }
        return setup;
    }

    /// <summary>The app starting again: everything read back from app storage.</summary>
    MySaves Restart() => new(new Setup(platform), platform.Storage);

    [Fact]
    public async Task A_scan_is_kept_so_the_next_launch_knows_the_saves_without_scanning()
    {
        Put("melonds", "Platinum.sav", Fixture("platinum-us"), Day);
        Put("retroarch", "mGBA/Emerald.srm", Fixture("emerald"), Day);
        var saves = new MySaves(await SetUp((MelonDS, "app", "melonds"), (RetroArch, "saves", "retroarch")), platform.Storage);
        Assert.Null(saves.ScannedAt);

        saves.Scan(new DateTimeOffset(Day));

        var again = Restart();
        Assert.Equal(new DateTimeOffset(Day), again.ScannedAt);
        Assert.Equal([GameVersion.E, GameVersion.Pt], again.Games.Select(g => g.Save.Game));
        Assert.True(again.Setup.State.Done);
    }

    [Fact]
    public async Task The_launch_check_reads_a_changed_save_again_and_keeps_it()
    {
        var path = Put("melonds", "Platinum.sav", Fixture("platinum-us"), Day);
        new MySaves(await SetUp((MelonDS, "app", "melonds")), platform.Storage).Scan(DateTimeOffset.Now);
        Put("melonds", "Platinum.sav", Fixture("platinum-eu"), Day.AddHours(1));

        var result = Restart().Check();

        Assert.Equal(path, Assert.Single(result.In(SaveChange.Changed)).Entry.Id);
        var trainer = SaveDetector.Detect(Fixture("platinum-eu"))!.Trainer;
        Assert.Equal(trainer, Assert.Single(Restart().Games).Save.Trainer); // stored, not just shown
    }

    [Fact]
    public async Task The_launch_check_forgets_a_save_that_went()
    {
        Put("melonds", "Platinum.sav", Fixture("platinum-us"), Day);
        var white = Put("melonds", "White.sav", Fixture("white"), Day);
        new MySaves(await SetUp((MelonDS, "app", "melonds")), platform.Storage).Scan(DateTimeOffset.Now);
        File.Delete(white);

        var result = Restart().Check();

        Assert.Equal(white, Assert.Single(result.In(SaveChange.Gone)).Entry.Id);
        Assert.Equal(GameVersion.Pt, Assert.Single(Restart().Games).Save.Game);
    }

    [Fact]
    public async Task A_new_save_shows_up_with_scan_now_not_with_the_launch_check()
    {
        Put("melonds", "Platinum.sav", Fixture("platinum-us"), Day);
        var saves = new MySaves(await SetUp((MelonDS, "app", "melonds")), platform.Storage);
        saves.Scan(DateTimeOffset.Now);
        Put("melonds", "White.sav", Fixture("white"), Day);

        Assert.Single(saves.Check().Games);
        Assert.Equal(2, saves.Scan(DateTimeOffset.Now).Games.Count);
        Assert.Equal(2, Restart().Games.Count);
    }

    [Fact]
    public async Task Scan_now_keeps_the_saves_of_a_folder_it_cant_reach()
    {
        Put("melonds", "Platinum.sav", Fixture("platinum-us"), Day);
        Put("card", "mGBA/Emerald.srm", Fixture("emerald"), Day);
        var saves = new MySaves(await SetUp((MelonDS, "app", "melonds"), (RetroArch, "saves", "card")), platform.Storage);
        saves.Scan(DateTimeOffset.Now);
        Directory.Move(Path.Combine(root, "card"), Path.Combine(root, "card-out")); // SD card out

        var result = saves.Scan(DateTimeOffset.Now);

        Assert.Equal(GameVersion.Pt, Assert.Single(result.Games).Save.Game);
        Assert.Equal([GameVersion.E, GameVersion.Pt], saves.Games.Select(g => g.Save.Game));
        Assert.Equal(SaveChange.Unreachable, Restart().Check().Files.Single(f => f.File.Save!.Game == GameVersion.E).Change);
    }

    [Fact]
    public async Task Saves_of_a_folder_no_longer_set_up_are_forgotten()
    {
        Put("melonds", "Platinum.sav", Fixture("platinum-us"), Day);
        Put("retroarch", "mGBA/Emerald.srm", Fixture("emerald"), Day);
        var setup = await SetUp((MelonDS, "app", "melonds"), (RetroArch, "saves", "retroarch"));
        new MySaves(setup, platform.Storage).Scan(DateTimeOffset.Now);
        setup.Remove(setup.State.Sources.Single(s => s.Emulator == "retroarch"));

        var saves = Restart();
        saves.Check();

        Assert.Equal(GameVersion.Pt, Assert.Single(saves.Games).Save.Game);
        Assert.Single(Restart().Games);
    }

    [Fact]
    public async Task Opening_reads_the_save_as_it_is_on_disk_now()
    {
        Put("melonds", "Platinum.sav", Fixture("platinum-us"), Day);
        var saves = new MySaves(await SetUp((MelonDS, "app", "melonds")), platform.Storage);
        saves.Scan(DateTimeOffset.Now);
        var row = Assert.Single(saves.Games);

        var unchanged = saves.Open(row);
        Assert.False(unchanged.ReadAgain);
        Assert.Equal(Fixture("platinum-us"), unchanged.Bytes);

        Put("melonds", "Platinum.sav", Fixture("platinum-eu"), Day.AddHours(1)); // played since the list was drawn
        var opened = saves.Open(row);

        Assert.True(opened.ReadAgain);
        Assert.Equal(Fixture("platinum-eu"), opened.Bytes);
        Assert.Equal(opened.Save.Trainer, opened.Game.Save.Trainer);
        Assert.Equal(opened.Save.Trainer, Assert.Single(saves.Games).Save.Trainer);
        Assert.Equal(opened.Save.Trainer, Assert.Single(Restart().Games).Save.Trainer);
    }

    [Fact]
    public async Task A_save_that_went_doesnt_open()
    {
        var path = Put("melonds", "Platinum.sav", Fixture("platinum-us"), Day);
        var saves = new MySaves(await SetUp((MelonDS, "app", "melonds")), platform.Storage);
        saves.Scan(DateTimeOffset.Now);
        File.Delete(path);

        var ex = Assert.Throws<InvalidOperationException>(() => saves.Open(saves.Games.Single()));

        Assert.Contains("Scan now", ex.Message, StringComparison.Ordinal);
        Assert.Empty(saves.Games);
    }

    [Fact]
    public async Task An_empty_copy_the_emulator_loads_doesnt_open()
    {
        Put("melonds", "Pokemon White.sav", Fixture("white"), Day.AddDays(-2));
        Put("roms", "Pokemon White.sav", [], Day);
        var saves = new MySaves(await SetUp((MelonDS, "app", "melonds"), (MelonDS, "roms", "roms")), platform.Storage);
        saves.Scan(DateTimeOffset.Now);
        var game = Assert.Single(saves.Games);
        Assert.Equal(2, game.Copies.Count);

        var ex = Assert.Throws<InvalidOperationException>(() => saves.Open(game));

        Assert.Contains("isn't a save", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The fixture with one byte of a real edit (its money) and not the checksum that goes with it: still a save, so
    /// it's listed, but a damaged one. Made in memory, never stored.
    /// </summary>
    static byte[] Damaged(string name)
    {
        var original = Fixture(name);
        var save = SaveDetector.Detect(original)!.Save;
        save.Money += 1;
        var edited = save.Write().ToArray();
        var offset = Enumerable.Range(0, original.Length)
            .First(i => original[i] != edited[i] && Changed(original, i, edited[i]) is { } b && SaveDetector.Detect(b) is not null &&
                        SaveIntegrity.Check(b).Problem is { } p && p.StartsWith("fails its own checksums", StringComparison.Ordinal));
        return Changed(original, offset, edited[offset]);

        static byte[] Changed(byte[] bytes, int offset, byte value)
        {
            var copy = bytes.ToArray();
            copy[offset] = value;
            return copy;
        }
    }

    [Fact]
    public async Task A_damaged_save_is_marked_in_the_list_and_doesnt_open()
    {
        var damaged = Damaged("platinum-us");
        var path = Put("melonds", "Platinum.sav", damaged, Day);
        Put("melonds", "White.sav", Fixture("white"), Day);
        var saves = new MySaves(await SetUp((MelonDS, "app", "melonds")), platform.Storage);

        saves.Scan(DateTimeOffset.Now);

        Assert.Equal([GameVersion.Pt, GameVersion.W], saves.Games.Select(g => g.Save.Game));
        var (platinum, white) = (saves.Games[0], saves.Games[1]);
        Assert.Null(SaveText.Damaged(white));
        Assert.Equal("⚠ This save fails its own checksums, so it may be damaged, and the game may not load it. " +
                     "rhome won't open it to move Pokémon in or out.", SaveText.Damaged(platinum));
        Assert.NotNull(Restart().Games[0].Damage); // stored, so the next launch shows it without reading the save

        var ex = Assert.Throws<InvalidOperationException>(() => saves.Open(platinum));

        Assert.Equal($"{SaveText.Title(platinum)} fails its own checksums, so it may be damaged, and the game may not load it. " +
                     "rhome won't move Pokémon in or out of it.", ex.Message);
        Assert.Equal(damaged, File.ReadAllBytes(path)); // read-only: never written
        Assert.Equal(Day, File.GetLastWriteTimeUtc(path));
        Assert.Equal(Fixture("white"), saves.Open(white).Bytes); // the others still open
    }

    [Fact]
    public async Task A_damaged_save_the_game_wrote_again_isnt_marked_any_more_and_opens()
    {
        Put("melonds", "Platinum.sav", Damaged("platinum-us"), Day);
        var saves = new MySaves(await SetUp((MelonDS, "app", "melonds")), platform.Storage);
        saves.Scan(DateTimeOffset.Now);
        var marked = Assert.Single(saves.Games);
        Assert.NotNull(marked.Damage);
        Put("melonds", "Platinum.sav", Fixture("platinum-us"), Day.AddHours(1)); // played and saved since

        // Tapping the row drawn before the check: opening checks it again first.
        var opened = saves.Open(marked);

        Assert.True(opened.ReadAgain);
        Assert.Null(opened.Game.Damage);
        Assert.Null(Assert.Single(saves.Games).Damage);
        Assert.Equal(SaveChange.Same, Assert.Single(Restart().Check().Files).Change); // stored as sound
        Assert.Null(Assert.Single(Restart().Games).Damage);
    }

    [Fact]
    public async Task The_launch_check_marks_a_save_that_went_bad_and_unmarks_it_when_its_sound_again()
    {
        Put("melonds", "Platinum.sav", Fixture("platinum-us"), Day);
        new MySaves(await SetUp((MelonDS, "app", "melonds")), platform.Storage).Scan(DateTimeOffset.Now);

        Put("melonds", "Platinum.sav", Damaged("platinum-us"), Day.AddHours(1));
        var bad = Restart();
        Assert.Equal(SaveChange.Changed, Assert.Single(bad.Check().Files).Change);
        Assert.NotNull(Assert.Single(bad.Games).Damage);
        Assert.NotNull(Assert.Single(Restart().Games).Damage);

        Put("melonds", "Platinum.sav", Fixture("platinum-us"), Day.AddHours(2));
        var good = Restart();
        Assert.Equal(SaveChange.Changed, Assert.Single(good.Check().Files).Change);
        Assert.Null(Assert.Single(good.Games).Damage);
        Assert.Null(Assert.Single(Restart().Games).Damage);
    }

    [Fact]
    public async Task A_saves_file_from_before_damage_was_checked_still_loads_and_each_save_is_checked_once()
    {
        Put("melonds", "Platinum.sav", Damaged("platinum-us"), Day);
        Put("melonds", "White.sav", Fixture("white"), Day);
        new MySaves(await SetUp((MelonDS, "app", "melonds")), platform.Storage).Scan(new DateTimeOffset(Day));
        // saves.json as rhome wrote it before issue #145: no "damage" or "checked" on its saves.
        var json = JsonNode.Parse(File.ReadAllText(platform.Storage.SavesFile.Path))!;
        foreach (var save in json["files"]!.AsArray().Select(f => f!["save"]!.AsObject()))
        {
            Assert.True(save.Remove("damage"));
            Assert.True(save.Remove("checked"));
        }
        File.WriteAllText(platform.Storage.SavesFile.Path, json.ToJsonString());

        var old = Restart();
        Assert.Null(old.LoadProblem);
        Assert.Equal(new DateTimeOffset(Day), old.ScannedAt);
        Assert.All(old.Games, g => Assert.Null(g.Damage)); // not known yet

        var result = old.Check();

        Assert.All(result.Files, f => Assert.Equal(SaveChange.CheckedForDamage, f.Change));
        Assert.Equal([true, false], old.Games.Select(g => g.Damage is not null));
        var again = Restart();
        Assert.All(again.Check().Files, f => Assert.Equal(SaveChange.Same, f.Change)); // once only
        Assert.Equal([true, false], again.Games.Select(g => g.Damage is not null));
    }

    [Fact]
    public async Task Only_gen_3_saves_are_listed_until_a_beta_feature_is_turned_on()
    {
        platform.Storage.SaveSettings(new AppSettings());
        Put("melonds", "Platinum.sav", Fixture("platinum-us"), Day);
        Put("melonds", "White.sav", Fixture("white"), Day);
        Put("retroarch", "mGBA/Emerald.srm", Fixture("emerald"), Day);
        var saves = new MySaves(await SetUp((MelonDS, "app", "melonds"), (RetroArch, "saves", "retroarch")), platform.Storage);
        saves.Scan(DateTimeOffset.Now);

        Assert.Equal([GameVersion.E], saves.Games.Select(g => g.Save.Game));
        Assert.Equal(3, saves.AllGames.Count);
        saves.Check();
        Assert.Equal([GameVersion.E], Restart().Games.Select(g => g.Save.Game));
        var platinum = saves.AllGames.Single(g => g.Save.Game == GameVersion.Pt);
        Assert.Contains("Beta features", Assert.Throws<InvalidOperationException>(() => saves.Open(platinum)).Message, StringComparison.Ordinal);

        // No new scan needed, in this run or the next.
        platform.Storage.SaveSettings(new AppSettings(ReadGen4: true));
        Assert.Equal([GameVersion.E, GameVersion.Pt], saves.Games.Select(g => g.Save.Game));
        Assert.Equal([GameVersion.E, GameVersion.Pt], Restart().Games.Select(g => g.Save.Game));
        saves.Open(platinum);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a hack that keeps the official layout passes every check: only its name tells
    public async Task A_save_named_like_a_hack_isnt_called_the_official_game_and_doesnt_open(bool sound)
    {
        var bytes = sound ? Fixture("leafgreen") : Damaged("leafgreen");
        var path = Put("retroarch", "mGBA/Pokemon Unbound 2.1.0.srm", bytes, Day);
        var saves = new MySaves(await SetUp((RetroArch, "saves", "retroarch")), platform.Storage);
        saves.Scan(DateTimeOffset.Now);

        var hack = Assert.Single(saves.Games);
        Assert.Equal("Pokemon Unbound 2.1.0", SaveText.Title(hack));
        Assert.Equal("RetroArch · RetroArch's saves folder · mGBA/Pokemon Unbound 2.1.0.srm", SaveText.Detail(hack));
        Assert.Equal("⚠ This save looks like a ROM hack; rhome doesn't work with hacks yet.", SaveText.Warning(hack));
        Assert.StartsWith("not opened: ", SaveText.Trouble(hack.Loaded), StringComparison.Ordinal);
        var ex = Assert.Throws<InvalidOperationException>(() => saves.Open(hack));
        Assert.Equal("Pokemon Unbound 2.1.0 looks like a ROM hack; rhome doesn't work with hacks yet. " +
                     "rhome won't move Pokémon in or out of it.", ex.Message);
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task A_renamed_save_opens()
    {
        Put("retroarch", "mGBA/my run.srm", Fixture("leafgreen"), Day);
        var saves = new MySaves(await SetUp((RetroArch, "saves", "retroarch")), platform.Storage);
        saves.Scan(DateTimeOffset.Now);

        Assert.Null(SaveText.Warning(Assert.Single(saves.Games)));
        saves.Open(saves.Games[0]);
    }

    [Fact]
    public async Task A_known_save_that_cant_be_recognized_any_more_stays_listed_as_unreadable()
    {
        // Issue #158, with a name that says nothing, so only what it was tells.
        var path = Put("retroarch", "mGBA/my run.srm", Fixture("emerald"), Day);
        var saves = new MySaves(await SetUp((RetroArch, "saves", "retroarch")), platform.Storage);
        saves.Scan(DateTimeOffset.Now);
        var before = Assert.Single(saves.Games);
        var cut = Fixture("emerald")[..100_000];
        Put("retroarch", "mGBA/my run.srm", cut, Day.AddHours(1));

        var ex = Assert.Throws<InvalidOperationException>(() => saves.Open(before));
        Assert.StartsWith($"{SaveText.Title(before)} is 100,000 bytes, which isn't the size of a Pokémon save", ex.Message, StringComparison.Ordinal);

        foreach (var list in new[] { saves, Restart() })
        {
            Assert.Empty(list.Games);
            var file = Assert.Single(list.Unreadable);
            Assert.Equal(SaveText.Title(before), SaveText.Title(file));
            Assert.Equal("⚠ Unreadable: this file is 100,000 bytes, which isn't the size of a Pokémon save: it may be cut short, or have " +
                         "something added to the end. rhome won't open it or write to it.", SaveText.Warning(file));
        }
        saves.Scan(DateTimeOffset.Now);
        Assert.Equal(SaveText.Title(before), SaveText.Title(Assert.Single(saves.Unreadable)));
        Assert.Equal(cut, File.ReadAllBytes(path)); // never written
        Assert.Equal(Day.AddHours(1), File.GetLastWriteTimeUtc(path));

        Put("retroarch", "mGBA/my run.srm", Fixture("emerald"), Day.AddHours(2)); // restored
        saves.Check();
        Assert.Empty(saves.Unreadable);
        Assert.Single(saves.Games);
    }

    [Fact]
    public async Task An_unreadable_file_of_a_generation_thats_off_isnt_listed()
    {
        platform.Storage.SaveSettings(new AppSettings());
        Put("melonds", "Pokemon Platinum.sav", new byte[1000], Day);
        Put("retroarch", "mGBA/Pokemon Emerald.srm", new byte[1000], Day);
        var saves = new MySaves(await SetUp((MelonDS, "app", "melonds"), (RetroArch, "saves", "retroarch")), platform.Storage);
        saves.Scan(DateTimeOffset.Now);

        Assert.Equal("Pokemon Emerald", SaveText.Title(Assert.Single(saves.Unreadable)));
        platform.Storage.SaveSettings(new AppSettings(ReadGen4: true));
        Assert.Equal(2, saves.Unreadable.Count);
    }

    [Fact]
    public void A_broken_saves_file_starts_the_list_empty()
    {
        Directory.CreateDirectory(platform.Storage.Root);
        File.WriteAllText(platform.Storage.SavesFile.Path, "{ not json");

        var saves = Restart();

        Assert.Empty(saves.Games);
        Assert.Null(saves.ScannedAt);
        Assert.NotNull(saves.LoadProblem);
    }
}
