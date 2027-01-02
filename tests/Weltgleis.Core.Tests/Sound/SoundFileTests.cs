using System.Text.Json;
using Weltgleis.Core.Interface;
using Weltgleis.Core.Sound;

namespace Weltgleis.Core.Tests.Sound;

public class SoundFileTests
{
    /// <summary>A WAV file with 16 bits, with a part that nobody needs before the samples.</summary>
    internal static byte[] Wav(short[] samples, int channels = 1, int rate = 48000)
    {
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write("RIFF"u8);
        writer.Write(0);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(rate);
        writer.Write(rate * channels * 2);
        writer.Write((short)(channels * 2));
        writer.Write((short)16);
        writer.Write("LIST"u8);
        writer.Write(3);
        writer.Write([1, 2, 3, 0]);
        writer.Write("data"u8);
        writer.Write(samples.Length * 2);
        foreach (var sample in samples) writer.Write(sample);
        return file.ToArray();
    }

    [Fact]
    public void WavFilesAreRead()
    {
        var one = SoundClip.FromWav(Wav([1, -2, 32767, -32768]));
        Assert.Equal(48000, one.Rate);
        Assert.Equal([1, -2, 32767, -32768], one.Left);
        Assert.Null(one.Right);
        var two = SoundClip.FromWav(Wav([1, -1, 2, -2, 3, -3], channels: 2, rate: 44100));
        Assert.Equal([1, 2, 3], two.Left);
        Assert.Equal([-1, -2, -3], two.Right!);
        Assert.Throws<InvalidDataException>(() => SoundClip.FromWav("something else"u8));
        Assert.Throws<InvalidDataException>(() => SoundClip.FromWav(Wav([1])[..40]));
    }

    [Fact]
    public void ARecordingIsCutIntoItsBlows()
    {
        var blows = new SoundClip(1000, [.. Enumerable.Range(0, 1050).Select(i => (short)i)]).Split(0.3).ToList();
        Assert.Equal(3, blows.Count);
        Assert.All(blows, b => Assert.Equal(300, b.Left.Length));
        Assert.Equal(600, blows[2].Left[0]);
    }

    private static SoundDefinition General => SoundDefinition.FromJson(File.ReadAllText(Path.Combine(Repository.Root, "content", "sounds", "sounds.json")), strict: true);

    [Fact]
    public void TheSoundsOfTheGameAreComplete()
    {
        Assert.Empty(General.Problems());
        var folder = Path.Combine(Repository.Root, "game", "assets", "sounds");
        var files = Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!).Where(f => !f.EndsWith(".import", StringComparison.Ordinal)).Order(StringComparer.Ordinal);
        Assert.Equal(General.Files.Keys.Order(StringComparer.Ordinal), files);
        // Without compression, or the game could not read them.
        foreach (var import in Directory.GetFiles(folder, "*.wav.import")) Assert.Contains("compress/mode=0", File.ReadAllText(import));
        var credits = File.ReadAllText(Path.Combine(Repository.Root, "content", "CREDITS.md"));
        foreach (var (name, origin) in General.Files)
        {
            var line = Assert.Single(credits.Split('\n'), l => l.Contains($"../game/assets/sounds/{name} ", StringComparison.Ordinal));
            Assert.Contains(origin.Author, line);
            Assert.Contains(origin.Source, line);
            Assert.Contains(origin.License.Replace('-', ' ').Replace("CC BY SA", "CC BY-SA"), line);
        }
    }

    [Theory]
    [InlineData("\"CC0-1.0\"", "\"CC-BY-NC-4.0\"", "licence")]
    [InlineData("\"CC0-1.0\"", "\"PDM-1.0\"", "licence")]
    [InlineData("\"file\": \"a.wav\"", "\"file\": \"b.wav\"", "b.wav is not among the files")]
    [InlineData("[[0, -60], [5, 0]]", "[[5, -60], [0, 0]]", "the first of each grows")]
    [InlineData("\"runs\"", "\"runs\": [], \"xruns\"", "either runs, or hits, or once")]
    [InlineData("\"at\": \"bogies\"", "\"at\": \"bogies\", \"share\": 0", "share")]
    [InlineData("a.wav", "A wave.wav", "files are called like")]
    public void MistakesAreFound(string old, string fresh, string problem)
    {
        const string json = """
            { "format": 1, "files": { "a.wav": { "author": "Somebody", "source": "here", "license": "CC0-1.0", "changes": "none" } },
              "layers": [{ "name": "one", "at": "bogies", "runs": [{ "file": "a.wav" }], "volume": [{ "input": "speed", "points": [[0, -60], [5, 0]] }] }] }
            """;
        Assert.Empty(SoundDefinition.FromJson(json, strict: true).Problems());
        Assert.Contains(problem, string.Join("\n", SoundDefinition.FromJson(json.Replace(old, fresh)).Problems()));
    }

    [Fact]
    public void WhatIsNewerIsSkippedOrRefused()
    {
        Assert.Throws<JsonException>(() => SoundDefinition.FromJson("""{ "format": 2, "files": {}, "layers": [] }"""));
        Assert.Empty(SoundDefinition.FromJson("""{ "format": 1, "files": {}, "layers": [], "smell": 3 }""").Problems());
        Assert.Throws<JsonException>(() => SoundDefinition.FromJson("""{ "format": 1, "files": {}, "layers": [], "smell": 3 }""", strict: true));
    }

    [Fact]
    public void VolumesAreStored()
    {
        var settings = new SoundSettings { Muted = true, All = 30, Train = 0, Surroundings = 55 };
        Assert.Equal(settings, SoundSettings.FromJson(settings.ToJson()));
        Assert.Equal(new SoundSettings(), SoundSettings.FromJson("{}"));
        Assert.Equal(100, SoundSettings.FromJson("""{ "train": 900 }""").Train);
        Assert.Equal(0, SoundSettings.GainOf(0));
        Assert.Equal(1, SoundSettings.GainOf(100));
    }
}
