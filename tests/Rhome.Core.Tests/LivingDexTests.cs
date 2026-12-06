using PKHeX.Core;

namespace Rhome.Core.Tests;

/// <summary>The living dex (issue #52): owned or not per species, away copies still counting, and every copy listed.</summary>
public class LivingDexTests
{
    readonly TestBank test = new("emerald", "white");

    /// <summary>
    /// A bank record of <paramref name="species"/> in a bank slot, made from White's first party Pokémon (a PK5 can be
    /// any species up to #649), checked out to Emerald when <paramref name="away"/>.
    /// </summary>
    BankPokemon Add(ushort species, int box, int slot, bool egg = false, bool away = false)
    {
        var pk = Fixtures.Party("white", 1);
        pk.Species = species;
        if (egg)
            pk.IsEgg = true;
        var record = BankPokemon.From(pk, new BankSlot(box, slot), test.Id("white"), TestBank.Monday);
        if (away)
            record.CheckedOut = new CheckOut(test.Id("emerald"), new SaveSlot(1, slot));
        test.Bank.Pokemon.Add(record);
        return record;
    }

    [Fact]
    public void It_covers_every_species_a_Tier_1_game_can_hold_from_PKHeX()
    {
        var dex = LivingDex.Of(new Bank());

        Assert.Equal(649, LivingDex.MaxSpecies);
        Assert.Equal(PersonalTable.B2W2.MaxSpeciesID, dex.Total);
        Assert.Equal(Enumerable.Range(1, 649), dex.Entries.Select(e => (int)e.Species));
        Assert.Equal(0, dex.Owned);
        Assert.All(dex.Entries, e => Assert.Equal(DexStatus.NotOwned, e.Status));
    }

    [Fact]
    public void The_generations_run_back_to_back_from_1_to_the_last_species()
    {
        var generations = LivingDex.Generations;

        Assert.Equal([1, 2, 3, 4, 5], generations.Select(g => g.Generation));
        Assert.Equal(1, generations[0].First);
        Assert.Equal(LivingDex.MaxSpecies, generations[^1].Last);
        for (var i = 1; i < generations.Count; i++)
            Assert.Equal(generations[i - 1].Last + 1, generations[i].First);
        Assert.Equal(151, generations[0].Count); // Kanto, as every Gen 3–5 game numbers it
        Assert.Equal(LivingDex.MaxSpecies, generations.Sum(g => g.Count));
    }

    [Fact]
    public void A_species_counts_once_however_many_copies_and_lists_them_in_the_bank_first_in_box_order()
    {
        var away = Add(25, box: 1, slot: 1, away: true);
        var later = Add(25, box: 2, slot: 5);
        var first = Add(25, box: 1, slot: 3);
        Add(1, box: 1, slot: 2);

        var dex = LivingDex.Of(test.Bank);

        Assert.Equal(2, dex.Owned);
        Assert.Equal([first, later, away], dex[25].Copies);
        Assert.Equal(DexStatus.InBank, dex[25].Status);
        Assert.Equal(DexStatus.InBank, dex[1].Status);
        Assert.Equal(DexStatus.NotOwned, dex[2].Status);
    }

    [Fact]
    public void Box_order_is_the_order_the_user_sees_the_boxes()
    {
        var inBox1 = Add(133, box: 1, slot: 1);
        var inBox2 = Add(133, box: 2, slot: 30);
        var boxes = test.Bank.Boxes.Boxes;
        (boxes[0], boxes[1]) = (boxes[1], boxes[0]);

        Assert.Equal([inBox2, inBox1], LivingDex.Of(test.Bank)[133].Copies);
    }

    [Fact]
    public void A_species_whose_every_copy_is_out_in_a_game_still_counts_and_is_away()
    {
        var out1 = Add(4, box: 1, slot: 1, away: true);
        var out2 = Add(4, box: 3, slot: 2, away: true);

        var dex = LivingDex.Of(test.Bank);

        Assert.Equal(1, dex.Owned);
        Assert.True(dex[4].IsOwned);
        Assert.Equal(DexStatus.Away, dex[4].Status);
        Assert.Equal([out1, out2], dex[4].Copies);
    }

    [Fact]
    public void An_egg_does_not_count_until_it_hatches()
    {
        Add(172, box: 1, slot: 1, egg: true);

        var dex = LivingDex.Of(test.Bank);

        Assert.Equal(0, dex.Owned);
        Assert.Empty(dex[172].Copies);
    }

    [Fact]
    public void Each_generation_counts_its_own_species()
    {
        Add(1, box: 1, slot: 1);
        Add(151, box: 1, slot: 2);
        Add(152, box: 1, slot: 3, away: true);
        Add(649, box: 1, slot: 4);

        var dex = LivingDex.Of(test.Bank);
        var owned = LivingDex.Generations.Select(dex.OwnedIn).ToList();

        Assert.Equal([2, 1, 0, 0, 1], owned);
        Assert.Equal(4, dex.Owned);
    }

    [Fact]
    public void A_save_s_party_in_the_bank_owns_its_species()
    {
        var party = SaveContents.Party(test.Save("emerald")).Select(s => s.Pokemon).ToList();
        for (var i = 0; i < party.Count; i++)
            test.Add(party[i], "emerald", slot: i + 1);

        var dex = LivingDex.Of(test.Bank);
        var species = party.Where(p => !p.IsEgg).Select(p => (int)p.Species).Distinct().ToList();

        Assert.NotEmpty(species);
        Assert.Equal(species.Count, dex.Owned);
        Assert.All(species, s => Assert.True(dex[s].IsOwned));
    }

    [Fact]
    public void Building_it_changes_nothing_in_the_bank()
    {
        Add(25, box: 1, slot: 1);
        Add(4, box: 2, slot: 1, away: true);
        var before = BankJson.ToBytes(test.Bank);

        LivingDex.Of(test.Bank);

        Assert.Equal(before, BankJson.ToBytes(test.Bank));
    }
}
