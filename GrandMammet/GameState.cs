using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using GrandMammet.Core;
using LeveMammet;
using GameAchievement = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement;

namespace GrandMammet;

/// <summary>Reads the character. Only <see cref="AskForList"/> and <see cref="AskForCount"/> send anything to the server.</summary>
public sealed unsafe class GameState(GcData data)
{
    public bool Valid { get; private set; }
    public ulong ContentId { get; private set; }
    public Progress Progress { get; private set; } = new();

    /// <summary>Something worth saving changed.</summary>
    public bool Dirty { get; set; }

    private HashSet<uint>? levesBefore;
    private (int Gc, int Before)? pendingTest;
    private (uint Id, uint Count) lastSeen;

    /// <summary>Counts read since login or the last transfer: only these are fresh enough to start the leve test from.</summary>
    private readonly HashSet<uint> fresh = new();

    public void Reset()
    {
        Valid = false;
        levesBefore = null;
        pendingTest = null;
        fresh.Clear();
    }

    public void Read(Func<ulong, CharacterMemory> memoryFor, DateTime now)
    {
        var ps = PlayerState.Instance();
        var im = InventoryManager.Instance();
        var qm = QuestManager.Instance();
        var mn = MonsterNoteManager.Instance();
        if (ps == null || im == null || qm == null || mn == null || ps->ContentId == 0)
        {
            Valid = false;
            return;
        }
        if (ps->ContentId != ContentId)
        {
            Reset();
            ContentId = ps->ContentId;
        }
        var mem = memoryFor(ContentId);
        ReadList(mem);

        var p = new Progress
        {
            TakenUtc = now, GrandCompany = ps->GrandCompany, Allowances = qm->NumLeveAllowances,
            Done = mem.Done == null ? null : new HashSet<uint>(mem.Done), Counts = new Dictionary<uint, int>(mem.Counts),
        };
        for (var i = 0; i < 3; i++)
        {
            p.Ranks[i] = ps->GCRanks[i];
            p.Seals[i] = (int)im->GetCompanySeals((byte)(i + 1));
        }
        var levels = ps->ClassJobLevels;
        foreach (var (cj, idx) in data.Leves.ExpArrayIndex)
            if (cj is >= LeveData.CRP and <= LeveData.FSH && idx >= 0 && idx < levels.Length)
                p.ClassLevels[cj] = levels[idx];
        foreach (var cj in data.Leves.CombatClassJobs)
            if (data.Leves.ExpArrayIndex.GetValueOrDefault(cj, -1) is var idx and >= 0 && idx < levels.Length)
                p.CombatLevel = Math.Max(p.CombatLevel, levels[idx]);
        foreach (var l in data.Leves.Leves)
            if (l.Kind == LeveKind.Company && qm->IsLevequestComplete((ushort)l.Id))
                p.LevesDone.Add(l.Id);
        foreach (var gc in GcData.Companies)
            p.HuntLeft[gc] = ReadLog(mn, gc);

        // A transfer while the plugin runs starts the 15 days.
        if (mem.LastCompany != p.GrandCompany)
        {
            if (mem.LastCompany != 0 && p.GrandCompany != 0)
                mem.TransferReadyUtc = now.AddDays(Rules.TransferCooldownDays);
            mem.LastCompany = p.GrandCompany;
            pendingTest = null;
            fresh.Clear();
            Dirty = true;
        }
        p.TransferReadyUtc = mem.TransferReadyUtc;

        if (mem.CrossLeves == CrossLeves.Unproven && LeveTest.ShownByHistory(data, p))
        {
            mem.CrossLeves = CrossLeves.Count;
            Dirty = true;
        }
        WatchTest(p, mem);
        p.CrossLeves = mem.CrossLeves;
        Progress = p;
        Valid = true;
    }

    /// <summary>Raised when the leve test needs a fresh count.</summary>
    public event Action<uint>? WantCount;

