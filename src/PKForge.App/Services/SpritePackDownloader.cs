using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>
/// The pictures that don't come with the app, for playing offline: the item icons, fetched one by
/// one into the cache <see cref="ItemArt"/> reads, and the add-ons, one archive each (built by
/// tools/SpritePack, published as a release asset, checked against its SHA-256).
/// </summary>
public sealed class SpritePackDownloader(ISpriteService sprites, IGameDataService data)
{
    /// <summary>
    /// One downloadable archive: its release asset, exact size and SHA-256 (printed by
    /// tools/SpritePack). A new archive gets a new release tag, so an app build always
    /// verifies exactly the bytes it expects, and an archive never changes once published.
    /// </summary>
    private sealed record Archive(string Name, string Url, long Bytes, string Sha256)
    {
        /// <summary>Written once this archive is unpacked.</summary>
        public string DoneMarker(string root) => Path.Combine(root, "spritepack", Sha256[..16] + ".done");
    }

    /// <summary>The item icons' name on the packs screen.</summary>
    public const string ItemIcons = "Item icons";
    /// <summary>The name of what an older version's 600 MB pack left on this device.</summary>
    public const string OldSprites = "Old sprites";

    /// <summary>The pack of one game's sprites, as the packs screen names it: the game's own name.</summary>
    internal static VersionSprites.Game? GamePack(string name) =>
        VersionSprites.Games.FirstOrDefault(game => game.Name == name);

    /// <summary>The folder every game's pack keeps its files in, under the app's own data.</summary>
    private static string VersionsFolder(string root) => Path.Combine(root, "versions");

    private static string GameMarker(string root, string key) => Path.Combine(VersionsFolder(root), $"pack-{key}.done");

    // What one game's whole pack adds up to (front, shiny and female files), sampled from the
    // repository: the pixel generations are small, the 3D ones' pictures are animated and heavy.
    private static readonly Dictionary<string, long> GamePackSizes = new(StringComparer.Ordinal)
    {
        ["rb"] = 102_472, ["yellow"] = 97_546, ["gold"] = 258_781, ["silver"] = 264_303, ["crystal"] = 263_926,
        ["rs"] = 631_736, ["emerald"] = 633_360, ["frlg"] = 626_284, ["dp"] = 1_127_312, ["pt"] = 845_185,
        ["hgss"] = 1_083_056, ["bw"] = 2_081_384, ["xy"] = 4_795_140, ["oras"] = 4_707_865,
        ["usum"] = 392_236_680, ["lgpe"] = 503_848_554, ["swsh"] = 1_427_334_747, ["bdsp"] = 1_258_776_137,
        ["pla"] = 788_224_538, ["sv"] = 2_120_712_649, ["za"] = 2_108_624_896, ["champions"] = 1_231_322_006,
    };

    private const long ItemBytes = 1 << 20;

    // The pack of versions up to 3.2: battle animations and HOME pictures no screen shows anymore.
    private static readonly string[] OldFolders = ["home", "showdown"];
    private static string OldMarker(string root) => Path.Combine(root, "spritepack", "611f384b2475f249.done");
    private static string ItemMarker(string root) => Path.Combine(root, "spritepack", "items.done");

    // Archive only, no per-file source. Missing add-ons change nothing: their art is optional.
    private static readonly Archive[] AddOns =
    [
        // BDSP-style box icons, normal and shiny (Team Luminescent's bdsp-shiny-icons, MIT),
        // drawn in Brilliant Diamond / Shining Pearl and Luminescent Platinum boxes.
        new("BDSP icons", "https://github.com/sofianeelhor/PKForge/releases/download/bdsp-icons-1/pkforge-bdsp-icons.zip",
            44_217_786, "cdbc291dae933b57f7c28018410b5162aed67342a9847843a8586fa741823baf"),
    ];

    private const int Parallelism = 16;

    private static readonly HttpClient ArchiveHttp = new() { Timeout = Timeout.InfiniteTimeSpan };

