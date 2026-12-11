using System.Text.Json.Serialization;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Dice;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;
using Piece = CohBoardGame.Model.Units.Unit;

namespace CohBoardGame.Model.Log;

/// <summary>What an action did: a line for the log, and the unit it created or moved (for the viewer to select).</summary>
public readonly record struct ActionOutcome(string Text, UnitId? Unit = null);

/// <summary>
/// One change to a game, as the player made it. Every change to the board goes through an action, so a game is its
/// <see cref="GameSetup"/> plus the list of actions, and replaying them rebuilds it exactly (unit ids included).
/// Rule-following actions check the rules; sandbox actions (place, reposition, adjust) only refuse what can never be
/// on the board. Choices the model leaves to the player (where a passenger gets out, where a failed assault retreats)
/// are part of the action.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(EndRound), "endRound")]
[JsonDerivedType(typeof(RestartGame), "restartGame")]
[JsonDerivedType(typeof(BuyUnit), "buyUnit")]
[JsonDerivedType(typeof(PlaceUnit), "placeUnit")]
[JsonDerivedType(typeof(MoveUnit), "moveUnit")]
[JsonDerivedType(typeof(SetUpUnit), "setUp")]
[JsonDerivedType(typeof(PackUpUnit), "packUp")]
[JsonDerivedType(typeof(RotateUnit), "rotate")]
[JsonDerivedType(typeof(ResolveAssault), "resolveAssault")]
[JsonDerivedType(typeof(BuyUpgrade), "buyUpgrade")]
[JsonDerivedType(typeof(BuildTier), "buildTier")]
[JsonDerivedType(typeof(RepositionUnit), "reposition")]
[JsonDerivedType(typeof(RemoveUnit), "removeUnit")]
[JsonDerivedType(typeof(SetBarbedWire), "barbedWire")]
[JsonDerivedType(typeof(SetTankTrap), "tankTrap")]
[JsonDerivedType(typeof(SetSandbags), "sandbags")]
[JsonDerivedType(typeof(ClearDefenses), "clearDefenses")]
[JsonDerivedType(typeof(DestroyBuilding), "destroyBuilding")]
[JsonDerivedType(typeof(LeaveBuilding), "leaveBuilding")]
[JsonDerivedType(typeof(SetFlag), "flag")]
[JsonDerivedType(typeof(AdjustHealth), "adjustHealth")]
[JsonDerivedType(typeof(AdjustActions), "adjustActions")]
[JsonDerivedType(typeof(AdjustSight), "adjustSight")]
[JsonDerivedType(typeof(AdjustRange), "adjustRange")]
[JsonDerivedType(typeof(AddAttack), "addAttack")]
[JsonDerivedType(typeof(RemoveAttack), "removeAttack")]
[JsonDerivedType(typeof(SetStatus), "status")]
[JsonDerivedType(typeof(ResetStats), "resetStats")]
[JsonDerivedType(typeof(AdjustStockpile), "adjustStockpile")]
[JsonDerivedType(typeof(AdjustExperience), "adjustExperience")]
[JsonDerivedType(typeof(SetTier), "setTier")]
[JsonDerivedType(typeof(StartMatch), "startMatch")]
[JsonDerivedType(typeof(BeginTurn), "beginTurn")]
[JsonDerivedType(typeof(ResolveDamage), "damagePhase")]
[JsonDerivedType(typeof(CollectSupply), "supplyPhase")]
[JsonDerivedType(typeof(EndPurchases), "endPurchases")]
[JsonDerivedType(typeof(FinishRound), "finishRound")]
[JsonDerivedType(typeof(RetreatUnit), "retreat")]
[JsonDerivedType(typeof(BuildDefenses), "buildDefenses")]
[JsonDerivedType(typeof(ToggleCaptureMode), "toggleCapture")]
[JsonDerivedType(typeof(EndTurn), "endTurn")]
[JsonDerivedType(typeof(EndRetreats), "endRetreats")]
[JsonDerivedType(typeof(DrawOperation), "drawOperation")]
[JsonDerivedType(typeof(PickOperation), "pickOperation")]
[JsonDerivedType(typeof(ChooseCommander), "chooseCommander")]
[JsonDerivedType(typeof(UnlockCommanderTier), "unlockCommanderTier")]
[JsonDerivedType(typeof(SpawnCommanderUnit), "spawnCommanderUnit")]
[JsonDerivedType(typeof(ToggleProduction), "toggleProduction")]
[JsonDerivedType(typeof(MakeEliteVehicle), "eliteVehicle")]
[JsonDerivedType(typeof(CommanderHeal), "commanderHeal")]
[JsonDerivedType(typeof(PantherAdvance), "pantherAdvance")]
[JsonDerivedType(typeof(TradeExperience), "tradeExperience")]
[JsonDerivedType(typeof(SetCommanderHand), "setCommanderHand")]
[JsonDerivedType(typeof(DrawCommanderHand), "drawCommanderHand")]
[JsonDerivedType(typeof(UseCommanderAbility), "commanderAbility")]
[JsonDerivedType(typeof(CaptureFlag), "captureFlag")]
[JsonDerivedType(typeof(CollectIncome), "collectIncome")]
[JsonDerivedType(typeof(CheckVictory), "checkVictory")]
[JsonDerivedType(typeof(SetSmoke), "setSmoke")]
[JsonDerivedType(typeof(EndSmoke), "endSmoke")]
public abstract record GameAction
{
    /// <summary>Changes the game, or throws <see cref="InvalidOperationException"/> without changing it meaningfully.</summary>
    /// <remarks>Run actions through <see cref="GameHistory.Do"/>, which applies them to a copy.</remarks>
    public abstract ActionOutcome Apply(Game game);

    private protected static Piece UnitIn(Game game, UnitId id) =>
        game.State.TryGetUnit(id, out var unit) ? unit : throw new InvalidOperationException($"There is no unit {id} on the board.");

    private protected static void CheckOnMap(Game game, HexCoord hex)
    {
        if (!game.State.Map.Contains(hex))
            throw new InvalidOperationException($"{LogText.Hex(hex)} is not on the map.");
    }
}

// ---------------------------------------------------------------------------------------------- the game

/// <summary>End of round: income, CP back, won assaults taken, healing (see <see cref="Game.EndRound"/>).</summary>
public sealed record EndRound : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var round = game.Round;
        var healed = game.EndRound();
        var heals = string.Join(", ", healed.Select(h => $"{LogText.Unit(game, game.State[h.Unit])} +{h.Amount}"));
        return new($"Round {round} ended: income collected, CP restored.{(heals.Length > 0 ? $" Healed: {heals}." : "")}");
    }
}

