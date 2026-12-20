namespace LiveryWorkbench.Core;

// Independent BC3/DXT5 encoder, supports straight RGBA input with parallel blocks.
// It uses a principal-direction approximation (farthest pair) and least-squares refinement.
public static class Bc3
{
    public static byte[] Encode(byte[] rgba, int width, int height, int mipLevels)
    {
        if (width <= 0 || height <= 0 || mipLevels <= 0 || mipLevels > 1 + (int)Math.Log2(Math.Max(width,height)) ||
            rgba.Length != checked(width * height * 4)) throw new ArgumentException("Invalid image.");
        var output = new byte[Dds.MipBytes(width,height,mipLevels)];
        int offset = 0;
        for (int level = 0; level < mipLevels; level++)
        {
            int w=width,h=height, start=offset, bw=(w+3)/4,bh=(h+3)/4;
            byte[] src=rgba;
            Parallel.For(0,bh,y =>
            {
                Span<byte> block=stackalloc byte[64];
                for(int x=0;x<bw;x++)
                {
                    for(int j=0;j<4;j++) for(int i=0;i<4;i++)
                        src.AsSpan((Math.Min(h-1,y*4+j)*w+Math.Min(w-1,x*4+i))*4,4).CopyTo(block.Slice((j*4+i)*4,4));
                    EncodeBlock(block,output.AsSpan(start+(y*bw+x)*16,16));
                }
            });
            offset+=Dds.LevelBytes(w,h);
            if(level+1<mipLevels)
            {
                int nw=Math.Max(1,w/2),nh=Math.Max(1,h/2);
                rgba=Downsample(rgba,w,h,nw,nh); width=nw;height=nh;
            }
        }
        return output;
    }

    static byte[] Downsample(byte[] a,int w,int h,int nw,int nh)
    {
        var b=new byte[nw*nh*4];
        for(int y=0;y<nh;y++) for(int x=0;x<nw;x++)
        {
            int sa=0,sr=0,sg=0,sb=0,ur=0,ug=0,ub=0;
            for(int j=0;j<2;j++) for(int i=0;i<2;i++)
            {
                int p=(Math.Min(h-1,y*2+j)*w+Math.Min(w-1,x*2+i))*4, alpha=a[p+3];
                sa+=alpha; sr+=a[p]*alpha;sg+=a[p+1]*alpha;sb+=a[p+2]*alpha;
                ur+=a[p];ug+=a[p+1];ub+=a[p+2];
            }
            int q=(y*nw+x)*4;
            b[q]=(byte)(sa==0?(ur+2)/4:(sr+sa/2)/sa);
            b[q+1]=(byte)(sa==0?(ug+2)/4:(sg+sa/2)/sa);
            b[q+2]=(byte)(sa==0?(ub+2)/4:(sb+sa/2)/sa);
            b[q+3]=(byte)((sa+2)/4);
        }
        return b;
    }

    static int Pack(int r,int g,int b) => ((Math.Clamp(r,0,255)*31+127)/255<<11) |
        ((Math.Clamp(g,0,255)*63+127)/255<<5) | ((Math.Clamp(b,0,255)*31+127)/255);
    static void Unpack(int v, Span<int> c)
    { int r=(v>>11)&31,g=(v>>5)&63,b=v&31;c[0]=(r<<3)|(r>>2);c[1]=(g<<2)|(g>>4);c[2]=(b<<3)|(b>>2); }
    static int Dist(ReadOnlySpan<byte> p,int a,int b)
    {int i=a*4,j=b*4,r=p[i]-p[j],g=p[i+1]-p[j+1],bl=p[i+2]-p[j+2];return r*r+g*g+bl*bl;}

