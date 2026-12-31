using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SoftCal.App.Services;
using SoftCal.Windows.Displays;
using SoftCal.Windows.Patches;

namespace SoftCal.App;

public partial class MainWindow
{
    private readonly BlueStore _blueStore=new(Path.Combine(AppPaths.Root,"V21"));
    private Glass18? _desktop;
    private DisplayMonitor? _blueScreen;
    private BlueProfile? _blueProfile;
    private DispatcherTimer? _blueTimer;
    private bool _startingBlue;

    private void RefreshBlue()
    {
        if(BluePanel==null || MonitorList==null)return;
        var live=_desktop!=null;
        var saved=false;
        var screen=SelectedMonitor;
        if(!Simulated && screen!=null)
        {
            try{saved=_blueStore.Exists(BlueProfile.Key(screen));}catch(InvalidDataException){}
        }
        BluePanel.Visibility=(live || saved)?Visibility.Visible:Visibility.Collapsed;
        BlueStatus.Text=(live?Local("V21 active · Esc to stop","V21 正在校色 · Esc 停止"):
            Local("Saved V21 model","已保存 V21 模型"))+"  ·  "+(_blueScreen??screen)?.DeviceName;
        BlueToggle.Content=live?Local("Stop","停止"):Local("Enable V21","启用 V21");
        BlueRemove.Content=Local("Remove model","移除模型");
        BlueToggle.IsEnabled=!_startingBlue && (live || (!Busy && saved));
        BlueRemove.IsEnabled=!_startingBlue && !Busy && (live || saved);
    }

    private void LockForBlue(bool active)
    {
        foreach(UIElement item in BlueShell.Children)
            if(Grid.GetRow(item)==1)
            {
                if(active)item.IsEnabled=false;
                else item.ClearValue(IsEnabledProperty);
            }
    }

    private async void BlueMeasure_Click(object sender,RoutedEventArgs e)
    {
        if(!Busy && _desktop==null)await CalibrateV11Async(blue:true);
    }

    private async void BlueToggle_Click(object sender,RoutedEventArgs e)
    {
        if(_desktop!=null){StopBlue();return;}
        if(Busy || Simulated || SelectedMonitor is not {} screen || _startingBlue)return;
        try
        {
            var saved=_blueStore.Read(BlueProfile.Key(screen));
            if(MessageBox.Show(this,Local(
                "Process this SDR desktop locally while OpenScreenCal is running? Screen capture is required. Frames are not saved. Keep the measured brightness and display preset. Press Esc to stop.",
                "启用 V21 需要在本机实时捕获桌面，不保存画面。请保持测量时的亮度和色域预设。按 Esc 可停止。现在启用？"),
                "OpenScreenCal", MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
            await StartBlue(screen,saved);
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,"OpenScreenCal");}
    }

    private async Task StartBlue(DisplayMonitor screen,BlueProfile profile)
    {
        if(_desktop!=null || _startingBlue || !IsLoaded || _closeWhenIdle)return;
        MhcTrial.Preflight(screen);
        profile.ValidateFor(screen);
        if(!SameMonitor(screen))throw new InvalidDataException("Select the measured display.");
        _startingBlue=true;
        try
        {
            _blueScreen=screen;_blueProfile=profile;
            var layer=Glass18.Desktop21(screen,profile.Nodes);
            _desktop=layer;
            LockForBlue(true);
            RefreshBlue();
            await layer.Ready(CancellationToken.None);
            if(!ReferenceEquals(layer,_desktop))return;
            MhcTrial.Preflight(screen);
            profile.ValidateFor(screen);
            layer.StartContinuous();
            _blueTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
            _blueTimer.Tick+=BlueTick;
            _blueTimer.Start();
        }
        catch{StopBlue();throw;}
        finally{_startingBlue=false;RefreshBlue();}
    }

    private int _blueTicks;
    private void BlueTick(object? sender,EventArgs e)
    {
        if(_desktop is not {} layer || _blueScreen is not {} screen)return;
        try
        {
            if(!layer.Running)
            {
                var failure=layer.Error;
                StopBlue();
                if(failure!=null && failure is not OperationCanceledException)MessageBox.Show(this,failure.Message,"OpenScreenCal");
                return;
            }
            if(layer.WorkerSilence>3 || (layer.Presented==0 && layer.IdleSeconds>3))
                throw new InvalidOperationException("V21 capture stalled.");
            if(++_blueTicks%5==0)
            {
                MhcTrial.Preflight(screen);
                _blueProfile!.ValidateFor(screen);
            }
        }
        catch(Exception ex){StopBlue();MessageBox.Show(this,ex.Message,"OpenScreenCal");}
    }

    private void StopBlue()
    {
        if(_blueTimer!=null){_blueTimer.Stop();_blueTimer.Tick-=BlueTick;_blueTimer=null;}
        var layer=_desktop;
        if(layer==null)return;
        _desktop=null;_blueProfile=null;_blueScreen=null;_blueTicks=0;
        try{layer.HideImmediately();layer.Dispose();}
        catch(Exception ex){Log(ex.Message);}
        finally{LockForBlue(false);RefreshBlue();}
    }

    private void BlueRemove_Click(object sender,RoutedEventArgs e)
    {
        if(Busy || _startingBlue || (_blueScreen??SelectedMonitor) is not {} screen)return;
        if(MessageBox.Show(this,Local("Stop V21 and delete the model for this display? To recreate it, measure again.",
            "停止 V21 并删除这台显示器的校色模型？之后需要重新测量。"),"OpenScreenCal",MessageBoxButton.OKCancel,
            MessageBoxImage.Question)!=MessageBoxResult.OK)return;
        StopBlue();
        try{_blueStore.Remove(BlueProfile.Key(screen));RefreshBlue();}
        catch(Exception ex){MessageBox.Show(this,ex.Message,"OpenScreenCal");}
    }
}
