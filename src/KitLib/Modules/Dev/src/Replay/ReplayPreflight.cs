using System.Buffers.Binary;
using System.Text;

namespace KitLib.Replay;

internal readonly record struct CombatHeader(string Version, string Commit, uint ModelHash);

internal static class ReplayPreflight {
    // A guard on synchronous menu imports, not a bound on decoded object size.
    internal const int MaxBytes = 64 * 1024 * 1024;

    internal static byte[] ReadFile(string path) {
        using var file = File.OpenRead(path);
        if (file.Length is <= 0 or > MaxBytes)
            throw new InvalidDataException("Expected 1 byte to 64 MiB.");
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }

    // Both supported CombatReplay.Serialize implementations begin with
    // two length-prefixed UTF-8 strings and a LE model registry hash.
    internal static CombatHeader ReadHeader(ReadOnlySpan<byte> bytes) {
        var version = ReadString(ref bytes);
        var commit = ReadString(ref bytes);
        if (bytes.Length <= sizeof(uint))
            throw new InvalidDataException("Missing replay payload.");
        return new(version, commit, BinaryPrimitives.ReadUInt32LittleEndian(bytes));
    }

    static string ReadString(ref ReadOnlySpan<byte> bytes) {
        if (!BinaryPrimitives.TryReadInt32LittleEndian(bytes, out int length)
            || length is <= 0 or > 256 || length > bytes.Length - sizeof(int))
            throw new InvalidDataException("Invalid replay header.");
        var result = new UTF8Encoding(false, true).GetString(bytes.Slice(sizeof(int), length));
        bytes = bytes[(sizeof(int) + length)..];
        return result;
    }

    internal static bool SameVersion(string? recorded, string? current) {
        static string Normalize(string value) => value.Trim().TrimStart('v', 'V');
        return !string.IsNullOrWhiteSpace(recorded) && !string.IsNullOrWhiteSpace(current)
            && Normalize(recorded) == Normalize(current);
    }
}
