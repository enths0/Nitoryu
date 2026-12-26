using Meitou.Data.Fcs;
using Meitou.Modding;

namespace Nitoryu.Port;

/// <summary>The pair training dummies and their research in the player's language, as the original writes them into the loaded records.</summary>
internal static class Dummies
{
    static readonly (string Building, string Research)[] Records = [("19", "20"), ("18", "21"), ("17", "22")];

    internal static void Translate(ModDataContext context, Texts texts)
    {
        if (texts.English) return;
        for (int n = 1; n <= Records.Length; n++)
        {
            var (building, research) = Records[n - 1];
            Write(building, $"dummy.name{n}", ("Description", $"dummy.desc{n}"), ("building group", "dummy.group"));
            Write(research, $"dummy.research{n}", ("description", $"dummy.research_desc{n}"), ("category", "dummy.research_category"));
        }

        void Write(string number, string name, params (string Field, string Key)[] fields)
        {
            string id = number + "-Nitoryu.mod";
            if (context.Data.Find(id) is not { } record || texts[name].Length == 0) return;
            var edit = context.Edit(id);
            edit.Name = texts[name];
            edit.Flags |= 2;   // renames
            foreach (var (field, key) in fields)
                if (record.Strings.ContainsKey(field) && texts[key].Length > 0) edit.Strings[field] = texts[key];
        }
    }
}