    /// <summary>A leve finished for another company starts the test; that company's last count is the baseline.</summary>
    private void WatchTest(Progress p, CharacterMemory mem)
    {
        if (levesBefore != null && mem.CrossLeves == CrossLeves.Unproven && pendingTest == null)
            foreach (var id in p.LevesDone.Where(id => !levesBefore.Contains(id)))
                if (data.Leves.ById[id].GrandCompany is var gc && gc != p.GrandCompany
                    && data.Chain(Counter.UniqueLeves, gc).LastOrDefault() is { } top && fresh.Contains(top.Id)
                    && mem.Counts.TryGetValue(top.Id, out var before) && before < top.Target)
                {
                    pendingTest = (gc, before);
                    WantCount?.Invoke(top.Id);
                    break;
                }
        levesBefore = new HashSet<uint>(p.LevesDone);
    }

    /// <summary>Kills still needed per entry. The game keeps the log rank in progress, and kills within that rank only.</summary>
    private int[] ReadLog(MonsterNoteManager* mn, int gc)
    {
        var log = data.HuntingLog[gc];
        var left = new int[log.Length];
        var info = mn->RankData[7 + gc]; // logs 8, 9 and 10 (GrandCompany.MonsterNote)
        for (var i = 0; i < log.Length; i++)
        {
            var rank = log[i].Index / Rules.HuntEntriesPerRank;
            if (rank < info.Rank) continue;
            for (var t = 0; t < log[i].Targets.Length; t++)
                left[i] += Math.Max(0, log[i].Targets[t].Count
                    - (rank == info.Rank ? info.RankData[log[i].Index % Rules.HuntEntriesPerRank].Counts[t] : 0));
        }
        return left;
    }

    private void ReadList(CharacterMemory mem)
    {
        if (!Plugin.UnlockState.IsAchievementListLoaded)
            return;
        var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Achievement>();
        var done = data.Achievements.Select(a => a.Id).Concat(data.Related.Select(a => a.Id))
            .Where(id => sheet.TryGetRow(id, out var row) && Plugin.UnlockState.IsAchievementComplete(row)).ToHashSet();
        if (mem.Done != null && mem.Done.SetEquals(done))
            return;
        mem.Done = done;
        Dirty = true;
    }

    /// <summary>
    /// Picks up the count of whichever achievement the game last asked about: ours, or one you clicked in the Achievements
    /// window. Runs every frame; true when a Grand Company count is new.
    /// </summary>
    public bool WatchCounts(CharacterMemory mem, DateTime now)
    {
        var a = GameAchievement.Instance();
        if (a == null || a->ProgressRequestState != GameAchievement.AchievementState.Loaded)
            return false;
        var id = a->ProgressAchievementId;
        if (id == lastSeen.Id && a->ProgressCurrent == lastSeen.Count)
            return false;
        lastSeen = (id, a->ProgressCurrent);
        if (data.Achievements.FirstOrDefault(x => x.Id == id) is not { } ach || !GcData.IsCounted(ach.Counter))
            return false;
        var count = (int)a->ProgressCurrent;
        mem.Counts[id] = count;
        mem.CountsSeenUtc = now;
        fresh.Add(id);
        if (pendingTest is { } t && ach.Counter == Counter.UniqueLeves && ach.Gc == t.Gc)
        {
            mem.CrossLeves = LeveTest.Judge(t.Before, count);
            pendingTest = null;
        }
        Dirty = true;
        return true;
    }

    /// <summary>The top unfinished tier of each counter: every tier shares the counter, so one answer covers the chain.</summary>
    public IEnumerable<uint> CountsToAsk(CharacterMemory mem) =>
        data.Achievements.Where(a => GcData.IsCounted(a.Counter))
            .GroupBy(a => (a.Counter, a.Gc)).Select(g => g.MaxBy(a => a.Target)!)
            .Where(a => mem.Done?.Contains(a.Id) != true).Select(a => a.Id);

    public void AskForCount(uint id)
    {
        var a = GameAchievement.Instance();
        if (a == null) return;
        a->RequestAchievementProgress(id);
        // Take the answer even if the number comes back the same, but never the old answer still sitting there.
        if (a->ProgressRequestState != GameAchievement.AchievementState.Loaded)
            lastSeen = default;
    }

    public static void AskForList()
    {
        var a = GameAchievement.Instance();
        if (a != null && !a->IsLoaded())
            a->RequestCompletedAchievements();
    }
}
