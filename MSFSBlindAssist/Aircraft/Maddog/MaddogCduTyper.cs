namespace MSFSBlindAssist.Aircraft.Maddog;

/// <summary>
/// Types on a Maddog CDU one letter at a time, each judged by the scratchpad. The aircraft reads its key variable once a
/// frame, so a release (or the next key) written too soon overwrites a press it never saw: with 60 ms holds "BIKFEGGW" came
/// out as "BKEGW" (measured 2026-12-12; a letter shows 120 to 185 ms after its press). So the key is held until its letter
/// shows, pressed again when it does not, and typing stops at a letter the CDU will not take. Pure: the aircraft is the delegates.
/// </summary>
/// <param name="scratchpad">The scratchpad row as the CDU shows it now.</param>
/// <param name="key">Writes one key's press (true) or release (false); false when it cannot land.</param>
internal sealed class MaddogCduTyper(Func<string> scratchpad, Func<string, bool, bool> key, Func<int, Task> delay)
{
    internal const int PollMs = 20, MinHoldMs = 60, ShownWithinMs = 1500, GapMs = 130, SpaceHoldMs = 250, Attempts = 3;

    /// <summary>The character that was not taken, or null when all of them were.</summary>
    public async Task<char?> TypeAsync(string text)
    {
        foreach (char c in text)
            if (MaddogCduText.KeyForChar(c) is { } k)
                // the +/- key writes a minus, and a second press turns it into a plus
                for (int press = c == '+' ? 2 : 1; press > 0; press--)
                    if (!await KeyAsync(k, c)) return char.ToUpperInvariant(c);
        return null;
    }

    private async Task<bool> KeyAsync(string k, char c)
    {
        string before = scratchpad().TrimEnd();
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            if (attempt > 0 && scratchpad().TrimEnd() != before) return true;     // the last press only showed late
            if (!key(k, true)) return false;
            // a space at the end cannot be seen
            if (c == ' ') await delay(SpaceHoldMs);
            else
                for (int held = 0; held < ShownWithinMs && (held < MinHoldMs || scratchpad().TrimEnd() == before); held += PollMs)
                    await delay(PollMs);
            key(k, false);
            await delay(GapMs);
            string now = scratchpad().TrimEnd();
            if (c != ' ' && now == before) continue;
            // both presses were taken after all
            if (attempt > 0 && char.IsAsciiLetterOrDigit(c) && now.Length >= 2 && now == before + now[^1] + now[^1])
            {
                key("CLR", true);
                await delay(SpaceHoldMs);
                key("CLR", false);
                await delay(GapMs);
            }
            return true;
        }
        return false;
    }
}
