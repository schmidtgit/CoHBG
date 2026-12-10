namespace CohBoardGame.Ai.Tests;

/// <summary>
/// Faction weights frozen for tests (Weights/ in this project): the trained ones the AI ships with
/// (<see cref="AiWeights.ForFaction"/>) are rewritten by every training run, and tests that check what the AI buys with
/// them must not fail because training moved a knob.
/// </summary>
public static class TestWeights
{
    public static AiWeights Soviet { get; } = Load("soviet.json");

    private static AiWeights Load(string file) =>
        AiWeights.FromJson(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Weights", file)));
}
