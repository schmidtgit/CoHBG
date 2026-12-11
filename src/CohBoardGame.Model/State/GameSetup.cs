using CohBoardGame.Model.Content;

namespace CohBoardGame.Model.State;

/// <summary>One side of a game: its team, the player commanding it and the faction they play.</summary>
public sealed record TeamSetup(TeamId Team, PlayerId Player, Faction Faction)
{
    public override string ToString() => $"{Faction.Name} ({Team})";
}

/// <summary>What a game is played with: the map and the two teams (Team 1 spawns on the left, Team 2 on the right).</summary>
public sealed record GameSetup(MapEntry Map, TeamSetup Team1, TeamSetup Team2)
{
    public static GameSetup Create(MapEntry map, Faction team1, Faction team2) =>
        new(map, new TeamSetup(MapLibrary.Team1, new PlayerId(1), team1), new TeamSetup(MapLibrary.Team2, new PlayerId(2), team2));

    public IReadOnlyList<TeamSetup> Teams => [Team1, Team2];

    /// <summary>
    /// Buildings take damage and fall in the Damage Phase (BLD-5). On in every new game; off for a game saved before
    /// building damage was modelled (log format 1), so it replays as it was played.
    /// </summary>
    public bool BuildingDamage { get; init; } = true;

    public TeamSetup this[TeamId team] =>
        team == Team1.Team ? Team1 : team == Team2.Team ? Team2 : throw new ArgumentException($"No {team} in this game.", nameof(team));

    /// <summary>An empty board for this game.</summary>
    public GameState NewBoard() => new(Map.Create()) { BuildingsTakeDamage = BuildingDamage };
}
