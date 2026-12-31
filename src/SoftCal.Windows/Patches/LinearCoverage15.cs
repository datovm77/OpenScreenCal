namespace SoftCal.Windows.Patches;

internal static class LinearCoverage15
{
    private static readonly short[] Code=Enumerable.Range(0,65536).Select(i=>
    {
        double x=(double)BitConverter.UInt16BitsToHalf((ushort)i);
        if(!double.IsFinite(x) || x<-.0001 || x>1.001)return (short)-1;
        return (short)Math.Round(255*(x<=.0031308?12.92*x:1.055*Math.Pow(x,1/2.4)-.055));
    }).ToArray();

    internal static bool Matches(ReadOnlySpan<ushort> rgba,ReadOnlySpan<byte> bgra)
    {
        if(rgba.IsEmpty || rgba.Length%4!=0 || rgba.Length!=bgra.Length)return false;
        for(int i=0;i<rgba.Length;i+=4)
            if(Code[rgba[i]]!=bgra[i+2] || Code[rgba[i+1]]!=bgra[i+1] || Code[rgba[i+2]]!=bgra[i])return false;
        return true;
    }
}
