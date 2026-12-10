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
/// Commanders (docs/RULES.md CMD-1 to CMD-5): the hand drawn from the physical deck (typed in, or drawn by the tool),
/// picking one, unlocking its tiers, placing the free units, and the abilities. In a match each is allowed only in its
/// step (<see cref="MatchFlow.WhyNot"/>): picking and trading XP at any time; unlocking, Elite Vehicles, paid healing and
/// Supply Phase abilities on the team's purchase pick; free units in the Supply Phase; "start of the Maneuver Phase"
/// abilities before the team's first CP; unit abilities in the team's Maneuver turn.
/// </summary>
public sealed partial class BoardSession
{
    /// <summary>A free commander unit being placed: the player taps one of the highlighted spawn hexes.</summary>
    /// <param name="Options">For the fully upgraded Infantry: the option picked for each upgrade slot.</param>
    public sealed record FreeUnitPlacement(TeamId Team, int Tier, UnitProfile Profile, int[] Options);

    /// <summary>The free unit the next tap on a highlighted hex places (null: none).</summary>
    public FreeUnitPlacement? PlacingFree { get; private set; }

    public CommanderState? CommanderOf(TeamId team) => State.CommanderOf(team);

    /// <summary>
    /// Why the action may not be taken now (null: it may): in a match, the step it belongs to; on a free board, anything
    /// the rules allow. Used to enable the commander's buttons in the right phase only.
    /// </summary>
    public string? WhyNotNow(GameAction action) => Flow is { } flow ? WhyNot(flow, action) : null;

    /// <summary>Units the team can buy only through its commander (the Command Panther, Elite Vehicle Doctrine tier 3).</summary>
    public IEnumerable<UnitProfile> CommanderUnits(TeamId team) => CommanderRules.UnitsFor(State, team);

    /// <summary>The team picks its commander (once; it cannot switch). <paramref name="sandbox"/>: any card of its deck, hand or not.</summary>
    public void ChooseCommander(TeamId team, Commander commander, bool sandbox = false) =>
        Do(new ChooseCommander(team, commander.Name, sandbox), select: false);

    /// <summary>The commander cards the team drew (null: none entered).</summary>
    public CommanderHand? HandOf(TeamId team) => State.HandOf(team);

    /// <summary>The team's commander deck: its faction's commanders and the universal ones.</summary>
    public IReadOnlyList<Commander> DeckOf(TeamId team) => Commanders.DeckFor(Setup[team].Faction);

    /// <summary>The cards the player drew from the physical deck.</summary>
    public void SetHand(TeamId team, IReadOnlyList<Commander> cards) =>
        Do(new SetCommanderHand(team, [.. cards.Select(c => c.Name)]), select: false);

    /// <summary>The tool draws the team's hand from its deck (the cards go into the log).</summary>
    public void DrawHand(TeamId team) =>
        Do(new DrawCommanderHand(team, [.. CommanderRules.Deal(Setup[team].Faction, Random.Shared, modelledOnly: false).Select(c => c.Name)]), select: false);

    // ------------------------------------------------------------------ abilities

    /// <summary>A strike or recon being aimed: the player taps the hexes (a line for a 3-hex strike).</summary>
    public sealed record AbilityAim(TeamId Team, int Tier, int Needed, IReadOnlyList<HexCoord> Hexes);

    /// <summary>The ability the next taps aim (null: none).</summary>
    public AbilityAim? Aimed { get; private set; }

    /// <summary>Uses a tier's ability: on a unit, or with a trade option; strikes and recon first ask for their hexes.</summary>
    public void UseAbility(TeamId team, int tier, UnitId? unit = null, int option = 0)
    {
        if (CommanderRules.AbilityOf(State, team, tier) is { Kind: AbilityKind.Strike or AbilityKind.Recon } ability)
        {
            Aimed = new AbilityAim(team, tier, ability.Kind == AbilityKind.Recon ? 1 : ability.Hexes, []);
            Message = ability.Kind == AbilityKind.Recon ? "Tap the hex for the EYE die." : $"Tap {Aimed.Needed} hex{(Aimed.Needed == 1 ? "" : "es in a line")} to strike.";
            Refresh();
            return;
        }
        Do(new UseCommanderAbility(team, tier, unit, null, option), select: unit is not null);
    }

    public void CancelAim()
    {
        Aimed = null;
        Message = "Cancelled.";
        Refresh();
    }

    /// <summary>A tap while aiming: adds the hex; with all of them, the ability is used.</summary>
    private void Aim(AbilityAim aim, HexCoord hex)
    {
        var hexes = aim.Hexes.Contains(hex) ? [.. aim.Hexes.Where(h => h != hex)] : aim.Hexes.Append(hex).ToList();
        if (hexes.Count < aim.Needed)
        {
            Aimed = aim with { Hexes = hexes };
            Message = $"{hexes.Count} of {aim.Needed} hexes picked.";
            return;
        }
        Aimed = null;
        Do(new UseCommanderAbility(aim.Team, aim.Tier, Hexes: hexes), select: false);
    }

    /// <summary>Unlocks the team's next commander tier for its XP; a tier with a free unit starts placing it.</summary>
    public void UnlockCommanderTier(TeamId team)
    {
        if (CommanderOf(team)?.Next is not { } next)
            return;
        if (Do(new UnlockCommanderTier(team, next.Number), select: false) && next.FreeUnits.Any()
            && CommanderRules.FreeUnitChoices(Game, team, next.Number).FirstOrDefault() is { } first)
        {
            var text = Message;
            StartFreeUnit(team, next.Number, first);
            Message = $"{text} Pick the free unit and tap a highlighted spawn hex.";
        }
    }

    /// <summary>The tiers with a free unit to place now (a tier with two appears twice; recurring ones while none is in play).</summary>
    public IReadOnlyList<int> DueFreeUnits(TeamId team) => [.. CommanderRules.DueFreeUnits(Game, team).Select(d => d.Tier)];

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
        CommanderOf(placing.Team)?.Commander.Tier(placing.Tier).FreeUnits.Any(f => f.AllUpgrades) == true;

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
