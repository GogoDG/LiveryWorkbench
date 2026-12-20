using LiveryWorkbench.Core;
using System.Buffers.Binary;
using System.IO.Compression;
void Check(bool v,string m){if(!v)throw new Exception(m);Console.WriteLine("PASS: "+m);}
Check(Fragment.PageSize(0xA1020000)==12288,"system flags 12 KiB");
Check(Fragment.PageSize(0x20000088)==8388608,"graphics flags 8 MiB");
var raw=new byte[4*4*4];for(int i=0;i<16;i++){raw[i*4]=255;raw[i*4+3]=255;}
var b=Bc3.Encode(raw,4,4,3);
Check(b.Length==48,"Three block-compressed mips");
Check(b[0]==255&&b[1]==255,"Opaque alpha");
Check((b[8]==0&&b[9]==248)||(b[10]==0&&b[11]==248),"Red endpoint");
var slot=new TextureSlot("test",4,4,3,0,0,b.Length);
var dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
try
{
    string dds=Path.Combine(dir,"a.dds");File.WriteAllBytes(dds,Dds.Wrap(slot,b));
    Check(Dds.Read(dds,slot).SequenceEqual(b),"DDS round trip");
    Check(Fragment.TextureNameHash("gbascanelli_liv_4")==0x08319a08u,"Known texture name hash");
    Check(Fragment.TextureNameHash("5")==0xc947127fu,"Known short texture name hash");
    // Synthetic one-texture dictionary, with explicit neighboring block boundary.
    byte[] system=new byte[512],graphics=new byte[512],header=new byte[16];
    void U16(int offset, ushort value)=>BinaryPrimitives.WriteUInt16LittleEndian(system.AsSpan(offset,2),value);
    void U32(int offset,uint value)=>BinaryPrimitives.WriteUInt32LittleEndian(system.AsSpan(offset,4),value);
    void U64(int offset,ulong value)=>BinaryPrimitives.WriteUInt64LittleEndian(system.AsSpan(offset,8),value);
    "RSC7"u8.CopyTo(header);
    BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4,4),162);
    BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8,4),0xa8000000);
    BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12,4),0x28000000);
    U64(0x10,0x50000040); // shader reference
    U64(0x18,0x50000160); // adjacent block
    U64(0x68,0x50000140); // name pointer
    U16(0x90,4);U16(0x92,4);U16(0x94,1);U16(0x96,4);U32(0x98,0x35545844);system[0x9d]=1;
    U64(0xb0,0x60000000); // graphics pointer
    U32(0xf8,1);U64(0x100,0x50000180);U16(0x108,1);U16(0x10a,1);
    U64(0x110,0x50000190);U16(0x118,1);U16(0x11a,1);
    system[0x140]=(byte)'5';system[0x160]=1;
    U32(0x180,Fragment.TextureNameHash("5"));U64(0x190,0x50000040);
    b.AsSpan(0,16).CopyTo(graphics);
    string synthetic=Path.Combine(dir,"synthetic.yft");
    using(var file=File.Create(synthetic)){file.Write(header);using var z=new DeflateStream(file,CompressionLevel.Optimal,true);z.Write(system);z.Write(graphics);}
    var testFragment=Fragment.Open(synthetic);
    Check(testFragment.GetRenameCapacity()==31,"Verified padded name capacity");
    string renamed=Path.Combine(dir,"synthetic_renamed.yft");
    testFragment.Write(renamed,testFragment.GetTexture(),"gbcheetahs_liv_6");
    var renamedFragment=Fragment.Open(renamed);
    Check(renamedFragment.Texture.Name=="gbcheetahs_liv_6" && renamedFragment.GetRenameCapacity()==31,"Longer name and dictionary hash verified");
    Check(renamedFragment.GetTexture().SequenceEqual(testFragment.GetTexture()),"Rename preserves texture bytes");
    try{testFragment.ValidateTextureName(new string('a',32));throw new Exception("Oversized name accepted");}
    catch(ArgumentException){Console.WriteLine("PASS: oversized name rejected");}
    foreach(var file in args)
    {
        var f=Fragment.Open(file);Console.WriteLine(f.Texture);
        string dest=Path.Combine(dir,Guid.NewGuid()+".yft");var bytes=f.GetTexture();f.Write(dest,bytes);
        Check(Fragment.Open(dest).GetTexture().SequenceEqual(bytes),"YFT round trip");
        string newName=Path.GetFileNameWithoutExtension(file);
        f.ValidateTextureName(newName);
        string renamedDest=Path.Combine(dir,Guid.NewGuid()+".yft");
        f.Write(renamedDest,bytes,newName);
        var verified=Fragment.Open(renamedDest);
        Check(verified.Texture.Name==newName && verified.GetTexture().SequenceEqual(bytes),"YFT internal name synchronization");
    }
}
finally{Directory.Delete(dir,true);}
