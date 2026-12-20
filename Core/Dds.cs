using System.Buffers.Binary;

namespace LiveryWorkbench.Core;

public static class Dds
{
    public static int LevelBytes(int w, int h) => checked(((w + 3) / 4) * ((h + 3) / 4) * 16);
    public static int MipBytes(int w, int h, int levels)
    {
        int n = 0;
        for (int i = 0; i < levels; i++) { n = checked(n + LevelBytes(w,h)); w = Math.Max(1,w/2); h = Math.Max(1,h/2); }
        return n;
    }

    public static byte[] Wrap(TextureSlot slot, byte[] pixels)
    {
        if (pixels.Length != slot.Length) throw new ArgumentException("Wrong DXT5 data size.");
        var d = new byte[128 + pixels.Length];
        "DDS "u8.CopyTo(d);
        void Put(int off, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(off,4),v);
        Put(4,124); Put(8,0x81007u | (slot.Levels > 1 ? 0x20000u : 0));
        Put(12,(uint)slot.Height); Put(16,(uint)slot.Width);
        Put(20,(uint)LevelBytes(slot.Width,slot.Height)); Put(28,(uint)slot.Levels);
        Put(76,32); Put(80,4); Put(84,0x35545844);
        Put(108,0x1000u | (slot.Levels > 1 ? 0x400008u : 0));
        pixels.CopyTo(d,128);
        return d;
    }

    public static byte[] Read(string path, TextureSlot slot)
    {
        var d = File.ReadAllBytes(path);
        uint G(int off) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(off,4));
        if (d.Length < 128 || !d.AsSpan(0,4).SequenceEqual("DDS "u8) || G(4)!=124 ||
            G(76)!=32 || (G(80)&4)==0 || G(84)!=0x35545844 || G(112)!=0 ||
            G(16)!=(uint)slot.Width || G(12)!=(uint)slot.Height ||
            Math.Max(1u,G(28))!=(uint)slot.Levels || d.Length!=128+slot.Length)
            throw new InvalidDataException($"DDS must be legacy DXT5, {slot.Width}×{slot.Height}, {slot.Levels} mip levels (not DX10 or a cubemap).");
        return d[128..];
    }
}