    // Many item names have no icon upstream. Once every name has been asked for, the ones
    // without are known absent: counting them again would send ~800 requests that can only fail.
    private List<string> WantedItems(string root) => File.Exists(ItemMarker(root)) || File.Exists(OldMarker(root))
        ? []
        : [.. data.ItemNames.Where(n => SpritePack.ItemSlug(n).Length > 0).Distinct().Where(n => !ItemArt.IsCachedOrKnownMissing(n))];

    /// <summary>One pack as the sprite pack screen shows it: what it brings, its size, whether it is here.</summary>
    public sealed record PackStatus(string Name, string About, long Bytes, bool Installed);

    /// <summary>The item icons, each add-on, every game's sprites, then what an older version left. Reads the disk: call off the UI thread.</summary>
    public IReadOnlyList<PackStatus> Packs()
    {
        var root = FileSystem.AppDataDirectory;
        var list = new List<PackStatus>
        {
            new(ItemIcons, "Every item's picture, to have them offline.", ItemBytes, WantedItems(root).Count == 0),
        };
        foreach (var addOn in AddOns)
            list.Add(new(addOn.Name, "Box icons for Brilliant Diamond and Shining Pearl.", addOn.Bytes, File.Exists(addOn.DoneMarker(root))));
        foreach (var game in VersionSprites.Games)
            list.Add(new(game.Name,
                $"Every Pokémon as {game.Name} drew it, kept on this device for the Bank's sprite picks.",
                GamePackSizes.GetValueOrDefault(game.Key, 0), File.Exists(GameMarker(root, game.Key))));
        if (OldFolders.Sum(folder => SizeOf(root, folder)) is > 0 and var old)
            list.Add(new(OldSprites, "PKForge doesn't use these anymore.", old, true));
        return list;
    }

    private static long SizeOf(string root, string folder)
    {
        var path = new DirectoryInfo(Path.Combine(root, folder));
        return path.Exists ? path.EnumerateFiles().Sum(file => file.Length) : 0;
    }

    /// <summary>Downloads one pack: the item icons, a game's sprites, or an add-on.</summary>
    public async Task RunPackAsync(string name, Action<string, double> onProgress, CancellationToken cancellationToken)
    {
        if (name == ItemIcons)
        {
            await FetchItemsAsync(onProgress, cancellationToken).ConfigureAwait(false);
            return;
        }
        if (GamePack(name) is { } game)
        {
            await FetchGamePackAsync(game, onProgress, cancellationToken).ConfigureAwait(false);
            return;
        }
        var root = FileSystem.AppDataDirectory;
        if (AddOns.FirstOrDefault(a => a.Name == name) is not { } addOn || File.Exists(addOn.DoneMarker(root))) return;
        await AddOnGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!await TryArchiveAsync(root, addOn, onProgress, cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException("Not downloaded. Check the connection and the free space.");
            await File.WriteAllTextAsync(addOn.DoneMarker(root), addOn.Url, cancellationToken).ConfigureAwait(false);
            sprites.ForgetAddOnLookups();
        }
        finally { AddOnGate.Release(); }
    }

