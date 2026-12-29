using System.Buffers.Binary;

namespace KaloZip.Core.Zip;

/// <summary>
/// Small compatibility pass over ZIP files written by the managed writer.
/// Some tools (notably 7-Zip) validate header consistency strictly: a folder entry
/// must use the Store method in its local header and carry the DOS directory flag.
/// SharpCompress 1.0.0 writes "Deflate" in the local header of folder records, so we
/// normalise those records (and only those) right after writing, before the file is moved
/// into place. Read-only for every other part of the archive.
/// </summary>
internal static class ZipPostProcessor
{
    private const uint LocalHeaderSignature = 0x04034B50;
    private const uint CentralHeaderSignature = 0x02014B50;
    private const uint EocdSignature = 0x06054B50;
    private const uint Zip64EocdSignature = 0x06064B50;
    private const uint Zip64LocatorSignature = 0x07064B50;

    public static void FixDirectoryEntries(string zipPath)
    {
        using var stream = new FileStream(zipPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 64 * 1024, FileOptions.RandomAccess);
        if (stream.Length < 22)
        {
            return;
        }

        // EOCD is at the end, optionally followed by a comment (max 65535) and ZIP64 records before it.
        var tailLength = (int)Math.Min(stream.Length, 22 + 65535);
        var tail = new byte[tailLength];
        stream.Position = stream.Length - tailLength;
        stream.ReadExactly(tail);
        var eocdIndex = FindEocd(tail);
        if (eocdIndex < 0)
        {
            return;
        }

        var totalEntries = (ulong)BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(eocdIndex + 10));
        var centralSize = (ulong)BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(eocdIndex + 12));
        var centralOffset = (ulong)BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(eocdIndex + 16));

        if (totalEntries == 0xFFFF || centralSize == 0xFFFFFFFF || centralOffset == 0xFFFFFFFF)
        {
            if (!TryReadZip64(stream, tail, eocdIndex, ref totalEntries, ref centralSize, ref centralOffset))
            {
                return;
            }
        }

        if (centralOffset + centralSize > (ulong)stream.Length || centralOffset > int.MaxValue)
        {
            return;
        }

        var header = new byte[46];
        long position = (long)centralOffset;
        for (ulong i = 0; i < totalEntries; i++)
        {
            if (position + 46 > stream.Length)
            {
                return;
            }

            stream.Position = position;
            stream.ReadExactly(header);
            if (BinaryPrimitives.ReadUInt32LittleEndian(header) != CentralHeaderSignature)
            {
                return;
            }

            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(28));
            var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(30));
            var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(32));
            var externalAttributes = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(38));
            var localOffset = (ulong)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(42));

            if (nameLength == 0)
            {
                position += 46 + extraLength + commentLength;
                continue;
            }

            var nameBytes = new byte[nameLength];
            stream.ReadExactly(nameBytes);
            var isDirectory = nameBytes[^1] is (byte)'/' or (byte)'\\';

            if (isDirectory)
            {
                if (localOffset == 0xFFFFFFFF)
                {
                    // ZIP64: local header offset lives in the extra field (id 0x0001).
                    var extra = new byte[extraLength];
                    stream.ReadExactly(extra);
                    localOffset = ReadZip64LocalOffset(header, extra) ?? ulong.MaxValue;
                }

                if (localOffset != ulong.MaxValue)
                {
                    FixDirectoryEntry(stream, localOffset, nameBytes, position, externalAttributes);
                }
            }

            position += 46 + nameLength + extraLength + commentLength;
        }
    }

    private static void FixDirectoryEntry(FileStream stream, ulong localOffset, byte[] nameBytes, long centralPosition, uint externalAttributes)
    {
        if (localOffset > (ulong)stream.Length - 30)
        {
            return;
        }

        var local = new byte[30];
        stream.Position = (long)localOffset;
        stream.ReadExactly(local);
        if (BinaryPrimitives.ReadUInt32LittleEndian(local) != LocalHeaderSignature)
        {
            return;
        }

        var localNameLength = BinaryPrimitives.ReadUInt16LittleEndian(local.AsSpan(26));
        if (localNameLength != nameBytes.Length)
        {
            return;
        }

        var localName = new byte[localNameLength];
        stream.ReadExactly(localName);
        if (!localName.AsSpan().SequenceEqual(nameBytes))
        {
            return;
        }

        // Local header: compression method must be 0 (Store) for folder records.
        stream.Position = (long)localOffset + 8;
        stream.Write(new byte[] { 0, 0 });

        // Central directory: add the DOS directory attribute while keeping every other bit.
        var patchedAttributes = externalAttributes | 0x10u;
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, patchedAttributes);
        stream.Position = centralPosition + 38;
        stream.Write(buffer);
    }

    private static bool TryReadZip64(
        FileStream stream,
        byte[] tail,
        int eocdIndex,
        ref ulong totalEntries,
        ref ulong centralSize,
        ref ulong centralOffset)
    {
        if (eocdIndex < 20 || BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(eocdIndex - 20)) != Zip64LocatorSignature)
        {
            return false;
        }

        var zip64Offset = BinaryPrimitives.ReadUInt64LittleEndian(tail.AsSpan(eocdIndex - 20 + 8));
        if (zip64Offset > (ulong)stream.Length - 56)
        {
            return false;
        }

        Span<byte> record = stackalloc byte[56];
        stream.Position = (long)zip64Offset;
        stream.ReadExactly(record);
        if (BinaryPrimitives.ReadUInt32LittleEndian(record) != Zip64EocdSignature)
        {
            return false;
        }

        totalEntries = BinaryPrimitives.ReadUInt64LittleEndian(record[32..]);
        centralSize = BinaryPrimitives.ReadUInt64LittleEndian(record[40..]);
        centralOffset = BinaryPrimitives.ReadUInt64LittleEndian(record[48..]);
        return true;
    }

    private static ulong? ReadZip64LocalOffset(byte[] centralHeader, byte[] extra)
    {
        var uncompressed32 = BinaryPrimitives.ReadUInt32LittleEndian(centralHeader.AsSpan(24));
        var compressed32 = BinaryPrimitives.ReadUInt32LittleEndian(centralHeader.AsSpan(20));
        var index = 0;
        while (index + 4 <= extra.Length)
        {
            var id = BinaryPrimitives.ReadUInt16LittleEndian(extra.AsSpan(index));
            var size = BinaryPrimitives.ReadUInt16LittleEndian(extra.AsSpan(index + 2));
            var dataStart = index + 4;
            if (dataStart + size > extra.Length)
            {
                return null;
            }

            if (id == 0x0001)
            {
                var cursor = dataStart;
                if (uncompressed32 == 0xFFFFFFFF)
                {
                    cursor += 8;
                }

                if (compressed32 == 0xFFFFFFFF)
                {
                    cursor += 8;
                }

                if (cursor + 8 <= dataStart + size)
                {
                    return BinaryPrimitives.ReadUInt64LittleEndian(extra.AsSpan(cursor));
                }

                return null;
            }

            index = dataStart + size;
        }

        return null;
    }

    private static int FindEocd(byte[] tail)
    {
        for (var i = tail.Length - 22; i >= 0; i--)
        {
            if (tail[i] == 0x50 && tail[i + 1] == 0x4B && tail[i + 2] == 0x05 && tail[i + 3] == 0x06)
            {
                var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(i + 20));
                if (i + 22 + commentLength == tail.Length)
                {
                    return i;
                }
            }
        }

        return -1;
    }
}
