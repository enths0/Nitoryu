using System.Runtime.CompilerServices;
using Meitou.Modding;
using Nitoryu.Api;

namespace NitoryuAddonSample;

/// <summary>
/// What Nitoryu gives another code mod, in one file: a log line for every event with the fighter's state, a pair rule (a heavy weapon pairs with a
/// sabre or a katana) and a move filter (such a pair does no twin strikes). The manual is docs/api.md.
/// </summary>
public sealed class Entry : IMod
{
    const int Katana = 0, Sabre = 1, Heavy = 3;

    public void Initialize(ModContext context)
    {
        // Nitoryu is optional: without it, or while another port of it runs, this mod works alone.
        if (context.HasDependency("enths0.nitoryu")) Join(context);
        else context.Log("Nitoryu is not there");
    }

    // A method of its own that is not inlined: the names of an absent mod's types may not be looked up.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Join(ModContext context)
    {
        var nitoryu = context.Dependency<INitoryu>("enths0.nitoryu")!;
        context.Log($"API {nitoryu.Version}, weapon categories '{nitoryu.Setting("nitoryu weapon categories")}'");
        nitoryu.Subscribe(context.Name, (world, e) =>
        {
            string line = $"event {e.Kind} {e.Character.Slot} other {e.Other?.Slot ?? -1} value {e.Value} amount {e.Amount:0.0} {e.Move} {e.Reason} '{e.Text}'";
            if (nitoryu.Info(world, e.Character) is { } now) line += $" | dual {now.Dual} rank {now.Rank} path {now.Path:0.0} dual wielding {now.DualWielding:0.0}";
            context.Log(line);
        });
        nitoryu.AddPairRule(context.Name, Pair);
        nitoryu.AddMoveFilter(context.Name, move => move is { TwoHandedPair: true, Kind: MoveKind.Twin } ? MoveWord.Refuse : MoveWord.Default);
    }

    // Asked again and again: only look at the question and answer.
    static PairDecision Pair(PairQuery q)
    {
        if (q.CategoryA == Heavy == (q.CategoryB == Heavy)) return PairWord.Default;   // two heavy weapons or none: Nitoryu's own rule
        int other = q.CategoryA == Heavy ? q.CategoryB : q.CategoryA;
        if (other is not (Katana or Sabre)) return PairWord.Default;
        // A fifth lighter than the two weigh, but a tenth slower.
        return new PairDecision(PairWord.AllowTwoHanded) { Weight = 0.8f, AttackSpeed = 0.9f };
    }
}
