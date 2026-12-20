using System;
using System.Collections.Generic;
using System.Linq;
using LeveMammet;
using Lumina.Excel.Sheets;

namespace GrandMammet.Core;

/// <summary>What an achievement counts, from the Achievement sheet's type and counter key.</summary>
public enum Counter
{
    Unknown, Enlist, CompanyLeves, UniqueLeves, Supply, Provisioning, SealsEarned, HuntingLog,
    SoldierArmor, ChocoboWhistle, Barding, SquadronMissions, CommandMissions,
}

/// <param name="Gc">1 Maelstrom, 2 Twin Adder, 3 Immortal Flames, 0 for the General category.</param>
/// <param name="Target">How many the counter has to reach (1 for one-off achievements).</param>
public sealed record GcAchievement(uint Id, string Name, string Description, int Gc, Counter Counter, int Target, int Points, string Reward);

public sealed record HuntTarget(string Name, int Count, string Place);

/// <param name="Index">0–29 in the company's log.</param>
public sealed record HuntEntry(int Index, string Name, int Seals, HuntTarget[] Targets);

/// <param name="SealsToNext">Seals to leave this rank for the next one.</param>
/// <param name="LogRank">Hunting log rank that must be finished to be promoted to this rank (0 for none).</param>
public sealed record RankInfo(int Rank, string[] Names, int MaxSeals, int SealsToNext, int LogRank, string Quest);

public sealed record ShopBuy(uint Item, string Name, int Gc, int Seals, int Rank);

/// <summary>An achievement outside the Grand Company page that still counts one company (PvP rank, Frontline wins).</summary>
public sealed record RelatedAchievement(uint Id, string Name, string Description, int Gc, int Points);

/// <summary>Everything Grand Company from the game's sheets, read once.</summary>
public sealed class GcData
{
    public static readonly string[] Names = ["No Grand Company", "Maelstrom", "Order of the Twin Adder", "Immortal Flames"];
    public static readonly string[] ShortNames = ["General", "Maelstrom", "Twin Adder", "Immortal Flames"];
    public static readonly int[] Companies = [1, 2, 3];

    public List<GcAchievement> Achievements { get; } = new();
    public List<RelatedAchievement> Related { get; } = new();
    public Dictionary<int, HuntEntry[]> HuntingLog { get; } = new();
    public Dictionary<int, RankInfo> Ranks { get; } = new();
    public List<ShopBuy> SoldierArmor { get; } = new();
    public List<ShopBuy> Barding { get; } = new();

    /// <summary>Seals for a supply or provisioning mission by class level (GCSupplyDutyReward).</summary>
    public Dictionary<int, (int Supply, int Provisioning)> MissionSeals { get; } = new();

    public LeveData Leves { get; }

    public GcData(ISheets sheets, LeveData leves)
    {
        Leves = leves;
        foreach (var a in sheets.Sheet<Achievement>())
        {
            var name = a.Name.ExtractText();
            if (name.Length == 0 || a.AchievementCategory.ValueNullable is not { } cat) continue;
            var text = a.Description.ExtractText().Replace("\n", " ").Replace("※", "");
            // The window's Grand Company page; the Legacy page has a "Grand Company" category too, of another kind.
            if (cat.AchievementKind.ValueNullable?.Name.ExtractText() == "Grand Company")
            {
                var (counter, gc) = Classify(a.Type, a.Key.RowId, a.RowId);
                Achievements.Add(new GcAchievement(a.RowId, name, text, gc, counter,
                    counter == Counter.HuntingLog ? Rules.HuntEntries : IsCounted(counter) ? (int)a.Data[0].RowId : 1, a.Points,
                    a.Item.RowId != 0 ? a.Item.ValueNullable?.Name.ExtractText() ?? "" : ""));
            }
            else if (a.Type is 11 or 18 && a.Key.RowId is >= 1 and <= 3)
                Related.Add(new RelatedAchievement(a.RowId, name, text, (int)a.Key.RowId, a.Points));
        }

        var names = new[] { sheets.Sheet<GCRankLimsaMaleText>().ToDictionary(r => r.RowId, r => r.Singular.ExtractText()),
            sheets.Sheet<GCRankGridaniaMaleText>().ToDictionary(r => r.RowId, r => r.Singular.ExtractText()),
            sheets.Sheet<GCRankUldahMaleText>().ToDictionary(r => r.RowId, r => r.Singular.ExtractText()) };
        foreach (var r in sheets.Sheet<GrandCompanyRank>())
            if (r.RowId != 0)
                Ranks[(int)r.RowId] = new RankInfo((int)r.RowId, names.Select(n => n.GetValueOrDefault(r.RowId, "")).ToArray(),
                    (int)r.MaxSeals, (int)r.RequiredSeals, r.RequiredHuntingLogRank,
                    (r.QuestMaelstrom.ValueNullable?.Name.ExtractText() ?? "").Replace(" (Maelstrom)", ""));

        // MonsterNote rows: company × 1,000,000 + 1–50; the empty ones after 30 have no targets.
        var notes = sheets.Sheet<MonsterNote>();
        foreach (var gc in Companies)
        {
            var list = new List<HuntEntry>();
            for (uint i = 1; i <= 50; i++)
            {
                if (!notes.TryGetRow((uint)gc * 1_000_000 + i, out var n)) continue;
                var targets = new List<HuntTarget>();
                for (var t = 0; t < n.MonsterNoteTarget.Count; t++)
                    if (n.MonsterNoteTarget[t].RowId != 0 && n.MonsterNoteTarget[t].ValueNullable is { } mt)
                        targets.Add(new HuntTarget(Title(mt.BNpcName.ValueNullable?.Singular.ExtractText() ?? ""), n.Count[t],
                            string.Join(" or ", mt.PlaceNameZone.Select(p => p.ValueNullable?.Name.ExtractText() ?? "").Where(p => p.Length > 0).Distinct())));
                if (targets.Count > 0)
                    list.Add(new HuntEntry((int)i - 1, n.Name.ExtractText(), (int)n.Reward, targets.ToArray()));
            }
            HuntingLog[gc] = list.ToArray();
        }

        var cats = sheets.Sheet<GCScripShopCategory>();
        foreach (var rows in sheets.Subrows<GCScripShopItem>())
            foreach (var s in rows)
            {
                var item = s.Item.ValueNullable?.Name.ExtractText() ?? "";
                if (!cats.TryGetRow(s.RowId, out var c)) continue;
                var buy = new ShopBuy(s.Item.RowId, item, (int)c.GrandCompany.RowId, (int)s.CostGCSeals, (int)s.RequiredGrandCompanyRank.RowId);
                if (item.EndsWith(" Barding")) Barding.Add(buy);
                else if (item.Contains(" Soldier's ")) SoldierArmor.Add(buy);
            }

        foreach (var r in sheets.Sheet<GCSupplyDutyReward>())
            MissionSeals[(int)r.RowId] = ((int)r.SealsSupply, (int)r.SealsProvisioning);
    }

