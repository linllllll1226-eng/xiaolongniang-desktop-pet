using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

public static class BridgeFileReview {
 static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
 static readonly DateTime Utc=new DateTime(2026,11,9,4,0,0,DateTimeKind.Utc);
 static readonly List<object> Results=new List<object>();
 static MethodInfo Reader;
 static object Read(string folder,DateTime utc,string source=null){return Reader.Invoke(null,new object[]{folder,utc,source});}
 static string Text(object value,string name){return value==null?null:(string)value.GetType().GetField(name).GetValue(value);}
 static string Hash(string file){using(var sha=SHA256.Create())using(var stream=File.OpenRead(file))return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();}
 static void Require(bool condition,string description){if(!condition)throw new Exception(description);}
 static void State(string folder,string name,string status,string source,DateTime at,DateTime until,DateTime modified){
  Directory.CreateDirectory(folder);string path=Path.Combine(folder,name);
  File.WriteAllText(path,Json.Serialize(new{version=1,status=status,source=source,updated_utc=at.ToString("o"),expires_utc=until.ToString("o")}));
  File.SetLastWriteTimeUtc(path,modified);
 }
 static void Run(string root,string name,Action<string> test){
  string fixture="c"+Results.Count,folder=Path.Combine(root,fixture);Directory.CreateDirectory(folder);var watch=Stopwatch.StartNew();
  try{test(folder);Results.Add(new{name=name,fixture=fixture,ok=true,milliseconds=watch.Elapsed.TotalMilliseconds});}
  catch(Exception error){Results.Add(new{name=name,fixture=fixture,ok=false,error=error.Message,milliseconds=watch.Elapsed.TotalMilliseconds});}
 }
 public static int Main(string[] args){
  string target=Path.GetFullPath(args[0]),root=Path.GetFullPath(args[1]);Directory.CreateDirectory(root);
  Reader=Assembly.LoadFrom(target).GetType("WhiteDragon.PetBridge",true).GetMethod("Read",new Type[]{typeof(string),typeof(DateTime),typeof(string)});
  Run(root,"active_after_160_expired_files",delegate(string folder){
   for(int i=0;i<160;i++)State(folder,"session-"+i.ToString("0000")+".json","working","codex-events",Utc.AddDays(-2),Utc.AddDays(-2).AddMinutes(5),Utc.AddDays(-2).AddSeconds(i));
   State(folder,"session-zz-active.json","working","codex-events",Utc,Utc.AddMinutes(5),Utc);
   var selected=Read(folder,Utc,"codex-events");
   Require(Text(selected,"status")=="working","Newest valid state was ignored after old files filled the scan limit");
  });
  Run(root,"oversized_files_do_not_consume_candidates",delegate(string folder){
   State(folder,"session-zz-valid.json","thinking","codex-events",Utc,Utc.AddMinutes(5),Utc);
   for(int i=0;i<160;i++){string path=Path.Combine(folder,"session-"+i.ToString("0000")+".json");File.WriteAllText(path,new string('x',5000));File.SetLastWriteTimeUtc(path,Utc.AddSeconds(20+i));}
   var selected=Read(folder,Utc,"codex-events");
   Require(Text(selected,"status")=="thinking","Oversized files crowded out the valid state");
  });
  Run(root,"priority_within_recent_candidates",delegate(string folder){
   State(folder,"session-old-important.json","needs_input","codex-events",Utc.AddMinutes(-2),Utc.AddMinutes(5),Utc.AddMinutes(-2));
   State(folder,"session-new-work.json","working","codex-events",Utc,Utc.AddMinutes(5),Utc);
   Require(Text(Read(folder,Utc),"status")=="needs_input","Recency replaced the existing priority rule");
  });
  Run(root,"source_filter_preserved",delegate(string folder){
   State(folder,"session-one.json","needs_input","other",Utc,Utc.AddMinutes(5),Utc);
   State(folder,"session-two.json","working","codex-events",Utc,Utc.AddMinutes(5),Utc);
   Require(Text(Read(folder,Utc,"codex-events"),"status")=="working","Source filtering changed");
  });
  Run(root,"invalid_and_expired_records_rejected",delegate(string folder){
   State(folder,"session-expired.json","needs_input","codex-events",Utc.AddHours(-2),Utc.AddHours(-1),Utc);
   State(folder,"session-future.json","error","codex-events",Utc.AddHours(2),Utc.AddHours(2).AddMinutes(5),Utc);
   File.WriteAllText(Path.Combine(folder,"session-malformed.json"),"{invalid");
   State(folder,"session-valid.json","ready","codex-events",Utc,Utc.AddSeconds(12),Utc);
   Require(Text(Read(folder,Utc),"status")=="ready","Invalid records changed the selected state");
  });
  Run(root,"equal_priority_uses_state_update_time",delegate(string folder){
   State(folder,"session-one.json","working","one",Utc.AddSeconds(-5),Utc.AddMinutes(5),Utc.AddSeconds(5));
   State(folder,"session-two.json","thinking","two",Utc,Utc.AddMinutes(5),Utc);
   Require(Text(Read(folder,Utc),"source")=="two","File modification order overrode the state timestamp tie-breaker");
  });
  Run(root,"empty_or_missing_folder",delegate(string folder){
   Require(Read(folder,Utc)==null,"Empty folder returned a state");
   Require(Read(Path.Combine(folder,"missing"),Utc)==null,"Missing folder returned a state");
  });
  Run(root,"recent_candidate_limit_is_preserved",delegate(string folder){
   State(folder,"session-000-old.json","needs_input","codex-events",Utc.AddMinutes(-2),Utc.AddMinutes(5),Utc.AddMinutes(-2));
   for(int i=0;i<128;i++)State(folder,"session-new-"+i.ToString("0000")+".json","idle","other",Utc,Utc.AddMinutes(5),Utc.AddSeconds(i));
   Require(Read(folder,Utc,"codex-events")==null,"Reader parsed outside the newest 128 eligible candidates");
  });
  bool ok=true;foreach(object item in Results)ok&=(bool)item.GetType().GetProperty("ok").GetValue(item,null);
  string output=Json.Serialize(new{ok=ok,candidate_sha256=Hash(target),cases=Results,
   scope="Exact loaded bridge reader; synthetic state files only; no settings, installed app or native Hooks changed"});
  File.WriteAllText(Path.Combine(root,"bridge-file-review.json"),output);Console.WriteLine(output);return ok?0:1;
 }
}
