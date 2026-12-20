using System;
using System.Collections.Generic;
using System.Linq;
using LeveMammet;

namespace GrandMammet.Core;

/// <summary>Order of work: what holds other things up, then what a missed day loses, then the rest.</summary>
public enum Tier { Blocker, Daily, Allowances, AnyTime, AfterTransfer }

public sealed class Step
{
    public required string Title { get; init; }
    public string Detail { get; init; } = "";
    public Tier Tier { get; init; }
    public int Gc { get; init; }
    public Counter Counter { get; init; }

    /// <summary>Hands-on time, and the days the game's limits make it take (0 when nothing limits it).</summary>
    public double Minutes { get; init; }
    public int Days { get; init; }

    /// <summary>Why it can't be done yet, or "".</summary>
    public string Blocked { get; init; } = "";

    /// <summary>Counter value now and its last target, for a progress bar (0 target: none).</summary>
    public int Now { get; init; }
    public int Target { get; init; }

    /// <summary>The count is only what finished achievements prove; the real one may be higher.</summary>
    public bool AtLeast { get; init; }
    public List<GcAchievement> Achievements { get; init; } = new();

    /// <summary>Where the suggested company leves are given.</summary>
    public LeveInfo? Place { get; init; }
}

public sealed class SwitchAdvice
{
    public required string Headline { get; init; }
    public bool SwitchNow { get; init; }
    public int Next { get; init; }
    public List<string> Why { get; init; } = new();
    public List<string> BeforeYouGo { get; init; } = new();
    public RoutePlan? Best { get; init; }
    public List<RoutePlan> Others { get; init; } = new();
}

public sealed class Plan
{
    public List<Step> Steps { get; } = new();
    public required SwitchAdvice Switch { get; init; }

    /// <summary>A leve you've never done for another company, to settle whether those count.</summary>
    public LeveInfo? TestLeve { get; init; }
}

public static class Planner
{
    public static Plan Build(GcData data, Progress p, Pace pace)
    {
        var routes = Router.All(data, p, pace);
        var plan = new Plan
        {
            Switch = Advise(data, p, routes),
            TestLeve = GcData.Companies.Where(g => g != p.GrandCompany && p.Left(data, Counter.UniqueLeves, g) > 0)
                .SelectMany(g => SuggestLeves(data, p, g, true)).FirstOrDefault(),
        };
        var order = (routes.FirstOrDefault()?.Stays.Select(s => s.Gc) ?? []).Concat(GcData.Companies).Distinct().ToList();
        if (p.GrandCompany != 0)
            order = order.Where(g => g != p.GrandCompany).Prepend(p.GrandCompany).ToList();
        foreach (var gc in order)
            plan.Steps.AddRange(CompanySteps(data, p, pace, gc));
        plan.Steps.AddRange(GeneralSteps(data, p, pace));
        // Stable: within a tier, the step the game's limits stretch longest comes first.
        var sorted = plan.Steps.OrderBy(s => s.Tier).ThenBy(s => s.Tier == Tier.AfterTransfer ? order.IndexOf(s.Gc) : 0)
            .ThenBy(s => s.Blocked.Length > 0).ThenByDescending(s => s.Days).ToList();
        plan.Steps.Clear();
        plan.Steps.AddRange(sorted);
        return plan;
    }

    private static int DaysFor(int left, int perDay, Pace pace) =>
        left == 0 ? 0 : perDay <= 0 || pace.DaysPerWeek <= 0 ? int.MaxValue
            : (int)Math.Ceiling(Math.Ceiling(left / (double)perDay) * 7 / pace.DaysPerWeek);

    private static List<GcAchievement> Open(GcData data, Progress p, Counter c, int gc) =>
        data.Chain(c, gc).Where(a => !p.IsDone(a)).ToList();

