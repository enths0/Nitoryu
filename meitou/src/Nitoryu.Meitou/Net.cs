using Meitou.Game.Host;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Network;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>What the inventory and the stats window show of the players' characters. Apart from the fight, as it changes far less often.</summary>
internal sealed record SheetsView(IReadOnlyDictionary<CharacterId, Sheet> Sheets);

/// <summary>The settings of the server that count for everyone: "Section.key" of Nitoryu.ini and the value in force.</summary>
internal sealed record ServerRules(IReadOnlyDictionary<string, string> Values)
{
    // What a player sees on the own screen stays the player's.
    static readonly Setting[] Shared = [.. SettingTable.All.Where(s => s.IniKey.Length > 0 && s.IniSection is not ("Marks" or "Stats" or "Animations"))
        .DistinctBy(s => (s.IniSection, s.IniKey))];

    internal static ServerRules Of(Options options) => new(Shared.ToDictionary(s => $"{s.IniSection}.{s.IniKey}", s => options.Value(s.Id), StringComparer.OrdinalIgnoreCase));
}

/// <summary>
/// The port between a server and its players. A player sends one command, the switch of a stance; the server sends what the drawing, the buttons and
/// the stats window need. Everything else happens on the server alone.
/// </summary>
internal static class Net
{
    internal static void Register(ModContext context)
    {
        context.RegisterCommand("stance", new StanceCodec());
        context.RegisterSnapshotExtra("fighters", new FightersCodec());
        context.RegisterSnapshotExtra("sheets", new SheetsCodec());
        context.RegisterSnapshotExtra("rules", new RulesCodec());
    }

    /// <summary>Whether others are given what this world publishes.</summary>
    internal static bool Serves(World world) => world.Settings.Server is not null;

    internal static void Write(BinaryWriter w, CharacterId id)
    {
        w.Write7BitEncodedInt(id.Slot + 1);
        w.Write7BitEncodedInt(id.Generation);
    }

    internal static CharacterId Id(BinaryReader r) => new(r.Read7BitEncodedInt() - 1, r.Read7BitEncodedInt());

    /// <summary>Bytes in place of a number that is only looked at.</summary>
    internal static byte Share(float value, float most) => (byte)Math.Clamp(MathF.Ceiling(value / most * byte.MaxValue), 0, byte.MaxValue);
}

/// <summary>Anybody may send one, so whatever cannot be read is a command for nobody. Whose characters they are is asked by <see cref="Duels"/>.</summary>
internal sealed class StanceCodec : ICommandCodec<StanceCommand>
{
    const int Most = 256;

    public void Write(BinaryWriter w, StanceCommand command)
    {
        w.Write((byte)((byte)command.Switch << 1 | (command.On ? 1 : 0)));
        int count = Math.Min(command.Characters.Length, Most);
        w.Write((ushort)count);
        for (int i = 0; i < count; i++)
        {
            w.Write(command.Characters[i].Slot);
            w.Write(command.Characters[i].Generation);
        }
    }

    public StanceCommand Read(BinaryReader r, long tick)
    {
        long left = r.BaseStream.Length - r.BaseStream.Position;
        if (left < 3) return new([], StanceSwitch.Dual, false) { Tick = tick };
        byte what = r.ReadByte();
        int count = r.ReadUInt16();
        if (what > 3 || count > Most || left - 3 != count * 8L) count = 0;
        var ids = new CharacterId[count];
        for (int i = 0; i < count; i++) ids[i] = new(r.ReadInt32(), r.ReadInt32());
        return new(ids, (StanceSwitch)(what >> 1 & 1), (what & 1) != 0) { Tick = tick };
    }
}

/// <summary>
/// Most of the bytes a server sends for us, so every number is as short as the eye allows: a value that did not visibly change gives the same bytes,
/// and the same bytes are not sent again.
/// </summary>
internal sealed class FightersCodec : ISnapshotExtraCodec<FightersView>
{
    [Flags]
    enum Is : ushort
    {
        Dual = 1, InCombat = 2, Staggered = 4, Left = 8, Posed = 16, RunHeld = 32, Down = 64, Foreign = 128, ParryBehind = 256, BlockedBehind = 512, Coin = 1024,
        Face = 2048, Events = 4096, Hands = 8192,
    }

    // Half turns are far apart: two degrees are not seen, and the zones of a block are much wider.
    const float FaceStep = 2;

    public void Write(BinaryWriter w, FightersView view)
    {
        w.Write7BitEncodedInt(view.Fighters.Count);
        foreach (var f in view.Fighters.Values) Write(w, f);
        w.Write7BitEncodedInt(view.Marks.Count);
        foreach (var m in view.Marks.Values)
        {
            Net.Write(w, m.Id);
            w.Write(Net.Share(m.Flow, 1));
            w.Write((byte)(Math.Min(m.Stacks, 127) << 1 | (m.Chain ? 1 : 0)));
            w.Write((byte)Math.Min(m.Held, 255));
            if (m.Stacks > 0) Net.Write(w, m.By);
        }
    }

