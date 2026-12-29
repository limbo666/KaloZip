using System.Text;
using KaloZip.Core;
using KaloZip.Core.Models;
using SharpCompress.Compressors.Deflate;
using SharpCompress.Writers.Zip;

namespace KaloZip.Tests;

public class ZipArchiveServiceTests
{
    private static readonly ArchiveService Service = new();

    private static AddOptions Zip(CompressionPreset preset = CompressionPreset.Normal, string? comment = null) => new()
    {
        Format = ArchiveFormat.Zip,
        Compression = preset,
        Comment = comment,
    };

    private static ExtractOptions ExtractTo(string destination, OverwritePolicy policy = OverwritePolicy.Overwrite, string? password = null) => new()
    {
        DestinationDirectory = destination,
        Overwrite = policy,
        Password = password,
    };

    // -----------------------------------------------------------------
    // Create / list / extract round-trip
    // -----------------------------------------------------------------

    [Fact]
    public async Task Create_List_Test_Extract_RoundTrip()
    {
        using var ws = new TempWorkspace();
        var docs = ws.PathOf("src", "docs");
        ws.WriteFile("docs/readme.txt", "Hello KaloZip! " + new string('a', 5000));
        ws.WriteFile("docs/nested/notes.txt", "Nested notes — ünïcode ✓");
        ws.WriteFile("docs/nested/数据.txt", "你好，世界");
        ws.WriteBytes("docs/empty.bin", Array.Empty<byte>());
        ws.WriteBytes("docs/random.bin", MakeDeterministicBytes(200_000));
        Directory.CreateDirectory(ws.PathOf("src", "docs", "empty-folder"));
        var looseFile = ws.WriteFile("single.txt", "A single file source");

        var archivePath = ws.PathOf("out", "bundle.zip");
        var progressEvents = new List<OperationProgress>();
        var progress = new SyncProgress<OperationProgress>(progressEvents.Add);

        await Service.CreateAsync(archivePath, new[] { docs, looseFile }, Zip(comment: "KaloZip test archive"), progress);

        Assert.True(File.Exists(archivePath));
        Assert.NotEmpty(progressEvents);
        for (var i = 1; i < progressEvents.Count; i++)
        {
            Assert.True(progressEvents[i].BytesDone >= progressEvents[i - 1].BytesDone, "Progress must be monotonic.");
        }

        var finalProgress = progressEvents[^1];
        Assert.Equal(finalProgress.BytesTotal, finalProgress.BytesDone);
        Assert.Equal(finalProgress.ItemsTotal, finalProgress.ItemsDone);
        Assert.Equal(100, finalProgress.Percent);

        var listing = await Service.ListAsync(archivePath);
        Assert.Equal(ArchiveFormat.Zip, listing.Format);
        Assert.Equal("KaloZip test archive", listing.Comment);
        Assert.False(listing.IsEncrypted);

        var keys = listing.Entries.Select(e => e.Key).ToList();
        Assert.Contains("docs/readme.txt", keys);
        Assert.Contains("docs/nested/notes.txt", keys);
        Assert.Contains("docs/nested/数据.txt", keys);
        Assert.Contains("docs/empty.bin", keys);
        Assert.Contains("docs/random.bin", keys);
        Assert.Contains("single.txt", keys);

        // Folder records (explicit, including the empty folder) are preserved.
        var nestedFolder = listing.Entries.Single(e => e.Key == "docs/nested" && e.IsDirectory);
        Assert.True(nestedFolder.HasExplicitEntry);
        Assert.Contains(listing.Entries, e => e.Key == "docs/empty-folder" && e.IsDirectory);
        Assert.DoesNotContain(listing.Entries, e => e.Key.EndsWith("//", StringComparison.Ordinal));

        // Metadata sanity.
        var readme = listing.Entries.Single(e => e.Key == "docs/readme.txt");
        var readmePath = ws.PathOf("src", "docs", "readme.txt");
        Assert.Equal(new FileInfo(readmePath).Length, readme.Size);
        Assert.Equal(Crc32.ComputeFile(readmePath), readme.Crc32);
        Assert.Equal("Deflate", readme.Method);
        Assert.NotNull(readme.LastModified);
        Assert.True(readme.CompressedSize < readme.Size);
        Assert.Equal(listing.Entries.Where(e => !e.IsDirectory).Sum(e => e.Size), listing.TotalUncompressedSize);
        Assert.Equal(listing.Entries.Count(e => !e.IsDirectory), listing.FileCount);

        // Integrity test passes.
        var test = await Service.TestAsync(archivePath);
        Assert.True(test.IsOk);
        Assert.Equal(listing.FileCount, test.FilesTested);
        Assert.Equal(listing.TotalUncompressedSize, test.BytesTested);

        // Extraction restores every file, including unicode names.
        var destination = ws.PathOf("extracted");
        var extract = await Service.ExtractAsync(archivePath, listing, null, ExtractTo(destination));
        Assert.Equal(listing.FileCount, extract.FilesExtracted);
        Assert.Equal(0, extract.FilesSkipped);
        Assert.Equal(listing.TotalUncompressedSize, extract.BytesWritten);

        Assert.Equal("Hello KaloZip! " + new string('a', 5000), File.ReadAllText(ws.PathOf("extracted", "docs", "readme.txt")));
        Assert.Equal("Nested notes — ünïcode ✓", File.ReadAllText(ws.PathOf("extracted", "docs", "nested", "notes.txt"), Encoding.UTF8));
        Assert.Equal("你好，世界", File.ReadAllText(ws.PathOf("extracted", "docs", "nested", "数据.txt"), Encoding.UTF8));
        Assert.Equal(0, new FileInfo(ws.PathOf("extracted", "docs", "empty.bin")).Length);
        Assert.Equal(File.ReadAllBytes(ws.PathOf("src", "docs", "random.bin")), File.ReadAllBytes(ws.PathOf("extracted", "docs", "random.bin")));
        Assert.Equal("A single file source", File.ReadAllText(ws.PathOf("extracted", "single.txt")));
        Assert.True(Directory.Exists(ws.PathOf("extracted", "docs", "empty-folder")));
    }

