using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Weltgleis.Geo.Packs;

/// <summary>Something went wrong with GitHub that the player should know.</summary>
public sealed class GitHubException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>What the player has to type in on a page of GitHub to allow the game to send packs.</summary>
public sealed record DeviceCode(string UserCode, string Page, string Secret, TimeSpan Interval, TimeSpan Lifetime);

/// <summary>
/// Signs in to GitHub without ever seeing a password: with the player's GitHub command line tool if there is one, or
/// with a code that is typed in on github.com. The token is never written to the disk.
/// </summary>
public sealed class GitHubLogin(string clientId, HttpMessageHandler? handler = null, Func<TimeSpan, CancellationToken, Task>? wait = null)
{
    private readonly HttpClient _http = GitHubUploader.Client(handler);
    private readonly Func<TimeSpan, CancellationToken, Task> _wait = wait ?? Task.Delay;

    /// <summary>Whether the game is registered with GitHub, which the code needs.</summary>
    public bool CanAsk => clientId.Length > 0;

    /// <summary>The token of the command line tool "gh", or null if it is missing or not signed in.</summary>
    public static async Task<string?> FromToolAsync(CancellationToken cancel)
    {
        try
        {
            var start = new ProcessStartInfo("gh") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in new[] { "auth", "token", "--hostname", "github.com" }) start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            if (process is null) return null;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            var output = await process.StandardOutput.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            return process.ExitCode == 0 && output.Trim() is { Length: > 0 } token ? token : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or PlatformNotSupportedException
            or OperationCanceledException && !cancel.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Asks for a code. https://docs.github.com/en/apps/oauth-apps/building-oauth-apps/authorizing-oauth-apps#device-flow</summary>
    public async Task<DeviceCode> AskAsync(CancellationToken cancel)
    {
        var answer = await PostAsync("https://github.com/login/device/code", new() { ["client_id"] = clientId, ["scope"] = "public_repo" }, cancel);
        if (answer["device_code"]?.GetValue<string>() is not { } secret) throw Refused(answer);
        return new(answer["user_code"]!.GetValue<string>(), answer["verification_uri"]!.GetValue<string>(), secret,
            TimeSpan.FromSeconds(answer["interval"]?.GetValue<int>() ?? 5), TimeSpan.FromSeconds(answer["expires_in"]?.GetValue<int>() ?? 900));
    }

    /// <summary>Waits until the player has typed in the code, and returns the token.</summary>
    public async Task<string> WaitAsync(DeviceCode code, CancellationToken cancel)
    {
        var (pause, waited) = (code.Interval, TimeSpan.Zero);
        while (waited < code.Lifetime)
        {
            await _wait(pause, cancel);
            waited += pause;
            var answer = await PostAsync("https://github.com/login/oauth/access_token", new()
            {
                ["client_id"] = clientId,
                ["device_code"] = code.Secret,
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
            }, cancel);
            if (answer["access_token"]?.GetValue<string>() is { } token) return token;
            switch (answer["error"]?.GetValue<string>())
            {
                case "authorization_pending": break;
                case "slow_down": pause += TimeSpan.FromSeconds(5); break;
                case "expired_token": throw new GitHubException("The code has expired. Please try again.");
                case "access_denied": throw new GitHubException("Signing in was cancelled on GitHub.");
                default: throw Refused(answer);
            }
        }
        throw new GitHubException("The code has expired. Please try again.");
    }

    private static GitHubException Refused(JsonNode answer) =>
        new($"GitHub does not let the game sign in: {answer["error_description"]?.GetValue<string>() ?? answer["error"]?.GetValue<string>() ?? "no reason given"}");

    private async Task<JsonNode> PostAsync(string address, Dictionary<string, string> form, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = new FormUrlEncodedContent(form) };
        try
        {
            using var response = await _http.SendAsync(request, cancel);
            return JsonNode.Parse(await response.Content.ReadAsStringAsync(cancel)) ?? throw new JsonException();
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            throw new GitHubException("No connection to GitHub.");
        }
    }
}

/// <summary>
/// Sends a pack to the repository for everybody as a pull request. Those who may not write there get a copy of the
/// repository in their own account, as usual on GitHub.
/// </summary>
public sealed class GitHubUploader(string token, string repository, HttpMessageHandler? handler = null, Func<TimeSpan, CancellationToken, Task>? wait = null)
{
    private const int ForkAttempts = 30;
    private readonly HttpClient _http = Client(handler);
    private readonly Func<TimeSpan, CancellationToken, Task> _wait = wait ?? Task.Delay;

