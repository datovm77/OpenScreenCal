using SoftCal.Core.Measurement;
using Vortice;
using Vortice.Direct3D11;
using Vortice.Mathematics;

namespace SoftCal.Windows.Patches;

internal static class OpticalMarker19
{
    // The optical inversion is strictly limited to the six synthetic proof patches.
    // Do not allow content-dependent modifications in the continuous renderer.
    internal static void Draw(ID3D11DeviceContext context,ID3D11RenderTargetView output,
        PatchRect region,int sourceCode,int targetCode)
    {
        if(sourceCode is not (96 or 128 or 160) || targetCode+sourceCode!=256)
            throw new MeasurementException("Unexpected optical probe.");
        using var dc=context.QueryInterface<ID3D11DeviceContext1>();
        Span<RawRect> rect=stackalloc RawRect[1]{new(region.X,region.Y,checked(region.X+region.Width),checked(region.Y+region.Height))};
        float k=targetCode/255f;
        dc.ClearView(output,new Color4(k,k,k,1),rect);
    }
}
