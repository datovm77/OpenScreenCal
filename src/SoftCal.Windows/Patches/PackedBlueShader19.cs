using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using SoftCal.Core.Measurement;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace SoftCal.Windows.Patches;

/// <summary>Optional V10 RGB8 precomputation for the isolated V19 benchmark.
/// No interpolation, presentation, profile loading, or change to the default renderer.</summary>
internal sealed class PackedBlueShader19 : IDisposable
{
    internal const int Side = 63;
    internal const int DoseBytes = 4 * Side * Side * Side;
    internal const int RankBytes = 2048;
    private readonly int _width, _height;
    private readonly nint _immediate;
    private readonly Stack<IDisposable> _owned = new();
    private readonly ID3D11ShaderResourceView _cube;
    private readonly ID3D11Buffer _phase, _ranks;
    private readonly ID3D11VertexShader _vs;
    private readonly ID3D11PixelShader _ps;

    // Native texture order: red varies fastest, blue selects the depth slice.
    // Validate the complete source table before packing any of the columns.
    internal static sbyte[] Pack(int[][] nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        if (nodes.Length != 45 * 64 ||
            nodes.Any(v => v is not { Length: 3 } || v.Any(d => d is < -28 or > 28)))
            throw new ArgumentException("Expected the 45 by 64 V10 dose table.", nameof(nodes));
        var data = new sbyte[DoseBytes];
        int pos = 0;
        for (int b = 13; b <= 75; b++)
        for (int g = 13; g <= 75; g++)
        for (int r = 13; r <= 75; r++, pos += 4)
        {
            int low = Math.Min(r, Math.Min(g, b)), high = Math.Max(r, Math.Max(g, b));
            if (high - low >= 48) continue;
            int x = Math.Min(8, low - 12);
            int y = Math.Min(12, 76 - high);
            int z = Math.Min(22, 48 - high + low);
            // Match the V18 integer comparison exactly, including equal weights.
            int row = x * 33 <= Math.Min(y * 22, z * 12) ? x :
                y * 22 <= z * 12 ? 9 + y : 22 + z;
            data[pos] = (sbyte)nodes[row * 64 + r - 12][0];
            data[pos + 1] = (sbyte)nodes[row * 64 + g - 12][1];
            data[pos + 2] = (sbyte)nodes[row * 64 + b - 12][2];
        }
        return data;
    }