    private static IEnumerable<Step> CompanySteps(GcData data, Progress p, Pace pace, int gc)
    {
        var mine = p.GrandCompany == gc;
        var name = GcData.Names[gc];
        var rank = p.Rank(gc);
        string NotHere() => mine ? "" : $"Only while enlisted in the {name}";
        Tier T(Tier t) => mine ? t : Tier.AfterTransfer;

        if (rank == 0 && p.Left(data, Counter.Enlist, gc) > 0)
            yield return new Step
            {
                Title = $"Join the {name}", Gc = gc, Counter = Counter.Enlist, Tier = p.GrandCompany == 0 ? Tier.Blocker : Tier.AfterTransfer,
                Detail = p.GrandCompany == 0 ? "The main story has you pick one around level 20." : "Transfer at its personnel officer. You start there as a private third class.",
                Minutes = 5, Target = 1, Achievements = Open(data, p, Counter.Enlist, gc),
            };

        // Rank: needed for the third hunting log rank and to transfer out again.
        var hunt = p.Left(data, Counter.HuntingLog, gc);
        var needsRank = rank < Rules.SecondLieutenant && (hunt > 0 || mine || p.Left(data, Counter.Enlist, gc) > 0
            || p.Left(data, Counter.Supply, gc) > 0 || p.Left(data, Counter.Provisioning, gc) > 0 || p.Left(data, Counter.SealsEarned, gc) > 0);
        if (needsRank)
        {
            var from = Math.Max(1, rank);
            var seals = Enumerable.Range(from, Rules.SecondLieutenant - from).Sum(r => data.Ranks[r].SealsToNext);
            var next = data.Ranks[from + 1];
            var wants = new List<string> { $"{data.Ranks[from].SealsToNext:N0} seals (you have {p.Seals[gc - 1]:N0})" };
            if (next.LogRank > 0) wants.Add($"hunting log rank {next.LogRank}");
            if (next.Quest.Length > 0) wants.Add($"the quest \"{next.Quest}\"");
            yield return new Step
            {
                Title = $"Rank up to {data.RankName(gc, Rules.SecondLieutenant)}", Gc = gc, Tier = T(Tier.Blocker),
                Detail = $"Next: {data.RankName(gc, from + 1)} for {string.Join(", ", wants)}. {Math.Max(0, seals - p.Seals[gc - 1]):N0} more seals in all. "
                         + "It opens the last hunting log rank, the squadron and transfers. Expert delivery (dungeon gear) is the quickest source of seals.",
                Now = rank, Target = Rules.SecondLieutenant, Minutes = 60, Blocked = NotHere(),
            };
        }

        if (p.Left(data, Counter.Supply, gc) is var supply and > 0)
            yield return Counted(data, p, pace, Counter.Supply, gc, supply, Math.Min(pace.SupplyPerDay, p.CraftersReady), pace.SupplyMinutes,
                $"Supply missions for the {name}", $"Hand in crafted items, one request a day per crafter ({Math.Min(pace.SupplyPerDay, p.CraftersReady)} a day for you). A missed day can't be made up.",
                T(Tier.Daily), p.CraftersReady == 0 ? "No crafter unlocked" : NotHere());
        if (p.Left(data, Counter.Provisioning, gc) is var prov and > 0)
            yield return Counted(data, p, pace, Counter.Provisioning, gc, prov, Math.Min(pace.ProvisioningPerDay, p.GatherersReady), pace.ProvisioningMinutes,
                $"Provisioning missions for the {name}", $"Hand in gathered items, one request a day per gatherer ({Math.Min(pace.ProvisioningPerDay, p.GatherersReady)} a day for you). A missed day can't be made up.",
                T(Tier.Daily), p.GatherersReady == 0 ? "No gatherer unlocked" : NotHere());

        if (p.Left(data, Counter.SealsEarned, gc) is var toEarn and > 0)
        {
            var perDay = data.MissionSealsPerDay(p, pace) + pace.OtherSealsPerDay;
            yield return new Step
            {
                Title = $"Earn {GcData.ShortNames[gc]} seals", Gc = gc, Counter = Counter.SealsEarned, Tier = T(Tier.AnyTime),
                Detail = $"Missions pay about {data.MissionSealsPerDay(p, pace):N0} a day at your levels, and more for high quality. Expert delivery of dungeon gear is the way to go faster. "
                         + $"Spend as you go: you can hold {data.Ranks[Math.Max(1, rank)].MaxSeals:N0} at your rank.",
                Now = p.Count(data, Counter.SealsEarned, gc), Target = data.Top(Counter.SealsEarned, gc), AtLeast = !p.CountKnown(data, Counter.SealsEarned, gc),
                Days = DaysFor(toEarn, perDay, pace), Blocked = NotHere(), Achievements = Open(data, p, Counter.SealsEarned, gc),
            };
        }

        var leves = p.Left(data, Counter.CompanyLeves, gc);
        var unique = p.Left(data, Counter.UniqueLeves, gc);
        if (Math.Max(leves, unique) is var todo and > 0)
        {
            var place = SuggestLeves(data, p, gc, unique > 0).FirstOrDefault();
            var open = mine || p.CrossLeves == CrossLeves.Count;
            yield return new Step
            {
                Title = $"Company leves for the {name}", Gc = gc, Counter = Counter.CompanyLeves, Tier = open ? Tier.Allowances : Tier.AfterTransfer,
                Detail = (unique > 0 ? $"{unique} of them have to be leves you haven't done before; do those first, they count for both chains. " : "")
                         + (mine ? "One allowance each; your own company's leves pay bonus seals." : "One allowance each."),
                Now = p.Count(data, Counter.CompanyLeves, gc), Target = data.Top(Counter.CompanyLeves, gc),
                AtLeast = !p.CountKnown(data, Counter.CompanyLeves, gc),
                Minutes = todo * pace.LeveMinutes, Days = DaysFor(Math.Max(0, todo - p.Allowances), Math.Min(Rules.AllowancesPerDay, pace.LevesPerDay), pace),
                Blocked = open ? "" : NotHere() + (p.CrossLeves == CrossLeves.Unproven ? ", or sooner if the test on the Switching tab works" : ""),
                Achievements = Open(data, p, Counter.CompanyLeves, gc).Concat(Open(data, p, Counter.UniqueLeves, gc)).ToList(), Place = place,
            };
        }

        if (hunt > 0)
        {
            var left = p.HuntLeft.GetValueOrDefault(gc);
            var entries = data.HuntingLog[gc].Where(e => left == null || e.Index >= left.Length || left[e.Index] > 0).ToList();
            var now = entries.Where(e => Math.Max(1, rank) >= Rules.HuntRankGate(e.Index / Rules.HuntEntriesPerRank)).ToList();
            var first = entries.FirstOrDefault();
            yield return new Step
            {
                Title = $"{name} hunting log", Gc = gc, Counter = Counter.HuntingLog, Tier = T(Tier.AnyTime),
                Detail = first == null ? "" : $"Next: {string.Join(", ", first.Targets.Select(t => $"{t.Count}× {t.Name} ({t.Place})"))}."
                    + (now.Count < entries.Count ? $" {entries.Count - now.Count} entries wait for a higher rank." : "")
                    + $" The entries left pay {entries.Sum(e => e.Seals):N0} seals.",
                Now = Rules.HuntEntries - hunt, Target = Rules.HuntEntries, Minutes = hunt * pace.HuntMinutes,
                Blocked = NotHere(), Achievements = Open(data, p, Counter.HuntingLog, gc),
            };
        }
    }

