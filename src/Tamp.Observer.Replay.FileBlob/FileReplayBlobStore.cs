using System.Globalization;
using System.Runtime.CompilerServices;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Replay.FileBlob;

/// <summary>
/// Filesystem implementation of the replay blob store (ADR 0010 section 3), the floor tier. Each delivered
/// chunk is written as its own uniquely-named file under &lt;root&gt;/&lt;projectId&gt;/&lt;sessionId&gt;/, named by
/// arrival time so a lexicographic sort reconstructs chunk order. One file per chunk means bursty concurrent
/// deliveries never contend on a lock or a shared file, and there is no newline-framing concern. The arrival time in
/// the name is this server's clock when the chunk was written, so retention (TOBS-126) judges a chunk's age by it and
/// never by a time the client supplied (ADR 0008) or by file metadata a copy or restore can change.
/// </summary>
public sealed partial class FileReplayBlobStore(string rootDirectory, TimeProvider? time = null) : IReplayBlobStore
{
    private readonly string _root = rootDirectory;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<string> AppendChunkAsync(Guid projectId, string sessionId, ReadOnlyMemory<byte> chunk, CancellationToken ct = default)
    {
        var dir = SessionDirectory(projectId, sessionId);
        // Ticks prefix orders chunks; the guid suffix makes concurrent arrivals in the same tick collision-free.
        var key = $"{_time.GetUtcNow().UtcTicks:D19}-{Guid.NewGuid():N}.json";
        var bytes = chunk.ToArray();
        Directory.CreateDirectory(dir);
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(dir, key), bytes, ct);
        }
        catch (DirectoryNotFoundException)
        {
            // Retention removed the session's directory as it emptied, between the create above and this write.
            Directory.CreateDirectory(dir);
            await File.WriteAllBytesAsync(Path.Combine(dir, key), bytes, ct);
        }
        return key;
    }

    public Task DeleteChunkAsync(Guid projectId, string sessionId, string chunkKey, CancellationToken ct = default)
    {
        // Only a name this store minted: never let a caller's string reach outside the session directory.
        if (!ChunkKeyPattern().IsMatch(chunkKey))
            throw new ArgumentException("chunkKey is not a chunk key this store issued.", nameof(chunkKey));
        var file = Path.Combine(SessionDirectory(projectId, sessionId), chunkKey);
        if (File.Exists(file))
            File.Delete(file);
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<byte[]>> ReadChunksAsync(Guid projectId, string sessionId, CancellationToken ct = default)
    {
        var dir = SessionDirectory(projectId, sessionId);
        if (!Directory.Exists(dir))
            return [];

        var files = Directory.GetFiles(dir, "*.json");
        Array.Sort(files, StringComparer.Ordinal);

        var chunks = new List<byte[]>(files.Length);
        foreach (var file in files)
            chunks.Add(await File.ReadAllBytesAsync(file, ct));
        return chunks;
    }

    public Task<int> DeleteChunksAsync(Guid projectId, string sessionId, DateTimeOffset receivedBefore, CancellationToken ct = default)
    {
        var dir = SessionDirectory(projectId, sessionId);
        var removed = 0;
        foreach (var file in ChunkFiles(dir))
        {
            ct.ThrowIfCancellationRequested();
            if (ReceivedAt(Path.GetFileName(file)) is not { } at || at >= receivedBefore)
                continue;
            try
            {
                File.Delete(file);
                removed++;
            }
            catch (DirectoryNotFoundException)
            {
                // Gone already.
            }
        }
        TryRemoveEmpty(dir);
        return Task.FromResult(removed);
    }

    public async IAsyncEnumerable<ReplayBlobSession> ListSessionsAsync(
        DateTimeOffset receivedBefore, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.Yield();
        // Snapshots of each directory level, so the caller can delete sessions it was given while it reads on.
        foreach (var projectDir in Subdirectories(_root))
        {
            if (!Guid.TryParseExact(Path.GetFileName(projectDir), "N", out var projectId))
                continue;
            foreach (var sessionDir in Subdirectories(projectDir))
            {
                ct.ThrowIfCancellationRequested();
                var sessionId = Path.GetFileName(sessionDir);
                if (!Guid.TryParse(sessionId, out _))
                    continue;
                if (NewestChunk(sessionDir) is not { } newest)
                    continue;
                if (newest < receivedBefore)
                    yield return new ReplayBlobSession(projectId, sessionId, newest);
            }
        }
    }

    /// <summary>When this store received the chunk named <paramref name="chunkKey"/>, read from the arrival ticks the
    /// name starts with; null for a name this store did not mint.</summary>
    public static DateTimeOffset? ReceivedAt(string chunkKey)
    {
        if (!ChunkKeyPattern().IsMatch(chunkKey)
            || !long.TryParse(chunkKey.AsSpan(0, 19), NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks > DateTimeOffset.MaxValue.UtcTicks)
            return null;
        return new DateTimeOffset(ticks, TimeSpan.Zero);
    }

    // The newest chunk's arrival time, or, for a session directory holding no chunk (emptied by a delete that could not
    // remove the directory itself), the directory's own last write on this server's clock so it is swept up too.
    private static DateTimeOffset? NewestChunk(string sessionDir)
    {
        DateTimeOffset? newest = null;
        var any = false;
        foreach (var file in ChunkFiles(sessionDir))
        {
            any = true;
            if (ReceivedAt(Path.GetFileName(file)) is { } at && (newest is null || at > newest))
                newest = at;
        }
        if (any)
            return newest;
        try
        {
            return Directory.Exists(sessionDir) ? new DateTimeOffset(Directory.GetLastWriteTimeUtc(sessionDir), TimeSpan.Zero) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static string[] ChunkFiles(string dir)
    {
        try
        {
            return Directory.GetFiles(dir, "*.json");
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    private static string[] Subdirectories(string dir)
    {
        try
        {
            return Directory.GetDirectories(dir);
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    // Remove a session directory once it holds nothing. A chunk written meanwhile makes it non-empty and it stays; a
    // write that finds it gone recreates it (AppendChunkAsync).
    private static void TryRemoveEmpty(string dir)
    {
        try
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir, recursive: false);
        }
        catch (IOException)
        {
            // Not empty after all, or already gone.
        }
    }

    private string SessionDirectory(Guid projectId, string sessionId)
    {
        // The client mints the session id as a UUID (ADR 0010 section 4). Enforce that so it is safe as a path
        // segment: never trust a client string as a directory name.
        if (!Guid.TryParse(sessionId, out _))
            throw new ArgumentException("sessionId must be a UUID.", nameof(sessionId));
        return Path.Combine(_root, projectId.ToString("N"), sessionId);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^[0-9]{19}-[0-9a-f]{32}\.json\z")]
    private static partial System.Text.RegularExpressions.Regex ChunkKeyPattern();
}
