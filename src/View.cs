using System;
using System.Linq;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Text;

namespace DiskInfo
{
    internal sealed partial class MonitorWindow
    {
        static readonly TimeSpan[] Spans={ TimeSpan.FromHours(1),TimeSpan.FromHours(24),TimeSpan.FromDays(7),TimeSpan.FromDays(30),TimeSpan.FromDays(365) };
        static readonly int[] Intervals={1,2,3,5,10,15,30,60};
        readonly string[] colors={"Amber","Blue","Purple"};
        SolidColorBrush Brush(string key)=>(SolidColorBrush)Window.Resources[key];
        void Theme()
        {
            string[] keys={"Base","Panel","Alt","Hover","Line","Scroll","Ink","Sub","Blue","Good","Amber","Purple","Red","Selected","Pill","Edge","Grid","Stripe"};
            string[] values=prefs.Light?
                new[]{"F2F4F7","FFFFFF","E6EBF1","DDE9F6","CDD4DC","798492","131C26","415265","005BA3","006846","934000","5B40A2","AA202D","E1EEFF","D7E9FD","A3AFBD","CED6E0","F7F9FC"}:
                new[]{"15191E","1D2229","262D36","303D4C","39424D","808C99","F4F7FB","BEC9D6","86C6FF","6CE4B3","FFBC72","C4B1FF","FF8A92","223A52","294361","505E6D","424D5A","20262E"};
            for(int i=0;i<keys.Length;i++){
                var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+values[i]));
                b.Freeze();Window.Resources[keys[i]]=b;
            }
            foreach(var item in graphs)item?.ResetDrawing();
            if(graphs[0]!=null){
                for(int i=0;i<3;i++)plotValues[i].Foreground=Brush(colors[i]);
                FocusChart(focusedChart);
            }
        }
        static string StateColor(Condition c)=>new[]{"Sub","Good","Amber","Red"}[(int)c];
        static string StateName(Condition c)=>new[]{"未知","良好","注意","异常"}[(int)c];
        static string HealthLabel(Drive d,SmartData info)
        {
            var state=StateName(info.State);
            if(d==null || d.IsHdd || !info.Life.HasValue || info.Life<0 || info.Life>100)return state;
            return state+" ("+info.Life.Value+"%)";
        }
        static string Label(Drive d)=>string.IsNullOrWhiteSpace(d.Letters)?"磁盘 "+d.Index:d.Letters;
        static string Or(string s,string fallback="—")=>string.IsNullOrWhiteSpace(s)?fallback:s;
        static string Capacity(long n)=>n>0?(n/1e9).ToString("N1")+" GB":"—";
        static string Lifetime(long? bytes)=>bytes.HasValue?(bytes.Value/1073741824L).ToString("N0")+" GiB":"—";
        string Model(Drive d)=>Or(Info(d).Model,d.Model);
        string Serial(Drive d)
        {
            var s=Or(Info(d).Serial,d.Serial);
            return s.Length==0?"—":prefs.ShowSerial?s:"••••  "+(s.Length>4?s.Substring(s.Length-4):"");
        }
        TextBlock Text(string s,double size=14,string color="Ink",bool strong=false)
        {
            return new TextBlock{ Text=s, FontSize=size, Foreground=Brush(color),TextTrimming=TextTrimming.CharacterEllipsis,
                VerticalAlignment=VerticalAlignment.Center,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal };
        }
        Button Chip(string name,bool active,Action call,string color="Blue",double pad=8)
        {
            var b=new Button{Content=name,FontSize=13,Height=27,Padding=new Thickness(pad,0,pad,0),
                Foreground=Brush(active?color:"Sub"),Background=active?Brush("Pill"):Brushes.Transparent};
            if(active){b.BorderBrush=Brush(color);b.FontWeight=FontWeights.SemiBold;}
            b.Click+=(s,e)=>call();
            return b;
        }
        void Options()
        {
            Find<Border>("HardwareShade").Visibility=Visibility.Collapsed;
            Find<Grid>("MainBody").IsEnabled=false;
            var list=Find<StackPanel>("Times");
            list.Children.Clear();
            foreach(int minutes in Intervals)
            {
                var b=Chip(minutes+" 分",minutes==prefs.Minutes,()=>{
                    prefs.Minutes=minutes;Save();
                    nextSmart=lastSmart.AddMinutes(minutes);
                    Options();SummaryBar();
                },"Blue",4);
                b.Width=52;b.Height=31;
                list.Children.Add(b);
            }
            B("Theme").Content=prefs.Light?"浅色　→ 深色":"深色　→ 浅色";
            B("Privacy").Content=prefs.ShowSerial?"显示完整":"仅显示末四位";
            B("TrayMode").Content=prefs.Tray?"最小化到托盘":"退出监控";
            Find<Border>("Shade").Visibility=Visibility.Visible;
            B("Dismiss").Focus();
        }
        void DeviceDetails()
        {
            if(selected==null)return;
            Facts();
            Find<Border>("Shade").Visibility=Visibility.Collapsed;
            Find<Border>("HardwareShade").Visibility=Visibility.Visible;
            Find<Grid>("MainBody").IsEnabled=false;
            B("HideDevice").Focus();
        }
        void Dismiss()
        {
            bool details=Find<Border>("HardwareShade").Visibility==Visibility.Visible;
            Find<Border>("Shade").Visibility=Find<Border>("HardwareShade").Visibility=Visibility.Collapsed;
            Find<Grid>("MainBody").IsEnabled=true;
            if(details)B("ShowDevice").Focus();
        }
        void Notify(string text,bool caution=false)
        {
            T("Status").Text=text;T("Status").ToolTip=text;
            T("Status").Foreground=Brush(caution?"Amber":"Sub");
            Find<Ellipse>("Dot").Fill=Brush(caution?"Amber":"Good");
        }
        void SummaryBar()
        {
            B("Interval").Content="SMART 每 "+prefs.Minutes+" 分钟  ·  读写每分钟";
            if(selected==null){Notify("未发现硬盘，请按 F6 重新检测。",true);return;}
            if(!prefs.ShouldPoll(selected)){Notify("本盘已暂停自动读取。其他程序仍可能唤醒硬盘。",true);return;}
            var v=Info(selected);
            if(v.Message!=""){Notify(v.Message,true);return;}
            string info=Admin?"管理员模式":"普通模式";
            info+="    ·    "+disks.Count+" 块硬盘";
            if(prefs.Paused.Count>0)info+="    ·    已暂停 "+disks.Count(d=>!prefs.ShouldPoll(d))+" 块";
            if(selected.IsHdd && v.Rows.Count>0)info+="    ·    仅查询 SMART";
            Notify(info+"    ·    F5 刷新数据    F6 刷新硬盘列表");
        }
        void Actions()
        {
            var d=selected;
            bool hdd=d!=null && d.IsHdd;
            bool paused=hdd && !prefs.ShouldPoll(d);
            B("Power").Visibility=hdd?Visibility.Visible:Visibility.Collapsed;
            if(hdd){
                bool confirmed=Drives.SameAta(d,Info(d),Info(d));
                B("Power").Content=paused?"唤醒并恢复":"手动停转";
                B("Power").ToolTip=!d.CanControl?"系统卷、页面文件盘以及身份不明确的设备禁止停转":!Admin?"需管理员权限":!confirmed && !paused?"未确认硬盘身份或转速":"切换待机状态，保留挂载";
                B("Power").IsEnabled=!busy && d.CanControl && (!Admin || confirmed || paused);
            }
            B("ShowDevice").IsEnabled=B("Copy").IsEnabled=selected!=null;
        }
        // WPF layout units. Fit up to five compact cards, then allow additional
        // full-size cards on wide screens. Measure outside the paging arrows.
        static int TabCapacity(double width)
        {
            return Math.Max(1,Math.Max((int)(width/268),Math.Min(5,(int)(width/200))));
        }
        void Tabs(bool reveal=false, bool sizing=false)
        {
            var host=Find<System.Windows.Controls.Primitives.UniformGrid>("DriveTabs");
            double width=Find<Grid>("DriveStrip").ActualWidth;
            if(width<=0)width=Window.Width-40;
            width-=host.Margin.Left+host.Margin.Right;
            bool overflow=disks.Count>TabCapacity(width);
            if(overflow)width-=B("Prev").Width+B("Next").Width;
            int slots=Math.Max(1,Math.Min(disks.Count,TabCapacity(width)));
            bool compact=width/slots<268;
            if(sizing && slots==tabSlots && compact==compactTabs)return;
            if(reveal || slots!=tabSlots){
                int anchor=disks.IndexOf(selected);
                // If the user browsed away, preserve the page they were browsing.
                if(!reveal && tabSlots>0 && (anchor<0 || anchor/tabSlots!=page))anchor=page*tabSlots;
                page=Math.Max(0,anchor)/slots;
            }
            tabSlots=slots;
            compactTabs=compact;
            host.Children.Clear();
            host.Columns=slots;
            int pages=(disks.Count+slots-1)/slots;
            page=Math.Max(0,Math.Min(pages-1,page));
            B("Prev").Visibility=B("Next").Visibility=pages>1?Visibility.Visible:Visibility.Collapsed;
            B("Prev").IsEnabled=page>0;B("Next").IsEnabled=page<pages-1;
            foreach(var d in disks.Skip(page*slots).Take(slots)){
                var smart=Info(d);
                bool active=d==selected, sleep=!prefs.ShouldPoll(d);
                string tone=sleep?"Sub":StateColor(smart.State);
                var g=new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                var art=new DeviceArt{IsHdd=d.IsHdd,Width=compact?34:47,Height=compact?24:32,
                    Margin=new Thickness(0,0,compact?6:10,0)};
                if(d.Media=="未知" && !d.IsHdd){
                    var unknown=Text("\uE7F1",compact?24:32,"Sub");
                    unknown.FontFamily=new FontFamily("Segoe Fluent Icons");
                    unknown.Width=art.Width;unknown.Margin=art.Margin;unknown.TextAlignment=TextAlignment.Center;
                    g.Children.Add(unknown);
                }else g.Children.Add(art);
                var middle=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                var id=new DockPanel();
                var label=Text(Label(d),compact?15:17,"Ink",true);
                label.MaxWidth=compact?72:140;
                id.Children.Add(label);
                var t=Text(d.Bus+" "+d.Media,compact?12:13,"Sub");
                t.Margin=new Thickness(compact?6:10,2,4,0);
                id.Children.Add(t);
                middle.Children.Add(id);
                var state=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,3,0,0)};
                state.Children.Add(new Ellipse{Fill=Brush(tone),Height=7,Width=7,Margin=new Thickness(1,1,7,0)});
                var caption=sleep?"已暂停":!data.ContainsKey(d.Id)?"检测中":
                    !Admin && smart.Message.Contains("管理员")?"需要授权":HealthLabel(d,smart);
                state.Children.Add(Text(caption,compact?12:13,tone));
                middle.Children.Add(state);
                Grid.SetColumn(middle,1);g.Children.Add(middle);
                var temp=Text(!sleep && smart.Temperature.HasValue?smart.Temperature+" °C":"—",compact?16:20,"Ink",true);
                Grid.SetColumn(temp,2);g.Children.Add(temp);
                var b=new Button{ Content=g,Tag="drive",Height=61,Margin=new Thickness(0),
                    Padding=compact?new Thickness(7,0,7,0):new Thickness(13,0,15,0),
                    HorizontalContentAlignment=HorizontalAlignment.Stretch, Background=Brush(active?"Selected":"Panel"),
                    BorderThickness=active?new Thickness(0,0,0,3):new Thickness(0,0,1,0),BorderBrush=Brush(active?"Blue":"Line"), ToolTip=Label(d)+"  ·  "+t.Text+"  ·  "+Model(d)+"  ·  "+Capacity(d.Size)};
                System.Windows.Automation.AutomationProperties.SetName(b,Label(d)+" "+Model(d)+" "+caption+" "+temp.Text);
                b.Click+=(s,e)=>{ selected=d;Find<ScrollViewer>("RowsView").ScrollToTop();Render(); };
                host.Children.Add(b);
            }
        }
        void Render()
        {
            Tabs();Actions();SummaryBar();
            var d=selected;
            if(tray!=null){
                var line="DISK info  "+string.Join("   ",disks.Select(x=>Label(x)+" "+(!prefs.ShouldPoll(x)?"暂停":Info(x).Temperature.HasValue?Info(x).Temperature+"°C":"—")).Take(4));
                tray.Text=line.Substring(0,Math.Min(line.Length,62));
            }
            bool pause=d!=null && !prefs.ShouldPoll(d);
            var v=d==null?new SmartData():Info(d);
            T("Model").Text=d==null?"未检测到硬盘":Model(d);
            if(d!=null){
                string link=Or(d.Bus,"");
                if(v.Interface=="NVMe" && !string.IsNullOrWhiteSpace(v.Standard))link="NVMe "+v.Standard.Replace("NVMe ","");
                if(d.Bus=="USB" && v.Interface=="SATA")link="SATA / USB";
                var tags=new[]{Capacity(d.Size),link, d.IsHdd && v.Rpm.HasValue?v.Rpm.Value.ToString("N0")+" RPM":""};
                string line=string.Join("  ·  ",tags.Where(x=>x!="" && x!="—").Distinct());
                T("Model").Inlines.Add(new System.Windows.Documents.Run("    "+line){Foreground=Brush("Sub"),FontSize=14,FontWeight=FontWeights.Normal});
                T("Model").ToolTip=Model(d)+"    "+line;
            }
            else T("Model").ToolTip=null;
            var signal=T("Health");
            signal.Text=pause?"已暂停":d==null?"—":HealthLabel(d,v);
            signal.Foreground=Brush(pause?"Sub":StateColor(v.State));
            signal.FontSize=signal.Text.Length>7?22:26;
            Find<StackPanel>("HealthBox").ToolTip=pause?"监控已暂停，不查询 SMART":Or(v.Message,v.Life.HasValue?"寿命按固件报告的已用比例估算，健康状态结合 SMART 告警判断。":"按 SMART 报告判定，设备没有提供寿命百分比。");
            SetMetric("Temperature",pause||!v.Temperature.HasValue?null:v.Temperature.Value.ToString(),"°C",null);
            SetMetric("PowerHours",v.Hours?.ToString("N0"),"小时",v.Hours.HasValue?
                "累计通电 "+(v.Hours/24)+" 天 "+(v.Hours%24)+" 小时":null);
            SetLifetime("TotalRead",v.TotalReadBytes);
            SetLifetime("TotalWrite",v.TotalWriteBytes);
            if(Find<Border>("HardwareShade").Visibility==Visibility.Visible){
                if(d==null)Dismiss();else Facts();
            }
            Table();ChartControls();UpdatePlot();
        }
        void SetMetric(string key,string number,string unit,string tooltip)
        {
            var value=T(key);
            value.Inlines.Clear();
            value.FontSize=number!=null && number.Length>=8?22:26;
            value.ToolTip=tooltip;
            if(string.IsNullOrEmpty(number)){value.Text="—";return;}
            value.Inlines.Add(new System.Windows.Documents.Run(number));
            value.Inlines.Add(new System.Windows.Documents.Run(" "+unit){FontSize=14,Foreground=Brush("Sub"),FontWeight=FontWeights.Normal});
        }
        void SetLifetime(string key,long? bytes)
        {
            if(!bytes.HasValue || bytes.Value<0){SetMetric(key,null,"",null);return;}
            double amount=bytes.Value/1073741824.0;
            bool big=amount>=100000;
            var number=big?(amount/1024).ToString("N2"):amount>=1 || amount==0?Math.Floor(amount).ToString("N0"):"<1";
            SetMetric(key,number,big?"TiB":"GiB",bytes.Value.ToString("N0")+" 字节  ·  "+(amount/1024).ToString("N2")+" TiB");
        }
        void Facts()
        {
            var g=Find<Grid>("Facts");g.Children.Clear();g.ColumnDefinitions.Clear();g.RowDefinitions.Clear();
            if(selected==null)return;
            var d=selected;var v=Info(d);
            g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(110)});
            g.ColumnDefinitions.Add(new ColumnDefinition());
            void Fact(string title,string value)
            {
                int row=g.RowDefinitions.Count;
                g.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto,MinHeight=32});
                var label=Text(title,14,"Sub");
                var val=Text(Or(value),14,"Ink",true);
                val.TextWrapping=TextWrapping.Wrap;val.TextTrimming=TextTrimming.None;
                val.Margin=new Thickness(0,4,0,4);val.ToolTip=val.Text;
                Grid.SetRow(label,row);Grid.SetRow(val,row);Grid.SetColumn(val,1);
                g.Children.Add(label);g.Children.Add(val);
            }
            Fact("型号",Model(d));Fact("盘符 / 容量",Label(d)+"   ·   "+Capacity(d.Size));
            Fact("固件",Or(v.Firmware,Or(d.Firmware)));Fact("序列号",Serial(d));Fact("设备编号","PhysicalDrive"+d.Index);
            Fact("接口",Or(v.Interface,d.Bus)+(d.Bus=="USB" && v.Interface!=""?" / USB":""));
            Fact("标准",Or(v.Standard,d.Bus));Fact("传输模式",v.Transfer);
            if(d.IsHdd)Fact("额定转速",v.Rpm.HasValue?v.Rpm+" RPM":"—");
            Fact("通电次数",v.Cycles.HasValue?v.Cycles.Value.ToString("N0")+" 次":"—");
            Fact("功能",v.Features);
        }
        string Highlights(SmartData info,bool nvme)
        {
            if(selected==null)return "";
            if(!prefs.ShouldPoll(selected))return "监控已暂停，以下为上次记录";
            var parts=new List<string>();
            if(info.Cycles.HasValue)parts.Add("通电 "+info.Cycles.Value.ToString("N0")+" 次");
            void Add(string id,string title,string unit="")
            {
                var row=info.Rows.FirstOrDefault(q=>q.Id==id);
                if(row!=null && long.TryParse(row.Raw,out long value))parts.Add(title+" "+value.ToString("N0")+unit);
            }
            if(nvme){Add("03","备用空间","%");Add("0D","非正常关机");Add("0E","介质错误");}
            else if(selected.IsHdd){Add("04","启停");Add("05","重映射");Add("C5","待映射");Add("C6","不可校正");Add("C1","磁头装卸");}
            if(info.Rows.Any(r=>r.State>=Condition.Caution))
                parts.Insert(0,info.Rows.Count(r=>r.State>=Condition.Caution)+" 项需注意");
            return string.Join("    ·    ",parts);
        }
        static string Raw(string value,bool useHex)
        {
            if(useHex && BigInteger.TryParse(value,out var number) && number>=0){
                var digits=number.ToString("X").TrimStart('0');
                return "0x"+(digits==""?"0":digits);
            }
            return Or(value);
        }
        void Table()
        {
            var host=Find<StackPanel>("Rows");host.Children.Clear();
            var header=Find<Grid>("Cols");
            header.Children.Clear();header.ColumnDefinitions.Clear();
            var v=selected!=null?Info(selected):new SmartData();
            bool nvme=v.Interface=="NVMe" || (selected!=null && selected.Bus=="NVMe");
            void Row(Grid g,AttributeRow a){
                bool head=a==null;
                var fields=head?(nvme?new[]{"ID","属性名称","当前值","原始值"}:new[]{"ID","属性名称","当前值","最差值","阈值","原始值"}):
                    (nvme?new[]{a.Id,a.Name,Or(a.Current),Raw(a.Raw,hex)}:new[]{a.Id,a.Name,Or(a.Current),Or(a.Worst),Or(a.Threshold),Raw(a.Raw,hex)});
                string tone=head?"Sub":StateColor(a.State);
                if(!head){
                    g.Height=30;
                    var normal=Brush(host.Children.Count%2==0?"Panel":"Stripe");
                    g.Background=normal;
                    g.MouseEnter+=(s,e)=>g.Background=Brush("Hover");g.MouseLeave+=(s,e)=>g.Background=normal;
                    g.Children.Add(new Border{Height=1,VerticalAlignment=VerticalAlignment.Bottom,Background=Brush("Line"),Opacity=0.44});
                    Grid.SetColumnSpan(g.Children[0],fields.Length);
                    if(a.State>=Condition.Caution){
                        var alert=Text("!",15,tone,true);
                        alert.HorizontalAlignment=HorizontalAlignment.Left;
                        alert.Margin=new Thickness(19,0,0,0);
                        alert.ToolTip=StateName(a.State);
                        g.Children.Add(alert);
                    }
                    else g.Children.Add(new Ellipse{Width=6,Height=6,Fill=Brush(tone),HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(19,0,0,0)});
                }
                for(int i=0;i<fields.Length;i++){
                    var width=i==0?new GridLength(72):new GridLength(i==1?(nvme?2.15:2.95):i==fields.Length-1?1.8:1,GridUnitType.Star);
                    g.ColumnDefinitions.Add(new ColumnDefinition{Width=width});
                    var b=Text(fields[i],head?13:14,head || i==0?"Sub":a.State>=Condition.Caution?tone:"Ink",head || (i==fields.Length-1 && a.State>=Condition.Caution));
                    b.Margin=new Thickness(i==0?36:5,0,i==fields.Length-1?12:6,0);
                    if(i>1)b.TextAlignment=TextAlignment.Right;
                    if(!head)b.ToolTip=fields[i];
                    Grid.SetColumn(b,i);g.Children.Add(b);
                }
            }
            Row(header,null);
            foreach(var a in v.Rows){var g=new Grid();Row(g,a);host.Children.Add(g);}
            T("Count").Text=v.Rows.Count+" 项";
            T("Details").Text=Highlights(v,nvme);
            T("Details").ToolTip=T("Details").Text;
            T("Details").Foreground=Brush(v.Rows.Any(x=>x.State>=Condition.Caution)?"Amber":"Sub");
            B("Radix").Content=hex?"原始值 · 十六进制":"原始值 · 十进制";
            T("Empty").Text=v.Rows.Count>0?"":selected!=null && !prefs.ShouldPoll(selected)?"已暂停监控，唤醒后将重新读取。":Or(v.Message,"暂无 SMART 数据");
        }
        void BuildCharts()
        {
            var host=Find<System.Windows.Controls.Primitives.UniformGrid>("Charts");
            string[] names={"温度","读取速率","写入速率"};
            for(int i=0;i<3;i++){
                int n=i;
                var content=new DockPanel{Margin=new Thickness(12,3,12,5)};
                var header=new DockPanel{Height=32};
                DockPanel.SetDock(header,Dock.Top);
                var value=plotValues[i]=Text("—",14,colors[i],true);
                value.ToolTip=i==0?"所选时段最低至最高温度，悬停显示就近采样":"所选时段已记录的总量，悬停显示就近采样的平均速率";
                value.HorizontalAlignment=HorizontalAlignment.Right;
                var title=plotTitles[i]=new Button{Height=27,Padding=new Thickness(3,0,5,0),
                    Tag=names[i],ToolTip="放大此曲线，再次点击返回三图"};
                title.Click+=(s,e)=>FocusChart(focusedChart==n?-1:n);
                header.Children.Add(title);header.Children.Add(value);content.Children.Add(header);
                var graph=graphs[i]=new Trend(Brush){Inspect=InspectTime};
                graph.MouseLeftButtonDown+=(s,e)=>{if(e.ClickCount==2)FocusChart(focusedChart==n?-1:n);};
                System.Windows.Automation.AutomationProperties.SetName(graph,names[i]+"历史");
                content.Children.Add(graph);
                var pane=chartBoxes[i]=new Border{Child=content};
                pane.SetResourceReference(Border.BorderBrushProperty,"Line");
                host.Children.Add(pane);
            }
            FocusChart(-1);
        }
        void FocusChart(int n)
        {
            focusedChart=n;
            for(int i=0;i<3;i++){
                var box=chartBoxes[i];
                box.Visibility=n<0 || n==i?Visibility.Visible:Visibility.Collapsed;
                box.BorderThickness=new Thickness(i>0 && n<0?1:0,0,0,0);
                var title=plotTitles[i];
                var line=new StackPanel{Orientation=Orientation.Horizontal};
                line.Children.Add(new Border{Background=Brush(colors[i]),Width=3,Height=14,Margin=new Thickness(0,0,7,0)});
                line.Children.Add(Text((string)title.Tag,14,"Ink",true));
                var icon=Text(n==i?"\uE73F":"\uE740",12,"Sub");
                icon.FontFamily=new FontFamily("Segoe Fluent Icons");
                icon.Margin=new Thickness(7,0,0,0);line.Children.Add(icon);title.Content=line;
                title.ToolTip=n==i?"返回三图  (Esc)":"放大"+title.Tag+"曲线";
                System.Windows.Automation.AutomationProperties.SetName(title,(string)title.ToolTip);
            }
            InspectTime(null);
        }
        void InspectTime(DateTime? when)
        {
            var note=T("CursorTime");
            note.Text=when.HasValue?when.Value.ToLocalTime().ToString("MM/dd  HH:mm:ss")+"  ·  就近采样":
                focusedChart<0?"":"点击曲线标题或按 Esc 返回三图";
            for(int i=0;i<3;i++)plotValues[i].Text=graphs[i].At(when)??summaries[i]??"—";
        }
        void ChartControls()
        {
            var ranges=Find<StackPanel>("Ranges");ranges.Children.Clear();
            int i=0;
            foreach(var name in new[]{"1 小时","24 小时","7 天","30 天","1 年"}){
                int n=i++;
                var b=Chip(name,range==n,()=>{range=n;ChartControls();UpdatePlot();},"Blue",9);
                b.Margin=new Thickness(2,0,0,0);
                ranges.Children.Add(b);
            }
        }
        void DisplayHistory(IList<Sample> samples,DateTime from,DateTime now)
        {
            for(int i=0;i<3;i++)summaries[i]=graphs[i].Set(samples,from,now,i,prefs.Minutes);
            InspectTime(null);
        }
        async void UpdatePlot()
        {
            var id=selected?.Id;var seq=++generation;
            var now=DateTime.UtcNow;var from=now-Spans[range];
            string key=id==null?null:id+"|"+range;
            if(shownHistory!=key || id==null){
                DisplayHistory(Array.Empty<Sample>(),from,now);
                shownHistory=key;
            }
            if(id==null || preview)return;
            try{
                var samples=await Task.Run(()=>history.Query(id,from,now,540));
                if(seq==generation && !disposed)DisplayHistory(samples,from,now);
            }catch(Exception e){if(!disposed && seq==generation)Notify("历史查询失败 · "+e.Message,true);}
        }
        void Copy()
        {
            if(selected==null)return;
            var d=selected;var v=Info(d);
            var s=new StringBuilder();
            s.AppendLine(Model(d)+"    "+Label(d)+"    "+Capacity(d.Size));
            s.AppendLine("固件 "+Or(v.Firmware,d.Firmware)+"    序列号 "+Serial(d)+"    "+d.Bus+" "+d.Media);
            s.AppendLine("SMART  "+(prefs.ShouldPoll(d)?HealthLabel(d,v):"暂停，上次记录")+"    "+(v.Temperature.HasValue?v.Temperature+" °C":"—")+"    "+v.Message);
            s.AppendLine("累计读取 "+Lifetime(v.TotalReadBytes)+"    累计写入 "+Lifetime(v.TotalWriteBytes));
            s.AppendLine("ID\t属性名称\t当前值\t最差值\t阈值\t原始值");
            foreach(var a in v.Rows)s.AppendLine(string.Join("\t",a.Id,a.Name,a.Current,a.Worst,a.Threshold,Raw(a.Raw,hex)));
            try{Clipboard.SetText(s.ToString());Notify("已复制当前设备信息和 SMART 属性。");}
            catch(Exception e){Notify("剪贴板暂不可用 · "+e.Message,true);}
        }
    }
}
