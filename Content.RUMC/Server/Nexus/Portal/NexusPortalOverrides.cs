using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Content.Server._RuMC14.Nexus;

/// <summary>One dedicated file per game instance. Never read or rewrite the main TOML.</summary>
internal sealed class NexusPortalOverrides : IDisposable
{
    private readonly string _file;
    private readonly string _temporary;
    private readonly string? _previous;
    private bool _committed;
    public readonly Dictionary<string, string> Values;
    public string? Digest { get; private set; }

    internal NexusPortalOverrides(string file, string? previous, Dictionary<string, string> values)
    {
        _file = file;
        _previous = previous;
        _temporary = $"{file}.{Guid.NewGuid():N}.tmp";
        Values = values;
    }

    internal static byte[]? Read(string file)
    {
        if (!File.Exists(file))
            return null;
        var info = new FileInfo(file);
        if (info.Length > 32768 || info.LinkTarget != null)
            throw new InvalidDataException();
        return File.ReadAllBytes(file);
    }

    internal static string? Hash(byte[]? bytes) =>
        bytes == null ? null : Convert.ToHexString(SHA256.HashData(bytes));

    internal async Task Prepare(CancellationToken cancel)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(Values);
        Digest = Hash(bytes);
        await File.WriteAllBytesAsync(_temporary, bytes, cancel);
    }

    internal bool Commit()
    {
        if (Digest == null || Hash(Read(_file)) != _previous)
            return false;

        File.Move(_temporary, _file, overwrite: _previous != null);
        _committed = true;
        return true;
    }

    public void Dispose()
    {
        if (!_committed)
            File.Delete(_temporary);
    }
}
