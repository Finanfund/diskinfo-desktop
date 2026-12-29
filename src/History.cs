using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace DiskInfo
{
    public sealed class History : IDisposable
    {
        private sealed class Baseline
        {
            public long Ticks, Read, Write;
            public int Seconds;
        }

        // Never resume a delta across process lifetimes, even if both counters increased.
        private readonly Dictionary<string, Baseline> previous = new Dictionary<string, Baseline>();
        private readonly object gate = new object();
        private IntPtr db;
        private long nextCleanup;

        public History(string path)
        {
            path = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            try
            {
                Check(sqlite3_open16(path, out db));
                Check(sqlite3_busy_timeout(db, 3000));
                Execute("PRAGMA journal_mode=WAL");
                Execute("CREATE TABLE IF NOT EXISTS disks(id INTEGER PRIMARY KEY, name TEXT UNIQUE NOT NULL)");
                // Store measured intervals, never extrapolate across an unobserved period.
                Execute(@"CREATE TABLE IF NOT EXISTS readings(
                    disk INTEGER NOT NULL, t INTEGER NOT NULL, temp INTEGER,
                    dt INTEGER, r INTEGER, w INTEGER, PRIMARY KEY(disk,t)) WITHOUT ROWID");
                Execute("CREATE INDEX IF NOT EXISTS age ON readings(t)");
            }
            catch { Dispose(); throw; }
        }

        public void Break(string diskId)
        {
            lock (gate) previous.Remove(diskId);
        }

        public Sample Append(string diskId, DateTime utc, int? temperature, Counters counters, int intervalSeconds)
        {
            Validate(diskId, utc);
            if (intervalSeconds < 1) throw new ArgumentOutOfRangeException(nameof(intervalSeconds));
            lock (gate)
            {
                long t = utc.Ticks;
                if (t >= nextCleanup)
                {
                    Execute("DELETE FROM readings WHERE t < ?1", t - 365L * TimeSpan.TicksPerDay);
                    nextCleanup = t + TimeSpan.TicksPerDay;
                }

                var sample = new Sample { Utc = utc, Temperature = temperature };
                if (counters != null && (counters.ReadBytes < 0 || counters.WriteBytes < 0)) counters = null;
                long? duration = null;
                if (previous.TryGetValue(diskId, out var last))
                {
                    long elapsed = t - last.Ticks;
                    // Allow scheduling jitter and transitions between polling intervals.
                    if (counters != null && elapsed > 0 &&
                        elapsed <= 2L * Math.Max(last.Seconds, intervalSeconds) * TimeSpan.TicksPerSecond &&
                        counters.ReadBytes >= last.Read && counters.WriteBytes >= last.Write)
                    {
                        duration = elapsed;
                        sample.ReadBytes = counters.ReadBytes - last.Read;
                        sample.WriteBytes = counters.WriteBytes - last.Write;
                        double seconds = elapsed / (double)TimeSpan.TicksPerSecond;
                        sample.ReadBps = sample.ReadBytes / seconds;
                        sample.WriteBps = sample.WriteBytes / seconds;
                    }
                }
                else Execute("INSERT OR IGNORE INTO disks(name) VALUES(?1)", diskId);

                Execute(@"INSERT OR IGNORE INTO readings(disk,t,temp,dt,r,w)
                          VALUES((SELECT id FROM disks WHERE name=?1),?2,?3,?4,?5,?6)",
                        diskId, t, temperature, duration, sample.ReadBytes, sample.WriteBytes);
                if (sqlite3_changes(db) == 0 || counters == null) previous.Remove(diskId);
                else previous[diskId] = new Baseline { Ticks = t, Read = counters.ReadBytes,
                    Write = counters.WriteBytes, Seconds = intervalSeconds };
                return sample;
            }
        }

        // (fromUtc, toUtc]. Ignore partial intervals at the left edge. Aggregate bytes
        // and observed durations separately so irregular sampling does not bias rates.
        public List<Sample> Query(string diskId, DateTime fromUtc, DateTime toUtc, int maxPoints, int smoothSeconds = 0)
        {
            Validate(diskId, fromUtc);
            Validate(diskId, toUtc);
            if (maxPoints < 1) throw new ArgumentOutOfRangeException(nameof(maxPoints));
            if (smoothSeconds < 0) throw new ArgumentOutOfRangeException(nameof(smoothSeconds));
            if (toUtc <= fromUtc) throw new ArgumentOutOfRangeException(nameof(toUtc));
            long width = 1 + (toUtc.Ticks - fromUtc.Ticks - 1) / maxPoints;
            var points = new List<Sample>();
            var window = new Queue<Sample>();
            long start = 0, read = 0, write = 0, end = 0;
            lock (gate)
            {
                Run(@"SELECT MAX(t), ROUND(AVG(temp)), SUM(dt), SUM(r), SUM(w), MIN(t-dt),
                             MIN(temp), MAX(temp), MAX(CASE WHEN temp IS NOT NULL THEN t END)
                      FROM (SELECT t,temp, CASE WHEN t-dt>=?2 THEN dt END dt,
                            CASE WHEN t-dt>=?2 THEN r END r, CASE WHEN t-dt>=?2 THEN w END w
                            FROM readings WHERE disk=(SELECT id FROM disks WHERE name=?1)
                            AND t>?2 AND t<=?3)
                      GROUP BY (t-?2-1)/?4 ORDER BY (t-?2-1)/?4", stmt =>
                {
                    long t = sqlite3_column_int64(stmt, 0);
                    long duration = sqlite3_column_int64(stmt, 2);
                    var point = new Sample { Utc = new DateTime(t, DateTimeKind.Utc),
                        Temperature = (int?)Value(stmt, 1), ReadBytes = Value(stmt, 3), WriteBytes = Value(stmt, 4) };
                    point.MinTemperature=(int?)Value(stmt,6);
                    point.MaxTemperature=(int?)Value(stmt,7);
                    if(Value(stmt,8) is long ts)point.TemperatureUtc=new DateTime(ts,DateTimeKind.Utc);
                    points.Add(point);
                    // A bucket with an internal gap stands alone. Its rate uses only
                    // measured time and neither side carries it into a moving average.
                    bool contiguous = duration > 0 && sqlite3_column_int64(stmt, 5) == t - duration;
                    if (!contiguous || end != t - duration)
                    {
                        window.Clear();
                        start = t - duration;
                        read = write = 0;
                    }
                    end = contiguous ? t : -1;
                    if (duration == 0) return;
                    // Include whole measured intervals overlapping the trailing window.
                    long cutoff = t - (long)smoothSeconds * TimeSpan.TicksPerSecond;
                    while (window.Count > 0 && window.Peek().Utc.Ticks <= cutoff)
                    {
                        var old = window.Dequeue();
                        read -= old.ReadBytes.Value;
                        write -= old.WriteBytes.Value;
                        start = old.Utc.Ticks;
                    }
                    window.Enqueue(point);
                    read += point.ReadBytes.Value;
                    write += point.WriteBytes.Value;
                    double seconds = (t - start) / (double)TimeSpan.TicksPerSecond;
                    point.ReadBps = read / seconds;
                    point.WriteBps = write / seconds;
                }, diskId, fromUtc.Ticks, toUtc.Ticks, width);
            }
            return points;
        }

        private static void Validate(string id, DateTime time)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Missing disk ID");
            if (time.Kind != DateTimeKind.Utc) throw new ArgumentException("UTC timestamp required");
        }

        private static long? Value(IntPtr stmt, int index)
        {
            return sqlite3_column_type(stmt, index) == 5 ? (long?)null : sqlite3_column_int64(stmt, index);
        }

        private void Execute(string sql, params object[] args) => Run(sql, null, args);

        private void Run(string sql, Action<IntPtr> row, params object[] args)
        {
            if (db == IntPtr.Zero) throw new ObjectDisposedException(nameof(History));
            Check(sqlite3_prepare16_v2(db, sql, -1, out var stmt, IntPtr.Zero));
            try
            {
                // New parameters default to SQL NULL. SQLITE_TRANSIENT copies managed text.
                for (int i = 0; i < args.Length; ++i)
                {
                    if (args[i] is string text)
                        Check(sqlite3_bind_text16(stmt, i + 1, text, checked(text.Length * 2), new IntPtr(-1)));
                    else if (args[i] != null)
                        Check(sqlite3_bind_int64(stmt, i + 1, Convert.ToInt64(args[i])));
                }
                int rc;
                while ((rc = sqlite3_step(stmt)) == 100) row?.Invoke(stmt);
                if (rc != 101) Check(rc);
            }
            finally { sqlite3_finalize(stmt); }
        }

        private void Check(int rc)
        {
            if (rc != 0) throw new IOException("SQLite " + rc + " " +
                (db == IntPtr.Zero ? "" : Marshal.PtrToStringUni(sqlite3_errmsg16(db))));
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (db == IntPtr.Zero) return;
                sqlite3_close(db);
                db = IntPtr.Zero;
            }
        }

        private const string SQLite = "winsqlite3.dll";
        private const CallingConvention C = CallingConvention.Cdecl;
        [DllImport(SQLite, CallingConvention = C, CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int sqlite3_open16(string path, out IntPtr db);
        [DllImport(SQLite, CallingConvention = C, CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int bytes, out IntPtr stmt, IntPtr tail);
        [DllImport(SQLite, CallingConvention = C, CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int sqlite3_bind_text16(IntPtr stmt, int index, string text, int bytes, IntPtr destructor);
        [DllImport(SQLite, CallingConvention = C)] private static extern int sqlite3_bind_int64(IntPtr stmt, int index, long value);
        [DllImport(SQLite, CallingConvention = C)] private static extern int sqlite3_column_type(IntPtr stmt, int index);
        [DllImport(SQLite, CallingConvention = C)] private static extern long sqlite3_column_int64(IntPtr stmt, int index);
        [DllImport(SQLite, CallingConvention = C)] private static extern int sqlite3_step(IntPtr stmt);
        [DllImport(SQLite, CallingConvention = C)] private static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(SQLite, CallingConvention = C)] private static extern int sqlite3_changes(IntPtr db);
        [DllImport(SQLite, CallingConvention = C)] private static extern IntPtr sqlite3_errmsg16(IntPtr db);
        [DllImport(SQLite, CallingConvention = C)] private static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport(SQLite, CallingConvention = C)] private static extern int sqlite3_close(IntPtr db);
    }
}
