using System;
using System.Collections.Generic;
using Dalamud.Configuration;
using GrandMammet.Core;

namespace GrandMammet;

/// <summary>What's remembered for one character between sessions.</summary>
[Serializable]
public sealed class CharacterMemory
{
    /// <summary>Finished Grand Company achievements, or null until the game has loaded the list once.</summary>
    public HashSet<uint>? Done;
    public Dictionary<uint, int> Counts = new();
    public DateTime? CountsSeenUtc;

    /// <summary>The company at the last read, to notice a transfer.</summary>
    public int LastCompany;
    public DateTime? TransferReadyUtc;
    public CrossLeves CrossLeves;
}

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public bool ShowServerInfoBar = true;

    /// <summary>Ask the server for the counts when the window opens and they're over 10 minutes old. Off by default.</summary>
    public bool AskServer = false;
    public bool ShowChecks = false;
    public bool HideDone = true;
    public bool HideLater = false;
    public Pace Pace = new();
    public Dictionary<ulong, CharacterMemory> Characters = new();

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
