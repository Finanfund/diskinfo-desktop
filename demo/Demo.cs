// Reproducible, hardware-free capture of the production WPF visual tree.
// No desktop capture, window activation, mouse/keyboard injection or access to real SMART data.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DiskInfo {
    internal static class DemoSession {
        [STAThread] public static int Main(string[] args) {
            if(args.Length!=1){Console.Error.WriteLine("Usage: Demo.exe <new or empty frame directory>");return 2;}
            string output=Path.GetFullPath(args[0]);
            Directory.CreateDirectory(output);
            if(Directory.EnumerateFileSystemEntries(output).Any()){
                Console.Error.WriteLine("Refusing a nonempty output directory.");return 2;
            }
            var state=Path.Combine(Path.GetTempPath(),"DiskInfo.Demo-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(state);
            try{
                Thread.CurrentThread.CurrentCulture=CultureInfo.GetCultureInfo("zh-CN");
                Thread.CurrentThread.CurrentUICulture=CultureInfo.GetCultureInfo("zh-CN");
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                // A non-null fixture path enables preview mode and skips subscriptions, tray, timers and live drives.
                using(var ui=new MonitorWindow(state))ui.RecordFixture(output);
                return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally{
                foreach(var n in new[]{"history.db","history.db-wal","history.db-shm","settings.json"}){
                    try{File.Delete(Path.Combine(state,n));}catch(IOException){}
                }
                if(!Directory.EnumerateFileSystemEntries(state).Any())Directory.Delete(state);
            }
        }
    }
    internal sealed partial class MonitorWindow {
        internal void RecordFixture(string output){
            if(!preview)throw new InvalidOperationException("Recording is restricted to preview mode.");
            const int w=1184,h=800,fps=12,seconds=24;
            var a=new Drive{Index=0,Id="fixture-nvme",Model="Demo NVMe · 2 TB",Media="SSD",Bus="NVMe",Size=2000000000000L,Letters="S:",IsSystem=true};
            var b=new Drive{Index=1,Id="fixture-archive",Model="Demo Archive · 8 TB",Media="HDD",Bus="USB",IsHdd=true,Size=8000000000000L,Letters="T:",CanControl=false};
            disks=new List<Drive>{a,b}; selected=a;
            data[a.Id]=Smart.Parse("{'smart_status':{'passed':true},'model_name':'Demo NVMe · 2 TB','firmware_version':'DEMO-1','serial_number':'EXAMPLE-NVME-0001','nvme_smart_health_information_log':{'critical_warning':0,'temperature':41,'available_spare':100,'available_spare_threshold':10,'percentage_used':2,'data_units_read':48000000,'data_units_written':24000000,'host_reads':42000000,'host_writes':22000000,'power_cycles':64,'power_on_hours':1200,'media_errors':0}}".Replace('\'','"'),0,"nvme");
            data[b.Id]=Smart.Parse("{'smart_status':{'passed':true},'model_name':'Demo Archive · 8 TB','firmware_version':'DEMO-2','serial_number':'EXAMPLE-DISK-0002','rotation_rate':7200,'power_on_time':{'hours':2500},'power_cycle_count':65,'temperature':{'current':36},'ata_smart_attributes':{'table':[{'id':1,'name':'Raw_Read_Error_Rate','value':100,'worst':100,'thresh':6,'raw':{'value':0}},{'id':4,'name':'Start_Stop_Count','value':100,'worst':100,'thresh':0,'raw':{'value':70}},{'id':5,'name':'Reallocated_Sector_Ct','value':100,'worst':100,'thresh':10,'raw':{'value':0}},{'id':9,'name':'Power_On_Hours','value':97,'worst':97,'thresh':0,'raw':{'value':2500}},{'id':193,'name':'Load_Cycle_Count','value':99,'worst':99,'thresh':0,'raw':{'value':250}},{'id':194,'name':'Temperature_Celsius','value':100,'worst':94,'thresh':0,'raw':{'value':36}},{'id':197,'name':'Current_Pending_Sector','value':100,'worst':100,'thresh':0,'raw':{'value':0}}]}}".Replace('\'','"'),0,"sat");
            // Local wall-clock representation is fixed; the synthetic sampling timeline is not from a user.
            var end=new DateTime(2025,5,16,14,0,0,DateTimeKind.Local).ToUniversalTime();
            foreach(var drive in disks){
                long read=0,write=0;
                for(int i=0;i<=120;i++){
                    double phase=drive==a?0:0.9;
                    read+=(long)((2+Math.Sin(i*.12+phase)+Math.Pow(Math.Sin(i*.09+.2),8)*2.1)*180000000);
                    write+=(long)((1.1+.5*Math.Cos(i*.09+phase)+Math.Pow(Math.Sin(i*.14),6)*1.1)*95000000);
                    history.Append(drive.Id,end.AddMinutes((i-120)*.5),(int)Math.Round((drive==a?39:34)+3*Math.Sin(i*.07+phase)+Math.Sin(i*.2)),new Counters{ReadBytes=read,WriteBytes=write},30);
                }
            }
            Window.Width=w; Window.Height=h; range=0; lastSmart=end;
            Working(false); Render(); ChartControls();
            var grid=Find<Grid>("Layout");
            void Layout(){
                grid.Measure(new Size(w,h));grid.Arrange(new Rect(0,0,w,h));grid.UpdateLayout();
            }
            void RefreshFixturePlot(){
                var start=end.AddHours(-1);
                DisplayHistory(history.Query(selected.Id,start,end,540),start,end);
            }
            void Push(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
            RefreshFixturePlot(); Layout();
            var timer=Stopwatch.StartNew();
            using(var timeline=new StreamWriter(Path.Combine(output,"timestamps.csv"))){
                timeline.WriteLine("frame,elapsed_ms");
                for(int frame=0;frame<fps*seconds;frame++){
                    var wait=(int)(1000d*frame/fps-timer.Elapsed.TotalMilliseconds); if(wait>0)Thread.Sleep(wait);
                    double t=frame/(double)fps;
                    if(frame==3*fps){Push(plotTitles[1]);}
                    if(t>=3 && t<7){graphs[1].Inspect(end.AddMinutes(-50+38*(t-3)/4));}
                    if(frame==7*fps){graphs[1].Inspect(null);Push(plotTitles[1]);}
                    if(t>=7 && t<11){graphs[0].Inspect(end.AddMinutes(-50+40*(t-7)/4));}
                    if(frame==11*fps){
                        graphs[0].Inspect(null);
                        var tabs=Find<UniformGrid>("DriveTabs");
                        Push((Button)tabs.Children[1]);RefreshFixturePlot();
                        if(selected!=b)throw new Exception("Device selection failed");
                    }
                    if(frame==13*fps){Push(B("ShowDevice"));}
                    if(frame==16*fps){Push(B("HideDevice"));Push(B("Options"));}
                    if(frame==18*fps){Push(B("Theme"));RefreshFixturePlot();}
                    if(frame==20*fps){Push(B("Dismiss"));Push(B("Radix"));RefreshFixturePlot();}
                    if(t>=20.5){graphs[0].Inspect(end.AddMinutes(-45+28*(t-20.5)/3.5));}
                    if(frame==4*fps && focusedChart!=1)throw new Exception("Zoom failed");
                    if(frame==9*fps && (focusedChart!=-1 || !T("CursorTime").Text.Contains("就近采样")))throw new Exception("Linked inspection failed");
                    if(frame==14*fps && (Find<Border>("HardwareShade").Visibility!=Visibility.Visible || prefs.ShowSerial))throw new Exception("Mask or details failed");
                    if(frame==19*fps && (!prefs.Light || Find<Border>("Shade").Visibility!=Visibility.Visible))throw new Exception("Theme failed");
                    Layout();
                    var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
                    var under=new DrawingVisual();using(var dc=under.RenderOpen())dc.DrawRectangle(Brush("Base"),null,new Rect(0,0,w,h));
                    bitmap.Render(under);bitmap.Render(grid);
                    var encoder=new JpegBitmapEncoder{QualityLevel=94};encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using(var f=File.Create(Path.Combine(output,frame.ToString("D4",CultureInfo.InvariantCulture)+".jpg")))encoder.Save(f);
                    timeline.WriteLine(frame+","+timer.ElapsedMilliseconds);
                }
            }
            Console.WriteLine("Captured "+(fps*seconds)+" actual WPF frames. Synthetic drives only.");
        }
    }
}