/// <summary>Wipes the board and economies back to the start (earlier log entries stay in the history).</summary>
public sealed record RestartGame : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        game.Restart();
        return new("Game restarted.");
    }
}

// ---------------------------------------------------------------------------------------------- units, by the rules

/// <summary>Buys a unit (or places a free starting one) on a spawn hex; <see cref="Purchasing.Spawn"/>.</summary>
/// <param name="Unit">The unit's name on its faction's Building Boards.</param>
/// <param name="Builder">The wrench unit building an emplacement.</param>
public sealed record BuyUnit(TeamId Team, string Unit, HexCoord Hex, HexDirection? Facing = null, UnitId? Builder = null) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var profile = LogText.Profile(game, Team, Unit);
        var free = Purchasing.IsFreeStartingUnit(game, Team, profile);
        var price = Purchasing.PriceOf(game, Team, profile, Hex);
        var unit = Purchasing.Spawn(game, Team, profile, Hex, Facing, Builder);
        var builder = Builder is { } b && game.State.TryGetUnit(b, out var builtBy) ? $", built by the {builtBy.Profile.Name}" : "";
        var where = $"{LogText.Hex(Hex)}{LogText.Inside(game, unit)}";
        return new(free
            ? $"{LogText.Team(game, Team)} placed {profile.Name} at {where} (starting infantry, {game.EconomyOf(Team).FreeSpawns} free left)."
            : $"{LogText.Team(game, Team)} bought {profile.Name} at {where} for {price}{builder}.{LogText.NegativeWarning(game, Team)}",
            unit.Id);
    }
}

/// <summary>
/// Moves a unit by the rules (CP, terrain, assaults, getting in and out of transports); <see cref="Movement.Move"/>. A heavy
/// vehicle moving to a free hex may name the <see cref="Facing"/> it ends with (null: that of its cheapest way there).
/// </summary>
public sealed record MoveUnit(UnitId Unit, HexCoord To, HexDirection? Facing = null) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var unit = UnitIn(game, Unit);
        var from = game.State.LocationOf(unit);
        var range = Movement.RangeOf(game.State, unit);
        if (!range.CanReach(To) || range.CostTo(To) == 0)
            throw new InvalidOperationException($"The {unit.Profile.Name} cannot move to {LogText.Hex(To)} now.");
        // A heavy vehicle may name the facing it ends with (MOV-5: it turns before or after a step for the same CP).
        if (Facing is { } facing && (!unit.Type.HasPermanentFacing() || To == from || !range.FacingsAt(To).ContainsKey(facing)))
            throw new InvalidOperationException($"The {unit.Profile.Name} cannot end on {LogText.Hex(To)} facing {facing} now.");
        var cost = Facing is { } end ? range.CostTo(To, end) : range.CostTo(To);
        var embarks = range.Embarks.ContainsKey(To) && !range.Destinations.ContainsKey(To);
        var assaults = range.Assaults.ContainsKey(To) && !range.Destinations.ContainsKey(To);
        var overwatch = Overwatch.DamageAlong(game.State, unit, Facing is { } ending ? range.PathTo(To, ending) : range.PathTo(To), embarks, assaults);
        var moved = Movement.Move(game.State, range, To, Facing);
        var name = LogText.Unit(game, moved);
        var text = moved.Has(UnitStatus.Assaulting) ? $"{name} assaults {LogText.Hex(To)} ({cost} CP)."
            : moved.CarriedBy is { } transport ? $"{name} got into the {game.State[transport].Profile.Name} at {LogText.Hex(To)} ({cost} CP)."
            : unit.CarriedBy is not null ? $"{name} got out at {LogText.Hex(To)} ({cost} CP)."
            : $"{name} moved {LogText.Hex(from)} → {LogText.Hex(To)}{(Facing is { } faced ? $", facing {faced}" : "")} ({cost} CP).";
        if (overwatch > 0)
        {
            moved = moved with { Health = Math.Max(0, moved.Health - overwatch) };
            if (moved.IsDestroyed)
            {
                game.State.Remove(moved.Id);
                var scorer = game.Other(moved.Team);
                if (!moved.Stats.Has(UnitTraits.HeroicSacrifice))
                    game.UpdateEconomy(scorer, e => e with { Stockpile = e.Stockpile + new ResourceAmounts(Victory: 1) });
                return new($"{text} Overwatch: {overwatch} damage, destroyed (+1 VP {LogText.Team(game, scorer)}).");
            }
            game.State.Put(moved);
            text += $" Overwatch: {overwatch} damage.";
        }
        return new(text, moved.Id);
    }
}

/// <summary>A Weapon Team or emplacement sets up facing a side (1 CP); <see cref="WeaponTeams.SetUp"/>.</summary>
public sealed record SetUpUnit(UnitId Unit, HexDirection Facing) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var unit = WeaponTeams.SetUp(game.State, UnitIn(game, Unit), Facing);
        return new($"{LogText.Unit(game, unit)} set up facing {Facing}.", unit.Id);
    }
}

/// <summary>A set-up unit packs up (1 CP); <see cref="WeaponTeams.PackUp"/>.</summary>
public sealed record PackUpUnit(UnitId Unit) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var unit = WeaponTeams.PackUp(game.State, UnitIn(game, Unit));
        return new($"{LogText.Unit(game, unit)} packed up.", unit.Id);
    }
}

/// <summary>A vehicle turns one side in place (1 CP): +1 is left, -1 is right; <see cref="Movement.Rotate"/>.</summary>
public sealed record RotateUnit(UnitId Unit, int Ticks) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var unit = Movement.Rotate(game.State, UnitIn(game, Unit), Ticks);
        return new($"{LogText.Unit(game, unit)} turned {(Ticks > 0 ? "left" : "right")} to face {unit.Facing}.", unit.Id);
    }
}

/// <summary>
/// Resolves an Assault: won (no <see cref="RetreatTo"/>) the assaulter takes the hex; failed it retreats one hex, to
/// the hex the player picked (<see cref="Retreat.AfterFailedAssault"/>); <see cref="Movement.ResolveAssault"/>.
/// </summary>
public sealed record ResolveAssault(UnitId Unit, HexCoord? RetreatTo = null) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var hex = UnitIn(game, Unit).Hex;
        var unit = Movement.ResolveAssault(game.State, Unit, RetreatTo);
        var name = LogText.Unit(game, unit);
        return new(unit.Has(UnitStatus.Retreating)
            ? $"{name}'s assault failed: retreated to {LogText.Hex(unit.Hex!.Value)}."
            : $"{name} took {LogText.Hex(hex!.Value)}.", unit.Id);
    }
}

