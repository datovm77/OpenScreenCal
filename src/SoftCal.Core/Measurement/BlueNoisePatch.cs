using System.Buffers.Binary;
using System.Security.Cryptography;

namespace SoftCal.Core.Measurement;

/// <summary>One CC0 threshold texture shared by RGB. Each code is expressed
/// in 1/4096 of an 8-bit step. The companion pass uses a translated tile.</summary>
public sealed record BlueNoisePatch(int R,int G,int B,bool Reverse) : PatchSpec
{
    public const string RankHash="C2E6AA98AD8E92E520457AD0BDE6330F40ECEBB6318566E3555FDE512EC2B52B";
    private static readonly ushort[] Rank=LoadTable();
    public int R {get;}=Guard(R);
    public int G {get;}=Guard(G);
    public int B {get;}=Guard(B);
    private static int Guard(int code)=>code is >=0 and <=255*4096 ? code : throw new ArgumentOutOfRangeException(nameof(code));

    private static ushort[] LoadTable()
    {
        using var file=typeof(BlueNoisePatch).Assembly.GetManifestResourceStream("SoftCal.BlueNoise64")
            ?? throw new InvalidOperationException("Missing CC0 blue noise.");
        var bytes=new byte[8192];
        file.ReadExactly(bytes);
        if(file.ReadByte()!=-1 || Convert.ToHexString(SHA256.HashData(bytes))!=RankHash)
            throw new InvalidOperationException("Invalid blue-noise rank table.");
        var table=new ushort[4096];
        for(int j=0;j<table.Length;j++)table[j]=BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2*j));
        return table;
    }

    private DeviceRgb AtRank(int rank)=>new((byte)((R+4095-rank)>>12),(byte)((G+4095-rank)>>12),(byte)((B+4095-rank)>>12));
    public DeviceRgb At(int x,int y)
    {
        int u=(x+(Reverse?31:0))&63,v=(y+(Reverse?17:0))&63;
        return AtRank(Rank[v*64+u]);
    }

    // The shared threshold means at most four distinct RGB tuples per full tile.
    // Integrating those tuples avoids thousands of simulated emissions per frame.
    public IEnumerable<(DeviceRgb Color,double Fraction)> Distribution()
    {
        int left=0;
        foreach(int right in new[]{R&4095,G&4095,B&4095,4096}.Order())
        {
            if(right>left)yield return (AtRank(left),(right-left)/4096d);
            left=right;
        }
    }
}
