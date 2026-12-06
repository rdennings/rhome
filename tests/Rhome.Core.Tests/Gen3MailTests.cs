using PKHeX.Core;
using Rhome.Core;

namespace Rhome.Core.Tests;

/// <summary>
/// Gen 3's held-mail ID (#134): -1 for a Pokémon holding no letter, set by rhome itself wherever it builds a PK3,
/// so it doesn't depend on what PKHeX starts the party-only bytes at.
/// </summary>
public class Gen3MailTests
{
    static readonly DateTimeOffset Monday = TestBank.Monday;

    [Fact]
    public void A_Pokemon_rebuilt_from_its_snapshot_holds_no_letter()
    {
        var treecko = (PK3)Fixtures.Party("emerald", 1);
        Assert.False(SAV3.IsMail(treecko.HeldItem));
        Assert.Equal(Gen3Mail.None, treecko.HeldMailID); // as Emerald's party slot has it

        var snapshot = Snapshot.Of(treecko, null, Monday);

        Assert.Equal(treecko.SIZE_STORED, snapshot.Data.Length); // box data: the byte isn't in it
        Assert.Equal(Gen3Mail.None, ((PK3)snapshot.ToPkm()).HeldMailID);
    }

    [Fact]
    public void Only_a_Pokemon_with_no_mail_item_is_set_to_hold_no_letter()
    {
        var noMail = new PK3 { Species = (ushort)Species.Treecko, HeldItem = 200 }; // Leftovers
        Gen3Mail.ClearUnlessHoldingMail(noMail);
        Assert.Equal(Gen3Mail.None, noMail.HeldMailID);

        // Holding Orange Mail, the save's third letter: rhome keeps the ID it has.
        var withMail = new PK3 { Species = (ushort)Species.Treecko, HeldItem = 121, HeldMailID = 2 };
        Assert.True(SAV3.IsMail(withMail.HeldItem));
        Gen3Mail.ClearUnlessHoldingMail(withMail);
        Assert.Equal(2, withMail.HeldMailID);
    }

    [Fact]
    public void A_Pokemon_withdrawn_into_a_Gen_3_party_holds_no_letter_in_the_save()
    {
        // Emerald's box Kirlia (box data only, so PKHeX reads its held-mail ID as 0) into the party, written verbatim.
        var save = Fixtures.Load("emerald");
        var bank = new Bank();
        var id = Guid.NewGuid();
        bank.Saves.Add(new BankSave(id, SaveDetector.GameOf(save), new TrainerInfo(save.OT, save.TID16, save.SID16), "Emerald", null));
        var imported = Transfers.Import(bank, save, id, new SaveSlot(1, 1), Monday);
        Assert.True(imported.Succeeded, imported.Refusal);

        var party = new SaveSlot(null, save.PartyCount + 1);
        var withdrawn = Transfers.Withdraw(bank, imported.Pokemon!.Id, save, id, Monday.AddHours(1), party);
        Assert.True(withdrawn.Succeeded, withdrawn.Refusal);

        var reread = SaveDetector.Detect(save.Write().ToArray())!.Save;
        var kirlia = (PK3)reread.GetPartySlotAtIndex(party.Slot - 1);
        Assert.Equal((ushort)Species.Kirlia, kirlia.Species);
        Assert.Equal(Gen3Mail.None, kirlia.HeldMailID);
    }
}