    internal static uint[] PackRanks()
    {
        using var stream = typeof(BlueNoisePatch).Assembly.GetManifestResourceStream("SoftCal.BlueNoise64")
            ?? throw new InvalidOperationException("Missing blue-noise table.");
        var bytes = new byte[8192];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1 || Convert.ToHexString(SHA256.HashData(bytes)) != BlueNoisePatch.RankHash)
            throw new InvalidOperationException("Unexpected blue-noise table.");
        var words = new uint[RankBytes / 4];
        for (int i = 0; i < 4096; i++)
        {
            uint rank = (uint)BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2 * i)) >> 8;
            words[i >> 3] |= rank << (4 * (i & 7));
        }
        return words;
    }

    internal unsafe PackedBlueShader19(ID3D11Device device, int width, int height, int[][] nodes)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (width is < 1 or > 16384) throw new ArgumentOutOfRangeException(nameof(width));
        if (height is < 1 or > 16384) throw new ArgumentOutOfRangeException(nameof(height));
        _width = width;
        _height = height;
        _immediate = device.ImmediateContext.NativePointer;
        const Format format = Format.R8G8B8A8_SInt;
        const FormatSupport required = FormatSupport.Texture3D | FormatSupport.ShaderLoad;
        if ((device.CheckFormatSupport(format) & required) != required)
            throw new NotSupportedException("R8G8B8A8_SINT Texture3D.Load is unavailable.");
        sbyte[] data = Pack(nodes);
        T Own<T>(T obj) where T : IDisposable { _owned.Push(obj); return obj; }
        try
        {
            _vs = Own(device.CreateVertexShader(Compile("Vertex", "vs_5_0")));
            _ps = Own(device.CreatePixelShader(Compile("Pixel", "ps_5_0")));
            _phase = Own(device.CreateBuffer(16, BindFlags.ConstantBuffer));
            _ranks = Own(device.CreateBuffer<uint>(PackRanks(), BindFlags.ConstantBuffer, ResourceUsage.Immutable));
            var desc = new Texture3DDescription
            {
                Width = Side, Height = Side, Depth = Side, MipLevels = 1, Format = format,
                Usage = ResourceUsage.Immutable, BindFlags = BindFlags.ShaderResource
            };
            fixed (sbyte* ptr = data)
            {
                using var tex = device.CreateTexture3D(desc,
                    new SubresourceData((nint)ptr, Side * 4, Side * Side * 4));
                _cube = Own(device.CreateShaderResourceView(tex));
            }
        }
        catch { Dispose(); throw; }
    }

    // Only paired callers using a dedicated context and the very same view pair
    // already checked by DesktopBlueShader.ValidateDirect18 may enter this path.
    internal void Draw(ID3D11DeviceContext context, ID3D11ShaderResourceView input,
        ID3D11RenderTargetView output, int originX, int originY, bool reverse, bool applicationPattern, Dirty20? clip=null)
    {
        ObjectDisposedException.ThrowIf(_owned.Count == 0, this);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        if (context.NativePointer == 0 || context.NativePointer != _immediate)
            throw new ArgumentException("Expected the dedicated immediate context.", nameof(context));
        ObjectDisposedException.ThrowIf(input.NativePointer == 0, input);
        ObjectDisposedException.ThrowIf(output.NativePointer == 0, output);
        var source = input.Description;
        var target = output.Description;
        if (source.Format != Format.B8G8R8A8_UNorm || target.Format != Format.B8G8R8A8_UNorm ||
            source.ViewDimension != ShaderResourceViewDimension.Texture2D ||
            target.ViewDimension != RenderTargetViewDimension.Texture2D ||
            source.Texture2D.MostDetailedMip != 0 || target.Texture2D.MipSlice != 0)
            throw new ArgumentException("Expected BGRA8 UNORM views on mip zero.");
        ReadOnlySpan<int> phase = stackalloc int[4]
        {
            ((reverse && !applicationPattern ? 31 : 0) - (originX & 63)) & 63,
            ((reverse && !applicationPattern ? 17 : 0) - (originY & 63)) & 63,
            applicationPattern ? (reverse ? 2 : 1) : 0, 0
        };
        context.UpdateSubresource(phase, _phase);
        try
        {
            context.OMSetRenderTargets(output);
            if(clip is {} r)context.RSSetViewport(r.Left,r.Top,r.Right-r.Left,r.Bottom-r.Top);
            else context.RSSetViewport(0, 0, _width, _height);
            context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            context.VSSetShader(_vs);
            context.PSSetShader(_ps);
            context.PSSetShaderResource(0, input);
            context.PSSetShaderResource(1, _cube);
            context.PSSetConstantBuffer(0, _phase);
            context.PSSetConstantBuffer(1, _ranks);
            context.Draw(3, 0);
        }
        finally
        {
            context.PSUnsetShaderResources(0, 2);
            context.PSUnsetConstantBuffers(0, 2);
            context.OMSetRenderTargets(ReadOnlySpan<ID3D11RenderTargetView>.Empty);
            context.VSSetShader(null);
            context.PSSetShader(null);
        }
    }

    // Continuous pass only. Dedicated immediate context. SourceCache validates each new
    // input. External SRVs must still be unbound before their WGC lease ends.
    private bool _ready21;
    internal void Stream21(ID3D11DeviceContext context,ID3D11ShaderResourceView input,
        ID3D11RenderTargetView output,Dirty20? clip)
    {
        if(!_ready21){
            ReadOnlySpan<int> phase=stackalloc int[4]{0,0,0,0};
            context.UpdateSubresource(phase,_phase);
            context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            context.VSSetShader(_vs);
            context.PSSetShader(_ps);
            context.PSSetShaderResource(1,_cube);
            context.PSSetConstantBuffer(0,_phase);
            context.PSSetConstantBuffer(1,_ranks);
            _ready21=true;
        }
        if(clip is {} r)context.RSSetViewport(r.Left,r.Top,r.Right-r.Left,r.Bottom-r.Top);
        else context.RSSetViewport(0,0,_width,_height);
        context.OMSetRenderTargets(output);
        context.PSSetShaderResource(0,input);
        try{context.Draw(3,0);}
        finally{
            context.PSUnsetShaderResources(0,1);
            context.OMSetRenderTargets(ReadOnlySpan<ID3D11RenderTargetView>.Empty);
        }
    }

    public void Dispose()
    {
        while (_owned.TryPop(out var item)) item.Dispose();
    }

    [DllImport("d3dcompiler_47.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern unsafe int D3DCompile(byte* source, nuint length, nint name, nint macros, nint include,
        [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target,
        uint flags, uint secondary, out nint blob, out nint errors);

    private static unsafe byte[] Compile(string entry, string target)
    {
        static byte[] ReadBlob(nint blob)
        {
            var table = *(nint**)blob;
            var address = ((delegate* unmanaged[Stdcall]<nint, byte*>)table[3])(blob);
            var length = ((delegate* unmanaged[Stdcall]<nint, nuint>)table[4])(blob);
            return new ReadOnlySpan<byte>(address, checked((int)length)).ToArray();
        }
        var data = Encoding.ASCII.GetBytes(Source);
        fixed (byte* ptr = data)
        {
            int hr = D3DCompile(ptr, (nuint)data.Length, 0, 0, 0, entry, target, 0, 0, out var code, out var errors);
            try
            {
                if (hr < 0 || code == 0) throw new InvalidOperationException(errors == 0 ?
                    "D3DCompile failed." : Encoding.UTF8.GetString(ReadBlob(errors)).TrimEnd('\0'));
                return ReadBlob(code);
            }
            finally
            {
                if (code != 0) Marshal.Release(code);
                if (errors != 0) Marshal.Release(errors);
            }
        }
    }

    private const string Source = """
        Texture2D<float4> frame : register(t0);
        Texture3D<int4> doses : register(t1);
        cbuffer Phase : register(b0) { int2 phase; int pattern; int reserved; };
        cbuffer BlueRanks : register(b1) { uint4 rankWords[128]; };
        float4 Vertex(uint i : SV_VertexID) : SV_Position
        {
            return float4(i==1 ? 3 : -1, i==2 ? -3 : 1, 0, 1);
        }
        float4 Pixel(float4 pos : SV_Position) : SV_Target
        {
            int2 xy=int2(pos.xy);
            float3 original=frame.Load(int3(xy,0)).rgb;
            int3 rgb=int3(original*255.0+0.5);
            int lo=min(rgb.x,min(rgb.y,rgb.z)), hi=max(rgb.x,max(rgb.y,rgb.z));
            [branch] if(lo<13 || hi>75 || hi-lo>=48) return float4(original,1);
            int3 dose=doses.Load(int4(rgb-13,0)).xyz;
            uint2 p=uint2(xy+phase)&63u;
            uint threshold;
            [branch] if(pattern==0)
            {
                uint4 block=rankWords[p.y*2+(p.x>>5)];
                uint2 pair=(p.x&16u)!=0 ? block.zw : block.xy;
                uint word=(p.x&8u)!=0 ? pair.y : pair.x;
                threshold=(word>>((p.x&7u)*4))&15u;
            }
            else
            {
                uint row=p.y&3u;
                uint ranks=row==0 ? 0xa280u : row==1 ? 0x6e4cu : row==2 ? 0x91b3u : 0x5d7fu;
                threshold=(ranks>>(4*(p.x&3u)))&15u;
                if(pattern==2) threshold=15u-threshold;
            }
            return float4(((rgb*16+dose+15-int(threshold))>>4)/255.0,1);
        }
        """;
}