    internal static HttpClient Client(HttpMessageHandler? handler)
    {
        var http = handler is null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromMinutes(5);
        http.DefaultRequestHeaders.UserAgent.ParseAdd(Downloader.UserAgent);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return http;
    }

    /// <param name="update">Whether it may take the place of a published pack with the same id.</param>
    /// <returns>The address of the pull request.</returns>
    public async Task<string> UploadAsync(Pack pack, bool update, IProgress<BuildProgress> progress, CancellationToken cancel)
    {
        void Report(string stage, double fraction) => progress.Report(new(stage, fraction, 0));
        var id = pack.Info.Id;
        if (PackChecker.Check(pack.Folder) is { Count: > 0 } problems) throw new GitHubException(string.Join("\n", problems));

        Report("Asking GitHub", 0.05);
        var user = Text(await SendAsync(HttpMethod.Get, "user", null, cancel), "login");
        var original = await SendAsync(HttpMethod.Get, $"repos/{repository}", null, cancel);
        var main = Text(original, "default_branch");
        var mayWrite = original["permissions"]?["push"]?.GetValue<bool>() == true;

        var target = repository;
        if (!mayWrite)
        {
            Report("Making your copy of the repository", 0.1);
            target = Text(await SendAsync(HttpMethod.Post, $"repos/{repository}/forks", new JsonObject { ["default_branch_only"] = true }, cancel), "full_name");
            for (var i = 0; await TrySendAsync(HttpMethod.Get, $"repos/{target}/git/ref/heads/{main}", null, cancel) is null; i++)
            {
                if (i == ForkAttempts) throw new GitHubException("GitHub takes long to make your copy of the repository. Please try again in a few minutes.");
                await _wait(TimeSpan.FromSeconds(2), cancel);
            }
            // An older copy has to know the newest state. If that fails, the pull request still shows only this pack.
            await TrySendAsync(HttpMethod.Post, $"repos/{target}/merge-upstream", new JsonObject { ["branch"] = main }, cancel);
        }

        Report("Comparing with what is there", 0.2);
        var parent = Text((await SendAsync(HttpMethod.Get, $"repos/{repository}/git/ref/heads/{main}", null, cancel))["object"]!, "sha");
        var tree = Text((await SendAsync(HttpMethod.Get, $"repos/{repository}/git/commits/{parent}", null, cancel))["tree"]!, "sha");
        var folder = $"packs/{id}/";
        var all = await SendAsync(HttpMethod.Get, $"repos/{repository}/git/trees/{tree}?recursive=1", null, cancel);
        var there = all["tree"]!.AsArray().Where(e => Text(e!, "type") == "blob" && Text(e!, "path").StartsWith(folder, StringComparison.Ordinal))
            .ToDictionary(e => Text(e!, "path"), e => Text(e!, "sha"));
        if (there.Count > 0 && !update)
            throw new GitHubException($"There is already a pack called {id}. Work on that one (under Scenery), or start yours again with another name.");

        var changes = new JsonArray();
        var files = PackArchive.FilesOf(pack.Folder);
        for (var i = 0; i < files.Count; i++)
        {
            Report($"Sending file {i + 1} of {files.Count}", 0.25 + 0.6 * i / files.Count);
            var content = await File.ReadAllBytesAsync(pack.FileOf(files[i]), cancel);
            if (there.Remove(folder + files[i], out var known) && known == BlobSha(content)) continue;
            var blob = await SendAsync(HttpMethod.Post, $"repos/{target}/git/blobs", new JsonObject { ["content"] = Convert.ToBase64String(content), ["encoding"] = "base64" }, cancel);
            changes.Add(Entry(folder + files[i], Text(blob, "sha")));
        }
        // What is left is not in the pack any more. A README from others stays.
        foreach (var gone in there.Keys.Where(p => !p.EndsWith("/README.md", StringComparison.Ordinal))) changes.Add(Entry(gone, null));
        if (changes.Count == 0) throw new GitHubException("Everything in this pack is published already.");

        Report("Opening the pull request", 0.9);
        var title = $"{(update && all["tree"]!.AsArray().Any(e => Text(e!, "path").StartsWith(folder, StringComparison.Ordinal)) ? "Update" : "Add")} {pack.Info.Name.Trim()}";
        var newTree = Text(await SendAsync(HttpMethod.Post, $"repos/{target}/git/trees", new JsonObject { ["base_tree"] = tree, ["tree"] = changes }, cancel), "sha");
        var commit = Text(await SendAsync(HttpMethod.Post, $"repos/{target}/git/commits",
            new JsonObject { ["message"] = title, ["tree"] = newTree, ["parents"] = new JsonArray(parent) }, cancel), "sha");
        var branch = $"pack/{id}";
        if (await TrySendAsync(HttpMethod.Get, $"repos/{target}/git/ref/heads/{branch}", null, cancel) is null)
            await SendAsync(HttpMethod.Post, $"repos/{target}/git/refs", new JsonObject { ["ref"] = $"refs/heads/{branch}", ["sha"] = commit }, cancel);
        else
            await SendAsync(HttpMethod.Patch, $"repos/{target}/git/refs/heads/{branch}", new JsonObject { ["sha"] = commit, ["force"] = true }, cancel);

        var head = $"{(mayWrite ? repository.Split('/')[0] : user)}:{branch}";
        if ((await SendAsync(HttpMethod.Get, $"repos/{repository}/pulls?state=open&head={Uri.EscapeDataString(head)}", null, cancel)).AsArray() is [{ } open, ..])
            return Text(open, "html_url");
        var request = await SendAsync(HttpMethod.Post, $"repos/{repository}/pulls",
            new JsonObject { ["title"] = title, ["head"] = head, ["base"] = main, ["body"] = Describe(pack), ["maintainer_can_modify"] = !mayWrite }, cancel);
        return Text(request, "html_url");

        static JsonNode Entry(string path, string? sha) => new JsonObject { ["path"] = path, ["mode"] = "100644", ["type"] = "blob", ["sha"] = sha };
    }

