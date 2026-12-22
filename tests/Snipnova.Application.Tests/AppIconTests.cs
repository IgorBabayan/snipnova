using System.Buffers.Binary;
using System.Reflection.PortableExecutable;
using System.Text;
using SkiaSharp;

namespace Snipnova.Application.Tests;

/// <summary>The icon Windows shows in the taskbar, read from the built application itself.</summary>
public class AppIconTests
{
    private const int GroupIconResource = 14;

    private static readonly string AppPath = Path.Combine(AppContext.BaseDirectory, "Snipnova.dll");
    private static readonly string IconPath = Path.Combine(AppContext.BaseDirectory, "Snipnova.ico");

    /// <summary>The frames of an .ico: the size from the directory and the image data.</summary>
    private static List<(int Size, byte[] Data)> ReadFrames(byte[] ico)
    {
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(ico));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(2)));
        var frames = new List<(int, byte[])>();
        for (var i = 0; i < BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(4)); i++)
        {
            var entry = ico.AsSpan(6 + i * 16, 16);
            var length = BinaryPrimitives.ReadInt32LittleEndian(entry[8..]);
            var offset = BinaryPrimitives.ReadInt32LittleEndian(entry[12..]);
            frames.Add((entry[0] == 0 ? 256 : entry[0], ico.AsSpan(offset, length).ToArray()));
        }

        return frames;
    }

    [Fact]
    public void The_application_has_an_embedded_icon()
    {
        using var pe = new PEReader(File.OpenRead(AppPath));
        var directory = pe.PEHeaders.PEHeader!.ResourceTableDirectory;
        Assert.NotEqual(0, directory.Size);

        // The root of the resource tree lists the resource types: named ones first, then those with a number.
        var root = pe.GetSectionData(directory.RelativeVirtualAddress).GetReader();
        root.Offset = 12;
        var entries = root.ReadUInt16() + root.ReadUInt16();
        var types = new List<uint>();
        for (var i = 0; i < entries; i++)
        {
            types.Add(root.ReadUInt32());
            root.ReadUInt32();
        }

        Assert.Contains((uint)GroupIconResource, types);
    }

    [Fact]
    public void The_icon_of_the_windows_is_shipped_as_a_resource() =>
        // The path AppIcon opens; the index of the Avalonia resources holds it as plain text.
        Assert.True(File.ReadAllBytes(AppPath).AsSpan().IndexOf("/Assets/Snipnova.ico"u8) >= 0);

    [Theory]
    [InlineData(16)] // title bar and tray at 100 %, 125 %, 150 % and 200 %
    [InlineData(20)]
    [InlineData(24)] // also the taskbar, at 100 %
    [InlineData(32)]
    [InlineData(48)] // the taskbar at 200 %
    [InlineData(256)] // large icons in Explorer
    public void The_icon_has_a_drawn_frame_of_every_size_windows_asks_for(int size)
    {
        var frame = Assert.Single(ReadFrames(File.ReadAllBytes(IconPath)), f => f.Size == size);

        // One frame as an icon file of its own, so that the decoder cannot pick another one.
        using var single = new MemoryStream();
        using (var writer = new BinaryWriter(single, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write([0, 0, 1, 0, 1, 0, (byte)size, (byte)size, 0, 0, 1, 0, 32, 0]);
            writer.Write(frame.Data.Length);
            writer.Write(22);
            writer.Write(frame.Data);
        }

        using var bitmap = SKBitmap.Decode(single.ToArray());
        Assert.Equal((size, size), (bitmap.Width, bitmap.Height));
        Assert.Equal(0, bitmap.GetPixel(0, 0).Alpha);
        Assert.Equal(255, bitmap.GetPixel(size / 2, size / 2).Alpha);
    }
}