/// <summary>Buys an upgrade (XP or Munitions); a passenger forced out goes to <see cref="UnloadTo"/>; <see cref="Purchasing.BuyUpgrade"/>.</summary>
public sealed record BuyUpgrade(UnitId Unit, int Slot, int Option = 0, HexCoord? UnloadTo = null) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var before = UnitIn(game, Unit);
        if (Slot < 0 || Slot >= before.Upgrades.Length || Option < 0 || Option >= before.Upgrades[Slot].Options.Length)
            throw new InvalidOperationException($"The {before.Profile.Name} has no such upgrade.");
        var passenger = Purchasing.PassengerDisplacedBy(game, Unit, Slot, Option);
        var upgrade = before.Upgrades[Slot];
        var unit = Purchasing.BuyUpgrade(game, Unit, Slot, Option, UnloadTo);
        var cost = $"{upgrade.Cost} {(upgrade.Kind == UpgradeKind.Experience ? "XP" : "Munitions")}";
        var unloaded = passenger is null ? "" : $" The {passenger.Profile.Name} got out at {LogText.Hex(UnloadTo!.Value)}.";
        return new($"{LogText.Unit(game, unit)}: {upgrade.Options[Option].Name} for {cost}.{unloaded}{LogText.NegativeWarning(game, unit.Team)}", unit.Id);
    }
}

/// <summary>
/// Builds (or rebuilds) a Tier Building. OKW converts <see cref="Truck"/>; its passenger goes to <see cref="UnloadTo"/>;
/// <see cref="Purchasing.Build"/>.
/// </summary>
public sealed record BuildTier(TeamId Team, int Tier, UnitId? Truck = null, HexCoord? UnloadTo = null) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var faction = game.Setup[Team].Faction;
        var building = faction.Buildings.FirstOrDefault(b => b.Tier == Tier)
            ?? throw new InvalidOperationException($"{faction.Name} has no Tier {Tier} building.");
        var rebuild = Tier <= game.EconomyOf(Team).Tier;
        var passenger = Truck is { } truck ? game.State.PassengerOf(truck) : null;
        Purchasing.Build(game, Team, building, Truck, UnloadTo);
        var unloaded = passenger is null ? "" : $" The {passenger.Profile.Name} got out at {LogText.Hex(UnloadTo!.Value)}.";
        return new($"{faction.Name} {(rebuild ? "rebuilt" : "built")} the {building.Name} (Tier {Tier}) for {building.Cost}.{unloaded}{LogText.NegativeWarning(game, Team)}");
    }
}

/// <summary>A wrench unit builds battlefield defenses on its hex for 1 action (DEF-1); <see cref="Defenses.Build"/>.</summary>
public sealed record BuildDefenses(UnitId Unit, IReadOnlyList<DefensePiece> Pieces) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var unit = Defenses.Build(game.State, Unit, Pieces);
        return new($"{LogText.Unit(game, unit)} built {string.Join(" and ", Pieces)} at {LogText.Hex(game.State.LocationOf(unit))}.", unit.Id);
    }
}

/// <summary>A fire/capture vehicle (e.g. T-70) switches mode for 1 action; <see cref="Flags.ToggleCaptureMode"/>.</summary>
public sealed record ToggleCaptureMode(UnitId Unit) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var unit = Flags.ToggleCaptureMode(game.State, Unit);
        return new($"{LogText.Unit(game, unit)} switched to {(unit.Has(UnitStatus.NoFire) ? "capturing (no fire)" : "firing")}.", unit.Id);
    }
}

/// <summary>
/// Infantry retreats (rulebook 4.2): moves up to six hexes for free, to a hex the player picks among
/// <see cref="Retreat.Destinations"/> (towards a Retreat Point; it stops at the first one it reaches), set-up teams
/// pack up, and it cannot act, or retreat again, until the round ends.
/// </summary>
public sealed record RetreatUnit(UnitId Unit, HexCoord To) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var unit = UnitIn(game, Unit);
        if (unit.Type != UnitType.Infantry || unit.Hex is not { } from)
            throw new InvalidOperationException($"Only Infantry on the board can retreat (not the {unit.Profile.Name}).");
        if (unit.Has(UnitStatus.Assaulting))
            throw new InvalidOperationException("Assaulting Infantry cannot retreat.");
        if (unit.Has(UnitStatus.Retreating))
            throw new InvalidOperationException($"The {unit.Profile.Name} is already retreating this round.");
        if (!Retreat.Destinations(game.State, unit).Contains(To))
            throw new InvalidOperationException($"The {unit.Profile.Name} cannot retreat to {LogText.Hex(To)}.");
        var moved = Retreat.MoveTo(game.State, unit, To);
        return new($"{LogText.Unit(game, moved)} retreats {LogText.Hex(from)} → {LogText.Hex(To)}.", moved.Id);
    }
}

// ---------------------------------------------------------------------------------------------- a full game: turns and phases

/// <summary>
/// Starts a full game: who goes first in round 1, the VP that end it, and whether the Operations Deck sets each round's
/// number of turns (Full Game Rules; otherwise 4, First Game Rules), and whether the factions' core commanders are dealt
/// as well as the universal ones (saved games from before this setting have them).
/// </summary>
public sealed record StartMatch(TeamId FirstTeam, int VictoryPoints = Game.DefaultVictoryTarget, bool OperationsDeck = false, bool CoreCommanders = true) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        game.StartMatch(FirstTeam, VictoryPoints, OperationsDeck, CoreCommanders);
        return new($"Match to {VictoryPoints} VP{(OperationsDeck ? " with the Operations Deck" : "")}{(CoreCommanders ? "" : ", universal commanders only")}: {LogText.Team(game, FirstTeam)} goes first in round 1.");
    }
}

/// <summary>
/// Maneuver Phase step 1 (Full Game Rules): the team going first draws this round's Operations card;
/// <see cref="Game.DrawOperation"/>. The card is in the action so a replay draws the same one, but the log line does
/// not show it: only the team that drew it knows it until the turns are played.
/// </summary>
public sealed record DrawOperation(TeamId Team, OperationCard Card) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        game.DrawOperation(Team, Card);
        return new($"— Round {game.Round}: {LogText.Team(game, Team)} draws an Operations card —");
    }
}

/// <summary>
/// The team that drew the Operations card picks its top option (2–4 turns) or its bottom one (3–5 turns);
/// <see cref="Game.PickOperation"/>. The other team is told only which side.
/// </summary>
public sealed record PickOperation(TeamId Team, OperationSide Side) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        game.PickOperation(Team, Side);
        var (min, max) = Operations.Range(Side);
        return new($"{LogText.Team(game, Team)} picks the {(Side == OperationSide.Top ? "short" : "long")} Operation ({min}–{max} turns).");
    }
}

