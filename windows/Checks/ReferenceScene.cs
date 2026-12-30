using System.IO;
using System.Text.Json;

internal sealed record ReferenceScene(string Line, string Translation, string Phrase, string Meaning,
    string[] Detail, string Word, string[] Definition, string[][] History)
{
    public static ReferenceScene Load() =>
        JsonSerializer.Deserialize<ReferenceScene>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "scene.json")),
            JsonSerializerOptions.Web) ?? throw new InvalidDataException("Missing reference scene");

    public string Answer => Translation + "\n短语｜" + Phrase + "｜" + Meaning + "\n" + string.Join("\n", Detail);
    public string Entry => JsonSerializer.Serialize(new
    {
        meaning = Definition[0], form = Definition[1].Split('｜')[1], usage = Definition[2].Split('｜')[1]
    });
}
