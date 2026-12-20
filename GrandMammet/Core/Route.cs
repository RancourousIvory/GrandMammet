using System;
using System.Collections.Generic;
using System.Linq;

namespace GrandMammet.Core;

/// <param name="FromDay">Day you're in the company from, counted from today (0).</param>
/// <param name="ToDay">Day you can leave, or finish if it's the last one.</param>
public sealed record Stay(int Gc, int FromDay, int ToDay);

public sealed class RoutePlan
{
    public List<Stay> Stays { get; } = new();
    public int Days { get; set; }
    public int Transfers => Math.Max(0, Stays.Count - 1);
    public int Gil { get; set; }

    /// <summary>Leve allowances lost at the 100 cap along the way.</summary>
    public int Wasted { get; set; }

    /// <summary>False when something in it can't finish at this pace (a class isn't unlocked, or a pace is 0).</summary>
    public bool Finishes { get; set; } = true;

    /// <summary>The plan finishes the current company before the first transfer.</summary>
    public bool FinishesHereFirst { get; set; }
}

/// <summary>
/// Plays every order of the companies day by day and keeps the best: fewest days, then fewest transfers, then fewest
/// allowances lost. What ties you to a company is supply, provisioning, seals earned, the hunting log and the rank to leave; leves
/// only do while it isn't shown that other companies' leves count.
/// </summary>
public static class Router
{
    private const int Horizon = 4000;

    private sealed class Need
    {
        public int Leves, Supply, Provisioning, Rank;
        public long Seals, HuntSeals, ToEarn;
        public bool Hunt, Join;
        public bool Tied(bool cross) => Supply > 0 || Provisioning > 0 || ToEarn > 0 || Hunt || Join || (!cross && Leves > 0);
        public Need Copy() => (Need)MemberwiseClone();
    }

    public static List<RoutePlan> All(GcData data, Progress p, Pace pace)
    {
        var cross = p.CrossLeves == CrossLeves.Count;
        var needs = GcData.Companies.ToDictionary(g => g, g => For(data, p, g));
        var start = p.GrandCompany;
        var visit = GcData.Companies.Where(g => needs[g].Tied(cross)).ToList();
        var plans = new List<RoutePlan>();
        foreach (var order in Orders(visit))
        {
            var seq = order.ToList();
            if (start != 0 && (seq.Count == 0 || seq[0] != start))
                seq.Insert(0, start); // you're there now; leave as soon as the game allows
            var plan = Play(data, p, pace, seq, needs.ToDictionary(n => n.Key, n => n.Value.Copy()), cross, seq.Count > order.Count);
            plan.FinishesHereFirst = order.Count > 0 && order[0] == start;
            plans.Add(plan);
        }
        return plans.OrderBy(x => !x.Finishes).ThenBy(x => x.Days).ThenBy(x => x.Transfers).ThenBy(x => x.Wasted)
            .ThenBy(x => !x.FinishesHereFirst).ThenBy(x => x.Stays.Count > 0 ? x.Stays[0].Gc : 0).ToList();
    }

    private static Need For(GcData data, Progress p, int gc) => new()
    {
        Leves = Math.Max(p.Left(data, Counter.CompanyLeves, gc), p.Left(data, Counter.UniqueLeves, gc)),
        Supply = p.Left(data, Counter.Supply, gc),
        Provisioning = p.Left(data, Counter.Provisioning, gc),
        ToEarn = p.Left(data, Counter.SealsEarned, gc),
        Hunt = p.Left(data, Counter.HuntingLog, gc) > 0,
        Join = p.Left(data, Counter.Enlist, gc) > 0,
        Rank = Math.Max(1, p.Rank(gc)),
        Seals = p.Seals[gc - 1],
        HuntSeals = p.Left(data, Counter.HuntingLog, gc) == 0 ? 0 : data.HuntingLog[gc].Where((_, i) => !p.HuntLeft.TryGetValue(gc, out var l) || i >= l.Length || l[i] > 0).Sum(e => (long)e.Seals),
    };

    private static IEnumerable<List<int>> Orders(List<int> items)
    {
        if (items.Count == 0) { yield return new(); yield break; }
        foreach (var i in items)
            foreach (var rest in Orders(items.Where(x => x != i).ToList()))
                yield return rest.Prepend(i).ToList();
    }

    private static RoutePlan Play(GcData data, Progress p, Pace pace, List<int> seq, Dictionary<int, Need> needs, bool cross, bool passThrough)
    {
        var plan = new RoutePlan();
        var bank = Math.Min(Rules.AllowanceCap, p.Allowances);
        var supplyRate = Math.Min(pace.SupplyPerDay, p.CraftersReady);
        var provRate = Math.Min(pace.ProvisioningPerDay, p.GatherersReady);
        long sealsPerDay = data.MissionSealsPerDay(p, pace) + pace.OtherSealsPerDay;
        var cooldown = p.TransferReadyUtc is { } ready ? Math.Max(0, (int)Math.Ceiling((ready - p.TakenUtc).TotalDays)) : 0;
        var moved = p.Ranks.Where((r, i) => r > 0 && i != p.GrandCompany - 1).Any(); // a rank elsewhere: the free transfer is used
        var day = 0;
        if (seq.Count == 0) return plan;
        for (var s = 0; s < seq.Count; s++)
        {
            var gc = seq[s];
            var n = needs[gc];
            var last = s == seq.Count - 1;
            var from = day;
            if (s > 0)
            {
                if (moved) plan.Gil += Rules.TransferFee;
                moved = true;
                cooldown = Rules.TransferCooldownDays;
            }
            n.Join = false;
            n.ToEarn -= n.HuntSeals;
            n.Seals += n.HuntSeals; // the log pays seals as its entries are finished
            n.HuntSeals = 0;
            while (true)
            {
                // Promotions as soon as they can be paid for.
                while (n.Rank < Rules.SecondLieutenant && data.Ranks[n.Rank].SealsToNext <= n.Seals)
                    n.Seals -= data.Ranks[n.Rank++].SealsToNext;
                if (n.Rank >= Rules.SecondLieutenant) n.Hunt = false;

                var here = n.Tied(cross);
                if (last && !here && needs.Values.All(x => x.Leves == 0)) break;
                var mayLeave = day - from >= cooldown && n.Rank >= Rules.SecondLieutenant;
                if (!last && mayLeave && (!here || (s == 0 && passThrough))) break;
                if (++day > Horizon) { plan.Finishes = false; break; }
                var lost = bank + Rules.AllowancesPerDay - Rules.AllowanceCap;
                if (lost > 0) plan.Wasted += lost;
                bank = Math.Min(Rules.AllowanceCap, bank + Rules.AllowancesPerDay);
                if (day * pace.DaysPerWeek / 7 == (day - 1) * pace.DaysPerWeek / 7) continue; // a day off

                var leves = Math.Min(bank, pace.LevesPerDay);
                foreach (var g in seq.Skip(s).Distinct().Concat(GcData.Companies).Distinct())
                {
                    if (g != gc && !cross) continue;
                    var take = Math.Min(leves, needs[g].Leves);
                    needs[g].Leves -= take;
                    leves -= take;
                    bank -= take;
                }
                // Missions go on paying seals after their own achievements are done.
                n.Seals += sealsPerDay;
                n.ToEarn -= sealsPerDay;
                n.Supply = Math.Max(0, n.Supply - supplyRate);
                n.Provisioning = Math.Max(0, n.Provisioning - provRate);
            }
            plan.Stays.Add(new Stay(gc, from, day));
            if (!plan.Finishes) break;
        }
        plan.Days = day;
        return plan;
    }
}