    [SevenZipFact]
    public async Task ArchiveCreatedByKaloZip_IsValidFor7Zip_AndViceVersa()
    {
        using var ws = new TempWorkspace();
        var folder = ws.PathOf("src", "Project");
        ws.WriteFile("Project/app.txt", new string('x', 10_000));
        ws.WriteFile("Project/sub/main.cs", "class Program { static void Main() { } }");
        ws.WriteFile("Project/sub/unicode-ü.txt", "data");
        var archive = ws.PathOf("ours.zip");
        await Service.CreateAsync(archive, new[] { folder }, Zip(comment: "made by KaloZip"));

        var (exitCode, output) = SevenZip.Run($"t \"{archive}\"");
        Assert.True(exitCode == 0, output);

        // 7-Zip creates a ZIP with folders + deflate; KaloZip must read and extract it.
        var sourceDir = ws.PathOf("src", "Project");
        var sevenZipArchive = ws.PathOf("theirs.zip");
        var (createCode, createOutput) = SevenZip.Run($"a -tzip -mx=7 \"{sevenZipArchive}\" \"{sourceDir}\"", ws.Root);
        Assert.True(createCode == 0, createOutput);

        var listing = await Service.ListAsync(sevenZipArchive);
        Assert.True(listing.FileCount >= 3, string.Join(", ", listing.Entries.Select(e => e.Key)));
        Assert.True((await Service.TestAsync(sevenZipArchive)).IsOk);

        var destination = ws.PathOf("from7zip");
        var result = await Service.ExtractAsync(sevenZipArchive, listing, null, ExtractTo(destination));
        Assert.Equal(listing.FileCount, result.FilesExtracted);
        var extracted = Directory.GetFiles(destination, "app.txt", SearchOption.AllDirectories);
        Assert.Single(extracted);
        Assert.Equal(new string('x', 10_000), File.ReadAllText(extracted[0]));
    }

