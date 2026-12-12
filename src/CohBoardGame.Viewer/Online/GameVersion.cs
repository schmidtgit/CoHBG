namespace CohBoardGame.Viewer.Online;

/// <summary>
/// The version of the game two viewers must share to play over the internet (the relay refuses entries from another):
/// the protocol between viewers, and a hash of the rules code the build computes (<see cref="RulesHash"/>, written by
/// the project file), so any change to how a log replays or whose step it is makes a new version by itself.
/// </summary>
public static partial class GameVersion
{
    /// <summary>The viewers' part of the protocol: bump it when what an entry holds or who writes what changes.</summary>
    public const int Protocol = 1;

    public static string Current => $"{Protocol}.{RulesHash}";
}
