using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Geo;
using Weltgleis.Geo.Packs;

namespace Weltgleis.Core.Tests.Packs;

public sealed class PackTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("weltgleis-packs").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private PackStore Store(string name = "player") => new(Path.Combine(_folder, name, "packs"), Path.Combine(_folder, name, "own"));

    private static readonly PackObject Bench = new() { Kind = "bench", At = [51.0001, 6.0002], On = HeightBase.Rails, Up = 0.76, Turn = 90 };

    /// <summary>A small pack at 51° north, 6° east.</summary>
    private static Pack Make(PackStore store, string name = "Bad Übach Hbf", params PackObject[] more)
    {
        var pack = store.Create(name);
        return store.Save(pack with
        {
            Info = pack.Info with { Authors = ["Somebody"] },
            Changes = pack.Changes with
            {
                Objects = [Bench, .. more],
                Ground = [new(GroundTool.Raise, [51.0002, 6.0001], 20, 2.5)],
                Clear = [new(ClearKind.Trees, [51.0002, 6.0001], 30)],
                Signals = new() { ["osm:node/5"] = new() { Remove = true } },
            },
        });
    }

    private static NetworkData Network(double latitude = 51, double longitude = 6)
    {
        Point At(double north, double east) => Projection.ToLocal(latitude, longitude, new(51 + north, 6 + east));
        var (a, b) = (At(0, -0.01), At(0, 0.01));
        SignalData Signal(long id, Point at) => new() { Id = id, X = at.X, Z = at.Z, Dx = 1, Dz = 0, Tags = new() { ["main"] = "DE-ESO:hp" } };
        return new()
        {
            Format = 1,
            Name = "",
            Attribution = "",
            OriginLatitude = latitude,
            OriginLongitude = longitude,
            From = "",
            To = "",
            Nodes = [new(1, a.X, a.Z), new(2, b.X, b.Z)],
            Ways = [new() { Id = 1, Nodes = [1, 2] }],
            Stations = [],
            Signals = [Signal(5, At(0, 0)), Signal(6, At(0, 0.002))],
        };
    }

    [Fact]
    public void SavedPacksAreTheSameWhenTheyAreReadAgain()
    {
        var pack = Make(Store());
        Assert.Equal("bad-uebach-hbf", pack.Info.Id);
        Assert.Empty(PackChecker.Check(pack.Folder));
        var read = Assert.Single(Store().Own());
        Assert.Equal(pack.Changes.Objects, read.Changes.Objects, (a, b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b));
        Assert.Equal(pack.Changes.ToJson(), read.Changes.ToJson());
        Assert.Contains("    {\"kind\":\"bench\",\"at\":[51.0001,6.0002],\"on\":\"rails\",\"up\":0.76,\"turn\":90}\n", read.Changes.ToJson());
        // A second one with the same name gets another folder.
        Assert.Equal("bad-uebach-hbf-2", Store().Create("Bad Übach Hbf").Info.Id);
    }

    [Fact]
    public void ThePackLiesAtTheSamePlaceInEveryRoute()
    {
        var signal = new PackObject { Kind = "signal", At = [51, 6.001], Turn = 90, Text = "N1", Tags = new() { ["main"] = "DE-ESO:ks" } };
        var pack = Make(Store(), more: signal);
        foreach (var network in new[] { Network(), Network(51.1, 6.2) })
        {
            var place = PackLayer.ToLocal(network, [51.0002, 6.0001]);
            var grid = TerrainGrid.Create(place.X - 100, place.Z - 100, 5, 41, 41, 0, (_, _) => 50);
            var layered = PackLayer.Apply(network, grid, Scenery.Empty, [pack.Changes]);
            Assert.Equal(52.5, layered.Terrain.Height(place.X, place.Z), 1);
            Assert.Contains(layered.Scenery.Treeless, c => (c.At - place).Length < 0.1 && c.Radius == 30);

            // One signal is removed, one stays and one is new, facing east.
            Assert.Equal([6, PackLayer.SignalId(signal)], layered.Network.Signals!.Select(s => s.Id));
            Assert.Equal((1, 0), (Math.Round(layered.Network.Signals![1].Dx, 6), Math.Round(layered.Network.Signals[1].Dz, 6)));
            Assert.True(PackLayer.SignalId(signal) < 0);
            var back = PackLayer.ToGeo(network, place);
            Assert.Equal(51.0002, back[0], 6);
            Assert.Equal(6.0001, back[1], 6);
        }
    }

    [Fact]
    public void TheCheckFindsWhatIsWrong()
    {
        var store = Store();
        var good = Make(store);
        void Expect(string problem, Pack pack)
        {
            File.WriteAllText(pack.FileOf("changes.json"), pack.Changes.ToJson());
            File.WriteAllText(pack.FileOf("pack.json"), pack.Info.ToJson());
            Assert.Contains(PackChecker.Check(pack.Folder), p => p.Contains(problem));
            store.Save(good);
            Assert.Empty(PackChecker.Check(good.Folder));
        }
        Pack With(PackObject thing) => good with { Changes = good.Changes with { Objects = [thing] } };
        Expect("author", good with { Info = good.Info with { Authors = [] } });
        Expect("licence", good with { Info = good.Info with { License = "CC-BY-NC-4.0" } });
        Expect("no such kind", With(Bench with { Kind = "rocket" }));
        Expect("width has to be between", With(Bench with { Width = 1000 }));
        Expect("no roof", With(Bench with { Roof = 2 }));
        Expect("impossible place", With(Bench with { At = [51] }));
        Expect("impossible place", With(Bench with { Kind = "fence", At = null, Points = [[51, 6]] }));
        Expect("needs a file", With(Bench with { Kind = "model" }));
        Expect("not a file for this", With(Bench with { Kind = "model", File = "../../secret.glb" }));
        Expect("missing", With(Bench with { Kind = "model", File = "models/hut.glb" }));
        Expect("does not contain everything", With(Bench with { At = [51.1, 6] }));
        Expect("larger than 60 km", With(Bench with { At = [51.9, 6.9] }) with { Info = good.Info with { Area = [51, 6, 51.9, 6.9] } });

        File.WriteAllText(good.FileOf("run.sh"), "");
        Assert.Contains(PackChecker.Check(good.Folder), p => p.Contains("does not belong"));
        File.Delete(good.FileOf("run.sh"));
        File.WriteAllText(good.FileOf("changes.json"), "{\"format\":1,\"objects\":[null],\"clear\":[{}]}");
        Assert.NotEmpty(PackChecker.Check(good.Folder));
        File.WriteAllText(good.FileOf("changes.json"), "{\"format\":2}");
        Assert.Contains(PackChecker.Check(good.Folder), p => p.Contains("Unsupported"));
    }

    /// <summary>One triangle as binary glTF.</summary>
    private static byte[] Glb(string more = "")
    {
        var json = $$$"""{"asset":{"version":"2.0"},"meshes":[{"primitives":[{"attributes":{"POSITION":0}}]}],"accessors":[{"count":3,"type":"VEC3","componentType":5126}]{{{more}}}}""";
        json = json.PadRight((json.Length + 3) / 4 * 4);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        foreach (var number in new[] { 0x46546C67, 2, 20 + json.Length, json.Length, 0x4E4F534A }) writer.Write(number);
        writer.Write(Encoding.ASCII.GetBytes(json));
        return stream.ToArray();
    }

    [Fact]
    public void ModelsMustBringEverythingWithThem()
    {
        Assert.Empty(PackFiles.Problems("hut.glb", Glb()));
        Assert.Contains("other files", Assert.Single(PackFiles.Problems("hut.glb", Glb(",\"images\":[{\"uri\":\"file:///etc/passwd\"}]"))));
        Assert.Contains("extension", Assert.Single(PackFiles.Problems("hut.glb", Glb(",\"extensionsRequired\":[\"KHR_draco_mesh_compression\"]"))));
        Assert.NotEmpty(PackFiles.Problems("hut.glb", [1, 2, 3]));
        Assert.NotEmpty(PackFiles.Problems("hut.glb", Glb()[..40]));
        Assert.NotEmpty(PackFiles.Problems("hut.png", Glb()));
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, .. "IHDR"u8, 0, 0, 2, 0, 0, 0, 1, 0, 8, 6, 0, 0, 0];
        Assert.Empty(PackFiles.Problems("poster.png", png));
        png[16] = 1;
        Assert.Contains("pixels", Assert.Single(PackFiles.Problems("poster.png", png)));
    }

    [Fact]
    public void AddedFilesAreCreditedAndDisappearWhenNothingUsesThem()
    {
        var store = Store();
        var source = Path.Combine(_folder, "Kleine Hütte.GLB");
        File.WriteAllBytes(source, Glb());
        var (pack, file) = store.AddFile(Make(store), source, new("Somebody", "my own work", "CC0-1.0"));
        Assert.Equal("models/kleine-huette.glb", file);
        pack = store.Save(pack with { Changes = pack.Changes with { Objects = [new() { Kind = "model", At = [51, 6], File = file }] } });
        Assert.Empty(PackChecker.Check(pack.Folder));
        pack = store.Tidy(store.Save(pack with { Changes = pack.Changes with { Objects = [Bench] } }));
        Assert.Empty(PackChecker.Check(pack.Folder));
        Assert.False(File.Exists(pack.FileOf(file)));
        Assert.Throws<InvalidDataException>(() => store.AddFile(pack, Path.Combine(pack.Folder, "pack.json"), new("", "", "")));
    }

    // ---- Downloading

    /// <summary>Serves the files of a folder, as the release on GitHub does.</summary>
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

    /// <summary>Publishes own packs in the way the repository does.</summary>
    private string Publish(params Pack[] packs)
    {
        var (source, output) = (Path.Combine(_folder, "world"), Path.Combine(_folder, "release"));
        if (Directory.Exists(source)) Directory.Delete(source, recursive: true);
        Directory.CreateDirectory(source);
        foreach (var pack in packs)
            foreach (var file in PackArchive.FilesOf(pack.Folder))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(source, pack.Info.Id, file))!);
                File.Copy(pack.FileOf(file), Path.Combine(source, pack.Info.Id, file));
            }
        PackIndex.Build(source, output);
        return output;
    }

    [Fact]
    public async Task PacksComeForTheRouteAndStayUpToDate()
    {
        var author = Store("author");
        var (here, far) = (Make(author), Make(author, "Far away"));
        far = author.Save(far with { Changes = PackChanges.Empty with { Objects = [Bench with { At = [48, 11] }] } });
        var server = new Release(Publish(here, far));
        var player = Store();
        using var downloader = new PackDownloader(player, new ServiceAddresses(), server);
        async Task<int> Update()
        {
            await downloader.RefreshAsync(default);
            var missing = downloader.Missing(PackStore.LineOf(Network()));
            await downloader.DownloadAsync(missing, new Silent(), default);
            return missing.Count;
        }

        Assert.Equal(1, await Update());
        Assert.Equal(here.Changes.ToJson(), Assert.Single(player.For(Network())).Changes.ToJson());
        Assert.Equal(0, await Update());
        // Without a connection everything goes on with what is there.
        server.Offline = true;
        Assert.False(await downloader.RefreshAsync(default));
        Assert.Single(player.For(Network()));
        server.Offline = false;

        here = author.Save(here with { Changes = here.Changes with { Objects = [Bench, Bench with { Turn = 45 }] } });
        Publish(here, far);
        Assert.Equal(1, await Update());
        Assert.Equal(2, Assert.Single(player.For(Network())).Changes.Objects.Length);

        player.Switch(here.Info.Id, on: false);
        Assert.Empty(player.For(Network()));
        player.Switch(here.Info.Id, on: true);
        // The player's own version takes its place, and what is taken off the list goes away.
        Assert.True(Assert.Single(player.Own().Append(player.Copy(here.Info.Id)).DistinctBy(p => p.Info.Id)).Own);
        Assert.True(player.IsPublished(here.Info.Id));
        Assert.True(Assert.Single(player.For(Network())).Own);
        Publish(far);
        await Update();
        Assert.Empty(player.Installed());
        Assert.Single(player.Own());
    }

    [Fact]
    public void LongStraightLinesAreNotOverlooked()
    {
        var entry = new PackEntry("a", "", "", [], "", 1, [51, 6, 51.001, 6.001], "a-.zip", 0, "");
        Assert.True(entry.Touches([new(51, 5.8), new(51, 6.2)]));
        Assert.False(entry.Touches([new(51.1, 5.8), new(51.1, 6.2)]));
    }

    [Fact]
    public void ArchivesThatAreNotWhatWasPromisedAreRefused()
    {
        var pack = Make(Store());
        var (zip, target) = (Path.Combine(_folder, "a.zip"), Path.Combine(_folder, "target"));
        PackArchive.Create(pack.Folder, zip);
        PackArchive.Extract(zip, target, PackArchive.Hash(pack.Folder));
        Directory.Delete(target, recursive: true);
        Assert.Throws<InvalidDataException>(() => PackArchive.Extract(zip, target, new string('0', 64)));
        Directory.Delete(target, recursive: true);

        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update)) archive.CreateEntry("../../outside.json");
        Assert.Throws<InvalidDataException>(() => PackArchive.Extract(zip, target, ""));
        Assert.False(File.Exists(Path.Combine(_folder, "..", "outside.json")));
        Assert.Empty(PackIndex.FromJson("""{"format":1,"packs":[{"id":"../x","name":"","file":"../x-.zip","hash":"","area":[0,0,1,1]},null]}""").Packs);
    }

    // ---- Uploading

    /// <summary>Just enough of the interface of GitHub: repositories with one commit each.</summary>
    private sealed class FakeGitHub(string user) : HttpMessageHandler
    {
        public Dictionary<string, string> Main { get; } = []; // path -> sha
        public Dictionary<string, JsonArray> Trees { get; } = [];
        public List<(string Method, string Path)> Calls { get; } = [];
        public Dictionary<string, string> Branches { get; } = [];
        public JsonObject? PullRequest { get; private set; }
        private int _untilForkIsReady = 2;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Assert.Equal("api.github.com", request.RequestUri!.Host);
            Assert.Equal("Bearer secret", request.Headers.Authorization!.ToString());
            var path = request.RequestUri.PathAndQuery[1..];
            Calls.Add((request.Method.Method, path));
            var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancel))!.AsObject();
            var answer = Answer(request.Method.Method, path, body);
            return answer is null ? new(HttpStatusCode.NotFound) { Content = new StringContent("{\"message\":\"Not Found\"}") }
                : new(HttpStatusCode.OK) { Content = new StringContent(answer.ToJsonString()) };
        }

        private JsonNode? Answer(string method, string path, JsonObject? body)
        {
            var parts = path.Split('?')[0].Split('/');
            if (path == "user") return new JsonObject { ["login"] = user };
            var (repository, rest) = ($"{parts[1]}/{parts[2]}", string.Join('/', parts[3..]));
            switch (method, rest)
            {
                case ("GET", ""): return new JsonObject { ["default_branch"] = "main", ["permissions"] = new JsonObject { ["push"] = parts[1] == user } };
                case ("POST", "forks"): return new JsonObject { ["full_name"] = $"{user}/{parts[2]}" };
                case ("GET", "git/ref/heads/main"):
                    return parts[1] != "owner" && _untilForkIsReady-- > 0 ? null : new JsonObject { ["object"] = new JsonObject { ["sha"] = "c0" } };
                case ("GET", "git/commits/c0"): return new JsonObject { ["tree"] = new JsonObject { ["sha"] = "t0" } };
                case ("GET", "git/trees/t0"):
                    return new JsonObject { ["tree"] = new JsonArray([.. Main.Select(f => new JsonObject { ["path"] = f.Key, ["type"] = "blob", ["sha"] = f.Value })]) };
                case ("POST", "git/blobs"): return new JsonObject { ["sha"] = GitHubUploader.BlobSha(Convert.FromBase64String((string)body!["content"]!)) };
                case ("POST", "git/trees"):
                    Trees[repository] = (JsonArray)body!["tree"]!.DeepClone();
                    return new JsonObject { ["sha"] = "t1" };
                case ("POST", "git/commits"): return new JsonObject { ["sha"] = "c1" };
                case ("POST", "git/refs"):
                    Branches[repository] = (string)body!["ref"]!;
                    return new JsonObject();
                case ("GET", "pulls"): return new JsonArray();
                case ("POST", "pulls"):
                    PullRequest = (JsonObject)body!.DeepClone();
                    return new JsonObject { ["html_url"] = "https://github.com/owner/world/pull/1" };
                default: return null;
            }
        }
    }

    private static Task<string> Upload(Pack pack, FakeGitHub server, bool update = false) =>
        new GitHubUploader("secret", "owner/world", server, (_, _) => Task.CompletedTask).UploadAsync(pack, update, new Silent(), default);

    [Fact]
    public async Task ThePlayerSendsAPackFromACopyInTheirOwnAccount()
    {
        var server = new FakeGitHub("player") { Main = { ["README.md"] = "x" } };
        Assert.Equal("https://github.com/owner/world/pull/1", await Upload(Make(Store()), server));
        Assert.Equal("player:pack/bad-uebach-hbf", (string)server.PullRequest!["head"]!);
        Assert.Equal("Add Bad Übach Hbf", (string)server.PullRequest["title"]!);
        Assert.Contains("Bench: 1", (string)server.PullRequest["body"]!);
        Assert.Equal("refs/heads/pack/bad-uebach-hbf", server.Branches["player/world"]);
        Assert.Equal(["packs/bad-uebach-hbf/changes.json", "packs/bad-uebach-hbf/pack.json"], server.Trees["player/world"].Select(e => (string)e!["path"]!));
        // Nothing is written to the repository of somebody else but the request itself.
        Assert.All(server.Calls.Where(c => c.Method != "GET" && c.Path.StartsWith("repos/owner")), c => Assert.Contains(c.Path, new[] { "repos/owner/world/forks", "repos/owner/world/pulls" }));
    }

    [Fact]
    public async Task AnUpdateSendsOnlyWhatChanged()
    {
        var pack = Make(Store());
        var server = new FakeGitHub("owner")
        {
            Main =
            {
                ["packs/bad-uebach-hbf/pack.json"] = GitHubUploader.BlobSha(File.ReadAllBytes(pack.FileOf("pack.json"))),
                ["packs/bad-uebach-hbf/changes.json"] = "old",
                ["packs/bad-uebach-hbf/models/old.glb"] = "old",
                ["packs/other/pack.json"] = "x",
            },
        };
        Assert.Contains("already a pack", (await Assert.ThrowsAsync<GitHubException>(() => Upload(pack, server))).Message);
        await Upload(pack, server, update: true);
        var tree = server.Trees["owner/world"];
        Assert.Equal(["packs/bad-uebach-hbf/changes.json", "packs/bad-uebach-hbf/models/old.glb"], tree.Select(e => (string)e!["path"]!));
        Assert.Null(tree[1]!["sha"]);
        Assert.DoesNotContain(server.Calls, c => c.Path.EndsWith("forks"));
    }

    [Fact]
    public async Task WhatDoesNotPassTheCheckIsNotSent()
    {
        var store = Store();
        var pack = Make(store);
        pack = store.Save(pack with { Info = pack.Info with { Authors = [] } });
        var server = new FakeGitHub("player");
        await Assert.ThrowsAsync<GitHubException>(() => Upload(pack, server));
        Assert.Empty(server.Calls);
    }

    private sealed class Answers(params string[] answers) : HttpMessageHandler
    {
        private int _next;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage { Content = new StringContent(answers[_next++]) });
    }

    [Fact]
    public async Task SigningInWaitsAsGitHubAsks()
    {
        var pauses = new List<double>();
        var login = new GitHubLogin("client", new Answers(
            """{"device_code":"d","user_code":"AB-CD","verification_uri":"https://github.com/login/device","expires_in":900,"interval":5}""",
            """{"error":"authorization_pending"}""", """{"error":"slow_down"}""", """{"access_token":"token"}"""),
            (pause, _) => { pauses.Add(pause.TotalSeconds); return Task.CompletedTask; });
        var code = await login.AskAsync(default);
        Assert.Equal("AB-CD", code.UserCode);
        Assert.Equal("token", await login.WaitAsync(code, default));
        Assert.Equal([5, 5, 10], pauses);
        var refused = new GitHubLogin("client", new Answers("""{"error":"access_denied"}"""), (_, _) => Task.CompletedTask);
        await Assert.ThrowsAsync<GitHubException>(() => refused.WaitAsync(code, default));
    }
}
