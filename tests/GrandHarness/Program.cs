using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GrandMammet.Core;
using LeveMammet;
using Lumina;
using Lumina.Excel;
using Lumina.Excel.Sheets;

// Usage: GrandHarness [--sqpack dir]
//        GrandHarness --snapshot file [--expect general,maelstrom,adder,flames]
// Without --snapshot: checks the data and planner against the installed game, FFXIVCollect's list (fixtures/) and made-up
// characters. With it: prints the plan for a snapshot saved from the Checks tab and compares the done counts with what the
// game's Achievements window shows.
string? Arg(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
var gd = new GameData(Arg("--sqpack") ?? @"C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\sqpack");
var sheets = new LuminaSheets(gd);
var data = new GcData(sheets, new LeveData(sheets, LeveGiver.Embedded()));
var fails = 0;
void Check(string what, bool ok, string got = "")
{
    if (!ok) fails++;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(got.Length > 0 ? ": " + got : "")}");
}
void Print(Plan plan)
{
    Console.WriteLine("  " + plan.Switch.Headline);
    foreach (var w in plan.Switch.Why) Console.WriteLine("    why: " + w);
    foreach (var r in plan.Switch.Others.Prepend(plan.Switch.Best).Where(r => r != null).Take(6))
        Console.WriteLine($"    route {string.Join(" > ", r!.Stays.Select(s => $"{GcData.ShortNames[s.Gc]} {s.FromDay}-{s.ToDay}"))} days {r.Days} transfers {r.Transfers} gil {r.Gil} lost {r.Wasted} finishes {r.Finishes}");
    foreach (var s in plan.Steps)
        Console.WriteLine($"    {s.Tier,-13} {s.Title} [{s.Now}/{s.Target}] {s.Days}d {s.Minutes:0}m{(s.Blocked.Length > 0 ? " BLOCKED " + s.Blocked : "")}");
}

if (Arg("--snapshot") is { } file)
{
    var snap = JsonSerializer.Deserialize<Progress>(File.ReadAllText(file))!;
    var pages = new[] { 0, 1, 2, 3 }.Select(g => snap.Page(data, g)).ToArray();
    for (var g = 0; g < 4; g++) Console.WriteLine($"{GcData.ShortNames[g]}: {pages[g].Done}/{pages[g].Total}, {pages[g].Points} points");
    if (Arg("--expect") is { } e) Check("done counts match the Achievements window", e == string.Join(",", pages.Select(x => x.Done)));
    else Console.WriteLine("Compare with the game's window, or pass --expect.");
    Print(Planner.Build(data, snap, new Pace()));
    return fails;
}

// 1. The achievement list, against the raw sheet and an outside list.
Check("no achievement without steps", data.Achievements.All(a => a.Counter != Counter.Unknown));
using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "ffxivcollect-grand-company.json"))))
{
    var theirs = doc.RootElement.EnumerateObject().SelectMany(c => c.Value.EnumerateObject()
        .Select(a => (Id: uint.Parse(a.Name), Gc: Array.FindIndex(GcData.Names, n => n == c.Name) is var i and > 0 ? i : 0, Points: a.Value.GetInt32()))).ToHashSet();
    var ours = data.Achievements.Select(a => (a.Id, a.Gc, a.Points)).ToHashSet();
    Check("same achievements, company and points as FFXIVCollect", ours.SetEquals(theirs), $"{ours.Count} here, {theirs.Count} there" +
        (ours.SetEquals(theirs) ? "" : $"; differ: {string.Join(" ", ours.Except(theirs).Take(5))} / {string.Join(" ", theirs.Except(ours).Take(5))}"));
}
Check("every target appears in its description", data.Achievements.Where(a => GcData.IsCounted(a.Counter)).All(a => a.Description.Contains($" {a.Target:N0} ")));
foreach (var gc in GcData.Companies)
{
    Check($"{GcData.ShortNames[gc]} has 30 hunting log entries with a place", data.HuntingLog[gc].Length == 30 && data.HuntingLog[gc].All(e => e.Targets.All(t => t.Count > 0 && t.Name.Length > 0 && t.Place.Length > 0)));
    Check($"{GcData.ShortNames[gc]} sells three bardings and four soldier pieces", data.Barding.Count(b => b.Gc == gc) == 3 && data.SoldierArmor.Count(b => b.Gc == gc) == 4);
    Check($"{GcData.ShortNames[gc]} has at least 15 different leves", data.Leves.Leves.Count(l => l.GrandCompany == gc) >= 15, $"{data.Leves.Leves.Count(l => l.GrandCompany == gc)}");
}
Check("44,000 seals from private third class to second lieutenant", Enumerable.Range(1, 8).Sum(r => data.Ranks[r].SealsToNext) == 44_000);

