using System.IO;
using SoftCal.App.Services;
using Xunit;

namespace SoftCal.App.Tests;

public sealed class BlueStoreTests
{
    private static readonly string Key=new('A',64);
    private static BlueProfile Model(int dose=0)=>BlueProfile.Seal(Key,3200,2000,165,"SDR",
        Enumerable.Range(0,45*64).Select(_=>new[]{dose,0,0}).ToArray());

    [Fact]
    public void OnlyTheMeasuredDisplayAndSettingsCanUseTheModel()
    {
        var p=Model();
        p.Validate(Key,3200,2000,165,"SDR");
        Assert.Throws<InvalidDataException>(()=>p.Validate(new string('B',64),3200,2000,165,"SDR"));
        Assert.Throws<InvalidDataException>(()=>p.Validate(Key,2560,1600,165,"SDR"));
        Assert.Throws<InvalidDataException>(()=>p.Validate(Key,3200,2000,60,"SDR"));
        Assert.Throws<InvalidDataException>(()=>p.Validate(Key,3200,2000,165,"other"));
        p.Nodes[0][0]=1;
        Assert.Throws<InvalidDataException>(()=>p.Validate(Key,3200,2000,165,"SDR"));
        Assert.Throws<InvalidDataException>(()=>Model(29));
    }

    [Fact]
    public void SaveReopenReplaceRemoveAndRejectDamagedData()
    {
        string folder=Directory.CreateTempSubdirectory("SoftCal-model-").FullName;
        try
        {
            var store=new BlueStore(folder);
            Assert.False(store.Exists(Key));
            store.Save(Model());
            Assert.True(store.Exists(Key));
            var reopened=new BlueStore(folder);
            Assert.Equal(0,reopened.Read(Key).Nodes[0][0]);
            reopened.Save(Model(3));
            Assert.Equal(3,store.Read(Key).Nodes[0][0]);
            Assert.Throws<InvalidDataException>(()=>store.Remove("../other"));
            File.WriteAllText(Path.Combine(folder,Key+".json"),"null");
            Assert.Throws<InvalidDataException>(()=>store.Read(Key));
            store.Remove(Key);
            Assert.False(reopened.Exists(Key));
        }
        finally{Directory.Delete(folder,true);}
    }
}