    // -----------------------------------------------------------------
    // Compression presets
    // -----------------------------------------------------------------

    [Theory]
    [InlineData(CompressionPreset.Store)]
    [InlineData(CompressionPreset.Fast)]
    [InlineData(CompressionPreset.Normal)]
    [InlineData(CompressionPreset.Maximum)]
    public async Task Create_WithEveryPreset_ExtractsIdentically(CompressionPreset preset)
    {
        using var ws = new TempWorkspace();
        var text = string.Concat(Enumerable.Repeat("The quick brown fox jumps over the lazy dog. 0123456789\n", 2000));
        var source = ws.WriteFile("sample.txt", text);
        var archive = ws.PathOf($"preset-{preset}.zip");

        await Service.CreateAsync(archive, new[] { source }, Zip(preset));
        var listing = await Service.ListAsync(archive);
        var entry = listing.Entries.Single(e => e.Key == "sample.txt");

        if (preset == CompressionPreset.Store)
        {
            Assert.Equal(entry.Size, entry.CompressedSize);
            Assert.Equal("Store", entry.Method);
        }
        else
        {
            Assert.True(entry.CompressedSize < entry.Size / 2, $"{preset}: compressed size {entry.CompressedSize} vs {entry.Size}");
        }

        var destination = ws.PathOf("out");
        await Service.ExtractAsync(archive, listing, null, ExtractTo(destination));
        Assert.Equal(text, File.ReadAllText(ws.PathOf("out", "sample.txt")));
        Assert.True((await Service.TestAsync(archive)).IsOk);
    }

    // -----------------------------------------------------------------
    // Overwrite policies
    // -----------------------------------------------------------------

    [Fact]
    public async Task Extract_OverwritePolicies_BehaveAsExpected()
    {
        using var ws = new TempWorkspace();
        var source = ws.WriteFile("file.txt", "new content");
        var archive = ws.PathOf("conflict.zip");
        await Service.CreateAsync(archive, new[] { source }, Zip());
        var listing = await Service.ListAsync(archive);

        string Prepare(string folder, string existing)
        {
            var destination = ws.PathOf(folder);
            Directory.CreateDirectory(destination);
            File.WriteAllText(Path.Combine(destination, "file.txt"), existing);
            return destination;
        }

        // Skip
        var skipDest = Prepare("skip", "old");
        var skip = await Service.ExtractAsync(archive, listing, null, ExtractTo(skipDest, OverwritePolicy.Skip));
        Assert.Equal(0, skip.FilesExtracted);
        Assert.Equal(1, skip.FilesSkipped);
        Assert.Equal("old", File.ReadAllText(Path.Combine(skipDest, "file.txt")));

        // Overwrite
        var overwriteDest = Prepare("overwrite", "old");
        var overwrite = await Service.ExtractAsync(archive, listing, null, ExtractTo(overwriteDest, OverwritePolicy.Overwrite));
        Assert.Equal(1, overwrite.FilesExtracted);
        Assert.Equal("new content", File.ReadAllText(Path.Combine(overwriteDest, "file.txt")));

        // AutoRename
        var renameDest = Prepare("rename", "old");
        var rename = await Service.ExtractAsync(archive, listing, null, ExtractTo(renameDest, OverwritePolicy.AutoRename));
        Assert.Equal(1, rename.FilesExtracted);
        Assert.Equal("old", File.ReadAllText(Path.Combine(renameDest, "file.txt")));
        Assert.Equal("new content", File.ReadAllText(Path.Combine(renameDest, "file_1.txt")));

        // AutoRename twice → _2
        await Service.ExtractAsync(archive, listing, null, ExtractTo(renameDest, OverwritePolicy.AutoRename));
        Assert.True(File.Exists(Path.Combine(renameDest, "file_2.txt")));

        // Ask → resolver decides per conflict
        var askDest = Prepare("ask", "old");
        var asked = new List<string>();
        var options = new ExtractOptions
        {
            DestinationDirectory = askDest,
            Overwrite = OverwritePolicy.Ask,
            ResolveConflict = path =>
            {
                asked.Add(path);
                return ConflictDecision.AutoRename;
            },
        };
        var ask = await Service.ExtractAsync(archive, listing, null, options);
        Assert.Single(asked);
        Assert.Equal(Path.Combine(askDest, "file.txt"), asked[0]);
        Assert.Equal(1, ask.FilesExtracted);
        Assert.True(File.Exists(Path.Combine(askDest, "file_1.txt")));

        // Ask → Cancel aborts with OperationCanceledException
        var cancelOptions = new ExtractOptions
        {
            DestinationDirectory = askDest,
            Overwrite = OverwritePolicy.Ask,
            ResolveConflict = _ => ConflictDecision.Cancel,
        };
        await Assert.ThrowsAsync<OperationCanceledException>(() => Service.ExtractAsync(archive, listing, null, cancelOptions));
    }

