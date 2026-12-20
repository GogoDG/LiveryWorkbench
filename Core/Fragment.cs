using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace LiveryWorkbench.Core;

// Legacy PC RSC7. This deliberately does not rebuild or relocate game resource blocks.
public sealed record TextureSlot(string Name, int Width, int Height, int Levels, int HeaderOffset, int DataOffset, int Length)
{
    public override string ToString() => $"{Name} • {Width} × {Height} • DXT5 • {Levels} mips";
}

public sealed class Fragment
{
    private readonly byte[] header, data;
    public TextureSlot Texture { get; }
    public int SystemSize { get; }
    public int GraphicsSize { get; }
    public byte[] GetTexture() => data.AsSpan(Texture.DataOffset, Texture.Length).ToArray();
    private const uint Dxt5 = 0x35545844;
    private Fragment(byte[] h, byte[] d, int sys, int gfx, TextureSlot slot)
    { header = h; data = d; SystemSize = sys; GraphicsSize = gfx; Texture = slot; }

    static uint U32(byte[] a, int i) => BinaryPrimitives.ReadUInt32LittleEndian(a.AsSpan(i, 4));
    static int U16(byte[] a, int i) => BinaryPrimitives.ReadUInt16LittleEndian(a.AsSpan(i, 2));
    static ulong U64(byte[] a, int i) => BinaryPrimitives.ReadUInt64LittleEndian(a.AsSpan(i, 8));

    public static int PageSize(uint flags)
    {
        long count = ((flags >> 27) & 1) + 2L * ((flags >> 26) & 1) +
            4L * ((flags >> 25) & 1) + 8L * ((flags >> 24) & 1) +
            16L * ((flags >> 17) & 127) + 32L * ((flags >> 11) & 63) +
            64L * ((flags >> 7) & 15) + 128L * ((flags >> 5) & 3) + 256L * ((flags >> 4) & 1);
        return checked((int)(count * (512L << (int)(flags & 15))));
    }

    public static Fragment Open(string path)
    {
        using var stream = File.OpenRead(path);
        var h = new byte[16]; stream.ReadExactly(h);
        if (!h.AsSpan(0, 4).SequenceEqual("RSC7"u8) || U32(h, 4) != 162)
            throw new InvalidDataException("Expected a legacy PC RSC7 fragment (YFT version 162).");
        int sys = PageSize(U32(h, 8)), gfx = PageSize(U32(h, 12));
        long count = (long)sys + gfx;
        if (sys < 144 || gfx < 16 || count > 256L * 1024 * 1024)
            throw new InvalidDataException("Invalid or oversized resource pages.");
        var d = new byte[(int)count];
        using (var z = new DeflateStream(stream, CompressionMode.Decompress))
        {
            z.ReadExactly(d);
            if (z.ReadByte() != -1) throw new InvalidDataException("Resource size disagrees with header.");
        }
        // Only accept the simple one-texture livery layout verified in the supplied specimens.
        // Every graphics pointer must point to the sole texture, and all unused graphics bytes must be zero.
        var graphicsPointers = new List<int>();
        for (int i = 0; i + 8 <= sys; i += 8)
        {
            ulong p = U64(d, i);
            if (p >= 0x60000000UL && p < 0x60000000UL + (ulong)gfx)
                graphicsPointers.Add(i);
        }
        var slots = new List<TextureSlot>();
        for (int o = 0; o + 144 <= sys; o += 8)
        {
            ulong np = U64(d, o + 0x28), gp = U64(d, o + 0x70);
            if (np < 0x50000000UL || np >= 0x50000000UL + (ulong)sys || gp != 0x60000000UL)
                continue;
            int w = U16(d, o + 0x50), height = U16(d, o + 0x52), depth = U16(d, o + 0x54);
            int stride = U16(d, o + 0x56), levels = d[o + 0x5d];
            if (U32(d, o + 0x58) != Dxt5 || depth != 1 || w < 4 || height < 4 ||
                w > 8192 || height > 8192 || (w & (w-1)) != 0 || (height & (height-1)) != 0 ||
                stride != w || levels < 1 || levels > 1 + (int)Math.Log2(Math.Max(w, height)))
                continue;
            int n = (int)(np - 0x50000000UL), end = n;
            while (end < sys && end - n < 256 && d[end] >= 32 && d[end] <= 126) end++;
            if (end == n || end >= sys || d[end] != 0) continue;
            int len = Dds.MipBytes(w, height, levels);
            if (len > gfx) continue;
            bool referenced = false;
            for (int j = 0; j + 8 <= sys; j += 8)
                if (U64(d, j) == 0x50000000UL + (ulong)o) { referenced = true; break; }
            if (!referenced) continue;
            slots.Add(new TextureSlot(Encoding.ASCII.GetString(d, n, end-n), w, height, levels, o, sys, len));
        }
        if (slots.Count != 1 || graphicsPointers.Count != 1 || graphicsPointers[0] != slots[0].HeaderOffset + 0x70)
            throw new InvalidDataException("This is not a supported single-texture DXT5 livery fragment. No changes were made.");
        var slot = slots[0];
        for (int i = slot.DataOffset + slot.Length; i < d.Length; i++)
            if (d[i] != 0) throw new InvalidDataException("The fragment has additional graphics data; refusing to overwrite it.");
        return new Fragment(h, d, sys, gfx, slot);
    }

    // A one-item dictionary has a hash list at +0x20 and a texture-pointer list at +0x30.
    // The shader uses the texture object pointer, so keeping that object at the same address
    // preserves its references. Do not edit unrelated resource or normal-map names.
    private sealed record RenameLayout(int NameOffset, int Capacity, int HashOffset);

