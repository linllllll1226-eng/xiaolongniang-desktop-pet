using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace WhiteDragon {
internal sealed class CodexQuotaWindow {
    public readonly DateTimeOffset ObservedAt, ResetsAt;
    public readonly double Remaining;

    public CodexQuotaWindow(DateTimeOffset observedAt, long resetId, double used) {
        ObservedAt=observedAt;
        ResetsAt=DateTimeOffset.FromUnixTimeSeconds(resetId);
        Remaining=100-Math.Min(100,used);
    }

    public bool IsCurrent(DateTimeOffset now) { return now<ResetsAt; }
    public string ResetText { get { return ResetsAt.ToLocalTime().ToString("M月d日 HH:mm",CultureInfo.InvariantCulture); } }
    public string RemainingText { get { return Remaining.ToString("0.##",CultureInfo.InvariantCulture)+"%"; } }
}

internal sealed class CodexQuotaSnapshot {
    public readonly CodexQuotaWindow Short, Weekly;
    public CodexQuotaSnapshot(CodexQuotaWindow shortWindow, CodexQuotaWindow weekly) { Short=shortWindow; Weekly=weekly; }
}

internal sealed class CodexQuotaLog {
    const int TailLimit=1024*1024;
    readonly string sessions;
    readonly JavaScriptSerializer json=new JavaScriptSerializer { MaxJsonLength=TailLimit };
    readonly Dictionary<string,FileStamp> scanned=new Dictionary<string,FileStamp>(StringComparer.OrdinalIgnoreCase);
    CodexQuotaWindow shortWindow,weekly;

    struct FileStamp {
        public long Length;
        public DateTime Written;
    }

    public CodexQuotaLog(string sessions) { this.sessions=sessions; }

    public CodexQuotaSnapshot Read(DateTimeOffset now) {
        if(!Directory.Exists(sessions))return new CodexQuotaSnapshot(shortWindow,weekly);
        var files=new List<FileInfo>();
        // Session folders use the chat's creation date. An older chat may still
        // be receiving new quota records and should rank by its file activity.
        var dates=Children(new DirectoryInfo(sessions)).SelectMany(Children).SelectMany(Children);
        foreach(var directory in dates) {
            try { files.AddRange(directory.GetFiles("rollout-*.jsonl")); }
            catch(IOException) {} catch(UnauthorizedAccessException) {}
        }

        var retained=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var file in files.OrderByDescending(item=>item.LastWriteTimeUtc).Take(32)) {
            string path=file.FullName;
            retained.Add(path);
            try {
                var stamp=new FileStamp { Length=file.Length, Written=file.LastWriteTimeUtc };
                FileStamp previous;
                if(scanned.TryGetValue(path,out previous)&&previous.Length==stamp.Length&&previous.Written==stamp.Written)continue;
                ReadTail(path,now);
                scanned[path]=stamp;
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        foreach(string path in scanned.Keys.Where(path=>!retained.Contains(path)).ToArray())scanned.Remove(path);
        return new CodexQuotaSnapshot(shortWindow,weekly);
    }

    static IEnumerable<DirectoryInfo> Children(DirectoryInfo directory) {
        try {
            return Array.FindAll(directory.GetDirectories(),child=>(child.Attributes&FileAttributes.ReparsePoint)==0);
        } catch(IOException) { return new DirectoryInfo[0]; }
        catch(UnauthorizedAccessException) { return new DirectoryInfo[0]; }
    }

    void ReadTail(string path, DateTimeOffset now) {
        using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
            long end=file.Length;
            int length=(int)Math.Min(end,TailLimit);
            long start=end-length;
            bool partial=false;
            if(start>0) {
                file.Position=start-1;
                partial=file.ReadByte()!=10;
            }
            file.Position=start;
            var bytes=new byte[length];
            int read=0,count;
            while(read<length&&(count=file.Read(bytes,read,length-read))>0)read+=count;
            int offset=partial?Array.IndexOf(bytes,(byte)10,0,read)+1:0;
            if(partial&&offset==0)return;

            // Only complete JSONL records can contain a committed usage update.
            int finalLine=read==0?-1:Array.LastIndexOf(bytes,(byte)10,read-1);
            if(finalLine<offset)return;
            using(var lines=new StringReader(Encoding.UTF8.GetString(bytes,offset,finalLine-offset+1))) {
                string line;
                while((line=lines.ReadLine())!=null)
                    if(line.IndexOf("\"token_count\"",StringComparison.Ordinal)>=0)ReadRecord(line,now);
            }
        }
    }

    void ReadRecord(string line, DateTimeOffset now) {
        try {
            var row=json.Deserialize<Dictionary<string,object>>(line);
            var payload=Field(row,"payload") as Dictionary<string,object>;
            if(!Equals(Field(row,"type"),"event_msg")||!Equals(Field(payload,"type"),"token_count"))return;
            var limits=Field(payload,"rate_limits") as Dictionary<string,object>;
            if(limits==null)return;
            var id=Field(limits,"limit_id") as string;
            if(!String.IsNullOrEmpty(id)&&id!="codex")return;
            DateTimeOffset observed;
            if(!DateTimeOffset.TryParse(Field(row,"timestamp") as string,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out observed)||observed>now.AddSeconds(10))return;
            ReadWindow(Field(limits,"primary"),observed);
            ReadWindow(Field(limits,"secondary"),observed);
        } catch(ArgumentException) {} catch(InvalidOperationException) {}
    }

    void ReadWindow(object value,DateTimeOffset observed) {
        var window=value as Dictionary<string,object>;
        int minutes;
        if(!Int32.TryParse(Number(window,"window_minutes"),NumberStyles.Integer,CultureInfo.InvariantCulture,out minutes))return;
        if(minutes!=300&&minutes!=10080)return;
        long reset;
        if(!Int64.TryParse(Number(window,"resets_at"),NumberStyles.Integer,CultureInfo.InvariantCulture,out reset)||reset<=0||reset>253402300799)return;
        double used;
        if(!Double.TryParse(Number(window,"used_percent"),NumberStyles.Float,CultureInfo.InvariantCulture,out used)||Double.IsNaN(used)||Double.IsInfinity(used)||used<0)return;
        var previous=minutes==300?shortWindow:weekly;
        if(previous!=null&&previous.ObservedAt>=observed)return;
        var data=new CodexQuotaWindow(observed,reset,used);
        if(minutes==300)shortWindow=data;
        else weekly=data;
    }

    static object Field(Dictionary<string,object> row,string name) {
        object value;
        return row!=null&&row.TryGetValue(name,out value)?value:null;
    }

    static string Number(Dictionary<string,object> row,string name) {
        return Convert.ToString(Field(row,name),CultureInfo.InvariantCulture);
    }
}

}
