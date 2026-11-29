using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using WhiteDragon;

internal static class CodexQuotaReview {
    static int checks;

    static void Check(bool condition,string name) {
        if(!condition)throw new Exception(name);
        checks++;
    }

    static string Window(int minutes,double used,DateTimeOffset reset) {
        return String.Format(CultureInfo.InvariantCulture,"{{\"window_minutes\":{0},\"used_percent\":{1},\"resets_at\":{2}}}",minutes,used,reset.ToUnixTimeSeconds());
    }

    static string Record(DateTimeOffset observed,string bucket,string primary,string secondary) {
        return "{\"type\":\"event_msg\",\"timestamp\":\""+observed.ToString("o")+"\",\"payload\":{\"type\":\"token_count\",\"rate_limits\":{\"limit_id\":\""+bucket+"\",\"primary\":"+primary+",\"secondary\":"+secondary+"}}}";
    }

    static string Log(string sessions,DateTimeOffset date,string name) {
        string directory=Path.Combine(sessions,date.ToLocalTime().ToString("yyyy'/'MM'/'dd",CultureInfo.InvariantCulture));
        Directory.CreateDirectory(directory);
        return Path.Combine(directory,"rollout-"+name+".jsonl");
    }

    public static int Main(string[] args) {
        Directory.CreateDirectory(args[0]);
        string error=null;
        try { Run(args[0]); } catch(Exception exception) { error=exception.ToString(); }
        File.WriteAllText(Path.Combine(args[0],"codex-quota-review.json"),
            new JavaScriptSerializer().Serialize(new {ok=error==null,checks=checks,error=error}));
        return error==null?0:1;
    }

    static void Run(string work) {
        var now=new DateTimeOffset(2026,11,29,11,0,0,TimeSpan.Zero);
        string sessions=Path.Combine(work,Guid.NewGuid().ToString("N"));
        Check(new CodexQuotaLog(null).Read(now).Short==null,"unavailable Codex home");
        var reader=new CodexQuotaLog(sessions);
        var snapshot=reader.Read(now);
        Check(snapshot.Short==null&&snapshot.Weekly==null,"missing session files");
        string older=Log(sessions,now.AddDays(-40),"older");
        string current=Log(sessions,now,"current");
        string shortAtLimit=Window(300,85,now.AddHours(2));
        string weeklyAtLimit=Window(10080,85,now.AddHours(36));
        File.WriteAllText(older,Record(now.AddHours(-2),"codex","null",weeklyAtLimit)+"\n");
        File.WriteAllText(current,new String('x',1100000)+"\n"+Record(now.AddMinutes(-5),"codex",shortAtLimit,"null")+"\n");
        snapshot=reader.Read(now);
        Check(snapshot.Short.Remaining==15&&snapshot.Weekly.Remaining==15,"include quota updates in older chats");
        Check(snapshot.Short.ResetsAt==now.AddHours(2)&&snapshot.Weekly.ResetsAt==now.AddHours(36),"convert Unix reset times");

        string shortLow=Window(300,86,now.AddHours(2));
        string weeklyLow=Window(10080,93,now.AddHours(36));
        File.AppendAllText(current,Record(now,"codex",shortLow,weeklyLow),Encoding.UTF8);
        snapshot=reader.Read(now);
        Check(snapshot.Short.Remaining==15,"partial log record ignored");
        File.AppendAllText(current,"\n{\"token_count\":\n"+Record(now.AddSeconds(1),"another-bucket",Window(300,0,now.AddHours(4)),"null")+"\n",Encoding.UTF8);
        snapshot=reader.Read(now.AddSeconds(1));
        Check(snapshot.Short.Remaining==14&&snapshot.Weekly.Remaining==7,"finish an appended record and ignore malformed and other-bucket records");
        Check(snapshot.Short.IsCurrent(now.AddHours(2).AddSeconds(-1))&&!snapshot.Short.IsCurrent(now.AddHours(2)),"short-window expiry boundary");
        Check(snapshot.Weekly.IsCurrent(now.AddHours(2))&&!snapshot.Weekly.IsCurrent(now.AddHours(36)),"weekly-window expiry is independent");

        var next=now.AddHours(3);
        File.AppendAllText(current,Record(next,"codex",Window(300,100,next.AddHours(4)),"null")+"\n",Encoding.UTF8);
        snapshot=reader.Read(next);
        Check(snapshot.Short.Remaining==0&&snapshot.Short.ResetsAt==next.AddHours(4),"new reset cycle replaces the expired short window");
    }
}
