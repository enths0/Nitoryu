namespace Nitoryu.Core;

/// <summary>Fighting on with one weapon in the left hand when the right arm is out. What it costs falls with Dual Wielding, from the least that allows it to 100.</summary>
public sealed class LeftHand(Options options)
{
    readonly float _least = options.F(SettingId.LeftyMinAmbi);

    public bool On { get; } = options.On(SettingId.LeftyOn);

    /// <param name="skill">Dual Wielding after load and armour.</param>
    public bool Enough(float skill) => On && skill >= _least;

    public float Damage(float skill) => Rising(SettingId.LeftyDamageAtMin, skill);

    public float Speed(float skill) => Rising(SettingId.LeftySpeedAtMin, skill);

    /// <summary>Points off Melee Defence.</summary>
    public float Defence(float skill) => options.F(SettingId.LeftyBlockAtMin) * (1 - Progress(skill));

    float Rising(SettingId atLeast, float skill) => float.Lerp(options.F(atLeast), 1, Progress(skill));

    float Progress(float skill) => _least < 100 ? Math.Clamp((skill - _least) / (100 - _least), 0, 1) : 1;
}