    private static Step Counted(GcData data, Progress p, Pace pace, Counter c, int gc, int left, int perDay, double minutes,
        string title, string detail, Tier tier, string blocked) => new()
    {
        Title = title, Detail = detail, Gc = gc, Counter = c, Tier = tier, Blocked = blocked,
        Now = p.Count(data, c, gc), Target = data.Top(c, gc), AtLeast = !p.CountKnown(data, c, gc),
        Minutes = left * minutes, Days = perDay == int.MaxValue ? 0 : DaysFor(left, perDay, pace), Achievements = Open(data, p, c, gc),
    };

    private static IEnumerable<Step> GeneralSteps(GcData data, Progress p, Pace pace)
    {
        var gc = p.GrandCompany;
        var rank = p.Rank(gc);
        var barracks = rank >= Rules.SecondLieutenant ? "" : "Needs second lieutenant in your current company";
        if (p.Left(data, Counter.SquadronMissions, 0) is var missions and > 0)
            yield return Counted(data, p, pace, Counter.SquadronMissions, 0, missions, 1, pace.SquadronMinutes, "Squadron missions",
                $"Only successful ones count. One at a time, {Rules.SquadronMissionHours} hours each, so send the squadron out every day. The count isn't tied to a company.",
                barracks.Length > 0 ? Tier.AnyTime : Tier.Daily, barracks);
        if (p.Left(data, Counter.CommandMissions, 0) is var command and > 0)
            yield return Counted(data, p, pace, Counter.CommandMissions, 0, command, int.MaxValue, pace.CommandMinutes, "Squadron command missions",
                "Dungeon runs with three squadron members, opened by squadron rank 2. Only successful ones count.", Tier.AnyTime, barracks);
        if (p.Left(data, Counter.Barding, 0) > 0)
        {
            var mine = data.Barding.Where(b => b.Gc == Math.Max(1, gc)).OrderBy(b => b.Rank).ToList();
            yield return new Step
            {
                Title = "Buy a company's three chocobo bardings", Counter = Counter.Barding, Tier = Tier.AnyTime, Minutes = 2, Target = 1,
                Detail = string.Join(", ", mine.Select(b => $"{b.Name} {b.Seals:N0}")) + $": {mine.Sum(b => b.Seals):N0} seals at your quartermaster. One company's set is enough.",
                Blocked = gc == 0 ? "Join a Grand Company first" : rank < mine.Max(b => b.Rank) ? $"The last one needs {data.RankName(gc, mine.Max(b => b.Rank))}" : "",
                Achievements = Open(data, p, Counter.Barding, 0),
            };
        }
        if (p.Left(data, Counter.SoldierArmor, 0) > 0)
        {
            var mine = data.SoldierArmor.Where(b => b.Gc == Math.Max(1, gc)).ToList();
            yield return new Step
            {
                Title = "Wear the full soldier's set", Counter = Counter.SoldierArmor, Tier = Tier.AnyTime, Minutes = 5, Target = 1,
                Detail = $"Cap, overcoat, gloves and boots: {mine.Sum(b => b.Seals):N0} seals at your quartermaster. Wear all four and speak to Jonathas in Old Gridania.",
                Blocked = gc == 0 ? "Join a Grand Company first" : "", Achievements = Open(data, p, Counter.SoldierArmor, 0),
            };
        }
        if (p.Left(data, Counter.ChocoboWhistle, 0) > 0)
            yield return new Step
            {
                Title = "Get your chocobo whistle", Counter = Counter.ChocoboWhistle, Tier = Tier.Blocker, Minutes = 10, Target = 1,
                Detail = "Quest \"My Little Chocobo\" at level 20, after joining a Grand Company; the issuance costs 200 seals.",
                Blocked = gc == 0 ? "Join a Grand Company first" : "", Achievements = Open(data, p, Counter.ChocoboWhistle, 0),
            };
        foreach (var a in data.Achievements.Where(a => a.Counter == Counter.Unknown && !p.IsDone(a)))
            yield return new Step { Title = a.Name, Gc = a.Gc, Tier = Tier.AnyTime, Target = 1, Achievements = [a],
                Detail = a.Description + " (New to Grand Mammet: no steps for it yet.)" };
    }

