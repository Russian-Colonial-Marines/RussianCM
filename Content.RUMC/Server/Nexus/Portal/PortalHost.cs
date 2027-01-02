using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

namespace Content.Server._RuMC14.Nexus;

/// <summary>Only the main Linux instance can opt in using the host-provisioned key.</summary>
internal static class PortalHost
{
    private const string KeyDirectory = "/etc/rucm-nexus-game";
    private const string DataDirectory = "/var/lib/rucm-nexus-game";
    private const UnixFileMode KeyMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
    private const UnixFileMode DataMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    internal static bool IsMain(string cwd) => cwd == "/home/ss14/Watchdog/publish/instances/rumc";

    // Linux statx has the same layout on x64 and arm64. Managed FileInfo exposes permissions but not the owner.
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct LinuxStat
    {
        [FieldOffset(0)] public uint Mask;
        [FieldOffset(16)] public uint Links;
        [FieldOffset(20)] public uint Owner;
        [FieldOffset(24)] public uint Group;
        [FieldOffset(28)] public ushort Mode;
        [FieldOffset(32)] public ulong Inode;
        [FieldOffset(40)] public ulong Size;
    }

    [DllImport("libc", EntryPoint = "statx")]
    private static extern int Stat(int fd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        int flags, uint mask, out LinuxStat metadata);

    [DllImport("libc", EntryPoint = "getegid")]
    private static extern uint EffectiveGroup();

    internal static bool SafeRolePolicy(uint owner, uint group, uint serviceGroup, ushort mode, uint links, ulong size)
        => owner == 0 && serviceGroup != 0 && group == serviceGroup && links == 1
           && mode == (0x8000 | (int) KeyMode) && size is >= 33 and <= 4098;

    internal static string? ReadRolePairs()
    {
        if (!OperatingSystem.IsLinux())
            return null;

        const int cwd = -100, noFollow = 0x100, emptyPath = 0x1000;
        const uint required = 0x31f; // type, mode, links, UID, GID, inode, size
        const string path = KeyDirectory + "/role-pairs";
        try
        {
            var group = EffectiveGroup();
            bool Trusted(LinuxStat metadata) => (metadata.Mask & required) == required
                && SafeRolePolicy(metadata.Owner, metadata.Group, group, metadata.Mode, metadata.Links, metadata.Size);
            if (Stat(cwd, KeyDirectory, noFollow, required, out var dir) != 0
                || (dir.Mask & required) != required || dir.Owner != 0 || dir.Group != group
                || (dir.Mode & 0xf000) != 0x4000
                || (dir.Mode & (int)(UnixFileMode.GroupWrite | UnixFileMode.OtherRead
                    | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0
                || Stat(cwd, path, noFollow, required, out var file) != 0 || !Trusted(file))
                return null;

            using var stream = File.OpenRead(path);
            var fd = stream.SafeFileHandle.DangerousGetHandle().ToInt32();
            if (Stat(fd, "", emptyPath, required, out var opened) != 0 || !Trusted(opened)
                || file.Inode != opened.Inode)
                return null;

            Span<byte> data = stackalloc byte[4099];
            var count = stream.ReadAtLeast(data, data.Length, throwOnEndOfStream: false);
            if ((ulong) count != opened.Size || Stat(cwd, path, noFollow, required, out var current) != 0
                || !Trusted(current) || current.Inode != opened.Inode || current.Size != opened.Size)
                return null;
            return ParseRolePairs(data[..count]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException
            or DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    internal static string? ParseRolePairs(ReadOnlySpan<byte> data)
    {
        if (data.EndsWith("\r\n"u8))
            data = data[..^2];
        else if (data.EndsWith("\n"u8))
            data = data[..^1];
        if (data.Length is < 33 or > 4096)
            return null;
        foreach (var b in data)
            if (b is not (>= 48 and <= 57 or 44 or 58))
                return null;
        return Encoding.ASCII.GetString(data);
    }

    internal static bool LocalRequest(IPEndPoint? remote, IEnumerable<string> headers)
    {
        if (remote == null)
            return false;

        var address = remote.Address;
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        return IPAddress.IsLoopback(address) && !headers.Any(name =>
            name.Equals("Forwarded", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("X-Forwarded", StringComparison.OrdinalIgnoreCase)
            || name.Equals("X-Real-IP", StringComparison.OrdinalIgnoreCase));
    }

    internal static string? ReadKey()
    {
        if (!OperatingSystem.IsLinux())
            return null;

        try
        {
            var dir = new DirectoryInfo(KeyDirectory);
            var file = new FileInfo(Path.Combine(KeyDirectory, "game.key"));
            if (dir.LinkTarget != null || !dir.Exists
                || (dir.UnixFileMode & (UnixFileMode.GroupWrite | UnixFileMode.OtherRead
                    | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0
                || !file.Exists || file.LinkTarget != null || file.UnixFileMode != KeyMode
                || file.Length is < 32 or > 202)
                return null;

            // The parent directory is provisioned by root and cannot be changed by the game.
            using var stream = file.OpenRead();
            if (File.GetUnixFileMode(stream.SafeFileHandle) != KeyMode)
                return null;

            Span<byte> data = stackalloc byte[203];
            var count = stream.ReadAtLeast(data, data.Length, throwOnEndOfStream: false);
            return ParseKey(data[..count]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static string? ParseKey(ReadOnlySpan<byte> data)
    {
        if (data.EndsWith("\r\n"u8))
            data = data[..^2];
        else if (data.EndsWith("\n"u8))
            data = data[..^1];
        if (data.Length is < 32 or > 200)
            return null;

        foreach (var b in data)
            if (b is < 33 or > 126)
                return null;

        return Encoding.ASCII.GetString(data);
    }

    internal static string? Overrides()
    {
        if (!OperatingSystem.IsLinux())
            return null;

        try
        {
            var dir = new DirectoryInfo(DataDirectory);
            var file = new FileInfo(Path.Combine(DataDirectory, "overrides.json"));
            return dir.Exists && dir.LinkTarget == null && dir.UnixFileMode == DataMode && file.LinkTarget == null
                ? file.FullName
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
