using System.Buffers.Binary;
using System.Security.Cryptography;

namespace PCDeck;

internal sealed class IconRegistry(string directory)
{
    private readonly object gate = new();
    public static bool ValidHash(string? hash) => hash is { Length: 64 } &&
        hash.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public bool Put(string hash, string base64)
    {
        if (!ValidHash(hash) || base64.Length > 44 * 1024) return false;
        byte[] png;
        try { png = Convert.FromBase64String(base64); }
        catch (FormatException) { return false; }
        if (png.Length is < 33 or > 32 * 1024 ||
            !png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            !png.AsSpan(12, 4).SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4)) is 0 or > 128 ||
            BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4)) is 0 or > 128 ||
            !Convert.ToHexStringLower(SHA256.HashData(png)).Equals(hash, StringComparison.Ordinal))
            return false;

        lock (gate)
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, hash + ".png");
            if (File.Exists(path)) return true;
            if (Directory.EnumerateFiles(directory, "*.png").Take(256).Count() >= 256) return false;
            var temp = path + ".tmp";
            File.WriteAllBytes(temp, png);
            File.Move(temp, path);
            return true;
        }
    }

    public string? Get(string hash)
    {
        if (!ValidHash(hash)) return null;
        lock (gate)
        {
            var path = Path.Combine(directory, hash + ".png");
            return File.Exists(path) ? Convert.ToBase64String(File.ReadAllBytes(path)) : null;
        }
    }
}