    /// <summary>
    /// A company's leves you can take, best first. The done / level check is Leve Mammet's own (PlayerSnapshot.CanTake); the
    /// camp's rank is added here. Unique ones first while those are needed, otherwise the lowest level, the fastest to repeat.
    /// </summary>
    public static List<LeveInfo> SuggestLeves(GcData data, Progress p, int gc, bool unique)
    {
        var rank = p.Rank(p.GrandCompany);
        var snap = new PlayerSnapshot
        {
            IsDone = id => unique && p.LevesDone.Contains(id), ClassLevel = cj => p.ClassLevels.GetValueOrDefault(cj),
            CombatLevel = p.CombatLevel, GrandCompany = p.GrandCompany,
        };
        return data.Leves.Leves.Where(l => l.Kind == LeveKind.Company && l.GrandCompany == gc && p.GrandCompany != 0
                                           && rank >= Rules.LeveRank(l.Level) && snap.CanTake(l))
            .GroupBy(l => (l.Levemete, l.Place)).OrderByDescending(g => unique ? g.Count() : 0).ThenBy(g => g.Min(l => l.Level))
            .SelectMany(g => g.OrderBy(l => l.Level)).ToList();
    }

    /// <summary>How another route compares, e.g. "finish 12 days later and take 1 more transfer".</summary>
    private static string Cost(RoutePlan best, RoutePlan other)
    {
        var days = other.Days - best.Days;
        var moves = other.Transfers - best.Transfers;
        return (days == 0 ? "finish no sooner" : $"finish {days} day{(days == 1 ? "" : "s")} later")
            + (moves == 0 ? "" : $" and take {Math.Abs(moves)} {(moves > 0 ? "more" : "fewer")} transfer{(Math.Abs(moves) == 1 ? "" : "s")}");
    }

