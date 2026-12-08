using System.Security.Cryptography;
using System.Text;

namespace CohBoardGame.Model.Dice;

/// <summary>Where die results come from: real dice typed in, a recorded log, or a random generator.</summary>
public interface IDice
{
    DieFace Roll();
}

/// <summary>
/// Die faces written as letters, so a log can carry every roll: S SpentSpeed, F Flame, I AI, A AP, P Speed, H HE.
/// </summary>
public static class DiceText
{
    private const string Letters = "SFIAPH"; // in DieFace order

    public static char Letter(DieFace face) => Letters[(int)face];

    public static DieFace Face(char letter)
    {
        var index = Letters.IndexOf(char.ToUpperInvariant(letter));
        return index >= 0 ? (DieFace)index : throw new FormatException($"'{letter}' is not a die face (use {Letters}).");
    }
}

/// <summary>Replays rolls from a string of <see cref="DiceText"/> letters; running out is an error.</summary>
public sealed class RecordedDice(string faces) : IDice
{
    private int _next;

    public DieFace Roll() => _next < faces.Length
        ? DiceText.Face(faces[_next++])
        : throw new InvalidOperationException("The log has fewer dice rolls than this Damage Phase needs.");

    /// <summary>Rolls not used (a log with extra rolls does not match the rules any more).</summary>
    public int Unused => faces.Length - _next;
}

/// <summary>
/// Rolls fair dice and remembers them, so the rolls can be stored in the log. Without a <see cref="Random"/> the rolls
/// come from the operating system's cryptographic randomness: nobody, the AI included, can know them in advance.
/// A seeded <see cref="Random"/> is only for reproducing a game while debugging.
/// </summary>
public sealed class RandomDice(Random? random = null) : IDice
{
    private readonly StringBuilder _rolled = new();

    public DieFace Roll()
    {
        var count = DamageDie.Faces.Count;
        var face = DamageDie.Faces[random?.Next(count) ?? RandomNumberGenerator.GetInt32(count)];
        _rolled.Append(DiceText.Letter(face));
        return face;
    }

    public string Rolled => _rolled.ToString();
}
