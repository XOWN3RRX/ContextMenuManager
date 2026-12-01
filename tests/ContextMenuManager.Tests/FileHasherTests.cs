using ContextMenuManager.Core;

namespace ContextMenuManager.Tests;

public sealed class FileHasherTests : IDisposable
{
    // Known hashes of the three bytes "abc" (FIPS 180-2 test vectors).
    private const string AbcSha256 = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
    private const string AbcSha512 =
        "ddaf35a193617abacc417349ae20413112e6fa4e89a97ea20a9eeee64b55d39a2192992a274fc1a836ba3c23a3feebbd454d4423643ce80e2a9ac94fa54ca49f";

    private readonly string _file = Path.Combine(Path.GetTempPath(), "ContextMenuManager.Tests." + Guid.NewGuid().ToString("N") + ".txt");

    public void Dispose() => File.Delete(_file);

    [Fact]
    public async Task ComputesBothHashes()
    {
        await File.WriteAllTextAsync(_file, "abc");
        var progress = new List<double>();

        FileHashes hashes = await FileHasher.ComputeAsync(_file, new SyncProgress(progress.Add));

        Assert.Equal(AbcSha512, hashes.Sha512);
        Assert.Equal(AbcSha256, hashes.Sha256);
        Assert.Equal(1, progress[^1]);
    }

    [Fact]
    public async Task HashesAnEmptyFile()
    {
        await File.WriteAllBytesAsync(_file, []);

        FileHashes hashes = await FileHasher.ComputeAsync(_file);

        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", hashes.Sha256);
    }

    [Fact]
    public async Task HashesAFileAnotherProgramHasOpenForWriting()
    {
        await File.WriteAllTextAsync(_file, "abc");
        using var writer = new FileStream(_file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

        FileHashes hashes = await FileHasher.ComputeAsync(_file);

        Assert.Equal(AbcSha256, hashes.Sha256);
    }

    [Fact]
    public async Task StopsWhenCancelled()
    {
        await File.WriteAllTextAsync(_file, "abc");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FileHasher.ComputeAsync(_file, cancellationToken: cancel.Token));
    }

    [Theory]
    [InlineData(AbcSha256)]
    [InlineData("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD")]
    [InlineData("  " + AbcSha256 + "\r\n")]
    [InlineData(AbcSha256 + "  ubuntu-24.04-desktop-amd64.iso")]
    [InlineData("SHA256 (file.iso) = " + AbcSha256)]
    [InlineData("ba7816bf 8f01cfea 414140de 5dae2223\nb00361a3 96177a9c b410ff61 f20015ad")]
    public void FindsAHashInPastedText(string text) => Assert.Equal(AbcSha256, FileHasher.ExtractHash(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a hash")]
    [InlineData("d41d8cd98f00b204e9800998ecf8427e")] // MD5: too short
    [InlineData(AbcSha256 + "0")] // 65 hex digits
    public void IgnoresTextWithoutAHash(string? text) => Assert.Null(FileHasher.ExtractHash(text));

    [Fact]
    public void ComparesWithTheRightAlgorithm()
    {
        var hashes = new FileHashes(AbcSha512, AbcSha256);

        Assert.Equal(HashMatch.MatchesSha512, FileHasher.Compare(hashes, AbcSha512.ToUpperInvariant()));
        Assert.Equal(HashMatch.MatchesSha256, FileHasher.Compare(hashes, AbcSha256));
        Assert.Equal(HashMatch.Different, FileHasher.Compare(hashes, new string('0', 64)));
        Assert.Equal(HashMatch.Different, FileHasher.Compare(hashes, new string('0', 128)));
        Assert.Equal(HashMatch.NotAHash, FileHasher.Compare(hashes, "hello"));
        Assert.Equal(HashMatch.None, FileHasher.Compare(hashes, "   "));
    }

    /// <summary>Reports right away (Progress&lt;T&gt; posts to the thread pool, which makes the order unreliable).</summary>
    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