    private static SwitchAdvice Advise(GcData data, Progress p, List<RoutePlan> routes)
    {
        var gc = p.GrandCompany;
        var best = routes.FirstOrDefault();
        if (gc == 0)
            return new SwitchAdvice { Headline = "Join a Grand Company first.", Best = best, Others = routes.Skip(1).ToList() };
        if (best is { Finishes: false })
            return new SwitchAdvice { Headline = "The route can't finish at this pace: see the blocked steps on the Plan tab.", Best = best };
        if (best == null || best.Stays.Count <= 1)
            return new SwitchAdvice
            {
                Headline = p.Done == null ? "Open the game's Achievements window once, so the plan knows what's done."
                    : "No switch needed: nothing left is tied to another company.", Best = best,
            };
        var next = best.Stays[1].Gc;
        var days = best.Stays[0].ToDay;
        var now = days == 0;
        var why = new List<string>();
        var name = GcData.Names[gc];
        void Tie(Counter c, string what) { if (p.Left(data, c, gc) is var n and > 0) why.Add($"{n:N0} {what} left here, which only count while you're enlisted."); }
        if (!now && best.FinishesHereFirst)
        {
            Tie(Counter.Supply, "supply missions");
            Tie(Counter.Provisioning, "provisioning missions");
            Tie(Counter.SealsEarned, "seals to earn");
            Tie(Counter.HuntingLog, "hunting log entries");
            if (p.CrossLeves != CrossLeves.Count && p.Left(data, Counter.CompanyLeves, gc) is var l and > 0)
                why.Add($"{l} company leves left here, counted as members only until the leve test below shows otherwise.");
        }
        if (p.Rank(gc) < Rules.SecondLieutenant)
            why.Add($"You have to be {data.RankName(gc, Rules.SecondLieutenant)} before you can transfer.");
        if (p.TransferReadyUtc is { } ready && ready > p.TakenUtc)
            why.Add($"The {Rules.TransferCooldownDays} days since your last transfer end in {Math.Ceiling((ready - p.TakenUtc).TotalDays):0} days.");
        if (now)
            why.Add(best.FinishesHereFirst || !GcData.Companies.Contains(gc) || best.Stays.Skip(1).All(s => s.Gc != gc)
                ? $"Nothing that needs the {name} is left." : $"Coming back to the {name} later finishes sooner than staying.");
        var other = routes.FirstOrDefault(r => r.Finishes && r.FinishesHereFirst != best.FinishesHereFirst);
        if (other != null && best.Finishes && (other.Days != best.Days || other.Transfers != best.Transfers))
            why.Add(best.FinishesHereFirst
                ? $"Leaving as soon as you can would {Cost(best, other)}."
                : $"Staying until this company is finished would {Cost(best, other)}.");

        var first = p.Ranks.Where((r, i) => r > 0 && i != gc - 1).Any() == false;
        var before = new List<string>
        {
            first ? "The first transfer is free." : $"Bring {Rules.TransferFee:N0} gil.",
            "Take off every piece of company gear.",
            "Finish or abandon company leves and any promotion quest in your journal; abandoning a leve loses its allowance.",
            $"Your {name} seals stay behind, frozen until you return. Spend what you want to spend.",
            p.Rank(next) >= Rules.SecondLieutenant
                ? $"You keep your {GcData.Names[next]} rank ({data.RankName(next, p.Rank(next))})."
                : $"You start as {data.RankName(next, Math.Max(1, p.Rank(next)))}. Until second lieutenant there you can't enter the squadron barracks or transfer again.",
            $"You can't transfer again for {Rules.TransferCooldownDays} days.",
        };
        if (p.Rank(next) < Rules.SecondLieutenant && (p.Left(data, Counter.SquadronMissions, 0) > 0 || p.Left(data, Counter.CommandMissions, 0) > 0))
            before.Add($"Squadron missions stop until second lieutenant there ({p.Left(data, Counter.SquadronMissions, 0)} missions and {p.Left(data, Counter.CommandMissions, 0)} command missions left).");
        return new SwitchAdvice
        {
            SwitchNow = now, Next = next, Why = why, BeforeYouGo = before, Best = best, Others = routes.Skip(1).ToList(),
            Headline = now ? $"Switch to the {GcData.Names[next]} now." : $"Stay in the {name} for about {days} more day{(days == 1 ? "" : "s")}, then switch to the {GcData.Names[next]}.",
        };
    }
}