    /// <summary>
    /// Fetches every file a game's pack holds into the cache the Bank's tiles read, one file at a
    /// time and resumable: whatever arrived stays, a stopped run skips it next time, and half a
    /// file is asked on from where it broke (a Range), never twice. A picture the connection keeps
    /// dropping is tried again on its own, and one that still doesn't come is left for the next
    /// run while the rest of the pack keeps coming. A file the repository does not hold is marked
    /// on the device, as a viewed tile would.
    /// </summary>
    private async Task FetchGamePackAsync(VersionSprites.Game game, Action<string, double> onProgress, CancellationToken cancellationToken)
    {
        var root = FileSystem.AppDataDirectory;
        var folder = VersionsFolder(root);
        var marker = GameMarker(root, game.Key);
        if (File.Exists(marker)) return;

        var files = VersionSprites.Files(game).ToList();
        // What an interrupted run already brought counts toward the room: going on needs the rest,
        // not the whole pack again.
        long kept = 0;
        foreach (var file in files)
            if (File.Exists(Path.Combine(folder, file.CacheName)))
                kept += new FileInfo(Path.Combine(folder, file.CacheName)).Length;
        var wanted = GamePackSizes.GetValueOrDefault(game.Key, files.Count * 2048L);
        var needed = Math.Max(0, wanted - kept) + (64L << 20);
        if (new DriveInfo(root).AvailableFreeSpace < needed)
            throw new InvalidOperationException($"Not enough free space: about {needed >> 20} MB is wanted for the rest.");
        Directory.CreateDirectory(folder);

        var done = 0;
        var fetched = 0;
        var failed = 0;
        // Each picture may be a big one on a slow line: no single wait ends it, a drop only breaks
        // it, and the next try takes it on from there.
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        await Parallel.ForEachAsync(files, new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = cancellationToken }, async (file, cancel) =>
        {
            var diskPath = Path.Combine(folder, file.CacheName);
            if (!File.Exists(diskPath))
            {
                if (await FetchAsync(http, VersionSprites.Base + file.Path, diskPath, cancel).ConfigureAwait(false))
                    Interlocked.Increment(ref fetched);
                else
                    Interlocked.Increment(ref failed);
            }
            // A picture that just arrived beats a "none" an older viewing left behind.
            TryDelete(diskPath + ".none");
            var current = Interlocked.Increment(ref done);
            if (current % 10 == 0 || current == files.Count)
                onProgress($"{game.Name} · {current} / {files.Count}", (double)current / files.Count);
        }).ConfigureAwait(false);

