using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace DiskInfo
{
    // A finite read-only hardware check. No polling, power commands, settings or full identifiers.
    internal static class Probe
    {
        public static int Check()
        {
            var list=new List<object>();
            var saved=Preferences.Load(Path.Combine(Preferences.Root,"settings.json"));
            var perf=Drives.Traffic();
            foreach(var d in Drives.Enumerate())
            {
                if(!saved.ShouldPoll(d)){list.Add(new {d.Index,Paused=true});continue;}
                var s=Smart.Read(d);
                Drives.ApplyMedia(d,s);
                list.Add(new { d.Index,d.Letters,d.Media,d.Bus,d.Size,d.IsSystem,d.CanControl,
                    s.Model,s.DeviceType,s.Temperature,s.Life,s.Hours,s.Cycles,s.TotalReadBytes,s.TotalWriteBytes,
                    s.Rpm,Health=s.State.ToString(),s.Message,Attributes=s.Rows.Count,HasCounters=perf.ContainsKey(d.Index),
                    HasAtaIdentity=Drives.SameAta(d,s,s),
                    UnknownNames=s.Rows.FindAll(r=>r.Name.StartsWith("厂商属性")).ConvertAll(r=>r.Name)});
            }
            var report = new { At=DateTime.UtcNow.ToString("o"),Elevated=Program.Elevated,Drives=list };
            File.WriteAllText(Path.Combine(Preferences.Root,"last-check.json"),new JavaScriptSerializer().Serialize(report));
            return 0;
        }
    }
}