    public static void EncodeBlock(ReadOnlySpan<byte> p,Span<byte> dst)
    {
        int lo=255,hi=0;
        for(int i=0;i<16;i++){lo=Math.Min(lo,p[i*4+3]);hi=Math.Max(hi,p[i*4+3]);}
        dst[0]=(byte)hi;dst[1]=(byte)lo;
        Span<int> av=stackalloc int[8];av[0]=hi;av[1]=lo;
        if(hi>lo)for(int j=2;j<8;j++) av[j]=((8-j)*hi+(j-1)*lo)/7;
        else {for(int j=2;j<6;j++)av[j]=hi;av[6]=0;av[7]=255;}
        ulong ai=0;
        for(int i=0;i<16;i++)
        {
            int best=0,err=1000;
            for(int j=0;j<8;j++){int e=Math.Abs(p[i*4+3]-av[j]);if(e<err){err=e;best=j;}}
            ai|=(ulong)best<<(3*i);
        }
        for(int i=0;i<6;i++)dst[2+i]=(byte)(ai>>(i*8));

        int a=0,b=0,max=-1;
        // A farthest pair provides an initial RGB axis.
        for(int i=0;i<16;i++)for(int j=i+1;j<16;j++){int e=Dist(p,i,j);if(e>max){max=e;a=i;b=j;}}
        int c0=Pack(p[a*4],p[a*4+1],p[a*4+2]),c1=Pack(p[b*4],p[b*4+1],p[b*4+2]);
        Span<int> palette=stackalloc int[12];
        Span<int> assign=stackalloc int[16];
        Span<double> sumA=stackalloc double[3],sumB=stackalloc double[3];
        int best0=0,best1=0,bestError=int.MaxValue;uint bestBits=0;
        for(int pass=0;pass<3;pass++)
        {
            if(c0<c1)(c0,c1)=(c1,c0);
            if(c0==c1){if(c0<65535)c0++;else c1--;}
            Unpack(c0,palette[..3]);Unpack(c1,palette.Slice(3,3));
            for(int k=0;k<3;k++){palette[6+k]=(2*palette[k]+palette[3+k])/3;palette[9+k]=(palette[k]+2*palette[3+k])/3;}
            int total=0;uint bits=0;
            for(int i=0;i<16;i++)
            {
                int error=int.MaxValue,idx=0;
                for(int j=0;j<4;j++)
                {
                    int r=p[4*i]-palette[3*j],g=p[4*i+1]-palette[3*j+1],bl=p[4*i+2]-palette[3*j+2];
                    int e=r*r+g*g+bl*bl;
                    if(e<error){error=e;idx=j;}
                }
                assign[i]=idx;total+=error;bits|=(uint)idx<<(2*i);
            }
            if(total<bestError){bestError=total;best0=c0;best1=c1;bestBits=bits;}
            if(pass==2||total==0)break;
            double aa=0,ab=0,bb=0;sumA.Clear();sumB.Clear();
            for(int i=0;i<16;i++)
            {
                double x=assign[i] switch {0=>1,1=>0,2=>2.0/3,_=>1.0/3},y=1-x;
                aa+=x*x;ab+=x*y;bb+=y*y;
                for(int k=0;k<3;k++){sumA[k]+=x*p[4*i+k];sumB[k]+=y*p[4*i+k];}
            }
            double det=aa*bb-ab*ab;if(det<1e-8)break;
            for(int k=0;k<3;k++){double x=(bb*sumA[k]-ab*sumB[k])/det;sumB[k]=(aa*sumB[k]-ab*sumA[k])/det;sumA[k]=x;}
            c0=Pack((int)Math.Round(sumA[0]),(int)Math.Round(sumA[1]),(int)Math.Round(sumA[2]));
            c1=Pack((int)Math.Round(sumB[0]),(int)Math.Round(sumB[1]),(int)Math.Round(sumB[2]));
        }
        dst[8]=(byte)best0;dst[9]=(byte)(best0>>8);dst[10]=(byte)best1;dst[11]=(byte)(best1>>8);
        for(int i=0;i<4;i++)dst[12+i]=(byte)(bestBits>>(8*i));
    }
}