/// <summary>A marker in the log: a team's Maneuver turn starts (up to 3 CP). Changes nothing.</summary>
public sealed record BeginTurn(TeamId Team, int Turn) : GameAction
{
    public override ActionOutcome Apply(Game game) =>
        new($"— Round {game.Round}, {LogText.Team(game, Team)} turn {Turn} —");
}

/// <summary>
/// A marker in the log: a team ends its Maneuver turn. Changes nothing. When it is the last turn of the round (the team
/// going second ends the Operation's last turn), the Operations card is revealed.
/// </summary>
public sealed record EndTurn(TeamId Team, int Turn) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var text = $"{LogText.Team(game, Team)} ends turn {Turn}.";
        if (CommanderRules.EndTurn(game.State, Team) is > 0 and var lost)
            text += $" {lost} unused group-move Speed Di{(lost == 1 ? "e is" : "ce are")} gone.";
        if (game.Operation is { Turns: { } turns } op && Turn >= turns && Team != op.Team)
            text += $" That was the last turn: the Operations card shows {op.Card.Top} turns (top) and {op.Card.Bottom} (bottom).";
        return new(text);
    }
}

/// <summary>A marker in the log: a team is done with the final retreat step of the Maneuver Phase. Changes nothing.</summary>
public sealed record EndRetreats(TeamId Team) : GameAction
{
    public override ActionOutcome Apply(Game game) => new($"{LogText.Team(game, Team)} is done retreating.");
}

/// <summary>
/// A marker in the log: a team is done deploying smoke at the beginning of the Damage Phase (SMK-2). Changes nothing.
/// </summary>
public sealed record EndSmoke(TeamId Team) : GameAction
{
    public override ActionOutcome Apply(Game game) => new($"{LogText.Team(game, Team)} is done with smoke.");
}

/// <summary>Sandbox: smoke placed on, or cleared from, a hex by hand (it still clears when the round ends).</summary>
public sealed record SetSmoke(HexCoord Hex, bool Smoke) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        CheckOnMap(game, Hex);
        game.State.UpdateHex(Hex, h => h with { Smoke = Smoke });
        return new(Smoke ? $"Smoke placed on {LogText.Hex(Hex)} until the round ends." : $"The smoke on {LogText.Hex(Hex)} was cleared.");
    }
}

/// <summary>
/// The Damage Phase: every unit's assignment and the dice rolled, in order (<see cref="DiceText"/> letters: HE dice
/// per target, then its defense dice); <see cref="DamagePhase.Resolve"/>.
/// </summary>
public sealed record ResolveDamage(IReadOnlyList<Assignment> Attacks, string Dice = "") : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var report = DamagePhase.Resolve(game, Attacks, new RecordedDice(Dice));
        var parts = new List<string>();
        foreach (var r in report.Targets)
        {
            var by = string.Join(", ", r.Attackers.DistinctBy(a => a.Id).Select(a => a.Profile.Name).Concat(r.Struck ? ["a commander strike"] : []))
                + (r.Splashed ? " (incl. HE Splash)" : "");
            var defense = r.Roll.DefenseDice > 0 ? $", {r.Roll.Blocked} of {r.Roll.DefenseDice} defense blocked" : "";
            var he = r.Pool.HeDice > 0 ? $", HE rolled {r.Roll.HeDamage}" : "";
            parts.Add($"{LogText.Unit(game, r.Target)} at {LogText.Hex(r.Target.Hex!.Value)} −{r.Roll.Damage} from {by}{he}{defense}" +
                $"{(r.Pinned ? ", pinned" : "")}{(r.Destroyed ? ", DESTROYED" : "")}");
        }
        var text = parts.Count > 0 ? $"Damage phase: {string.Join("; ", parts)}."
            : report.BuildingsHit.Count > 0 ? "Damage phase: no unit hit." : "Damage phase: no attacks.";
        if (report.Neutralized.Count > 0)
            text += $" Neutralized {string.Join(", ", report.Neutralized.Select(LogText.Hex))}.";
        text += $" XP {string.Join(", ", report.Experience.Select(p => $"{LogText.Team(game, p.Key)} +{p.Value}"))}.";
        var vp = report.VictoryPoints.Where(p => p.Value > 0).Select(p => $"{LogText.Team(game, p.Key)} +{p.Value}").ToList();
        if (vp.Count > 0)
            text += $" VP {string.Join(", ", vp)}.";
        if (report.DefensesDestroyed.Count > 0)
            text += $" Defenses destroyed at {string.Join(", ", report.DefensesDestroyed.Select(LogText.Hex))}.";
        foreach (var building in report.BuildingsHit)
        {
            text += building.Destroyed
                ? $" The building at {LogText.Hex(building.Hex)} took {building.Damage} damage and fell"
                  + (building.MustLeave is { } leaving ? $": {LogText.Unit(game, leaving)} must retreat out of it." : ".")
                : $" The building at {LogText.Hex(building.Hex)} took {building.Damage} damage ({building.HealthLeft} health left).";
        }
        foreach (var won in report.AssaultsWon)
            text += $" {LogText.Unit(game, won)} took {LogText.Hex(won.Hex!.Value)}.";
        return new(text);
    }
}

/// <summary>Supply Phase steps 1-3: capture flags, collect income, check for the end of the game; <see cref="Game.CollectSupply"/>.</summary>
public sealed record CollectSupply : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var report = game.CollectSupply();
        var flags = report.Flags.Select(f => f.Owner is { } owner
            ? $"{LogText.Team(game, owner)} captured {LogText.Hex(f.Hex)}"
            : $"{LogText.Hex(f.Hex)} neutralized").ToList();
        var text = "Supply: " + (flags.Count > 0 ? string.Join(", ", flags) + "; " : "") +
            string.Join("; ", report.Income.Select(p => $"{LogText.Team(game, p.Key)} income {p.Value}")) +
            $". VP {string.Join(" – ", game.Setup.Teams.Select(t => $"{t.Faction.Name} {game.VictoryPoints(t.Team)}"))}.";
        if (report.Winner is { } winner)
        {
            var bonus = report.VictoryFlagBonus is { } b ? $" (+3 VP to {LogText.Team(game, b)} for the most Victory flags)" : "";
            text += $" GAME OVER{bonus}: {LogText.Team(game, winner)} wins.";
        }
        return new(text);
    }
}

