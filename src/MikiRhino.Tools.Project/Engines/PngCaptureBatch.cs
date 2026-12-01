using System.Security.Cryptography;

namespace MikiRhino.Tools.Project.Engines;

public sealed record CapturedPng(string Path, long Bytes);

public sealed class PngCaptureBatch
{
    private sealed record Fingerprint(long Length, string Hash);
    private sealed record Target(string Relative, Fingerprint? Original);
    private sealed record Staged(string Temporary, Target Target, Fingerprint Content);

    private readonly string root;
    private readonly Target[] targets;
    private readonly List<Staged> staged = [];
    private readonly HashSet<string> temporary = [];
    private readonly HashSet<string> retained = [];
    private readonly List<CapturedPng> published = [];
    private readonly Action<string, string> move;
    private readonly Action<string> delete;
    private int used;

    public PngCaptureBatch(string root, IEnumerable<string> paths, bool overwrite)
        : this(root, paths, overwrite, File.Move, File.Delete) { }

    internal PngCaptureBatch(string root, IEnumerable<string> paths, bool overwrite,
        Action<string, string> move, Action<string> delete)
    {
        this.root = root;
        this.move = move;
        this.delete = delete;
        targets = paths.Select(path =>
        {
            var relative = Path.GetRelativePath(root, path);
            var existing = Snapshot(Resolve(relative));
            if (existing != null && !overwrite) throw new IOException("project.exists");
            return new Target(relative, existing);
        }).ToArray();
    }

    private string Resolve(string relative) => ProjectPath.Resolve(root, relative);
    private static Fingerprint ReadFingerprint(Stream stream) =>
        new(stream.Length, Convert.ToHexString(SHA256.HashData(stream)));

    private static Fingerprint? Snapshot(string path)
    {
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return ReadFingerprint(stream);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public void Stage(int index, Action<Stream> write)
    {
        var target = targets[index];
        var directory = Path.GetDirectoryName(Resolve(target.Relative))!;
        Directory.CreateDirectory(directory);
        var temp = Path.GetRelativePath(root, Path.Combine(directory, $"{Guid.NewGuid():N}.tmp"));
        using var stream = File.Open(Resolve(temp), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        temporary.Add(temp);
        write(stream);
        stream.Flush(true);
        if (stream.Length == 0) throw new IOException("project.invalidCapture");
        stream.Position = 0;
        staged.Add(new(temp, target, ReadFingerprint(stream)));
    }

    public IReadOnlyList<CapturedPng> Run(Action stageViews, CancellationToken token)
    {
        if (Interlocked.Exchange(ref used, 1) != 0) throw new InvalidOperationException("project.invalidCapture");
        Exception? failure = null;
        try
        {
            token.ThrowIfCancellationRequested();
            stageViews();
            foreach (var item in staged)
            {
                token.ThrowIfCancellationRequested();
                Publish(item, token);
            }
        }
        catch (Exception ex) { failure = ex; }
        foreach (var temp in temporary)
        {
            try { delete(Resolve(temp)); }
            catch (Exception ex) { retained.Add(temp); failure ??= ex; }
        }
        if (failure != null)
        {
            if (failure is OperationCanceledException && published.Count == 0 && retained.Count == 0)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            var key = failure is OperationCanceledException ? "project.captureCancelled" :
                failure.Message.StartsWith("project.", StringComparison.Ordinal) ? failure.Message : "project.failed";
            var error = new IOException(key, failure);
            error.Data["published"] = published.Select(p => p.Path).ToArray();
            error.Data["retained"] = retained.ToArray();
            throw error;
        }
        return published;
    }

    private void Publish(Staged item, CancellationToken token)
    {
        var target = item.Target;
        var destination = Resolve(target.Relative);
        if (Snapshot(destination) != target.Original) throw new IOException("project.targetChanged");
        string? recovery = null;
        try
        {
            if (target.Original != null)
            {
                var backup = Path.Combine(Path.GetDirectoryName(target.Relative)!, $"{Guid.NewGuid():N}.recovery.png");
                move(destination, Resolve(backup));
                recovery = backup;
                if (Snapshot(Resolve(backup)) != target.Original) throw new IOException("project.targetChanged");
            }
            token.ThrowIfCancellationRequested();
            move(Resolve(item.Temporary), Resolve(target.Relative));
            temporary.Remove(item.Temporary);
            published.Add(new(target.Relative, item.Content.Length));
            if (Snapshot(Resolve(target.Relative)) != item.Content) throw new IOException("project.targetChanged");
            if (recovery != null)
            {
                delete(Resolve(recovery));
                recovery = null;
            }
        }
        catch
        {
            if (recovery != null)
            {
                try { move(Resolve(recovery), Resolve(target.Relative)); }
                catch (Exception) { retained.Add(recovery); }
            }
            throw;
        }
    }
}
