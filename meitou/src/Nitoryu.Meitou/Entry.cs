using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Combat;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Nitoryu.Api;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>Where the client starts the port. Nothing is registered or patched before another author's port is ruled out.</summary>
public sealed class Entry : IMod, IModDataPhase, INitoryu
{
    /// <summary>The same id both older ports use, so a save keeps its level.</summary>
    const string SkillId = "nitoryu.ambidexterity";

    Rules? _rules;

    int INitoryu.Version => 1;
    DuelistInfo? INitoryu.Info(World world, CharacterId character) => Duels.Info(world, character);
    string? INitoryu.Setting(string fcsKey) => _rules is { } rules && SettingTable.All.FirstOrDefault(s => s.FcsKey == fcsKey) is { } setting ? rules.Options.Value(setting.Id) : null;
    void INitoryu.Subscribe(string owner, Action<World, DuelEvent> heard) => _rules?.Addons.Listen(owner, heard);
    void INitoryu.AddPairRule(string owner, Func<PairQuery, PairDecision> rule) => _rules?.Addons.Rule(owner, rule);
    void INitoryu.AddMoveFilter(string owner, Func<MoveQuery, MoveWord> filter) => _rules?.Addons.Filter(owner, filter);

    public void EditData(ModDataContext context)
    {
        OtherPorts.Yield(context.Name, context.Folder);
        Clips.Link(context);
        Dummies.Translate(context, Texts.Read(context.Folder, ""));
    }

    public void Initialize(ModContext context)
    {
        OtherPorts.Yield(context.Name, context.Folder);
        var texts = Texts.Read(context.Folder, context.Language);
        var store = new Settings.Store(context.Data, context.Folder);
        var file = store.Read();
        var menu = new SettingsPage(file.Options);
        if (!context.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase)) context.AddTranslations(context.Language, SettingsPage.Translations(texts));
        var group = context.AddSettings(menu);   // sets what the player changed before
        var settings = store.Read(menu.Changes);
        foreach (string problem in settings.Options.Problems) context.Log(problem);
        string[] set = [.. SettingTable.All.Where(x => settings.Options.Source(x.Id) != SettingSource.Default)
            .Select(x => $"{x.FcsKey} = {settings.Options.Value(x.Id)} ({settings.Options.Source(x.Id)})")];
        if (set.Length > 0) context.Log("set: " + string.Join("; ", set));
        void Page(IReadOnlyDictionary<string, string> changes) =>
            context.Log("settings page: " + (changes.Count == 0 ? "nothing is changed" : string.Join("; ", changes.Select(c => $"{c.Key} = {c.Value}"))));
        if (menu.Changes.Count > 0) Page(menu.Changes);
        var techniques = context.Population.Combat.Techniques;
        var techniqueFields = techniques.Select((t, i) => (i, (IRecordFields)new Fields(context.Data.Find(t.StringId)!), IsPrivate(t))).ToArray();
        MoveBook Moves(Settings set) => new(techniqueFields, set.Options.Ini);
        var rules = _rules = new Rules(settings, Moves(settings), techniques, texts, context.RngPurpose) { Addons = new(context.Log) };
        foreach (string id in rules.Moves.Ignored) context.Log($"{id} is marked as a move of ours but a weapon can draw it: ignored");