/// <summary>
/// Supply Phase step 1 at one flag: the unit holding it captures it, or neutralizes an enemy flag it cannot capture
/// (<see cref="Flags.ChangeAt"/>). A full game logs one per flag that changes hands, then <see cref="CollectIncome"/>
/// per team and <see cref="CheckVictory"/>, so every step of the phase has its own line.
/// </summary>
public sealed record CaptureFlag(HexCoord Hex) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        CheckOnMap(game, Hex);
        if (game.State.Map[Hex].ControlPoint is null)
            throw new InvalidOperationException($"{LogText.Hex(Hex)} has no flag.");
        if (Flags.ChangeAt(game.State, Hex, game.Round) is not { } change)
        {
            var owner = game.State.FlagAt(Hex) is { } held ? $"held by {LogText.Team(game, held)}" : "neutral";
            return new($"Supply: the flag at {LogText.Hex(Hex)} stays {owner}.");
        }
        game.State.UpdateHex(Hex, h => h with { Controller = change.To });
        var unit = game.State[change.By];
        var who = $"{LogText.Unit(game, unit)} ({unit.Id})";
        return new(change.To is not null
            ? $"Supply: {who} captures {LogText.Hex(Hex)}{(change.From is { } from ? $" from {LogText.Team(game, from)}" : "")}."
            : $"Supply: {who} neutralizes {LogText.Team(game, change.From!.Value)}'s flag at {LogText.Hex(Hex)}.", unit.Id);
    }
}

/// <summary>Supply Phase step 2 for one team: it collects its income, VP from Victory flags included; <see cref="Game.CollectIncome"/>.</summary>
public sealed record CollectIncome(TeamId Team) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var income = game.CollectIncome(Team);
        var stock = game.EconomyOf(Team).Stockpile;
        var vp = income.Victory > 0 ? $" and scores {income.Victory} VP (now {stock.Victory})" : "";
        return new($"Supply: {LogText.Team(game, Team)} collects {LogText.Resources(income with { Victory = 0 })}{vp}. " +
                   $"Stockpile {stock.Manpower} Manpower, {stock.Fuel} Fuel, {stock.Munitions} Munitions.");
    }
}

/// <summary>
/// Supply Phase step 3: once a team has reached the VP target the game ends (+3 VP for the most Victory flags, most VP
/// wins); <see cref="Game.CheckVictory"/>. Purchases follow if it goes on.
/// </summary>
public sealed record CheckVictory : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var (bonus, winner) = game.CheckVictory();
        var score = string.Join(" – ", game.Setup.Teams.Select(t => $"{t.Faction.Name} {game.VictoryPoints(t.Team)}"));
        if (winner is not { } won)
            return new($"Supply: VP {score}; the game ends at {game.VictoryTarget}. On to purchases.");
        var extra = bonus is { } b ? $" (+{Game.VictoryFlagBonus} VP to {LogText.Team(game, b)} for the most Victory flags)" : "";
        return new($"Supply: VP {score}{extra}. GAME OVER: {LogText.Team(game, won)} wins.");
    }
}

/// <summary>A marker in the log: the team makes no more purchases this round. Changes nothing.</summary>
public sealed record EndPurchases(TeamId Team) : GameAction
{
    public override ActionOutcome Apply(Game game) => new($"{LogText.Team(game, Team)} is done buying.");
}

/// <summary>
/// Supply Phase step 5 and the end of the round; <see cref="Game.FinishRound"/>. <see cref="Repairs"/>: one order per
/// Wrench used, as the teams chose them (SUP-12); null (games logged before) puts each Wrench on the most damaged target.
/// </summary>
public sealed record FinishRound(IReadOnlyList<RepairOrder>? Repairs = null) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var round = game.Round;
        var before = game.State.Clone();
        var healed = game.FinishRound(Repairs);
        var heals = string.Join(", ", healed.Select(h => $"{LogText.Unit(game, game.State[h.Unit])} +{h.Amount}"));
        var repairs = Repairs is null ? "" : string.Join(", ", Repairs
            .GroupBy(r => (r.Mechanic, r.Target))
            .Select(g => $"{LogText.Unit(game, before[g.Key.Mechanic])} → {before[g.Key.Target].Profile.Name}{(g.Count() > 1 ? $" ×{g.Count()}" : "")}"));
        return new($"Round {round} ends: pins and retreats cleared, CP restored.{(heals.Length > 0 ? $" Healed: {heals}." : "")}" +
            (repairs.Length > 0 ? $" Repairs: {repairs}." : ""));
    }
}

// ---------------------------------------------------------------------------------------------- commanders (CMD-5 to CMD-13)

/// <summary>
/// The team picks its commander: once, at any time, no switching; from its hand when it has one (CMD-1);
/// <see cref="CommanderRules.Choose"/>. <see cref="Sandbox"/>: any commander of its deck, hand or not, and it may
/// switch (the new one starts with no tier unlocked) (P-1).
/// </summary>
/// <param name="Commander">The commander's name (<see cref="Commanders.All"/>).</param>
public sealed record ChooseCommander(TeamId Team, string Commander, bool Sandbox = false) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var commander = Commanders.Named(Commander) ?? throw new InvalidOperationException($"There is no commander called \"{Commander}\".");
        var before = game.State.CommanderOf(Team)?.Commander;
        CommanderRules.Choose(game, Team, commander, Sandbox);
        return new(before is null
            ? $"{LogText.Team(game, Team)} chose {commander.Name}{(Sandbox ? " (sandbox)" : "")}."
            : $"{LogText.Team(game, Team)} switched from {before.Name} to {commander.Name} (sandbox): no tier unlocked yet.");
    }
}

/// <summary>
/// The commander cards a player drew from the physical deck, typed in (CMD-1); <see cref="CommanderRules.SetHand"/>.
/// </summary>
/// <param name="Cards">The commanders' names.</param>
public sealed record SetCommanderHand(TeamId Team, IReadOnlyList<string> Cards) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var hand = CommanderRules.SetHand(game, Team, LogText.Commanders(Cards), drawn: false);
        return new($"{LogText.Team(game, Team)} drew {string.Join(", ", hand.Cards.Select(c => c.Name))}.");
    }
}

/// <summary>
/// A hand the tool dealt (a computer player, a drawn game): the cards are in the action, so a replay does not depend on
/// the random generator; <see cref="CommanderRules.Deal"/> picks them, <see cref="CommanderRules.SetHand"/> applies them.
/// </summary>
public sealed record DrawCommanderHand(TeamId Team, IReadOnlyList<string> Cards) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var hand = CommanderRules.SetHand(game, Team, LogText.Commanders(Cards), drawn: true);
        return new($"{LogText.Team(game, Team)} was dealt {string.Join(", ", hand.Cards.Select(c => c.Name))}.");
    }
}