    /// <summary>Counters with a number behind them that the game reports on request.</summary>
    public static bool IsCounted(Counter c) => c is Counter.CompanyLeves or Counter.UniqueLeves or Counter.Supply or Counter.Provisioning or Counter.SealsEarned
        or Counter.SquadronMissions or Counter.CommandMissions;

    /// <summary>The sheet's own counter ids: the same counter is shared by every tier of a chain.</summary>
    private static (Counter, int Gc) Classify(byte type, uint key, uint id) => (type, key) switch
    {
        (1, >= 241 and <= 243) => (Counter.Enlist, (int)key - 240),
        (1, >= 138 and <= 140) => (Counter.SealsEarned, (int)key - 137),
        (1, >= 141 and <= 143) => (Counter.CompanyLeves, (int)key - 140),
        (1, >= 144 and <= 146) => (Counter.Supply, (int)key - 143),
        (1, >= 147 and <= 149) => (Counter.Provisioning, (int)key - 146),
        (1, >= 238 and <= 240) => (Counter.UniqueLeves, (int)key - 237),
        (7, >= 8 and <= 10) => (Counter.HuntingLog, (int)key - 7),
        (1, 235) => (Counter.SoldierArmor, 0),
        (1, 236) => (Counter.Barding, 0),
        (1, 500) => (Counter.SquadronMissions, 0),
        (1, 639) => (Counter.CommandMissions, 0),
        _ when id == 590 => (Counter.ChocoboWhistle, 0),
        _ => (Counter.Unknown, 0),
    };

    /// <summary>The tiers sharing one counter, lowest first.</summary>
    public IEnumerable<GcAchievement> Chain(Counter c, int gc) =>
        Achievements.Where(a => a.Counter == c && a.Gc == gc).OrderBy(a => a.Target);

    public int Top(Counter c, int gc) => Chain(c, gc).Select(a => a.Target).DefaultIfEmpty(0).Max();

    public string RankName(int gc, int rank) =>
        rank <= 0 || gc is < 1 or > 3 || !Ranks.TryGetValue(rank, out var r) ? "not enlisted" : r.Names[gc - 1];

    /// <summary>Seals a day from supply and provisioning at these class levels, best classes first (normal quality).</summary>
    public int MissionSealsPerDay(Progress p, Pace pace)
    {
        int Best(uint from, uint to, int take, Func<(int Supply, int Provisioning), int> pay) => p.ClassLevels
            .Where(c => c.Key >= from && c.Key <= to && c.Value > 0).OrderByDescending(c => c.Value).Take(take)
            .Sum(c => pay(MissionSeals.GetValueOrDefault(c.Value)));
        return Best(8, 15, pace.SupplyPerDay, m => m.Supply) + Best(16, 18, pace.ProvisioningPerDay, m => m.Provisioning);
    }

    private static string Title(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