    static void Write(BinaryWriter w, FighterView f)
    {
        var g = f.Posed ? f.Guard : default;
        bool events = f.Posed && (g.Parry >= 0 || g.Blocked >= 0 || g.Struck >= 0);
        Is flags = 0;
        void Flag(bool on, Is flag)
        {
            if (on) flags |= flag;
        }
        Flag(f.Dual, Is.Dual);
        Flag(f.InCombat, Is.InCombat);
        Flag(f.Staggered, Is.Staggered);
        Flag(f.Left, Is.Left);
        Flag(f.Posed, Is.Posed);
        Flag(f.RunHeld, Is.RunHeld);
        Flag(g.Down, Is.Down);
        Flag(g.Foreign, Is.Foreign);
        Flag(g.ParryBehind, Is.ParryBehind);
        Flag(g.BlockedBehind, Is.BlockedBehind);
        Flag(g.Coin, Is.Coin);
        Flag(g.BlockFace is not null, Is.Face);
        Flag(events, Is.Events);
        Flag(g.Hands is not null, Is.Hands);
        Net.Write(w, f.Id);
        w.Write((ushort)flags);
        w.Write((byte)((int)f.Second << 4 | (int)f.Blades));
        if (!f.Posed) return;
        w.Write((byte)((int)g.Play << 4 | Math.Clamp(g.Rank, 0, 15)));
        w.Write7BitEncodedInt((int)MathF.Round(Math.Clamp(f.Speed, 0, 10000)));
        w.Write7BitEncodedInt((int)MathF.Round(Math.Clamp(f.MaxSpeed, 0, 10000)));
        w.Write((sbyte)Math.Clamp(g.BlockDirection, sbyte.MinValue, sbyte.MaxValue));
        if (g.BlockFace is { } face) w.Write((sbyte)MathF.Round(face / FaceStep));
        if (events)
        {
            w.Write7BitEncodedInt64(g.Parry + 1);
            w.Write7BitEncodedInt64(g.Blocked + 1);
            w.Write7BitEncodedInt64(g.Struck + 1);
        }
        if (g.Hands is { } clip)
        {
            w.Write((byte)clip);
            w.Write7BitEncodedInt((int)MathF.Round(Math.Clamp(g.HandsAge, 0, 60) * 100));
        }
    }

    public FightersView Read(BinaryReader r)
    {
        var fighters = new Dictionary<CharacterId, FighterView>();
        for (int n = r.Read7BitEncodedInt(); n > 0; n--)
        {
            var f = Fighter(r);
            fighters[f.Id] = f;
        }
        var marks = new Dictionary<CharacterId, MarkView>();
        for (int n = r.Read7BitEncodedInt(); n > 0; n--)
        {
            var m = new MarkView(Net.Id(r)) { Flow = r.ReadByte() / (float)byte.MaxValue };
            byte more = r.ReadByte();
            (m.Chain, m.Stacks, m.Held) = ((more & 1) != 0, more >> 1, r.ReadByte());
            if (m.Stacks > 0) m.By = Net.Id(r);
            marks[m.Id] = m;
        }
        return new(fighters, marks);
    }

    static FighterView Fighter(BinaryReader r)
    {
        var id = Net.Id(r);
        var flags = (Is)r.ReadUInt16();
        bool On(Is flag) => (flags & flag) != 0;
        byte look = r.ReadByte();
        var plain = new FighterView(id, On(Is.Dual), (SecondPlace)(look >> 4), default, On(Is.InCombat), On(Is.Staggered))
        {
            Left = On(Is.Left), Blades = (BladesShown)(look & 15), Posed = On(Is.Posed), RunHeld = On(Is.RunHeld), Key = Rng.Key(id),
        };
        if (!plain.Posed) return plain;
        byte play = r.ReadByte();
        int speed = r.Read7BitEncodedInt(), most = r.Read7BitEncodedInt(), direction = r.ReadSByte();
        float? face = On(Is.Face) ? r.ReadSByte() * FaceStep : null;
        var guard = new GuardFrame(0, (ArmsPlay)(play >> 4))
        {
            Rank = play & 15, BlockDirection = direction, BlockFace = face, Coin = On(Is.Coin), Down = On(Is.Down), Foreign = On(Is.Foreign),
            ParryBehind = On(Is.ParryBehind), BlockedBehind = On(Is.BlockedBehind),
        };
        if (On(Is.Events)) guard = guard with { Parry = r.Read7BitEncodedInt64() - 1, Blocked = r.Read7BitEncodedInt64() - 1, Struck = r.Read7BitEncodedInt64() - 1 };
        if (On(Is.Hands)) guard = guard with { Hands = (ClipId)r.ReadByte(), HandsAge = r.Read7BitEncodedInt() / 100f };
        return plain with { Guard = guard, Speed = speed, MaxSpeed = most };
    }
}

