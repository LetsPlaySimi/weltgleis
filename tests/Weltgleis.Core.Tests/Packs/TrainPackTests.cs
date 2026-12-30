using System.Net;
using System.Text.Json;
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
        var store = new TrainStore(Path.Combine(_folder, "player"));
        using var downloader = new TrainDownloader(store, new ServiceAddresses(), server);
        Assert.Empty(store.Vehicles());
        Assert.True(await downloader.RefreshAsync(default));

        var loco = store.Index.Vehicles.Single(v => v.Id == "loco");
        Assert.Equal(6_400_000, loco.Power);
        Assert.Equal(Cabs.Both, loco.Shape.Cabs);
        await downloader.DownloadAsync([(loco, loco.Liveries.Single(l => l.Id == "red"))], new Silent(), default);
        var vehicle = Assert.Single(store.Vehicles());
        Assert.Equal("red", Assert.Single(vehicle.Liveries).Id);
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
        var store = new TrainStore(Path.Combine(_folder, "player"));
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
        Assert.Equal("#ff0000", Assert.Single(Assert.Single(store.Vehicles()).Liveries).Paint.Body);
        Assert.Empty(downloader.Outdated());
    }

    [Fact]
    public async Task DamagedArchivesAreRefused()
    {
        Vehicle("loco", liveries: ["red"]);
        var index = TrainIndex.Build(Source, Output);
        File.Copy(Path.Combine(Output, index.Vehicles[0].Liveries[0].File), Path.Combine(Output, index.Vehicles[0].File), overwrite: true);
        var store = new TrainStore(Path.Combine(_folder, "player"));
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
        Expect("liveries/blue: the paint is impossible");
        Vehicle("loco", liveries: ["red"]);
        File.Delete(Path.Combine(Source, "loco", "physics.json"));
        Expect("physics.json is missing");
        Vehicle("loco", liveries: ["red"]);
        Directory.Move(Path.Combine(Source, "loco", "liveries", "red"), Path.Combine(Source, "loco", "liveries", "green"));
        Expect("has to be called red");
    }

    [Fact]
    public void TheLastTrainIsRemembered()
    {
        var store = new TrainStore(Path.Combine(_folder, "player"));
        Assert.Empty(store.Plan);
        PlannedVehicle[] plan = [new("loco", "red"), new("coach", "green", Turned: true)];
        store.Plan = plan;
        Assert.Equal(plan, new TrainStore(Path.Combine(_folder, "player")).Plan);
    }
}
