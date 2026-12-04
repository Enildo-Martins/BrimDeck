using BrimDeck.Core;

// The letter in the middle of a collapsed quota ring (CompactMusicLayout.RingLetter): the first letter or digit of the application's
// name, upper case, so rings are told apart by more than their color.
internal static class RingLetterTests
{
    internal static void Run(string root, Action<string, bool> check)
    {
        // The setting (DeckSettings.QuotaRingLetters): off at first, saved and read back, and off for a file that does not have it.
        var store = new SettingsStore(Path.Combine(root, "ring-letters"), "0.1.0");
        var fresh = store.Load();
        bool offAtFirst = !fresh.QuotaRingLetters;
        fresh.QuotaRingLetters = true; store.Save(fresh);
        bool savedOn = new SettingsStore(store.DirectoryPath, "0.1.0").Load().QuotaRingLetters;
        File.WriteAllText(store.FilePath, """{"AppVersion":"0.1.0","NotchSummary":true}""");
        bool oldFileOff = !new SettingsStore(store.DirectoryPath, "0.1.0").Load().QuotaRingLetters;
        check("Ring letter setting: off by default, saved and read back, and off for a file without it", offAtFirst && savedOn && oldFileOff);

        // Off, no ring gets a letter whatever the name; on, the letter is the application's display name's (AppEntry.Name), so a
        // renamed application's letter follows its new name and an unnamed one keeps its source's.
        var entry = new AppEntry { QuotaSource = ProviderId.Claude };
        string sourceLetter = CompactMusicLayout.RingLetter(entry.Name);
        entry.DisplayName = "Zeta";
        string renamedLetter = CompactMusicLayout.RingLetterFor(true, entry.Name);
        entry.DisplayName = "工作用量";
        check("Ring letter is empty with the setting off, whatever the name",
            CompactMusicLayout.RingLetterFor(false, entry.Name) == "" && CompactMusicLayout.RingLetterFor(false, "Claude") == "" && CompactMusicLayout.RingLetterFor(false, null) == "");
        check("Ring letter follows the display name when the application is renamed",
            sourceLetter.Length > 0 && renamedLetter == "Z" && CompactMusicLayout.RingLetterFor(true, entry.Name) == "工");

        // Whole-pixel ink of an odd width used to land off center in an even-width ring.
        var box = CompactMusicLayout.RingLetterBox(5.3, 5.3, 12, .5, .5, 7);
        check("The letter is centered inside the ring",
            box.Left * 2 + box.Width == 12 && box.Top * 2 + box.Height == 12 && box.Width <= 7 && box.Height <= 7);

        check("Ring letter is the upper-case first letter", CompactMusicLayout.RingLetter("claude") == "C" && CompactMusicLayout.RingLetter("Codex") == "C");
        check("Ring letter skips leading punctuation and spaces", CompactMusicLayout.RingLetter("  [dsh]") == "D" && CompactMusicLayout.RingLetter("-- kimi") == "K");
        check("Ring letter takes a leading digit", CompactMusicLayout.RingLetter("1Password") == "1");
        check("Ring letter keeps a CJK character as it is", CompactMusicLayout.RingLetter("\u6587\u5fc3") == "\u6587");
        // U+20BB7 (a CJK ideograph outside the BMP) is two UTF-16 units; the letter must be the whole character, not the
        // second ideograph after the surrogate pair was skipped, and not half of a pair.
        string astralName = "\U00020BB7野", astralLetter = CompactMusicLayout.RingLetter(astralName);
        check("Ring letter keeps a supplementary-plane character whole", astralLetter == "\U00020BB7" && astralLetter.Length == 2 && char.IsSurrogatePair(astralLetter, 0));
        check("Ring letter upper-cases a supplementary-plane letter", CompactMusicLayout.RingLetter("\U00010428x") == "\U00010400");
        check("Ring letter skips punctuation before a supplementary-plane character", CompactMusicLayout.RingLetter("[ \U00020BB7]") == "\U00020BB7");
        check("Ring letter ignores a lone surrogate", CompactMusicLayout.RingLetter("\ud842x") == "X");
        check("Ring letter is empty without a letter or digit", CompactMusicLayout.RingLetter("") == "" && CompactMusicLayout.RingLetter("  -_ ") == "" && CompactMusicLayout.RingLetter(null) == "");
    }
}