    [Fact]
    public async Task Extract_SelectedEntries_OnlyExtractsSelection()
    {
        using var ws = new TempWorkspace();
        var folder = ws.PathOf("src", "album");
        ws.WriteFile("album/keep.txt", "keep");
        ws.WriteFile("album/2026/a.txt", "a");
        ws.WriteFile("album/2026/b.txt", "b");
        ws.WriteFile("album/2025/c.txt", "c");
        var archive = ws.PathOf("album.zip");
        await Service.CreateAsync(archive, new[] { folder }, Zip());
        var listing = await Service.ListAsync(archive);

        // Selecting a folder key extracts the whole subtree.
        var destination = ws.PathOf("extracted");
        var result = await Service.ExtractAsync(archive, listing, new[] { "album/2026" }, ExtractTo(destination));
        Assert.Equal(2, result.FilesExtracted);
        Assert.True(File.Exists(ws.PathOf("extracted", "album", "2026", "a.txt")));
        Assert.True(File.Exists(ws.PathOf("extracted", "album", "2026", "b.txt")));
        Assert.False(File.Exists(ws.PathOf("extracted", "album", "keep.txt")));

        // Selecting single files works too.
        var destination2 = ws.PathOf("extracted2");
        var result2 = await Service.ExtractAsync(archive, listing, new[] { "album/keep.txt", "album/2025/c.txt" }, ExtractTo(destination2));
        Assert.Equal(2, result2.FilesExtracted);
        Assert.True(File.Exists(ws.PathOf("extracted2", "album", "keep.txt")));
        Assert.True(File.Exists(ws.PathOf("extracted2", "album", "2025", "c.txt")));
        Assert.False(Directory.Exists(ws.PathOf("extracted2", "album", "2026")));
    }

    // -----------------------------------------------------------------
    // Delete / rename / comment
    // -----------------------------------------------------------------

