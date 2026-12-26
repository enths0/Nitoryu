namespace Nitoryu.Core;

public readonly record struct PathWeights(float Skill, float Dexterity, float Attack, float Defence, float Ambidexterity);

/// <summary>The Path, the ranks and what they do to speed and skill. Numbers come from the settings.</summary>
public static class Mastery
{
    /// <summary>The Path, 0-100: a weighted average of five inputs, each capped at 100.</summary>
    public static float Path(in PathWeights w, float lowerSkill, float dexterity, float attack, float defence, float ambidexterity) =>
        Math.Clamp(w.Skill * Cap(lowerSkill) + w.Dexterity * Cap(dexterity) + w.Attack * Cap(attack) + w.Defence * Cap(defence)
            + w.Ambidexterity * Cap(ambidexterity), 0, 100);

    static float Cap(float value) => Math.Clamp(value, 0, 100);

    /// <summary>The highest rank whose threshold the Path reaches; a rank missing from the list is out of reach.</summary>
    public static int Rank(float path, ReadOnlySpan<float> thresholds, int ranks)
    {
        int rank = 0;
        for (int i = 0; i < ranks; i++)
        {
            if (path >= (i < thresholds.Length ? thresholds[i] : 1000)) rank = i + 1;
        }
        return rank;
    }

    /// <summary>The highest rank at most <paramref name="rank"/> that the effective Ambidexterity allows.</summary>
    public static int CapRank(int rank, float ambidexterity, ReadOnlySpan<float> least)
    {
        while (rank > 0 && ambidexterity < (rank - 1 < least.Length ? least[rank - 1] : 0)) rank--;
        return rank;
    }

    /// <summary>Attack and block speed: a beginner is slower, a master with high Dexterity faster.</summary>
    public static float Speed(float path, float dexterity, float atZero, float fullAt, float bonusFrom, float bonus)
    {
        if (path < fullAt) return atZero + (1 - atZero) * path / fullAt;
        float span = 100 - bonusFrom;
        if (span <= 0) return 1 + bonus;
        return 1 + bonus * Math.Clamp((dexterity - bonusFrom) / span, 0, 1) * Math.Clamp((path - bonusFrom) / span, 0, 1);
    }

    /// <summary>The Melee Attack and Defence points a fighter with two blades loses.</summary>
    public static float Clumsiness(float atZero, float slope, float path) => Math.Max(0, atZero - slope * path);

    /// <summary>How far over the load limit, from the game's encumbrance factor (1: not overloaded).</summary>
    public static float Overload(float encumbrance) =>
        float.IsFinite(encumbrance) && encumbrance < 0.999f ? 1 / (0.05f + 0.95f * Math.Max(0, encumbrance)) - 1 : 0;

    public static float OverloadFactor(float overload, float floor)
    {
        if (overload <= 0) return 1;
        return Math.Max(floor, overload <= 0.05f ? 1 - 5.5f * overload : 0.75f - 0.5f * overload);
    }

    /// <param name="cut">The sum over the worn armour pieces.</param>
    public static float ArmourFactor(float cut, float floor) => float.IsFinite(cut) && cut > 0 ? Math.Max(floor, 1 - cut) : 1;
}