    private static string Describe(Pack pack)
    {
        var (info, changes) = (pack.Info, pack.Changes);
        var text = new StringBuilder();
        if (info.Description.Trim().Length > 0) text.Append(info.Description.Trim()).Append("\n\n");
        foreach (var kind in changes.Objects.GroupBy(o => o.Kind).OrderByDescending(g => g.Count()))
            text.Append($"- {ObjectCatalog.Find(kind.Key)?.Name ?? kind.Key}: {kind.Count()}\n");
        foreach (var (name, count) in new[] { ("Strokes on the ground", changes.Ground.Length), ("Cleared places", changes.Clear.Length), ("Corrected signals", changes.Signals.Count) })
            if (count > 0) text.Append($"- {name}: {count}\n");
        var middle = new GeoPoint((info.Area[0] + info.Area[2]) / 2, (info.Area[1] + info.Area[3]) / 2);
        text.Append(FormattableString.Invariant($"\nWhere: https://www.openstreetmap.org/#map=17/{middle.Latitude:0.00000}/{middle.Longitude:0.00000}\n"));
        text.Append($"Made by {string.Join(", ", info.Authors)}, {info.License}. Sent from the editor in the game.\n");
        return text.ToString();
    }

    /// <summary>The number that Git gives a file with this content.</summary>
    public static string BlobSha(byte[] content) =>
        Convert.ToHexStringLower(SHA1.HashData([.. Encoding.ASCII.GetBytes($"blob {content.Length}\0"), .. content]));

    private static string Text(JsonNode node, string key) =>
        node[key]?.GetValue<string>() ?? throw new GitHubException($"GitHub gave an answer without \"{key}\".");

    /// <summary>Null instead of an error if something does not exist or cannot be done.</summary>
    private async Task<JsonNode?> TrySendAsync(HttpMethod method, string path, JsonNode? body, CancellationToken cancel)
    {
        try
        {
            return await SendAsync(method, path, body, cancel);
        }
        catch (GitHubException e) when (e.Status is HttpStatusCode.NotFound or HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity)
        {
            return null;
        }
    }

    private async Task<JsonNode> SendAsync(HttpMethod method, string path, JsonNode? body, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(method, "https://api.github.com/" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Clear();
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        if (body is not null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        try
        {
            using var response = await _http.SendAsync(request, cancel);
            var text = await response.Content.ReadAsStringAsync(cancel);
            if (response.IsSuccessStatusCode) return JsonNode.Parse(text) ?? throw new JsonException();
            string? message = null;
            try
            {
                message = JsonNode.Parse(text)?["message"]?.GetValue<string>();
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException)
            {
                // Not every error comes as JSON.
            }
            throw new GitHubException(response.StatusCode == HttpStatusCode.Unauthorized
                ? "GitHub does not accept the sign-in any more. Please sign in again."
                : $"GitHub answered {(int)response.StatusCode}{(message is null ? "" : $": {message}")}", response.StatusCode);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || e is OperationCanceledException && !cancel.IsCancellationRequested)
        {
            throw new GitHubException("No connection to GitHub.");
        }
    }
}