internal sealed class SheetsCodec : ISnapshotExtraCodec<SheetsView>
{
    public void Write(BinaryWriter w, SheetsView view)
    {
        w.Write7BitEncodedInt(view.Sheets.Count);
        foreach (var (id, sheet) in view.Sheets)
        {
            var s = sheet.Stance;
            Net.Write(w, id);
            w.Write((byte)((sheet.Paired ? 1 : 0) | (sheet.NeedsAny ? 2 : 0) | (sheet.On ? 4 : 0) | (sheet.Any ? 8 : 0) | (sheet.Mixed ? 16 : 0)));
            w.Write((byte)((int)sheet.Shape << 4 | (int)s.Rank));
            w.Write((byte)s.RankByPath);
            w.Write((byte)s.Reason);
            foreach (float value in (float[])[sheet.Level, sheet.Overload, sheet.LoadFactor, sheet.ArmourFactor, s.Path, s.Effective, s.SpeedFactor]) w.Write(value);
        }
    }

    /// <summary>The parts of the stance that only a fight reads stay behind.</summary>
    public SheetsView Read(BinaryReader r)
    {
        var sheets = new Dictionary<CharacterId, Sheet>();
        for (int n = r.Read7BitEncodedInt(); n > 0; n--)
        {
            var id = Net.Id(r);
            byte flags = r.ReadByte(), look = r.ReadByte(), byPath = r.ReadByte(), reason = r.ReadByte();
            float level = r.ReadSingle(), overload = r.ReadSingle(), load = r.ReadSingle(), armour = r.ReadSingle();
            var stance = Stance.None((StanceReason)reason) with { Rank = look & 15, RankByPath = byPath, Path = r.ReadSingle(), Effective = r.ReadSingle(), SpeedFactor = r.ReadSingle() };
            sheets[id] = new((flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0, level, stance, overload, load, armour, (PairShape)(look >> 4), (flags & 16) != 0);
        }
        return new(sheets);
    }
}

internal sealed class RulesCodec : ISnapshotExtraCodec<ServerRules>
{
    public void Write(BinaryWriter w, ServerRules rules)
    {
        w.Write7BitEncodedInt(rules.Values.Count);
        foreach (var (key, value) in rules.Values)
        {
            w.Write(key);
            w.Write(value);
        }
    }

    public ServerRules Read(BinaryReader r)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int n = r.Read7BitEncodedInt(); n > 0; n--) values[r.ReadString()] = r.ReadString();
        return new(values);
    }
}

/// <summary>Publishes the players' sheets. A source gives one thing, and these are sent only when they change.</summary>
internal sealed class SheetsSource(Duels duels) : ISnapshotSource
{
    public object? Publish(World world) => duels.Sheets(world);
}

/// <summary>Publishes the server's settings; nobody else needs them.</summary>
internal sealed class RulesSource(Rules rules) : ISnapshotSource
{
    ServerRules? _last;
    Options? _of;

    public object? Publish(World world)
    {
        if (Duels.Stopped || !Net.Serves(world)) return null;
        if (_of != rules.Options) (_of, _last) = (rules.Options, ServerRules.Of(rules.Options));
        return _last;
    }
}

/// <summary>The settings in force on a player's side of a server: the server's rules over the player's own page and file.</summary>
internal sealed class Joined(Rules rules, Func<IReadOnlyDictionary<string, string>> page, Action<string> log)
{
    ServerRules? _server;
    volatile bool _joined;

    /// <summary>The world is on a server.</summary>
    internal bool Here => _joined;

    /// <summary>The page was changed. False: there is a world here, and it takes the change by a command.</summary>
    internal bool Changed()
    {
        if (!_joined) return false;
        Take();
        return true;
    }

    internal void Frame(ClientSession session)
    {
        _joined = !session.HasWorld;
        if (!_joined)
        {
            _server = null;
            return;
        }
        if (session.CurrentSnapshot.Extra<ServerRules>() is not { } server || ReferenceEquals(server, _server)) return;
        _server = server;
        var before = rules.Options;
        if (Take()) log("the server's rules: " + (ServerRules.Of(before).Values.Where(own => server.Values.GetValueOrDefault(own.Key) is { } its && its != own.Value)
            .Select(own => $"{own.Key} = {server.Values[own.Key]}").ToArray() is { Length: > 0 } other ? string.Join("; ", other) : "the same as here"));
    }

    bool Take()
    {
        var all = new Dictionary<string, string>(page(), StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in _server?.Values ?? new Dictionary<string, string>()) all[key] = value;
        return rules.Take(all);
    }
}
