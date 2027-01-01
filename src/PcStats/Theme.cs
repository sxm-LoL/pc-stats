namespace PcStats;

internal sealed record Theme(Color Page, Color Card, Color Line, Color Text, Color Muted, bool Dark)
{
    public static readonly Dictionary<string, Theme> All = new()
    {
        ["Dark"] = Make("#0f1115", "#181b21", "#262a33", "#efefef", "#9ba1ac", true),
        ["Black"] = Make("#000000", "#0b0b0d", "#222226", "#efefef", "#929298", true),
        ["Slate"] = Make("#1e2430", "#272e3d", "#39435a", "#eceff4", "#a7b1c5", true),
        ["Light"] = Make("#eef0f4", "#ffffff", "#dde1e8", "#191c22", "#5d6472", false),
    };

    // Processor, graphics, memory, storage.
    public static readonly Dictionary<string, string[]> Accents = new()
    {
        ["Multicolour"] = ["#338ced", "#00a888", "#9887ef", "#338ced"],
        ["Blue"] = ["#338ced", "#338ced", "#338ced", "#338ced"],
        ["Green"] = ["#1fae4b", "#1fae4b", "#1fae4b", "#1fae4b"],
        ["Purple"] = ["#8b74ee", "#8b74ee", "#8b74ee", "#8b74ee"],
        ["Pink"] = ["#e24d8b", "#e24d8b", "#e24d8b", "#e24d8b"],
        ["Orange"] = ["#e76624", "#e76624", "#e76624", "#e76624"],
    };

    public static Theme Get(string name) => All.GetValueOrDefault(name) ?? All["Dark"];

    public static Color[] GetAccents(string name, string custom)
    {
        if (name == "Custom") return Enumerable.Repeat(Parse(custom), 4).ToArray();
        return (Accents.GetValueOrDefault(name) ?? Accents["Multicolour"]).Select(Parse).ToArray();
    }

    private static Color Parse(string hex)
    {
        try { return ColorTranslator.FromHtml(hex); }
        catch (Exception ex) when (ex is ArgumentException or FormatException) { return Color.DodgerBlue; }
    }

    private static Theme Make(string page, string card, string line, string text, string muted, bool dark) =>
        new(Parse(page), Parse(card), Parse(line), Parse(text), Parse(muted), dark);
}
