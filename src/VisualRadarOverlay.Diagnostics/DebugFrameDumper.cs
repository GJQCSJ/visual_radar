using System.Text;

namespace VisualRadarOverlay.Diagnostics;

public sealed class DebugFrameDumper
{
    public DebugFrameDumper(string rootDirectory)
    {
        RootDirectory = rootDirectory;
        Directory.CreateDirectory(rootDirectory);
    }

    public string RootDirectory { get; }

    public async Task DumpTextAsync(string category, string stem, string content, CancellationToken cancellationToken = default)
    {
        var directory = EnsureCategoryDirectory(category);
        var path = Path.Combine(directory, $"{stem}.txt");
        await File.WriteAllTextAsync(path, content, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
    }

    public async Task DumpPgmAsync(
        string category,
        string stem,
        int width,
        int height,
        ReadOnlyMemory<byte> pixels,
        CancellationToken cancellationToken = default)
    {
        var directory = EnsureCategoryDirectory(category);
        var path = Path.Combine(directory, $"{stem}.pgm");
        var header = Encoding.ASCII.GetBytes($"P5\n{width} {height}\n255\n");

        await using var stream = File.Create(path);
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(pixels, cancellationToken).ConfigureAwait(false);
    }

    private string EnsureCategoryDirectory(string category)
    {
        var directory = Path.Combine(RootDirectory, category);
        Directory.CreateDirectory(directory);
        return directory;
    }
}