// 2. The rules in Rules.cs, against the game's own words: a patch that changes one fails here.
string Text(string sheet, uint row, int col = 1) => gd.Excel.GetSheet<RawRow>(Lumina.Data.Language.English, sheet).GetRow(row).ReadStringColumn(col).ExtractText();
const string officer = "custom/000/ComDefGrandCompanyOfficer_00073";
Check("15 days between transfers", Text(officer, 50).Contains("fifteen days"));
Check("50,000 gil for all but the first transfer", Text(officer, 51).Contains("50,000 gil is required for all but the first transfer"));
Check("squadron carries over", Text(officer, 48).Contains("squadron data is carried over"));
Check("barracks need second lieutenant", Text(officer, 49).Contains("second lieutenant"));
Check("seals frozen on transfer", Text("HowToPage", 680, 4).Contains("company seals) will be frozen"));
Check("any member may take any company's leves", Text("leve/GuildleveAssignment", 61).Contains("regardless of allegiance"));
Check("three allowances every 12 hours, up to 100", Text("leve/GuildleveAssignment", 39) is var lv && lv.Contains("Every 12 hours") && lv.Contains("three leve allowances") && lv.Contains("one hundred"));
Check("camp leves need sergeant third class", Text("GuildleveAssignmentTalk", 25, 36).Contains("sergeant third class"));
Check("Mor Dhona leves need chief sergeant", Text("GuildleveAssignmentTalk", 32, 36).Contains("chief sergeant"));
Check("Frontline teams are random", Text("DescriptionString", 273, 0).Contains("regardless of their Grand Company allegiance"));

// 3. The planner on made-up characters.
Progress Made(int gc, int[] ranks, CrossLeves cross = CrossLeves.Unproven) => new()
{
    TakenUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), GrandCompany = gc, Ranks = ranks, Seals = [20_000, 0, 0], Done = new(),
    Allowances = 100, CombatLevel = 100, CrossLeves = cross,
    ClassLevels = Enumerable.Range(8, 11).ToDictionary(c => (uint)c, _ => 100),
};
void Finish(Progress p, int gc, params Counter[] counters) =>
    p.Done!.UnionWith(data.Achievements.Where(a => a.Gc == gc && (counters.Length == 0 || counters.Contains(a.Counter))).Select(a => a.Id));
var pace = new Pace();
Check("seals a day at level 100 are 8 supply and 3 provisioning rewards", data.MissionSealsPerDay(Made(1, [9, 0, 0]), pace) == 8 * 930 + 3 * 1395);

