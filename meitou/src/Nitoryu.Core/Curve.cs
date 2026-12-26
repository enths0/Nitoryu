using System.Globalization;

namespace Nitoryu.Core;

/// <summary>"path:value,path:value" in rising Path: straight lines between the points, flat outside.</summary>
public sealed class Curve
{
    const int Most = 16;

    readonly (float Path, float Value)[] _points;

    Curve((float, float)[] points) => _points = points;

    public int Count => _points.Length;

    /// <summary>Null on anything malformed.</summary>
    public static Curve? Parse(string text)
    {
        var points = new List<(float Path, float Value)>();
        foreach (string item in text.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            string[] pair = item.Split(':');
            if (pair.Length != 2 || Number(pair[0]) is not { } path || Number(pair[1]) is not { } value || points.Count == Most
                || points.Count > 0 && path <= points[^1].Path)
                return null;
            points.Add((path, value));
        }
        return points.Count == 0 ? null : new Curve([.. points]);
    }

    static float? Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? (float)value : null;

    public float At(float path)
    {
        if (path <= _points[0].Path) return _points[0].Value;
        for (int i = 1; i < _points.Length; i++)
        {
            var (a, b) = (_points[i - 1], _points[i]);
            if (path <= b.Path) return a.Value + (b.Value - a.Value) * (path - a.Path) / (b.Path - a.Path);
        }
        return _points[^1].Value;
    }
}
