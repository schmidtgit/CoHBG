using CohBoardGame.Model;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;

namespace CohBoardGame.Ai;

/// <summary>
/// Smoke at the beginning of the Damage Phase (SMK-2). It tries each unit's smoke on a copy of the game and plans both
/// sides' targets with it: smoke is worth what it saves us from the enemy's fire, less the shots our smoked unit (and
/// anyone who saw through it) can no longer take, weighed by <see cref="AiWeights.SmokeValue"/>, less its price. The
/// best smoke goes first, then the next, while one is worth its price and the team can pay for it.
/// </summary>
internal static class SmokePlanner
{
    public static IReadOnlyList<GameAction> Plan(Game game, TeamId team, AiWeights w)
    {
        if (w.SmokeValue <= 0)
            return [];
        var enemy = game.Other(team);
        var trial = game.Clone();
        var score = Score(trial.State, team, enemy, w);
        var smoke = new List<GameAction>();
        while (true)
        {
            var stock = trial.EconomyOf(team).Stockpile;
            (GameAction Use, Game After, double Score, double Gain)? best = null;
            foreach (var (tier, unit, cost) in CommanderRules.SmokeChoices(trial, team))
            {
                var price = cost.Resources;
                if (price.Manpower > stock.Manpower || price.Fuel > stock.Fuel || price.Munitions > stock.Munitions)
                    continue;
                var use = new UseCommanderAbility(team, tier, unit.Id);
                var after = trial.Clone();
                use.Apply(after);
                var then = Score(after.State, team, enemy, w);
                var gain = w.SmokeValue * (then - score) - UnitValues.Of(price);
                if (gain > (best?.Gain ?? 0))
                    best = (use, after, then, gain);
            }
            if (best is not { } pick)
                return smoke;
            smoke.Add(pick.Use);
            (trial, score) = (pick.After, pick.Score);
        }
    }

    /// <summary>The Damage Phase as both sides would plan it now: what we expect to deal, less what we expect to take.</summary>
    private static double Score(GameState state, TeamId team, TeamId enemy, AiWeights w) =>
        Targeting.Plan(state, team, w, Visibility.SeenByTeam(state, team), machineGunsPin: true).ExpectedValue
        - Targeting.Plan(state, enemy, w, Visibility.SeenByTeam(state, enemy), machineGunsPin: true).ExpectedValue;
}
