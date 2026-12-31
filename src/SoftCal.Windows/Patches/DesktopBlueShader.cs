using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using SoftCal.Core.Measurement;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace SoftCal.Windows.Patches;

/// <summary>Device-local opaque BGRA8 compositor. Call serially on the immediate context's thread.</summary>
public sealed class DesktopBlueShader : IDisposable
{
    private readonly int _width, _height;
    private readonly bool _direct17;
    private readonly bool _precise19;
    private readonly Stack<IDisposable> _resources = new();
    private readonly nint _immediate;
    private readonly ID3D11DeviceContext? _commands;
    private readonly ID3D11Texture2D? _input, _output;
    private readonly ID3D11ShaderResourceView? _image;
    private readonly ID3D11ShaderResourceView _table;
    private readonly ID3D11RenderTargetView? _target;
    private readonly ID3D11VertexShader _vs;
    private readonly ID3D11PixelShader _ps;
    private readonly ID3D11Buffer _phase;

    public DesktopBlueShader(ID3D11Device device, int width, int height, int[][] nodes)
        : this(device,width,height,nodes,false) { }

    /// <summary>For DrawDirect18 only. No deferred context or intermediate frames.</summary>
    public static DesktopBlueShader CreateDirect18(ID3D11Device device,int width,int height,int[][] nodes)
        => new(device,width,height,nodes,true);

    public static DesktopBlueShader CreatePrecise19(ID3D11Device device,int width,int height,int[][] offsets,bool directOnly=false)
        =>new(device,width,height,offsets,directOnly,true);