/// <summary>
/// Uses the paid ability of an unlocked commander tier (<see cref="Ability"/>): on <see cref="Unit"/>, on
/// <see cref="Hexes"/> (a strike, the EYE die), or the trade <see cref="Option"/>; <see cref="CommanderRules.Use"/>.
/// </summary>
public sealed record UseCommanderAbility(TeamId Team, int Tier, UnitId? Unit = null, IReadOnlyList<HexCoord>? Hexes = null, int Option = 0) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var text = CommanderRules.Use(game, Team, Tier, Unit, Hexes, Option);
        return new($"{LogText.Team(game, Team)} {text}{LogText.NegativeWarning(game, Team)}", Unit);
    }
}

/// <summary>Unlocks the commander's next tier for its XP (a purchase); <see cref="CommanderRules.Unlock"/>.</summary>
public sealed record UnlockCommanderTier(TeamId Team, int Tier) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var tier = CommanderRules.Unlock(game, Team, Tier);
        var commander = game.State.CommanderOf(Team)!.Commander;
        var count = tier.FreeUnits.Count();
        var free = count == 0 ? "" : count == 1 ? " Its free unit is ready to place." : $" Its {count} free units are ready to place.";
        return new($"{LogText.Team(game, Team)} unlocked {commander.Name} tier {tier.Number} ({tier.Name}) for {tier.Cost} XP.{free}{LogText.NegativeWarning(game, Team)}");
    }
}

/// <summary>
/// Places the free unit of an unlocked commander tier; <see cref="CommanderRules.SpawnFreeUnit"/>.
/// </summary>
/// <param name="Unit">The unit's name on its faction's Building Boards.</param>
/// <param name="Options">For a unit that comes with all its upgrades: the option picked for each upgrade slot (default the first).</param>
public sealed record SpawnCommanderUnit(TeamId Team, int Tier, string Unit, HexCoord Hex, HexDirection? Facing = null,
    IReadOnlyList<int>? Options = null) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var profile = LogText.Profile(game, Team, Unit);
        var unit = CommanderRules.SpawnFreeUnit(game, Team, Tier, profile, Hex, Facing, Options);
        var upgrades = unit.PurchasedUpgrades.IsEmpty ? "" : $" with {string.Join(", ", unit.PurchasedUpgrades.Select(p => (p.Effect ?? unit.Upgrades[p.Slot].Options[p.Option]).Name))}";
        return new($"{LogText.Team(game, Team)} placed a free {profile.Name}{upgrades} at {LogText.Hex(Hex)}{LogText.Inside(game, unit)} (commander tier {Tier}).", unit.Id);
    }
}

/// <summary>
/// Infantry Doctrine tier 2: an infantry unit takes a No Fire die to raise its point's production by one, or drops it
/// (1 action); <see cref="CommanderRules.ToggleProduction"/>.
/// </summary>
/// <param name="Resource">Which resource to raise (default: the one of the flag it stands on).</param>
public sealed record ToggleProduction(UnitId Unit, ResourceType? Resource = null) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var unit = CommanderRules.ToggleProduction(game.State, Unit, Resource);
        return new(unit.Production is { } r
            ? $"{LogText.Unit(game, unit)} took a No Fire die: +1 {r} production."
            : $"{LogText.Unit(game, unit)} dropped its No Fire die and can fire again.", unit.Id);
    }
}

/// <summary>
/// Elite Vehicle Doctrine tier 1, a free purchase: the vehicle swaps all its Speed Dice for a Defense die, for good;
/// <see cref="CommanderRules.MakeElite"/>.
/// </summary>
public sealed record MakeEliteVehicle(UnitId Unit) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var unit = CommanderRules.MakeElite(game.State, Unit);
        return new($"{LogText.Unit(game, unit)} became an Elite Vehicle: no Speed Dice, +1 Defense die.", unit.Id);
    }
}

/// <summary>
/// Pays 2 Munitions to heal 1 Health: infantry under Infantry Doctrine tier 4, vehicles under Elite Vehicle Doctrine
/// tier 2; <see cref="CommanderRules.Heal"/>.
/// </summary>
public sealed record CommanderHeal(UnitId Unit) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var before = game.State[Unit].Health;
        var unit = CommanderRules.Heal(game, Unit);
        var verb = unit.Type == UnitType.Infantry ? "healed" : "repaired";
        return new($"{LogText.Unit(game, unit)} {verb} +{unit.Health - before} for {CommanderRules.HealCost} Munitions (now {unit.Health}/{unit.Stats.MaxHealth}).{LogText.NegativeWarning(game, unit.Team)}", unit.Id);
    }
}

/// <summary>
/// Elite Vehicle Doctrine tier 4: for 2 Munitions the Command Panther and each adjacent own infantry unit get a Speed
/// Die this round, to move one hex; <see cref="CommanderRules.Advance"/>.
/// </summary>
public sealed record PantherAdvance(UnitId Unit) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var group = CommanderRules.Advance(game, Unit);
        var infantry = group.Skip(1).Select(u => u.Profile.Name).ToList();
        var with = infantry.Count == 0 ? "" : $" with the {string.Join(", ", infantry)}";
        return new($"{LogText.Unit(game, group[0])} advances{with}: a Speed Die each this round, for {CommanderRules.AdvanceCost} Munitions.{LogText.NegativeWarning(game, group[0].Team)}", Unit);
    }
}

/// <summary>With every commander tier unlocked, 2 XP buy 1 Manpower, Fuel or Munitions, at any time; <see cref="CommanderRules.TradeExperience"/>.</summary>
public sealed record TradeExperience(TeamId Team, ResourceType Resource) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        CommanderRules.TradeExperience(game, Team, Resource);
        return new($"{LogText.Team(game, Team)} traded {CommanderRules.TradeCost} XP for 1 {Resource}.");
    }
}

// ---------------------------------------------------------------------------------------------- units, sandbox

/// <summary>Puts a unit on the board for free, to match the table; <see cref="Sandbox.Place"/>.</summary>
/// <param name="Unit">The unit's name on its faction's Building Boards.</param>
public sealed record PlaceUnit(TeamId Team, string Unit, HexCoord Hex, HexDirection? Facing = null) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var profile = LogText.Profile(game, Team, Unit);
        var unit = Sandbox.Place(game, Team, profile, Hex, Facing);
        return new($"{LogText.Team(game, Team)} placed {profile.Name} at {LogText.Hex(Hex)}{LogText.Inside(game, unit)} (free placement).", unit.Id);
    }
}

/// <summary>Moves a unit anywhere for free, to match the table; <see cref="Sandbox.Reposition"/>.</summary>
public sealed record RepositionUnit(UnitId Unit, HexCoord To) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var before = UnitIn(game, Unit);
        var from = game.State.LocationOf(before);
        var unit = Sandbox.Reposition(game.State, Unit, To);
        return new($"{LogText.Unit(game, unit)} repositioned {LogText.Hex(from)} → {LogText.Hex(To)}{LogText.Inside(game, unit)} (free).", unit.Id);
    }
}

