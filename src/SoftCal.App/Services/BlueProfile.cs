using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SoftCal.Core.Measurement;
using SoftCal.Windows.Displays;
using SoftCal.Windows.ColorManagement;

namespace SoftCal.App.Services;

// The desktop correction is only a model. Windows profile associations are never
// changed when enabling, stopping, or forgetting it.
internal sealed record BlueProfile(int Version,string Screen,int Width,int Height,double Refresh,
    string WindowsState,string Rank,int[][] Nodes,string Digest)
{
    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));

    internal static string Key(DisplayMonitor monitor)
    {
        if(monitor.Edid is not { Length:>0 } edid || string.IsNullOrWhiteSpace(monitor.MonitorDevicePath))
            throw new InvalidDataException("Missing display identity.");
        return Hash(Encoding.UTF8.GetBytes(Convert.ToHexString(edid)+"|"+monitor.MonitorDevicePath));
    }

    private static string State(DisplayMonitor monitor)
    {
        var target=DisplayTarget.Of(monitor)??throw new InvalidDataException("Display unavailable.");
        var key=PerUserProfiles.DeviceKey(monitor)??throw new InvalidDataException("Display profile unavailable.");
        return Hash(JsonSerializer.SerializeToUtf8Bytes(new{scope=PerUserProfiles.IsOn(key),
            current=DisplayProfileAssociation.GetDefault(target),system=DisplayProfileAssociation.GetDefault(target,true)}));
    }

    internal static BlueProfile Create(DisplayMonitor screen,int[][] nodes)
        =>Seal(Key(screen),screen.Bounds.Width,screen.Bounds.Height,screen.RefreshRateHz??0,State(screen),nodes);

    internal static BlueProfile Seal(string key,int width,int height,double hz,string baseline,int[][] nodes)
    {
        var p=new BlueProfile(21,key,width,height,hz,baseline,BlueNoisePatch.RankHash,nodes,"");
        p=p with{Digest=p.Checksum()};
        p.Validate(key,width,height,hz,baseline);
        return p;
    }
    private string Checksum()=>Hash(JsonSerializer.SerializeToUtf8Bytes(this with{Digest=""}));

    internal void Validate(string key,int width,int height,double hz,string baseline)
    {
        if(Version!=21 || Screen!=key || Width!=width || Height!=height || width<64 || height<64 ||
           !double.IsFinite(hz) || hz<=0 || Refresh!=hz || WindowsState!=baseline || Rank!=BlueNoisePatch.RankHash ||
           Nodes is not {Length:2880} || Nodes.Any(n=>n is not {Length:3} || n.Any(v=>v is < -28 or >28)) ||
           Digest!=Checksum())throw new InvalidDataException("V21 display, settings, or model changed. Measure again.");
    }
    internal void ValidateFor(DisplayMonitor m)
    {
        if(m.AdvancedColor is not {AdvancedColorActive:false,BitsPerColorChannel:8})
            throw new InvalidDataException("V21 requires 8-bit SDR.");
        Validate(Key(m),m.Bounds.Width,m.Bounds.Height,m.RefreshRateHz??0,State(m));
    }
}

internal sealed class BlueStore(string folder)
{
    private string FileOf(string key)
    {
        if(key.Length!=64 || !key.All(Uri.IsHexDigit))throw new InvalidDataException("Invalid screen key.");
        return Path.Combine(folder,key+".json");
    }
    internal bool Exists(string key)=>File.Exists(FileOf(key));
    internal BlueProfile Read(string key)
    {
        var f=new FileInfo(FileOf(key));
        if(!f.Exists || f.Length is <1 or >200000 || f.LinkTarget!=null)throw new InvalidDataException("Missing or invalid V21 file.");
        var p=JsonSerializer.Deserialize<BlueProfile>(File.ReadAllBytes(f.FullName))??throw new InvalidDataException("Invalid V21 file.");
        p.Validate(key,p.Width,p.Height,p.Refresh,p.WindowsState);
        return p;
    }
    internal void Save(BlueProfile p)
    {
        p.Validate(p.Screen,p.Width,p.Height,p.Refresh,p.WindowsState);
        string file=FileOf(p.Screen);
        Directory.CreateDirectory(folder);
        string temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
        try{
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                JsonSerializer.Serialize(stream,p);stream.Flush(true);
            }
            File.Move(temp,file,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal void Remove(string key)=>File.Delete(FileOf(key));
}
