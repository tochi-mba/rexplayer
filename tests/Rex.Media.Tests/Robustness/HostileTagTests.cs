using System.Buffers.Binary;
using System.IO.Compression;
using Rex.Media.Containers.Tags;
using Rex.Media.Primitives;
using Rex.Media.TestKit;

namespace Rex.Media.Tests.Robustness;

/// <summary>ID3v2 tags built to overflow the stack or the memory of whoever reads them.</summary>
public sealed class HostileTagTests
{
    private static Id3v2Tag Read(byte[] tag) => Id3v2.Read(tag) ?? throw new InvalidOperationException("The tag did not read.");

    /// <summary>A chapter frame's body: its name, its times, then its sub-frames.</summary>
    private static byte[] ChapterBody(byte[] subFrames) => [.. "c"u8, 0, 0, 0, 0, 7, .. new byte[12], .. subFrames];

    private static byte[] Frame23(string id, byte[] body)
    {
        var frame = new byte[10 + body.Length];
        System.Text.Encoding.ASCII.GetBytes(id).CopyTo(frame, 0);
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(4), (uint)body.Length);
        body.CopyTo(frame, 10);
        return frame;
    }

    /// <summary>A picture frame of <paramref name="megabytes"/> of zeros, compressed to a few kilobytes.</summary>
    private static byte[] CompressedPicture(int megabytes)
    {
        var plain = (byte[])[0, .. "image/png"u8, 0, 3, 0, .. new byte[megabytes << 20]];
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(plain);
        }

        var size = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, (uint)plain.Length);
        return [.. size, .. packed.ToArray()];
    }

    [Fact]
    public void ChaptersNestedInsideChaptersAreNotFollowed()
    {
        // Each chapter held another, thousands deep: reading them one inside the other ran out of stack.
        var body = ChapterBody(Frame23("TIT2", [3, .. "Innermost"u8]));
        for (var depth = 0; depth < 8000; depth++)
        {
            body = ChapterBody([.. Frame23("TIT2", [3, .. "Outer"u8]), .. Frame23("CHAP", body)]);
        }

        var tag = Read(Id3Builder.V23().Frame("CHAP", body).Text("TIT2", "Still read").Build());

        var chapter = Assert.Single(tag.Chapters);
        Assert.Equal((MediaTime.FromSeconds(0.007), "Outer"), (chapter.Start, chapter.Title));
        Assert.Equal("Still read", tag.Metadata[MetadataKeys.Title]);
    }

    [Fact]
    public void ACompressedFrameThatUnpacksBeyondAnyTagIsSkippedAndTheRestStillRead()
    {
        var bomb = CompressedPicture(40);
        Assert.True(bomb.Length < 64 << 10);

        var tag = Read(Id3Builder.V23().Frame("APIC", bomb, 0x80).Text("TIT2", "Still read").Build());

        Assert.Empty(tag.Pictures);
        Assert.Equal("Still read", tag.Metadata[MetadataKeys.Title]);
    }

    [Fact]
    public void CompressedFramesShareOneAllowanceSoManySmallOnesCannotAddUp()
    {
        var picture = CompressedPicture(12);

        var tag = Read(Id3Builder.V23().Frame("APIC", picture, 0x80).Frame("APIC", picture, 0x80).Frame("APIC", picture, 0x80).Text("TIT2", "Still read").Build());

        Assert.Equal(2, tag.Pictures.Count);
        Assert.Equal("Still read", tag.Metadata[MetadataKeys.Title]);
    }
}
