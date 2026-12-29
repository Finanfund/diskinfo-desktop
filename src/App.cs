using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using WinForms = System.Windows.Forms;

[assembly: AssemblyTitle("DISK info")]
[assembly: AssemblyDescription("本地硬盘健康监控与读写历史")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace DiskInfo
{
    internal static class Program
    {
        internal static bool Elevated => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        [STAThread]
        public static int Main(string[] args)
        {
            try {
                Directory.CreateDirectory(Preferences.Root);
                if(args.Contains("--check")) return Probe.Check();
                using(var guard = new Mutex(false, @"Local\DiskInfoDesktop.0650E43D"))
                using(var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DiskInfoDesktop.Show.0650E43D"))
                {
                    bool acquired;
                    try { acquired = guard.WaitOne(args.Contains("--relaunch") ? 12000 : 0); }
                    catch(AbandonedMutexException){acquired=true;}
                    if(!acquired){signal.Set();return 0;}
                    try{
                        var app = new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
                        int preferredIndex=-1;
                        if(args.Contains("--relaunch") && args.Length==2 && int.TryParse(args[1],out int requested)) preferredIndex=requested;
                        using(var ui=new MonitorWindow(preferredIndex:preferredIndex)){
                            ui.ReportFirstSample=args.Contains("--report-first-sample");
                            if(args.Contains("--no-activate"))ui.Window.ShowActivated=false;
                            var request = ThreadPool.RegisterWaitForSingleObject(signal,(o,t)=>ui.Window.Dispatcher.BeginInvoke(new Action(ui.Restore)),null,-1,false);
                            try{ return app.Run(ui.Window); }
                            finally{ request.Unregister(null); }
                        }
                    } finally{ guard.ReleaseMutex(); }
                }
            } catch(Exception ex){
                MessageBox.Show("程序无法继续运行。\n\n"+ex.GetBaseException().Message,"DISK info",MessageBoxButton.OK,MessageBoxImage.Error);
                return 1;
            }
        }
    }

    internal sealed partial class MonitorWindow : IDisposable
    {
        internal readonly Window Window;
        internal bool ReportFirstSample;
        readonly Preferences prefs;
        readonly string settings;
        readonly History history;
        readonly DispatcherTimer timer = new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
        readonly bool preview;
        WinForms.NotifyIcon tray;
        System.Drawing.Icon icon;
        readonly Dictionary<string,SmartData> data=new Dictionary<string,SmartData>();
        List<Drive> disks = new List<Drive>();
        Drive selected;
        SmartData Info(Drive d) => data.TryGetValue(d.Id,out var v)? v:new SmartData();
        bool busy, powerBusy, quitting, disposed, deviceChanged, queuedScan, queuedRefresh;
        DateTime lastSmart, nextSmart, nextIo, changedAt;
        int page,tabSlots,range=1,generation;
        bool compactTabs;
        bool hex;
        readonly Trend[] graphs=new Trend[3];
        readonly TextBlock[] plotValues=new TextBlock[3];
        readonly Button[] plotTitles=new Button[3];
        readonly Border[] chartBoxes=new Border[3];
        readonly string[] summaries=new string[3];
        int focusedChart=-1;
        string shownHistory;
        T Find<T>(string key) where T:class => (T)Window.FindName(key);
        Button B(string name)=>Find<Button>(name);
        TextBlock T(string name)=>Find<TextBlock>(name);
        void Click(string name,Action call) { B(name).Click+=(s,e)=>call(); }
        static string FileName => Assembly.GetExecutingAssembly().Location;
        static bool Admin => Program.Elevated;

        int firstIndex;
        internal MonitorWindow(string testRoot=null, bool liveCheck=false,int preferredIndex=-1)
        {
            firstIndex=preferredIndex;
            preview = testRoot!=null && !liveCheck;
            var root = testRoot ?? Preferences.Root;
            settings=Path.Combine(root,"settings.json");
            prefs=Preferences.Load(settings);
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window=(Window)XamlReader.Load(stream);
            history=new History(Path.Combine(root,"history.db"));
            Window.Height=Math.Max(Window.MinHeight,Math.Min(Window.Height,SystemParameters.WorkArea.Height-24));
            Window.Width=Math.Max(Window.MinWidth,Math.Min(Window.Width,SystemParameters.WorkArea.Width-24));
            icon=System.Drawing.Icon.ExtractAssociatedIcon(FileName);
            Window.Icon=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            Find<Image>("Logo").Source=Window.Icon;
            Theme();
            BuildCharts();
            Click("Close",()=>Window.Close());
            Click("Minimize",()=>Window.WindowState=WindowState.Minimized);
            Click("Maximize",()=>Window.WindowState=Window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized);
            Window.StateChanged+=(s,e)=>{
                bool max=Window.WindowState==WindowState.Maximized;
                B("Maximize").Content=max?"\uE923":"\uE922";
                Find<Grid>("Layout").Margin=new Thickness(max?7:0);
            };
            Click("Options",Options);
            Click("ShowDevice",DeviceDetails);
            Click("HideDevice",Dismiss);
            Click("Interval",Options);
            Click("Dismiss",Dismiss);
            Click("Quit",Quit);
            Click("Theme",()=>{prefs.Light=!prefs.Light;Save();Theme();Options();Render();});
            Click("Privacy",()=>{prefs.ShowSerial=!prefs.ShowSerial;Save();Options();Render();});
            Click("TrayMode",()=>{prefs.Tray=!prefs.Tray;Save();Options();});
            Click("Prev",()=>{page--;Tabs();});
            Click("Next",()=>{page++;Tabs();});
            Find<Grid>("DriveStrip").SizeChanged+=(s,e)=>{
                if(e.WidthChanged && !disposed)Tabs(sizing:true);
            };
            Click("Refresh",()=>Refresh(true,false));
            Click("Detect",()=>Refresh(true,true));
            Click("Rescan",()=>{Dismiss();Refresh(true,true);});
            B("Rescan").ToolTip="重新检测硬盘列表  (F6)";
            Click("Elevate",Elevate);
            Click("Copy",Copy);
            Click("Power",Power);
            Click("Radix",()=>{hex=!hex;Table();});
            B("Elevate").Visibility=Admin?Visibility.Collapsed:Visibility.Visible;
            Find<Border>("Shade").MouseLeftButtonDown+=(s,e)=>{if(e.OriginalSource==Find<Border>("Shade"))Dismiss();};
            Find<Border>("HardwareShade").MouseLeftButtonDown+=(s,e)=>{if(e.OriginalSource==Find<Border>("HardwareShade"))Dismiss();};
            Window.PreviewKeyDown+=(s,e)=>{
                if(Keyboard.Modifiers!=ModifierKeys.None)return;
                switch(e.Key){
                    case Key.F5: case Key.F6:
                        e.Handled=true;
                        if(!e.IsRepeat){Dismiss();Refresh(true,e.Key==Key.F6);}
                        break;
                    case Key.Escape:
                        if(Find<Border>("Shade").Visibility==Visibility.Visible || Find<Border>("HardwareShade").Visibility==Visibility.Visible)Dismiss();
                        else if(focusedChart>=0)FocusChart(-1);
                        e.Handled=true;break;
                }
            };
            if(preview)return;
            tray=new WinForms.NotifyIcon {Icon=icon, Text="DISK info", Visible=!liveCheck};
            var menu=new WinForms.ContextMenuStrip();
            menu.Items.Add("打开 DISK info",null,(s,e)=>Restore());
            menu.Items.Add("刷新数据   F5",null,(s,e)=>Refresh(true,false));
            menu.Items.Add("重新检测硬盘   F6",null,(s,e)=>Refresh(true,true));
            menu.Items.Add("退出监控",null,(s,e)=>Quit());
            tray.ContextMenuStrip=menu;
            tray.MouseClick+=(s,e)=>{if(e.Button==WinForms.MouseButtons.Left)Restore();};
            Window.Closing+=(s,e)=>{
                if(quitting)return;
                if(powerBusy || prefs.Tray){e.Cancel=true;Window.Hide();}
            };
            Window.SourceInitialized+=(s,e)=>((HwndSource)PresentationSource.FromVisual(Window)).AddHook(Message);
            Window.Loaded+=(s,e)=>{if(!timer.IsEnabled){Refresh(true,true); timer.Start();}};
            timer.Tick+=(s,e)=>{
                if(busy || disposed)return;
                var now=DateTime.UtcNow;
                if(deviceChanged && (now-changedAt).TotalSeconds>=3 && prefs.Paused.Count==0)Refresh(true,true);
                else if(now>=nextSmart || now>=nextIo || (lastSmart-now).TotalMinutes>1)Refresh(now>=nextSmart || now<lastSmart,false);
            };
        }
        IntPtr Message(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled)
        {
            // DBT_DEVICEARRIVAL / DBT_DEVICEREMOVECOMPLETE. Defer probing until devices settle.
            if(msg==0x219 && (w.ToInt64()==0x8000 || w.ToInt64()==0x8004)){
                deviceChanged=true; changedAt=DateTime.UtcNow;
            }
            return IntPtr.Zero;
        }
        internal void Restore()
        {
            if(disposed)return;
            Window.Show();
            if(Window.WindowState==WindowState.Minimized)Window.WindowState=WindowState.Normal;
            Window.Activate();
            UpdatePlot();
        }
        void Quit()
        {
            if(powerBusy){Notify("正在执行硬盘操作，请稍后再退出。",true);return;}
            quitting=true;timer.Stop(); Window.Close();
        }
        public void Dispose()
        {
            disposed=true;generation++;
            timer.Stop();
            if(tray!=null){tray.Visible=false;tray.ContextMenuStrip?.Dispose();tray.Dispose();}
            icon?.Dispose();
            history.Dispose();
        }
        bool Save()
        {
            try{prefs.Save(settings);return true;}
            catch(Exception e){MessageBox.Show(Window,"无法保存设置。\n"+e.Message,"DISK info");return false;}
        }
        void Elevate()
        {
            if(busy || preview)return;
            try {
                Process.Start(new ProcessStartInfo(FileName,"--relaunch "+(selected?.Index??-1)){UseShellExecute=true,Verb="runas",WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory});
                Quit();
            }catch(Win32Exception ex){Notify(ex.NativeErrorCode==1223?"已取消管理员授权。":ex.Message,true);}
        }
        void Working(bool value)
        {
            busy=value;
            foreach(var key in new[]{"Refresh","Detect","Rescan","Power","Elevate"}) B(key).IsEnabled=!busy;
            if(value)T("Updated").Text=powerBusy?"正在检查设备…":"正在刷新…";
            else {
                T("Updated").Text=lastSmart==default(DateTime)?"尚未更新":"SMART  "+lastSmart.ToLocalTime().ToString("HH:mm:ss");
                Actions();
            }
        }

        async void Refresh(bool smart, bool enumerate)
        {
            if(disposed || preview || powerBusy)return;
            if(busy){queuedRefresh|=smart;queuedScan|=enumerate;return;}
            Working(true);
            var now=DateTime.UtcNow;
            string error=null;
            nextIo=now.AddSeconds(lastSmart==default(DateTime) ? 6 : 60);
            if(smart)nextSmart=now.AddMinutes(prefs.Minutes);
            try{
                // A hot plug can re-use a disk number. Never issue SMART to cached numbers then.
                if(deviceChanged)enumerate=smart=true;
                if(enumerate){
                    var pendingChange=changedAt;
                    var fresh=await Task.Run(()=>Drives.Enumerate());
                    deviceChanged=changedAt!=pendingChange;
                    if(disposed)return;
                    foreach(var d in disks.Where(old=>!fresh.Any(n=>n.Id==old.Id && n.Index==old.Index))){
                        history.Break(d.Id);data.Remove(d.Id);
                    }
                    disks=fresh;
                    foreach(var disk in disks)if(!prefs.ShouldPoll(disk))Drives.RestorePausedMedia(disk);
                    selected=disks.FirstOrDefault(d=>d.Id==selected?.Id)??disks.FirstOrDefault(d=>d.Index==firstIndex)??disks.FirstOrDefault();
                    firstIndex=-1;
                    Tabs(reveal:true);
                }
                var active=disks.Where(prefs.ShouldPoll).ToArray();
                var updates=new Dictionary<string,SmartData>();
                if(smart){
                    foreach(var d in active){
                        if(disposed || deviceChanged)break;
                        var value=await Task.Run(()=>Smart.Read(d));
                        if(disposed || deviceChanged)break;
                        Drives.ApplyMedia(d,value);
                        updates[d.Id]=value;
                    }
                    if(disposed)return;
                    if(!deviceChanged){
                        foreach(var pair in updates)data[pair.Key]=pair.Value;
                        lastSmart=DateTime.UtcNow;
                    }
                }
                Dictionary<int,Counters> counts=null;
                try{counts=await Task.Run(()=>Drives.Traffic());}
                catch(Exception ex){error="读写计数暂不可用 · "+ex.Message;}
                if(disposed)return;
                if(deviceChanged){
                    foreach(var d in disks)history.Break(d.Id);
                    Notify("硬盘列表已变化，请按 F6 重新检测。",true);return;
                }
                var stamp=DateTime.UtcNow;
                await Task.Run(()=>{
                    foreach(var d in active){
                        Counters c=null;
                        counts?.TryGetValue(d.Index,out c);
                        history.Append(d.Id,stamp,updates.TryGetValue(d.Id,out var snap)?snap.Temperature:null,c,60);
                    }
                });
                if(disposed)return;
                if(smart || enumerate)Render();else if(Window.IsVisible)UpdatePlot();
                if(smart && ReportFirstSample){
                    ReportFirstSample=false;
                    var rows=disks.Select(d=>new {d.Letters,d.Media,Health=prefs.ShouldPoll(d)?HealthLabel(d,Info(d)):"已暂停",
                        Paused=!prefs.ShouldPoll(d),SmartAttributes=Info(d).Rows.Count}).ToArray();
                    var report=new {At=DateTime.Now.ToString("s"),Admin,Minutes=prefs.Minutes,Mode="SMART-only",Drives=rows,
                        Version=Assembly.GetExecutingAssembly().GetName().Version.ToString(),Charts=chartBoxes.Count(x=>x.Visibility==Visibility.Visible),
                        DeviceDetailsOpen=Find<Border>("HardwareShade").Visibility==Visibility.Visible};
                    try{File.WriteAllText(Path.Combine(Preferences.Root,"first-sample.json"),
                        new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(report));}
                    catch(IOException){}catch(UnauthorizedAccessException){}
                }
                if(error!=null)Notify(error,true);
            }catch(Exception ex){if(!disposed)Notify("刷新失败 · "+ex.GetBaseException().Message,true);}
            finally{
                if(!disposed){
                    Working(false);
                    if(queuedRefresh || queuedScan){
                        var scan=queuedScan;
                        queuedRefresh=queuedScan=false;
                        _ = Window.Dispatcher.BeginInvoke(new Action(()=>Refresh(true,scan)));
                    }
                }
            }
        }

        async void Power()
        {
            var d=selected;
            if(busy || d==null || !Drives.Allowed(d) || preview)return;
            if(!Admin){Elevate();return;}
            bool stop=prefs.ShouldPoll(d);
            var smart=Info(d);
            if(stop && !Drives.SameAta(d,smart,smart)){Notify("未能确认机械硬盘身份，无法安全停转。",true);return;}
            if(stop && MessageBox.Show(Window,Label(d)+"  "+Model(d)+"  "+Capacity(d.Size)+
                "\n\n请先保存文件并停止读写。检测到活动将取消停转。硬盘仍会挂载，资源管理器或其他监控程序可能再次唤醒它。\n\n停转后将暂停此盘的 SMART 查询，直到你选择「唤醒并恢复」。",
                "确认停转这块硬盘？",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            if(busy || deviceChanged || d!=selected || (stop && smart!=Info(d))){Notify("设备状态已变，请重新确认。",true);return;}
            powerBusy=true;
            Working(true);
            string failure=null;
            try{
                if(stop){
                    // Persist the pause before sending a power command, including in the event of a crash.
                    Preferences.Enable(prefs.Paused,d.Id,true);
                    if(!Save()){prefs.Paused.Remove(d.Id);return;}
                    history.Break(d.Id);
                    failure=await Task.Run(()=>Drives.Standby(d,smart));
                    if(failure!=null && !failure.Contains("无法确认待机结果")){
                        prefs.Paused.Remove(d.Id);Save();
                    }
                }else{
                    failure=await Task.Run(()=>Drives.WakeManually(d));
                    if(failure==null){prefs.Paused.Remove(d.Id);if(!Save()){prefs.Paused.Add(d.Id);failure="已读取硬盘，但恢复监控设置保存失败。";}}
                }
            }catch(Exception e){failure=e.GetBaseException().Message;}
            finally{powerBusy=false;Working(false);}
            Render();
            if(failure!=null)Notify(failure,true);
            else if(!stop)Refresh(true,false);
        }
    }
}