    public static uint TextureNameHash(string name)
    {
        unchecked
        {
            uint hash = 0;
            foreach (byte c in Encoding.ASCII.GetBytes(name.ToLowerInvariant()))
            {
                hash += c;
                hash += hash << 10;
                hash ^= hash >> 6;
            }
            hash += hash << 3;
            hash ^= hash >> 11;
            hash += hash << 15;
            return hash;
        }
    }

    private RenameLayout FindRenameLayout()
    {
        int SysOffset(ulong p) => p >= 0x50000000UL && p < 0x50000000UL + (ulong)SystemSize
            ? (int)(p - 0x50000000UL) : -1;
        int n = SysOffset(U64(data, Texture.HeaderOffset + 0x28));
        uint oldHash = TextureNameHash(Texture.Name);
        ulong textureAddress = 0x50000000UL + (ulong)Texture.HeaderOffset;
        ulong nameAddress = 0x50000000UL + (ulong)n;
        var hashLocations = new List<int>();
        for (int i = 0; i + 64 <= SystemSize; i += 8)
        {
            if (U32(data, i + 0x18) != 1 || U16(data,i+0x28)!=1 || U16(data,i+0x2a)!=1 ||
                U16(data,i+0x38)!=1 || U16(data,i+0x3a)!=1) continue;
            int hp = SysOffset(U64(data,i+0x20)), tp = SysOffset(U64(data,i+0x30));
            if(hp < 0 || hp+4>SystemSize || tp<0 || tp+8>SystemSize) continue;
            if(U64(data,tp)==textureAddress && U32(data,hp)==oldHash) hashLocations.Add(hp);
        }
        if(hashLocations.Count!=1) throw new InvalidDataException("Cannot verify a unique single-texture dictionary and name hash. Turn off name synchronization to preserve the original name.");
        int hashOffset=hashLocations[0];
        // An additional copy of the old hash may be an unrecognized reference.
        for(int i=0;i+4<=SystemSize;i++)
            if(i!=hashOffset && U32(data,i)==oldHash)
                throw new InvalidDataException("An additional matching hash exists. Turn off name synchronization to preserve the original name.");

        int nameReferences=0, textureReferences=0, next=SystemSize;
        for(int i=0;i+8<=SystemSize;i+=8)
        {
            ulong pointer=U64(data,i);
            if(pointer==nameAddress) nameReferences++;
            if(pointer==textureAddress) textureReferences++;
            int target=SysOffset(pointer);
            if(target>n && target<next) next=target;
        }
        if(nameReferences!=1 || textureReferences!=2)
            throw new InvalidDataException("Unrecognized name or texture pointer references. Turn off name synchronization to preserve the original name.");

        int originalSize=Texture.Name.Length+1;
        if(next<n+originalSize || (hashOffset<n+originalSize && hashOffset+4>n))
            throw new InvalidDataException("Name region overlaps a referenced block.");
        int capacity=originalSize;
        // The three supplied layouts store the name in a 16- or 32-byte aligned region.
        // Permit using its zero padding only when the next block's start is independently
        // identified by a pointer, aligned, and nonzero. Never relocate or grow a resource.
        int gap=next-n;
        if(n%16==0 && next<SystemSize && (gap==16 || gap==32) && gap>=originalSize && data[next]!=0)
        {
            bool zero=true;
            for(int i=n+originalSize;i<next;i++) if(data[i]!=0){zero=false;break;}
            if(zero && !(hashOffset<next && hashOffset+4>n))capacity=gap;
        }
        return new RenameLayout(n,capacity,hashOffset);
    }

    public int GetRenameCapacity() => FindRenameLayout().Capacity - 1;

    public void ValidateTextureName(string newName)
    {
        if(newName==Texture.Name)return;
        if(string.IsNullOrEmpty(newName) || newName.Any(c=>!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-')))
            throw new ArgumentException("Use only ASCII letters, numbers, underscores or hyphens in the embedded texture name.");
        int capacity=GetRenameCapacity();
        if(newName.Length>capacity)
            throw new ArgumentException($"The embedded name can safely hold at most {capacity} characters. Shorten the output name or turn off name synchronization.");
    }

    public void Write(string path, byte[] pixels, string? newTextureName = null)
    {
        if (pixels.Length != Texture.Length) throw new ArgumentException("Compressed payload has the wrong length.");
        byte[] system = data.AsSpan(0,SystemSize).ToArray();
        RenameLayout? layout=null;
        if(newTextureName!=null && newTextureName!=Texture.Name)
        {
            ValidateTextureName(newTextureName);
            layout=FindRenameLayout();
            system.AsSpan(layout.NameOffset,layout.Capacity).Clear();
            Encoding.ASCII.GetBytes(newTextureName).CopyTo(system,layout.NameOffset);
            BinaryPrimitives.WriteUInt32LittleEndian(system.AsSpan(layout.HashOffset,4),TextureNameHash(newTextureName));
        }
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = File.Create(tmp))
            {
                file.Write(header);
                using var z = new DeflateStream(file, CompressionLevel.Optimal, true);
                z.Write(system);
                z.Write(pixels);
                z.Write(data, Texture.DataOffset + Texture.Length, data.Length - Texture.DataOffset - Texture.Length);
            }
            var verified = Open(tmp);
            if (!verified.header.SequenceEqual(header) ||
                !verified.data.AsSpan(0, SystemSize).SequenceEqual(system) ||
                verified.Texture.Name != (newTextureName ?? Texture.Name) ||
                !verified.GetTexture().AsSpan().SequenceEqual(pixels))
                throw new InvalidDataException("Output failed verification.");
            if(layout!=null && U32(verified.data,layout.HashOffset)!=TextureNameHash(verified.Texture.Name))
                throw new InvalidDataException("Output texture dictionary hash failed verification.");
            File.Move(tmp, path, false); // Never overwrite an existing livery.
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
