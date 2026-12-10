namespace CohBoardGame.Ai;

/// <summary>
/// Opponents of distinct styles, for training: built on the untrained defaults, so each is a sane player with one
/// leaning. Trained only against itself and its past bests, a faction can settle on weights that just beat its own kind
/// (the Soviets ignoring danger, because no AI opponent punished it); these punish such habits.
/// </summary>
public static class AiStyles
{
    /// <summary>Goes for kills, sure ones above all, and closes in on what cannot get away.</summary>
    public static AiWeights Hunter { get; } = AiWeights.Default with
    {
        ExpectedExchange = 1.6, SureKill = 1.5, Evasion = 0.2, Exposure = 0.3, Engagement = 0.03,
    };

    /// <summary>Keeps its units out of reach and trades only when it comes out ahead, more so when leading.</summary>
    public static AiWeights Cautious { get; } = AiWeights.Default with
    {
        Exposure = 0.9, LossAversion = 1.6, LeadCaution = 1.4, OwnEvasion = 0.3,
    };

    /// <summary>Races for the flags and takes losses to hold them.</summary>
    public static AiWeights Rusher { get; } = AiWeights.Default with
    {
        Capturers = 3, FlagPressure = 1.2, Exposure = 0.2, LossAversion = 0.8,
    };

    public static IReadOnlyList<(string Name, AiWeights Weights)> All { get; } =
        [("hunter", Hunter), ("cautious", Cautious), ("rusher", Rusher)];
}
