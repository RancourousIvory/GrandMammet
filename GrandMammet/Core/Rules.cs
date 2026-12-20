namespace GrandMammet.Core;

/// <summary>
/// Grand Company rules the sheets don't hold as numbers. Each names where it comes from; "officer" is the personnel
/// officer's own dialogue in the game files (custom/000/ComDefGrandCompanyOfficer_00073, with the row).
/// </summary>
public static class Rules
{
    /// <summary>Rank that may transfer out and open the squadron barracks (officer 126, 49; quest "Squadron and Commander").</summary>
    public const int SecondLieutenant = 9;

    /// <summary>Company leves at the level 30–40 camps (GuildleveAssignmentTalk 25.36, 27.36, 29.36, 30.36, 31.36).</summary>
    public const int SergeantThirdClass = 5;

    /// <summary>Company leves in Mor Dhona, level 45 (GuildleveAssignmentTalk 32.36).</summary>
    public const int ChiefSergeant = 8;

    /// <summary>Days between transfers (officer 50; HowToPage 680).</summary>
    public const int TransferCooldownDays = 15;

    /// <summary>Fee for every transfer but the first, which is free (officer 39, 51).</summary>
    public const int TransferFee = 50_000;

    /// <summary>Three allowances every 12 hours, held up to 100 (GuildleveAssignment 39).</summary>
    public const int AllowancesPerDay = 6;
    public const int AllowanceCap = 100;

    /// <summary>One request a day for each crafter and gatherer (the 11 columns of GCSupplyDuty).</summary>
    public const int SupplyPerDay = 8;
    public const int ProvisioningPerDay = 3;

    /// <summary>Supply and provisioning requests change at 20:00 UTC.</summary>
    public const int SupplyResetHourUtc = 20;

    /// <summary>A squadron mission takes 18 hours and only one runs at a time (ComArmGcArmyOfficer 142).</summary>
    public const int SquadronMissionHours = 18;

    public const int HuntEntriesPerRank = 10;
    public const int HuntEntries = 30;

    /// <summary>Your rank needed to take a company leve, by its level (the camps that give it).</summary>
    public static int LeveRank(int level) => level >= 45 ? ChiefSergeant : level >= 30 ? SergeantThirdClass : 0;

    /// <summary>Company rank needed for a hunting log rank (0-based): the second needs sergeant third class, the third second lieutenant.</summary>
    public static int HuntRankGate(int logRank) => logRank switch { 0 => 1, 1 => SergeantThirdClass, _ => SecondLieutenant };
}