foreach (var cross in new[] { CrossLeves.Unproven, CrossLeves.Count })
{
    Console.WriteLine($"\nNew Maelstrom second lieutenant, leves {cross}");
    var p = Made(1, [9, 0, 0], cross);
    Finish(p, 1, Counter.Enlist);
    var plan = Planner.Build(data, p, pace);
    Print(plan);
    var best = plan.Switch.Best!;
    // Worked out by hand: 200 provisioning at 3 a day is 67 days, 500 supply at 8 is 63, so 67 a company and 201 for three.
    // 1,500 leves less 100 banked at 6 a day is 234 days.
    Check("never faster than the daily limits allow", best.Days >= 234, $"{best.Days}");
    Check("within a week of that limit", best.Days <= 241, $"{best.Days}");
    if (cross == CrossLeves.Count) Check("leaves the first company when provisioning is done", best.Stays[0].ToDay == 67, $"{best.Stays[0].ToDay}");
    Check("two transfers, the first one free", best.Transfers == 2 && best.Gil == 50_000, $"{best.Gil}");
    Check("every unfinished achievement has a step", p.Done!.Count + plan.Steps.SelectMany(s => s.Achievements).Select(a => a.Id).Distinct().Count() == 72,
        $"{plan.Steps.SelectMany(s => s.Achievements).Select(a => a.Id).Distinct().Count()}");
    Check("stays don't overlap and each lasts 15 days", best.Stays.Zip(best.Stays.Skip(1)).All(x => x.First.ToDay == x.Second.FromDay) && best.Stays.Skip(1).All(s => s.ToDay - s.FromDay >= 15));
}
{
    Console.WriteLine("\nMaelstrom finished, Flames half way, all ranked");
    var p = Made(1, [11, 9, 9]);
    Finish(p, 1); Finish(p, 0);
    Finish(p, 3, Counter.Enlist, Counter.CompanyLeves, Counter.UniqueLeves);
    var plan = Planner.Build(data, p, pace);
    Print(plan);
    Check("says to switch now", plan.Switch.SwitchNow);
    Check("every transfer costs gil once the free one is used", plan.Switch.Best!.Gil == 50_000 * plan.Switch.Best.Transfers);
    p.TransferReadyUtc = p.TakenUtc.AddDays(9);
    Check("waits out the 15 days", Planner.Build(data, p, pace).Switch.Best!.Stays[0].ToDay == 9);
}
{
    var p = Made(1, [11, 11, 11]);
    foreach (var g in new[] { 0, 1, 2, 3 }) Finish(p, g);
    var plan = Planner.Build(data, p, pace);
    Check("all done: no steps and no switch", plan.Steps.Count == 0 && !plan.Switch.SwitchNow && plan.Switch.Best?.Transfers is null or 0, plan.Switch.Headline);
    Check("pages read 9, 21, 21, 21", string.Join(",", new[] { 0, 1, 2, 3 }.Select(g => p.Page(data, g).Done)) == "9,21,21,21");
    p.Done!.RemoveWhere(id => data.Achievements.Any(a => a.Id == id && a.Gc == 2 && a.Counter is Counter.CompanyLeves));
    Check("only leves left for a company you're not in: switch unless they count", Planner.Build(data, p, pace).Switch.SwitchNow);
    p.CrossLeves = CrossLeves.Count;
    Check("and no switch when they do", !Planner.Build(data, p, pace).Switch.SwitchNow);
}
{
    var p = Made(1, [3, 0, 0]);
    var plan = Planner.Build(data, p, pace);
    Check("a corporal-to-be ranks up first", plan.Steps[0].Title.StartsWith("Rank up"), plan.Steps[0].Title);
    Check("and is only sent to the starting camps", Planner.SuggestLeves(data, p, 1, true) is { Count: > 0 } l && l.All(x => x.Level <= 25));
    p.Ranks[0] = 5;
    Check("a sergeant also gets the level 30-40 camps, not Mor Dhona", Planner.SuggestLeves(data, p, 1, true) is var l2 && l2.Any(x => x.Level == 40) && l2.All(x => x.Level < 45));
    p.ClassLevels.Clear();
    var none = Planner.Build(data, p, pace);
    Check("no crafters: says so instead of inventing a date", none.Switch.Best!.Finishes == false && none.Steps.Any(s => s.Blocked == "No crafter unlocked"), none.Switch.Headline);
    var low = Made(1, [9, 0, 0]);
    Finish(low, 0); Finish(low, 2); Finish(low, 3); Finish(low, 1);
    low.Done!.RemoveWhere(id => data.Achievements.Any(a => a.Id == id && a.Gc == 1 && a.Counter == Counter.SealsEarned));
    foreach (var c in low.ClassLevels.Keys.ToList()) low.ClassLevels[c] = 20;
    low.Seals[0] = 0;
    // 456,000 seals left (44,000 paid for promotions) at 8 x 154 + 3 x 231 = 1,925 a day: 237 days.
    Check("seals alone: days from the mission rewards", Planner.Build(data, low, pace) is var sp && sp.Steps.Count == 1 && sp.Steps[0].Days == 237 && sp.Switch.Best!.Days == 237, $"{sp.Steps.Count} steps, {sp.Steps[0].Days}, {sp.Switch.Best!.Days}");
    Check("not enlisted", Planner.Build(data, Made(0, [0, 0, 0]), pace).Switch.Headline == "Join a Grand Company first.");
}
{
    var p = Made(1, [9, 0, 0]);
    var top = data.Chain(Counter.UniqueLeves, 2).Last();
    Check("no history, nothing shown", !LeveTest.ShownByHistory(data, p));
    p.Counts[top.Id] = 3;
    Check("a count for a company never joined settles it", LeveTest.ShownByHistory(data, p));
    Check("a count that moved, and one that didn't", LeveTest.Judge(3, 4) == CrossLeves.Count && LeveTest.Judge(3, 3) == CrossLeves.OwnOnly);
    Check("counts use the report over finished tiers", p.Count(data, Counter.UniqueLeves, 2) == 3);
    var back = JsonSerializer.Deserialize<Progress>(JsonSerializer.Serialize(p))!;
    Check("a saved snapshot plans the same", Planner.Build(data, back, pace).Switch.Headline == Planner.Build(data, p, pace).Switch.Headline
        && back.Counts[top.Id] == 3);
}
Console.WriteLine(fails == 0 ? "\nAll checks passed" : $"\n{fails} FAILED");
return fails;

sealed class LuminaSheets(GameData gd) : ISheets
{
    public ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T> => gd.GetExcelSheet<T>()!;
    public SubrowExcelSheet<T> Subrows<T>() where T : struct, IExcelSubrow<T> => gd.GetSubrowExcelSheet<T>()!;
}