    [Fact]
    public async Task Delete_Rename_And_Comment_RebuildArchiveCorrectly()
    {
        using var ws = new TempWorkspace();
        var folder = ws.PathOf("src", "tree");
        ws.WriteFile("tree/one.txt", "one");
        ws.WriteFile("tree/two.txt", "two");
        ws.WriteFile("tree/sub/three.txt", "three");
        ws.WriteFile("tree/sub/deep/four.txt", "four");
        var archive = ws.PathOf("edit.zip");
        await Service.CreateAsync(archive, new[] { folder }, Zip());

        // Delete a single file.
        await Service.DeleteEntriesAsync(archive, new[] { "tree/one.txt" });
        var listing = await Service.ListAsync(archive);
        Assert.DoesNotContain(listing.Entries, e => e.Key == "tree/one.txt");
        Assert.Contains(listing.Entries, e => e.Key == "tree/two.txt");
        Assert.True((await Service.TestAsync(archive)).IsOk);

        // Delete a folder → its whole subtree disappears.
        await Service.DeleteEntriesAsync(archive, new[] { "tree/sub" });
        listing = await Service.ListAsync(archive);
        Assert.DoesNotContain(listing.Entries, e => e.Key.StartsWith("tree/sub", StringComparison.Ordinal));
        Assert.Contains(listing.Entries, e => e.Key == "tree/two.txt");

        // Rename a file.
        await Service.RenameEntryAsync(archive, "tree/two.txt", "tree/second.txt");
        listing = await Service.ListAsync(archive);
        Assert.Contains(listing.Entries, e => e.Key == "tree/second.txt");
        Assert.DoesNotContain(listing.Entries, e => e.Key == "tree/two.txt");

        // Rename a folder → all children move with it.
        ws.WriteFile("tree/extra.txt", "extra");
        var archive2 = ws.PathOf("edit2.zip");
        await Service.CreateAsync(archive2, new[] { folder }, Zip());
        await Service.RenameEntryAsync(archive2, "tree/sub", "tree/renamed");
        listing = await Service.ListAsync(archive2);
        Assert.DoesNotContain(listing.Entries, e => e.Key.StartsWith("tree/sub", StringComparison.Ordinal));
        Assert.Contains(listing.Entries, e => e.Key == "tree/renamed/deep/four.txt");
        Assert.Contains(listing.Entries, e => e.Key == "tree/renamed" && e.IsDirectory);

        // Rename collision is rejected with a friendly error.
        var collision = await Assert.ThrowsAsync<ArchiveException>(() => Service.RenameEntryAsync(archive2, "tree/extra.txt", "tree/one.txt"));
        Assert.Contains("already exists", collision.Message);

        // Set + clear comment.
        await Service.SetCommentAsync(archive2, "Release build\nDo not edit");
        listing = await Service.ListAsync(archive2);
        Assert.Equal("Release build\nDo not edit", listing.Comment);
        await Service.SetCommentAsync(archive2, "");
        Assert.Null((await Service.ListAsync(archive2)).Comment);

        // Content survives all edits.
        var destination = ws.PathOf("edited-out");
        await Service.ExtractAllAsync(archive2, ExtractTo(destination));
        Assert.Equal("four", File.ReadAllText(ws.PathOf("edited-out", "tree", "renamed", "deep", "four.txt")));
        Assert.Equal("three", File.ReadAllText(ws.PathOf("edited-out", "tree", "renamed", "three.txt")));
    }

    // -----------------------------------------------------------------
    // Corruption and passwords
    // -----------------------------------------------------------------

    [Fact]
    public async Task CorruptedEntry_FailsTest_AndExtractionThrowsFriendlyError()
    {
        using var ws = new TempWorkspace();
        var marker = "KALOZIP-CORRUPTION-TARGET-0123456789";
        var content = string.Concat(Enumerable.Repeat(marker, 2000));
        var source = ws.WriteFile("victim.txt", content);
        ws.WriteFile("healthy.txt", "fine");
        var archive = ws.PathOf("corrupt.zip");
        await Service.CreateAsync(archive, new[] { source, ws.PathOf("src", "healthy.txt") }, Zip(CompressionPreset.Store));

        // Flip one byte inside the stored data of victim.txt.
        var bytes = File.ReadAllBytes(archive);
        var pattern = Encoding.ASCII.GetBytes(marker);
        var index = IndexOf(bytes, pattern, pattern.Length * 5);
        Assert.True(index > 0, "Stored data of victim.txt should be findable in the archive.");
        bytes[index + 3] ^= 0xFF;
        File.WriteAllBytes(archive, bytes);

        var listing = await Service.ListAsync(archive);
        var test = await Service.TestAsync(archive);
        Assert.False(test.IsOk);
        var failure = Assert.Single(test.Failures);
        Assert.Equal("victim.txt", failure.Key);
        Assert.Equal(1, test.FilesTested); // healthy.txt still passes

        var destination = ws.PathOf("out");
        var ex = await Assert.ThrowsAsync<ArchiveException>(() =>
            Service.ExtractAsync(archive, listing, null, ExtractTo(destination)));
        Assert.Contains("damaged", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(ws.PathOf("out", "victim.txt")), "A failed extraction must not leave a partial file behind.");
    }

