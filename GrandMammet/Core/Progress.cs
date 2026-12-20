using System;
using System.Collections.Generic;
using System.Linq;

namespace GrandMammet.Core;

/// <summary>Whether another company's leves count for that company's achievements while you're enlisted elsewhere.</summary>
public enum CrossLeves
{
    /// <summary>The game lets you take them, but nothing has shown yet that they count. Planned as if they don't.</summary>
    Unproven,
    Count,
    OwnOnly,
}

/// <summary>Plain values describing one character: what the planner works from, and what a saved snapshot holds.</summary>
public sealed class Progress
{
    public DateTime TakenUtc { get; set; }

    /// <summary>1–3, or 0 when not enlisted.</summary>
    public int GrandCompany { get; set; }

    /// <summary>Rank and seals per company, index 0 Maelstrom, 1 Twin Adder, 2 Immortal Flames. Rank 0: never joined.</summary>
    public int[] Ranks { get; set; } = new int[3];
    public int[] Seals { get; set; } = new int[3];

    /// <summary>Finished achievements, or null until the game has loaded the list.</summary>
    public HashSet<uint>? Done { get; set; }

    /// <summary>Counts the game has reported, by achievement id (any tier carries the whole counter).</summary>
    public Dictionary<uint, int> Counts { get; set; } = new();

    /// <summary>Kills still needed per hunting log entry, per company (30 each); 0 is a finished entry.</summary>
    public Dictionary<int, int[]> HuntLeft { get; set; } = new();

    /// <summary>Company leves done at least once.</summary>
    public HashSet<uint> LevesDone { get; set; } = new();

    public int Allowances { get; set; }
    public int CombatLevel { get; set; }

    /// <summary>ClassJob row → level for the eleven crafters and gatherers.</summary>
    public Dictionary<uint, int> ClassLevels { get; set; } = new();

    /// <summary>When the 15 days since the last transfer are over, if known.</summary>
    public DateTime? TransferReadyUtc { get; set; }

    public CrossLeves CrossLeves { get; set; }

    public int Rank(int gc) => gc is >= 1 and <= 3 ? Ranks[gc - 1] : 0;

    public bool IsDone(GcAchievement a) => Done?.Contains(a.Id) == true;

    /// <summary>
    /// How far a counter is. Finished tiers give a floor, the game's report gives the number; the larger wins, because
    /// counters only go up.
    /// </summary>
    public int Count(GcData data, Counter c, int gc)
    {
        var best = 0;
        foreach (var a in data.Chain(c, gc))
        {
            if (IsDone(a)) best = Math.Max(best, a.Target);
            if (Counts.TryGetValue(a.Id, out var n)) best = Math.Max(best, n);
        }
        // Leves you've done stand in only until the game reports the count: ones done while enlisted elsewhere may not be in it.
        var unique = gc == 0 || Reported(data, c, gc) ? 0 : data.Leves.Leves.Count(l => l.GrandCompany == gc && LevesDone.Contains(l.Id));
        return c switch
        {
            Counter.UniqueLeves or Counter.CompanyLeves => Math.Max(best, unique),
            // Holding them, and having paid for promotions, proves at least this many were earned.
            Counter.SealsEarned => Math.Max(best, Rank(gc) == 0 ? 0 : Seals[gc - 1] + Enumerable.Range(1, Math.Min(Rank(gc), Rules.SecondLieutenant) - 1).Sum(r => data.Ranks[r].SealsToNext)),
            Counter.HuntingLog => best >= Rules.HuntEntries ? Rules.HuntEntries
                : Rules.HuntEntries - (HuntLeft.TryGetValue(gc, out var left) ? left.Count(k => k > 0) : Rules.HuntEntries),
            Counter.Enlist => best > 0 || Rank(gc) > 0 ? 1 : 0,
            _ => best,
        };
    }

    /// <summary>True when a counter's exact value is known, not just a floor from the finished tiers.</summary>
    public bool CountKnown(GcData data, Counter c, int gc) =>
        c is Counter.HuntingLog or Counter.Enlist || data.Chain(c, gc).All(IsDone) || Reported(data, c, gc);

    private bool Reported(GcData data, Counter c, int gc) => data.Chain(c, gc).Any(a => Counts.ContainsKey(a.Id));

    public int Left(GcData data, Counter c, int gc) => Math.Max(0, data.Top(c, gc) - Count(data, c, gc));

    /// <summary>Finished / total for a company's page (0 is General), as the game's window counts them.</summary>
    public (int Done, int Total, int Points, int AllPoints) Page(GcData data, int gc)
    {
        var all = data.Achievements.Where(a => a.Gc == gc).ToList();
        var done = all.Where(IsDone).ToList();
        return (done.Count, all.Count, done.Sum(a => a.Points), all.Sum(a => a.Points));
    }

    public int CraftersReady => ClassLevels.Count(c => c.Key is >= 8 and <= 15 && c.Value > 0);
    public int GatherersReady => ClassLevels.Count(c => c.Key is >= 16 and <= 18 && c.Value > 0);
}

/// <summary>How much you want to do in a day, and how long one of each takes. Estimates, all adjustable.</summary>
public sealed class Pace
{
    public int DaysPerWeek { get; set; } = 7;
    public int SupplyPerDay { get; set; } = Rules.SupplyPerDay;
    public int ProvisioningPerDay { get; set; } = Rules.ProvisioningPerDay;

    /// <summary>The most company leves in one day; allowances come back at 6 a day.</summary>
    public int LevesPerDay { get; set; } = 12;

    /// <summary>Seals you earn in a day besides missions: expert delivery, FATEs, leves.</summary>
    public int OtherSealsPerDay { get; set; }

    public double LeveMinutes { get; set; } = 5;
    public double SupplyMinutes { get; set; } = 3;
    public double ProvisioningMinutes { get; set; } = 4;
    public double HuntMinutes { get; set; } = 4;
    public double SquadronMinutes { get; set; } = 1;
    public double CommandMinutes { get; set; } = 20;
}
