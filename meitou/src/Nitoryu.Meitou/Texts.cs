using Meitou.Localisation;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>The mod's texts from lang/*.ini in the player's language, English under it; <c>[Stats]</c> of Nitoryu.ini on top, as in the original.</summary>
internal sealed class Texts
{
    static readonly string[] Codes = ["en", "ru", "zh", "ja"];

    readonly Dictionary<string, string> _texts = new(StringComparer.OrdinalIgnoreCase);
    string _code = "en";

    internal static Texts Read(string folder, string language)
    {
        if (language.Length == 0) language = Loc.Language.Code;
        var ini = IniFile.Read(Path.Combine(folder, "Nitoryu.ini"));
        string code = ini.Text("General", "language") is { } own && Codes.Contains(own.ToLowerInvariant()) ? own.ToLowerInvariant()
            : Codes.FirstOrDefault(c => language.StartsWith(c, StringComparison.OrdinalIgnoreCase)) ?? "en";
        var texts = new Texts { _code = code };
        texts.Add(Path.Combine(folder, "lang", "en.ini"));
        if (code != "en") texts.Add(Path.Combine(folder, "lang", code + ".ini"));
        foreach (string key in texts._texts.Keys.Where(k => k.StartsWith("stats.", StringComparison.OrdinalIgnoreCase)).ToArray())
            if (ini.Text("Stats", key["stats.".Length..]) is { } set) texts._texts[key] = set;
        return texts;
    }

    void Add(string path)
    {
        if (!File.Exists(path)) return;
        foreach (string raw in File.ReadLines(path))
        {
            string line = raw.Trim().TrimStart('\uFEFF');
            int equals = line.IndexOf('=');
            if (equals > 0 && line[0] is not (';' or '#' or '[')) _texts[line[..equals].Trim()] = line[(equals + 1)..].Trim();
        }
    }

    internal bool English => _code == "en";

    /// <summary>"" for a text nobody wrote.</summary>
    internal string this[string key] => _texts.GetValueOrDefault(key, "");

    /// <summary>The port met an error and turned itself off.</summary>
    internal string Stopped => _code switch
    {
        "ru" => "Nitoryu: ошибка, стойка с двумя клинками отключена до перезапуска игры. Подробности в логе",
        "zh" => "Nitoryu：发生错误，双刀架势已停用，重启游戏后恢复。详情见日志",
        "ja" => "Nitoryu：エラーのため、二刀の構えはゲームを再起動するまで無効です。詳細はログを参照してください",
        _ => "Nitoryu: an error turned the two-blade stance off until the game is restarted. See the log",
    };

    /// <summary>The end of a hint; the English text is <see cref="SettingsPage.Restart"/>.</summary>
    internal string Restart => _code switch
    {
        "ru" => ". Действует после перезапуска игры", "zh" => "。重启游戏后生效", "ja" => "。ゲームの再起動後に有効になります", _ => SettingsPage.Restart,
    };

    /// <summary>The row of the settings' Controls page.</summary>
    internal string Hotkey => _code switch
    {
        "ru" => "Стойка с двумя клинками", "zh" => "双刀架势", "ja" => "二刀の構え", _ => "Two-blade stance",
    };

    /// <summary>Why the port did not start. The language files belong to 1.3.1 and stay as they are, so these lines live here.</summary>
    internal string Port(string other) => string.Format(_code switch
    {
        "ru" => "включён порт «{0}», работает он. Чтобы работал встроенный порт Nitoryu, выключите «{0}»",
        "zh" => "已启用移植版“{0}”，由它运行。若要使用 Nitoryu 自带的移植版，请关闭“{0}”",
        "ja" => "移植版「{0}」が有効なため、そちらが動作します。Nitoryu 内蔵の移植版を使うには「{0}」を無効にしてください",
        _ => "the port \"{0}\" is enabled and runs instead. Turn \"{0}\" off to use the port built into Nitoryu",
    }, other);
}