    [SevenZipFact]
    public async Task EncryptedZip_RequiresCorrectPassword()
    {
        using var ws = new TempWorkspace();
        ws.WriteFile("secret.txt", "top secret payload");
        var sourceDir = ws.PathOf("src");

        foreach (var (method, fileName) in new[] { ("ZipCrypto", "zipcrypto.zip"), ("AES256", "aes256.zip") })
        {
            var archive = ws.PathOf(fileName);
            var (code, output) = SevenZip.Run($"a -tzip -psecret -mem={method} \"{archive}\" \"{Path.Combine(sourceDir, "secret.txt")}\"", ws.Root);
            Assert.True(code == 0, output);

            var listing = await Service.ListAsync(archive);
            Assert.True(listing.IsEncrypted, $"{method}: archive should be flagged as encrypted.");
            Assert.Contains(listing.Entries, e => e.Key == "secret.txt" && e.IsEncrypted);

            // Missing password → friendly message.
            var missing = await Assert.ThrowsAsync<ArchiveException>(() =>
                Service.ExtractAsync(archive, listing, null, ExtractTo(ws.PathOf(method + "-missing"))));
            Assert.Contains("password", missing.Message, StringComparison.OrdinalIgnoreCase);

            // Wrong password → friendly message, nothing extracted.
            var wrong = await Assert.ThrowsAsync<ArchiveException>(() =>
                Service.ExtractAsync(archive, listing, null, ExtractTo(ws.PathOf(method + "-wrong"), password: "wrong")));
            Assert.Contains("password", wrong.Message, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(ws.PathOf(method + "-wrong", "secret.txt")));

            // Wrong password on Test → friendly message.
            var wrongTest = await Assert.ThrowsAsync<ArchiveException>(() => Service.TestAsync(archive, "wrong"));
            Assert.Contains("password", wrongTest.Message, StringComparison.OrdinalIgnoreCase);

            // Correct password → works and passes integrity test.
            var destination = ws.PathOf(method + "-ok");
            var result = await Service.ExtractAsync(archive, listing, null, ExtractTo(destination, password: "secret"));
            Assert.Equal(1, result.FilesExtracted);
            Assert.Equal("top secret payload", File.ReadAllText(Path.Combine(destination, "secret.txt")));
            Assert.True((await Service.TestAsync(archive, "secret")).IsOk);
        }
    }

    // -----------------------------------------------------------------
    // Zip-slip / unsafe names
    // -----------------------------------------------------------------

    [Fact]
    public async Task MaliciousEntryPaths_NeverEscapeDestination()
    {
        using var ws = new TempWorkspace();
        var archive = ws.PathOf("evil.zip");

        // SharpCompress' writer is used directly so the archive really contains traversal names.
        using (var stream = File.Create(archive))
        using (var writer = new ZipWriter(stream, new ZipWriterOptions(SharpCompress.Common.CompressionType.Deflate, CompressionLevel.Level5)))
        {
            foreach (var name in new[] { "../escape.txt", "ok/../../escape2.txt", "..\\escape3.txt", "safe/fine.txt", "/absolute.txt", "C:/evil.txt", "aux.txt" })
            {
                using var data = new MemoryStream(Encoding.UTF8.GetBytes("payload for " + name));
                writer.Write(name, data, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Local));
            }
        }

        var listing = await Service.ListAsync(archive);
        Assert.True(listing.FileCount >= 4, string.Join(", ", listing.Entries.Select(e => e.Key)));

        var destination = ws.PathOf("a", "b", "dest");
        var result = await Service.ExtractAsync(archive, listing, null, ExtractTo(destination));

        // Only the two safe entries are written.
        Assert.Equal("payload for safe/fine.txt", File.ReadAllText(ws.PathOf("a", "b", "dest", "safe", "fine.txt")));
        Assert.Equal("payload for /absolute.txt", File.ReadAllText(ws.PathOf("a", "b", "dest", "absolute.txt")));
        Assert.True(result.FilesExtracted >= 2);