        var look = new Look(context.Folder, texts);
        var page = new StatsPage(rules, look);
        rules.Skill = page.Skill(SkillId);
        // Hidden by the player: levels are still kept and trained, only the stats window does not list it.
        if (settings.Options.Ini.On("Stats", "show")) rules.Skill = context.AddSkill(rules.Skill);
        int moveRevision = store.FileRevision;
        static bool KeyIn(string key, ReadOnlySpan<string> sections)
        {
            foreach (string section in sections)
                if (key.StartsWith(section, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        static bool Changed(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after, ReadOnlySpan<string> sections)
        {
            foreach (var (key, value) in after)
                if (KeyIn(key, sections) && before.GetValueOrDefault(key) != value) return true;
            foreach (var key in before.Keys)
                if (KeyIn(key, sections) && !after.ContainsKey(key)) return true;
            return false;
        }
        void Take(IReadOnlyDictionary<string, string> changes, IReadOnlyDictionary<string, string> before)
        {
            var now = store.Read(changes);
            bool reloaded = store.FileRevision != moveRevision;
            moveRevision = store.FileRevision;
            rules.Set(now, reloaded || Changed(before, changes, ["Moves.", "Animations.", "Test."]) ? Moves(now) : rules.Moves);
            if (reloaded || Changed(before, changes, ["OffHand.", "Animations.", "Guard.", "Test."]))
                BladePose.Set(PoseRules.Read(now.Options));
            Page(menu.Changes);
        }
        var taken = menu.Changes;
        rules.Take = changes =>
        {
            if (changes.Count == taken.Count && changes.All(c => taken.GetValueOrDefault(c.Key) == c.Value)) return false;
            var before = taken;
            taken = changes;
            Take(changes, before);
            return true;
        };
        var joined = new Joined(rules, () => menu.Changes, context.Log);
        group.Changed += _ =>
        {
            if (!joined.Changed()) context.Enqueue(new SettingsCommand(menu.Changes) { Tick = context.Tick });
        };
        Net.Register(context);
        Duels? duels = null;
        context.AddSystem("duels", build =>
        {
            Clips.Lead(build.Options.AnimationLengths, context.Log);
            rules.Take(menu.Changes);   // changed on the title screen, before there was a world to tell; or a server's rules were in force
            return duels = new Duels(rules, build);
        }, SystemAnchor.AfterPart(StandardParts.Combat));
        context.AddSystem("sheets", _ => new SheetsSource(duels!), SystemAnchor.AfterPart(StandardParts.Combat));
        context.AddSystem("rules", _ => new RulesSource(rules), SystemAnchor.AfterPart(StandardParts.Combat));
        var marks = new Marks(rules, look);
        var buttons = new Buttons(rules, look);
        context.AddFrame(frame =>
        {
            joined.Frame(frame._host.Session);
            look.Frame(frame);
            marks.Frame(frame);
        });
        context.AddUi(marks);
        context.AddUi(buttons);
        context.AddUi(page);
        context.AddStatsContent(page.Arrange);
        context.MeitouUi.AddPortraitOverlay((_, member, _, area) => marks.Seen(member, area));
        context.AddKeyAction("stance", texts.Hotkey, buttons.Key, Buttons.Hotkey(settings.Options.Ini));
        BladePose.Works = false;
        Patches.AddFaithfulContent.Buttons = buttons;
        context.AddPoseModifier(new BladePose());
        Patches.Patches.Apply(context.Harmony, context.Log, () => BladePose.Start(PoseRules.Read(settings.Options), context.Log));
        Duels.Stopped = false;
        Duels.Harmony = context.Harmony;
        Duels.Say = context.Log;
        context.AddConsoleCommand("nitoryu-stance", "nitoryu-stance on|off|any|types", "Two-blade stance of the selected characters", StanceCommand.Run);
        context.AddConsoleCommand("nitoryu-status", "nitoryu-status", "Path, rank and Dual Wielding of the selected characters", c => joined.Here ? look.Status(c) : Duels.Status(c));
        context.Log($"{rules.Moves.All.Count} moves, {context.Folder}");
    }

    // The category of our records: neither a weapon nor a creature draws from it.
    const int PrivateCategory = 21;

    static bool IsPrivate(CombatTechnique t) => t.Animal == PrivateCategory && (t.Kinds & ~WeaponKinds.OneHanded) == 0 && !t.IsBlock && !t.IsDodge;
}

/// <summary>What a fight needs. The settings may change between two ticks; whoever reads them takes the object of the moment, which never changes.</summary>
internal sealed class Rules(Settings settings, MoveBook moves, IReadOnlyList<CombatTechnique> techniques, Texts texts, RngPurpose purpose)
{
    public IReadOnlyList<CombatTechnique> Techniques => techniques;
    public Texts Texts => texts;
    public RngPurpose Purpose => purpose;
    public ModSkill Skill { get; set; } = null!;
    public required Addons Addons { get; init; }

    public Options Options { get; private set; } = settings.Options;
    public IReadOnlyDictionary<string, WeaponTraits> Weapons { get; private set; } = settings.Weapons;
    public Authored Authored { get; private set; } = settings.Authored;
    public MoveBook Moves { get; private set; } = moves;
    public StanceRules Stance { get; private set; } = new(settings.Options);
    public LeftHand Left { get; private set; } = new(settings.Options);
    public HandsRules Hands { get; private set; } = HandsRules.Read(settings.Options.Ini);

    /// <summary>Takes in what the player changed on the settings page. False: nothing new.</summary>
    internal Func<IReadOnlyDictionary<string, string>, bool> Take { get; set; } = _ => false;

    internal void Set(Settings now, MoveBook book)
    {
        (Options, Weapons, Authored, Moves) = (now.Options, now.Weapons, now.Authored, book);
        (Stance, Left, Hands) = (new(now.Options), new(now.Options), HandsRules.Read(now.Options.Ini));
    }
}