/// <summary>Takes a unit off the board (a transport must be emptied first).</summary>
public sealed record RemoveUnit(UnitId Unit) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var unit = UnitIn(game, Unit);
        var hex = game.State.LocationOf(unit);
        game.State.Remove(Unit);
        return new($"{LogText.Unit(game, unit)} removed from {LogText.Hex(hex)}.");
    }
}

// ---------------------------------------------------------------------------------------------- hexes, sandbox

public sealed record SetBarbedWire(HexCoord Hex, bool On) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        CheckOnMap(game, Hex);
        game.State.UpdateHex(Hex, h => h with { BarbedWire = On });
        return new($"Barbed wire {(On ? "placed on" : "removed from")} {LogText.Hex(Hex)}.");
    }
}

public sealed record SetTankTrap(HexCoord Hex, bool On) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        CheckOnMap(game, Hex);
        game.State.UpdateHex(Hex, h => h with { TankTrap = On });
        return new($"Tank trap {(On ? "placed on" : "removed from")} {LogText.Hex(Hex)}.");
    }
}

/// <summary>Sandbags covering <see cref="Facing"/> and the side after it (<see cref="Defenses.SandbagSides"/>), or none.</summary>
public sealed record SetSandbags(HexCoord Hex, HexDirection? Facing) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        CheckOnMap(game, Hex);
        var sides = Facing is { } side ? Defenses.SandbagSides(side) : HexDirectionSet.None;
        game.State.UpdateHex(Hex, h => h with { Sandbags = sides });
        return new(Facing is null ? $"Sandbags removed from {LogText.Hex(Hex)}." : $"Sandbags on {LogText.Hex(Hex)} cover {sides}.");
    }
}

/// <summary>Removes barbed wire, tank trap and sandbags from a hex.</summary>
public sealed record ClearDefenses(HexCoord Hex) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        CheckOnMap(game, Hex);
        game.State.UpdateHex(Hex, h => h.WithoutBattlefieldDefenses());
        return new($"Defenses removed from {LogText.Hex(Hex)}.");
    }
}

/// <summary>
/// Marks a building hex destroyed (building damage is not modelled yet, BLD-5). The unit standing in it retreats one hex
/// out of the building to <see cref="RetreatTo"/>, which the player picks (BLD-6); <see cref="Buildings.Destroy"/>.
/// </summary>
public sealed record DestroyBuilding(HexCoord Hex, HexCoord? RetreatTo = null) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        CheckOnMap(game, Hex);
        var holder = game.State.HolderAt(Hex);
        var retreated = Buildings.Destroy(game.State, Hex, RetreatTo);
        var text = $"The building at {LogText.Hex(Hex)} was destroyed.";
        if (retreated is not null)
            text += $" {LogText.Unit(game, retreated)} retreated out of it to {LogText.Hex(retreated.Hex!.Value)}.";
        else if (holder is not null)
            text += $" {LogText.Unit(game, holder)} has nowhere to retreat to: move it by hand.";
        return new(text, retreated?.Id ?? holder?.Id);
    }
}

/// <summary>
/// A unit whose building fell in the Damage Phase leaves it (BLD-6): one hex out of the building, to <see cref="To"/>,
/// Retreating for the rest of the round; null when it has nowhere to go (it stays, to be moved by hand).
/// </summary>
public sealed record LeaveBuilding(UnitId Unit, HexCoord? To = null) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var before = game.State[Unit];
        var left = Buildings.Leave(game.State, Unit, To);
        var text = To is { } hex
            ? $"{LogText.Unit(game, before)} retreats out of the fallen building at {LogText.Hex(before.Hex!.Value)} to {LogText.Hex(hex)}."
            : $"{LogText.Unit(game, before)} has nowhere to retreat to from the fallen building at {LogText.Hex(before.Hex!.Value)}: move it by hand.";
        return new(text, left.Id);
    }
}

/// <summary>Who holds a flag (null: neutral).</summary>
public sealed record SetFlag(HexCoord Hex, TeamId? Team) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        CheckOnMap(game, Hex);
        if (game.State.Map[Hex].ControlPoint is null)
            throw new InvalidOperationException($"{LogText.Hex(Hex)} has no flag.");
        if (Team is { } team)
            _ = game.Setup[team]; // must be playing
        game.State.UpdateHex(Hex, h => h with { Controller = Team });
        return new($"Flag at {LogText.Hex(Hex)} {(Team is { } t ? $"held by {LogText.Team(game, t)}" : "is neutral")}.");
    }
}

// ---------------------------------------------------------------------------------------------- unit adjustments, sandbox

/// <summary>A hand adjustment of a unit, for effects the model does not know (e.g. commander abilities).</summary>
public abstract record AdjustUnit(UnitId Unit) : GameAction
{
    public sealed override ActionOutcome Apply(Game game)
    {
        var unit = UnitIn(game, Unit);
        var (changed, what) = Change(unit);
        // Gaining or losing the need to set up (e.g. an emplacement given a gun) starts it packed up / clears No Fire.
        if (changed.RequiresSetUp != unit.RequiresSetUp)
            changed = changed.With(UnitStatus.NoFire, changed.RequiresSetUp);
        game.State.Put(changed);
        return new($"Adjusted {LogText.Unit(game, changed)}: {what}.", changed.Id);
    }

    private protected abstract (Piece Changed, string What) Change(Piece unit);
}

/// <summary>Damage or heal. Healing past full health raises the maximum.</summary>
public sealed record AdjustHealth(UnitId Unit, int Amount) : AdjustUnit(Unit)
{
    private protected override (Piece, string) Change(Piece u)
    {
        var health = Math.Max(0, u.Health + Amount);
        var changed = u with { Health = health, Stats = health > u.Stats.MaxHealth ? u.Stats with { MaxHealth = health } : u.Stats };
        return (changed, $"health {LogText.Signed(Amount)} (now {health})");
    }
}

/// <summary>Give (positive) or take actions this round. Taking uses up CP first, then Speed Dice.</summary>
public sealed record AdjustActions(UnitId Unit, int Amount) : AdjustUnit(Unit)
{
    private protected override (Piece, string) Change(Piece u)
    {
        var changed = u;
        if (Amount > 0)
            changed = u with { CpSpent = u.CpSpent - Amount };
        for (var i = 0; i < -Amount; i++)
        {
            if (changed.CpSpent < CommandPoints.Limit(changed))
                changed = changed with { CpSpent = changed.CpSpent + 1 };
            else if (CommandPoints.SpeedDiceLeft(changed) > 0)
                changed = changed with { SpeedDiceUsed = changed.SpeedDiceUsed + 1 };
        }
        return (changed, $"actions {LogText.Signed(Amount)} (now {CommandPoints.Available(changed)} left)");
    }
}

