using System;

namespace DiskInfo
{
    public static class DriveTests
    {
        static void Check(bool condition, string detail)
        {
            if (!condition) throw new Exception("Drives: " + detail);
        }

        // Synthetic data only. No drive handles, SMART commands, or power changes.
        public static void Run()
        {
            Check(Drives.DiskNumber("12 F: G:") == 12 && Drives.DiskNumber("0") == 0, "physical disk mapping");
            Check(Drives.DiskNumber("_Total") == -1 && Drives.DiskNumber("-1") == -1 &&
                Drives.DiskNumber("2x") == -1 && Drives.DiskNumber(null) == -1, "invalid counters");
            var drive = new Drive { Index = 2, Bus = "USB", CanControl = true, IsHdd = true, Id = "guid", Serial = "bridge" };
            var first = new SmartData { Model = "HDD", Serial = "one", Rpm = 7200, DeviceType = "sat" };
            var next = new SmartData { Model = "HDD", Serial = "one", Rpm = 7200, DeviceType = "sat" };
            Check(Drives.SameAta(drive, first, next), "valid SAT HDD");
            var prefs=new Preferences();
            Check(prefs.Minutes==10 && prefs.ShouldPoll(drive),"SMART defaults to ten minutes");
            var usb=new Drive {Index=3,Bus="USB",Id="second",Media="未知",Serial="bridge2",VerifiedDataDisk=true};
            Check(!Drives.Allowed(usb),"unknown media has no power controls");
            Drives.ApplyMedia(usb,first);
            Check(usb.IsHdd && usb.Media=="HDD" && prefs.ShouldPoll(usb) && Drives.Allowed(usb),"SAT identifies unknown USB HDD");
            prefs.Paused.Add(usb.Id);
            Check(!prefs.ShouldPoll(usb) && prefs.ShouldPoll(drive),"per-device pause");
            usb.IsHdd=usb.CanControl=false;usb.Media="未知";
            Drives.RestorePausedMedia(usb);
            Check(Drives.Allowed(usb) && !prefs.ShouldPoll(usb),"paused USB drive can wake manually without polling");
            prefs.Paused.Clear();
            Check(prefs.ShouldPoll(usb),"resume restores SMART");
            var unknown=new Drive{Index=4,Bus="USB",Id="unsafe",Media="未知",Serial="x"};
            Drives.ApplyMedia(unknown,first);
            Check(unknown.IsHdd && !Drives.Allowed(unknown),"media detection does not bypass volume checks");
            var noRpm=new SmartData{DeviceType="sat",Model="ATA",Serial="two",MechanicalCounters=true};
            var inferred=new Drive{Bus="USB",Media="未知"};
            Drives.ApplyMedia(inferred,noRpm);
            Check(inferred.IsHdd && !Drives.SameAta(usb,noRpm,noRpm),"mechanical counters for identification only");
            noRpm.MechanicalCounters=false;
            var missing=new Drive{Bus="USB",Media="未知"};
            Drives.ApplyMedia(missing,noRpm);
            Check(!missing.IsHdd,"missing current evidence");
            var solid=new SmartData{DeviceType="sat",Model="SSD",Serial="three",Rpm=0,MechanicalCounters=true};
            Drives.ApplyMedia(usb,solid);
            Check(!usb.IsHdd && usb.Media=="SSD" && !Drives.Allowed(usb),"SSD positive indication wins");
            Drives.ApplyMedia(usb,first);
            Check(!usb.IsHdd,"conflicting SSD and HDD signals stay blocked");
            foreach(int rpm in new[]{1,65535,-1}){
                var invalid=new Drive{Index=7,Bus="USB",Media="未知",VerifiedDataDisk=true};
                Drives.ApplyMedia(invalid,new SmartData{Rpm=rpm,DeviceType="sat"});
                Check(!invalid.IsHdd,"reserved rate not a rotating device");
            }
            next.Serial = "two";
            Check(!Drives.SameAta(drive, first, next), "replacement behind same bridge");
            next.Serial = "one";
            next.Rpm = null;
            Check(!Drives.SameAta(drive, first, next), "unknown rotation rate");
            next.Rpm = 0;
            Check(!Drives.SameAta(drive, next, next), "solid state");
            next.Rpm = 7200;
            next.DeviceType = "ata";
            Check(!Drives.SameAta(drive, next, next), "USB without SAT");
            drive.IsSystem = true;
            Check(!Drives.Allowed(drive), "system");
            drive.IsSystem = false;
            drive.IsHdd = false;
            Check(!Drives.Allowed(drive), "non-HDD");
            drive.IsHdd = true;
            drive.CanControl = false;
            Check(!Drives.Allowed(drive), "blocked volume");
            var a = new Drives.Activity { Name = "2 F:", Timestamp = 1, Read = 5, Written = 8 };
            var b = new Drives.Activity { Name = "2 F:", Timestamp = 1, Read = 5, Written = 8 };
            Check(!Drives.Idle(a, b), "stale sample");
            b.Timestamp += TimeSpan.TicksPerSecond * 2;
            Check(Drives.Idle(a, b), "idle");
            b.Queue = 1;
            Check(!Drives.Idle(a, b), "outstanding request");
            b.Queue = 0;
            b.Read++;
            Check(!Drives.Idle(a, b), "read");
            b.Read--;
            b.Written = 0;
            Check(!Drives.Idle(a, b), "counter reset");
            b.Written = 8;
            b.Writes++;
            Check(!Drives.Idle(a, b), "zero-byte operation");
        }
    }
}