        // What didn't come doesn't undo what did: the pack stays open, and running it again goes on.
        if (failed > 0)
            throw new InvalidOperationException($"{failed} of {files.Count} pictures didn't arrive. What came is kept \u2014 run it again to go on from here.");
        await File.WriteAllTextAsync(marker, "", cancellationToken).ConfigureAwait(false);
        sprites.ForgetVersionLookups();
        AppLog.Info("sprites", $"Game pack {game.Key}: {fetched} fetched, {done - fetched} already on the device");
    }

    /// <summary>One picture, tried again a few times when the connection drops it; false when it never came.</summary>
    private static async Task<bool> FetchAsync(HttpClient http, string url, string diskPath, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await DownloadOneAsync(http, url, diskPath, cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is HttpRequestException or IOException or TaskCanceledException)
            {
                if (attempt >= 3) return false;
                try { await Task.Delay(TimeSpan.FromSeconds(2 * attempt), cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
            }
        }
    }

    /// <summary>
    /// Streams one sprite to a temporary file and renames it into place. What an interrupted run
    /// left of it is held and asked on from (a Range), so nothing comes twice; a server that
    /// answers the whole file anyway starts it over. A 404 leaves the marker a viewed tile would write.
    /// </summary>
    private static async Task DownloadOneAsync(HttpClient http, string url, string diskPath, CancellationToken cancellationToken)
    {
        var temporary = diskPath + ".part";
        var held = File.Exists(temporary) ? new FileInfo(temporary).Length : 0;
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (held > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(held, null);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            // Nothing upstream by that name: what was held of it is dropped, and the tile is told once.
            TryDelete(temporary);
            try { Directory.CreateDirectory(Path.GetDirectoryName(diskPath)!); File.WriteAllBytes(diskPath + ".none", []); } catch (IOException) { }
            return;
        }
        if (held > 0 && response.StatusCode == System.Net.HttpStatusCode.OK) held = 0;
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var target = new FileStream(temporary, held > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        File.Move(temporary, diskPath, overwrite: true);
    }

    /// <summary>
    /// Removes a pack's files from this device, to free the space. Item icons come back one by
    /// one when a screen shows them (online); a game's sprites load online again; an add-on's
    /// art stops being drawn until it is downloaded again.
    /// </summary>
    public void DeletePack(string name)
    {
        var root = FileSystem.AppDataDirectory;
        if (GamePack(name) is { } game)
        {
            var folder = VersionsFolder(root);
            try
            {
                if (Directory.Exists(folder))
                    foreach (var file in Directory.EnumerateFiles(folder))
                        if (Path.GetFileName(file).StartsWith(game.Key + "-", StringComparison.Ordinal)
                            || Path.GetFileName(file).StartsWith($"pack-{game.Key}.", StringComparison.Ordinal))
                            TryDelete(file);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn("sprites", $"Deleting the {game.Name} pack: {error.Message}");
            }
            sprites.ForgetVersionLookups();
            AppLog.Info("sprites", $"Player deleted the {game.Name} pack");
            return;
        }
        string[] folders;
        if (name == ItemIcons)
        {
            folders = ["items"];
            TryDelete(ItemMarker(root));
            // With the old pack's mark gone, the icons it brought count as missing again.
            TryDelete(OldMarker(root));
        }
        else if (name == OldSprites) folders = OldFolders;
        else if (AddOns.FirstOrDefault(a => a.Name == name) is { } addOn)
        {
            folders = [BdspIcons.Folder];
            TryDelete(addOn.DoneMarker(root));
        }
        else return;
        foreach (var folder in folders)
        {
            var path = Path.Combine(root, folder);
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn("sprites", $"Deleting {folder}: {error.Message}");
            }
        }
        sprites.ForgetAddOnLookups();
        AppLog.Info("sprites", $"Player deleted the {name} pack");
    }

    /// <summary>Every item icon still missing, a bounded number at a time. Whatever arrived stays when it stops.</summary>
    private async Task FetchItemsAsync(Action<string, double> onProgress, CancellationToken cancellationToken)
    {
        var root = FileSystem.AppDataDirectory;
        var names = WantedItems(root);
        var done = 0;
        ItemArt.RetryNow();
        await Parallel.ForEachAsync(names, new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = cancellationToken }, async (name, _) =>
        {
            await ItemArt.GetAsync(name).ConfigureAwait(false);
            var current = Interlocked.Increment(ref done);
            if (current % 20 == 0 || current == names.Count) onProgress($"{current} / {names.Count}", (double)current / names.Count);
        }).ConfigureAwait(false);
        if (WantedItems(root).Count > 0)
            throw new InvalidOperationException("Not all of them came. Check the connection, then try again.");
        Directory.CreateDirectory(Path.GetDirectoryName(ItemMarker(root))!);
        await File.WriteAllTextAsync(ItemMarker(root), "", cancellationToken).ConfigureAwait(false);
    }

    // One add-on download at a time: the quiet one and the player's share archive files.
    private static readonly SemaphoreSlim AddOnGate = new(1, 1);
    private DateTime _quietRetryAfter = DateTime.MinValue;

    /// <summary>
    /// Fetches the add-ons in the background for players who once took the whole pack of an
    /// older version: new art reaches them with an update. Silent, only on Wi-Fi or Ethernet
    /// (never mobile data), and any failure is logged and retried later.
    /// </summary>
    public async Task FetchAddOnsQuietlyAsync()
    {
        var root = FileSystem.AppDataDirectory;
        if (DateTime.UtcNow < _quietRetryAfter || !File.Exists(OldMarker(root))
            || AddOns.All(a => File.Exists(a.DoneMarker(root))))
            return;
        try
        {
            var network = Connectivity.Current;
            if (network.NetworkAccess != NetworkAccess.Internet
                || !network.ConnectionProfiles.Any(p => p is ConnectionProfile.WiFi or ConnectionProfile.Ethernet))
                return;
            if (!await Task.Run(() => FetchAddOnsAsync(root, static (_, _) => { }, CancellationToken.None)).ConfigureAwait(false))
            {
                _quietRetryAfter = DateTime.UtcNow.AddMinutes(15);
                AppLog.Warn("sprites", "Add-on download did not finish; will retry later");
            }
        }
        catch (Exception error)
        {
            _quietRetryAfter = DateTime.UtcNow.AddMinutes(15);
            AppLog.Error("sprites", "Add-on download failed", error);
        }
    }

    /// <summary>Downloads every add-on not yet unpacked; true when all of them are in.</summary>
    private async Task<bool> FetchAddOnsAsync(string root, Action<string, double> onProgress, CancellationToken cancellationToken)
    {
        await AddOnGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var complete = true;
            foreach (var addOn in AddOns.Where(a => !File.Exists(a.DoneMarker(root))))
            {
                if (await TryArchiveAsync(root, addOn, onProgress, cancellationToken).ConfigureAwait(false))
                    await File.WriteAllTextAsync(addOn.DoneMarker(root), addOn.Url, cancellationToken).ConfigureAwait(false);
                else
                    complete = false;
            }
            sprites.ForgetAddOnLookups(); // icons that were absent a minute ago may be here now
            return complete;
        }
        finally { AddOnGate.Release(); }
    }

    /// <summary>
    /// True once the archive is unpacked. Any failure (offline, asset not published, damaged
    /// download, not enough space) returns false.
    /// </summary>
    private static async Task<bool> TryArchiveAsync(string root, Archive source, Action<string, double> onProgress, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(root, "spritepack");
        var archive = Path.Combine(folder, Path.GetFileName(new Uri(source.Url).LocalPath));
        var partial = archive + ".part";
        try
        {
            Directory.CreateDirectory(folder);
            // The archive and its unpacked files coexist until unpacking ends.
            var needed = source.Bytes * 2 + (64L << 20) - (File.Exists(partial) ? new FileInfo(partial).Length : 0);
            if (new DriveInfo(root).AvailableFreeSpace < needed) return false;

            if (!File.Exists(archive))
            {
                await DownloadArchiveAsync(partial, source, onProgress, cancellationToken).ConfigureAwait(false);
                onProgress($"{source.Name} · checking the download…", 1);
                if (!await MatchesAsync(partial, source, cancellationToken).ConfigureAwait(false))
                {
                    File.Delete(partial);
                    return false;
                }
                File.Move(partial, archive, overwrite: true);
            }

            await UnpackAsync(archive, root, source.Name, onProgress, cancellationToken).ConfigureAwait(false);
            File.Delete(archive);
            return true;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException
                                      && !cancellationToken.IsCancellationRequested)
        {
            // A damaged archive is not worth resuming; a cut download is.
            if (error is InvalidDataException) TryDelete(archive);
            return false;
        }
    }

    /// <summary>Downloads into <paramref name="partial"/>, resuming from what an earlier run left.</summary>
    private static async Task DownloadArchiveAsync(string partial, Archive pack, Action<string, double> onProgress, CancellationToken cancellationToken)
    {
        var offset = File.Exists(partial) ? new FileInfo(partial).Length : 0;
        if (offset > pack.Bytes) { File.Delete(partial); offset = 0; }
        if (offset == pack.Bytes) return;

        using var request = new HttpRequestMessage(HttpMethod.Get, pack.Url);
        if (offset > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(offset, null);
        using var response = await ArchiveHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (offset > 0 && response.StatusCode != HttpStatusCode.PartialContent) offset = 0; // no range support: start over

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var target = new FileStream(partial, offset > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        var buffer = new byte[1 << 16];
        var written = offset;
        var lastReport = 0L;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (written + read > pack.Bytes) throw new InvalidDataException($"{pack.Name} is larger than expected.");
            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            written += read;
            if (written - lastReport >= 1 << 20 || written == pack.Bytes)
            {
                lastReport = written;
                onProgress($"{pack.Name} · downloading {written >> 20} / {pack.Bytes >> 20} MB", (double)written / pack.Bytes);
            }
        }
    }

    private static async Task<bool> MatchesAsync(string path, Archive source, CancellationToken cancellationToken)
    {
        if (new FileInfo(path).Length != source.Bytes) return false;
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash) == source.Sha256;
    }

    /// <summary>Writes every entry the device lacks, each through a temporary file and a rename.</summary>
    private static async Task UnpackAsync(string archive, string root, string name, Action<string, double> onProgress, CancellationToken cancellationToken)
    {
        using var zip = ZipFile.OpenRead(archive);
        var total = zip.Entries.Count;
        var done = 0;
        foreach (var entry in zip.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            done++;
            if (SpritePack.IsSafeEntryName(entry.FullName))
            {
                var target = Path.Combine(root, entry.FullName);
                if (!File.Exists(target))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    var temporary = target + ".part";
                    await using (var source = entry.Open())
                    await using (var output = File.Create(temporary))
                        await source.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                    File.Move(temporary, target, overwrite: true);
                }
            }
            if (done % 100 == 0 || done == total)
                onProgress($"{name} · unpacking {done} / {total}", (double)done / total);
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
    }
}