public sealed record AdjustSight(UnitId Unit, int Amount) : AdjustUnit(Unit)
{
    private protected override (Piece, string) Change(Piece u)
    {
        var sight = Math.Max(0, u.Stats.Sight + Amount);
        return (u with { Stats = u.Stats with { Sight = sight } }, $"sight {LogText.Signed(Amount)} (now {sight})");
    }
}

public sealed record AdjustRange(UnitId Unit, int Amount) : AdjustUnit(Unit)
{
    private protected override (Piece, string) Change(Piece u)
    {
        var range = Math.Max(u.Stats.MinRange, u.Stats.Range + Amount);
        return (u with { Stats = u.Stats with { Range = range } }, $"range {LogText.Signed(Amount)} (now {range})");
    }
}

public sealed record AddAttack(UnitId Unit, DamageType Damage) : AdjustUnit(Unit)
{
    private protected override (Piece, string) Change(Piece u) =>
        (u with { Stats = u.Stats with { Attacks = u.Stats.Attacks.Add(new AttackDie(Damage)) } }, $"+1 {Damage} attack");
}

/// <summary>Removes the last attack die.</summary>
public sealed record RemoveAttack(UnitId Unit) : AdjustUnit(Unit)
{
    private protected override (Piece, string) Change(Piece u)
    {
        if (u.Stats.Attacks.IsEmpty)
            throw new InvalidOperationException($"The {u.Profile.Name} has no attack to remove.");
        var removed = u.Stats.Attacks[^1];
        return (u with { Stats = u.Stats with { Attacks = u.Stats.Attacks.RemoveAt(u.Stats.Attacks.Length - 1) } }, $"−1 {removed.Type} attack");
    }
}

/// <summary>Sets or clears Pinned, Retreating or Slowed by hand.</summary>
public sealed record SetStatus(UnitId Unit, UnitStatus Status, bool On) : AdjustUnit(Unit)
{
    private protected override (Piece, string) Change(Piece u)
    {
        if (Status is not (UnitStatus.Pinned or UnitStatus.Retreating or UnitStatus.Slowed))
            throw new InvalidOperationException($"{Status} cannot be set by hand.");
        return (u.With(Status, On), $"{(On ? "now" : "no longer")} {Status}");
    }
}

/// <summary>Back to the stats its Building Board and bought upgrades give.</summary>
public sealed record ResetStats(UnitId Unit) : AdjustUnit(Unit)
{
    private protected override (Piece, string) Change(Piece u)
    {
        var stats = u.BoardStats();
        return (u with { Stats = stats, Health = Math.Min(u.Health, stats.MaxHealth) }, "reset to board stats");
    }
}

// ---------------------------------------------------------------------------------------------- economy, sandbox

public sealed record AdjustStockpile(TeamId Team, ResourceType Resource, int Amount) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        game.UpdateEconomy(Team, e => e with { Stockpile = e.Stockpile + ResourceAmounts.Of(Resource, Amount) });
        return new($"{LogText.Team(game, Team)} {Resource} {LogText.Signed(Amount)} (now {game.EconomyOf(Team).Stockpile[Resource]}).");
    }
}

public sealed record AdjustExperience(TeamId Team, int Amount) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        game.UpdateEconomy(Team, e => e with { Experience = e.Experience + Amount });
        return new($"{LogText.Team(game, Team)} XP {LogText.Signed(Amount)} (now {game.EconomyOf(Team).Experience}).");
    }
}

/// <summary>Sets the built tier without paying.</summary>
public sealed record SetTier(TeamId Team, int Tier) : GameAction
{
    public override ActionOutcome Apply(Game game)
    {
        var faction = game.Setup[Team].Faction;
        if (Tier < 1 || Tier > faction.Buildings.Count)
            throw new InvalidOperationException($"{faction.Name} has tiers 1 to {faction.Buildings.Count}.");
        game.UpdateEconomy(Team, e => e with { Tier = Tier });
        return new($"{faction.Name} set to Tier {Tier} ({faction.Building(Tier).Name}) without paying.");
    }
}

/// <summary>How the log names things.</summary>
public static class LogText
{
    /// <summary>A hex as printed on the board: (column,row).</summary>
    public static string Hex(HexCoord hex)
    {
        var (column, row) = MapLibrary.BoardPosition(hex);
        return $"({column},{row})";
    }

    public static string Team(Game game, TeamId team) => game.Setup[team].Faction.Name;

    public static string Unit(Game game, Piece unit) => $"{Team(game, unit.Team)} {unit.Profile.Name}";

    public static string Signed(int amount) => amount >= 0 ? $"+{amount}" : $"−{-amount}";

    /// <summary>"2 Manpower, 1 Fuel and 1 Munitions" (VP as "VP"), or "nothing".</summary>
    public static string Resources(ResourceAmounts amounts)
    {
        var parts = Enum.GetValues<ResourceType>().Where(t => amounts[t] != 0)
            .Select(t => $"{amounts[t]} {(t == ResourceType.Victory ? "VP" : t.ToString())}").ToList();
        return parts.Count switch
        {
            0 => "nothing",
            1 => parts[0],
            _ => $"{string.Join(", ", parts.Take(parts.Count - 1))} and {parts[^1]}",
        };
    }

    internal static string Inside(Game game, Piece unit) =>
        unit.CarriedBy is { } transport ? $" in the {game.State[transport].Profile.Name}" : "";

    internal static string NegativeWarning(Game game, TeamId team) =>
        game.EconomyOf(team).Stockpile.IsNegative || game.EconomyOf(team).Experience < 0 ? " Stockpile is now negative." : "";

    /// <summary>A unit of the team's faction (or one a commander of its deck gives access to), by its printed name.</summary>
    public static UnitProfile Profile(Game game, TeamId team, string name)
    {
        var faction = game.Setup[team].Faction;
        return faction.Units.FirstOrDefault(p => p.Name == name)
            ?? Content.Commanders.DeckFor(faction).SelectMany(c => c.Units).FirstOrDefault(p => p.Name == name)
            ?? throw new InvalidOperationException($"{faction.Name} has no unit called \"{name}\".");
    }

    /// <summary>Commanders by name.</summary>
    public static IReadOnlyList<Commander> Commanders(IEnumerable<string> names) =>
        [.. names.Select(n => Content.Commanders.Named(n) ?? throw new InvalidOperationException($"There is no commander called \"{n}\"."))];
}
