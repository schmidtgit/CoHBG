using CohBoardGame.Model.Map;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Content;

/// <summary>Shorthands so the commander files read like the cards (docs/commanders/*.md).</summary>
internal static class CommanderCards
{
    public static ResourceAmounts Cost(int manpower = 0, int fuel = 0, int munitions = 0) => new(manpower, fuel, munitions);

    public static CommanderTier Tier(int number, string name, int xp, string text, params CommanderEffect[] effects) =>
        new(number, name, xp, text) { Effects = [.. effects] };

    /// <summary>These units only (by name in the card text).</summary>
    public static UnitFilter Only(params UnitProfile[] units) => UnitFilter.Of(string.Join(", ", units.Select(u => u.Name)), units);

    /// <summary>"At the start of your Maneuver Phase spend your very first CP ... to target N (consecutive) hexes".</summary>
    public static Ability Strike(int cp, int munitions, int hexes, params AttackDie[] dice) =>
        new(AbilityKind.Strike, AbilityTiming.ManeuverStart, new AbilityCost(cp, Cost(munitions: munitions))) { Hexes = hexes, Dice = [.. dice] };

    /// <summary>"... for all X to make an immediate free Move as if they were spending a Speed die."</summary>
    public static Ability GroupMove(UnitFilter units, int cp, int munitions) =>
        new(AbilityKind.GroupMove, AbilityTiming.ManeuverStart, new AbilityCost(cp, Cost(munitions: munitions))) { Units = units };

    /// <summary>"When spending a first CP cube on X, you can pay ... to Move it again for free as if it is spending a Speed die."</summary>
    public static Ability SpeedBoost(UnitFilter units, int munitions = 0, int health = 0) =>
        new(AbilityKind.SpeedBoost, AbilityTiming.Activation, new AbilityCost(Resources: Cost(munitions: munitions), Health: health)) { Units = units };

    /// <summary>"... place an EYE die on any hex. That hex, and all adjacent hexes, are visible to your team this round. Spots Camo."</summary>
    public static Ability Recon(int cp, int munitions) =>
        new(AbilityKind.Recon, AbilityTiming.ManeuverStart, new AbilityCost(cp, Cost(munitions: munitions)));

    /// <summary>"... for all of your X to gain Y this round."</summary>
    public static Ability RoundBuff(UnitFilter units, UpgradeEffect buff, int cp, int munitions) =>
        new(AbilityKind.RoundBuff, AbilityTiming.ManeuverStart, new AbilityCost(cp, Cost(munitions: munitions))) { Units = units, Buff = buff };

    /// <summary>"X may spend 1 CP to drop to the ground, gaining Heavy Cover this round even if Assaulted."</summary>
    public static Ability Prone(UnitFilter units) => new(AbilityKind.Prone, AbilityTiming.Maneuver, new AbilityCost(1)) { Units = units };

    /// <summary>"You may spend X in the place of Y during the Purchase Phase."</summary>
    public static Ability Exchange(params ResourceTrade[] trades) =>
        new(AbilityKind.Exchange, AbilityTiming.Supply, new AbilityCost()) { Trades = [.. trades] };

    /// <summary>"Pay 1 Fuel for X to cost 1 less Manpower this Supply Phase."</summary>
    public static Ability PurchaseDiscount(UnitFilter units, ResourceAmounts price, ResourceAmounts discount) =>
        new(AbilityKind.PurchaseDiscount, AbilityTiming.Supply, new AbilityCost(Resources: price)) { Units = units, Discount = discount };

    /// <summary>
    /// "X may pay N Munitions to Smoke their hex at the beginning of the Damage Phase" (once a round per unit), and with
    /// <paramref name="repair"/> "then Repair 1 during the Supply Phase".
    /// </summary>
    public static Ability Smoke(UnitFilter units, int munitions, int repair = 0) =>
        new(AbilityKind.Smoke, AbilityTiming.DamageStart, new AbilityCost(Resources: Cost(munitions: munitions))) { Units = units, Repair = repair };

    public static UpgradeEffect Camo => new() { Name = "Camouflage", AddTraits = UnitTraits.Camouflage };
}
