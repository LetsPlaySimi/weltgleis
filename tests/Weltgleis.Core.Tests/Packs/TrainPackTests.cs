using System.Globalization;
using System.Net;
using System.Text.Json;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Core.Tests.Packs;

public sealed class TrainPackTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("weltgleis-trains-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Source => Path.Combine(_folder, "vehicles");
    private string Output => Path.Combine(_folder, "release");

    private void Write(string path, string text)
    {
        var file = Path.Combine(Source, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private void Livery(string vehicle, string id, string body = "#c4161c") => Write($"{vehicle}/liveries/{id}/livery.json",
        $$"""{"format":1,"id":"{{id}}","name":"Livery {{id}}","authors":["Somebody"],"license":"CC0-1.0","paint":{"body":"{{body}}","roof":"#808080","bands":[{"from":1,"to":1.2,"colour":"#ffffff"} ] } }""");

    private void Vehicle(string id, string model = "test-locomotive", string kind = "locomotive", params string[] liveries)
    {
        Write($"{id}/vehicle.json", $$"""{"format":1,"id":"{{id}}","name":"Vehicle {{id}}","kind":"{{kind}}","authors":["Somebody"],"license":"CC0-1.0"}""");
        Write($"{id}/physics.json", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vehicles", model + ".json")));
        foreach (var livery in liveries) Livery(id, livery);
    }

    private sealed class Release(string folder) : HttpMessageHandler
    {
        public bool Offline { get; set; }
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (Offline) throw new HttpRequestException("offline");
            var name = request.RequestUri!.Segments[^1];
            Asked.Add(name);
            var file = Path.Combine(folder, name);
            return Task.FromResult(File.Exists(file) ? new HttpResponseMessage { Content = new ByteArrayContent(File.ReadAllBytes(file)) } : new(HttpStatusCode.NotFound));
        }
    }

    private sealed class Silent : IProgress<BuildProgress>
    {
        public void Report(BuildProgress value) { }
    }

    [Fact]
    public async Task LiveriesAreDownloadedOneByOneWithTheirVehicle()
    {
        Vehicle("loco", liveries: ["green", "red"]);
        Vehicle("coach", "test-coach", "coach", "green");
        TrainIndex.Build(Source, Output);
        var server = new Release(Output);
        var store = new TrainStore(Path.Combine(_folder, "player"), Path.Combine(_folder, "own"));
        using var downloader = new TrainDownloader(store, new ServiceAddresses(), server);
        Assert.Empty(store.Vehicles());
        Assert.True(await downloader.RefreshAsync(default));

        var loco = store.Index.Vehicles.Single(v => v.Id == "loco");
        Assert.Equal(6_400_000, loco.Power);
        Assert.Equal(Cabs.Both, loco.Shape.Cabs);
        await downloader.DownloadAsync([(loco, loco.Liveries.Single(l => l.Id == "red"))], new Silent(), default);
        var vehicle = Assert.Single(store.Vehicles());
        Assert.Equal("red", Assert.Single(vehicle.Liveries).Info.Id);
        Assert.Equal(90_000, vehicle.Definition.Mass);
        Assert.False(store.Has("loco", "green"));

        // The vehicle itself is there already and is not loaded again.
        server.Asked.Clear();
        await downloader.DownloadAsync([(loco, loco.Liveries.Single(l => l.Id == "green"))], new Silent(), default);
        Assert.StartsWith("loco.green-", Assert.Single(server.Asked));
        Assert.Equal(2, Assert.Single(store.Vehicles()).Liveries.Count);

        store.Remove("loco", "red");
        Assert.Single(Assert.Single(store.Vehicles()).Liveries);
        store.Remove("loco", "green");
        Assert.False(store.Has("loco"));
        Assert.Empty(store.Vehicles());
    }

    [Fact]
    public async Task WhatIsThereStaysUpToDate()
    {
        Vehicle("loco", liveries: ["green", "red"]);
        TrainIndex.Build(Source, Output);
        var server = new Release(Output);
        var store = new TrainStore(Path.Combine(_folder, "player"), Path.Combine(_folder, "own"));
        using var downloader = new TrainDownloader(store, new ServiceAddresses(), server);
        await downloader.RefreshAsync(default);
        var loco = Assert.Single(store.Index.Vehicles);
        await downloader.DownloadAsync(loco.Liveries.Select(l => (loco, l)).ToList(), new Silent(), default);
        Assert.Empty(downloader.Outdated());

        Livery("loco", "red", "#ff0000");
        Directory.Delete(Path.Combine(Source, "loco", "liveries", "green"), recursive: true);
        TrainIndex.Build(Source, Output);
        server.Offline = true;
        Assert.False(await downloader.RefreshAsync(default));
        Assert.Equal(2, Assert.Single(store.Vehicles()).Liveries.Count);

        server.Offline = false;
        await downloader.RefreshAsync(default);
        Assert.False(store.Has("loco", "green"));
        Assert.Equal("red", Assert.Single(downloader.Outdated()).Livery.Id);
        await downloader.DownloadAsync(downloader.Outdated(), new Silent(), default);
        Assert.Equal("#ff0000", Assert.Single(Assert.Single(store.Vehicles()).Liveries).Info.Paint!.Body);
        Assert.Empty(downloader.Outdated());
    }

    [Fact]
    public async Task EverythingIsBroughtUpToDateAtOnce()
    {
        Vehicle("loco", liveries: ["green", "red"]);
        Vehicle("coach", "test-coach", "coach", "green");
        TrainIndex.Build(Source, Output);
        var server = new Release(Output);
        var store = new TrainStore(Path.Combine(_folder, "player"), Path.Combine(_folder, "own"));
        using var downloader = new TrainDownloader(store, new ServiceAddresses(), server);
        Assert.True(store.IsEmpty);
        Assert.Empty((await downloader.UpdateAsync(new Silent(), default))!);
        var loco = store.Index.Vehicles.Single(v => v.Id == "loco");
        await downloader.DownloadAsync([(loco, loco.Liveries.Single(l => l.Id == "red"))], new Silent(), default);
        Assert.False(store.IsEmpty);
        Assert.Empty((await downloader.UpdateAsync(new Silent(), default))!);

        // The locomotive gets its sound, as the class 193 did.
        Write("loco/sounds.json", Motor);
        Write("loco/sounds/motor.wav", Sound.SoundFileTests.Wav(new short[1000]));
        TrainIndex.Build(Source, Output);
        server.Offline = true;
        Assert.Null(await downloader.UpdateAsync(new Silent(), default));
        Assert.Null(Assert.Single(store.Vehicles()).Sounds);

        server.Offline = false;
        Assert.Equal(["Vehicle loco"], await downloader.UpdateAsync(new Silent(), default));
        // What the player did not choose does not come along.
        Assert.Equal("red", Assert.Single(Assert.Single(store.Vehicles()).Liveries).Info.Id);
        Assert.NotNull(Assert.Single(store.Vehicles()).Sounds);
    }

    [Fact]
    public async Task DamagedArchivesAreRefused()
    {
        Vehicle("loco", liveries: ["red"]);
        var index = TrainIndex.Build(Source, Output);
        File.Copy(Path.Combine(Output, index.Vehicles[0].Liveries[0].File), Path.Combine(Output, index.Vehicles[0].File), overwrite: true);
        var store = new TrainStore(Path.Combine(_folder, "player"), Path.Combine(_folder, "own"));
        using var downloader = new TrainDownloader(store, new ServiceAddresses(), new Release(Output));
        await downloader.RefreshAsync(default);
        await Assert.ThrowsAsync<DownloadException>(() => downloader.DownloadAsync([(index.Vehicles[0], index.Vehicles[0].Liveries[0])], new Silent(), default));
        Assert.False(store.Has("loco"));
    }

    [Fact]
    public void EntriesThatThisVersionDoesNotKnowDoNotHideTheOthers()
    {
        Vehicle("a", liveries: ["red"]);
        Vehicle("b", liveries: ["red"]);
        var json = TrainIndex.Build(Source, Output).ToJson();
        var start = json.IndexOf("\"locomotive\"", StringComparison.Ordinal);
        Assert.Equal("b", Assert.Single(TrainIndex.FromJson(json.Remove(start, 12).Insert(start, "\"airship\"")).Vehicles).Id);
        Assert.Empty(TrainIndex.FromJson(json.Replace("\"file\": \"", "\"file\": \"../")).Vehicles);
        Assert.Throws<JsonException>(() => TrainIndex.FromJson("""{"format":9,"vehicles":[]}"""));
    }

    [Fact]
    public void TheCheckFindsWhatIsWrong()
    {
        void Expect(string problem)
        {
            Assert.Contains(problem, string.Join("\n", TrainChecker.Check(Path.Combine(Source, "loco"))));
            Directory.Delete(Source, recursive: true);
        }

        Vehicle("loco", liveries: ["red"]);
        Assert.Empty(TrainChecker.Check(Path.Combine(Source, "loco")));
        Write("loco/run.sh", "");
        Expect("run.sh does not belong");
        Vehicle("loco");
        Expect("at least one livery");
        Vehicle("loco", "test-coach", "locomotive", "red");
        Expect("needs a drive");
        Vehicle("loco", liveries: ["red"]);
        Livery("loco", "blue", "blue");
        Expect("liveries/blue: without a model.glb the vehicle needs a paint");
        Vehicle("loco", liveries: ["red"]);
        File.Delete(Path.Combine(Source, "loco", "physics.json"));
        Expect("physics.json is missing");
        Vehicle("loco", liveries: ["red"]);
        Directory.Move(Path.Combine(Source, "loco", "liveries", "red"), Path.Combine(Source, "loco", "liveries", "green"));
        Expect("has to be called red");
    }

    // ---- Models

    /// <summary>A binary glTF file with one box for the body and two bogies, as far as the check looks at it.</summary>
    private static byte[] Glb(double length = 19, string rear = "bogie_rear", double scale = 1, string lever = "lever.001")
    {
        var half = (length / 2).ToString(CultureInfo.InvariantCulture);
        var json = $$"""
            {"asset":{"version":"2.0"},"scene":0,"scenes":[{"nodes":[0]}],"materials":[{"name":"paint"}],
            "nodes":[{"name":"all","children":[1,2,3,5,8],"scale":[{{scale.ToString(CultureInfo.InvariantCulture)}},1,1]},{"name":"body","mesh":0,"rotation":[0,0.70710678,0,0.70710678]},
            {"name":"bogie_front","translation":[0,0,5],"children":[4]},{"name":"{{rear}}","translation":[0,0,-5]},{"name":"axle_1"},
            {"name":"cab_front","children":[6,7]},{"name":"driver_eye"},{"name":"lever"},{"name":"cab_rear","children":[9,10]},{"name":"driver_eye.001"},{"name":"{{lever}}"}],
            "meshes":[{"primitives":[{"attributes":{"POSITION":0},"material":0}]}],
            "accessors":[{"count":36,"componentType":5126,"type":"VEC3","min":[-{{half}},0,-1.45],"max":[{{half}},4,1.45]}]}
            """;
        var text = System.Text.Encoding.UTF8.GetBytes(json.PadRight((json.Length + 3) / 4 * 4));
        return [.. "glTF"u8, .. BitConverter.GetBytes(2), .. BitConverter.GetBytes(20 + text.Length), .. BitConverter.GetBytes(text.Length), .. "JSON"u8, .. text];
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, .. "IHDR"u8, 0, 0, 2, 0, 0, 0, 1, 0, 8, 6, 0, 0, 0];

    private void Write(string path, byte[] content)
    {
        Write(path, "");
        File.WriteAllBytes(Path.Combine(Source, path), content);
    }

    private void Model(byte[] model)
    {
        Vehicle("loco");
        Write("loco/model.glb", model);
        Write("loco/liveries/red/livery.json", """{"format":1,"id":"red","name":"Red","authors":["Somebody"],"license":"CC0-1.0"}""");
        foreach (var file in new[] { "left.png", "right.png", "textures/paint.png" }) Write($"loco/liveries/red/{file}", Png);
    }

    [Fact]
    public void ModelsHaveToFitTheirVehicle()
    {
        IReadOnlyList<string> Check() => TrainChecker.Check(Path.Combine(Source, "loco"));
        Model(Glb());
        Assert.Empty(Check());
        Model(Glb(length: 1900));
        Assert.Contains("1900.00 m long", string.Join("\n", Check()));
        Model(Glb(rear: "bogie_back"));
        Assert.Contains("bogie_rear", Assert.Single(Check()));
        Model(Glb(scale: 0.1));
        Assert.Contains("0.29 m wide", string.Join("\n", Check()));

        Model(Glb());
        Write("loco/liveries/red/textures/roof.png", Png);
        Assert.Contains("no material called roof", Assert.Single(Check()));
        File.Delete(Path.Combine(Source, "loco/liveries/red/textures/roof.png"));
        Write("loco/liveries/red/textures/Paint 2.png", Png);
        Assert.Contains("does not belong there", Assert.Single(Check()));
        File.Delete(Path.Combine(Source, "loco/liveries/red/textures/Paint 2.png"));
        File.Delete(Path.Combine(Source, "loco/liveries/red/right.png"));
        Assert.Contains("right.png is missing", Assert.Single(Check()));
    }

    [Fact]
    public void CabsHaveToFitTheirModel()
    {
        IReadOnlyList<string> Check(string variable = "cab.combined_lever", byte[]? model = null)
        {
            Model(model ?? Glb());
            Write("loco/cab.json", $$"""{"format":1,"controls":[{"part":"lever","kind":"lever","variable":"{{variable}}","turn":{"axis":"x","points":[[-1,-40],[1,40]] } } ] }""");
            return TrainChecker.Check(Path.Combine(Source, "loco"));
        }
        Assert.Empty(Check());
        Assert.Contains("cab.flux", Assert.Single(Check("cab.flux")));
        Assert.Contains("no lever in cab_rear", Assert.Single(Check(model: Glb(lever: "stick"))));
        Write("loco/cab/Arrow.gif", Png);
        Assert.Contains("does not belong there", Assert.Single(Check()));
    }

    [Fact]
    public void SignsHaveToBeInTheModel()
    {
        IReadOnlyList<string> Check(string part, string text)
        {
            Model(Glb(lever: "sign_side.001"));
            Write("loco/vehicle.json", $$"""{"format":1,"id":"loco","name":"Loco","kind":"locomotive","authors":["Somebody"],"license":"CC0-1.0","signs":[{"part":"{{part}}","size":[160,20],"dots":true,"texts":[{"at":[2,16],"text":"{{text}}"}]}]}""");
            return TrainChecker.Check(Path.Combine(Source, "loco"));
        }
        Assert.Empty(Check("sign_side", "{train.line} {train.destination}"));
        Assert.Contains("there is no sign_front", Assert.Single(Check("sign_front", "{train.line}")));
        Assert.Contains("train.colour", Assert.Single(Check("sign_side", "{train.colour}")));
        Assert.Contains("are called like", Assert.Single(Check("display", "{train.line}")));
    }

    [Fact]
    public void VehiclesAndLiveriesSayHowWornTheyAre()
    {
        Assert.Equal(new(0.4, 1), VehicleInfo.FromJson("""{"format":1,"id":"a","name":"A","kind":"wagon","authors":[],"license":""}""").UsualWear);
        Assert.Equal(new(0, 0.2), VehicleInfo.FromJson("""{"format":1,"id":"a","name":"A","kind":"wagon","authors":[],"license":"","wear":{"from":0,"to":0.2}}""").UsualWear);
        Assert.Equal(BodyShell.Ribbed, VehicleInfo.FromJson("""{"format":1,"id":"a","name":"A","kind":"wagon","authors":[],"license":"","shell":"ribbed"}""").Shell);

        Vehicle("loco", liveries: "red");
        Assert.Empty(TrainChecker.Check(Path.Combine(Source, "loco")));
        const string livery = """{"format":1,"id":"red","name":"Red","authors":["Somebody"],"license":"CC0-1.0","paint":{"body":"#c4161c","roof":"#808080"},"wear":{"from":0.3,"to":1}}""";
        Write("loco/liveries/red/livery.json", livery);
        Assert.Empty(TrainChecker.Check(Path.Combine(Source, "loco")));
        Write("loco/liveries/red/livery.json", livery.Replace("0.3", "1.3"));
        Assert.Contains("wear and age go from 0", Assert.Single(TrainChecker.Check(Path.Combine(Source, "loco"))));
    }

    [Fact]
    public void LiveriesChooseALanguageThatTheCabKnows()
    {
        Model(Glb());
        Write("loco/liveries/red/livery.json", """{"format":1,"id":"red","name":"Red","authors":["Somebody"],"license":"CC0-1.0","language":"de"}""");
        Assert.Contains("no texts in the language de", Assert.Single(TrainChecker.Check(Path.Combine(Source, "loco"))));
        Write("loco/cab.json", """{"format":1,"controls":[{"part":"lever","kind":"switch","variable":"cab.parking_brake"}],"languages":{"de":{}}}""");
        Assert.DoesNotContain("language", string.Join("\n", TrainChecker.Check(Path.Combine(Source, "loco"))));
    }

    [Fact]
    public async Task ModelsAndPicturesAreDownloaded()
    {
        Model(Glb());
        TrainIndex.Build(Source, Output);
        var server = new Release(Output);
        var store = new TrainStore(Path.Combine(_folder, "player"), Path.Combine(_folder, "own"));
        using var downloader = new TrainDownloader(store, new ServiceAddresses(), server);
        await downloader.RefreshAsync(default);
        await downloader.FetchPicturesAsync(default);
        var loco = Assert.Single(store.Index.Vehicles);
        Assert.Equal(Png, File.ReadAllBytes(store.PictureOf(loco.Liveries[0])!));
        server.Asked.Clear();
        await downloader.FetchPicturesAsync(default);
        Assert.Empty(server.Asked);

        await downloader.DownloadAsync([(loco, loco.Liveries[0])], new Silent(), default);
        var vehicle = Assert.Single(store.Vehicles());
        Assert.Equal(Glb(), File.ReadAllBytes(vehicle.Model!));
        Assert.Equal(Png, File.ReadAllBytes(Path.Combine(vehicle.Liveries[0].Folder!, "textures", "paint.png")));

        // Another picture under the same name is not taken.
        File.Delete(store.PictureOf(loco.Liveries[0])!);
        File.WriteAllBytes(Path.Combine(Output, loco.Liveries[0].Picture!), [.. Png, 0]);
        await downloader.FetchPicturesAsync(default);
        Assert.False(File.Exists(store.PictureOf(loco.Liveries[0])));
    }

    [Fact]
    public async Task OwnVehiclesTakeThePlaceOfDownloadedOnes()
    {
        Vehicle("loco", liveries: ["red"]);
        var index = TrainIndex.Build(Source, Output);
        var store = new TrainStore(Path.Combine(_folder, "player"), Source);
        using var downloader = new TrainDownloader(store, new ServiceAddresses(), new Release(Output));
        await downloader.DownloadAsync([(index.Vehicles[0], index.Vehicles[0].Liveries[0])], new Silent(), default);
        Vehicle("loco", liveries: ["green"]);
        Vehicle("unfinished");
        var vehicle = Assert.Single(store.Vehicles());
        Assert.True(vehicle.Own);
        Assert.Equal(2, vehicle.Liveries.Count);
        Assert.Null(vehicle.Model);
    }

    private const string Motor = """
        { "format": 1, "files": { "motor.wav": { "author": "Somebody", "source": "here", "license": "CC-BY-3.0", "changes": "none" } },
          "layers": [{ "name": "motors", "at": "vehicle", "runs": [{ "file": "motor.wav" }] }] }
        """;

    [Fact]
    public async Task SoundsHaveAnArchiveOfTheirOwn()
    {
        Vehicle("loco", liveries: ["red"]);
        var silent = Assert.Single(TrainIndex.Build(Source, Output).Vehicles);
        Assert.Null(silent.Sounds);
        Write("loco/sounds.json", Motor);
        Write("loco/sounds/motor.wav", Sound.SoundFileTests.Wav(new short[1000]));
        Assert.Empty(TrainChecker.Check(Path.Combine(Source, "loco")));
        TrainIndex.Build(Source, Output);
        var store = new TrainStore(Path.Combine(_folder, "player"), Path.Combine(_folder, "own"));
        using var downloader = new TrainDownloader(store, new ServiceAddresses(), new Release(Output));
        await downloader.RefreshAsync(default);
        var loco = Assert.Single(store.Index.Vehicles);
        // Older versions of the game refuse archives with files that they do not know, so nothing of that may change for them.
        Assert.Equal((silent.File, silent.Hash), (loco.File, loco.Hash));
        await downloader.DownloadAsync([(loco, loco.Liveries[0])], new Silent(), default);
        var vehicle = Assert.Single(store.Vehicles());
        Assert.True(File.Exists(Path.Combine(vehicle.Sounds!, "sounds", "motor.wav")));
        Assert.Empty(downloader.Outdated());

        // They go when the vehicle loses them.
        File.Delete(Path.Combine(Source, "loco", "sounds.json"));
        TrainIndex.Build(Source, Output);
        await downloader.RefreshAsync(default);
        Assert.Null(Assert.Single(store.Vehicles()).Sounds);
    }

    [Fact]
    public void SoundsAreChecked()
    {
        string Check() => string.Join("\n", TrainChecker.Check(Path.Combine(Source, "loco")));
        Vehicle("loco", liveries: ["red"]);
        Write("loco/sounds/motor.wav", Sound.SoundFileTests.Wav(new short[1000]));
        Assert.Contains("of no use without a sounds.json", Check());
        Write("loco/sounds.json", Motor);
        Assert.Equal("", Check());
        Write("loco/sounds.json", Motor.Replace("motor.wav", "other.wav"));
        Assert.Contains("other.wav is missing", Check());
        Assert.Contains("motor.wav is not in sounds.json", Check());
        Write("loco/sounds.json", Motor.Replace("vehicle", "moon"));
        Assert.Contains("sounds.json", Check());
        Write("loco/sounds.json", Motor);
        Write("loco/sounds/motor.wav", "no sound");
        Assert.Contains("not a WAV file", Check());
        Write("loco/sounds/Motor 2.wav", "no sound");
        Assert.Contains("does not belong there", Check());
    }

    [Fact]
    public void TheLastTrainIsRemembered()
    {
        var store = new TrainStore(Path.Combine(_folder, "player"), Path.Combine(_folder, "own"));
        Assert.Empty(store.Plan);
        PlannedVehicle[] plan = [new("loco", "red"), new("coach", "green", Turned: true)];
        store.Plan = plan;
        Assert.Equal(plan, new TrainStore(Path.Combine(_folder, "player"), Path.Combine(_folder, "own")).Plan);
        Assert.Equal(new(), store.Service);
        store.Service = new("RE6 ", "Westerland (Sylt)");
        Assert.Equal(new("RE6", "Westerland (Sylt)"), new TrainStore(Path.Combine(_folder, "player"), Path.Combine(_folder, "own")).Service);
    }
}
