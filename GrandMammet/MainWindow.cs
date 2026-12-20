using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using GrandMammet.Core;
using RancourousIvory.Theme;

namespace GrandMammet;

public sealed class MainWindow : ThemedWindow
{
    private readonly Plugin plugin;
    private bool openSettings;
    private string snapshotPath = "";
    private static readonly string[] CrossChoices = ["Not known", "They count", "Only your own company's"];

    public MainWindow(Plugin plugin) : base("Grand Mammet###GrandMammet")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(520, 320), MaximumSize = new Vector2(1600, 1400) };
        Size = new Vector2(720, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void OpenSettings()
    {
        IsOpen = true;
        openSettings = true;
    }

    public override void Draw()
    {
        if (!ImGui.BeginTabBar("tabs")) return;
        Tab("Plan", DrawPlan, true);
        Tab("Achievements", DrawAchievements, true);
        Tab("Switching", DrawSwitching, true);
        if (plugin.Config.ShowChecks) Tab("Checks", DrawChecks, true);
        Tab("Settings", DrawSettings, false, openSettings);
        openSettings = false;
        ImGui.EndTabBar();
    }

    private void Tab(string name, Action draw, bool needsCharacter, bool select = false)
    {
        if (!ImGui.BeginTabItem(name, select ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None)) return;
        if (ImGui.BeginChild(name))
        {
            if (plugin.State.Valid || !needsCharacter) draw();
            else Wrapped("Log in to a character.", MammetTheme.Muted);
        }
        ImGui.EndChild();
        ImGui.EndTabItem();
    }

    private static void Wrapped(string text, Vector4? colour = null)
    {
        ImGui.PushTextWrapPos(0);
        ImGui.PushStyleColor(ImGuiCol.Text, colour ?? MammetTheme.Text);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
        ImGui.PopTextWrapPos();
    }

    private static void Bullet(string text)
    {
        ImGui.Bullet();
        ImGui.SameLine();
        Wrapped(text);
    }

    private void DrawTop()
    {
        var p = plugin.State.Progress;
        var gc = p.GrandCompany;
        Wrapped(gc == 0 ? "No Grand Company" : $"{GcData.Names[gc]} · {plugin.Data.RankName(gc, p.Rank(gc))} · {p.Seals[gc - 1]:N0} seals");
        if (p.Done == null)
            Wrapped("The game hasn't loaded your achievements yet. Open the Achievements window once, or press Refresh counts.", MammetTheme.Warn);
        var waiting = plugin.Waiting;
        if (waiting > 0) ImGui.BeginDisabled();
        if (ImGui.Button(waiting > 0 ? $"Refreshing, {waiting} to go###refresh" : "Refresh counts###refresh"))
            plugin.Refresh();
        if (waiting > 0) ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Asks the server for each unfinished count, as the Achievements window does when you click one.");
        ImGui.SameLine();
        Wrapped(plugin.Memory.CountsSeenUtc is { } at ? $"Last count read {at.ToLocalTime():MMM d, HH:mm}" : "Counts not read yet", MammetTheme.Muted);
    }

    private void DrawPlan()
    {
        DrawTop();
        if (plugin.Plan is not { } plan) return;
        ImGui.Spacing();
        Wrapped(plan.Switch.Headline, MammetTheme.Accent);
        var later = plugin.Config.HideLater;
        if (ImGui.Checkbox("Hide steps for other companies", ref later))
        {
            plugin.Config.HideLater = later;
            plugin.Config.Save();
        }
        if (plan.Steps.Count == 0)
            Wrapped("Every Grand Company achievement is done.", MammetTheme.Good);
        foreach (var tier in plan.Steps.GroupBy(s => s.Tier))
        {
            if (tier.Key == Tier.AfterTransfer && later) continue;
            ImGui.Spacing();
            MammetTheme.Heading(tier.Key switch
            {
                Tier.Blocker => "First: these hold other steps up",
                Tier.Daily => $"Every day: a missed day is lost (missions reset in {UntilReset()})",
                Tier.Allowances => $"Leve allowances: {plugin.State.Progress.Allowances}/{Rules.AllowanceCap}, +{Rules.AllowancesPerDay} a day",
                Tier.AnyTime => "Any time",
                _ => "After a transfer",
            });
            var i = 0;
            foreach (var s in tier) DrawStep(s, $"{tier.Key}{i++}");
        }
    }

    private static string UntilReset()
    {
        var now = DateTime.UtcNow;
        var next = now.Date.AddHours(Rules.SupplyResetHourUtc);
        if (next <= now) next = next.AddDays(1);
        return $"{(int)(next - now).TotalHours}:{(next - now).Minutes:00}";
    }

    private static string Estimate(Step s)
    {
        if (s.Days == int.MaxValue) return "can't finish at this pace";
        if (s.Minutes == 0) return $"{s.Days} day{(s.Days == 1 ? "" : "s")} of the missions above";
        var hands = s.Minutes < 60 ? $"{s.Minutes:0} min" : $"{s.Minutes / 60:0.#} h";
        return s.Days > 0 ? $"{s.Days} day{(s.Days == 1 ? "" : "s")}, about {hands} of play" : $"about {hands}";
    }

    private void DrawStep(Step s, string id)
    {
        ImGui.PushID(id);
        ImGui.TextColored(s.Blocked.Length > 0 ? MammetTheme.Muted : MammetTheme.Text, s.Title);
        ImGui.SameLine();
        ImGui.TextColored(MammetTheme.Muted, Estimate(s));
        if (s.Target > 1)
            MammetTheme.Progress(s.Now / (float)s.Target, new Vector2(-1, 0), $"{(s.AtLeast ? "at least " : "")}{s.Now:N0}/{s.Target:N0}");
        Wrapped(s.Detail, MammetTheme.Muted);
        if (s.Blocked.Length > 0)
            Wrapped(s.Blocked + ".", MammetTheme.Warn);
        if (s.Place is { } l)
        {
            if (ImGui.SmallButton("Map")) plugin.Flag(l);
            if (Plugin.LeveMammetLoaded)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("Open Leve Mammet")) Plugin.OpenLeveMammet();
            }
            Wrapped($"Try {l.Levemete}, {l.Place} ({l.X:0.0}, {l.Y:0.0}): \"{l.Name}\" Lv {l.Level}.", MammetTheme.Info);
        }
        if (s.Achievements.Count > 0)
            Wrapped("For: " + string.Join(", ", s.Achievements.Select(a => a.Name)), MammetTheme.Soft);
        ImGui.Spacing();
        ImGui.PopID();
    }

    private void DrawAchievements()
    {
        var p = plugin.State.Progress;
        var hide = plugin.Config.HideDone;
        if (ImGui.Checkbox("Hide finished", ref hide))
        {
            plugin.Config.HideDone = hide;
            plugin.Config.Save();
        }
        Wrapped("The same four lists as Grand Company in the game's Achievements window.", MammetTheme.Muted);
        for (var gc = 0; gc <= 3; gc++)
        {
            var (done, total, points, all) = p.Page(plugin.Data, gc);
            var head = p.Done == null ? $"{total} achievements, {all} points" : $"{done}/{total}, {points}/{all} points";
            if (!ImGui.CollapsingHeader($"{(gc == 0 ? "General" : GcData.Names[gc])}: {head}###page{gc}",
                    gc == p.GrandCompany ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None)) continue;
            foreach (var a in plugin.Data.Achievements.Where(a => a.Gc == gc).OrderBy(a => a.Counter).ThenBy(a => a.Target))
            {
                var ok = p.IsDone(a);
                if (ok && hide) continue;
                ImGui.TextColored(ok ? MammetTheme.Good : MammetTheme.Text, (ok ? "Done: " : "") + a.Name);
                if (!ok && a.Target > 1)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(MammetTheme.Accent, $"{Math.Min(a.Target, p.Count(plugin.Data, a.Counter, gc)):N0}/{a.Target:N0}");
                }
                ImGui.Indent();
                Wrapped(a.Description + (a.Reward.Length > 0 ? $" Reward: {a.Reward}." : ""), MammetTheme.Muted);
                ImGui.Unindent();
            }
        }
        if (!ImGui.CollapsingHeader("Related, on the PvP pages (not in the plan)")) return;
        Wrapped("These name a company too. PvP rank belongs to the company you're in. Frontline puts you on a random team, so its wins don't depend on your company.", MammetTheme.Muted);
        foreach (var r in plugin.Data.Related)
        {
            var ok = p.Done?.Contains(r.Id) == true;
            if (ok && hide) continue;
            Bullet($"{r.Name} ({GcData.ShortNames[r.Gc]}){(ok ? ", done" : "")}");
        }
    }

    private void DrawSwitching()
    {
        if (plugin.Plan is not { } plan) return;
        var p = plugin.State.Progress;
        var s = plan.Switch;
        Wrapped(s.Headline, s.SwitchNow ? MammetTheme.Good : MammetTheme.Accent);
        foreach (var w in s.Why) Bullet(w);

        if (s.Best is { Stays.Count: > 1 } best)
        {
            ImGui.Spacing();
            MammetTheme.Heading("The route");
            RouteLine(best, true);
            foreach (var r in s.Others.Take(5)) RouteLine(r, false);
            Wrapped("Days count from today at the pace in Settings. Lost allowances are the ones the 100 cap would cost you.", MammetTheme.Muted);
        }
        if (s.BeforeYouGo.Count > 0)
        {
            ImGui.Spacing();
            MammetTheme.Heading("Before you transfer");
            foreach (var b in s.BeforeYouGo) Bullet(b);
        }

        ImGui.Spacing();
        MammetTheme.Heading("Do other companies' leves count?");
        Wrapped(p.CrossLeves switch
        {
            CrossLeves.Count => "Yes. The plan spends allowances on any company's leves without a transfer.",
            CrossLeves.OwnOnly => "No. The plan does each company's leves while you're in it.",
            _ => "Not known yet. The game lets any Grand Company member take every company's leves, but doesn't say whether the achievements count them. "
                 + "To find out: press Refresh counts on the Plan tab, then finish one leve you've never done for another company. Grand Mammet checks whether the count moved. If it did, leves stop holding up your transfers.",
        }, p.CrossLeves == CrossLeves.Unproven ? MammetTheme.Warn : MammetTheme.Text);
        if (p.CrossLeves == CrossLeves.Unproven && plan.TestLeve is { } test)
        {
            if (ImGui.SmallButton("Map")) plugin.Flag(test);
            ImGui.SameLine();
            Wrapped($"For example \"{test.Name}\" Lv {test.Level} for the {GcData.Names[test.GrandCompany]}, from {test.Levemete} in {test.Place}.", MammetTheme.Info);
        }
        var cross = (int)plugin.Memory.CrossLeves;
        ImGui.SetNextItemWidth(220);
        if (ImGui.Combo("Set by hand", ref cross, CrossChoices, CrossChoices.Length))
        {
            plugin.Memory.CrossLeves = (CrossLeves)cross;
            plugin.Changed();
        }

        ImGui.Spacing();
        var days = p.TransferReadyUtc is { } t ? Math.Max(0, (int)Math.Ceiling((t - DateTime.UtcNow).TotalDays)) : 0;
        ImGui.SetNextItemWidth(120);
        if (ImGui.InputInt("Days until you can transfer", ref days))
        {
            days = Math.Clamp(days, 0, Rules.TransferCooldownDays);
            plugin.Memory.TransferReadyUtc = days == 0 ? null : DateTime.UtcNow.AddDays(days);
            plugin.Changed();
        }
        Wrapped("Set this if you transferred in the last 15 days without Grand Mammet running. Another company's personnel officer tells you how long is left.", MammetTheme.Muted);
    }

    private static void RouteLine(RoutePlan r, bool best)
    {
        var stays = string.Join(", then ", r.Stays.Select(s => $"{GcData.ShortNames[s.Gc]} {s.ToDay - s.FromDay} days"));
        Wrapped($"{(best ? "Best: " : "")}{stays}. {(r.Finishes ? $"{r.Days} days" : "Doesn't finish")}, {r.Transfers} transfer{(r.Transfers == 1 ? "" : "s")}, {r.Gil:N0} gil, {r.Wasted} allowances lost.",
            best ? MammetTheme.Good : MammetTheme.Muted);
    }

    private void DrawChecks()
    {
        var p = plugin.State.Progress;
        foreach (var gc in GcData.Companies)
            Bullet($"{GcData.Names[gc]}: rank {p.Rank(gc)}, seals {p.Seals[gc - 1]:N0}, hunting log {p.Count(plugin.Data, Counter.HuntingLog, gc)}/30, leves done at least once {plugin.Data.Leves.Leves.Count(l => l.GrandCompany == gc && p.LevesDone.Contains(l.Id))}");
        Bullet($"Achievement list loaded this session: {Plugin.UnlockState.IsAchievementListLoaded}; remembered: {p.Done?.Count.ToString() ?? "none"}");
        Bullet($"Crafters {p.CraftersReady}, gatherers {p.GatherersReady}, combat level {p.CombatLevel}, allowances {p.Allowances}");
        foreach (var (id, n) in p.Counts)
            Bullet($"Count {n} for {plugin.Data.Achievements.FirstOrDefault(a => a.Id == id)?.Name ?? id.ToString()}");
        if (ImGui.Button("Save snapshot"))
            snapshotPath = plugin.SaveSnapshot();
        if (snapshotPath.Length > 0)
            Wrapped("Saved to " + snapshotPath, MammetTheme.Muted);
    }

    private void DrawSettings()
    {
        var c = plugin.Config;
        var changed = ImGui.Checkbox("Show progress in the server info bar", ref c.ShowServerInfoBar);
        changed |= ImGui.Checkbox("Refresh counts when the window opens (if over 10 minutes old)", ref c.AskServer);
        changed |= ImGui.Checkbox("Show the Checks tab", ref c.ShowChecks);
        ImGui.Spacing();
        MammetTheme.Heading("Your pace");
        Wrapped("Daily limits come from the game. The minutes are rough guesses: change them to match how you play.", MammetTheme.Muted);
        var x = c.Pace;
        ImGui.PushItemWidth(180);
        changed |= Whole("Days played a week", x.DaysPerWeek, 1, 7, v => x.DaysPerWeek = v);
        changed |= Whole("Supply missions a day", x.SupplyPerDay, 0, Rules.SupplyPerDay, v => x.SupplyPerDay = v);
        changed |= Whole("Provisioning missions a day", x.ProvisioningPerDay, 0, Rules.ProvisioningPerDay, v => x.ProvisioningPerDay = v);
        changed |= Whole("Most company leves a day", x.LevesPerDay, 0, 50, v => x.LevesPerDay = v);
        changed |= Whole("Other seals a day (expert delivery, FATEs)", x.OtherSealsPerDay, 0, 50_000, v => x.OtherSealsPerDay = v);
        changed |= Minutes("Minutes per company leve", x.LeveMinutes, v => x.LeveMinutes = v);
        changed |= Minutes("Minutes per supply mission", x.SupplyMinutes, v => x.SupplyMinutes = v);
        changed |= Minutes("Minutes per provisioning mission", x.ProvisioningMinutes, v => x.ProvisioningMinutes = v);
        changed |= Minutes("Minutes per hunting log entry", x.HuntMinutes, v => x.HuntMinutes = v);
        changed |= Minutes("Minutes per command mission", x.CommandMinutes, v => x.CommandMinutes = v);
        ImGui.PopItemWidth();
        if (changed) plugin.Changed();
    }

    private static bool Whole(string label, int value, int min, int max, Action<int> set)
    {
        if (!ImGui.SliderInt(label, ref value, min, max)) return false;
        set(Math.Clamp(value, min, max));
        return true;
    }

    private static bool Minutes(string label, double value, Action<double> set)
    {
        var v = (float)value;
        if (!ImGui.SliderFloat(label, ref v, 0.5f, 60f, "%.1f")) return false;
        set(Math.Clamp(v, 0.5f, 60f));
        return true;
    }
}
