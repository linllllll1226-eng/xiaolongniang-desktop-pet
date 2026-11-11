using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

public static class RotationReview {
 static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
 static readonly UTF8Encoding Utf8=new UTF8Encoding(false);
 static readonly List<object> Cases=new List<object>();
 static Type ChatsType;
 static string Root;
 static void Require(bool condition,string reason){if(!condition)throw new InvalidOperationException(reason);}
 static string Hash(string value){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Utf8.GetBytes(value))).Replace("-","").ToLowerInvariant().Substring(0,24);}
 static string FileHash(string path){using(var sha=SHA256.Create())using(var input=File.OpenRead(path))return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();}
 static void Write(string path,string text){File.WriteAllText(path,text,Utf8);}
 static void Append(string path,string text){File.AppendAllText(path,text,Utf8);}
 static string Event(DateTime at,string kind,string turn){return Json.Serialize(new{timestamp=at.ToString("o"),type="event_msg",payload=new{type=kind,turn_id=turn}})+"\n";}
 static string Tool(DateTime at,string name){return Json.Serialize(new{timestamp=at.ToString("o"),type="response_item",payload=new{type="custom_tool_call",name=name,input="synthetic"}})+"\n";}
 sealed class All:IDisposable {
  readonly object instance=Activator.CreateInstance(ChatsType);
  object Get(string name){return ChatsType.GetProperty(name).GetValue(instance,null);}
  public int Count{get{return (int)Get("Count");}}
  public int Active{get{return (int)Get("ActiveCount");}}
  public string Status{get{return (string)Get("Status");}}
  public string Selected{get{return (string)Get("SelectedHash");}}
  public int Completed{get{return (int)ChatsType.GetField("CompletionCount").GetValue(instance);}}
  public readonly List<object> Events=new List<object>();
  public void Refresh(string folder,DateTime now){ChatsType.GetMethod("Refresh").Invoke(instance,new object[]{folder,now});}
  public void Poll(DateTime now){ChatsType.GetMethod("Poll").Invoke(instance,new object[]{now,Events});}
  public void Dispose(){((IDisposable)instance).Dispose();}
 }
 sealed class Fixture {
  public readonly DateTime Now=DateTime.UtcNow;
  public readonly string Root,Date;
  public Fixture(string root){Root=root;Date=Path.Combine(root,Now.ToLocalTime().ToString("yyyy"),Now.ToLocalTime().ToString("MM"),Now.ToLocalTime().ToString("dd"));Directory.CreateDirectory(Date);}
  public string PathFor(string name){return Path.Combine(Date,name+".jsonl");}
  public string Header(string id,string parent=null,string source="cli"){return Json.Serialize(new{type="session_meta",payload=new{id=id,cwd=Path.Combine(Root,id),source=source,parent_thread_id=parent}})+"\n";}
  public string Active(string id,string turn,string name){return Header(id)+Event(Now.AddSeconds(-10),"task_started",turn)+Tool(Now.AddSeconds(-9),name);}
  public string Done(string id,string turn){return Header(id)+Event(Now.AddSeconds(-10),"task_started",turn)+Event(Now.AddSeconds(-8),"task_complete",turn);}
  public string Replace(string path,string text,bool sameLength=false){
   var old=new FileInfo(path);string swap=path+".swap",backup=path+".old-"+Guid.NewGuid().ToString("N");
   if(sameLength){long extra=old.Length-Utf8.GetByteCount(text);Require(extra>=0,"Replacement fixture is longer than original");text+=new string(' ',checked((int)extra));}
   Write(swap,text);File.SetCreationTimeUtc(swap,old.CreationTimeUtc);File.SetLastWriteTimeUtc(swap,old.LastWriteTimeUtc);File.Replace(swap,path,backup);return backup;
  }
 }
 static void Case(string name,Action<Fixture> body){
  string fixture="case-"+Cases.Count.ToString("00")+"-"+Guid.NewGuid().ToString("N"),folder=Path.Combine(Root,fixture);Directory.CreateDirectory(folder);
  try{body(new Fixture(folder));Cases.Add(new{name=name,fixture=fixture,ok=true});}
  catch(Exception error){if(error is TargetInvocationException&&error.InnerException!=null)error=error.InnerException;Cases.Add(new{name=name,fixture=fixture,ok=false,error=error.Message});}
 }
 public static int Main(string[] args){
  string target=Path.GetFullPath(args[0]);Root=Path.GetFullPath(args[1]);Directory.CreateDirectory(Root);ChatsType=Assembly.LoadFrom(target).GetType("WhiteDragonEvents.SessionEventRelay+MainChats",true);
  Case("same_length_atomic_replacement_recovers_idle",delegate(Fixture f){
   string p=f.PathFor("main");Write(p,f.Active("a","old","exec_command")+new string(' ',4096)+"\n");var original=new FileInfo(p);long size=original.Length;DateTime created=original.CreationTimeUtc,written=original.LastWriteTimeUtc;
   using(var all=new All()){all.Refresh(f.Root,f.Now);all.Poll(f.Now);Require(all.Status=="executing","Active precondition failed");f.Replace(p,f.Done("a","old"),true);var replaced=new FileInfo(p);Require(replaced.Length==size&&replaced.CreationTimeUtc==created&&replaced.LastWriteTimeUtc==written,"Equal-size and equal-timestamp fixture failed");all.Refresh(f.Root,f.Now);all.Poll(f.Now);Require(all.Status=="idle"&&all.Active==0,"Atomic replacement retained the old active handle");Require(all.Completed==0&&all.Events.Count==0,"Replacement history replayed completion");}
  });
  Case("rename_recreate_follows_new_turn",delegate(Fixture f){
   string p=f.PathFor("main");Write(p,f.Active("a","old","exec_command"));
   using(var all=new All()){all.Refresh(f.Root,f.Now);all.Poll(f.Now);File.Move(p,p+".rotated");Write(p,f.Active("a","new","web.run"));all.Refresh(f.Root,f.Now);all.Poll(f.Now);Require(all.Status=="working"&&all.Active==1&&all.Events.Count==0,"Renamed log's replacement was not recovered");Append(p,Event(f.Now.AddSeconds(1),"task_complete","new"));all.Poll(f.Now.AddSeconds(1));Require(all.Status=="ready"&&all.Completed==1,"Fresh completion on replacement was lost");all.Poll(f.Now.AddSeconds(2));Require(all.Completed==1,"Fresh completion was duplicated");}
  });
  Case("replacement_session_id_is_rebound",delegate(Fixture f){
   string p=f.PathFor("main");Write(p,f.Active("old-id","old","exec_command"));
   using(var all=new All()){all.Refresh(f.Root,f.Now);all.Poll(f.Now);f.Replace(p,f.Active("new-id","new","request_user_input"));all.Refresh(f.Root,f.Now);all.Poll(f.Now);Require(all.Status=="needs_input"&&all.Selected==Hash("new-id"),"Replacement session retained the old identity or phase");}
  });
  Case("old_handle_is_released_after_refresh",delegate(Fixture f){
   string p=f.PathFor("main");Write(p,f.Active("a","old","exec_command"));
   using(var all=new All()){all.Refresh(f.Root,f.Now);all.Poll(f.Now);string backup=f.Replace(p,f.Active("a","new","web.run"));all.Refresh(f.Root,f.Now);all.Poll(f.Now);using(var exclusive=new FileStream(backup,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){Require(exclusive.Length>0,"Old backup vanished");}}
  });
  Case("ordinary_append_keeps_exactly_one_completion",delegate(Fixture f){
   string p=f.PathFor("main");Write(p,f.Active("a","turn","exec_command"));
   using(var all=new All()){all.Refresh(f.Root,f.Now);all.Poll(f.Now);Append(p,Event(f.Now.AddSeconds(1),"task_complete","turn"));all.Refresh(f.Root,f.Now.AddSeconds(1));all.Poll(f.Now.AddSeconds(1));Require(all.Status=="ready"&&all.Completed==1,"Ordinary appended completion was bootstrapped away");all.Refresh(f.Root,f.Now.AddSeconds(2));all.Poll(f.Now.AddSeconds(2));Require(all.Status=="ready"&&all.Completed==1,"Unchanged handle was rebuilt or completion duplicated");}
  });
  Case("timestamp_change_does_not_rebuild_same_file",delegate(Fixture f){
   string p=f.PathFor("main");Write(p,f.Active("a","turn","exec_command"));
   using(var all=new All()){all.Refresh(f.Root,f.Now);all.Poll(f.Now);Append(p,Event(f.Now.AddSeconds(1),"task_complete","turn"));all.Poll(f.Now.AddSeconds(1));File.SetLastWriteTimeUtc(p,f.Now.AddHours(-3));all.Refresh(f.Root,f.Now.AddSeconds(2));all.Poll(f.Now.AddSeconds(2));Require(all.Status=="ready"&&all.Completed==1,"A timestamp-only change reset the same file's live phase");}
  });
  Case("child_agent_replacement_is_excluded",delegate(Fixture f){
   string p=f.PathFor("main");Write(p,f.Active("a","turn","exec_command"));
   using(var all=new All()){all.Refresh(f.Root,f.Now);all.Poll(f.Now);f.Replace(p,f.Header("child","parent")+Event(f.Now,"task_started","child"));all.Refresh(f.Root,f.Now);all.Poll(f.Now);Require(all.Count==0&&all.Active==0&&all.Status=="idle","A child-agent replacement was followed");}
  });
  Case("missing_path_then_restore_recovers",delegate(Fixture f){
   string p=f.PathFor("main");Write(p,f.Active("a","old","exec_command"));
   using(var all=new All()){all.Refresh(f.Root,f.Now);all.Poll(f.Now);File.Move(p,p+".rotated");all.Refresh(f.Root,f.Now);all.Poll(f.Now);Require(all.Count==0&&all.Status=="idle","Missing path retained the old task");Write(p,f.Active("a","new","web.run"));all.Refresh(f.Root,f.Now);all.Poll(f.Now);Require(all.Count==1&&all.Status=="working","Restored log did not recover");}
  });
  Case("rotation_keeps_other_project_active",delegate(Fixture f){
   string a=f.PathFor("a"),b=f.PathFor("b");Write(a,f.Active("a","a","exec_command"));Write(b,f.Active("b","b","web.run"));
   using(var all=new All()){all.Refresh(f.Root,f.Now);all.Poll(f.Now);Require(all.Active==2,"Concurrent precondition failed");f.Replace(a,f.Done("a","a"));all.Refresh(f.Root,f.Now);all.Poll(f.Now);Require(all.Active==1&&all.Status=="working"&&all.Completed==0,"Rotating one log hid or kept precedence over another active project");Append(b,Event(f.Now.AddSeconds(1),"task_complete","b"));all.Poll(f.Now.AddSeconds(1));Require(all.Status=="ready"&&all.Completed==1,"Other project's completion was lost");}
  });
  Case("late_writes_to_rotated_file_are_ignored",delegate(Fixture f){
   string p=f.PathFor("main");Write(p,f.Active("a","old","exec_command"));
   using(var all=new All()){all.Refresh(f.Root,f.Now);all.Poll(f.Now);string old=f.Replace(p,f.Done("a","new"));all.Refresh(f.Root,f.Now);all.Poll(f.Now);Append(old,Event(f.Now.AddSeconds(1),"task_started","stale")+Tool(f.Now.AddSeconds(1),"exec_command"));all.Poll(f.Now.AddSeconds(1));Require(all.Status=="idle"&&all.Active==0&&all.Events.Count==0,"Late writes to the retired file resurrected a stale task");}
  });
  bool ok=true;int passed=0;foreach(var item in Cases){bool success=(bool)item.GetType().GetProperty("ok").GetValue(item,null);ok&=success;if(success)passed++;}
  string output=Json.Serialize(new{ok=ok,target_sha256=FileHash(target),passed=passed,total=Cases.Count,cases=Cases,filesystem=new DriveInfo(Path.GetPathRoot(Root)).DriveFormat,scope="Exact relay binary; synthetic local log replacement, rename and metadata cases; no installed app or actual chat logs used"});File.WriteAllText(Path.Combine(Root,"rotation-review.json"),output,Utf8);Console.WriteLine(output);return ok?0:1;
 }
}
