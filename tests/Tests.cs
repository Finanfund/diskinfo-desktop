using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DiskInfo
{
    internal sealed partial class MonitorWindow
    {
        static void Check(bool ok,string m){ if(!ok)throw new Exception(m); }
        internal void Demo(bool pictures)
        {
            var d=new Drive{ Index=0,Id="drive0",Model="Northstar Demo NVMe 2 TB",Media="SSD",Bus="NVMe",Size=2000000000000,Letters="C:",IsSystem=true };
            var h=new Drive{ Index=2,Id="drive2",Model="Meadow Demo Archive HDD",Media="HDD",Bus="USB",IsHdd=true,Size=8000000000000,Letters="F:",CanControl=true };
            disks=new List<Drive>{d,new Drive{Index=1,Id="drive1",Model="Harbor Demo SSD",Media="SSD",Bus="NVMe",Letters="D:"},h};
            selected=d;
            var nvme=Smart.Parse("{'smart_status':{'passed':true},'nvme_version':{'string':'2.0'},'model_name':'Northstar Demo NVMe 2 TB','firmware_version':'DEMO1.0','serial_number':'TEST00000000','nvme_smart_health_information_log':{'critical_warning':0,'temperature':46,'available_spare':100,'available_spare_threshold':1,'percentage_used':2,'data_units_read':48000000,'data_units_written':24000000,'host_reads':42000000,'host_writes':22000000,'power_cycles':64,'power_on_hours':244,'media_errors':0}}".Replace('\'','"'),0,"nvme");
            data[d.Id]=nvme;
            data["drive1"]=new SmartData{Temperature=37,State=Condition.Good};
            var ata=new SmartData{Temperature=40,State=Condition.Good,Serial="TEST00001111",Firmware="0102",Rpm=7200,Interface="SATA",Cycles=196,Hours=1500,TotalReadBytes=8200L<<30,TotalWriteBytes=4100L<<30};
            for(int i=0;i<20;i++)ata.Rows.Add(new AttributeRow{Id=(i+1).ToString("X2"),Name=new[]{"底层读取错误率","吞吐性能","主轴起转时间","启停次数","重映射扇区数","寻道错误率"}[i%6],State=Condition.Good,Current="100",Worst="100",Threshold="50",Raw=i.ToString()});
            data[h.Id]=ata;
            var now=DateTime.UtcNow;
            foreach(var drive in new[]{d,h}){
                long total=0;
                for(int i=0;i<=60;i++){
                    total+=(long)((1.5+Math.Sin(i*.21)+i%7*.12)*70000000);
                    history.Append(drive.Id,now.AddMinutes(i-60), (int)(42+Math.Sin(i*.23)*3+Math.Sin(i*.79)*1.3+i*.06),new Counters{ReadBytes=total,WriteBytes=total/3},60);
                }
            }
            lastSmart=now;range=0;Working(false);Render();
            Check(Find<StackPanel>("Rows").Children.Count==nvme.Rows.Count && nvme.Rows.Count>10,"attribute table");
            Check(B("Power").Visibility==Visibility.Collapsed,"no SSD standby");
            void Frame(string file,History source=null,DateTime? end=null,DateTime? point=null){
                var host=Find<Grid>("Layout");
                host.Measure(new Size(Window.Width,Window.Height));
                host.Arrange(new Rect(0,0,Window.Width,Window.Height));
                host.UpdateLayout();
                var until=end??now;
                var list=(source??history).Query(selected.Id,until-Spans[range],until,540);
                DisplayHistory(list,until-Spans[range],until);
                if(point.HasValue)InspectTime(point);
                host.UpdateLayout();
                if(!pictures)return;
                var png=new PngBitmapEncoder();
                var surface=new RenderTargetBitmap((int)Window.Width,(int)Window.Height,96,96,PixelFormats.Pbgra32);
                var visual=new DrawingVisual();
                using(var draw=visual.RenderOpen())draw.DrawRectangle(Brush("Base"),null,new Rect(0,0,Window.Width,Window.Height));
                surface.Render(visual);surface.Render(host);
                png.Frames.Add(BitmapFrame.Create(surface));
                using(var stream=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,file+".png")))png.Save(stream);
            }
            Frame("dark");
            Check(Find<Border>("HardwareShade").Visibility==Visibility.Collapsed &&
                Find<Grid>("Facts").Children.Count==0,"no identifiers in main view");
            string ActualText(string key)=>string.Concat(T(key).Inlines.OfType<System.Windows.Documents.Run>().Select(r=>r.Text));
            Check(ActualText("PowerHours").Contains("244") && ActualText("TotalRead").Contains("GiB") && ActualText("TotalWrite").Contains("GiB"),"lifetime counters: "+ActualText("PowerHours")+"/"+ActualText("TotalRead")+"/"+ActualText("TotalWrite"));
            Check(graphs.All(g=>g.ActualWidth>180 && g.ActualHeight>68) && summaries.All(s=>s!="—"),"three plotted series");
            InspectTime(now.AddMinutes(-10));
            Check(T("CursorTime").Text.Contains("就近采样") && plotValues[0].Text.Contains("°C") && plotValues[2].Text.Contains("/s"),"linked chart cursor");
            InspectTime(null);
            Check(plotValues[1].Text==summaries[1],"summary after hover");
            plotTitles[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Frame("expanded");
            Check(focusedChart==1 && graphs[1].ActualWidth>Window.Width-90 && chartBoxes[0].Visibility==Visibility.Collapsed,"expanded read chart");
            plotTitles[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(focusedChart==-1 && chartBoxes.All(x=>x.Visibility==Visibility.Visible),"restore three charts");
            B("ShowDevice").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Frame("device");
            var details=Find<Grid>("Facts").Children.OfType<TextBlock>().Select(t=>t.Text);
            Check(!Find<Grid>("MainBody").IsEnabled && details.Contains("序列号") && details.Any(s=>s.Contains("••••")) && !details.Contains(nvme.Serial),"details masked");
            B("HideDevice").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Find<Grid>("MainBody").IsEnabled,"return to dashboard");
            if(pictures){
                var builds=graphs.Select(g=>g.GeometryBuilds).ToArray();
                var plotRoot=Find<Border>("ChartsPanel");
                for(int j=0;j<12;j++){
                    InspectTime(now.AddMinutes(-4*j));
                    plotRoot.UpdateLayout();
                    var surface=new RenderTargetBitmap((int)plotRoot.ActualWidth,(int)plotRoot.ActualHeight,96,96,PixelFormats.Pbgra32);
                    surface.Render(plotRoot);
                }
                Check(builds.SequenceEqual(graphs.Select(g=>g.GeometryBuilds)) && builds.All(v=>v>0),"hover reused static chart drawings");
                InspectTime(null);
            }
            var tabs=Find<System.Windows.Controls.Primitives.UniformGrid>("DriveTabs");
            string CardStatus(int index){
                var grid=(Grid)((Button)tabs.Children[index]).Content;
                var middle=(StackPanel)grid.Children[1];
                return ((TextBlock)((StackPanel)middle.Children[1]).Children[1]).Text;
            }
            Check(T("Health").Text=="良好 (98%)" && CardStatus(0)==T("Health").Text,"SSD life in both views");
            Check(CardStatus(1)=="良好" && CardStatus(2)=="良好","no invented life");
            Check(HealthLabel(d,new SmartData{State=Condition.Caution,Life=0})=="注意 (0%)","zero remaining life");
            Check(HealthLabel(h,new SmartData{State=Condition.Good,Life=100})=="良好","HDD never shows SSD life");
            Check(tabs.Children.Count==3 && B("Next").Visibility==Visibility.Collapsed,"three drives");
            var original=disks.ToList();
            for(int i=3;i<8;i++){
                var extra=new Drive{Index=i,Id="drive"+i,Letters=(char)('G'+i-3)+":",Bus=i==3?"USB":"NVMe",
                    Media="SSD",Model="Demo SSD "+i,Size=1024000000000};
                disks.Add(extra);
                data[extra.Id]=new SmartData{State=Condition.Good,Temperature=30+i};
                if(i==3 || i==4 || i==5){
                    Window.Width=1707;Render();Frame("wide-"+disks.Count);
                    Check(tabs.Children.Count==i+1 && B("Prev").Visibility==Visibility.Collapsed &&
                        B("Next").Visibility==Visibility.Collapsed,"wide window fits "+disks.Count);
                    if(i==4){
                        Window.Width=1080;Frame("default-five");
                        Check(tabs.Children.Count==5 && compactTabs,"five compact cards at default width");
                        var card=(Button)tabs.Children[4];
                        card.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check(selected==extra && page==0,"select fifth drive");
                        Window.Width=875;Frame("narrow-last");
                        Check(page==1 && tabSlots==3 && tabs.Children.Count==2 &&
                            B("Prev").IsEnabled && !B("Next").IsEnabled,"resize keeps selected drive visible");
                        B("Prev").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check(page==0 && !B("Prev").IsEnabled && B("Next").IsEnabled,"browse previous");
                        Tabs(reveal:true);
                        Check(page==1 && selected==extra,"rescan reveals selected disk");
                        Window.Width=1080;Frame("default-selected");
                        Check(page==0 && tabs.Children.Count==5 && B("Next").Visibility==Visibility.Collapsed,
                            "resize restores all five");
                    }
                }
            }
            Tabs(reveal:true);Frame("wide-overflow");
            Check(tabSlots==6 && B("Next").IsEnabled,"overflow uses space after reserving arrows");
            B("Next").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(tabs.Children.Count==2 && tabs.Columns==6 && !B("Next").IsEnabled,"stable last page widths");
            selected=disks[7];Tabs(reveal:true);
            Window.Width=2250;Frame("ultrawide");
            Check(tabs.Children.Count==8 && page==0 && B("Prev").Visibility==Visibility.Collapsed,"ultrawide fits eight");
            disks.Clear();selected=null;Tabs(reveal:true);
            Check(tabs.Children.Count==0 && page==0 && !B("Next").IsEnabled,"disconnect all drives");
            disks=original;selected=d;Window.Width=1080;Tabs(reveal:true);
            selected=h;Render();
            Check(B("Power").Visibility==Visibility.Visible,"HDD actions");
            h.Serial="bridge";ata.Model=h.Model;ata.DeviceType="sat";
            prefs.Keep.Add(h.Id);prefs.KeepDisabled.Add(d.Id);prefs.Save(settings);Render();
            Check(Window.FindName("Keeper")==null && T("Status").Text.Contains("仅查询 SMART"),"SMART-only controls");
            Check(CardStatus(2)=="良好" && T("Health").Text=="良好","no promise of spinning");
            var saved=Preferences.Load(settings);
            Check(saved.Minutes==10 && saved.ShouldPoll(h) && saved.ShouldPoll(d) &&
                saved.Keep.Contains(h.Id) && saved.KeepDisabled.Contains(d.Id),"legacy flags preserved without affecting SMART");
            prefs.Light=true;Theme();Render();Window.Width=875;Window.Height=620;Frame("light");
            Check(plotValues[0].Foreground==Brush("Amber") && plotValues[1].Foreground==Brush("Blue") && plotValues[2].Foreground==Brush("Purple"),"chart captions follow theme");
            prefs.Paused.Add(h.Id);Render();
            Check(!prefs.ShouldPoll(h) && !T("Status").Text.Contains("仅查询 SMART"),"paused gating");
            Check(B("Power").Content.ToString().Contains("唤醒"),"wake action");
            prefs.Save(settings);
            Check(!Preferences.Load(settings).ShouldPoll(h),"persisted pause overrides legacy flags");
            File.WriteAllText(settings,"{\"Minutes\":15,\"Keep\":[\"drive2\"],\"Paused\":[\"drive2\"]}");
            saved=Preferences.Load(settings);
            Check(!saved.ShouldPoll(h) && saved.Minutes==15,"preserve custom interval and old pause");
            Options();Frame("options");
            Dismiss();
        }
    }

    static class Tests
    {
        [STAThread] static int Main(string[] args)
        {
            try{
                System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                SmartTests.Run();DriveTests.Run();HistoryTests.Run();
                string path=Path.Combine(Path.GetTempPath(),"DiskInfo.Tests-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(path);
                try{
                    using(var ui=new MonitorWindow(path)) ui.Demo(args.Contains("--pictures"));
                }finally{
                    foreach(var file in new[]{"history.db","history.db-wal","history.db-shm","settings.json"}){
                        try{File.Delete(Path.Combine(path,file));}catch(IOException){Console.Error.WriteLine("Test artifact busy: "+file);}
                    }
                    if(!Directory.EnumerateFileSystemEntries(path).Any())Directory.Delete(path);
                }
                Console.WriteLine("PASS: SMART, identity and power checks, SQLite history, WPF views and pause persistence");
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
