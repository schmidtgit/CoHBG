namespace CohBoardGame.Model;

public readonly record struct UnitId(int Value)
{
    public override string ToString() => $"U{Value}";
}

public readonly record struct PlayerId(int Value)
{
    public override string ToString() => $"P{Value}";
}

/// <summary>A team. The rulebook numbers them Team 1 and Team 2.</summary>
public readonly record struct TeamId(int Value)
{
    public override string ToString() => $"Team {Value}";
}
