using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using GrandMammet.Core;
using LeveMammet;

namespace GrandMammet;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IDtrBar DtrBar { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IUnlockState UnlockState { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;

    private const string Command = "/gcplan";
    private static readonly TimeSpan AskGap = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan CountsStale = TimeSpan.FromMinutes(10);

    public Configuration Config { get; }
    public GcData Data { get; }
    public GameState State { get; }
    public Plan? Plan { get; private set; }
    public CharacterMemory Memory { get; private set; } = new();

    private readonly WindowSystem windows = new("GrandMammet");
    private readonly MainWindow window;
    private readonly IDtrBarEntry dtr;
    private readonly Queue<uint> asks = new();
    private DateTime lastAsk, lastRead;
    private bool wasOpen, readFailed;
    private string planKey = "";
    private System.Threading.Tasks.Task<Plan>? planTask;

    /// <summary>Counts still to come from the last refresh.</summary>
    public int Waiting => asks.Count;

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        var sheets = new DalamudSheets(DataManager);
        Data = new GcData(sheets, new LeveData(sheets, LeveGiver.Embedded()));
        State = new GameState(Data);
        State.WantCount += Ask;
        window = new MainWindow(this);
        windows.AddWindow(window);
        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Grand Mammet. '/gcplan checks' shows or hides a tab of raw readings.",
        });
        dtr = DtrBar.Get("Grand Mammet");
        dtr.OnClick = _ => window.Toggle();
        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += window.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += window.OpenSettings;
        Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        Framework.Update -= OnUpdate;
        State.WantCount -= Ask;
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= window.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= window.OpenSettings;
        CommandManager.RemoveHandler(Command);
        dtr.Remove();
        windows.RemoveAllWindows();
    }

    private CharacterMemory MemoryFor(ulong id)
    {
        if (!Config.Characters.TryGetValue(id, out var m))
            Config.Characters[id] = m = new CharacterMemory();
        return Memory = m;
    }

    private void OnUpdate(IFramework _)
    {
        if (!ClientState.IsLoggedIn)
        {
            if (Plan == null && !State.Valid) return;
            State.Reset();
            asks.Clear();
            Plan = null;
            planTask = null; // a plan still being worked out belongs to the last character
            planKey = "";
            dtr.Shown = false;
            return;
        }
        var now = DateTime.UtcNow;
        try
        {
            if (State.Valid && State.WatchCounts(Memory, now))
                lastRead = DateTime.MinValue;
            if (window.IsOpen && !wasOpen && State.Valid && Config.AskServer && !(now - Memory.CountsSeenUtc < CountsStale))
                Refresh();
            wasOpen = window.IsOpen && State.Valid;
            if (State.Valid && now - lastAsk >= AskGap && asks.TryDequeue(out var id))
            {
                lastAsk = now;
                State.AskForCount(id);
            }
            if (now - lastRead >= TimeSpan.FromSeconds(window.IsOpen ? 2 : 10))
            {
                lastRead = now;
                State.Read(MemoryFor, now);
                if (State.Dirty)
                {
                    State.Dirty = false;
                    Config.Save();
                }
                UpdateDtr();
                StartPlan();
            }
            FinishPlan();
            readFailed = false;
        }
        catch (Exception e)
        {
            if (!readFailed) // once per streak, not every frame
                Log.Error(e, "Grand Mammet: could not read the character");
            readFailed = true;
        }
    }

    private void FinishPlan()
    {
        if (planTask is not { IsCompleted: true } done) return;
        planTask = null;
        if (done.IsCompletedSuccessfully) Plan = done.Result;
        else Log.Error(done.Exception!, "Grand Mammet: planning failed");
        UpdateDtr();
    }

    /// <summary>Plans again, in the background, when something the plan depends on changed.</summary>
    private void StartPlan()
    {
        if (planTask != null || !State.Valid) return;
        var p = State.Progress;
        var pace = JsonSerializer.Serialize(Config.Pace);
        var key = pace + JsonSerializer.Serialize(new
        {
            p.GrandCompany, p.Ranks, p.Seals, p.Done, p.Counts, p.HuntLeft, p.LevesDone, p.Allowances, p.CombatLevel, p.ClassLevels,
            p.CrossLeves, p.TransferReadyUtc, p.TakenUtc.Date,
        });
        if (key == planKey) return;
        planKey = key;
        var copy = JsonSerializer.Deserialize<Pace>(pace)!;
        planTask = System.Threading.Tasks.Task.Run(() => Planner.Build(Data, p, copy));
    }

    /// <summary>Asks for the achievement list if it isn't loaded, then each unfinished counter, two seconds apart.</summary>
    public void Refresh()
    {
        if (!State.Valid || asks.Count > 0) return;
        GameState.AskForList();
        foreach (var id in State.CountsToAsk(Memory)) asks.Enqueue(id);
    }

    private void Ask(uint id)
    {
        if (!asks.Contains(id)) asks.Enqueue(id);
    }

    private void UpdateDtr()
    {
        dtr.Shown = Config.ShowServerInfoBar && State.Valid && State.Progress.Done != null;
        if (!dtr.Shown) return;
        var p = State.Progress;
        dtr.Text = $"GC {Data.Achievements.Count(p.IsDone)}/{Data.Achievements.Count}";
        dtr.Tooltip = Plan is not { } plan ? "Open Grand Mammet"
            : plan.Switch.Headline + (plan.Steps.FirstOrDefault(s => s.Blocked.Length == 0) is { } next ? $"\nNext: {next.Title}" : "");
    }

    /// <summary>Writes the readings (no name or id) for the offline check, and returns the path.</summary>
    public string SaveSnapshot()
    {
        var dir = Path.Combine(PluginInterface.GetPluginConfigDirectory(), "snapshots");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"grand-{DateTime.Now:yyyy-MM-dd-HHmmss}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(State.Progress, new JsonSerializerOptions { WriteIndented = true }));
        return path;
    }

    public void Changed()
    {
        Config.Save();
        lastRead = DateTime.MinValue;
    }

    public void Flag(LeveInfo l)
    {
        if (l.HasLocation)
            GameGui.OpenMapWithMapLink(new MapLinkPayload(l.Territory, l.Map, l.X, l.Y));
    }

    public static bool LeveMammetLoaded => PluginInterface.InstalledPlugins.Any(p => p.InternalName == "LeveMammet" && p.IsLoaded);
    public static void OpenLeveMammet() => CommandManager.ProcessCommand("/leve");

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("checks", StringComparison.OrdinalIgnoreCase))
        {
            Config.ShowChecks = !Config.ShowChecks;
            Config.Save();
            if (Config.ShowChecks) window.IsOpen = true;
            return;
        }
        window.Toggle();
    }
}