        // Nothing escaped the destination folder.
        Assert.False(File.Exists(ws.PathOf("a", "b", "escape.txt")));
        Assert.False(File.Exists(ws.PathOf("a", "escape2.txt")));
        Assert.False(File.Exists(ws.PathOf("a", "b", "escape3.txt")));
        Assert.False(File.Exists(ws.PathOf("src", "escape.txt")));
        Assert.False(File.Exists(@"C:\evil.txt"));

        var allFiles = Directory.GetFiles(ws.Root, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(ws.Root, p).Replace('\\', '/'))
            .ToList();
        Assert.DoesNotContain(allFiles, p => p.Contains("escape", StringComparison.OrdinalIgnoreCase));
    }

    // -----------------------------------------------------------------
    // Progress and cancellation
    // -----------------------------------------------------------------

    [Fact]
    public async Task Extraction_ReportsProgress_And_CancellationStopsAndCleansUp()
    {
        using var ws = new TempWorkspace();
        var payload = MakeDeterministicBytes(3_000_000);
        ws.WriteBytes("big.bin", payload);
        ws.WriteFile("small.txt", "small");
        var archive = ws.PathOf("cancel.zip");
        await Service.CreateAsync(archive, new[] { ws.PathOf("src") }, Zip(CompressionPreset.Fast));
        var listing = await Service.ListAsync(archive);

        // Full extraction with progress.
        var events = new List<OperationProgress>();
        var full = await Service.ExtractAsync(archive, listing, null, ExtractTo(ws.PathOf("full")), new SyncProgress<OperationProgress>(events.Add));
        Assert.Equal(2, full.FilesExtracted);
        Assert.NotEmpty(events);
        Assert.True(events[^1].Percent is >= 99.9 and <= 100.0);
        Assert.True(events.Select(e => e.BytesDone).Distinct().Count() > 1);
        for (var i = 1; i < events.Count; i++)
        {
            Assert.True(events[i].BytesDone >= events[i - 1].BytesDone);
            Assert.True(events[i].ItemsDone >= events[i - 1].ItemsDone);
        }

        // Cancel as soon as the first entry (big.bin, sorted first) has been reported as finished.
        using var cts = new CancellationTokenSource();
        var destination = ws.PathOf("cancelled");
        var cancelProgress = new SyncProgress<OperationProgress>(p =>
        {
            if (p.ItemsDone >= 1)
            {
                cts.Cancel();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Service.ExtractAsync(archive, listing, null, ExtractTo(destination), cancelProgress, cts.Token));

        // big.bin finished before the cancel request arrived; the next entry must not be started.
        Assert.True(cts.IsCancellationRequested);
        Assert.True(File.Exists(Path.Combine(destination, "src", "big.bin")));
        Assert.Equal(payload, File.ReadAllBytes(Path.Combine(destination, "src", "big.bin")));
        Assert.False(File.Exists(Path.Combine(destination, "src", "small.txt")), "Entries after the cancelled one must not be extracted.");
        Assert.DoesNotContain(Directory.GetFiles(ws.Root, "*", SearchOption.AllDirectories), f => f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Create_Cancelled_LeavesNoArchiveOrTempFile()
    {
        using var ws = new TempWorkspace();
        ws.WriteBytes("big.bin", MakeDeterministicBytes(4_000_000));
        var archive = ws.PathOf("out", "cancelled.zip");
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress<OperationProgress>(p =>
        {
            if (p.BytesDone > 0)
            {
                cts.Cancel();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Service.CreateAsync(archive, new[] { ws.PathOf("src") }, Zip(), progress, cts.Token));

        Assert.False(File.Exists(archive));
        if (Directory.Exists(ws.PathOf("out")))
        {
            Assert.Empty(Directory.GetFiles(ws.PathOf("out")));
        }
    }

    // -----------------------------------------------------------------
    // Validation and error messages
    // -----------------------------------------------------------------

    [Fact]
    public async Task InvalidInputs_ProduceFriendlyErrors()
    {
        using var ws = new TempWorkspace();

        // Missing archive.
        var missing = await Assert.ThrowsAsync<ArchiveException>(() => Service.ListAsync(ws.PathOf("nope.zip")));
        Assert.Contains("can't find", missing.Message);

        // A text file that pretends to be a zip.
        var fake = ws.PathOf("fake.zip");
        File.WriteAllText(fake, "this is definitely not a zip archive");
        var fakeEx = await Assert.ThrowsAsync<ArchiveException>(() => Service.ListAsync(fake));
        Assert.Contains("damaged", fakeEx.Message, StringComparison.OrdinalIgnoreCase);

        // A fake RAR5 file: detected accurately and produces a friendly damaged/unsupported error.
        var rar = ws.PathOf("real.rar");
        File.WriteAllBytes(rar, new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x01, 0x00, 1, 2, 3, 4 });
        Assert.Equal(ArchiveFormat.Rar5, await ArchiveService.DetectFormatAsync(rar));
        var rarEx = await Assert.ThrowsAsync<ArchiveException>(() => Service.ListAsync(rar));
        Assert.Contains("damaged", rarEx.Message, StringComparison.OrdinalIgnoreCase);

        // Unknown binary → unknown format message.
        var unknown = ws.PathOf("data.bin");
        File.WriteAllBytes(unknown, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        var unknownEx = await Assert.ThrowsAsync<ArchiveException>(() => Service.ListAsync(unknown));
        Assert.Contains("doesn't look like an archive", unknownEx.Message);

        // Nothing to archive.
        var empty = await Assert.ThrowsAsync<ArchiveException>(() => Service.CreateAsync(ws.PathOf("empty.zip"), Array.Empty<string>(), Zip()));
        Assert.Contains("nothing to archive", empty.Message, StringComparison.OrdinalIgnoreCase);

        // Missing source.
        var noSource = await Assert.ThrowsAsync<ArchiveException>(() => Service.CreateAsync(ws.PathOf("x.zip"), new[] { ws.PathOf("ghost.txt") }, Zip()));
        Assert.Contains("can't find", noSource.Message);

        // Archive placed inside a folder it is archiving (infinite recursion guard).
        Directory.CreateDirectory(ws.PathOf("folder"));
        ws.WriteFile("folder/a.txt", "a");
        var inside = await Assert.ThrowsAsync<ArchiveException>(() => Service.CreateAsync(ws.PathOf("folder", "self.zip"), new[] { ws.PathOf("folder") }, Zip()));
        Assert.Contains("inside a folder", inside.Message);

        // Creating formats that aren't supported yet.
        var notYet = await Assert.ThrowsAsync<ArchiveException>(() => Service.CreateAsync(ws.PathOf("x.rar"), new[] { fake }, new AddOptions { Format = ArchiveFormat.Rar }));
        Assert.Contains("supported yet", notYet.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SourcesWithSameName_AreDisambiguated()
    {
        using var ws = new TempWorkspace();
        var a = ws.WriteFile("a/report.txt", "from a");
        var b = ws.WriteFile("b/report.txt", "from b");
        var archive = ws.PathOf("dupes.zip");
        await Service.CreateAsync(archive, new[] { a, b }, Zip());

        var listing = await Service.ListAsync(archive);
        var keys = listing.Entries.Select(e => e.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "report.txt", "report_2.txt" }, keys);

        var destination = ws.PathOf("out");
        await Service.ExtractAsync(archive, listing, null, ExtractTo(destination));
        Assert.Equal("from a", File.ReadAllText(ws.PathOf("out", "report.txt")));
        Assert.Equal("from b", File.ReadAllText(ws.PathOf("out", "report_2.txt")));
    }

    // -----------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------

    private static byte[] MakeDeterministicBytes(int length)
    {
        var bytes = new byte[length];
        var rng = new Random(12345);
        rng.NextBytes(bytes);
        return bytes;
    }

    private static int IndexOf(byte[] haystack, byte[] needle, int startIndex)
    {
        for (var i = startIndex; i <= haystack.Length - needle.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return i;
            }
        }

        return -1;
    }
}
