using System;
using System.Windows;
using System.Windows.Media;
using System.Globalization;
using System.Linq;
using System.Collections.Generic;

namespace DiskInfo
{
    // Draw each series as one stream geometry, not hundreds of live UI elements.
    internal sealed class Trend : FrameworkElement
    {
        static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("zh-CN");
        static readonly Typeface Typeface = new Typeface("Segoe UI, Microsoft YaHei UI");
        readonly Func<string, SolidColorBrush> brush;
        readonly List<Tuple<DateTime, double>> points = new List<Tuple<DateTime, double>>();
        DateTime start, end;
        int metric;
        double gap;
        internal Action<DateTime?> Inspect;
        DrawingGroup ink;
        double width,height,left,right,top,bottom,unit,lo,hi,dpi;
        int hovered=-1;
        DateTime? cursor;
        public Trend(Func<string, SolidColorBrush> get)
        {
            brush=get;
            MouseMove+=(s,e)=>{
                if (right<=left || start>=end)return;
                double ratio=Math.Max(0,Math.Min(1,(e.GetPosition(this).X-left)/(right-left)));
                Inspect?.Invoke(start.AddTicks((long)(ratio*(end-start).Ticks)));
            };
            MouseLeave+=(s,e)=>Inspect?.Invoke(null);
        }
        public string SeriesKey => metric==0?"Amber":metric==1?"Blue":"Purple";
        static string Num(double v) => v.ToString(v >= 100 ? "0" : v >= 10 ? "0.#" : "0.##", CultureInfo.InvariantCulture);
        public static string Bytes(double bytes, bool rate=false)
        {
            double unitSize = rate ? 1024 : 1000;
            int i = 0;
            while (bytes >= unitSize && i < 5) { bytes /= unitSize; i++; }
            return Num(bytes) + " " + (rate ? new[] {"B","KiB","MiB","GiB","TiB","PiB"} : new[] {"B","KB","MB","GB","TB","PB"})[i] + (rate ? "/s" : "");
        }
        public void ResetDrawing(){ink=null;InvalidateVisual();}
        public string Set(IList<Sample> values, DateTime from, DateTime now, int mode, int minutes)
        {
            start = from; end = now; metric = mode;
            gap = Math.Max((end-start).TotalSeconds / 540 * 2.25, 135 * (metric == 0 ? minutes : 1));
            points.Clear();cursor=null;hovered=-1;
            foreach(var p in values){
                double? v = metric == 0 ? (double?)p.Temperature : metric == 1 ? p.ReadBps : p.WriteBps;
                if(v.HasValue) points.Add(Tuple.Create(metric==0 ? p.TemperatureUtc??p.Utc : p.Utc,v.Value));
            }
            ResetDrawing();
            if(points.Count == 0) return "—";
            if(metric == 0){
                var low=values.Min(x=>x.MinTemperature??x.Temperature);
                var high=values.Max(x=>x.MaxTemperature??x.Temperature);
                return low==high?low+" °C":low+" – "+high+" °C";
            }
            double total = values.Sum(x => (double)((mode == 1 ? x.ReadBytes : x.WriteBytes) ?? 0));
            return "共 " + Bytes(total);
        }
        FormattedText Label(string s, Brush b, double size=12)
        {
            return new FormattedText(s,Culture,FlowDirection.LeftToRight,Typeface,size,b,dpi);
        }
        static double Nice(double n)
        {
            var scale = Math.Pow(10,Math.Floor(Math.Log10(n)));
            double v=n/scale;
            return scale * (v<=1?1:v<=2?2:v<=2.5?2.5:v<=5?5:10);
        }
        double X(DateTime t)=>left+(t-start).TotalSeconds/(end-start).TotalSeconds*(right-left);
        double Y(double y)=>bottom-(y/unit-lo)/(hi-lo)*(bottom-top);
        public string At(DateTime? when)
        {
            cursor=when;
            hovered=-1;InvalidateVisual();
            if(!when.HasValue || points.Count==0)return null;
            int a=0,b=points.Count;
            while(a<b){int m=(a+b)/2;if(points[m].Item1<when.Value)a=m+1;else b=m;}
            int i=Math.Min(a,points.Count-1);
            if(i>0 && Math.Abs((points[i-1].Item1-when.Value).Ticks)<Math.Abs((points[i].Item1-when.Value).Ticks))i--;
            if(Math.Abs((points[i].Item1-when.Value).TotalSeconds)>gap/2)return "—";
            hovered=i;
            return metric==0?Num(points[i].Item2)+" °C":Bytes(points[i].Item2,true);
        }
        internal int GeometryBuilds {get;private set;}
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if(ActualWidth<105 || ActualHeight<60 || start>=end)return;
            var currentDpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
            if(ink==null || width!=ActualWidth || height!=ActualHeight || currentDpi!=dpi){
                width=ActualWidth;height=ActualHeight;dpi=currentDpi;
                ink=new DrawingGroup();
                using(var draw=ink.Open())DrawChart(draw);
                ink.Freeze();GeometryBuilds++;
            }
            dc.DrawDrawing(ink);
            if(!cursor.HasValue || points.Count==0)return;
            double x=X(cursor.Value);
            dc.DrawLine(new Pen(brush("Sub"),1),new Point(x,top),new Point(x,bottom));
            if(hovered>=0){
                var p=points[hovered];
                dc.DrawEllipse(brush(SeriesKey),new Pen(brush("Panel"),1.5),new Point(X(p.Item1),Y(p.Item2)),4.5,4.5);
            }
        }
        void DrawChart(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,width,height));
            var accent=brush(SeriesKey);var mid=brush("Sub");
            left=36;top=11;right=width-7;bottom=height-24;
            if(points.Count==0){
                var text=Label(metric==0?"暂无温度记录":"等待两次读写采样",mid,13);
                dc.DrawText(text,new Point((width-text.Width)/2,(height-text.Height)/2));return;
            }
            double min=points.Min(x=>x.Item2),max=points.Max(x=>x.Item2);
            int ticks=height<126?2:height<158?3:4;
            unit=1;string suffix="°";
            if(metric!=0){
                int index=0;
                while(max/unit>=1024 && index<4){unit*=1024;index++;}
                suffix=new[]{" B/s"," KiB/s"," MiB/s"," GiB/s"," TiB/s"}[index];
            }
            double step=metric==0?Math.Max(1,Math.Ceiling(Nice((max-min+2)/ticks))):Nice(Math.Max(1,max*1.04/unit)/ticks);
            lo=metric==0?Math.Floor((min+max-ticks*step)/2):0;
            hi=lo+step*ticks;
            var labels=Enumerable.Range(0,ticks+1).Select(i=>Label(Num(lo+i*step)+suffix,mid)).ToArray();
            left=Math.Ceiling(labels.Max(x=>x.Width))+8;
            var grid=new Pen(brush("Grid"),1){DashStyle=new DashStyle(new[]{2d,3d},0)};
            for(int i=0;i<=ticks;i++){
                var l=labels[i];double y=Y((lo+i*step)*unit);
                dc.DrawLine(grid,new Point(left,y),new Point(right,y));
                dc.DrawText(l,new Point(left-l.Width-7,y-l.Height/2));
            }
            int n=width<305?2:width<420?3:width<625?4:width<815?6:8;
            if((end-start).TotalDays==7 && n>4)n=7;
            for(int i=0;i<=n;i++){
                var t=start.AddTicks((end-start).Ticks*i/n);
                string fmt=(end-start).TotalDays>1 ? "MM/dd" : "HH:mm";
                var label=Label(t.ToLocalTime().ToString(fmt),mid);
                double x=i==0?left:i==n?right-label.Width:X(t)-label.Width/2;
                if(i>0 && i<n)dc.DrawLine(grid,new Point(X(t),top),new Point(X(t),bottom));
                dc.DrawText(label,new Point(x,bottom+5));
            }
            var stroke=new Pen(accent,1.85){LineJoin=PenLineJoin.Round,StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            var fill=new LinearGradientBrush(Color.FromArgb(68,accent.Color.R,accent.Color.G,accent.Color.B),
                Color.FromArgb(7,accent.Color.R,accent.Color.G,accent.Color.B),new Point(0,0),new Point(0,1));
            for(int i=0;i<points.Count;){
                int j=i;
                while(j+1<points.Count && (points[j+1].Item1-points[j].Item1).TotalSeconds<=gap)j++;
                var geometry=new StreamGeometry();
                using(var g=geometry.Open()){
                    g.BeginFigure(new Point(X(points[i].Item1),bottom),true,false);
                    for(int k=i;k<=j;k++)g.LineTo(new Point(X(points[k].Item1),Y(points[k].Item2)),k!=i,true);
                    g.LineTo(new Point(X(points[j].Item1),bottom),false,false);
                }
                geometry.Freeze();dc.DrawGeometry(fill,stroke,geometry);
                if(i==j || j==points.Count-1){
                    var p=new Point(X(points[j].Item1),Y(points[j].Item2));
                    dc.DrawEllipse(accent,new Pen(brush("Panel"),1.2),p,3.7,3.7);
                }
                i=j+1;
            }
        }
    }
}
