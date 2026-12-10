using CohBoardGame.Ai;
using CohBoardGame.Model;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Viewer.Board;

/// <summary>
/// The universal commanders (docs/RULES.md CMD-5 to CMD-13): picking one, unlocking its tiers, placing the free units,
/// and the abilities. In a match each is allowed only in its step (<see cref="MatchFlow.WhyNot"/>): picking and trading XP
/// at any time; unlocking, Elite Vehicles and paid healing on the team's purchase pick; free units in the Supply Phase;
/// production and Panther Advance in the team's Maneuver turn.
/// </summary>
public sealed partial class BoardSession
{
    /// <summary>A free commander unit being placed: the player taps one of the highlighted spawn hexes.</summary>
    /// <param name="Options">For the fully upgraded Infantry: the option picked for each upgrade slot.</param>
    public sealed record FreeUnitPlacement(TeamId Team, int Tier, UnitProfile Profile, int[] Options);

    /// <summary>The free unit the next tap on a highlighted hex places (null: none).</summary>
    public FreeUnitPlacement? PlacingFree { get; private set; }

    public CommanderState? CommanderOf(TeamId team) => State.CommanderOf(team);

    /// <summary>The commanders the team may pick in this game (the core ones only if the match deals them).</summary>
    public IEnumerable<Commander> AvailableCommanders(TeamId team) => CommanderRules.Available(Game, team);

    /// <summary>
    /// Why the action may not be taken now (null: it may): in a match, the step it belongs to; on a free board, anything
    /// the rules allow. Used to enable the commander's buttons in the right phase only.
    /// </summary>
    public string? WhyNotNow(GameAction action) => Flow is { } flow ? WhyNot(flow, action) : null;

    /// <summary>Units the team can buy only through its commander (the Command Panther, Elite Vehicle Doctrine tier 3).</summary>
    public IEnumerable<UnitProfile> CommanderUnits(TeamId team) => CommanderRules.UnitsFor(State, team);

    /// <summary>The team picks its commander (once; it cannot switch).</summary>
    public void ChooseCommander(TeamId team, Commander commander) => Do(new ChooseCommander(team, commander.Name), select: false);

    /// <summary>Unlocks the team's next commander tier for its XP; a tier with a free unit starts placing it.</summary>
    public void UnlockCommanderTier(TeamId team)
    {
        if (CommanderOf(team)?.Next is not { } next)
            return;
        if (Do(new UnlockCommanderTier(team, next.Number), select: false) && next.FreeUnit is not null
            && CommanderRules.FreeUnitChoices(Game, team, next.Number).FirstOrDefault() is { } first)
        {
            var text = Message;
            StartFreeUnit(team, next.Number, first);
            Message = $"{text} Pick the free unit and tap a highlighted spawn hex.";
        }
    }

    /// <summary>The units the team may pick for a tier's free unit now.</summary>
    public IReadOnlyList<UnitProfile> FreeUnitChoices(TeamId team, int tier) => CommanderRules.FreeUnitChoices(Game, team, tier).ToList();

    /// <summary>Starts placing a tier's free unit: its spawn hexes are highlighted until a tap places it (or Cancel).</summary>
    public void StartFreeUnit(TeamId team, int tier, UnitProfile profile)
    {
        Tool = Tool.Select;
        Selected = null;
        PlacingFree = new FreeUnitPlacement(team, tier, profile, new int[profile.Upgrades.Length]);
        Message = $"Free {profile.Name} (commander tier {tier}): tap a highlighted spawn hex.";
        Refresh();
    }

    /// <summary>For the fully upgraded free Infantry: picks the option of one "OR" upgrade.</summary>
    public void PickFreeUnitOption(int slot, int option)
    {
        if (PlacingFree is { } placing && slot < placing.Options.Length)
        {
            var options = placing.Options.ToArray();
            options[slot] = option;
            PlacingFree = placing with { Options = options };
        }
    }

    public void CancelFreeUnit()
    {
        PlacingFree = null;
        Message = "Cancelled: the free unit waits to be placed.";
        Refresh();
    }

    /// <summary>Whether the free unit comes with all its upgrades (the player picks each "OR").</summary>
    public bool FreeUnitUpgraded(FreeUnitPlacement placing) =>
        CommanderOf(placing.Team)?.Commander.Tier(placing.Tier).FreeUnit == FreeUnitKind.UpgradedInfantry;

    private void PlaceFreeUnit(FreeUnitPlacement placing, HexCoord hex)
    {
        var options = FreeUnitUpgraded(placing) ? placing.Options : null;
        if (Do(new SpawnCommanderUnit(placing.Team, placing.Tier, placing.Profile.Name, hex,
                Sandbox.StartFacing(State.Map, placing.Team, placing.Profile), options)))
        {
            PlacingFree = null;
        }
    }

    /// <summary>The selected Infantry takes a No Fire die to produce <paramref name="resource"/>, or drops it (null).</summary>
    public void ToggleProduction(ResourceType? resource) => Act(unit => new ToggleProduction(unit.Id, resource));

    /// <summary>The selected vehicle swaps its Speed Dice for a Defense die (Elite Vehicle, a free purchase).</summary>
    public void MakeElite() => Act(unit => new MakeEliteVehicle(unit.Id));

    /// <summary>Heals (Infantry) or repairs (vehicles) the selected unit by 1 for 2 Munitions.</summary>
    public void CommanderHeal() => Act(unit => new CommanderHeal(unit.Id));

    /// <summary>The selected Command Panther advances: it and the adjacent Infantry get a Speed Die this round.</summary>
    public void PantherAdvance() => Act(unit => new PantherAdvance(unit.Id));

    /// <summary>With every tier unlocked: 2 XP for 1 of a resource.</summary>
    public void TradeExperience(TeamId team, ResourceType resource) => Do(new TradeExperience(team, resource), select: false);
}
