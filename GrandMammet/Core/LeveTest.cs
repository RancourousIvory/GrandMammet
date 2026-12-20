namespace GrandMammet.Core;

/// <summary>
/// Settles whether another company's leves count while you're enlisted elsewhere. The game's dialogue says you may take
/// them, but not whether the achievements count them, so the answer comes from the achievement's own counter.
/// </summary>
public static class LeveTest
{
    /// <summary>The counter before and after one of that company's leves was finished, enlisted elsewhere throughout.</summary>
    public static CrossLeves Judge(int before, int after) => after > before ? CrossLeves.Count : CrossLeves.OwnOnly;

    /// <summary>Already shown by the past: a counter above zero for a company you never joined.</summary>
    public static bool ShownByHistory(GcData data, Progress p)
    {
        foreach (var gc in GcData.Companies)
        {
            if (p.Rank(gc) > 0) continue;
            foreach (var c in new[] { Counter.CompanyLeves, Counter.UniqueLeves })
                foreach (var a in data.Chain(c, gc))
                    if (p.IsDone(a) || p.Counts.TryGetValue(a.Id, out var n) && n > 0)
                        return true;
        }
        return false;
    }
}
