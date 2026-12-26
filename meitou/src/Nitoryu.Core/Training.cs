namespace Nitoryu.Core;

public enum Lesson { Hit, WasBlocked, Missed, Blocked, HitTaken }

/// <summary>What one blow teaches: Dual Wielding, on the scale the game uses for a weapon skill.</summary>
public static class Training
{
    /// <summary>Dual Wielding learns at half a weapon skill's pace.</summary>
    const float Pace = 0.5f;

    static readonly float[] Factors = [1, 0.4f, 0.1f, 0.1f, 2];

    /// <param name="unit">The game's experience for one event.</param>
    /// <param name="ratio">The game's factor for the difference between Dual Wielding and the opponent's skill.</param>
    /// <param name="race">The race's modifier: Melee Defence for a hit taken, the weapon skill for the rest.</param>
    /// <param name="twin">Both blades strike in this move. <paramref name="riposte"/>: it answers a block.</param>
    /// <param name="parried">The second blade stopped the blow.</param>
    /// <param name="weapons">The weapons' own factor.</param>
    public static float Amount(Options o, Lesson lesson, float unit, float ratio, float race, bool twin, bool riposte, bool parried, bool outnumbered,
        float weapons, float lowerSkill, float level)
    {
        float amount = unit * Factors[(int)lesson] * ratio * race * Pace * Positive(o, SettingId.AmbXpShare);
        float deed = 1;
        switch (lesson)
        {
            case Lesson.HitTaken: amount *= Positive(o, SettingId.AmbXpHitTaken); break;
            case Lesson.Blocked when parried: deed = Positive(o, SettingId.AmbXpParry); break;
            case Lesson.Hit or Lesson.WasBlocked:
                float two = twin && lesson == Lesson.Hit ? Positive(o, SettingId.AmbXpTwin) : 1, answer = riposte ? Positive(o, SettingId.AmbXpRiposte) : 1;
                deed = answer != 1 && answer >= two ? answer : two;
                break;
        }
        if (outnumbered) deed *= Positive(o, SettingId.AmbXpOutnumbered);
        // Below the weapon skill it learns faster, above it slower.
        float pull = o.On(SettingId.AmbXpPull) ? Math.Clamp(1 + (lowerSkill - level) / 50, 0.25f, 2) : 1;
        amount *= deed * weapons * pull;
        return float.IsFinite(amount) ? Math.Max(0, amount) : 0;
    }

    static float Positive(Options o, SettingId id) => Math.Max(0, o.F(id));
}
