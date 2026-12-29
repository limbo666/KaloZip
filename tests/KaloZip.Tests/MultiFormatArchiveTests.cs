using System.Text;
using KaloZip.Core;
using KaloZip.Core.Models;

namespace KaloZip.Tests;

public sealed class MultiFormatArchiveTests
{
    private readonly ArchiveService _service = new();

    [Fact]
    public void ProductInfo_UsesFourPartVersion()
    {
        var parts = ProductInfo.Version.Split('.');
        Assert.Equal(4, parts.Length);
        Assert.All(parts, p => Assert.True(int.TryParse(p, out _), $"Version segment '{p}' is not numeric."));
        Assert.StartsWith("v", ProductInfo.VersionTag);
    }

    [Theory]
    [InlineData(ArchiveFormat.Tar, ".tar")]
    [InlineData(ArchiveFormat.GZip, ".tar.gz")]
    [InlineData(ArchiveFormat.BZip2, ".tar.bz2")]
    public async Task TarFamily_CreateListTestExtract_RoundTrip(ArchiveFormat format, string extension)
    {
        using var ws = new TempWorkspace();
        var folder = ws.PathOf("src", "sample");
        ws.WriteFile("sample/hello.txt", "Hello KaloZip multi-format!");
        ws.WriteFile("sample/sub/data.txt", "Nested file content 12345");
        var archive = ws.PathOf("out" + extension);

        await _service.CreateAsync(archive, [folder], new AddOptions { Format = format, Compression = CompressionPreset.Normal });
        Assert.True(File.Exists(archive));

        var detected = await ArchiveService.DetectFormatAsync(archive);
        Assert.Equal(format, detected);

        var listing = await _service.ListAsync(archive);
        Assert.Equal(format, listing.Format);
        Assert.Contains(listing.Entries, e => e.Key.EndsWith("hello.txt", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(listing.Entries, e => e.Key.EndsWith("data.txt", StringComparison.OrdinalIgnoreCase));

        var test = await _service.TestAsync(archive);
        Assert.True(test.IsOk, string.Join("; ", test.Failures.Select(f => $"{f.Key}: {f.Error}")));
        Assert.Equal(2, test.FilesTested);

        var extractDir = ws.PathOf("extracted");
        var result = await _service.ExtractAsync(archive, listing, null, new ExtractOptions
        {
            DestinationDirectory = extractDir,
            Overwrite = OverwritePolicy.Overwrite,
        });

        Assert.Equal(2, result.FilesExtracted);
        Assert.Equal("Hello KaloZip multi-format!", File.ReadAllText(Path.Combine(extractDir, "sample", "hello.txt"), Encoding.UTF8));
        Assert.Equal("Nested file content 12345", File.ReadAllText(Path.Combine(extractDir, "sample", "sub", "data.txt"), Encoding.UTF8));
    }

    [Theory]
    [InlineData(ArchiveFormat.GZip, ".gz")]
    [InlineData(ArchiveFormat.BZip2, ".bz2")]
    public async Task SingleStream_CreateListTestExtract_RoundTrip(ArchiveFormat format, string extension)
    {
        using var ws = new TempWorkspace();
        var file = ws.WriteFile("readme.txt", "Single compressed stream payload!");
        var archive = ws.PathOf("readme.txt" + extension);

        await _service.CreateAsync(archive, [file], new AddOptions { Format = format });
        var listing = await _service.ListAsync(archive);
        Assert.Equal(format, listing.Format);
        Assert.Single(listing.Entries);
        Assert.Equal("readme.txt", listing.Entries[0].Name);

        var test = await _service.TestAsync(archive);
        Assert.True(test.IsOk);
        Assert.Equal(1, test.FilesTested);

        var extractDir = ws.PathOf("extracted");
        var result = await _service.ExtractAsync(archive, listing, null, new ExtractOptions
        {
            DestinationDirectory = extractDir,
            Overwrite = OverwritePolicy.Overwrite,
        });
        Assert.Equal(1, result.FilesExtracted);
        Assert.Equal("Single compressed stream payload!", File.ReadAllText(Path.Combine(extractDir, "readme.txt"), Encoding.UTF8));
    }

    [SevenZipFact]
    public async Task Tar_And_GZip_And_BZip2_PassSevenZipTest()
    {
        using var ws = new TempWorkspace();
        var folder = ws.PathOf("src", "pkg");
        ws.WriteFile("pkg/a.txt", "alpha");
        ws.WriteFile("pkg/b.txt", "beta");

        foreach (var (format, ext) in new[] { (ArchiveFormat.Tar, ".tar"), (ArchiveFormat.GZip, ".tar.gz"), (ArchiveFormat.BZip2, ".tar.bz2") })
        {
            var archive = ws.PathOf("check" + ext);
            await _service.CreateAsync(archive, [folder], new AddOptions { Format = format });
            var (exitCode, output) = SevenZip.Run($"t \"{archive}\"");
            Assert.True(exitCode == 0, $"7z t failed for {ext}: {output}");
        }
    }

    [SevenZipFact]
    public async Task SevenZip_ListTestExtract_CreatedBy7z()
    {
        using var ws = new TempWorkspace();
        ws.WriteFile("docs/one.txt", "First 7z file");
        ws.WriteFile("docs/two.txt", new string('Z', 4096));
        var archive = ws.PathOf("sample.7z");

        var (exitCode, output) = SevenZip.Run($"a -t7z -mx=5 \"{archive}\" \"{ws.PathOf("src", "docs")}\"");
        Assert.True(exitCode == 0, $"7z a failed: {output}");

        var detected = await ArchiveService.DetectFormatAsync(archive);
        Assert.Equal(ArchiveFormat.SevenZip, detected);

        var listing = await _service.ListAsync(archive);
        Assert.Equal(ArchiveFormat.SevenZip, listing.Format);
        Assert.Contains(listing.Entries, e => e.Key.EndsWith("one.txt", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(listing.Entries, e => e.Key.EndsWith("two.txt", StringComparison.OrdinalIgnoreCase));

        var test = await _service.TestAsync(archive);
        Assert.True(test.IsOk, string.Join("; ", test.Failures.Select(f => $"{f.Key}: {f.Error}")));
        Assert.Equal(2, test.FilesTested);

        var extractDir = ws.PathOf("extracted");
        var result = await _service.ExtractAsync(archive, listing, null, new ExtractOptions
        {
            DestinationDirectory = extractDir,
            Overwrite = OverwritePolicy.Overwrite,
        });
        Assert.Equal(2, result.FilesExtracted);
        Assert.Equal("First 7z file", File.ReadAllText(Path.Combine(extractDir, "docs", "one.txt"), Encoding.UTF8));
        Assert.Equal(4096, File.ReadAllText(Path.Combine(extractDir, "docs", "two.txt"), Encoding.UTF8).Length);
    }

    [SevenZipFact]
    public async Task SevenZip_PasswordProtected_ExtractAndWrongPassword()
    {
        using var ws = new TempWorkspace();
        ws.WriteFile("secret.txt", "Top secret 7z content");
        var archive = ws.PathOf("locked.7z");

        var (exitCode, output) = SevenZip.Run($"a -t7z -pCorrect123! \"{archive}\" \"{ws.PathOf("src", "secret.txt")}\"");
        Assert.True(exitCode == 0, $"7z a failed: {output}");

        var listing = await _service.ListAsync(archive);
        Assert.True(listing.IsEncrypted);

        await Assert.ThrowsAsync<ArchiveException>(() => _service.ExtractAsync(archive, listing, null, new ExtractOptions
        {
            DestinationDirectory = ws.PathOf("bad"),
            Password = "WrongPassword",
            Overwrite = OverwritePolicy.Overwrite,
        }));

        var goodDir = ws.PathOf("good");
        var result = await _service.ExtractAsync(archive, listing, null, new ExtractOptions
        {
            DestinationDirectory = goodDir,
            Password = "Correct123!",
            Overwrite = OverwritePolicy.Overwrite,
        });
        Assert.Equal(1, result.FilesExtracted);
        Assert.Equal("Top secret 7z content", File.ReadAllText(Path.Combine(goodDir, "secret.txt"), Encoding.UTF8));
    }

    [SevenZipFact]
    public async Task Xz_SingleFile_CreatedBy7z_ListTestExtract()
    {
        using var ws = new TempWorkspace();
        var file = ws.WriteFile("note.txt", "XZ payload from 7-Zip!");
        var archive = ws.PathOf("note.txt.xz");

        var (exitCode, output) = SevenZip.Run($"a -txz \"{archive}\" \"{file}\"");
        Assert.True(exitCode == 0, $"7z a -txz failed: {output}");

        var detected = await ArchiveService.DetectFormatAsync(archive);
        Assert.Equal(ArchiveFormat.Xz, detected);

        var listing = await _service.ListAsync(archive);
        Assert.Equal(ArchiveFormat.Xz, listing.Format);
        Assert.Single(listing.Entries);

        var test = await _service.TestAsync(archive);
        Assert.True(test.IsOk);
        Assert.Equal(1, test.FilesTested);

        var extractDir = ws.PathOf("extracted");
        var result = await _service.ExtractAsync(archive, listing, null, new ExtractOptions
        {
            DestinationDirectory = extractDir,
            Overwrite = OverwritePolicy.Overwrite,
        });
        Assert.Equal(1, result.FilesExtracted);
        Assert.Equal("XZ payload from 7-Zip!", File.ReadAllText(Path.Combine(extractDir, "note.txt"), Encoding.UTF8));
    }

    [SevenZipFact]
    public async Task Zip_AddEntries_PreservesComment_ReplacesExisting_PassesSevenZipTest()
    {
        using var ws = new TempWorkspace();
        var f1 = ws.WriteFile("alpha.txt", "original alpha");
        var archive = ws.PathOf("grow.zip");

        await _service.CreateAsync(archive, [f1], new AddOptions
        {
            Format = ArchiveFormat.Zip,
            Compression = CompressionPreset.Normal,
            Comment = "Keep this comment",
        });

        var f2 = ws.WriteFile("beta.txt", "brand new beta");
        var f1New = ws.WriteFile("updated/alpha.txt", "updated alpha v2");

        // Add beta.txt at root and updated alpha.txt replacing root alpha.txt, plus beta into docs/.
        await _service.AddEntriesAsync(archive, [f2, f1New], targetFolder: null);
        await _service.AddEntriesAsync(archive, [f2], targetFolder: "docs");

        var listing = await _service.ListAsync(archive);
        Assert.Equal("Keep this comment", listing.Comment);
        Assert.Contains(listing.Entries, e => e.Key == "alpha.txt");
        Assert.Contains(listing.Entries, e => e.Key == "beta.txt");
        Assert.Contains(listing.Entries, e => e.Key == "docs/beta.txt");

        var (exitCode, output) = SevenZip.Run($"t \"{archive}\"");
        Assert.True(exitCode == 0, $"7z t failed after AddEntriesAsync: {output}");

        var extractDir = ws.PathOf("extracted");
        await _service.ExtractAsync(archive, listing, null, new ExtractOptions
        {
            DestinationDirectory = extractDir,
            Overwrite = OverwritePolicy.Overwrite,
        });
        Assert.Equal("updated alpha v2", File.ReadAllText(Path.Combine(extractDir, "alpha.txt"), Encoding.UTF8));
        Assert.Equal("brand new beta", File.ReadAllText(Path.Combine(extractDir, "beta.txt"), Encoding.UTF8));
        Assert.Equal("brand new beta", File.ReadAllText(Path.Combine(extractDir, "docs", "beta.txt"), Encoding.UTF8));
    }

    [SevenZipFact]
    public async Task SevenZip_CreateEncryptedWithHeaders_AndRoundTrip()
    {
        using var ws = new TempWorkspace();
        var file = ws.WriteFile("secret_doc.txt", "Encrypted 7z created via KaloZip bridge!");
        var archive = ws.PathOf("vault.7z");

        await _service.CreateAsync(archive, [file], new AddOptions
        {
            Format = ArchiveFormat.SevenZip,
            Compression = CompressionPreset.Maximum,
            Password = "BridgePass42!",
            EncryptHeaders = true,
            Solid = true,
        });

        var (exitCode, output) = SevenZip.Run($"t -pBridgePass42! \"{archive}\"");
        Assert.True(exitCode == 0, $"7z t failed: {output}");

        var listing = await _service.ListAsync(archive, password: "BridgePass42!");
        Assert.Equal(ArchiveFormat.SevenZip, listing.Format);
        Assert.True(listing.IsEncrypted);
        Assert.Contains(listing.Entries, e => e.Name == "secret_doc.txt");

        var extractDir = ws.PathOf("out");
        await _service.ExtractAsync(archive, listing, null, new ExtractOptions
        {
            DestinationDirectory = extractDir,
            Password = "BridgePass42!",
            Overwrite = OverwritePolicy.Overwrite,
        });
        Assert.Equal("Encrypted 7z created via KaloZip bridge!", File.ReadAllText(Path.Combine(extractDir, "secret_doc.txt"), Encoding.UTF8));
    }

    [SevenZipFact]
    public async Task Zip_CreateEncryptedAes256_AndRoundTrip()
    {
        using var ws = new TempWorkspace();
        var file = ws.WriteFile("token.txt", "AES-256 ZIP created via KaloZip!");
        var archive = ws.PathOf("secure.zip");

        await _service.CreateAsync(archive, [file], new AddOptions
        {
            Format = ArchiveFormat.Zip,
            Compression = CompressionPreset.Normal,
            Password = "ZipSecret99!",
        });

        var (exitCode, output) = SevenZip.Run($"t -pZipSecret99! \"{archive}\"");
        Assert.True(exitCode == 0, $"7z t failed: {output}");

        var listing = await _service.ListAsync(archive, password: "ZipSecret99!");
        Assert.True(listing.IsEncrypted);

        var extractDir = ws.PathOf("out");
        await _service.ExtractAsync(archive, listing, null, new ExtractOptions
        {
            DestinationDirectory = extractDir,
            Password = "ZipSecret99!",
            Overwrite = OverwritePolicy.Overwrite,
        });
        Assert.Equal("AES-256 ZIP created via KaloZip!", File.ReadAllText(Path.Combine(extractDir, "token.txt"), Encoding.UTF8));
    }

    [SevenZipFact]
    public async Task Xz_CreateViaBridge_AndRoundTrip()
    {
        using var ws = new TempWorkspace();
        var file = ws.WriteFile("payload.txt", "XZ created via KaloZip bridge!");
        var archive = ws.PathOf("payload.txt.xz");

        await _service.CreateAsync(archive, [file], new AddOptions
        {
            Format = ArchiveFormat.Xz,
            Compression = CompressionPreset.Normal,
        });

        var (exitCode, output) = SevenZip.Run($"t \"{archive}\"");
        Assert.True(exitCode == 0, $"7z t failed: {output}");

        var listing = await _service.ListAsync(archive);
        Assert.Equal(ArchiveFormat.Xz, listing.Format);
        Assert.Single(listing.Entries);
    }

    [SevenZipFact]
    public async Task SplitVolume_CreateAndOpenExtract_RoundTrip()
    {
        using var ws = new TempWorkspace();
        var data = new byte[120 * 1024];
        Random.Shared.NextBytes(data);
        var file = ws.WriteBytes("random.bin", data);
        var archiveBase = ws.PathOf("parts.7z");

        await _service.CreateAsync(archiveBase, [file], new AddOptions
        {
            Format = ArchiveFormat.SevenZip,
            Compression = CompressionPreset.Store,
            VolumeSize = "50k",
        });

        var firstPart = archiveBase + ".001";
        Assert.True(File.Exists(firstPart));
        Assert.True(File.Exists(archiveBase + ".002"));

        var listing = await _service.ListAsync(firstPart);
        Assert.Contains(listing.Entries, e => e.Name == "random.bin");

        var test = await _service.TestAsync(firstPart);
        Assert.True(test.IsOk, string.Join("; ", test.Failures.Select(f => $"{f.Key}: {f.Error}")));

        var extractDir = ws.PathOf("split_out");
        await _service.ExtractAsync(firstPart, listing, null, new ExtractOptions
        {
            DestinationDirectory = extractDir,
            Overwrite = OverwritePolicy.Overwrite,
        });
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(extractDir, "random.bin")));
    }

    [Fact]
    public void GetSingleRootFolder_DetectsSingleRootAndRejectsUnsafe()
    {
        var single = new ArchiveListing
        {
            FilePath = "app.zip",
            Format = ArchiveFormat.Zip,
            Entries =
            [
                new ArchiveEntry { Key = "MyApp/readme.txt", Name = "readme.txt" },
                new ArchiveEntry { Key = "MyApp/bin/run.exe", Name = "run.exe" },
            ],
        };
        Assert.Equal("MyApp", ArchiveService.GetSingleRootFolder(single));

        var multi = new ArchiveListing
        {
            FilePath = "mixed.zip",
            Format = ArchiveFormat.Zip,
            Entries =
            [
                new ArchiveEntry { Key = "MyApp/readme.txt", Name = "readme.txt" },
                new ArchiveEntry { Key = "loose.txt", Name = "loose.txt" },
            ],
        };
        Assert.Null(ArchiveService.GetSingleRootFolder(multi));

        var traversal = new ArchiveListing
        {
            FilePath = "evil.zip",
            Format = ArchiveFormat.Zip,
            Entries =
            [
                new ArchiveEntry { Key = "../evil/payload.txt", Name = "payload.txt" },
            ],
        };
        Assert.Null(ArchiveService.GetSingleRootFolder(traversal));
    }

    [SevenZipFact]
    public async Task SevenZip_AddAndDeleteEntries_RoundTrip()
    {
        using var ws = new TempWorkspace();
        var f1 = ws.WriteFile("first.txt", "first 7z file");
        var f2 = ws.WriteFile("second.txt", "second 7z file");
        var archive = ws.PathOf("mutable.7z");

        await _service.CreateAsync(archive, [f1], new AddOptions
        {
            Format = ArchiveFormat.SevenZip,
            Compression = CompressionPreset.Normal,
            Solid = false,
        });

        await _service.AddEntriesAsync(archive, [f2]);
        var afterAdd = await _service.ListAsync(archive);
        Assert.Contains(afterAdd.Entries, e => e.Name == "first.txt");
        Assert.Contains(afterAdd.Entries, e => e.Name == "second.txt");

        await _service.DeleteEntriesAsync(archive, ["first.txt"]);
        var afterDel = await _service.ListAsync(archive);
        Assert.DoesNotContain(afterDel.Entries, e => e.Name == "first.txt");
        Assert.Contains(afterDel.Entries, e => e.Name == "second.txt");

        var test = await _service.TestAsync(archive);
        Assert.True(test.IsOk);
    }

    [SevenZipFact]
    public async Task MultiSelect_FilesAndFolders_CreateZipAnd7z_RoundTrip()
    {
        using var ws = new TempWorkspace();
        var f1 = ws.WriteFile("alpha.txt", "alpha content");
        var f2 = ws.WriteFile("beta.txt", "beta content");
        ws.WriteFile("folder/gamma.txt", "gamma content");
        var dir = ws.PathOf("src", "folder");

        string[] sources = [f1, f2, dir];

        // ZIP multi-file + folder
        var zip = ws.PathOf("multi.zip");
        await _service.CreateAsync(zip, sources, new AddOptions { Format = ArchiveFormat.Zip, Compression = CompressionPreset.Normal });
        var zipList = await _service.ListAsync(zip);
        Assert.Contains(zipList.Entries, e => e.Name == "alpha.txt");
        Assert.Contains(zipList.Entries, e => e.Name == "beta.txt");
        Assert.Contains(zipList.Entries, e => e.Key.EndsWith("gamma.txt", StringComparison.OrdinalIgnoreCase));
        Assert.True((await _service.TestAsync(zip)).IsOk);

        // 7Z multi-file + folder
        var seven = ws.PathOf("multi.7z");
        await _service.CreateAsync(seven, sources, new AddOptions { Format = ArchiveFormat.SevenZip, Compression = CompressionPreset.Normal });
        var sevenList = await _service.ListAsync(seven);
        Assert.Contains(sevenList.Entries, e => e.Name == "alpha.txt");
        Assert.Contains(sevenList.Entries, e => e.Name == "beta.txt");
        Assert.Contains(sevenList.Entries, e => e.Key.EndsWith("gamma.txt", StringComparison.OrdinalIgnoreCase));
        Assert.True((await _service.TestAsync(seven)).IsOk);
    }
}
