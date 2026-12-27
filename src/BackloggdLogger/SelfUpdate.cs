using BackloggdLogger.Core;

namespace BackloggdLogger;

// Replaces the running exe with the latest release's. A running exe can be renamed but not overwritten,
// so it steps aside as .old and the next start removes it.
static class SelfUpdate
{
    static string Exe => Environment.ProcessPath ?? throw new InvalidOperationException("no exe path");

    static string Fresh => Exe + ".new";

    static string Old => Exe + ".old";

    // Saves the latest release's exe next to this one, only when its bytes match the SHA-256 GitHub lists for it.
    // progress gets each new whole percent.
    public static async Task DownloadAsync(IProgress<int> progress)
    {
        var (_, _, exe) = await UpdateCheck.LatestReleaseAsync();
        if (exe is not { } asset) throw new InvalidOperationException("the release has no exe with a SHA-256");
        // The client's own timeout ends with the headers, so the limit on the whole download is a token.
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        using var http = UpdateCheck.Client(Timeout.InfiniteTimeSpan);
        using var response = await http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, limit.Token);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(limit.Token);
        var data = await ReadAsync(body, response.Content.Headers.ContentLength, progress, limit.Token);
        if (!Releases.HashMatches(data, asset.Sha256)) throw new InvalidDataException("the download does not match its SHA-256");
        await File.WriteAllBytesAsync(Fresh, data);
    }

    internal static async Task<byte[]> ReadAsync(Stream body, long? length, IProgress<int> progress, CancellationToken stop)
    {
        using var data = new MemoryStream();
        var buffer = new byte[81920];
        var percent = 0;
        for (int n; (n = await body.ReadAsync(buffer, stop)) > 0;)
        {
            data.Write(buffer, 0, n);
            if (length is not > 0) continue;
            var now = (int)Math.Min(100, data.Length * 100 / length.Value);
            if (now == percent) continue;
            percent = now;
            progress.Report(now);
        }
        return data.ToArray();
    }

    public static void Discard()
    {
        try { File.Delete(Fresh); }
        catch (Exception ex) { Log.Write("update", "remove download: " + ex.Message); }
    }

    // Puts the downloaded exe in place; on failure the old one goes back.
    public static void Swap()
    {
        File.Delete(Old);
        File.Move(Exe, Old);
        try { File.Move(Fresh, Exe); }
        catch
        {
            File.Move(Old, Exe);
            throw;
        }
    }

    public static void CleanUp()
    {
        try
        {
            File.Delete(Old);
            File.Delete(Fresh);
        }
        catch (Exception ex) { Log.Write("update", "clean up: " + ex.Message); }
    }
}