    private unsafe DesktopBlueShader(ID3D11Device device, int width, int height, int[][] nodes,bool directOnly,bool precise=false)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(nodes);
        if (width is <1 or >16384 || height is <1 or >16384) throw new ArgumentOutOfRangeException(nameof(width));
        _direct17=nodes.Length==45*64;
        _precise19=precise;
        int limit=precise?7168:28;
        if ((precise && !_direct17) || (!_direct17 && nodes.Length!=2197) ||
           nodes.Any(v=>v is not {Length:3} || v.Any(x=>x < -limit || x>limit)))
            throw new ArgumentException("Expected a sparse cube or the V10 weight table.",nameof(nodes));
        _width=width;
        _height=height;
        _immediate=device.ImmediateContext.NativePointer;
        var bytes=new byte[8192];
        using var stream=typeof(BlueNoisePatch).Assembly.GetManifestResourceStream("SoftCal.BlueNoise64")
            ?? throw new InvalidOperationException("Missing blue-noise table.");
        stream.ReadExactly(bytes);
        if (stream.ReadByte()!=-1 || Convert.ToHexString(SHA256.HashData(bytes))!=BlueNoisePatch.RankHash)
            throw new InvalidOperationException("Invalid blue-noise table.");
        var data=new int[4096*4];
        for(int i=0;i<4096;i++)
        {
            if(i<nodes.Length) nodes[i].CopyTo(data,i*4);
            data[4*i+3]=BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i*2));
        }
        T Own<T>(T value) where T:IDisposable { _resources.Push(value); return value; }
        Texture2DDescription Desc(BindFlags flags)=>new()
        {
            Width=(uint)width,Height=(uint)height,ArraySize=1,MipLevels=1,
            Format=Format.B8G8R8A8_UNorm,SampleDescription=new(1,0),BindFlags=flags
        };
        try
        {
            _vs=Own(device.CreateVertexShader(Compile("Vertex","vs_5_0")));
            _ps=Own(device.CreatePixelShader(Compile("Pixel","ps_5_0")));
            if(!directOnly)
            {
                _commands=Own(device.CreateDeferredContext());
                _input=Own(device.CreateTexture2D(Desc(BindFlags.ShaderResource)));
                _output=Own(device.CreateTexture2D(Desc(BindFlags.RenderTarget)));
                _image=Own(device.CreateShaderResourceView(_input));
                _target=Own(device.CreateRenderTargetView(_output));
            }
            _phase=Own(device.CreateBuffer(16,BindFlags.ConstantBuffer));
            var desc=Desc(BindFlags.ShaderResource);
            desc.Width=desc.Height=64;
            desc.Format=Format.R32G32B32A32_SInt;
            desc.Usage=ResourceUsage.Immutable;
            fixed(int* ptr=data)
            {
                using var lut=device.CreateTexture2D(desc,new SubresourceData((nint)ptr,64*16));
                _table=Own(device.CreateShaderResourceView(lut));
            }
        }
        catch { Dispose(); throw; }
    }

    public void Apply(ID3D11DeviceContext context, ID3D11Texture2D captured, ID3D11Texture2D output,
        int originX, int originY, bool reverse, bool applicationPattern=false)
    {
        ObjectDisposedException.ThrowIf(_resources.Count==0,this);
        ArgumentNullException.ThrowIfNull(context);
        if(_commands==null || _input==null || _output==null || _image==null || _target==null)
            throw new InvalidOperationException("A direct-only shader cannot use the deferred Apply path.");
        void Validate(ID3D11Texture2D tex)
        {
            ArgumentNullException.ThrowIfNull(tex);
            var d=tex.Description;
            if(d.Width!=_width || d.Height!=_height || d.Format!=Format.B8G8R8A8_UNorm ||
                d.ArraySize!=1 || d.MipLevels!=1 || d.SampleDescription.Count!=1)
                throw new ArgumentException("Expected a single unscaled BGRA8 UNORM frame.");
        }
        if(applicationPattern && (!_direct17 || _precise19))throw new ArgumentException("RGB4 requires a direct table.");
        Validate(captured);
        Validate(output);
        ReadOnlySpan<int> phase=[((reverse?31:0)-(originX&63))&63,((reverse?17:0)-(originY&63))&63,_precise19?2:_direct17?1:0,applicationPattern?(reverse?2:1):0];
        var cmd=_commands;
        cmd.UpdateSubresource(phase,_phase);
        cmd.CopyResource(_input,captured);
        cmd.OMSetRenderTargets(_target);
        cmd.RSSetViewport(0,0,_width,_height);
        cmd.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        cmd.VSSetShader(_vs);
        cmd.PSSetShader(_ps);
        cmd.PSSetShaderResource(0,_image);
        cmd.PSSetShaderResource(1,_table);
        cmd.PSSetConstantBuffer(0,_phase);
        cmd.Draw(3,0);
        cmd.ClearState();
        cmd.CopyResource(output,_output);
        cmd.FinishCommandList(false,out var list).CheckError();
        using(list) context.ExecuteCommandList(list,true);
    }

    /// <summary>Validate once on creating or replacing a view pair. Does not bind
    /// the views or retain an additional reference to either texture.</summary>
    public void ValidateDirect18(ID3D11DeviceContext context,ID3D11ShaderResourceView input,
        ID3D11RenderTargetView output)
    {
        CheckViews(context,input,output);
        using var a=input.Resource;
        using var b=output.Resource;
        using var source=a.QueryInterface<ID3D11Texture2D>();
        using var dest=b.QueryInterface<ID3D11Texture2D>();
        if(source.NativePointer==dest.NativePointer || source.Device.ImmediateContext.NativePointer!=_immediate ||
            dest.Device.ImmediateContext.NativePointer!=_immediate)
            throw new ArgumentException("Expected separate input/output textures from the shader device.");
        void Check(Texture2DDescription desc)
        {
            if(desc.Width!=_width || desc.Height!=_height || desc.ArraySize!=1 ||
                desc.MipLevels!=1 || desc.SampleDescription.Count!=1 ||
                desc.Format!=Format.B8G8R8A8_UNorm)
                throw new ArgumentException("Expected matching 1:1 single-sampled BGRA8 UNORM frames.");
        }
        Check(source.Description);
        Check(dest.Description);
    }

    private void CheckViews(ID3D11DeviceContext context,ID3D11ShaderResourceView input,
        ID3D11RenderTargetView output)
    {
        ObjectDisposedException.ThrowIf(_resources.Count==0,this);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        if(context.NativePointer==0 || context.NativePointer!=_immediate)
            throw new ArgumentException("Use the shader device's dedicated immediate context.",nameof(context));
        ObjectDisposedException.ThrowIf(input.NativePointer==0,input);
        ObjectDisposedException.ThrowIf(output.NativePointer==0,output);
        var srv=input.Description;
        var rtv=output.Description;
        if(srv.Format!=Format.B8G8R8A8_UNorm || rtv.Format!=Format.B8G8R8A8_UNorm ||
            srv.ViewDimension!=ShaderResourceViewDimension.Texture2D ||
            rtv.ViewDimension!=RenderTargetViewDimension.Texture2D ||
            srv.Texture2D.MostDetailedMip!=0 || rtv.Texture2D.MipSlice!=0)
            throw new ArgumentException("Expected BGRA8 UNORM Texture2D views at mip zero.");
    }

    /// <summary>
    /// Draw directly into a pre-created RTV. The caller owns separate 1:1 BGRA8
    /// views validated by ValidateDirect18 and a dedicated immediate context in
    /// default state. This method never restores unrelated context state.
    /// </summary>
    public void DrawDirect18(ID3D11DeviceContext context,ID3D11ShaderResourceView input,
        ID3D11RenderTargetView output,int originX,int originY,bool reverse,bool applicationPattern=false,Dirty20? clip=null)
    {
        CheckViews(context,input,output);
        if(applicationPattern && (!_direct17 || _precise19))
            throw new ArgumentException("RGB4 requires a direct table.",nameof(applicationPattern));
        ReadOnlySpan<int> phase=stackalloc int[4]
        {
            ((reverse?31:0)-(originX&63))&63,((reverse?17:0)-(originY&63))&63,
            _precise19?2:_direct17?1:0,applicationPattern?(reverse?2:1):0
        };
        context.UpdateSubresource(phase,_phase);
        try
        {
            context.OMSetRenderTargets(output);
            if(clip is {} r)context.RSSetViewport(r.Left,r.Top,r.Right-r.Left,r.Bottom-r.Top);
            else context.RSSetViewport(0,0,_width,_height);
            context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            context.VSSetShader(_vs);
            context.PSSetShader(_ps);
            context.PSSetShaderResource(0,input);
            context.PSSetShaderResource(1,_table);
            context.PSSetConstantBuffer(0,_phase);
            context.Draw(3,0);
        }
        finally
        {
            // Release both external resources before the next capture / flip.
            context.PSUnsetShaderResources(0,2);
            context.PSUnsetConstantBuffer(0);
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
            ReadOnlySpan<int> phase=stackalloc int[4]{0,0,1,0};
            context.UpdateSubresource(phase,_phase);
            context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            context.VSSetShader(_vs);
            context.PSSetShader(_ps);
            context.PSSetShaderResource(1,_table);
            context.PSSetConstantBuffer(0,_phase);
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
        while(_resources.TryPop(out var item)) item.Dispose();
    }

    [DllImport("d3dcompiler_47.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern unsafe int D3DCompile(byte* source,nuint length,nint name,nint macros,nint include,
        [MarshalAs(UnmanagedType.LPStr)]string entry,[MarshalAs(UnmanagedType.LPStr)]string target,
        uint flags,uint secondary,out nint blob,out nint errors);

    private static unsafe byte[] Compile(string entry,string target)
    {
        static byte[] ReadBlob(nint blob)
        {
            var table=*(nint**)blob;
            var address=((delegate* unmanaged[Stdcall]<nint,byte*>)table[3])(blob);
            var length=((delegate* unmanaged[Stdcall]<nint,nuint>)table[4])(blob);
            return new ReadOnlySpan<byte>(address,checked((int)length)).ToArray();
        }
        var data=Encoding.ASCII.GetBytes(Source);
        fixed(byte* ptr=data)
        {
            int hr=D3DCompile(ptr,(nuint)data.Length,0,0,0,entry,target,0,0,out var code,out var errors);
            try
            {
                if(hr<0 || code==0) throw new InvalidOperationException(errors==0 ? "D3DCompile failed." :
                    Encoding.UTF8.GetString(ReadBlob(errors)).TrimEnd('\0'));
                return ReadBlob(code);
            }
            finally
            {
                if(code!=0) Marshal.Release(code);
                if(errors!=0) Marshal.Release(errors);
            }
        }
    }

    private const string Source="""
        Texture2D<float4> frame : register(t0);
        Texture2D<int4> tableData : register(t1);
        cbuffer Phase : register(b0) { int2 phase; int direct17; int pattern17; };
        float4 Vertex(uint i:SV_VertexID):SV_Position
        {
            return float4(i==1 ? 3 : -1, i==2 ? -3 : 1, 0, 1);
        }
        int3 node(int3 p)
        {
            if(any(p<4) || any(p>16)) return 0;
            p-=4;
            int k=p.x+13*(p.y+13*p.z);
            return tableData.Load(int3(k&63,k>>6,0)).xyz;
        }
        float4 Pixel(float4 pos:SV_Position):SV_Target
        {
            int2 xy=int2(pos.xy);
            int3 rgb=int3(frame.Load(int3(xy,0)).rgb*255.0+0.5);
            if(direct17!=0)
            {
                int low=min(rgb.r,min(rgb.g,rgb.b)), high=max(rgb.r,max(rgb.g,rgb.b));
                if(low<=12 || high>=76 || high-low>=48) return float4(rgb/255.0,1);
                // 264 = lcm(8,12,22). Compare the envelopes in exact integers.
                int x=min(8,low-12), y=min(12,76-high), z=min(22,48-high+low);
                int row=x*33<=min(y*22,z*12)?x:(y*22<=z*12?9+y:22+z);
                int3 dose=int3(tableData.Load(int3(rgb.r-12,row,0)).x,
                               tableData.Load(int3(rgb.g-12,row,0)).y,
                               tableData.Load(int3(rgb.b-12,row,0)).z);
                int ranking=tableData.Load(int3((xy+phase)&63,0)).w;
                if(direct17==2) return float4(((rgb*4096+dose+4095-ranking)>>12)/255.0,1);
                int threshold=ranking>>8;
                if(pattern17!=0)
                {
                    int2 local=(xy+phase-int2(pattern17==2?31:0,pattern17==2?17:0))&3;
                    int k=local.x+4*local.y;
                    // Four 4-bit ranks per row, low nibble first.
                    int bits=local.y==0 ? 0xa280 : local.y==1 ? 0x6e4c : local.y==2 ? 0x91b3 : 0x5d7f;
                    threshold=(bits>>(4*(k&3)))&15;
                    if(pattern17==2)threshold=15-threshold;
                }
                return float4(((rgb*16+dose+15-threshold)>>4)/255.0,1);
            }
            // Outside this box all eight corners have zero displacement.
            if(any(rgb<12) || any(rgb>67)) return float4(rgb/255.0,1);
            int3 p=rgb*64/255;
            int3 f=rgb*64-p*255;
            int hi=max(f.x,max(f.y,f.z)),lo=min(f.x,min(f.y,f.z));
            int mid=f.x+f.y+f.z-hi-lo;
            int3 a=int3(f==hi),b=int3(f>=mid);
            int3 s=(255-hi)*node(p)+(hi-mid)*node(p+a)+(mid-lo)*node(p+b)+lo*node(p+1);
            // 4096/4080 = 256/255; no half-way cases with an odd denominator.
            int3 q=rgb*4096+sign(s)*((abs(s)*256+127)/255);
            int rank=tableData.Load(int3((xy+phase)&63,0)).w;
            return float4(((q+4095-rank)>>12)/255.0,1);
        }
        """;
}
