using PKHeX.Core;

namespace Rhome.Core;

/// <summary>
/// Gen 3's held-mail ID: which of the save's six party letters a party Pokémon holds (PKHeX's
/// <see cref="PK3.HeldMailID"/>, the party-only byte 0x55). From PKHeX: a party Pokémon that doesn't hold a mail
/// item has −1 (0xFF); one holding a mail item (<see cref="SAV3.IsMail"/>, items 121–132) has 0–5, the letter's
/// index; box data doesn't store the byte at all (<c>SAV3.ConditionForSlot</c>, and the mailbox editor's
/// consistency checks in <c>SAV_MailBox</c>).
/// </summary>
/// <remarks>
/// A PK3 rebuilt from box-format bytes (a bank snapshot) comes back from PKHeX with 0 there, which in a party
/// slot would point it at the first letter. PKHeX used to set −1 itself whenever it wrote a Pokémon into a party
/// slot; since 26.12 a write with <see cref="EntityImportSettings.None"/> is verbatim and leaves the byte as it
/// is (#134). So rhome sets it wherever it builds a PK3, instead of relying on PKHeX's default.
/// </remarks>
public static class Gen3Mail
{
    /// <summary>The held-mail ID of a Pokémon holding no letter.</summary>
    public const sbyte None = -1;

    /// <summary>
    /// Sets <paramref name="pk3"/>'s held-mail ID to <see cref="None"/> when it holds no mail item. A Pokémon
    /// holding mail keeps the ID it has: rhome doesn't move letters, and doesn't guess where one is.
    /// </summary>
    public static void ClearUnlessHoldingMail(PK3 pk3)
    {
        if (!SAV3.IsMail(pk3.HeldItem))
            pk3.HeldMailID = None;
    }
}
