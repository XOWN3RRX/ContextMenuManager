using System.Buffers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace ContextMenuManager.Core;

/// <summary>The hashes of one file, as lowercase hex.</summary>
public sealed record FileHashes(string Sha512, string Sha256);

/// <summary>What a pasted hash turned out to be, compared with a file's hashes.</summary>
public enum HashMatch
{
    /// <summary>Nothing to compare (empty text).</summary>
    None,

    /// <summary>The text doesn't contain a SHA-256 or SHA-512 hash.</summary>
    NotAHash,

    MatchesSha512,
    MatchesSha256,

    /// <summary>A hash of the right length, but different from the file's.</summary>
    Different,
}

/// <summary>Works out SHA-512 and SHA-256 hashes of a file, and checks them against a hash the user pastes.</summary>
public static partial class FileHasher
{
    private const int BufferSize = 1 << 20;

    /// <summary>
    /// Reads the file once and returns both hashes. <paramref name="progress"/> gets values from 0 to 1,
    /// at most once per percent. Runs off the calling thread's context, so a window stays responsive.
    /// </summary>
    public static async Task<FileHashes> ComputeAsync(string path, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var sha512 = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            long total = stream.Length;
            long done = 0;
            int lastPercent = -1;
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken).ConfigureAwait(false)) > 0)
            {
                sha512.AppendData(buffer, 0, read);
                sha256.AppendData(buffer, 0, read);
                done += read;

                int percent = total > 0 ? (int)Math.Min(100, done * 100 / total) : 100;
                if (percent != lastPercent)
                {
                    lastPercent = percent;
                    progress?.Report(percent / 100.0);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        progress?.Report(1);
        return new FileHashes(Convert.ToHexStringLower(sha512.GetHashAndReset()), Convert.ToHexStringLower(sha256.GetHashAndReset()));
    }

    /// <summary>
    /// Finds a SHA-256 or SHA-512 hash in pasted text, as lowercase hex, or null. Accepts the bare hash,
    /// a hash split by spaces or line breaks, and lines such as <c>sha256sum</c> output ("hash  file.iso").
    /// </summary>
    public static string? ExtractHash(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        Match match = HashInTextRegex().Match(text);
        if (match.Success)
        {
            return match.Value.ToLowerInvariant();
        }

        // A hash broken up by spaces or line breaks (for example copied from a PDF or a narrow web page).
        string joined = WhitespaceRegex().Replace(text, string.Empty);
        return joined.Length is 64 or 128 && HexRegex().IsMatch(joined) ? joined.ToLowerInvariant() : null;
    }

    /// <summary>Compares pasted text with the file's hashes. Case and spaces don't matter.</summary>
    public static HashMatch Compare(FileHashes hashes, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return HashMatch.None;
        }

        string? hash = ExtractHash(text);
        if (hash is null)
        {
            return HashMatch.NotAHash;
        }

        return hash == hashes.Sha512 ? HashMatch.MatchesSha512
            : hash == hashes.Sha256 ? HashMatch.MatchesSha256
            : HashMatch.Different;
    }

    // A whole run of 128 or 64 hex digits, not part of a longer run.
    [GeneratedRegex("(?<![0-9A-Fa-f])(?:[0-9A-Fa-f]{128}|[0-9A-Fa-f]{64})(?![0-9A-Fa-f])")]
    private static partial Regex HashInTextRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex("^[0-9A-Fa-f]+$")]
    private static partial Regex HexRegex();
}
