using CohBoardGame.Model.Hexes;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Firing Arc (rulebook 4.1.3 and glossary): the unit's own hex, the hex in front of its facing, then a
/// cone widening from that hex using the forward three directions. At range k it covers 2k-1 hexes.
/// Heavy vehicle Frontal Armor uses the same arc (5.7).
/// </summary>
public static class FiringArc
{
    public static bool Contains(HexCoord origin, HexDirection facing, HexCoord target)
    {
        if (target == origin)
            return true;

        // Solve target = front + i·left + j·right; inside the cone iff i, j >= 0.
        // left/right are 120° apart, so the 2x2 determinant is ±1 and the solution is exact.
        var rel = target - origin.Neighbor(facing);
        var left = facing.Rotate(1).Offset();
        var right = facing.Rotate(-1).Offset();
        var det = left.Q * right.R - left.R * right.Q;
        var i = (rel.Q * right.R - rel.R * right.Q) / det;
        var j = (left.Q * rel.R - left.R * rel.Q) / det;
        return i >= 0 && j >= 0;
    }

    /// <summary>
    /// Whether AP from <paramref name="attackerHex"/> triggers a heavy vehicle's Frontal Armor:
    /// the attacker is inside its arc, but not on the same hex (Assault).
    /// </summary>
    public static bool FrontalArmorApplies(HexCoord vehicleHex, HexDirection facing, HexCoord attackerHex) =>
        attackerHex != vehicleHex && Contains(vehicleHex, facing, attackerHex);
}
